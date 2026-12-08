using System;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Xunit;

using SteamEngine.Tests.Protocol;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Exercises plaintext and encrypted game login against a booted AuxiliaryServer and GameCore.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class LoginHandshakeTests {
		private const string TestAccount = "protocoltest";
		private const string TestPassword = "protocoltest";
		private readonly GameServerPairFixture servers;

		public LoginHandshakeTests(GameServerPairFixture servers) {
			this.servers = servers;
		}

		[Fact]
		public void LoginThenCharacterListRoundTrip() {
			var (redirectPort, _) = WaitForServerListingAndGetRedirect();

			var game = new TestGameClient("127.0.0.1", redirectPort);
			int port = game.LocalPort;
			try {
				game.SendLogin(TestAccount, TestPassword);

				string[] characters = game.ReadCharacterList();
				Assert.Equal(5, characters.Length);
				// A fresh test account has no characters - this holds whether this run just
				// created the account or is re-logging into one from an earlier run, since
				// nothing in this test ever creates a character.
				Assert.All(characters, name => Assert.Null(name));
			} finally {
				this.DisconnectAndWait(game, port);
			}
		}

		/// <summary>A rejected game login receives its denial before the server closes the connection.</summary>
		[Fact]
		public void WrongPasswordReceivesLoginDenial() {
			var (redirectPort, _) = WaitForServerListingAndGetRedirect();
			var valid = new TestGameClient("127.0.0.1", redirectPort);
			int port = valid.LocalPort;
			try {
				valid.SendLogin(TestAccount, TestPassword);
				Assert.Equal(5, valid.ReadCharacterList().Length);

				using var rejected = new TestGameClient("127.0.0.1", redirectPort);
				rejected.SendLogin(TestAccount, "wrongpassword");
				Assert.Equal(new byte[] { (byte) LoginDeniedReason.InvalidAccountCredentials },
					rejected.ReadPacketPayload(0x82, TimeSpan.FromSeconds(10)));
			} finally {
				this.DisconnectAndWait(valid, port);
			}
		}

		/// <summary>A Twofish-encrypted game login receives an encrypted, compressed character list.</summary>
		[Fact]
		public void RealTwofishEncryptedGameLoginRoundTrips() {
			var (redirectPort, seed) = WaitForServerListingAndGetRedirect();
			var cipher = new ClientGameCipher(seed);

			var tcp = new TcpClient();
			tcp.Connect("127.0.0.1", redirectPort);
			int port = ((System.Net.IPEndPoint) tcp.Client.LocalEndPoint).Port;
			try {
				var stream = tcp.GetStream();
				stream.ReadTimeout = 15000;

				// The seed is sent unencrypted and used by both sides to initialize the cipher.
				stream.Write(seed, 0, 4);
				byte[] packet = new byte[65]; // 0x91 + 4-byte echo-seed + 30 account + 30 password
				packet[0] = 0x91;
				Array.Copy(seed, 0, packet, 1, 4);
				EncodeAsciiFixed(TestAccount, packet, 5, 30);
				EncodeAsciiFixed(TestPassword, packet, 35, 30);

				byte[] encrypted = new byte[packet.Length];
				cipher.ClientEncrypt(packet, encrypted);
				stream.Write(encrypted, 0, encrypted.Length);

				byte[] decoded = ReadOneCompressedFrame(stream, cipher);
				Assert.True(decoded.Length > 0, "Got an empty response.");
				Assert.Equal(0xA9, decoded[0]); // CharactersListOutPacket
			} finally {
				this.DisconnectAndWait(tcp, port);
			}
		}

		/// <summary>Closes a client and waits for its server-side session to detach.</summary>
		private void DisconnectAndWait(IDisposable client, int port) {
			int mark = this.servers.GameOutputSnapshot().Length;
			client.Dispose();
			Assert.True(this.servers.WaitForGameOutputSince("IP=127.0.0.1:" + port + ") closed:", mark, TimeSpan.FromSeconds(10)),
				"No server-side disconnect for port " + port);
		}

		/// <summary>
		/// GameCore announces itself to AuxiliaryServer (the thing that makes it show up in
		/// the server list) via a timer fired right as GameCore reaches "Init done." - not
		/// synchronously as part of that boot message - so immediately after the fixture's
		/// boot wait there's a brief real race before AuxiliaryServer's own server list
		/// reflects it. Retry a few times rather than guessing a fixed delay.
		/// </summary>
		private static (int port, byte[] seed) WaitForServerListingAndGetRedirect() {
			Exception lastFailure = null;
			for (int attempt = 0; attempt < 40; attempt++) {
				try {
					using (var login = new TestLoginClient("127.0.0.1", GameServerPairFixture.LoginPort)) {
						login.SendLogin(TestAccount, TestPassword);

						int serverCount = login.ReadServersList();
						if (serverCount < 1) {
							throw new InvalidOperationException("No identified game server yet (server count 0).");
						}

						login.SendServerSelect(0);
						var redirect = login.ReadRedirect();
						Assert.True(redirect.port > 0, "Expected a real port in the login redirect.");
						return redirect;
					}
				} catch (InvalidOperationException e) {
					lastFailure = e;
					Thread.Sleep(300);
				}
			}
			throw new TimeoutException("Game server never appeared in AuxiliaryServer's list.", lastFailure);
		}

		/// <summary>Decrypts bytes until one complete compressed response has been decoded.</summary>
		private static byte[] ReadOneCompressedFrame(NetworkStream stream, ClientGameCipher cipher) {
			var rawBuffer = new System.Collections.Generic.List<byte>();
			var decryptedBuffer = new System.Collections.Generic.List<byte>();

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
