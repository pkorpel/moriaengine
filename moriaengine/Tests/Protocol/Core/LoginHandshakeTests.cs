using System;
using System.Net.Sockets;
using System.Text;
using Xunit;

using SteamEngine.Tests.Protocol;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Exercises plaintext and encrypted game login against a booted AuxiliaryServer and GameCore.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class LoginHandshakeTests {
		private readonly GameServerPairWithAdminFixture fixture;

		public LoginHandshakeTests(GameServerPairWithAdminFixture fixture) {
			this.fixture = fixture;
		}

		/// <summary>A disposable ordinary account receives exactly five empty character slots.</summary>
		[Fact]
		public void LoginThenCharacterListRoundTrip() {
			this.fixture.Run(scope => {
				var (_, characters) = scope.Connect(scope.NewAccount());
				Assert.Equal(5, characters.Length);
				Assert.All(characters, name => Assert.Null(name));
			});
		}

		/// <summary>A rejected game login receives its denial before the server closes the connection.</summary>
		[Fact]
		public void WrongPasswordReceivesLoginDenial() {
			this.fixture.Run(scope => {
				string account = scope.NewAccount();
				var (_, characters) = scope.Connect(account);
				Assert.Equal(5, characters.Length);
				// Keep the successful session live while the wrong-password attempt is rejected.
				var rejected = scope.OpenClient(account);
				rejected.SendLogin(account, "wrongpassword");
				Assert.Equal(new byte[] { (byte) LoginDeniedReason.InvalidAccountCredentials },
					rejected.ReadPacketPayload(0x82, TimeSpan.FromSeconds(10)));
			});
		}

		/// <summary>A Twofish-encrypted game login receives an encrypted, compressed character list.</summary>
		[Fact]
		public void RealTwofishEncryptedGameLoginRoundTrips() {
			this.fixture.Run(scope => {
				string account = scope.NewAccount();
				var (tcp, seed) = scope.OpenRawClient(account);
				var cipher = new ClientGameCipher(seed);
				var stream = tcp.GetStream();
				stream.ReadTimeout = 15000;

				// The seed is sent unencrypted and used by both sides to initialize the cipher.
				stream.Write(seed, 0, 4);
				byte[] packet = new byte[65]; // 0x91 + 4-byte echo-seed + 30 account + 30 password
				packet[0] = 0x91;
				Array.Copy(seed, 0, packet, 1, 4);
				EncodeAsciiFixed(account, packet, 5, 30);
				EncodeAsciiFixed(account, packet, 35, 30);

				byte[] encrypted = new byte[packet.Length];
				cipher.ClientEncrypt(packet, encrypted);
				stream.Write(encrypted, 0, encrypted.Length);

				byte[] decoded = ReadOneCompressedFrame(stream, cipher);
				Assert.True(decoded.Length > 0, "Got an empty response.");
				Assert.Equal(0xA9, decoded[0]); // CharactersListOutPacket
			});
		}

		/// <summary>An ordinary player creates a character, disconnects and rejoins that same saved slot.</summary>
		[Fact]
		public void APlayerCreatesEntersAndRejoinsTheirCharacter() {
			this.fixture.Run(scope => {
				string account = scope.NewAccount();
				var actor = scope.CreateCharacter(account, "Session Player");
				uint uid = scope.Uid(actor);
				Assert.Contains("max=1 gm=False linked=True",
					scope.Ask(actor, ".TestSessionIdentity", "SESSION_IDENTITY:"));
				scope.Disconnect(actor);

				// Reuse the account, not a second newly created character.
				var (rejoined, characters) = scope.Connect(account);
				int slot = Array.IndexOf(characters, "Session Player");
				Assert.True(slot >= 0);
				rejoined.SendSelectCharacter(slot);
				rejoined.ReadPacketPayload(0x55, TimeSpan.FromSeconds(30));
				Assert.Equal(uid, scope.Uid(rejoined));
				Assert.Contains("max=1 gm=False linked=True",
					scope.Ask(rejoined, ".TestSessionIdentity", "SESSION_IDENTITY:"));
			});
		}

		/// <summary>Failure during setup or after world entry still removes owned sessions before the next scenario.</summary>
		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void ScenarioFailureStillCleansOwnedSessions(bool enterWorld) {
			string account = null;
			var failure = new InvalidOperationException("deliberate scenario failure");
			Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => this.fixture.Run(scope => {
				account = scope.NewAccount();
				// Fail either with only a selection-screen session or with a live world character.
				if (enterWorld) {
					scope.CreateCharacter(account, "Cleanup Player");
				} else {
					scope.Connect(account);
				}
				throw failure;
			})));
			// A fresh scope must be usable and observe no account left by the failed scenario.
			this.fixture.Run(scope => Assert.Contains("exists=False", scope.Ask(scope.Admin,
				".TestSessionAccountExists \"" + account + "\"", "SESSION_ACCOUNT_EXISTS: " + account)));
		}

		/// <summary>A local setup failure disposes the common login's socket without relying on a server rejection.</summary>
		[Fact]
		public void AFailedLoginSetupDisposesItsLocalSocket() {
			this.fixture.Run(scope => {
				string account = scope.NewAccount();
				var failure = new InvalidOperationException("deliberate login registration failure");
				TestGameClient failed = null;
				var servers = this.fixture.Servers;
				int mark = servers.GameOutputSnapshot().Length;
				// Throw before authentication, so no server-side denial can close the local stream for us.
				Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => TestGameClient.Connect(account, account, client => {
					failed = client;
					int port = client.LocalPort;
					// A failed detachment must poison the scope, not become an ordinary scenario failure.
					scope.RegisterCleanup(() => TestCommands.Disconnect(servers, client, port, mark));
					throw failure;
				})));
				Assert.NotNull(failed);
				Assert.Throws<ObjectDisposedException>(() => failed.SendLogin(account, account));
			});
		}

		/// <summary>Decrypts bytes until one complete compressed response has been decoded.</summary>
		private static byte[] ReadOneCompressedFrame(NetworkStream stream, ClientGameCipher cipher) {
			var rawBuffer = new System.Collections.Generic.List<byte>();
			var decryptedBuffer = new System.Collections.Generic.List<byte>();

			// Decrypt incrementally because the Huffman frame terminator determines the response length.
			while (true) {
				int b = stream.ReadByte();
				if (b < 0) {
					throw new InvalidOperationException("Connection closed after " + rawBuffer.Count + " raw bytes, before a full frame arrived. Decrypted so far: " +
						BitConverter.ToString(decryptedBuffer.ToArray()));
				}
				rawBuffer.Add((byte) b);

				byte[] oneDecrypted = new byte[1];
				cipher.ClientDecrypt(new[] { (byte) b }, 0, oneDecrypted, 1);
				decryptedBuffer.Add(oneDecrypted[0]);

				try {
					byte[] decryptedSoFar = decryptedBuffer.ToArray();
					var (decoded, bytesConsumed) = HuffmanDecompressor.DecompressOneFrame(decryptedSoFar, 0, decryptedSoFar.Length);
					if (bytesConsumed == decryptedSoFar.Length) {
						return decoded;
					}
				} catch (InvalidOperationException) {
					// Not a complete frame yet.
				}
			}
		}

		/// <summary>Writes an ASCII string into a fixed-size, zero-terminated packet field.</summary>
		private static void EncodeAsciiFixed(string text, byte[] buffer, int offset, int fieldLength) {
			byte[] ascii = Encoding.ASCII.GetBytes(text ?? "");
			int copyLen = Math.Min(ascii.Length, fieldLength - 1);
			Array.Copy(ascii, 0, buffer, offset, copyLen);
		}
	}
}
