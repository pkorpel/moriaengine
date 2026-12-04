using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using SteamEngine.Common;

namespace SteamEngine.Timers {
	/// <summary>Runs due timers on its own worker thread, under <see cref="MainClass.globalLock"/>. Timers reach it only
	/// through the change queue; the heap belongs to the worker once it runs.</summary>
	internal sealed class TimerScheduler {
		//written by whoever changes a timer, read by the timer thread. #960 - changesLock is the only thing guarding it, as each
		//side otherwise holds just its own timer: a burst grew the array under the reader, which got null and killed the thread.
		//Taken last and held for the one queue operation, so nothing waits for another lock inside it (#17, #798).
		private SimpleQueue<Timer> changes = new SimpleQueue<Timer>();
		private readonly object changesLock = new object();

		private readonly TimerPriorityQueue priorityQueue = new TimerPriorityQueue();
		//#1187 - sets its event only while the timer thread sleeps (no timer scheduled at all); a Set on every change was a
		//syscall on every re-arm, though the thread is nearly always awake, polling every 5 ms
		private readonly WakeSignal wakeSignal = new WakeSignal();
		private readonly Func<bool> hasChanges;

		private Thread timerThread;

		//#1188 - Clear() with the timer thread running bumps this instead of touching priorityQueue, which only that thread may
		//touch (Clear from the recompiling thread nulled the heap under its Peek, and the thread died). Its own heap belongs to
		//seenGeneration, which only it reads and writes once it runs.
		private volatile int generation;
		private int seenGeneration;

		private Timer currentTimer;

		//#1194 - a round of due timers stops after this long and lets the next round take in new and re-armed timers first.
		//Before, it ran until none was due: overloaded, it never ended, and a new timer (a skill stroke, a spell) or a re-armed
		//one waited in the change queue for the whole backlog, so the world froze in multi-second rounds instead of slowing down.
		private static readonly long roundBudgetTicks = System.Diagnostics.Stopwatch.Frequency / 50; //20 ms

		internal TimerScheduler() {
			this.hasChanges = this.HasChanges;
		}

		/// <summary>The timer whose callback is running, or null.</summary>
		internal Timer CurrentTimer => this.currentTimer;

		/// <summary>#1452 - for tests: how many changes wait for the timer thread.</summary>
		internal int PendingChangesCount {
			get {
				lock (this.changesLock) {
					return this.changes.Count;
				}
			}
		}

		internal void StartTimerThread() {
			this.timerThread = new Thread(this.TimerThread);
			this.timerThread.IsBackground = true;
			this.timerThread.Start();
		}

		/// <summary>Queues a changed timer and wakes the worker. The caller holds the timer's lock and has set its
		/// isInChangesQueue flag.</summary>
		internal void Changed(Timer timer) {
			this.QueueChange(timer);
			this.wakeSignal.Signal();
		}

		private void TimerThread() {
			while (true) {
				this.wakeSignal.Wait();
				bool cutShort;
				try {
					cutShort = this.Cycle();
				} catch (Exception e) {
					//this dedicated thread has no other protection - an exception escaping
					//here (e.g. a rethrown FatalException from ProcessTimingOut) kills it
					//silently otherwise, taking down every timer-driven system (decay,
					//regen, skill-gain delays, NPC AI...) with nothing in the log to explain
					//why. Log loudly, then let it keep propagating - same end behavior,
					//just no longer silent.
					Logger.WriteFatal("Timer thread dying, CurrentTimer=" + this.currentTimer, e);
					throw;
				}

				if (cutShort) {
					continue; //#1194 - more is due: the next round takes in the changes first, then goes on, no pause
				}
				if (this.priorityQueue.Count == 0) {
					this.wakeSignal.Sleep(this.hasChanges); //it re-checks the changes after its reset: checking first lost a change made between
				}

				Thread.Sleep(5);
			}
		}

		/// <summary>One round; true if it stopped with timers still due (see ProcessTimingOut).</summary>
		private bool Cycle() {
			this.ProcessChanges();
			return this.ProcessTimingOut();
		}

		private bool HasChanges() {
			lock (this.changesLock) {
				return this.changes.Count > 0;
			}
		}

		private void QueueChange(Timer timer) {
			lock (this.changesLock) {
				this.changes.Enqueue(timer);
			}
		}

		/// <summary>The next change, and whether a Clear came since the last one: then the heap goes before this change goes in,
		/// as the changes queued before that Clear were dropped with it.</summary>
		private Timer NextChange(out bool cleared) {
			lock (this.changesLock) {
				cleared = (this.generation != this.seenGeneration);
				this.seenGeneration = this.generation;
				return (this.changes.Count > 0) ? this.changes.Dequeue() : null;
			}
		}

