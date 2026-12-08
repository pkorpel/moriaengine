using System;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>Prevents reuse after session setup or teardown could not establish a clean world.</summary>
	internal sealed class SharedTestHealth {
		private Exception failure;

		internal void Fail(Exception error) => this.failure ??= error;

		/// <summary>Rejects subsequent work while retaining the first isolation failure as its cause.</summary>
		internal void Check() {
			if (this.failure != null) {
				throw new InvalidOperationException(
					"The shared server fixture is unusable: clean session state could not be verified.", this.failure);
			}
		}
	}
}
