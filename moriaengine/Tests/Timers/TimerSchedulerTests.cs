using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SteamEngine.Common;
using SteamEngine.Tests.Fixtures;
using SteamEngine.Timers;
using Xunit;
using Timer = SteamEngine.Timers.Timer;

namespace SteamEngine.Tests.Timers {
	/// <summary>The timer thread's parts that run without it: the change queue, the heap and the wake signal. The thread
	/// itself, with a real world, is covered by Protocol.TimerWorkerTests.</summary>
	[Collection(EngineCollection.Name)]
	public class TimerSchedulerTests {
		private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

		private sealed class ProbeTimer : Timer {
			protected override void OnTimeout() {
			}
		}

		/// <summary>#1452 - a recompile's Timer.Clear drops the queued changes while their timers can outlive it. Clear unflags
		/// each dropped timer, so its next re-arm and its delete each queue a change again.</summary>
		[Fact]
		public void ATimerWhoseChangeAClearDroppedQueuesItsNextChange() {
			Timer.Clear();
			try {
				// Pausing is a change without a clock; the fast tier has no timer thread, so the change stays queued.
				var timer = new ProbeTimer();
				timer.DueInSpan = TimeSpan.FromSeconds(-1);
				Assert.Equal(1, Timer.PendingChangesCount);
				Timer.Clear();
				Assert.Equal(0, Timer.PendingChangesCount);

				// A re-arm after the clear.
				timer.DueInSpan = TimeSpan.FromSeconds(-1);
				Assert.Equal(1, Timer.PendingChangesCount);

				// And a delete after another clear: Delete has its own copy of the queued check.
				Timer.Clear();
				timer.Delete();
				Assert.Equal(1, Timer.PendingChangesCount);
			} finally {
				Timer.Clear();
			}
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

		/// <summary>#1187 - the timer thread is nearly always awake, and setting an event is a system call. Signal sets the
		/// event only while the consumer sleeps, and a sleeping consumer stays blocked until signalled.</summary>
		[Fact]
		public async Task SignalSetsTheEventOnlyWhileTheConsumerSleeps() {
			var signal = new WakeSignal();
			signal.Signal(); // a new signal starts asleep
			Assert.Equal(1, signal.SetCount);
			signal.Wait();
			for (int i = 0; i < 1000; i++) {
				signal.Signal(); // awake: nothing to set
			}
			Assert.Equal(1, signal.SetCount);

			// Asleep again: the next Wait blocks until a Signal.
			signal.Sleep(() => false);
			Task waiting = Task.Run(signal.Wait);
			Assert.NotSame(waiting, await Task.WhenAny(waiting, Task.Delay(200)));
			signal.Signal();
			Assert.Equal(2, signal.SetCount);
			await waiting.WaitAsync(Limit);
		}

		/// <summary>#1187 - work can be queued after the consumer's last look and before it resets the event. Sleep checks for
		/// work after its reset, and finding some, the next Wait must not block.</summary>
		[Fact]
		public async Task SleepThatFindsWorkLeavesTheNextWaitOpen() {
			var signal = new WakeSignal();
			signal.Signal();
			signal.Wait();
			signal.Sleep(() => true);
			await Task.Run(signal.Wait).WaitAsync(Limit);
		}

		/// <summary>#1187 - the race Sleep's check guards against, run for real: the consumer goes to sleep as soon as the
		/// queue is empty, and the producer posts one item at a time, so nearly every item arrives while it goes to sleep. A
		/// lost signal leaves an item waiting for a consumer that sleeps through it.</summary>
		[Fact]
		public void NoWorkIsLostWhileTheConsumerGoesToSleep() {
			const int Items = 20000;
			const int Stop = -1;
			var signal = new WakeSignal();
			var queue = new Queue<int>();
			var taken = new SemaphoreSlim(0);
			bool HasWork() {
				lock (queue) {
					return queue.Count > 0;
				}
			}

			// The consumer: drain everything queued, then sleep, as the timer thread does.
			var consumer = new Thread(() => {
				while (true) {
					signal.Wait();
					while (true) {
						int item;
						lock (queue) {
							if (queue.Count == 0) {
								break;
							}
							item = queue.Dequeue();
						}
						if (item == Stop) {
							return;
						}
						taken.Release();
					}
					signal.Sleep(HasWork);
				}
			}) { IsBackground = true };
			consumer.Start();

			// The producer: post an item and wait until it's taken before the next. The stop item goes even on a failure, so
			// the consumer thread ends.
			try {
				for (int i = 0; i < Items; i++) {
					Post(queue, signal, i);
					Assert.True(taken.Wait(Limit), "item " + i + " waited for a consumer that slept through its signal");
				}
			} finally {
				Post(queue, signal, Stop);
			}
			Assert.True(consumer.Join(Limit), "the consumer never took the stop item");
		}

		private static void Post(Queue<int> queue, WakeSignal signal, int item) {
			lock (queue) {
				queue.Enqueue(item);
			}
			signal.Signal();
		}

		private static void TakeIn(TimerPriorityQueue heap, List<ProbeTimer> moved) {
			foreach (ProbeTimer timer in moved) {
				heap.Remove(timer);
				heap.Enqueue(timer);
			}
			moved.Clear();
		}

		private static TimeSpan Ms(int ms) {
			return TimeSpan.FromMilliseconds(ms);
		}
	}
}
