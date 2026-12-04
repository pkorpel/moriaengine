/*
	This program is free software; you can redistribute it and/or modify
	it under the terms of the GNU General Public License as published by
	the Free Software Foundation; either version 2 of the License, or
	(at your option) any later version.

	This program is distributed in the hope that it will be useful,
	but WITHOUT ANY WARRANTY; without even the implied warranty of
	MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
	GNU General Public License for more details.

	You should have received a copy of the GNU General Public License
	along with this program; if not, write to the Free Software
	Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA  02111-1307  USA
	Or visit http://www.gnu.org/copyleft/gpl.html
*/

using System;
using System.Diagnostics.CodeAnalysis;
using SteamEngine.Common;
using SteamEngine.Persistence;

namespace SteamEngine.Timers {

	public abstract class Timer : IDeletable {
		//the one scheduler every timer queues its changes to
		internal static readonly TimerScheduler scheduler = new TimerScheduler();

		internal bool isDeleted; //the scheduler's, as are isInChangesQueue and period; do not touch
		internal bool isInChangesQueue;

		internal int index = -1; //index in the Priorityqueue. do not touch!
		internal TimeSpan fireAt = negativeOneSecond;//internal (instead of private) because of the priorityqueue. do not touch!
		//#1451 - the heap's own key: fireAt as it was when the timer thread queued it. A game thread moves fireAt in place
		//(PrivateSetFireAt) and only queues a change; ordered by fireAt itself, the heap sorted other timers against a moved
		//key until that change came, and a due timer could sit below a later one. Written only in Enqueue: by the timer
		//thread, or at a load before that thread starts.
		internal TimeSpan queuedAt;
		internal TimeSpan period = negativeOneSecond;//if this is > -1, it will be repeated.

		internal static void StartTimerThread() => scheduler.StartTimerThread();

		/// <summary>#1452 - for tests: how many changes wait for the timer thread.</summary>
		internal static int PendingChangesCount => scheduler.PendingChangesCount;

		public static Timer CurrentTimer => scheduler.CurrentTimer;

		public static void Clear() => scheduler.Clear();

		internal void Fire() => this.OnTimeout();

		protected abstract void OnTimeout();

		/// <summary>The time interval between invocations, using TimeSpan values to measure time intervals.</summary>
		/// <remarks>Specify negative one (-1) second (or any other negative number) to disable periodic signaling.</remarks>
		public TimeSpan PeriodSpan {
			get {
				TimeSpan p = this.period;
				if (p < TimeSpan.Zero) {
					return negativeOneSecond;
				}
				return p;
			}
			set {
				if (value < TimeSpan.Zero) {
					this.period = negativeOneSecond;
				} else {
					this.period = value;
					if (this.fireAt == negativeOneSecond) { //if we aren't ticking, we start.
						this.PrivateSetFireAt(Globals.TimeAsSpan + this.period);
					}
				}
			}
		}

		/// <summary>The time interval between invocations, in seconds. </summary>
		/// <remarks>Specify negative one (-1) second (or any other negative TimeSpan) to disable periodic signaling.</remarks>
		public double PeriodInSeconds {
			get {
				TimeSpan p = this.period;
				if (p < TimeSpan.Zero) {
					return -1;
				}
				return p.TotalSeconds;
			}
			set {
				if (value < 0) {
					this.period = negativeOneSecond;
				} else {
					this.period = TimeSpan.FromSeconds(value);
					if (this.fireAt == negativeOneSecond) { //if we aren't ticking, we start.
						this.PrivateSetFireAt(Globals.TimeAsSpan + this.period);
					}
				}
			}
		}

		/// <summary>The amount of time to delay before the first invoking, in seconds.</summary>
		/// <remarks>Specify negative one (-1) second (or any other negative number) to prevent the timer from starting (i.e. to pause it). Specify 0 to start the timer immediately.</remarks>
		public double DueInSeconds {
			get {
				return this.DueInSpan.TotalSeconds;
			}
			set {
				if (value < 0) {
					this.PrivateSetFireAt(negativeOneSecond);
				} else {
					this.PrivateSetFireAt(Globals.TimeAsSpan + TimeSpan.FromSeconds(value));
				}
			}
		}

		/// <summary>The amount of time to delay before the first invoking, using TimeSpan values to measure time intervals.</summary>
		/// <remarks>Specify negative one (-1) second (or any other negative TimeSpan) to prevent the timer from starting (i.e. to pause it). Specify TimeSpan.Zero to start the timer immediately.</remarks>
		public TimeSpan DueInSpan {
			get
			{
				if (this.fireAt == negativeOneSecond) {
					return negativeOneSecond;
				}
				return this.fireAt - Globals.TimeAsSpan;
			}
			set {
				if (value < TimeSpan.Zero) {
					this.PrivateSetFireAt(negativeOneSecond);
				} else {
					this.PrivateSetFireAt(Globals.TimeAsSpan + value);
				}
			}
		}

		private void PrivateSetFireAt(TimeSpan value) {
			this.ThrowIfDeleted();
			lock (this) {
				this.fireAt = value;
				if (!this.isInChangesQueue) {
					this.isInChangesQueue = true; //#1452 - before the queue, so a Clear in between leaves it consistent
					scheduler.Changed(this);
				}
			}
		}

		public virtual void Delete() {
			lock (this) {
				this.isDeleted = true;
				if (!this.isInChangesQueue) {
					this.isInChangesQueue = true; //#1452 - before the queue, so a Clear in between leaves it consistent
					scheduler.Changed(this);
				}
			}
		}

		/// <summary>Not ticking (DueInSeconds set to -1): unlike a negative DueInSeconds, which a timer overdue but not yet fired reads too.</summary>
		public bool IsPaused {
			get {
				return this.fireAt == negativeOneSecond;
			}
		}

		public bool IsDeleted {
			get {
				return this.isDeleted;
			}
		}

		protected void ThrowIfDeleted() {
			if (this.isDeleted) {
				throw new DeletedException("You can not manipulate a deleted timer (" + this + ")");
			}
		}

		[SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "Member")]
		public static readonly TimeSpan negativeOneSecond = TimeSpan.FromSeconds(-1);

		#region save/load
		internal static void StartingLoading() {
		}

		[SuppressMessage("Microsoft.Design", "CA1062:ValidateArgumentsOfPublicMethods"), Save]
		public virtual void Save(SaveStream output) {
			if (this.fireAt != negativeOneSecond) {
				output.WriteValue("fireAt", this.fireAt.Ticks);
			}
			if (this.period != negativeOneSecond) {
				output.WriteValue("period", this.period.Ticks);
			}
		}

		[LoadLine]
		public virtual void LoadLine(string filename, int line, string name, string value) {
			switch (name) {
				case "fireat":
					this.PrivateSetFireAt(TimeSpan.FromTicks(ConvertTools.ParseInt64(value)));
					break;
				case "period":
					this.period = TimeSpan.FromTicks(ConvertTools.ParseInt64(value));
					break;
			}
		}

		internal static void LoadingFinished() => scheduler.LoadingFinished();
		#endregion save/load
	}
}