		private void ProcessChanges() {
			while (true) {
				Timer timer = this.NextChange(out bool cleared);
				if (cleared) {
					this.priorityQueue.Clear();
				}
				if (timer == null) {
					return;
				}
				lock (timer) {
					timer.isInChangesQueue = false;

					this.priorityQueue.Remove(timer);
					if (!timer.isDeleted && timer.fireAt >= TimeSpan.Zero) {
						this.priorityQueue.Enqueue(timer);
					}
				}
			}
		}

		/// <summary>Runs the due timers; true if it stopped at the round's budget with more still due.</summary>
		[SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes")]
		private bool ProcessTimingOut() {
			TimeSpan now = Globals.TimeAsSpan;
			long roundStart = System.Diagnostics.Stopwatch.GetTimestamp();
			while (this.priorityQueue.Count > 0) {
				Timer timer = this.priorityQueue.Peek();

				if (timer.queuedAt < now) {
					timer = this.priorityQueue.Dequeue();
					TimeSpan fireAt = timer.queuedAt; //fireAt itself while no change is pending, and one pending skips it below
					if ((!timer.isInChangesQueue) && (!timer.isDeleted)) {
						//#798 - globalLock first, then the timer (lock order #17, see Main.cs). This used to
						//lock the timer and wait for globalLock inside it, while a packet handler holding
						//globalLock deleted the timer's owner and waited for the same timer in Timer.Delete -
						//a deadlock that hung the server whenever the timer came due at that moment.
						long perfW0 = PerfCounters.Now(); //#1179
						lock (MainClass.globalLock) {
							long perfT0 = PerfCounters.Acquired(perfW0);
							try {
								if (this.generation != this.seenGeneration) {
									//#1188 - the world was cleared (a recompile) while this waited for globalLock: the timer is the
									//old world's, and things aren't deleted by a clear, only forgotten. Fired, it would run for that
									//world, and a periodic one would keep doing so from the new heap. The next round clears the rest.
									return true;
								}
								lock (timer) {
									//re-check: it may have been deleted or rescheduled while this waited for globalLock
									if ((!timer.isInChangesQueue) && (!timer.isDeleted)) {
										if (timer.period >= TimeSpan.Zero) {
											timer.fireAt = fireAt + timer.period;
											timer.isInChangesQueue = true; //#1452 - before the queue, so a Clear in between leaves it consistent
											this.QueueChange(timer); //the timer thread itself: the next round takes it, no signal needed
										}
										this.currentTimer = timer;
										//#1502 - a timer has no sender: Globals.Src was the last packet's (a random, maybe long gone player),
										//which killers, messages and LScript's src read. Null while it runs, as Sphere's timers (and
										//TriggerTimer), then back for whatever runs on this thread next.
										ISrc packetSrc = Globals.Src;
										Globals.SetSrc(null);
										try {
											timer.Fire();
										} catch (FatalException) {
											throw;
										} catch (Exception e) {
											Logger.WriteError(e);
										} finally {
											Globals.SetSrc(packetSrc);
										}
									}
								}
							} finally {
								PerfCounters.Held(timer.GetType(), perfT0);
							}
						}
						this.currentTimer = null;
						if (System.Diagnostics.Stopwatch.GetTimestamp() - roundStart >= roundBudgetTicks) {
							return (this.priorityQueue.Count > 0) && (this.priorityQueue.Peek().queuedAt < now);
						}
					}
				} else {
					return false;
				}
			}
			return false;
		}

		/// <summary>Forgets every queued timer, as a recompile or shutdown drops the world they belong to.</summary>
		internal void Clear() {
			lock (this.changesLock) {
				//#1452 - a dropped change's timer isn't queued any more: one that outlives the clear (made before a recompile's
				//load) would otherwise never queue a change again, its re-arm or delete silently doing nothing. The enqueuers
				//set the flag before QueueChange (under the timer's lock), so a clear landing between the two leaves it
				//queued and flagged, or dropped and unflagged.
				while (this.changes.Count > 0) {
					this.changes.Dequeue().isInChangesQueue = false;
				}
				if (this.timerThread != null) {
					this.generation++; //#1188 - the timer thread clears its own heap, see NextChange
					return;
				}
			}
			this.priorityQueue.Clear(); //no timer thread yet: nothing else touches it
		}

		/// <summary>Takes in the timers a world load queued.</summary>
		internal void LoadingFinished() {
			if (this.timerThread != null) {
				//#1187 - a recompile's reload, with the timer thread running: the loaded timers wait in changes for its next round
				//(taking them into priorityQueue here raced that thread and its sleep, and the swap below could drop one queued meanwhile)
				Logger.WriteDebug("Loaded timers, the timer thread takes them in.");
				this.wakeSignal.Signal();
				return;
			}
			Logger.WriteDebug("Loaded " + this.priorityQueue.Count + " timers.");

			this.ProcessChanges();
			lock (this.changesLock) {
				this.changes = new SimpleQueue<Timer>();//it could have been unnecessary big...
			}
		}
	}
}
