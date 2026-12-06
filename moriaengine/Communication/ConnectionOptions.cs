using System;

namespace SteamEngine.Communication {
	/// <summary>Limits queued memory per connection and optionally batches its writes.</summary>
	public sealed record ConnectionOptions {
		public int MaxPendingBytes { get; init; } = 16 * 1024 * 1024;
		public TimeSpan OutputBatchDelay { get; init; } = TimeSpan.Zero;

		/// <summary>Rejects nonpositive byte budgets and negative coalescing delays.</summary>
		internal void Validate() {
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.MaxPendingBytes);
			ArgumentOutOfRangeException.ThrowIfLessThan(this.OutputBatchDelay, TimeSpan.Zero);
		}
	}
}
