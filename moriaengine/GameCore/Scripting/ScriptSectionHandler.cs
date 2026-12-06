using System;
using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting {
	/// <summary>
	/// Base class for registrars that turn script sections into named items they own, such as functions or trigger
	/// groups, and keep each item's identity across a resync. Unloading a file only unloads its items, which stay
	/// registered, and loading the section again refills the same item, so whatever holds it sees the new contents. Disposing
	/// unregisters and unloads every item. Sections load and unload one at a time, so it needs no locking.
	/// </summary>
	/// <remarks>
	/// An owned item is <em>claimed</em> while a loaded file defines it. A second section of a claimed name is a
	/// duplicate even while the item is empty, for example after its body failed to compile; unloading the file
	/// releases the claim but keeps the item for reuse.
	/// </remarks>
	public abstract class ScriptSectionHandler<T> : IScriptService, IScriptSectionHandler where T : class {
		private readonly HashSet<T> owned = [];
		private readonly HashSet<T> claimed = [];
		private readonly Dictionary<string, List<T>> itemsByFile = new(StringComparer.Ordinal);

		public abstract IReadOnlyCollection<string> SectionTypes { get; }

		public virtual bool StartsAsScript(string sectionType) => false;

		public virtual void Init() { }

		/// <summary>The items a loaded file defines now.</summary>
		protected IReadOnlyCollection<T> Claimed => this.claimed;

		/// <summary>
		/// Loads the section into its item: the same item when this handler owns it and no loaded file claims it,
		/// otherwise a new one, registered once loaded. A name held by anything else throws, leaving that as it is.
		/// </summary>
		public virtual void Load(string file, PropsSection section) {
			string name = this.NameOf(section);
			// Reuse this handler's unclaimed item; anything else holding the name is a duplicate.
			var existing = this.Find(name);
			if (existing is T item && this.owned.Contains(item) && !this.claimed.Contains(item)) {
				this.Claim(item, file);
				this.Refill(item, section);
				return;
			}
			if (existing != null) throw this.Duplicate(name);

			// A new item is registered only once its section has loaded.
			var created = this.Create(name, section);
			if (!this.TryRegister(created)) throw this.Duplicate(name);
			this.owned.Add(created);
			this.Claim(created, file);
		}

		/// <summary>Unloads the items of <paramref name="file"/> and releases their claims; they stay registered for reuse.</summary>
		public void Unload(string file) {
			if (!this.itemsByFile.Remove(file, out var items)) return;
			foreach (var item in items) {
				this.Unload(item);
				this.claimed.Remove(item);
			}
		}

		/// <summary>These sections are never part of region recovery.</summary>
		public void LoadForRecovery(string file, PropsSection section) =>
			throw new NotSupportedException("[" + section.HeaderType + "] sections are not reloaded for recovery.");

		public virtual void LoadingStarted(ScriptLoadingRoute route) { }

		// An item removed from the scripts stays registered and empty, so using it reports that it is unloaded.
		public virtual void LoadingFinished(ScriptLoadingRoute route) { }

		/// <summary>Unregisters every owned item, then unloads them all.</summary>
		public void Dispose() {
			// Unregister first: removing a *_global group runs its @unAssign, which an emptied group can't.
			foreach (var item in this.owned) this.Unregister(item);
			foreach (var item in this.owned) this.Unload(item);
			this.owned.Clear();
			this.claimed.Clear();
			this.itemsByFile.Clear();
		}

		/// <summary>The name the section's item is registered under.</summary>
		protected virtual string NameOf(PropsSection section) => section.HeaderName;

		/// <summary>Whatever is registered under <paramref name="name"/>, by this handler or anyone else, or null.</summary>
		protected abstract object Find(string name);

		/// <summary>A new item loaded from <paramref name="section"/>, not registered yet.</summary>
		protected abstract T Create(string name, PropsSection section);

		/// <summary>Loads <paramref name="section"/> into an unloaded <paramref name="item"/>, marking it loaded.</summary>
		protected abstract void Refill(T item, PropsSection section);

		/// <summary>Registers a new item; false if its name is taken.</summary>
		protected abstract bool TryRegister(T item);

		/// <summary>Removes an owned item from its registry.</summary>
		protected abstract void Unregister(T item);

		/// <summary>Unloads an item while retaining its identity.</summary>
		protected abstract void Unload(T item);

		/// <summary>What a duplicate section of this kind is reported as.</summary>
		protected abstract LogStr DuplicateMessage(string name);

		/// <summary>Records <paramref name="item"/> as loaded from <paramref name="file"/>.</summary>
		private void Claim(T item, string file) {
			this.claimed.Add(item);
			if (!this.itemsByFile.TryGetValue(file, out var items)) {
				items = [];
				this.itemsByFile.Add(file, items);
			}
			items.Add(item);
		}

		private SEException Duplicate(string name) => new(this.DuplicateMessage(name));
	}
}
