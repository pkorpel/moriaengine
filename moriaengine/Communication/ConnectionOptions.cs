using System;

namespace SteamEngine.Communication {
	/// <summary>Limits queued memory per connection and optionally batches its writes.</summary>
	public sealed record ConnectionOptions {
		public int MaxPendingBytes { get; init; } = 16 * 1024 * 1024;
		public TimeSpan OutputBatchDelay { get; init; } = TimeSpan.Zero;
		public TimeSpan DrainTimeout { get; init; } = TimeSpan.FromSeconds(10);

		/// <summary>Rejects nonpositive byte budgets, invalid drain timeouts and negative coalescing delays.</summary>
		internal void Validate() {
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(this.MaxPendingBytes);
			ArgumentOutOfRangeException.ThrowIfLessThan(this.OutputBatchDelay, TimeSpan.Zero);
			ArgumentOutOfRangeException.ThrowIfLessThan(this.DrainTimeout, TimeSpan.FromMilliseconds(1));
			ArgumentOutOfRangeException.ThrowIfGreaterThan(this.DrainTimeout, TimeSpan.FromMilliseconds(uint.MaxValue - 1));
		}
	}
}
