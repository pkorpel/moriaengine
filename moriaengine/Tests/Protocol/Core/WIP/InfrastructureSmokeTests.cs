using System;
using System.Net.Sockets;
using System.Threading;
using Xunit;

using SteamEngine.Tests.Protocol;

namespace SteamEngine.Tests.Protocol.Core {
	[Collection(InfrastructureSmokeCollection.Name)]
	public sealed class InfrastructureSmokeTests {
		private const string TestAccount = "protocoltest";
		private const string TestPassword = "protocoltest";

		/// <summary>Checks listing and world entry in both boot orders, including reconnect in the GameCore-first case.</summary>
		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void WorldEntryWorksWithEitherStartupOrder(bool auxiliaryStartsFirst) {
			using var servers = auxiliaryStartsFirst
				? new GameServerPairFixture()
				: GameServerPairFixture.BootWithoutAuxiliary();
			if (!auxiliaryStartsFirst) {
				Assert.DoesNotMatch(@"\b(ERROR|WARNING|CRITICAL|FATAL):", servers.GameOutputSnapshot());
				servers.StartAuxiliary();
			}
			int redirectPort = WaitForServerListingAndGetRedirectPort();
			Assert.Equal(GameServerPairFixture.GamePort, redirectPort);

			if (!auxiliaryStartsFirst) {
				servers.StopAuxiliary();
				Assert.False(servers.GameProcessHasExited);
				servers.StartAuxiliary();
				redirectPort = WaitForServerListingAndGetRedirectPort();
				Assert.Equal(GameServerPairFixture.GamePort, redirectPort);
			}

			// The packet scanner must find login confirmation and completion among other world-entry traffic.
			using var game = new TestGameClient("127.0.0.1", redirectPort);
			game.SendLogin(TestAccount, TestPassword);
			game.ReadCharacterList();
			game.SendCreateCharacter("Scanner");
			game.ReadPacketPayload(0x1B, TimeSpan.FromSeconds(10));
			game.ReadPacketPayload(0x55, TimeSpan.FromSeconds(10));
		}

		private static int WaitForServerListingAndGetRedirectPort() {
			var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
			Exception lastFailure = null;
			while (DateTime.UtcNow < deadline) {
				try {
					using var login = new TestLoginClient("127.0.0.1", GameServerPairFixture.LoginPort);
					login.SendLogin(TestAccount, TestPassword);
					if (login.ReadServersList() == 0) {
						throw new InvalidOperationException("No identified game server yet (server count 0).");
					}

					login.SendServerSelect(0);
					return login.ReadRedirect().port;
				} catch (Exception ex) when (ex is InvalidOperationException or SocketException) {
					lastFailure = ex;
					Thread.Sleep(100);
				}
			}
			throw new TimeoutException("Game server never appeared in AuxiliaryServer's list.", lastFailure);
		}
	}

	[CollectionDefinition(Name, DisableParallelization = true)]
	public sealed class InfrastructureSmokeCollection {
		public const string Name = "InfrastructureSmoke";
	}
}
