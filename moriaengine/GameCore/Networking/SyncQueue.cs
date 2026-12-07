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
using System.Threading;
using SteamEngine.Common;

namespace SteamEngine.Networking {
	/// <summary>Runs a synchronization queue on a background worker under the global game lock.</summary>
	[SuppressMessage("Microsoft.Design", "CA1001:TypesThatOwnDisposableFieldsShouldBeDisposable"), SuppressMessage("Microsoft.Naming", "CA1711:IdentifiersShouldNotHaveIncorrectSuffix")]
	public abstract class SyncQueue {
		private Thread thread;
		internal AutoResetEvent autoResetEvent = new AutoResetEvent(false);

		private static bool enabled;

		protected SyncQueue() {
			this.thread = new Thread(this.Cycle);
			this.thread.IsBackground = true;
			this.thread.Start();
		}

		/// <summary>Waits for work and drains the queue while holding the global game lock.</summary>
		[SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes")]
		private void Cycle() {
			while (this.autoResetEvent.WaitOne()) {
				long perfW0 = PerfCounters.Now(); //#1179
				lock (MainClass.globalLock) {
					long perfT0 = PerfCounters.Acquired(perfW0);
					try {
						this.ProcessQueue();
					} catch (Exception e) { Logger.WriteError(e); }
					PerfCounters.Held(this.GetType(), perfT0);
				}
			}
		}

		protected abstract void ProcessQueue();

		public static void Enable() {
			enabled = true;
		}

		public static void Disable() {
			enabled = false;
		}

		/// <summary>Whether producers should enqueue updates: synchronization is enabled and the server is running.</summary>
		public static bool IsEnabled {
			get {
				return enabled && RunLevelManager.IsRunning;
			}
		}

		/// <summary>Drains pending item updates followed by character updates on the calling thread.</summary>
		public static void ProcessAll() {
			ItemSyncQueue.instance.ProcessQueue();
			CharSyncQueue.instance.ProcessQueue();
		}
	}
}