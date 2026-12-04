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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using SteamEngine.Common;

namespace SteamEngine.Scripting {
	public abstract class ScriptHolder {
		private static ConcurrentDictionary<string, ScriptHolder> functionsByName = new ConcurrentDictionary<string, ScriptHolder>(StringComparer.OrdinalIgnoreCase);

		[ThreadStatic]
		private static List<ScriptHolder> constructingFunctions;

		private readonly string name;
		internal bool unloaded;
		internal TriggerGroup contTriggerGroup;

		internal bool lastRunSuccesful;
		internal Exception lastRunException;

		public static ScriptHolder GetFunction(string name) {
			ScriptHolder sh;
			functionsByName.TryGetValue(name, out sh);
			return sh;
		}

		protected ScriptHolder(string name) {
			if (string.IsNullOrEmpty(name)) {
				this.name = this.InternalFirstGetName();
			}
			this.name = name;
		}

		protected ScriptHolder() {
			this.name = this.InternalFirstGetName();
		}

		public string Name {
			get {
				return this.name;
			}
		}

		protected virtual string InternalFirstGetName() {
			throw new SEException("This should not happen");
		}

		internal sealed class FunctionAlreadyExistsException(string name)
			: ServerException("ScriptHolder '" + name + "' already exists; Cannot create a new one with the same name.");

		protected internal void RegisterAsFunction() {
			if (!functionsByName.TryAdd(this.name, this)) {
				throw new FunctionAlreadyExistsException(this.name);
			}
			constructingFunctions?.Add(this);
		}

		/// <summary>Tracks synchronous constructor registrations, including those made before a constructor throws.</summary>
		internal static void ConstructFunction(Action construct, List<ScriptHolder> owned) {
			var previous = constructingFunctions;
			var registered = new List<ScriptHolder>();
			constructingFunctions = registered;
			bool succeeded = false;
			try {
				construct();
				owned.AddRange(registered);
				succeeded = true;
			} finally {
				constructingFunctions = previous;
				if (!succeeded) {
					foreach (var holder in registered) {
						UnregisterFunction(holder);
					}
				}
			}
		}

		/// <summary>Removes this exact holder from the functions; another holder registered under its name stays.</summary>
		internal static void UnregisterFunction(ScriptHolder holder) {
			functionsByName.TryRemove(new KeyValuePair<string, ScriptHolder>(holder.name, holder));
		}

		/// <summary>Return enumerable containing all functions</summary>
		public static IEnumerable<ScriptHolder> AllFunctions {
			get {
				return functionsByName.Values;
			}
		}

		public abstract string Description {
			get;
		}

		public abstract object Run(object self, ScriptArgs sa);

		public object Run(object self, params object[] args) {
			return this.Run(self, new ScriptArgs(args));
		}

		public object TryRun(object self, ScriptArgs sa) {
			this.lastRunSuccesful = false;
			try {
				object retVal = this.Run(self, sa);
				this.lastRunSuccesful = true;
				return retVal;
			} catch (FatalException) {
				throw;
			} catch (Exception e) {
				this.lastRunException = e;
				this.Error(e);
			}
			return null;
		}

		public object TryRun(object self, params object[] args) {
			return this.TryRun(self, new ScriptArgs(args));
		}
		protected virtual void Error(Exception e) {
			Logger.WriteError(e);
		}

		[SuppressMessage("Microsoft.Design", "CA1024:UsePropertiesWhereAppropriate")]
		public string GetDecoratedName()
		{
			if (this.contTriggerGroup == null) {
				return this.name;
			}
			return this.contTriggerGroup.Defname + ": @" + this.name;
		}

		public virtual bool IsUnloaded {
			get {
				return false;
			}
		}
	}
}