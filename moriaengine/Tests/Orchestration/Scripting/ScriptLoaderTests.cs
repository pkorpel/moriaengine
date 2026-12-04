using System.IO;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Orchestration.Scripting {
	/// <summary>The lifecycle of the section types registered with <see cref="ScriptLoader.RegisterScriptType(string, Persistence.LoadSection, bool)"/>.</summary>
	[Collection(EngineCollection.Name)]
	public sealed class ScriptLoaderTests {
		/// <summary>
		/// Registrations of a failed class initialization are rolled back; committed ones reach the next generation,
		/// which freezes them; unloading the scripts forgets them and allows registering again.
		/// </summary>
		[Fact]
		public void SectionRegistrationsRollBackFreezeAndAreForgotten() {
			try {
				using (ScriptLoader.BeginRegistrationAttempt()) {
					ScriptLoader.RegisterScriptType("moria_test_rolled_back", LoadNothing, false);
				}
				using (var attempt = ScriptLoader.BeginRegistrationAttempt()) {
					ScriptLoader.RegisterScriptType("moria_test_kept", LoadNothing, true);
					attempt.Commit();
				}

				var bindings = ScriptLoader.FreezeRegistrations(System.IO.Path.GetTempPath()).LegacyBindings;
				Assert.False(bindings.ContainsKey("moria_test_rolled_back"));
				Assert.True(bindings["moria_test_kept"].StartsAsScript);
				Assert.Throws<SEException>(() => ScriptLoader.RegisterScriptType("moria_test_late", LoadNothing, false));
			} finally {
				ScriptLoader.ForgetScripts();
			}

			try {
				Assert.False(ScriptLoader.FreezeRegistrations(System.IO.Path.GetTempPath()).LegacyBindings.ContainsKey("moria_test_kept"));
			} finally {
				ScriptLoader.ForgetScripts();
			}
		}

		private static IUnloadable LoadNothing(PropsSection section) => null;
	}
}
