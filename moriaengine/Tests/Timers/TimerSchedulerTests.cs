using System;
using System.Diagnostics;
using SteamEngine.Common;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using SteamEngine.Timers;
using Xunit;
using Timer = SteamEngine.Timers.Timer;

namespace SteamEngine.Tests.Timers {
	/// <summary>The timer scheduler service and its parts: the change queue, the heap, and the worker's start, reset and stop.
	/// World-object timer persistence and recompile behavior are covered by Protocol.Core.Lifecycle.CoreSmokeTests.</summary>
	[Collection(EngineCollection.Name)]
	public class TimerSchedulerTests {
		private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

		private sealed class ProbeTimer(Action onTimeout = null) : Timer {
			protected override void OnTimeout() => onTimeout?.Invoke();
		}

		/// <summary>Starts a host owning the scheduler, which the timers reach through their usual locator.</summary>
		private static ServiceOrchestrator StartScheduler(out TimerScheduler scheduler) {
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			var host = new ServiceOrchestrator([typeof(TimerScheduler)], new RecordingLogger());
			Assert.IsType<StartupResult<SchedulerRoot>.Running>(host.Start<SchedulerRoot>(store, allCandidates: false));
			scheduler = Assert.IsType<TimerScheduler>(Service<ITimerScheduler>.I);
			return host;
		}

		private sealed record SchedulerRoot(ITimerScheduler Scheduler);

		/// <summary>#1452 - a recompile's Clear drops the queued changes while their timers can outlive it. Clear unflags
		/// each dropped timer, so its next re-arm and its delete each queue a change again.</summary>
		[Fact]
		public void ATimerWhoseChangeAClearDroppedQueuesItsNextChange() {
			// Dispatch isn't started, so each change stays queued. Pausing is a change without a clock.
			using var host = StartScheduler(out var scheduler);
			var timer = new ProbeTimer();
			timer.DueInSpan = TimeSpan.FromSeconds(-1);
			Assert.Equal(1, scheduler.PendingChangesCount);
			scheduler.Clear();
			Assert.Equal(0, scheduler.PendingChangesCount);

			// A re-arm after the clear.
			timer.DueInSpan = TimeSpan.FromSeconds(-1);
			Assert.Equal(1, scheduler.PendingChangesCount);

			// And a delete after another clear: Delete has its own copy of the queued check.
			scheduler.Clear();
			timer.Delete();
			Assert.Equal(1, scheduler.PendingChangesCount);
		}

		/// <summary>#1633 - the world loads its timers before dispatch starts. The load hands them to the heap, none runs until
		/// StartDispatch, and then they run on the worker thread.</summary>
		[Fact]
		public void TimersLoadedBeforeDispatchRunOnTheWorkerOnceItStarts() {
			using var host = StartScheduler(out var scheduler);
			using var fired = new ManualResetEventSlim();
			Thread firedOn = null;
			var timer = new ProbeTimer(() => {
				firedOn = Thread.CurrentThread;
				fired.Set();
			});
			timer.DueInSpan = TimeSpan.Zero;
			((ITimerScheduler) scheduler).LoadingFinished();
			Assert.Equal(0, scheduler.PendingChangesCount);
			Assert.Equal(1, scheduler.ScheduledCount);
			Assert.False(fired.Wait(100), "a timer ran before dispatch started");

			scheduler.StartDispatch();
			Assert.True(fired.Wait(Limit), "the started worker never ran the loaded timer");
			Assert.NotSame(Thread.CurrentThread, firedOn);
		}

