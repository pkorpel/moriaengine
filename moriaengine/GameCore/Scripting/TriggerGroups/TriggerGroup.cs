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

using SteamEngine.Orchestration;

namespace SteamEngine.Scripting.TriggerGroups {
	/// <summary>
	/// A named set of triggers that can be attached to things, defs and other plugin holders. Trigger groups are
	/// registered by <see cref="ITriggerGroupCatalog"/> and the trigger-group services, never by their constructors.
	/// </summary>
	public abstract class TriggerGroup : AbstractScript {
		private readonly TGRemover remover;

		protected TriggerGroup() {
			this.remover = new TGRemover(this);
		}

		protected TriggerGroup(string defname)
			: base(defname) {
			this.remover = new TGRemover(this);
		}

		//the first trigger that throws an exceptions terminates the other ones that way
		public abstract object Run(object self, TriggerKey tk, ScriptArgs sa);

		//does not throw the exceptions - all triggers are run, regardless of their errorness
		public abstract object TryRun(object self, TriggerKey tk, ScriptArgs sa);

		public override string ToString() {
			return "TriggerGroup " + this.Defname;
		}

		public static TriggerGroup GetByDefname(string name) {
			return Service<IScriptCatalog>.I.Find(name) as TriggerGroup;
		}

		//operators for simulation of spherescipt-like addition/removing of events. 
		//Look at TagHolder`s Events() overloads
		public static TriggerGroup operator +(TriggerGroup tg) {
			return tg;
		}

		public static TGRemover operator -(TriggerGroup tg) {
			return tg.remover;
		}
	}

	public class TGRemover {
		private readonly TriggerGroup tg;

		public TGRemover(TriggerGroup tg) {
			this.tg = tg;
		}

		public TriggerGroup TG {
			get {
				return this.tg;
			}
		} 

	}
}
