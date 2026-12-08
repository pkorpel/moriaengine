using System;
using SteamEngine.Common;

namespace SteamEngine.CompiledScripts {
	/// <summary>Server-side helpers for Tests/Protocol/DeathTriggerTests.cs.</summary>
	public static class DeathTriggerTests {
		/// <summary>A trigger group cancelling @denyDeath keeps a rabbit alive through CauseDeath, with the killer as
		/// the argument and no @death; without it the rabbit dies.</summary>
		[SteamFunction]
		public static void TestDenyDeath(Character self) {
			// A denial precedes the death steps and receives the supplied killer.
			NPC rabbit = (NPC) ((NPCDef) ThingDef.GetByDefname("c_a_jackrabbit")).Create(self.X + 1, self.Y, self.Z, self.M);
			E_DenyDeathProbe.denied = 0;
			E_DenyDeathProbe.died = 0;
			E_DenyDeathProbe.hostile = 0;
			E_DenyDeathProbe.killer = null;
			rabbit.AddTriggerGroup(SingletonScript<E_DenyDeathProbe>.Instance);
			rabbit.CauseDeath((Character) self); //(Hits = 0 would call CauseDeath itself)
			bool kept = !rabbit.IsDeleted && !rabbit.Flag_Dead;
			string line = "CANCELLABLE_DENYDEATH: kept=" + kept + " asked=" + (E_DenyDeathProbe.denied == 1) +
				" killer=" + (E_DenyDeathProbe.killer == self) + " noDeath=" + (E_DenyDeathProbe.died == 0) +
				" beforeAnyStep=" + (E_DenyDeathProbe.hostile == 0);
			if (!rabbit.IsDeleted) {
				rabbit.RemoveTriggerGroup(SingletonScript<E_DenyDeathProbe>.Instance);
				rabbit.CauseDeath((Character) self);
			}
			line += " diesWithout=" + rabbit.IsDeleted;

			// A damage death names its attacker, not the command sender; a hits change given no killer names nobody.
			NPC orc = (NPC) ((NPCDef) ThingDef.GetByDefname("c_orc")).Create(self.X + 2, self.Y, self.Z, self.M);
			NPCAiTimer.Freeze(orc, 60);
			NPC hurt = (NPC) ((NPCDef) ThingDef.GetByDefname("c_a_jackrabbit")).Create(self.X + 1, self.Y + 1, self.Z, self.M);
			hurt.AddTriggerGroup(SingletonScript<E_DenyDeathProbe>.Instance); //keeps it alive, records the killer
			E_DenyDeathProbe.killer = null;
			DamageManager.CauseDamage(orc, hurt, DamageType.Irresistable, 10000);
			line += " damageNamesItsAttacker=" + (E_DenyDeathProbe.killer == orc);
			E_DenyDeathProbe.killer = self;
			Character.SetHitsBy(hurt, 0, null);
			line += " noKillerNamesNobody=" + (E_DenyDeathProbe.killer == null);

			// A nested death retains its own killer.
			NPC inner = (NPC) ((NPCDef) ThingDef.GetByDefname("c_a_jackrabbit")).Create(self.X + 2, self.Y + 1, self.Z, self.M);
			inner.AddTriggerGroup(SingletonScript<E_DenyDeathProbe>.Instance);
			E_NestedDeathProbe.inner = inner;
			hurt.RemoveTriggerGroup(SingletonScript<E_DenyDeathProbe>.Instance); //the nested probe keeps it alive instead
			hurt.AddTriggerGroup(SingletonScript<E_NestedDeathProbe>.Instance);
			E_DenyDeathProbe.killer = null;
			DamageManager.CauseDamage(orc, hurt, DamageType.Irresistable, 10000); //hurt's @denyDeath kills inner, by the setter
			line += " aNestedDeathKeepsItsOwnKiller=" + ((E_NestedDeathProbe.innerKiller == self) && (E_NestedDeathProbe.ran));

			// Remove the probes and their characters.
			hurt.RemoveTriggerGroup(SingletonScript<E_NestedDeathProbe>.Instance);
			inner.RemoveTriggerGroup(SingletonScript<E_DenyDeathProbe>.Instance);
			inner.Delete();
			hurt.RemoveTriggerGroup(SingletonScript<E_DenyDeathProbe>.Instance);
			hurt.Delete();
			orc.Delete();
			Console.WriteLine(line + " |");
		}

		/// <summary>Death ends timed effects but preserves a talent's lasting plugin.</summary>
		[SteamFunction]
		public static void TestPluginEffectsAtDeath(Character self) {
			// Attach both a talent and a timed effect to the same character.
			AbilityDef talent = AbilityDef.GetByDefname("a_cunning_bonus");
			self.SetRealAbilityPoints(talent, 1);
			PluginKey talentKey = PluginKey.Acquire("cunning_bonus"), timedKey = PluginKey.Acquire("_loopTestTimed_");
			EffectDurationPlugin timed = (EffectDurationPlugin) PluginDef.GetByDefname("p_cunning_bonus").Create();
			timed.Init(self, EffectFlag.BeneficialEffect, 1, TimeSpan.FromSeconds(60), null);
			self.AddPlugin(timedKey, timed);
			bool hadBoth = (self.GetPlugin(talentKey) != null) && (self.GetPlugin(timedKey) != null);

			// Observe each plugin's lifetime through death, then restore the character.
			self.CauseDeath(null);
			Console.WriteLine("CANCELLABLE_CHECK: talentOutlivesDeath=" + (hadBoth && (self.GetPlugin(talentKey) != null)));
			Console.WriteLine("CANCELLABLE_CHECK: effectEndsAtDeath=" + (self.GetPlugin(timedKey) == null));
			self.Resurrect();
			self.SetRealAbilityPoints(talent, 0);
			Console.WriteLine("CANCELLABLE_EFFECT_DEATH_DONE");
		}
	}

	/// <summary>@denyDeath: a probe that keeps its holder alive and counts @death.</summary>
	public partial class E_DenyDeathProbe : CompiledTriggerGroup {
		internal static int denied, died, hostile;
		internal static Character killer;

		/// <summary>Records the attributed killer and denies the death while counting the attempt.</summary>
		public TriggerResult On_DenyDeath(Character self, DenyDeathArgs args) {
			denied++;
			killer = args.killedBy;
			return TriggerResult.Cancel;
		}

		public void On_Death(Character self, Character killedBy) {
			died++;
		}

		/// <summary>The death's first step raises it: a denial must come before.</summary>
		public void On_HostileAction(Character self, Character enemy) {
			hostile++;
		}
	}

	/// <summary>On the outer victim: its @denyDeath sets another's hits to 0 (no killer given),
	/// and reads what that one's probe saw.</summary>
	public partial class E_NestedDeathProbe : CompiledTriggerGroup {
		internal static NPC inner;
		internal static Character innerKiller;
		internal static bool ran;

		/// <summary>Causes the nested victim's death and records the killer observed by its probe.</summary>
		public TriggerResult On_DenyDeath(Character self, DenyDeathArgs args) {
			ran = true;
			E_DenyDeathProbe.killer = null;
			inner.Hits = 0;
			innerKiller = E_DenyDeathProbe.killer;
			return TriggerResult.Cancel;
		}
	}
}