		/// <summary>#1188 - a recompile clears the timers under globalLock while the worker may be waiting for that lock with
		/// an old world's due timer. That timer must not run once the lock is free, and a timer armed after the clear runs on
		/// the same worker.</summary>
		[Fact]
		public void AClearDropsADueTimerWaitingForGlobalLock() {
			using var host = StartScheduler(out var scheduler);
			scheduler.StartDispatch();
			int staleRuns = 0;
			using var freshFired = new ManualResetEventSlim();
			var stale = new ProbeTimer(() => Interlocked.Increment(ref staleRuns));
			lock (MainClass.globalLock) {
				stale.DueInSpan = TimeSpan.Zero;
				WaitUntilTakenForRunning(scheduler, stale);
				scheduler.Clear();
				new ProbeTimer(freshFired.Set).DueInSpan = TimeSpan.Zero;
			}

			Assert.True(freshFired.Wait(Limit), "a timer armed after the clear never ran");
			Assert.Equal(0, Volatile.Read(ref staleRuns));
		}

		/// <summary>#1633 - shutdown stops the worker while it may be waiting for globalLock with a due timer. Stop returns once
		/// the worker has exited, and that timer never runs.</summary>
		[Fact]
		public async Task StopKeepsADueTimerWaitingForGlobalLockFromRunning() {
			using var host = StartScheduler(out var scheduler);
			scheduler.StartDispatch();
			int runs = 0;
			var timer = new ProbeTimer(() => Interlocked.Increment(ref runs));
			Task stopped;
			lock (MainClass.globalLock) {
				timer.DueInSpan = TimeSpan.Zero;
				WaitUntilTakenForRunning(scheduler, timer);
				// Stop is refused under globalLock, so another thread stops it; it blocks until the worker exits.
				stopped = Task.Run(scheduler.Stop);
				WaitUntil(() => scheduler.StopRequested, "Stop never started");
			}

			await stopped.WaitAsync(Limit);
			Assert.Equal(0, Volatile.Read(ref runs));
		}

		/// <summary>#1633 - the worker may be waiting for globalLock, so stopping it while holding that lock would never end.
		/// Stop refuses then, and works once the lock is released.</summary>
		[Fact]
		public void StopUnderGlobalLockIsRefused() {
			var logger = new RecordingLogger();
			using var scheduler = new TimerScheduler(logger);
			scheduler.Init();
			scheduler.StartDispatch();
			lock (MainClass.globalLock) {
				Assert.Throws<SEBugException>(scheduler.Stop);
			}
			Assert.False(scheduler.StopRequested);

			scheduler.Stop();
			Assert.DoesNotContain(logger.Entries, entry => entry.Kind == LogKind.Warning);
		}

		/// <summary>#1633 - a timer queued after dispatch starts is eventually run by the worker.</summary>
		[Fact]
		public void WorkerRunsATimerQueuedAfterDispatchStarts() {
			using var host = StartScheduler(out var scheduler);
			scheduler.StartDispatch();
			using var fired = new ManualResetEventSlim();
			var timer = new ProbeTimer(fired.Set);

			timer.DueInSpan = TimeSpan.Zero;

			Assert.True(fired.Wait(Limit), "the idle worker never picked up the new timer");
		}

		/// <summary>A worker still fires a bound timer after repeated arm/delete bursts on an owner without world content.</summary>
		[Fact]
		public void WorkerRunsABoundTimerAfterBurstsOfChanges() {
			using var fired = new ManualResetEventSlim();
			using var host = StartScheduler(out var scheduler);
			scheduler.StartDispatch();
			var owner = new TagHolder();
			TimerKey key = TimerKey.Acquire("_timerSchedulerBurst");

			try {
				// Repeatedly replace a distant timer so the worker must process a sustained change queue.
				for (int round = 0; round < 3; round++) {
					// Each arm/delete pair queues a change for a distinct timer.
					for (int i = 0; i < 20000; i++) {
						owner.AddTimer(key, new CallbackBoundTimer()).DueInSeconds = 60;
						owner.DeleteTimer(key);
					}
				}

				// A one-shot callback after the bursts proves that the worker is still dispatching timers.
				owner.AddTimer(key, new CallbackBoundTimer(_ => fired.Set())).DueInSpan = TimeSpan.Zero;
				Assert.True(fired.Wait(TimeSpan.FromSeconds(15)), "the worker did not fire a bound timer after the change bursts");
				Assert.False(owner.HasTimer(key), "a fired one-shot timer remained attached to its owner");
			} finally {
				lock (MainClass.globalLock) {
					owner.DeleteTimers();
				}
			}
		}

