using System;
using System.Collections.Generic;

namespace SteamEngine.CompiledScripts {
	/// <summary>Tracks Things created by a synchronous test probe and verifies their cleanup before fixture reuse.</summary>
	internal sealed class ThingProbeScope {
		private readonly List<Thing> things;
		private bool creationIncomplete;

		internal ThingProbeScope(int capacity = 0) => this.things = new List<Thing>(capacity);

		internal IReadOnlyList<Thing> Things => this.things;

		/// <summary>Creates a Thing at a map position and adds it to this probe's owned set.</summary>
		internal T Create<T>(ThingDef def, int x, int y, int z, byte m) where T : Thing =>
			this.Record<T>(() => def.Create(x, y, z, m));

		/// <summary>Creates a Thing at the supplied position and adds it to this probe's owned set.</summary>
		internal T Create<T>(ThingDef def, IPoint4D point) where T : Thing =>
			this.Record<T>(() => def.Create(point));

		/// <summary>Creates a Thing in or at the supplied container and adds it to this probe's owned set.</summary>
		internal T Create<T>(ThingDef def, Thing cont) where T : Thing =>
			this.Record<T>(() => def.Create(cont));

		/// <summary>Runs a Thing factory, records its result, and retains failures that may leave an untracked Thing.</summary>
		private T Record<T>(Func<Thing> factory) where T : Thing {
			Thing made;
			try {
				made = factory();
				this.things.Add(made);
			} catch {
				// A factory may register a Thing before throwing, leaving no reference to clean up; keep this state sticky.
				this.creationIncomplete = true;
				throw;
			}
			return (T) made;
		}

		/// <summary>Attempts each deletion and follow-up action, then reports whether the shared world is clean.</summary>
		internal void Finish(string marker, Func<bool> verify, params Action[] afterDeletes) {
			var errors = new List<Exception>();
			// A failed deletion must not stop later releases or the restoration.
			for (int i = this.things.Count - 1; i >= 0; i--) {
				try {
					this.things[i].Delete();
				} catch (Exception error) {
					errors.Add(error);
				}
			}
			// Run independent state restoration steps even if an earlier one fails.
			foreach (Action afterDelete in afterDeletes ?? Array.Empty<Action>()) {
				if (afterDelete != null) {
					Attempt(afterDelete, errors);
				}
			}

			// Run the scene-specific check even after a failure, but never attest to incomplete ownership.
			bool verified = false;
			Attempt(() => verified = verify(), errors);
			Console.WriteLine(marker + ": " +
				(verified && !this.creationIncomplete && this.things.TrueForAll(t => t.IsDeleted) && errors.Count == 0));
			if (errors.Count != 0) {
				throw new AggregateException("Test probe cleanup failed.", errors);
			}
		}

		/// <summary>Records a cleanup failure so the remaining steps can still run.</summary>
		private static void Attempt(Action step, List<Exception> errors) {
			try {
				step();
			} catch (Exception error) {
				errors.Add(error);
			}
		}
	}
}
