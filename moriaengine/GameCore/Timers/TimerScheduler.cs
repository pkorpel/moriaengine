using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.Timers {
	/// <summary>The host's control of the timer worker and the timers' change queue.</summary>
	internal interface ITimerScheduler {
		/// <summary>Queues a changed timer. The caller holds its lock and has set its queue flag.</summary>
		void Changed(Timer timer);

		/// <summary>Starts running due timers. Timers queued before it wait until then.</summary>
		void StartDispatch();

		/// <summary>Hands the timers queued by a world load to the scheduler.</summary>
		void LoadingFinished();

		/// <summary>Stops the worker and waits for it to exit. A callback waiting for <see cref="MainClass.globalLock"/>
		/// doesn't run. Must not be called while holding globalLock, as the worker may be waiting for it.</summary>
		void Stop();

		/// <summary>Forgets every queued timer, as a recompile or shutdown drops the world they belong to.</summary>
		void Clear();
	}

	/// <summary>Runs due timers on its own worker thread, under <see cref="MainClass.globalLock"/>. Timers reach it only
	/// through the change queue; the heap belongs to the worker once it runs. The orchestrator publishes it to the timers, which
	/// can then be armed and loaded before dispatch starts.</summary>
	internal sealed class TimerScheduler(ILogger log) : ICoreService, ITimerScheduler, IDisposable {
		private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(10);

		//written by whoever changes a timer, read by the worker. #960 - changesLock is the only thing guarding it, as each side
		//otherwise holds just its own timer. Taken last and held for the one queue operation, so nothing waits for another
		//lock inside it (#17, #798).
		private SimpleQueue<Timer> changes = new SimpleQueue<Timer>();
		private readonly object changesLock = new object();

		private readonly TimerPriorityQueue priorityQueue = new TimerPriorityQueue();
		private Thread timerThread;
		private volatile bool stopping;
		private bool disposed;

		//#1188 - Clear() with the worker running bumps this instead of touching priorityQueue, which only the worker touches
		//once it runs. Its heap belongs to seenGeneration, which only it reads and writes.
		private volatile int generation;
		private int seenGeneration;

		private Timer currentTimer;

		//#1194 - a round of due timers stops after this long and lets the next round take in new and re-armed timers first,
		//so an overloaded world slows down instead of starving them behind the whole backlog
		private static readonly long roundBudgetTicks = System.Diagnostics.Stopwatch.Frequency / 50; //20 ms

		public void Init() => ObjectDisposedException.ThrowIf(this.disposed, this);

		/// <summary>Whether Stop has been called. For tests.</summary>
		internal bool StopRequested => this.stopping;

		/// <summary>Whether the worker is alive. For tests.</summary>
		internal bool WorkerIsAlive => this.timerThread?.IsAlive == true;

		/// <summary>How many timers the worker has taken in. For tests; read without the worker's synchronization.</summary>
		internal int ScheduledCount => this.priorityQueue.Count;

		/// <summary>#1452 - for tests: how many changes wait for the timer thread.</summary>
		internal int PendingChangesCount {
			get {
				lock (this.changesLock) {
					return this.changes.Count;
				}
			}
		}

		public void StartDispatch() {
			ObjectDisposedException.ThrowIf(this.disposed, this);
			if (this.stopping) throw new InvalidOperationException("The timer worker has been stopped.");
			if (this.timerThread != null) throw new InvalidOperationException("The timer worker is already running.");

			this.timerThread = new Thread(this.TimerThread) { IsBackground = true, Name = "Timers" };
			this.timerThread.Start();
		}

		public void Stop() {
			// A callback stopping its own worker just lets the worker see the flag after it returns.
			Thread worker = this.timerThread;
			bool join = (worker != null) && (worker != Thread.CurrentThread) && worker.IsAlive;
			if (join && Monitor.IsEntered(MainClass.globalLock)) {
				throw new SEBugException("The timer worker can't be stopped while holding globalLock: it may be waiting for it.");
			}

			this.stopping = true;
			if (join && !worker.Join(StopTimeout)) {
				log.WriteWarning("The timer worker didn't stop within " + StopTimeout.TotalSeconds + " s, CurrentTimer=" + this.currentTimer);
			}
		}

		public void Dispose() {
			if (this.disposed) {
				return;
			}
			try {
				this.Stop();
			} finally {
				this.disposed = true;
			}
		}

		/// <summary>Queues a changed timer for the worker. The caller holds the timer's lock and has set its
		/// isInChangesQueue flag.</summary>
		public void Changed(Timer timer) => this.QueueChange(timer);

		private void TimerThread() {
			while (!this.stopping) {
				bool cutShort;
				try {
					cutShort = this.Cycle();
				} catch (Exception e) {
					//an exception escaping here (e.g. a rethrown FatalException) ends the worker and every timer-driven
					//system with it, so it is logged before it propagates
					log.WriteFatal(LogStr.Concat(LogStr.Raw("Timer thread dying, CurrentTimer=" + this.currentTimer + ": "), LogStr.Raw(e)));
					throw;
				}
				if (cutShort) {
					continue; //#1194 - more is due: the next round takes in the changes first, then goes on, no pause
				}

				Thread.Sleep(5);
			}
		}

		/// <summary>One round; true if it stopped with timers still due (see ProcessTimingOut).</summary>
		private bool Cycle() {
			this.ProcessChanges();
			return this.ProcessTimingOut();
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
						//#798 - globalLock first, then the timer (lock order #17, see Main.cs): a packet handler holding
						//globalLock locks this timer in Timer.Delete
						long perfW0 = PerfCounters.Now(); //#1179
						lock (MainClass.globalLock) {
							long perfT0 = PerfCounters.Acquired(perfW0);
							try {
								if (this.stopping) {
									return true; //the host stopped the worker while this waited for globalLock
								}
								if (this.generation != this.seenGeneration) {
									//#1188 - the world was cleared (a recompile) while this waited for globalLock: the timer belongs
									//to the forgotten world and must not run. The next round clears the rest of the heap.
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
										//#1502 - a timer has no sender: Src is null while it runs, as for Sphere's timers (and
										//TriggerTimer), then restored for whatever runs on this thread next
										ISrc packetSrc = Globals.Src;
										Globals.SetSrc(null);
										try {
											timer.Fire();
										} catch (FatalException) {
											throw;
										} catch (Exception e) {
											log.WriteError(e);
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

		public void Clear() {
			lock (this.changesLock) {
				//#1452 - a dropped change's timer isn't queued any more, so its next re-arm or delete queues a change again.
				//The enqueuers set the flag before QueueChange (under the timer's lock), so a clear landing between the two
				//leaves it queued and flagged, or dropped and unflagged.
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
		public void LoadingFinished() {
			if (this.timerThread != null) {
				//#1187 - a recompile's reload, with the worker running: the loaded timers wait in changes for its next round, as
				//only the worker touches its heap
				log.WriteDebug("Loaded timers, the timer thread takes them in.");
				return;
			}
			log.WriteDebug("Loaded " + this.priorityQueue.Count + " timers.");

			this.ProcessChanges();
			lock (this.changesLock) {
				this.changes = new SimpleQueue<Timer>();//it could have been unnecessary big...
			}
		}
	}
}
