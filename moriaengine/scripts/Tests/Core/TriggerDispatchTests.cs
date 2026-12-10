using System;

namespace SteamEngine.CompiledScripts {
	/// <summary>Server-side probes for Tests/Protocol/Core/TriggerDispatchTests.cs: dispatch on real things and accounts.</summary>
	public static class TriggerDispatchTests {
		private static readonly TriggerKey testTK = TriggerKey.Acquire("testcancellable");
		private static readonly TriggerKey throwTK = TriggerKey.Acquire("testThrow");
		// Holds this actor's world probes until the administrator cleans them after disconnect.
		private static readonly TagKey probesTK = TagKey.Acquire("_cancellableTriggerProbes_");

		/// <summary>Compares both cancellable dispatches with and without the scripted cancelling group on an item and an NPC.</summary>
		[SteamFunction]
		public static void TestCancellableTrigger(Character self) {
			var ownedThings = new ThingProbeScope();
			self.SetTag(probesTK, ownedThings);
			TriggerGroup group = TriggerGroup.GetByDefname("e_test_cancellable");
			Item dagger = (Item) ThingDef.GetByDefname("i_dagger").Create(self.Backpack);
			NPC rabbit = ownedThings.Create<NPC>(ThingDef.GetByDefname("c_rabbit"), self.X + 2, self.Y, self.Z, self.M);
			Console.WriteLine("CANCELLABLE_TRIGGER: dagger=" + CancelResults(dagger, group) +
				" rabbit=" + CancelResults(rabbit, group));
		}

		/// <summary>Reports each cancellable variant before and after group attachment, e.g. <c>Continue/Cancel,Continue/Cancel</c>.</summary>
		private static string CancelResults(Thing thing, TriggerGroup group) {
			var before = thing.CancellableTrigger(testTK, null);
			var tryBefore = thing.TryCancellableTrigger(testTK, null);
			thing.AddTriggerGroup(group);
			return before + "/" + thing.CancellableTrigger(testTK, null) + "," +
				tryBefore + "/" + thing.TryCancellableTrigger(testTK, null);
		}

		/// <summary>Deletes and verifies the test's world NPC; the account scope owns the dagger.</summary>
		[SteamFunction]
		public static void TestCancellableTriggerCleanup(Character self, ScriptArgs args) {
			Character actor = Thing.UidGetCharacter(Convert.ToUInt32(args.Argv[0])) as Character;
			// An unresolved actor means its probes can no longer be found or verified.
			if (actor == null) {
				Console.WriteLine("CANCELLABLE_CLEANED: False");
				return;
			}
			var scene = (ThingProbeScope) actor.GetTag(probesTK);
			// No probes exist if setup did not reach its first allocation.
			if (scene == null) {
				Console.WriteLine("CANCELLABLE_CLEANED: True");
				return;
			}
			try {
				// Verify deletion before allowing the shared world to be reused.
				scene.Finish("CANCELLABLE_CLEANED", () => true);
			} finally {
				actor.RemoveTag(probesTK);
			}
		}

		/// <summary>Reports invocation and exception behaviour for an item and its owner's account.</summary>
		[SteamFunction]
		public static void TestThrowingTrigger(Character self) {
			TriggerGroup group = SingletonScript<E_TestThrows>.Instance;
			Item dagger = (Item) ThingDef.GetByDefname("i_dagger").Create(self.Backpack);
			dagger.AddTriggerGroup(group);
			AbstractAccount account = self.Account;
			try {
				account.AddTriggerGroup(group);
				Console.WriteLine("CANCELLABLE_THROW: item=" + ExceptionResults(dagger) +
					" account=" + ExceptionResults(account));
			} finally {
				account.RemoveTriggerGroup(group);
			}
		}

		/// <summary>Reports throws in regular/cancellable/Try/Try-cancellable order, then the handler call count.</summary>
		private static string ExceptionResults(PluginHolder holder) {
			var probe = new E_TestThrows.Probe();
			var args = new ScriptArgs(probe);
			return Throws(() => holder.Trigger(throwTK, args)) + "," +
				Throws(() => holder.CancellableTrigger(throwTK, args)) + "," +
				Throws(() => holder.TryTrigger(throwTK, args)) + "," +
				Throws(() => holder.TryCancellableTrigger(throwTK, args)) + " calls=" + probe.Calls;
		}

		/// <summary>Returns whether dispatch propagated the probe's deliberate exception, possibly wrapped.</summary>
		private static bool Throws(Action call) {
			try {
				call();
				return false;
			} catch (Exception error) {
				// Compiled dispatch can wrap the probe exception; unrelated failures must escape.
				for (Exception cause = error; cause != null; cause = cause.InnerException) {
					if (cause is E_TestThrows.ProbeException) {
						return true;
					}
				}
				throw;
			}
		}
	}

	public partial class E_TestThrows : CompiledTriggerGroup {
		internal sealed class Probe {
			internal int Calls;
		}

		internal sealed class ProbeException : Exception {
		}

		/// <summary>Records entry into the handler before throwing the deliberate probe exception.</summary>
		public void On_TestThrow(PluginHolder self, ScriptArgs args) {
			((Probe) args.Argv[0]).Calls++;
			throw new ProbeException();
		}
	}
}
