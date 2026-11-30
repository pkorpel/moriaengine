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
using SteamEngine.Common;
using SteamEngine.CompiledScripts.Dialogs;
using SteamEngine.Generators.Abstractions;

namespace SteamEngine.CompiledScripts {

	[ViewableClass]
	[PluginTemplate]
	public partial class ParalyzeEffectPlugin : EffectDurationPlugin {
		public void On_Assign() {
			Character self = (Character) this.Cont;
			self.ClilocSysMessage(500111); //You are frozen and cannot move.
		}

		/// <summary>#1386 - a hold, at @denyStep (#1558; was @denyMove): before the step's collision, which would shove first.</summary>
		public TriggerResult On_DenyStep(DenyStepArgs args) {
			Character self = (Character) this.Cont;
			self.ClilocSysMessage(500111); //You are frozen and cannot move.
			args.Result = DenyResultMessages.Deny_NoMessage;
			return TriggerResult.Cancel;
		}

		protected override void EffectEndedMessage(Character cont) {
			cont.ClilocSysMessage(500007); //You are no longer frozen.
		}

		//disruption = when attacked
		protected virtual void On_Disruption() {
			this.Delete();
		}
	}

	/// <summary>#1507 - s_paralyze: Erebor has no custom effect for spell 38, so dospell_final runs its else branch,
	/// paralyze({200 300}): 20 to 30 s at random, whatever the power and nastaveni_spellduration (the power only decides
	/// whether it lands, by the resist roll).</summary>
	[ViewableClass]
	public class ParalyzeDurableSpellDef : DurableCharEffectSpellDef {
		private const int ShortestTenths = 200, LongestTenths = 300;

		public ParalyzeDurableSpellDef(string defname, string filename, int headerLine)
			: base(defname, filename, headerLine) {
		}

		protected override TimeSpan EffectDuration(SpellEffectArgs spellEffectArgs) {
			return TimeSpan.FromSeconds(Globals.dice.Next(ShortestTenths, LongestTenths + 1) / 10.0);
		}
	}

	[ViewableClass]
	[PluginDefTemplate]
	public partial class ParalyzeEffectPluginDef : EffectDurationPluginDef {
		public static readonly ParalyzeEffectPluginDef instance = (ParalyzeEffectPluginDef)
			new ParalyzeEffectPluginDef("p_paralyze", "C# scripts", -1).Register();

		private static DurableCharEffectSpellDef s_paralyze;
		public static DurableCharEffectSpellDef ParalyzeSpellDef {
			get {
				if (s_paralyze == null) {
					s_paralyze = (DurableCharEffectSpellDef) SpellDef.GetByDefname("s_paralyze");
				}
				return s_paralyze;
			}
		}


		public static bool IsParalyzed(Character target) {
			foreach (Plugin plugin in target.GetAllPlugins()) {
				if (plugin is ParalyzeEffectPlugin) {
					return true;
				}
			}
			return false;
		}

		/// <summary>#962 - paralyze_remove at strength 0: nothing here locks a paralysis stronger.</summary>
		public static void Unparalyze(Character target) {
			System.Collections.Generic.List<Plugin> plugins = new System.Collections.Generic.List<Plugin>();
			foreach (Plugin plugin in target.GetAllPlugins()) {
				if (plugin is ParalyzeEffectPlugin) {
					plugins.Add(plugin);
				}
			}
			foreach (Plugin plugin in plugins) {
				plugin.Delete();
			}
		}

		//paralyze method for general usage
		public static void Paralyze(Character target, PluginKey key, TimeSpan duration, Thing source, EffectFlag type) {
			if (target.IsImmuneToHostileEffects(source)) { //#1558 - a GM is never paralysed (a trap or a monster's freeze has no source)
				return;
			}
			type |= EffectFlag.HarmfulEffect;
			ParalyzeEffectPlugin plugin = (ParalyzeEffectPlugin) instance.Create();
			plugin.Init(source, type, 1, duration, ParalyzeSpellDef);
			target.AddPlugin(key, plugin);
		}

		public static void Paralyze(Character target, PluginKey key, TimeSpan duration) {
			Paralyze(target, key, duration, null, EffectFlag.HarmfulEffect | EffectFlag.FromTrap);
		}

		[SteamFunction]
		public static void Paralyze(Character target, ScriptArgs sa) {
			PluginKey key = (PluginKey) sa.Argv[0];
			TimeSpan duration;
			object argv1 = sa.Argv[1];
			if (argv1 is TimeSpan) {
				duration = (TimeSpan) argv1;
			} else {
				duration = TimeSpan.FromSeconds(ConvertTools.ToDouble(argv1));
			}
			Thing source = null;
			EffectFlag type = EffectFlag.HarmfulEffect | EffectFlag.FromTrap;
			int len = sa.Argv.Length;
			if (len > 2) {
				source = (Thing) sa.Argv[2];
				if (len > 3) {
					type = (EffectFlag) ConvertTools.ToInt64(sa.Argv[3]);
				}
			}
			Paralyze(target, key, duration, source, type);
		}
	}
}

//500111	You are frozen and cannot move.
//500007	You are no longer frozen.
//1060158	You cannot mount that while you are frozen.
//1060170	You cannot use this ability while frozen.