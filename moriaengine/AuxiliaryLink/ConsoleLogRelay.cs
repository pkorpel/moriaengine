using System;
using System.Collections.Generic;
using SteamEngine.Common;

namespace SteamEngine.AuxiliaryLink {
	/// <summary>
	/// Listens to the logger's console output and passes each write on to the live sink, which forwards it to
	/// AuxiliaryServer while a console wants output. Optionally it also buffers the most recent writes (up to the
	/// capacity; 0 keeps none). The buffer is not consumed: a copy of it is sent to each remote console right
	/// after that console's login to this GameCore succeeds, ahead of any later live output.
	/// </summary>
	public sealed class ConsoleLogRelay : IDisposable {
		private readonly object gate = new();
		// Null while no history is kept, so a zero capacity holds no entries or backing storage.
		private Queue<string> entries;
		private Action<string> sink;
		private int capacity;
		private bool disposed;
		private bool started;

		/// <summary>Creates a relay that doesn't listen to the logger until <see cref="Start"/>.</summary>
		public ConsoleLogRelay(int capacity) {
			ArgumentOutOfRangeException.ThrowIfNegative(capacity);
			this.capacity = capacity;
			if (capacity > 0) entries = new();
		}

		/// <summary>Applies the configured limit to the output captured before settings were available.</summary>
		public void SetCapacity(int capacity) {
			ArgumentOutOfRangeException.ThrowIfNegative(capacity);
			lock (gate) {
				ObjectDisposedException.ThrowIf(disposed, this);
				this.capacity = capacity;
				if (capacity == 0) entries = null;
				else {
					entries ??= new();
					Trim();
				}
			}
		}

		/// <summary>Subscribes to formatted console output, independently of file logging.</summary>
		public void Start() {
			lock (gate) {
				ObjectDisposedException.ThrowIf(disposed, this);
				if (started) throw new InvalidOperationException("The console log relay has already started.");
				started = true;
			}
			Logger.OnConsoleWrite += Write;
			Logger.OnConsoleWriteLine += WriteLine;
		}

		private void WriteLine(string text) => Write(text + Environment.NewLine);

		/// <summary>Retains formatted text and forwards the original fragment to the live sink, if any.</summary>
		public void Write(string text) {
			lock (gate) {
				if (disposed) return;
				if (entries != null) {
					entries.Enqueue(text);
					Trim();
				}
				sink?.Invoke(text);
			}
		}

		private void Trim() {
			while (entries.Count > capacity) entries.Dequeue();
		}

		public void SetForwarding(Action<string> live) {
			lock (gate) {
				if (!disposed) sink = live;
			}
		}

		/// <summary>
		/// Queues a snapshot between live writes without consuming it. The callback and the live sink
		/// must only enqueue work, never log or wait for network I/O.
		/// </summary>
		public void QueueSnapshot(Action<string[]> enqueue) {
			lock (gate) {
				if (!disposed) enqueue(entries?.ToArray() ?? []);
			}
		}

		/// <summary>Unsubscribes before releasing history; in-flight callbacks are safe after disposal.</summary>
		public void Dispose() {
			Logger.OnConsoleWrite -= Write;
			Logger.OnConsoleWriteLine -= WriteLine;
			lock (gate) {
				disposed = true;
				sink = null;
				entries = null;
			}
		}
	}
}
