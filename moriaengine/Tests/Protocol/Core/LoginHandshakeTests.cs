using System;
using Xunit;

using SteamEngine.Tests.Protocol;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Exercises plaintext and encrypted game login against a booted AuxiliaryServer and GameCore.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class LoginHandshakeTests : ProtocolTest {
		public LoginHandshakeTests(GameServerPairWithAdminFixture fixture)
			: base(fixture) {
		}

		/// <summary>A disposable ordinary account receives exactly five empty character slots.</summary>
		[Fact]
		public void LoginThenCharacterListRoundTrip() {
			var (_, characters) = this.Scope.Connect(this.Scope.NewAccount());
			Assert.Equal(5, characters.Length);
			Assert.All(characters, name => Assert.Null(name));
		}

		/// <summary>A rejected game login receives its denial before the server closes the connection.</summary>
		[Fact]
		public void WrongPasswordReceivesLoginDenial() {
			string account = this.Scope.NewAccount();
			var (_, characters) = this.Scope.Connect(account);
			Assert.Equal(5, characters.Length);
			// Keep the successful session live while the wrong-password attempt is rejected.
			var rejected = this.Scope.OpenClient(account);
			rejected.SendLogin(account, "wrongpassword");
			Assert.Equal(new byte[] { (byte) LoginDeniedReason.InvalidAccountCredentials },
				rejected.ReadPacketPayload(0x82, TimeSpan.FromSeconds(10)));
		}

		/// <summary>A Twofish-encrypted game login receives an encrypted, compressed character list.</summary>
		[Fact]
		public void RealTwofishEncryptedGameLoginRoundTrips() {
			string account = this.Scope.NewAccount();
			var (tcp, seed) = this.Scope.OpenRawClient(account);
			var stream = tcp.GetStream();
			var cipher = TestGameClient.SendEncryptedLogin(stream, seed, account, account);
			byte[] decoded = TestGameClient.ReadOneCompressedFrame(stream, cipher);
			Assert.True(decoded.Length > 0, "Got an empty response.");
			Assert.Equal(0xA9, decoded[0]); // CharactersListOutPacket
		}

		/// <summary>An ordinary player creates a character, disconnects and rejoins that same saved slot.</summary>
		[Fact]
		public void APlayerCreatesEntersAndRejoinsTheirCharacter() {
			string account = this.Scope.NewAccount();
			var actor = this.Scope.CreateCharacter(account, "Session Player");
			uint uid = this.Scope.Uid(actor);
			Assert.Contains("max=1 gm=False linked=True",
				this.Scope.Ask(actor, ".TestSessionIdentity", "SESSION_IDENTITY:"));
			this.Scope.Disconnect(actor);

			// Reuse the account, not a second newly created character.
			var (rejoined, characters) = this.Scope.Connect(account);
			int slot = Array.IndexOf(characters, "Session Player");
			Assert.True(slot >= 0);
			rejoined.SendSelectCharacter(slot);
			rejoined.ReadPacketPayload(0x55, TimeSpan.FromSeconds(30));
			Assert.Equal(uid, this.Scope.Uid(rejoined));
			Assert.Contains("max=1 gm=False linked=True",
				this.Scope.Ask(rejoined, ".TestSessionIdentity", "SESSION_IDENTITY:"));
		}

		/// <summary>A local setup failure disposes the common login's socket without relying on a server rejection.</summary>
		[Fact]
		public void AFailedLoginSetupDisposesItsLocalSocket() {
			string account = this.Scope.NewAccount();
			var failure = new InvalidOperationException("deliberate login registration failure");
			TestGameClient failed = null;
			int mark = this.Servers.GameOutputSnapshot().Length;
			// Throw before authentication, so no server-side denial can close the local stream for us.
			Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => TestGameClient.Connect(account, account, client => {
				failed = client;
				int port = client.LocalPort;
				// Register observed detachment before the failed login can leave its socket behind.
				this.Scope.RegisterCleanup(() => TestCommands.Disconnect(this.Servers, client, port, mark));
				throw failure;
			})));
			Assert.NotNull(failed);
			Assert.Throws<ObjectDisposedException>(() => failed.SendLogin(account, account));
		}
	}
}
