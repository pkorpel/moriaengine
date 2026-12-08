using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Dedicated server collection retained for the gameplay titan tests.</summary>
	[CollectionDefinition(Name, DisableParallelization = true)]
	public class InfoDialogCollection : ICollectionFixture<GameServerPairFixture> {
		public const string Name = "InfoDialogPair";
	}
}
