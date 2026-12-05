using System;
using System.Collections.Generic;
using System.Linq;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting.TriggerGroups {
	/// <summary>The classes whose every instance runs the trigger groups named <c>*_all&lt;class&gt;s</c>.</summary>
	public enum TriggerGroupScope {
		/// <summary><c>*_allthings</c>, run by every <see cref="Thing"/>.</summary>
		Things,
		/// <summary><c>*_allitems</c>, run by every <see cref="AbstractItem"/>.</summary>
		Items,
		/// <summary><c>*_allaccounts</c>, run by every <see cref="AbstractAccount"/>.</summary>
		Accounts,
		/// <summary><c>*_allplayers</c>, run by every <see cref="AbstractCharacter"/> with an account (<see cref="Thing.IsPlayer"/>).</summary>
		Players,
		/// <summary><c>*_allnpcs</c>, run by every <see cref="AbstractCharacter"/> without an account.</summary>
		Npcs
	}

	/// <summary>
	/// Registers trigger groups in <see cref="IScriptCatalog"/> and applies their naming conventions, published on
	/// <c>Service&lt;ITriggerGroupCatalog&gt;</c>.
	/// </summary>
	public interface ITriggerGroupCatalog {
		/// <summary>
		/// Registers the group under its defname if no script has that name and applies its naming conventions;
		/// a taken name returns false and the earlier script stays.
		/// </summary>
		bool TryAdd(TriggerGroup group);

		/// <summary>Withdraws a group this catalog added: its name and its naming conventions. Any other group is left alone.</summary>
		void Remove(TriggerGroup group);

		/// <summary>The groups named <c>*_all&lt;class&gt;s</c> for <paramref name="scope"/>, in the order they were added.</summary>
		ReadOnlySpan<TriggerGroup> ForAll(TriggerGroupScope scope);

		/// <summary>Adds every <c>*_global</c> group to <see cref="Globals"/>, after the world was cleared.</summary>
		void ReAddGlobals();
	}

	/// <summary>
	/// Registers the groups the trigger-group services add in <see cref="IScriptCatalog"/>. A group's name subscribes it: <c>*_global</c> is added to
	/// <see cref="Globals"/>, and <c>*_allthings</c>, <c>*_allitems</c>, <c>*_allaccounts</c>, <c>*_allplayers</c> or
	/// <c>*_allnpcs</c> runs for every thing, item, account, player or NPC. Removing the group withdraws both.
	/// Not thread-safe: groups are added and removed one at a time while scripts load and unload.
	/// </summary>
	internal sealed class TriggerGroupCatalog(IScriptCatalog scripts) : ICoreService, ITriggerGroupCatalog, IDisposable {
		private readonly HashSet<TriggerGroup> owned = [];

		// Copy-on-write arrays, so a trigger that adds or removes a group keeps iterating the array it started with.
		private readonly TriggerGroup[][] groupsByScope = [[], [], [], [], []];
		private TriggerGroup[] globalGroups = [];

		public void Init() { }

		/// <summary>Registers the group if its name is free, then subscribes it by its name.</summary>
		public bool TryAdd(TriggerGroup group) {
			// A group already registered under its name, by this catalog or the legacy path, is a duplicate.
			if (this.owned.Contains(group) || scripts.Find(group.Defname) != null || !scripts.TryAdd(group.Defname, group)) {
				return false;
			}
			this.owned.Add(group);
			this.ApplyConventions(group, true);
			return true;
		}

		/// <summary>Unsubscribes the group and removes its name.</summary>
		public void Remove(TriggerGroup group) {
			if (!this.owned.Remove(group)) return;
			this.ApplyConventions(group, false);
			scripts.Remove(group.Defname, group);
		}

		public ReadOnlySpan<TriggerGroup> ForAll(TriggerGroupScope scope) => this.groupsByScope[(int) scope];

		/// <summary>Adds every <c>*_global</c> group to <see cref="Globals"/>; adding one it already has changes nothing.</summary>
		public void ReAddGlobals() {
			foreach (var group in this.globalGroups) {
				Globals.Instance.AddTriggerGroup(group);
			}
		}

		/// <summary>Withdraws any group still added; the services that added groups normally removed them already.</summary>
		public void Dispose() {
			foreach (var group in this.owned.ToArray()) this.Remove(group);
		}

		/// <summary>
		/// Adds <paramref name="group"/> to, or removes it from, what its name subscribes it to: <see cref="Globals"/> and
		/// the global list for <c>*_global</c>, the scope's list for <c>*_all&lt;class&gt;s</c>. Other names change nothing.
		/// </summary>
		private void ApplyConventions(TriggerGroup group, bool add) {
			string name = group.Defname;

			// *_global: the world object runs it; ReAddGlobals adds it again after the world is cleared.
			if (name.EndsWith("_global", StringComparison.OrdinalIgnoreCase)) {
				this.globalGroups = With(this.globalGroups, group, add);
				if (add) {
					Globals.Instance.AddTriggerGroup(group);
				} else {
					Globals.Instance.RemoveTriggerGroup(group);
				}
			}

			// *_all<class>s: every instance of the class runs it before its own groups.
			if (ScopeOf(name) is TriggerGroupScope scope) {
				this.groupsByScope[(int) scope] = With(this.groupsByScope[(int) scope], group, add);
			}
		}

		/// <summary>
		/// The scope a name subscribes to: <c>e_x_allthings</c> is <see cref="TriggerGroupScope.Things"/>,
		/// <c>e_x_allitems</c> is <see cref="TriggerGroupScope.Items"/>, <c>e_x_allaccounts</c> is
		/// <see cref="TriggerGroupScope.Accounts"/>, <c>e_x_allplayers</c> is <see cref="TriggerGroupScope.Players"/>,
		/// <c>e_x_allnpcs</c> is <see cref="TriggerGroupScope.Npcs"/>; any other name, such as <c>t_allpotions</c>, is null.
		/// </summary>
		private static TriggerGroupScope? ScopeOf(string name) {
			if (name.EndsWith("_allthings", StringComparison.OrdinalIgnoreCase)) return TriggerGroupScope.Things;
			if (name.EndsWith("_allitems", StringComparison.OrdinalIgnoreCase)) return TriggerGroupScope.Items;
			if (name.EndsWith("_allaccounts", StringComparison.OrdinalIgnoreCase)) return TriggerGroupScope.Accounts;
			if (name.EndsWith("_allplayers", StringComparison.OrdinalIgnoreCase)) return TriggerGroupScope.Players;
			if (name.EndsWith("_allnpcs", StringComparison.OrdinalIgnoreCase)) return TriggerGroupScope.Npcs;
			return null;
		}

		/// <summary>A copy of <paramref name="groups"/> with <paramref name="group"/> appended or removed.</summary>
		private static TriggerGroup[] With(TriggerGroup[] groups, TriggerGroup group, bool add) =>
			add ? [.. groups, group] : groups.Where(g => g != group).ToArray();
	}
}
