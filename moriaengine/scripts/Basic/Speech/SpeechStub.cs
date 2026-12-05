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
using SteamEngine.Orchestration;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using SteamEngine.Common;
using SteamEngine.Regions;
using SteamEngine.Scripting;
using SteamEngine.Scripting.Speech;
using SteamEngine.Scripting.TriggerGroups;

namespace SteamEngine.CompiledScripts {

	/// <summary>#825 - a placeholder for one of the Erebor archive's [SPEECH] blocks that isn't ported yet. The
	/// converter writes one [SpeechStub name] per archive block (scripts/converted), keeping its real ON= patterns
	/// and the original Sphere script as comments under them, so every TSPEECH=/SPEECH= reference resolves and the
	/// speech shows on the def. It does nothing for players: when someone says a phrase matching one of its
	/// patterns, GMs near the listening NPC get a hint naming the speech, so live testing shows what is unported.
	/// A real speech of the same name (a C# AbstractSpeech like BankerSpeech, or an LScript [Speech] section)
	/// takes precedence: <see cref="SpeechStubLoader"/> registers the stub only if the name is still free.</summary>
	public sealed class SpeechStub : AbstractSpeech {
		private static readonly Dictionary<string, Regex> regexes = new Dictionary<string, Regex>(StringComparer.OrdinalIgnoreCase);

		private string[] patterns = new string[0];
		private Regex[] matchers = new Regex[0];

		internal SpeechStub(string defname)
			: base(defname) {
		}

		/// <summary>Replaces this placeholder's patterns and matchers with those in the section.</summary>
		internal void LoadTriggers(PropsSection input) {
			int n = input.TriggerCount;
			var loadedPatterns = new string[n];
			var loadedMatchers = new Regex[n];
			// Keep the pattern and its matcher at the same index to report the matched text to GMs.
			for (int i = 0; i < n; i++) {
				string pattern = input.GetTrigger(i).TriggerName;
				loadedPatterns[i] = pattern;
				loadedMatchers[i] = GetRegex(pattern);
			}
			this.patterns = loadedPatterns;
			this.matchers = loadedMatchers;
		}

		/// <summary>Clears the patterns so a listener holding this unloaded placeholder receives no hints.</summary>
		public override void Unload() {
			base.Unload();
			this.patterns = [];
			this.matchers = [];
		}

		/// <summary>The archive's ON= patterns, in order.</summary>
		public IList<string> Patterns {
			get { return Array.AsReadOnly(this.patterns); }
		}

		/// <summary>The first of this speech's patterns the utterance matches, or null.</summary>
		public string FindMatchingPattern(string speech) {
			if (speech == null) {
				return null;
			}
			speech = speech.Trim();
			for (int i = 0; i < this.matchers.Length; i++) {
				if (this.matchers[i].IsMatch(speech)) {
					return this.patterns[i];
				}
			}
			return null;
		}

		protected override SpeechResult Handle(AbstractCharacter listener, SpeechArgs speechArgs) {
			return this.TryHandle(listener, speechArgs);
		}

		protected override SpeechResult TryHandle(AbstractCharacter listener, SpeechArgs speechArgs) {
			string pattern = this.FindMatchingPattern(speechArgs.Speech);
			if (pattern != null) {
				string hint = "[unported speech " + this.Defname + " on " + listener.Name + ": " + pattern + "]";
				foreach (AbstractCharacter ch in listener.GetMap().GetPlayersInRange(listener.X, listener.Y, Conf<SpeechRangeConfiguration>.I.speechDistance)) {
					Character player = ch as Character;
					if (player != null && player.IsGM) {
						player.SysMessage(hint);
					}
				}
			}
			return SpeechResult.IgnoredOrActedUpon; //never handles it - pet commands, vendors etc. still hear it
		}

		/// <summary>Sphere's Str_Match: the pattern matches the WHOLE utterance, case-insensitively, '*' being any
		/// run of characters and '?' any one character.</summary>
		internal static Regex GetRegex(string pattern) {
			Regex regex;
			if (!regexes.TryGetValue(pattern, out regex)) {
				StringBuilder sb = new StringBuilder("^");
				foreach (char c in pattern.Trim()) {
					if (c == '*') {
						sb.Append(".*");
					} else if (c == '?') {
						sb.Append('.');
					} else {
						sb.Append(Regex.Escape(c.ToString()));
					}
				}
				sb.Append('$');
				regex = new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
				regexes[pattern] = regex;
			}
			return regex;
		}

		public override string ToString() {
			return "SpeechStub " + this.Defname;
		}

	}

	/// <summary>
	/// Loads the converted [SpeechStub] sections. Stubs are collected while the files load and registered only when
	/// loading finishes, under the names no real speech (compiled or LScript) has taken, so a stub never stands in
	/// the way of a real speech. Each stub keeps its identity across resync, as the defs hold on to it.
	/// </summary>
	public sealed class SpeechStubLoader(ITriggerGroupCatalog catalog) : IScriptService, IScriptSectionHandler {
		private readonly Dictionary<string, SpeechStub> stubs = new(StringComparer.OrdinalIgnoreCase);
		private readonly Dictionary<string, HashSet<SpeechStub>> stubsByFile = new(StringComparer.Ordinal);
		private readonly HashSet<SpeechStub> registered = [];

		public IReadOnlyCollection<string> SectionTypes { get; } = ["speechstub"];

		public bool StartsAsScript(string sectionType) => false;

		public void Init() { }

		/// <summary>Creates or refills the stub named by the section; a second section of a loaded stub's name throws.</summary>
		public void Load(string file, PropsSection section) {
			string name = section.HeaderName;
			if (this.stubs.TryGetValue(name, out var stub)) {
				if (!stub.IsUnloaded) throw new SEException("A speech stub called " + LogStr.Ident(name) + " already exists!");
			} else {
				stub = new SpeechStub(name);
				this.stubs.Add(name, stub);
			}
			stub.LoadTriggers(section);
			stub.UnUnload();

			// Remember the file, so a resync of it empties the stub first.
			if (!this.stubsByFile.TryGetValue(file, out var inFile)) {
				inFile = [];
				this.stubsByFile.Add(file, inFile);
			}
			inFile.Add(stub);
		}

		public void LoadForRecovery(string file, PropsSection section) =>
			throw new NotSupportedException("Speech stub sections are not reloaded for recovery.");

		/// <summary>Empties the stubs of a file; they stay known by name, to be refilled if the file comes back.</summary>
		public void Unload(string file) {
			if (!this.stubsByFile.Remove(file, out var inFile)) return;
			foreach (var stub in inFile) stub.Unload();
		}

		/// <summary>Withdraws every registered stub, so real speech loaded now finds its name free.</summary>
		public void LoadingStarted(ScriptLoadingRoute route) => this.Withdraw();

		/// <summary>Registers each loaded stub whose name no real speech holds.</summary>
		public void LoadingFinished(ScriptLoadingRoute route) {
			foreach (var stub in this.stubs.Values) {
				if (!stub.IsUnloaded && catalog.TryAdd(stub)) this.registered.Add(stub);
			}
		}

		/// <summary>Withdraws and empties every stub of this generation.</summary>
		public void Dispose() {
			this.Withdraw();
			foreach (var stub in this.stubs.Values) stub.Unload();
			this.stubs.Clear();
			this.stubsByFile.Clear();
		}

		private void Withdraw() {
			foreach (var stub in this.registered) catalog.Remove(stub);
			this.registered.Clear();
		}
	}
}
