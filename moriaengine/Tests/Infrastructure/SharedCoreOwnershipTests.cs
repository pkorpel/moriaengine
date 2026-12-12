using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Infrastructure {
	/// <summary>#1730 - scripts/test-full.sh runs the classes directly in SteamEngine.Tests.Protocol.Core as one batch, in one
	/// dotnet test, selected by namespace. That is safe only while each of those classes uses the shared admin pair
	/// (GameServerPairCollection) or deliberately declares a dedicated one (an IClassFixture of the admin fixture; the two
	/// pairs never overlap, as collections run one at a time), and while Core.Lifecycle, whose tests start and stop their own
	/// servers, stays out. The runner reads class names from --list-tests, which it can't select for nested classes.</summary>
	public class SharedCoreOwnershipTests {
		private const string SharedNamespace = "SteamEngine.Tests.Protocol.Core";
		private const string LifecycleNamespace = SharedNamespace + ".Lifecycle";

		/// <summary>Every test class directly in the Core namespace derives from ProtocolTest and uses either the shared
		/// collection or a dedicated admin pair; no Lifecycle test class uses the shared collection; no protocol test class is
		/// nested, so the runner can select every one.</summary>
		[Fact]
		public void CoreNamespaceMatchesTheSharedCollection() {
			var problems = new List<string>();
			foreach (Type type in TestClasses()) {
				bool shared = InSharedCollection(type);
				if (type.Namespace == SharedNamespace) {
					if (!shared && !typeof(IClassFixture<GameServerPairWithAdminFixture>).IsAssignableFrom(type)) {
						problems.Add(type.FullName + " is in " + SharedNamespace + " but uses neither GameServerPairCollection nor a dedicated admin pair");
					}
					if (!typeof(ProtocolTest).IsAssignableFrom(type)) {
						problems.Add(type.FullName + " is in " + SharedNamespace + " but doesn't derive from ProtocolTest");
					}
				} else if (type.Namespace == LifecycleNamespace && shared) {
					problems.Add(type.FullName + " owns its servers (Lifecycle) but uses GameServerPairCollection");
				}
				if (type.IsNested && type.Namespace != null && type.Namespace.StartsWith("SteamEngine.Tests.Protocol", StringComparison.Ordinal)) {
					problems.Add(type.FullName + " is a nested protocol test class, which scripts/test-full.sh can't select");
				}
			}

			// The batch must not be empty, or the runner's namespace selection proves nothing.
			Assert.Contains(TestClasses(), t => t.Namespace == SharedNamespace);
			Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
		}

		/// <summary>Concrete classes of the test assembly with at least one xUnit test method, inherited or static ones included.</summary>
		private static IEnumerable<Type> TestClasses() =>
			typeof(SharedCoreOwnershipTests).Assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract && t.GetMethods(
				BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static).Any(m => m.GetCustomAttributes<FactAttribute>(true).Any()));

		/// <summary>True when the class's [Collection] names the shared admin pair's collection.</summary>
		private static bool InSharedCollection(Type type) =>
			type.GetCustomAttributesData().Any(a => a.AttributeType == typeof(CollectionAttribute)
				&& a.ConstructorArguments.Count == 1 && (a.ConstructorArguments[0].Value as string) == GameServerPairCollection.Name);
	}
}
