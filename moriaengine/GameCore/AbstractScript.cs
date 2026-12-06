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

using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine {
	public abstract class AbstractScript : IUnloadable {

		private string defname;
		private bool unloaded;

		/// <summary>
		/// Has ClassManager construct and register every concrete script class with a public parameterless constructor,
		/// except the compiled trigger groups and speech constructed and registered by the trigger-group services.
		/// </summary>
		public static void Bootstrap() {
			// A type a SupplySubclasses delegate claims (returns true for) gets no instance from the supply below, so this
			// no-op claim keeps ClassManager from constructing and registering a second copy of each compiled trigger group.
			// Trigger groups have their own registration mechanism - see TriggerGroupCatalog and the compiled trigger group services.
			ClassManager.RegisterSupplySubclasses<CompiledTriggerGroup>(_ => true);
			// Compiled speech is constructed by the same trigger-group services.
			ClassManager.RegisterSupplySubclasses<CompiledScripts.AbstractSpeech>(_ => true);
			ClassManager.RegisterSupplySubclassInstances<AbstractScript>(null, false, false);
		}

		//register with the script catalog, under the defname and any other names an override adds.
		//Can be called multiple times without harm
		//Returns self for easier usage 
		public virtual AbstractScript Register() {
			Service<IScriptCatalog>.I.Register(this.defname, this);
			return this;
		}

		//unregister from the script catalog, and from whatever an override registered with.
		//Can be called multiple times without harm
		protected internal virtual void Unregister() {
			Service<IScriptCatalog>.I.Unregister(this.defname, this);
		}

		protected AbstractScript()
		{
			this.defname = this.InternalFirstGetDefname();
		}

		protected AbstractScript(string defname)
		{
			if (string.IsNullOrEmpty(defname)) {
				this.defname = this.InternalFirstGetDefname();
			} else {
				this.defname = defname;
			}
		}

		public virtual void Unload() {
			this.unloaded = true;
		}

		public virtual void UnUnload() {
			this.unloaded = false;
		}

		public bool IsUnloaded {
			get {
				return this.unloaded;
			}
		}

		internal void InternalSetDefname(string value) {
			this.defname = value;
		}

		public string Defname {
			get {
				return this.defname;
			}
		}

		public virtual string PrettyDefname {
			get {
				return this.defname;
			}
		}

		protected void ThrowIfUnloaded() {
			if (this.unloaded) {
				throw new UnloadedException("The " + Tools.TypeToString(this.GetType()) + " '" + LogStr.Ident(this.defname) + "' is unloaded.");
			}
		}

		protected virtual string InternalFirstGetDefname() {
			throw new SEException("This should not happen");
		}
	}
}