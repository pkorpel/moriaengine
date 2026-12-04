using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Orchestration.Scripting {
	/// <summary>The compatibility section handler: what each file owns, and recovery loads that no file owns.</summary>
	[Collection(EngineCollection.Name)]
	public sealed class LegacyScriptSectionHandlerTests {
		/// <summary>
		/// A section is unloaded with the file it was loaded from; a section loaded for recovery belongs to no file, and
		/// disposing the handler unloads only what files own.
		/// </summary>
		[Fact]
		public void LegacyHandlerUnloadsOnlyWhatItsFileOwns() {
			var made = new List<TestUnloadable>();
			var bindings = new Dictionary<string, LegacyScriptBinding>(StringComparer.OrdinalIgnoreCase) {
				["moria_test_section"] = new(section => {
					var unloadable = new TestUnloadable();
					made.Add(unloadable);
					return unloadable;
				}, false)
			};
			var handler = new LegacyScriptSectionHandler(new ScriptFilesLoadContext(System.IO.Path.GetTempPath(), bindings),
				new ScriptLoadingConfiguration());
			var section = Parse("[moria_test_section one]\nvalue=1\n");

			handler.Load("a.scp", section);
			handler.LoadForRecovery("b.scp", section);
			handler.Load("c.scp", section);
			handler.Unload("b.scp");
			Assert.All(made, unloadable => Assert.False(unloadable.IsUnloaded));

			handler.Unload("a.scp");
			Assert.True(made[0].IsUnloaded);
			handler.Dispose();
			Assert.True(made[2].IsUnloaded);
			Assert.False(made[1].IsUnloaded);
		}

		private static PropsSection Parse(string text) {
			using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(text)));
			return PropsFileParser.Load("test.scp", reader, _ => false, false).Single();
		}

		private sealed class TestUnloadable : IUnloadable {
			public bool IsUnloaded { get; private set; }
			public void Unload() => this.IsUnloaded = true;
		}
	}
}
