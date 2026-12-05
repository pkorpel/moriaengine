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

using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.LScript;

namespace SteamEngine.Scripting.TriggerGroups {
	/// <summary>
	/// A trigger group whose triggers are LScript code from a script section. The same instance is filled again when
	/// its section is reloaded, so whatever holds it sees the new triggers.
	/// </summary>
	public sealed class ScriptedTriggerGroup : TriggerGroup {
		private readonly Dictionary<TriggerKey, ScriptHolder> triggers = new Dictionary<TriggerKey, ScriptHolder>();

		internal ScriptedTriggerGroup(string defname)
			: base(defname) {
		}

		//the first trigger that throws an exceptions terminates the other ones that way
		public override object Run(object self, TriggerKey tk, ScriptArgs sa) {
			this.ThrowIfUnloaded();
			ScriptHolder sd;
			if (this.triggers.TryGetValue(tk, out sd)) {
				return sd.Run(self, sa);
			}
			return null;	//This triggerGroup does not contain that trigger
		}

		//does not throw the exceptions - all triggers are run, regardless of their errorness
		public override object TryRun(object self, TriggerKey tk, ScriptArgs sa) {
			this.ThrowIfUnloaded();
			ScriptHolder sd;
			if (this.triggers.TryGetValue(tk, out sd)) {
				return sd.TryRun(self, sa);
			}
			return null;	//This triggerGroup does not contain that trigger
		}

		/// <summary>Adds one compiled trigger; a second trigger of the same name is logged and skipped.</summary>
		private void AddTrigger(ScriptHolder sd) {
			string name = sd.Name;
			TriggerKey tk = TriggerKey.Acquire(name);
			if (this.triggers.ContainsKey(tk)) {
				Logger.WriteError("Attempted to declare triggers of the same name (" + LogStr.Ident(name) + ") in trigger-group " + LogStr.Ident(this.Defname) + "!");
				return;
			}
			sd.contTriggerGroup = this;
			this.triggers[tk] = sd;
		}

		/// <summary>
		/// Replaces the triggers with the compiled triggers of <paramref name="input"/> and marks the group loaded.
		/// A trigger that fails to compile is left out.
		/// </summary>
		internal void LoadTriggers(PropsSection input) {
			this.triggers.Clear();
			for (int i = 0, n = input.TriggerCount; i < n; i++) {
				ScriptHolder sc = new LScriptHolder(input.GetTrigger(i));
				if (!sc.unloaded) {
					this.AddTrigger(sc);
				}
			}
			this.UnUnload();
		}

		/// <summary>
		/// Loads the triggers of a def's own section into the def's trigger group: <paramref name="existing"/> when
		/// the def already has one, otherwise a new group named after the section header. The group belongs to the
		/// def and is not registered by name.
		/// </summary>
		public static ScriptedTriggerGroup LoadOwned(ScriptedTriggerGroup existing, PropsSection input) {
			ScriptedTriggerGroup group = existing ?? new ScriptedTriggerGroup(input.HeaderName);
			group.LoadTriggers(input);
			return group;
		}

		public override void Unload() {
			this.triggers.Clear();
			base.Unload();
		}
	}
}
