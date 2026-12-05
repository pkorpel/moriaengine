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
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine {
	public abstract class PluginDef : AbstractDef {

		private static Dictionary<Type, Type> pluginDefTypesByPluginType = new Dictionary<Type, Type>();
		private static Dictionary<Type, Type> pluginTypesByPluginDefType = new Dictionary<Type, Type>();


		protected PluginDef(string defname, string filename, int headerLine)
			: base(defname, filename, headerLine) {
		}

		internal ScriptedTriggerGroup scriptedTriggers;

		protected abstract Plugin CreateImpl();

		public Plugin Create() {
			Plugin p = this.CreateImpl();
			p.def = this;
			return p;
		}

		public new static PluginDef GetByDefname(string defname) {
			return Service<IScriptCatalog>.I.Find(defname) as PluginDef;
		}

		//this should be typically called by the Bootstrap methods of scripted PluginDef
		public static void RegisterPluginDef(Type pluginDefType, Type pluginType) {
			Type t;
			if (pluginDefTypesByPluginType.TryGetValue(pluginDefType, out t)) {
				throw new OverrideNotAllowedException("PluginDef type " + LogStr.Ident(pluginDefType.FullName) + " already has it's Plugin type -" + t.FullName + ".");
			}
			if (pluginTypesByPluginDefType.TryGetValue(pluginType, out t)) {
				throw new OverrideNotAllowedException("Plugin type " + LogStr.Ident(pluginType.FullName) + " already has it's PluginDef type -" + t.FullName + ".");
			}

			pluginDefTypesByPluginType[pluginType] = pluginDefType;
			pluginTypesByPluginDefType[pluginDefType] = pluginType;
		}

		public override void LoadScriptLines(PropsSection ps) {
			base.LoadScriptLines(ps);

			//now do load the trigger code. 
			if (ps.TriggerCount > 0) {
				ps.HeaderName = "t__" + this.Defname + "__";
				this.scriptedTriggers = ScriptedTriggerGroup.LoadOwned(this.scriptedTriggers, ps);
			}
		}

		public override void Unload() {
			if (this.scriptedTriggers != null) {
				this.scriptedTriggers.Unload();
			}
			base.Unload();
		}

		internal static void ForgetAll() {
			pluginDefTypesByPluginType.Clear();
			pluginTypesByPluginDefType.Clear();//we can assume that inside core there are no non-abstract plugindefs
			//pluginDefTypesByName.Clear();
			//pluginDefCtors.Clear();
		}

		internal static void Init() {
		}
	}
}