		/// <summary>A periodic callback keeps making progress while bound timers consume more worker time than is available.</summary>
		[Fact]
		public void PeriodicBoundTimerKeepsFiringThroughAnOverload() {
			using var measurementFinished = new ManualResetEventSlim();
			using var host = StartScheduler(out var scheduler);
			var owner = new TagHolder();
			var progress = new TimerProgress();

			try {
				// These callbacks use two worker seconds of CPU per second and start at staggered times.
				for (int i = 0; i < 2000; i++) {
					var timer = owner.AddTimer(TimerKey.Acquire("_timerSchedulerFlood_" + i), new BusyBoundTimer(progress));
					timer.PeriodInSeconds = 1;
					timer.DueInSeconds = (double) i / 2000;
				}

				// A separate periodic timer records its callback gaps through the full measurement window.
				var probe = owner.AddTimer(TimerKey.Acquire("_timerSchedulerFloodProbe"),
					new ProgressBoundTimer(progress, measurementFinished, TimeSpan.FromSeconds(8)));
				probe.PeriodInSeconds = 0.1;
				probe.DueInSeconds = 0.1;
				scheduler.StartDispatch();
				Assert.True(measurementFinished.Wait(TimeSpan.FromSeconds(15)), "the overload measurement did not finish");
				Assert.True(progress.FloodFiresAtFinish >= 2000, "Expected active flood callbacks; got " + progress.FloodFiresAtFinish);
				Assert.True(progress.Fires >= 20, "Expected at least 20 probe fires; got " + progress.Fires);
				Assert.True(progress.MaxGapMilliseconds < 1000, "Longest probe gap was " + progress.MaxGapMilliseconds + " ms");
			} finally {
				lock (MainClass.globalLock) {
					owner.DeleteTimers();
				}
			}
		}

		private sealed class CallbackBoundTimer(Action<TagHolder> onTimeout = null) : BoundTimer {
			/// <summary>Invokes the callback supplied by the test when the owner-bound timer fires.</summary>
			protected override void OnTimeout(TagHolder cont) => onTimeout?.Invoke(cont);
		}

		private sealed class BusyBoundTimer(TimerProgress progress) : BoundTimer {
			/// <summary>Consumes one millisecond of worker time during each timeout.</summary>
			protected override void OnTimeout(TagHolder cont) {
				long until = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 1000;
				// Keep the worker occupied rather than yielding to other threads.
				while (Stopwatch.GetTimestamp() < until) {
				}
				progress.FloodFires++;
			}
		}

		private sealed class ProgressBoundTimer(TimerProgress progress, ManualResetEventSlim finished, TimeSpan duration) : BoundTimer {
			private readonly long startedAt = Stopwatch.GetTimestamp();
			private long lastFire;

			/// <summary>Records the callback interval and ends the periodic measurement after its duration.</summary>
			protected override void OnTimeout(TagHolder cont) {
				long now = Stopwatch.GetTimestamp();
				// Only intervals after the first callback have a previous time to compare.
				if (this.lastFire != 0) {
					progress.MaxGapTicks = Math.Max(progress.MaxGapTicks, now - this.lastFire);
				}
				this.lastFire = now;
				progress.Fires++;
				// Delete the recurring probe as it completes its measurement window.
				if (now - this.startedAt >= duration.TotalSeconds * Stopwatch.Frequency) {
					progress.FloodFiresAtFinish = progress.FloodFires;
					this.Delete();
					finished.Set();
				}
			}
		}

		private sealed class TimerProgress {
			internal int Fires;
			internal int FloodFires;
			internal int FloodFiresAtFinish;
			internal long MaxGapTicks;
			internal long MaxGapMilliseconds => MaxGapTicks * 1000 / Stopwatch.Frequency;
		}

