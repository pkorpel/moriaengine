using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting {
	/// <summary>
	/// The case-insensitive table of every named <see cref="AbstractScript"/> (defs, trigger groups, gumps, speech),
	/// published on <c>Service&lt;IScriptCatalog&gt;</c>. One script may be registered under several names.
	/// </summary>
	public interface IScriptCatalog {
		/// <summary>The script registered under <paramref name="name"/>, ignoring case, or null.</summary>
		AbstractScript Find(string name);

		/// <summary>A snapshot of the registered scripts, one entry per name, so a script with two names appears twice.</summary>
		ICollection<AbstractScript> All { get; }

		/// <summary>
		/// For services that own their scripts: registers <paramref name="script"/> under <paramref name="name"/> if the
		/// name is free. Returns true when the name maps to <paramref name="script"/> afterwards, including when it
		/// already did; false leaves the earlier script. The service removes it with <see cref="Remove"/>.
		/// </summary>
		bool TryAdd(string name, AbstractScript script);

		/// <summary>Removes <paramref name="name"/> if it maps to this exact script; returns whether it did.</summary>
		bool Remove(string name, AbstractScript script);

		/// <summary>
		/// For scripts that register themselves (<see cref="AbstractScript.Register"/>): registers <paramref name="script"/>
		/// under <paramref name="name"/> and remembers it for <see cref="ForgetAll"/>. An empty name registers nothing;
		/// registering it again is harmless; a name held by another script throws.
		/// </summary>
		void Register(string name, AbstractScript script);

		/// <summary>
		/// Removes <paramref name="name"/> if it maps to <paramref name="script"/>. An empty or free name is ignored; a name
		/// held by another script throws and stays registered.
		/// </summary>
		void Unregister(string name, AbstractScript script);

		/// <summary>
		/// Unregisters every script that registered itself, through its own <see cref="AbstractScript.Unregister"/>.
		/// Scripts added by services stay; their services remove them.
		/// </summary>
		void ForgetAll();
	}

	/// <summary>
	/// Owns the name table of the scripts. Kind-specific services add their scripts and remove them when their generation
	/// unloads; kinds without a service of their own register themselves and are forgotten together when the scripts unload.
	/// </summary>
	internal sealed class ScriptCatalog : ICoreService, IScriptCatalog, IDisposable {
		private readonly ConcurrentDictionary<string, AbstractScript> scriptsByName = new(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<AbstractScript> selfRegistered = [];
		private readonly Lock selfRegisteredLock = new();

		public void Init() { }

		public AbstractScript Find(string name) => this.scriptsByName.GetValueOrDefault(name);

		public ICollection<AbstractScript> All => this.scriptsByName.Values;

		public bool TryAdd(string name, AbstractScript script) => this.scriptsByName.GetOrAdd(name, script) == script;

		public bool Remove(string name, AbstractScript script) =>
			this.scriptsByName.TryRemove(new KeyValuePair<string, AbstractScript>(name, script));

		/// <summary>Registers a self-registering script under one of its names and remembers it for <see cref="ForgetAll"/>.</summary>
		public void Register(string name, AbstractScript script) {
			if (string.IsNullOrEmpty(name)) return;
			if (!this.TryAdd(name, script)) {
				throw new SEException("previous != this when registering AbstractScript '" + name + "'");
			}
			lock (this.selfRegisteredLock) {
				this.selfRegistered.Add(script);
			}
		}

		/// <summary>Removes one name of a script; a name held by another script throws.</summary>
		public void Unregister(string name, AbstractScript script) {
			if (string.IsNullOrEmpty(name)) return;
			if (!this.Remove(name, script) && this.Find(name) != null) {
				throw new SEException("previous != this when unregistering AbstractScript '" + name + "'");
			}
		}

		/// <summary>Lets each self-registered script unregister all its names and kind-specific entries.</summary>
		public void ForgetAll() {
			AbstractScript[] scripts;
			lock (this.selfRegisteredLock) {
				scripts = this.selfRegistered.ToArray();
				this.selfRegistered.Clear();
			}
			foreach (var script in scripts) {
				script.Unregister();
			}
		}

		/// <summary>Clears the process's remaining scripts.</summary>
		public void Dispose() {
			this.scriptsByName.Clear();
			lock (this.selfRegisteredLock) {
				this.selfRegistered.Clear();
			}
		}
	}
}
