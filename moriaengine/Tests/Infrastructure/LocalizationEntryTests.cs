using System;
using System.Collections.Generic;
using System.Reflection;
using SteamEngine.Common;
using SteamEngine.LScript;
using Xunit;

namespace SteamEngine.Tests.Infrastructure {
	/// <summary>#104 - every live localization entry resolves to real text from GameText.resx and GameText.Czech.resx in each
	/// language, not the missing-entry placeholder. A compiled *Loc field renamed without its resx key, or a scripted loc entry
	/// dropped from the resx, fails here.</summary>
	public class LocalizationEntryTests {
		/// <summary>Reads every CompiledLocStringCollection subclass through Loc&lt;T&gt;.Get and every ScriptedLocResxBridge defname
		/// through LocManager.GetLoc, in each language. Fails on any entry equal to GameTextResources' missing-entry text, or when
		/// a language had nothing to check.</summary>
		[Fact]
		public void EveryLiveEntryResolvesInEveryLanguage() {
			// The placeholder comes from the real lookup, so the check follows it if it ever changes.
			string missingText = GameTextResources.GetEntry(nameof(LocalizationEntryTests) + "_NoSuchEntry", Language.English);
			var checkedPerLanguage = new int[Tools.GetEnumLength<Language>()];
			var missing = new List<string>();

			// Compiled *Loc classes, read through Loc<T> as the server reads them.
			foreach (Assembly assembly in new[] {
					typeof(LocStringCollection).Assembly,
					typeof(ScriptedLocResxBridge).Assembly,
					typeof(CompiledScripts.PerfCommands).Assembly }) {
				foreach (Type type in assembly.GetTypes()) {
					if (type.IsAbstract || !IsCompiledLocClass(type)) {
						continue;
					}
					MethodInfo get = typeof(Loc<>).MakeGenericType(type).GetMethod(nameof(Loc<CommonLoc>.Get), new[] { typeof(Language) });
					for (int i = 0; i < checkedPerLanguage.Length; i++) {
						Check(type.Name, (Language) i, (LocStringCollection) get.Invoke(null, new object[] { (Language) i }));
					}
				}
			}

			// Scripted loc entries, registered from the resx as the boot registers them.
			ScriptedLocResxBridge.RegisterAll();
			foreach (string defname in ScriptedLocResxBridge.KnownDefnames) {
				for (int i = 0; i < checkedPerLanguage.Length; i++) {
					LocStringCollection loc = LocManager.GetLoc(defname, (Language) i);
					if (loc == null) {
						missing.Add(defname + ":" + (Language) i + ":(not registered)");
						continue;
					}
					Check(defname, (Language) i, loc);
				}
			}

			// Without a nonzero count per language, an empty enumeration would pass as "nothing missing".
			Assert.True(checkedPerLanguage[(int) Language.English] > 0, "No English entries were checked.");
			Assert.True(checkedPerLanguage[(int) Language.Czech] > 0, "No Czech entries were checked.");
			Assert.True(missing.Count == 0, "Missing localization entries:" + Environment.NewLine + string.Join(Environment.NewLine, missing));

			void Check(string owner, Language language, LocStringCollection loc) {
				foreach (KeyValuePair<string, string> entry in loc) {
					checkedPerLanguage[(int) language]++;
					if (entry.Value == missingText) {
						missing.Add(owner + ":" + language + ":" + entry.Key);
					}
				}
			}
		}

		/// <summary>True when a base type of the type is a constructed CompiledLocStringCollection&lt;T&gt;.</summary>
		private static bool IsCompiledLocClass(Type type) {
			for (Type t = type.BaseType; t != null; t = t.BaseType) {
				if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(CompiledLocStringCollection<>)) {
					return true;
				}
			}
			return false;
		}
	}
}