		/// <summary>#1633 - an idle worker polls every 5 ms, so Stop joins it promptly.</summary>
		[Fact]
		public void IdleWorkerStopsPromptly() {
			var logger = new RecordingLogger();
			using var scheduler = new TimerScheduler(logger);
			scheduler.Init();
			scheduler.StartDispatch();

			scheduler.Stop();

			Assert.False(scheduler.WorkerIsAlive);
			Assert.DoesNotContain(logger.Entries, entry => entry.Kind == LogKind.Warning);
		}

		/// <summary>#1451 - a game thread moves a queued timer's fireAt in place and only queues a change, while the timer
		/// thread keeps working the heap. The heap orders by the key it queued (queuedAt), so a moved fireAt never puts a due
		/// timer below a later one. The interleavings are many, so this replays random ones from fixed seeds, and a failure
		/// names its seed.</summary>
		[Fact]
		public void MovingAQueuedTimersTimeKeepsTheHeapInOrder() {
			for (int seed = 0; seed < 200; seed++) {
				var random = new Random(seed);
				var heap = new TimerPriorityQueue();
				var queued = new List<ProbeTimer>();
				var moved = new List<ProbeTimer>(); // the change queue: moved in place, not taken in yet
				for (int i = 0; i < 40; i++) {
					var timer = new ProbeTimer();
					timer.fireAt = Ms(random.Next(1000));
					heap.Enqueue(timer);
					queued.Add(timer);
				}

				// Each step is one of the three things that touch the heap or a key, in random order.
				for (int step = 0; step < 300; step++) {
					int what = random.Next(3);
					if ((what == 0) && (queued.Count > 0)) {
						// A game thread re-arms a queued timer: fireAt moves, a change is queued.
						ProbeTimer timer = queued[random.Next(queued.Count)];
						timer.fireAt = Ms(random.Next(1000));
						if (!moved.Contains(timer)) {
							moved.Add(timer);
						}
					} else if (what == 1) {
						// The timer thread takes in the changes (ProcessChanges).
						TakeIn(heap, moved);
					} else if (heap.Count > 0) {
						// The timer thread takes the head. One with a change pending is skipped (its change puts it back);
						// any other fires and is re-armed, as a periodic timer is.
						var timer = (ProbeTimer) heap.Dequeue();
						if (!moved.Contains(timer)) {
							timer.fireAt = Ms(random.Next(1000));
							heap.Enqueue(timer);
						}
					}
				}

				// With every change taken in, the heap must hand the timers out in time order.
				TakeIn(heap, moved);
				TimeSpan last = TimeSpan.MinValue;
				int count = heap.Count;
				for (int i = 0; i < count; i++) {
					Timer next = heap.Dequeue();
					Assert.True(next.fireAt >= last, "seed " + seed + ": a timer due at " + next.fireAt.TotalMilliseconds +
						" ms came out after one due at " + last.TotalMilliseconds + " ms");
					last = next.fireAt;
				}
			}
		}

		private static void TakeIn(TimerPriorityQueue heap, List<ProbeTimer> moved) {
			foreach (ProbeTimer timer in moved) {
				heap.Remove(timer);
				heap.Enqueue(timer);
			}
			moved.Clear();
		}

		/// <summary>Waits until the worker has taken a due timer out of the heap to run it, so it now waits for the
		/// globalLock the caller holds. The worker clears the timer's queued flag under the timer's lock as it moves the
		/// change into the heap, so a timer still on its way from the change queue to the heap doesn't count as taken.</summary>
		private static void WaitUntilTakenForRunning(TimerScheduler scheduler, Timer timer) {
			WaitUntil(() => {
				lock (timer) {
					return !timer.isInChangesQueue && (scheduler.PendingChangesCount == 0) && (scheduler.ScheduledCount == 0);
				}
			}, "the worker never took the timer");
		}

		private static void WaitUntil(Func<bool> condition, string failure) {
			Assert.True(SpinWait.SpinUntil(condition, Limit), failure);
		}

		private static TimeSpan Ms(int ms) {
			return TimeSpan.FromMilliseconds(ms);
		}
	}
}
