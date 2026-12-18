using System;
using SteamEngine.Orchestration;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using SteamEngine.Tests.Protocol;
using Xunit;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>
	/// Speaks the GameCore login-stage handshake just well enough to get a character list back:
	/// connect -> GameServerLoginInPacket (0x91) -> CharactersListOutPacket (0xA9).
	///
	/// Uses GameEncryption's "no encryption" fast path (the 4 bytes right after the packet ID
	/// must exactly echo the seed) the same way TestLoginClient does for the login stage - no
	/// Twofish needed. Server->client traffic here IS always Huffman-compressed though (see
	/// HuffmanDecompressor's own comment), unlike the login stage.
	/// Static helpers also support a seeded Twofish login over a caller-owned raw stream.
	/// </summary>
	internal sealed class TestGameClient : IDisposable {
		private readonly TcpClient tcp;
		private readonly NetworkStream stream;
		private readonly Queue<(byte Id, byte[] Payload)> packetQueue = new Queue<(byte, byte[])>();
		private readonly List<byte> seenIds = new List<byte>();
		/// <summary>Whether the server has opened a target cursor (0x6c) that no target sent since answers. Kept as frames are
		/// decoded, so reading the packet itself doesn't change it.</summary>
		private bool targetCursorOpen;

		/// <summary>Whether a target cursor the server opened is still unanswered, as of the frames decoded so far. Fence
		/// first (FenceWorldTraffic) to see the server's state after an action.</summary>
		internal bool TargetCursorOpen => this.targetCursorOpen;
		public int LocalPort => ((System.Net.IPEndPoint) this.tcp.Client.LocalEndPoint).Port;

		/// <summary>Default read timeout for any socket read that doesn't compute its own
		/// deadline (currently just ReadOneCompressedFrame, used by ReadCharacterList during
		/// the connect-and-create-character handshake). Real bug found and fixed here: this
		/// stream previously had NO read timeout at all until the first ReadPacketPayload call
		/// set one - a fresh client's very first read (login -> character list, before
		/// ReadPacketPayload ever runs) relied on NetworkStream's own default of
		/// Timeout.Infinite. If the server was ever slow/unresponsive during exactly that
		/// window (sandbox CPU contention, a slow boot), the read blocked forever, not just a
		/// long time - and since ConnectLoginAndCreateCharacter's own retry loop creates a
		/// brand-new TestGameClient (and so a brand-new NetworkStream) on every attempt, this
		/// same unbounded wait was re-armed on every single retry too. Confirmed as the real
		/// cause of two separate multi-minute test "hangs" this session that had no other
		/// explanation (every other wait in the test code itself was already correctly
		/// bounded).</summary>
		private const int DefaultReadTimeoutMillis = 15000;

		public TestGameClient(string host, int port) {
			ServerHealth.BeforeConnect(); //#785 - fail fast instead of retrying against a dead server pair
			this.tcp = new TcpClient();
			this.tcp.Connect(host, port);
			this.stream = this.tcp.GetStream();
			this.stream.ReadTimeout = DefaultReadTimeoutMillis;
		}

		/// <summary>Completes both login hops and returns the client with its character slots, without entering the world.</summary>
		internal static (TestGameClient Client, string[] Characters) Connect(string account, string password,
				Action<TestGameClient> register = null) {
			var (port, _) = GetRedirect(account, password);
			var client = new TestGameClient("127.0.0.1", port);
			try {
				// Owners register the socket before login can create state or fail.
				register?.Invoke(client);
				client.SendLogin(account, password);
				return (client, client.ReadCharacterList());
			} catch {
				// Failed registration or authentication cannot transfer this socket to a caller.
				client.Dispose();
				throw;
			}
		}

		/// <summary>Waits for the game-server listing and returns its port and encryption seed.</summary>
		internal static (int Port, byte[] Seed) GetRedirect(string account, string password) {
			// A just started AuxiliaryServer may not listen yet, and a ready GameCore can take a moment to appear in its list.
			DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
			while (true) {
				TestLoginClient connected;
				try {
					connected = new TestLoginClient("127.0.0.1", GameServerPairFixture.LoginPort);
				} catch (SocketException) when (DateTime.UtcNow < deadline) {
					Thread.Sleep(100);
					continue;
				}
				using var login = connected;
				login.SendLogin(account, password);
				if (login.ReadServersList() == 0) {
					if (DateTime.UtcNow >= deadline) {
						throw new TimeoutException("GameCore did not appear in the server list.");
					}
					Thread.Sleep(100);
					continue;
				}
				login.SendServerSelect(0);
				return login.ReadRedirect();
			}
		}

		/// <summary>Reads the next packet without filtering, so multi-event assertions can consume events in wire order.</summary>
		internal (byte Id, byte[] Payload) ReadPacket(TimeSpan timeout) {
			if (this.packetQueue.Count == 0) {
				this.stream.ReadTimeout = Math.Max(1, (int) timeout.TotalMilliseconds);
				try {
					this.FillQueueFromOneFrame();
				} catch (IOException e) {
					throw new TimeoutException("No complete packet arrived. Ids seen: " +
						string.Join(",", this.seenIds.ConvertAll(b => "0x" + b.ToString("x2"))), e);
				}
			}
			return this.packetQueue.Dequeue();
		}

		/// <summary>Consumes each required event once, in any arrival order, with a single bounded deadline.</summary>
		internal void ExpectPackets(params (byte Id, string Name, Func<byte[], bool> Matches)[] expected) {
			var pending = expected.ToList();
			var seen = new List<string>();
			DateTime deadline = DateTime.UtcNow.AddSeconds(15);
			while (pending.Count != 0) {
				// Consume every packet once so one expectation cannot discard another event from the same action.
				TimeSpan remaining = deadline - DateTime.UtcNow;
				if (remaining <= TimeSpan.Zero) {
					Assert.Fail("Missing: " + string.Join(", ", pending.Select(p => p.Name)) + "; seen: " + string.Join(", ", seen));
				}
				(byte id, byte[] payload) packet;
				try {
					packet = this.ReadPacket(remaining);
				} catch (TimeoutException e) {
					throw new Xunit.Sdk.XunitException("Missing: " + string.Join(", ", pending.Select(p => p.Name)) + "; " + e.Message);
				}
				seen.Add("0x" + packet.id.ToString("X2"));
				int index = pending.FindIndex(p => p.Id == packet.id && p.Matches(packet.payload));
				if (index >= 0) {
					pending.RemoveAt(index);
				}
			}
		}

		/// <summary>Checks every packet up to an ordered Unicode speech fence, failing if the fence does not arrive.</summary>
		internal void UntilSpeech(string fence, Action<byte, byte[]> check) {
			DateTime deadline = DateTime.UtcNow.AddSeconds(15);
			// Do not discard intervening world packets: callers use them to establish absence before the reply.
			while (DateTime.UtcNow < deadline) {
				var (id, payload) = this.ReadPacket(deadline - DateTime.UtcNow);
				check(id, payload);
				if (id == 0xAE && WorldPackets.Speech(payload, fence)) {
					return;
				}
			}
			Assert.Fail("Missing speech fence: " + fence);
		}

		/// <summary>
		/// Payload byte count (everything after the id byte, NOT including it) for every
		/// fixed-size outgoing packet this test harness has had to recognize so far - derived
		/// mechanically from each class's own Write() method in
		/// GameCore/Networking/OutgoingPackets.cs (sum of its EncodeByte/EncodeUShort/EncodeUInt/
		/// EncodeZeros(n)/etc. calls), not guessed. Deliberately NOT exhaustive - scenario tests
		/// that hit an id missing from this table (or from <see cref="DynamicPacketIds"/>) get a
		/// clear "add it" exception from <see cref="FillQueueFromOneFrame"/> rather than silent
		/// stream corruption, so the table grows by actual need instead of upfront guesswork.
		/// </summary>
		private static readonly Dictionary<byte, int> FixedPacketPayloadSizes = new Dictionary<byte, int> {
			{ 0x1B, 36 }, // LoginConfirmationOutPacket
			{ 0xBA, 5 }, // the quest arrow, on while tracking
			{ 0x55, 0 },  // LoginCompleteOutPacket
			{ 0x20, 18 }, // DrawGamePlayerOutPacket
			{ 0x77, 16 }, // UpdatePlayerPacket
			{ 0x72, 4 },  // SetWarModeOutPacket
			{ 0xC8, 1 },  // ClientViewRangeOutPacket
			{ 0x2d, 16 }, // MobAttributesOutPacket
			{ 0xa1, 8 },  // UpdateCurrentHealthOutPacket
			{ 0xa2, 8 },  // UpdateCurrentManaOutPacket
			{ 0xa3, 8 },  // UpdateCurrentStaminaOutPacket
			{ 0x1d, 4 },  // DeleteObjectOutPacket
			{ 0x85, 1 },  // RejectDeleteCharacterOutPacket (#1487)
			{ 0x25, 19 }, // AddItemToContainerOutPacket (#807 - a refused item going back into the pack)
			{ 0x2e, 14 }, // WornItemOutPacket
			{ 0x6c, 18 }, // TargetCursorCommandsOutPacket (server->client "pick a target" prompt)
			{ 0xBC, 2 },  // SeasonalInformationOutPacket
			{ 0x4E, 5 },  // PersonalLightLevelOutPacket
			{ 0x4f, 1 },  // OverallLightLevelOutPacket
			{ 0x82, 1 },  // LoginDeniedOutPacket
			{ 0x2c, 1 },  // ResurrectionMenuOutPacket (action byte) - sent on a real character
			              // death (Character.CauseDeath), e.g. via InfoDialogTests' own
			              // TestSetupCorpseForInfo helper killing self to produce a real corpse.
			{ 0x6E, 13 }, // CharacterAnimationOutPacket
			{ 0x54, 11 }, // PlaySoundEffectOutPacket
			{ 0x24, 6 },  // DrawContainerOutPacket (sent when a container is opened, e.g. our own backpack via SendDoubleClick)
			{ 0x22, 2 },  // CharacterMoveAcknowledgeOutPacket
			{ 0x21, 7 },  // CharMoveRejectionOutPacket
			{ 0x27, 1 },  // RejectMoveItemRequestOutPacket
			{ 0xC0, 35 }, // GraphicalEffectOutPacket (type/sourceUid/targetUid/effect/sourceX/sourceY/
			              // sourceZ/targetX/targetY/targetZ/speed/duration/unk/fixedDirection/explodes/
			              // hue/renderMode = 1+4+4+2+2+2+1+2+2+1+1+1+2+1+1+4+4 = 35)
			{ 0x23, 25 }, // DraggingOfItemOutPacket (sent on pickup, drag-to-cursor animation -
			              // payload excludes the id byte: model/zeros/amount/sourceUid/sourceX/
			              // sourceY/sourceZ/targetUid/targetX/targetY/targetZ =
			              // 2+3+2+4+2+2+1+4+2+2+1 = 25)
			{ 0xAF, 12 }, // DisplayDeathActionOutPacket (charUid/corpseUid/zeros = 4+4+4 = 12) -
			              // first hit by a combat-messages test (#447 follow-up) whose damage
			              // happened to kill the dummy NPC mid-test.
		};

		/// <summary>Wire ids whose payload is self-length-prefixed (2-byte big-endian total size,
		/// including the id byte, right after the id - DynamicLengthOutPacket's own framing).
		/// 0xBF covers every GeneralInformationOutPacket subclass (party/skills/etc. sub-commands
		/// all share that one wire id with a sub-command byte inside the payload).</summary>
		private static readonly HashSet<byte> DynamicPacketIds = new HashSet<byte> {
			0xA9, // CharactersListOutPacket
			0x86, // ResendCharactersAfterDeleteOutPacket (#1487)
			0x78, // DrawObjectOutPacket
			0xb0, // SendGumpMenuDialogPacket
			0x7C, // OpenDialogBoxPacket
			0x11, // StatusBarInfoOutPacket
			0xCC, // ClilocMessageAffixOutPacket
			0x6F, // SecureTradeOutPacket
			0x3c, // ItemsInContainerOutPacket
			0x1A, // ObjectInfoOutPacket
			0x3A, // SendSkillsOutPacket
			0x1c, // SendSpeechOutPacket
			0xAE, // UnicodeSpeechOutPacket
			0xBF, // GeneralInformationOutPacket (party, etc. - sub-command inside the payload)
			0xBD, // ClientVersionOutPacket (server requesting the client report its version)
			0x89, // CorpseClothingOutPacket (sent for a nearby corpse with equipped items - first
			      // exercised by Phase 3's real player deaths, #128)
			0xC1, // ClilocMessageOutPacket (seen alongside the #138 weapon/armor deny message -
			      // some other cliloc-based notice arrives in the same stream, not decoded here)
		};

		/// <summary>
		/// Decodes one more Huffman frame off the wire and splits it into individual packets
		/// (a single frame/TCP read can carry several packets sent back-to-back - e.g. the whole
		/// world-entry sequence), queuing each as (id, payload-without-id-byte).
		/// </summary>
		private void FillQueueFromOneFrame() {
			byte[] frame = ReadOneCompressedFrame(this.stream);
			int pos = 0;
			while (pos < frame.Length) {
				byte id = frame[pos];
				this.seenIds.Add(id);
				int payloadLen;
				if (DynamicPacketIds.Contains(id)) {
					int totalLen = (frame[pos + 1] << 8) | frame[pos + 2]; // includes the id byte itself
					payloadLen = totalLen - 1;
				} else if (FixedPacketPayloadSizes.TryGetValue(id, out int sz)) {
					payloadLen = sz;
				} else {
					throw new InvalidOperationException(
						"Unrecognized fixed-size outgoing packet 0x" + id.ToString("x2") +
						" - add its payload size to TestGameClient.FixedPacketPayloadSizes (derive it from " +
						"the class's own Write() method in GameCore/Networking/OutgoingPackets.cs).");
				}
				byte[] payload = new byte[payloadLen];
				Array.Copy(frame, pos + 1, payload, 0, payloadLen);
				if (id == 0x6c) {
					this.targetCursorOpen = payload[5] != 3; // cursor type 3 is the server cancelling it
				}
				this.packetQueue.Enqueue((id, payload));
				pos += 1 + payloadLen;
			}
		}

		/// <summary>
		/// Reads (and discards) packets off the wire until one with <paramref name="expectedId"/>
		/// arrives, returning its payload (everything after the id byte - for a dynamic packet
		/// this still includes its own 2-byte length field, same convention ReadCharacterList
		/// already uses). Throws TimeoutException, listing every id actually seen, if none arrives
		/// in time - real UO traffic during world-entry/resync is a mix of many packet types, so
		/// "nothing matched" needs to be diagnosable, not a bare timeout.
		/// </summary>
		public byte[] ReadPacketPayload(byte expectedId, TimeSpan timeout) {
			DateTime deadline = DateTime.UtcNow + timeout;
			while (true) {
				if (this.packetQueue.Count > 0) {
					var (id, payload) = this.packetQueue.Dequeue();
					if (id == expectedId) {
						return payload;
					}
					continue;
				}
				TimeSpan remaining = deadline - DateTime.UtcNow;
				if (remaining <= TimeSpan.Zero) {
					throw new TimeoutException("Did not see packet 0x" + expectedId.ToString("x2") +
						" within " + timeout + ". Ids actually seen: " +
						string.Join(",", this.seenIds.ConvertAll(b => "0x" + b.ToString("x2"))));
				}
				this.stream.ReadTimeout = Math.Max(1, (int) remaining.TotalMilliseconds);
				try {
					this.FillQueueFromOneFrame();
				} catch (IOException e) {
					throw new TimeoutException("Did not see packet 0x" + expectedId.ToString("x2") +
						" within " + timeout + ". Ids actually seen: " +
						string.Join(",", this.seenIds.ConvertAll(b => "0x" + b.ToString("x2"))), e);
				}
			}
		}

		public void SendLogin(string account, string password) {
			byte[] packet = new byte[69];
			// bytes 0-3: seed, left zero; bytes 5-8 must echo it exactly (both zero here too).
			packet[4] = 0x91;
			EncodeAsciiFixed(account, packet, 9, 30);
			EncodeAsciiFixed(password, packet, 39, 30);
			this.stream.Write(packet, 0, packet.Length);

			// A real client reports its version unprompted right after logging in (and again
			// whenever the server's own 0xbd query asks) - GameState.Version stays
			// ClientVersion.nullValue until this arrives, and PacketSequences.DelayedLoginTimer
			// (the thing that eventually sends LoginConfirmationOutPacket/0x1B) silently
			// re-schedules itself forever rather than proceeding while that's true. Sending this
			// immediately, unprompted, avoids every single scenario test needing to remember a
			// separate step just to not hang forever waiting for world-entry packets that will
			// never come.
			this.SendClientVersion("7.0.15.1");
		}

		/// <summary>Sends the seed and Twofish-encrypted game login, returning the cipher for subsequent traffic.</summary>
		internal static ClientGameCipher SendEncryptedLogin(NetworkStream stream, byte[] seed, string account, string password) {
			stream.ReadTimeout = DefaultReadTimeoutMillis;
			var cipher = new ClientGameCipher(seed);

			// The seed travels unencrypted before the login packet's opcode, echo-seed and credentials.
			stream.Write(seed, 0, 4);
			byte[] packet = new byte[65];
			packet[0] = 0x91;
			Array.Copy(seed, 0, packet, 1, 4);
			EncodeAsciiFixed(account, packet, 5, 30);
			EncodeAsciiFixed(password, packet, 35, 30);

			// Retain the cipher state so response decoding continues the same encrypted session.
			byte[] encrypted = new byte[packet.Length];
			cipher.ClientEncrypt(packet, encrypted);
			stream.Write(encrypted, 0, encrypted.Length);
			return cipher;
		}

		/// <summary>Sends ClientVersionInPacket (0xbd) - see SendLogin's own comment for why this
		/// has to happen before the server will proceed past character creation into the world.</summary>
		public void SendClientVersion(string version) {
			byte[] verBytes = Encoding.ASCII.GetBytes(version);
			byte[] packet = new byte[3 + verBytes.Length];
			packet[0] = 0xbd;
			EncodeUShortBigEndian(packet.Length, packet, 1);
			Array.Copy(verBytes, 0, packet, 3, verBytes.Length);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>Reads one Huffman-compressed frame and returns the decoded character names (nulls for empty slots).</summary>
		public string[] ReadCharacterList() {
			byte[] decoded;
			try {
				decoded = ReadOneCompressedFrame(this.stream);
			} catch (IOException e) {
				// InvalidOperationException, not TimeoutException, deliberately - every
				// existing ConnectLoginAndCreateCharacter retry loop across the test suite only
				// catches InvalidOperationException (matching the "connection closed" throw just
				// below). This conversion lives HERE, not inside ReadOneCompressedFrame itself,
				// since that method is also called via FillQueueFromOneFrame/ReadPacketPayload
				// (deep inside real test assertions, after a connection is already established)
				// - THAT path already has its own existing IOException -> TimeoutException
				// conversion that some tests explicitly assert on (Assert.Throws<TimeoutException>)
				// and must keep seeing a raw, unconverted IOException to keep working.
				throw new InvalidOperationException("Did not receive a full character-list frame within " +
					DefaultReadTimeoutMillis + "ms.", e);
			}

			if (decoded.Length < 3 || decoded[0] != 0xA9) {
				string detail = decoded.Length == 0 ? "no data" : "0x" + decoded[0].ToString("x2");
				if (decoded.Length >= 2 && decoded[0] == 0x82) {
					detail += " (LoginDeniedReason=" + decoded[1] + ")";
				}
				throw new InvalidOperationException("Expected CharactersListOutPacket (0xA9), got " + detail);
			}
			ServerHealth.MarkHealthy(); //#785 - a completed login: the server pair is fine

			const int maxCharacters = 5; // AbstractAccount.maxCharactersPerGameAccount
			var names = new string[maxCharacters];
			int pos = 3 + 1; // skip id(1) + length(2) + numOfCharacters(1)
			for (int i = 0; i < maxCharacters; i++) {
				string name = Encoding.ASCII.GetString(decoded, pos, 30).TrimEnd('\0');
				names[i] = name.Length > 0 ? name : null;
				pos += 60; // 30-byte name + 30 bytes of zeros
			}
			return names;
		}

		/// <summary>Reads one Huffman frame, optionally decrypting it, and returns its decoded bytes.
		/// Socket I/O errors propagate so login and in-world callers can apply their own exception conventions.</summary>
		internal static byte[] ReadOneCompressedFrame(NetworkStream stream, ClientGameCipher cipher = null) {
			var buffer = new List<byte>();
			var nextByte = new byte[1];

			// The Huffman terminator determines frame length, so decrypt and decode incrementally.
			while (true) {
				int b = stream.ReadByte();
				if (b < 0) {
					throw new InvalidOperationException("Connection closed after " + buffer.Count + " compressed bytes, before a full frame arrived.");
				}
				nextByte[0] = (byte) b;
				cipher?.ClientDecrypt(nextByte, 0, nextByte, 1);
				buffer.Add(nextByte[0]);

				try {
					var (decoded, bytesConsumed) = HuffmanDecompressor.DecompressOneFrame(buffer.ToArray(), 0, buffer.Count);
					if (bytesConsumed == buffer.Count) {
						return decoded;
					}
				} catch (InvalidOperationException) {
					// Not a complete frame yet - read another byte and try again.
				}
			}
		}

		/// <summary>Copies ASCII into a zero-filled fixed-width field, reserving its last byte for termination.
		/// With offset 0 and fieldLength 4: "AB" -> [41 42 00 00], "ABCD" -> [41 42 43 00],
		/// null -> [00 00 00 00] (all bytes hexadecimal).</summary>
		private static void EncodeAsciiFixed(string text, byte[] buffer, int offset, int fieldLength) {
			byte[] ascii = Encoding.ASCII.GetBytes(text ?? "");
			int copyLen = Math.Min(ascii.Length, fieldLength - 1);
			Array.Copy(ascii, 0, buffer, offset, copyLen);
		}

		/// <summary>
		/// Sends CreateCharacterInPacket (0x00, 104 bytes incl. id - see
		/// GameCore/Networking/IncomingPackets.cs's CreateCharacterInPacket.Read for the exact
		/// field layout this mirrors). Field values are the minimum that pass
		/// CreateCharacterInPacket.Handle's validation (name is letters-only; skin/hair/shirt/
		/// pants colors are each the lowest value in their accepted range; hairStyle/facialHair
		/// are 0, which skips their range checks entirely) - visual appearance doesn't matter for
		/// what this test client is for. The server synchronously logs the new character in as
		/// part of handling this packet (CreateCharacterInPacket.Handle calls
		/// state.LoginCharacter at the end), so no separate "select character" (0x5D) packet is
		/// needed.
		/// </summary>
		public void SendCreateCharacter(string charName) {
			byte[] packet = new byte[104];
			packet[0] = 0x00;
			// bytes 1-9: unknown/account block, left zero.
			EncodeAsciiFixed(charName, packet, 10, 30);
			// bytes 40-69: password, left zero (ignored by Handle).
			packet[70] = 0; // gender: male
			packet[71] = 10; // startStr
			packet[72] = 10; // startDex
			packet[73] = 10; // startInt
			// bytes 74-79: three (skillId, skillValue) pairs, left zero.
			EncodeUShortBigEndian(0x3ea, packet, 80); // skinColor - lowest accepted value
			EncodeUShortBigEndian(0, packet, 82); // hairStyle - 0 skips the range check
			EncodeUShortBigEndian(0x44e, packet, 84); // hairColor - still range-checked even with no hair
			EncodeUShortBigEndian(0, packet, 86); // facialHair - 0 skips the range check
			EncodeUShortBigEndian(0, packet, 88); // facialHairColor - 0 skips the range check
			EncodeUShortBigEndian(0, packet, 90); // locationNum - ignored by this server's f_createPlayerCharacter
			// bytes 92-99: unknown block, left zero.
			EncodeUShortBigEndian(0x02, packet, 100); // shirtColor - lowest accepted value
			EncodeUShortBigEndian(0x02, packet, 102); // pantsColor - lowest accepted value
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>
		/// Sends LoginCharacterInPacket (0x5D, fixed 73 bytes incl. opcode - see
		/// GameCore/Networking/IncomingPackets.cs's LoginCharacterInPacket.Read: SeekFromStart(67)
		/// + DecodeByte(charIndex) + SeekFromCurrent(4) = 72 content bytes after the opcode).
		/// `charIndex` is the slot in the array ReadCharacterList() returned (0-based) - selects
		/// an EXISTING character rather than creating a new one, e.g. after reconnecting post-
		/// restart. The server synchronously logs the character in as part of handling this
		/// packet (GameState.LoginCharacter), same as SendCreateCharacter's own doc comment
		/// notes for the creation path - no separate packet needed afterward.
		/// </summary>
		public void SendSelectCharacter(int charIndex) {
			byte[] packet = new byte[73];
			packet[0] = 0x5D;
			// bytes 1-67: unused/pattern, left zero (not validated by Handle beyond charIndex).
			packet[68] = (byte) charIndex;
			// bytes 69-72: unused, left zero.
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>#1487 - DeleteCharacterInPacket (0x83): 30 bytes of password, the slot, 4 bytes of IP. The server answers
		/// 0x85 (refused, the reason byte) or 0x86 (the list again).</summary>
		public void SendDeleteCharacter(int charIndex) {
			byte[] packet = new byte[39];
			packet[0] = 0x83;
			packet[31] = (byte) (charIndex >> 24);
			packet[32] = (byte) (charIndex >> 16);
			packet[33] = (byte) (charIndex >> 8);
			packet[34] = (byte) charIndex;
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>
		/// Sends TalkRequestInPacket (0x03) - plain ASCII speech, interpreted server-side as a
		/// "." command if it starts with Conf<CommandConfiguration>.I.commandPrefix (the default), same as any
		/// player typing in their chat bar. Requires a character to already be selected/created
		/// (state.CharacterNotNull), i.e. call after SendCreateCharacter.
		/// </summary>
		public void SendSpeech(string text) {
			byte[] textBytes = Encoding.ASCII.GetBytes(text);
			byte[] packet = new byte[8 + textBytes.Length];
			packet[0] = 0x03;
			EncodeUShortBigEndian((ushort) packet.Length, packet, 1); // blockSize includes the id byte
			packet[3] = 0; // speech type (SpeechType.Normal)
			EncodeUShortBigEndian(0, packet, 4); // color
			EncodeUShortBigEndian(3, packet, 6); // font
			Array.Copy(textBytes, 0, packet, 8, textBytes.Length);
			this.stream.Write(packet, 0, packet.Length);
		}

		private static void EncodeUShortBigEndian(int value, byte[] buffer, int offset) {
			buffer[offset] = (byte) ((value >> 8) & 0xFF);
			buffer[offset + 1] = (byte) (value & 0xFF);
		}

		private static void EncodeIntBigEndian(int value, byte[] buffer, int offset) {
			buffer[offset] = (byte) ((value >> 24) & 0xFF);
			buffer[offset + 1] = (byte) ((value >> 16) & 0xFF);
			buffer[offset + 2] = (byte) ((value >> 8) & 0xFF);
			buffer[offset + 3] = (byte) (value & 0xFF);
		}

		/// <summary>
		/// Sends TargetCursorCommandsInPacket (0x6c) resolving the cursor to a ground point -
		/// the response to whatever server-side Target() call opened the cursor (pet "go"/"kill"/
		/// "transfer", taming/mining/lumberjacking skill use, house-deed placement, vendor
		/// "sell"). Mirrors GameCore/Networking/IncomingPackets.cs's
		/// TargetCursorCommandsInPacket.Read exactly: targGround(1) + skip(5) + uid(4) + x(2) +
		/// y(2) + skip(1) + z(1) + model(2).
		/// </summary>
		public void SendTargetGround(int x, int y, int z) {
			this.AwaitTargetCursor();
			byte[] packet = new byte[19];
			packet[0] = 0x6c;
			packet[1] = 1; // targGround = true
			// bytes 2-6: skip, zero.
			// bytes 7-10: uid - ignored by the server when targGround is true.
			EncodeUShortBigEndian(x, packet, 11);
			EncodeUShortBigEndian(y, packet, 13);
			// byte 15: skip (high byte of z in the real client's encoding, ignored server-side).
			packet[16] = (byte) z;
			// bytes 17-18: model - informational only, left zero.
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>
		/// Same packet as <see cref="SendTargetGround"/>, but naming a real world static by
		/// coordinate + tile id - needed for lumberjacking, where the target is a map-tile
		/// decoration (no normal Thing uid exists for it). Mirrors
		/// GameState.HandleTarget's targGround-with-nonzero-model branch exactly: that's the
		/// server's own distinguishing signal between "ground point" (model 0) and "named
		/// static/multi-component" (model = the static's own tile id), both sent with
		/// targGround=true.
		/// </summary>
		public void SendTargetStatic(int x, int y, int z, int model) {
			this.AwaitTargetCursor();
			byte[] packet = new byte[19];
			packet[0] = 0x6c;
			packet[1] = 1; // targGround = true
			EncodeUShortBigEndian(x, packet, 11);
			EncodeUShortBigEndian(y, packet, 13);
			packet[16] = (byte) z;
			EncodeUShortBigEndian(model, packet, 17);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>Same packet as <see cref="SendTargetGround"/>, but resolving to a specific
		/// thing (a creature to tame/kill/sell-to, an item, etc.) by uid instead of a ground point.</summary>
		public void SendTargetUid(uint uid) {
			this.AwaitTargetCursor();
			byte[] packet = new byte[19];
			packet[0] = 0x6c;
			packet[1] = 0; // targGround = false
			EncodeIntBigEndian((int) uid, packet, 7);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>Waits until the server has opened a target cursor and marks it answered, consuming no packet. The server
		/// drops a target that arrives before its cursor is open, so a fixed wait before targeting can't be trusted.</summary>
		private void AwaitTargetCursor() {
			DateTime deadline = DateTime.UtcNow.AddSeconds(10);
			while (!this.targetCursorOpen) {
				// Read and dispatch server frames until the cursor packet arrives or the deadline expires.
				TimeSpan remaining = deadline - DateTime.UtcNow;
				if (remaining <= TimeSpan.Zero) {
					throw new TimeoutException("No target cursor (0x6c) to answer. Ids seen: " +
						string.Join(",", this.seenIds.ConvertAll(b => "0x" + b.ToString("x2"))));
				}
				this.stream.ReadTimeout = Math.Max(1, (int) remaining.TotalMilliseconds);
				try {
					this.FillQueueFromOneFrame();
				} catch (IOException e) {
					// Translate a socket timeout into the cursor-specific failure callers can diagnose.
					throw new TimeoutException("No target cursor (0x6c) to answer. Ids seen: " +
						string.Join(",", this.seenIds.ConvertAll(b => "0x" + b.ToString("x2"))), e);
				}
			}
			this.targetCursorOpen = false;
		}

		/// <summary>Sends DoubleClickInPacket (0x06) - id(1) + uid(4). Used for e.g. opening a
		/// bankbox or a deed, the same packet a real client sends on a double-click.</summary>
		public void SendDoubleClick(uint uid) {
			byte[] packet = new byte[5];
			packet[0] = 0x06;
			EncodeIntBigEndian((int) uid, packet, 1);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>#1004 - OpenDialogBoxPacket (0x7C): payload[0..1] length, [2..5] the menu's uid, [6..7] an id, then the header
		/// and the rows, each model, hue and text.</summary>
		public (int MenuUid, string Header, List<(int Model, int Color, string Text)> Rows) ReadItemMenu(TimeSpan timeout) {
			byte[] payload = this.ReadPacketPayload(0x7C, timeout);
			int menuUid = (payload[2] << 24) | (payload[3] << 16) | (payload[4] << 8) | payload[5];
			int at = 8;
			string header = ReadLengthPrefixed(payload, ref at);
			int count = payload[at++];
			var rows = new List<(int, int, string)>();
			for (int i = 0; i < count; i++) {
				int model = (payload[at] << 8) | payload[at + 1];
				int color = (payload[at + 2] << 8) | payload[at + 3];
				at += 4;
				rows.Add((model, color, ReadLengthPrefixed(payload, ref at)));
			}
			return (menuUid, header, rows);
		}

		private static string ReadLengthPrefixed(byte[] payload, ref int at) {
			int length = payload[at++];
			string text = Encoding.ASCII.GetString(payload, at, length).TrimEnd('\0');
			at += length;
			return text;
		}

		/// <summary>#1004 - ResponseToDialogBox (0x7D); 0 is the client's cancel, the first row is 1.</summary>
		public void SendItemMenuChoice(int menuUid, int oneBasedRow) {
			byte[] packet = new byte[13];
			packet[0] = 0x7D;
			EncodeIntBigEndian(menuUid, packet, 1);
			packet[7] = (byte) (oneBasedRow >> 8);
			packet[8] = (byte) oneBasedRow;
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>The client's OpenDoor macro: TextCommand (0x12), type 0x58, an empty text.</summary>
		public void SendOpenDoorMacro() {
			byte[] packet = { 0x12, 0x00, 0x05, 0x58, 0x00 };
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>Sends SingleClickInPacket (0x09) - id(1) + uid(4). The real client packet
		/// behind the floating overhead name text (Thing.On_Click/Character.On_Click, or
		/// On_AosClick depending on Conf<ClientFeaturesConfiguration>.I.useAosToolTips/the negotiated client version -
		/// ReadNameMessageHue below handles either).</summary>
		public void SendSingleClick(uint uid) {
			byte[] packet = new byte[5];
			packet[0] = 0x09;
			EncodeIntBigEndian((int) uid, packet, 1);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>Reads whichever of UnicodeSpeechOutPacket (0xAE, the plain On_Click name
		/// path) or ClilocMessageOutPacket (0xC1, the AOS-tooltip-client On_AosClick path)
		/// actually arrives in response to a single click - which one the server sends depends
		/// on Conf<ClientFeaturesConfiguration>.I.useAosToolTips and the client version this harness negotiated at login,
		/// not something a test controls directly. Both packets share the identical field
		/// layout up to the color field (flaggedUid(4)/model(2)/type(1)/color(2)) and both carry
		/// the same 2-byte dynamic-length prefix ahead of that in this harness's stored payload
		/// convention (see ReadHighlightColor's own note on 0x78 vs 0x77), so one offset covers
		/// both. Returns the hue (0 = no color/default).
		/// #948 - a click sends more than the name to a GM (and to anyone with HP sight): the
		/// "[100%]" HP-sight line in its own colour (green 68 at full health), then the GM status
		/// lines "[invul]" and "(current skill)". So this skips other speakers' messages and those
		/// lines, and returns the name's own hue. A character's uid carries no flag bit.</summary>
		public int ReadNameMessageHue(uint forUid, TimeSpan timeout) {
			DateTime deadline = DateTime.UtcNow + timeout;
			while (true) {
				TimeSpan remaining = deadline - DateTime.UtcNow;
				if (remaining <= TimeSpan.Zero) {
					throw new TimeoutException("Did not see the clicked name of uid 0x" + forUid.ToString("x"));
				}
				byte[] payload = this.TryReadEither(0xAE, 0xC1, remaining, out byte whichId);
				uint speaker = (uint) ((payload[2] << 24) | (payload[3] << 16) | (payload[4] << 8) | payload[5]);
				if (speaker != forUid) {
					continue;
				}
				if (whichId == 0xAE) {
					const int prefixLen = 2 + 4 + 2 + 1 + 2 + 2 + 4 + 30;
					string text = Encoding.BigEndianUnicode.GetString(payload, prefixLen, Math.Max(0, payload.Length - prefixLen - 2));
					if (text.StartsWith("[", StringComparison.Ordinal) || text.StartsWith("(", StringComparison.Ordinal) || text.Contains("%]")) { //"-5% [95%]" after a hit too
						continue;
					}
				}
				return (payload[9] << 8) | payload[10];
			}
		}

		/// <summary>Sends RequestAttackInPacket (0x05) - id(1) + uid(4). Mirrors
		/// GameCore/Networking/IncomingPackets.cs's RequestAttackInPacket.Read exactly - the
		/// same packet a real client sends on a war-mode double-click/F1 target of another
		/// character. Triggers Character.Trigger_PlayerAttackRequest, which queues real
		/// auto-combat swings against the target (same WeaponSkillTargetQueuePlugin mechanism
		/// V-1's NPC melee tests already proved lands/misses for real).</summary>
		public void SendRequestAttack(uint targetUid) {
			byte[] packet = new byte[5];
			packet[0] = 0x05;
			EncodeIntBigEndian((int) targetUid, packet, 1);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>Sends PickUpItemInPacket (0x07) - id(1) + uid(4) + amount(2). Mirrors
		/// GameCore/Networking/IncomingPackets.cs's PickUpItemInPacket.Read exactly.</summary>
		public void SendPickUpItem(uint itemUid, ushort amount) {
			byte[] packet = new byte[7];
			packet[0] = 0x07;
			EncodeIntBigEndian((int) itemUid, packet, 1);
			EncodeUShortBigEndian(amount, packet, 5);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>
		/// Sends DropItemInPacket (0x08) - id(1) + itemUid(4) + x(2) + y(2) + z(1) + contUid(4).
		/// contUid of -1 means "drop on the ground at x/y/z"; any other uid can be a container
		/// (puts the item inside, x/y are the slot position) or a character (not the dropper -
		/// the classic UO gesture for starting/adding to a secure trade, see SecureTrade.cs).
		/// Mirrors DropItemInPacket.Read exactly. Requires a prior SendPickUpItem for the same
		/// itemUid - the server only honors a drop for an item it has already recorded this
		/// connection as "holding" (AbstractCharacter.HasPickedUp).
		/// </summary>
		public void SendDropItem(uint itemUid, ushort x, ushort y, sbyte z, int contUid) {
			byte[] packet = new byte[14];
			packet[0] = 0x08;
			EncodeIntBigEndian((int) itemUid, packet, 1);
			EncodeUShortBigEndian(x, packet, 5);
			EncodeUShortBigEndian(y, packet, 7);
			packet[9] = (byte) z;
			EncodeIntBigEndian(contUid, packet, 10);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>
		/// Sends DropToWearItemInPacket (0x13) - id(1) + itemUid(4) + layer(1, ignored by the
		/// server - see DropToWearItemInPacket.Read's own comment) + contUid(4). Requires a
		/// prior SendPickUpItem for the same itemUid, same as SendDropItem. contUid is normally
		/// the wearer's own uid (equipping on self via the paperdoll).
		/// </summary>
		public void SendDropToWearItem(uint itemUid, uint contUid) {
			byte[] packet = new byte[10];
			packet[0] = 0x13;
			EncodeIntBigEndian((int) itemUid, packet, 1);
			packet[5] = 0;
			EncodeIntBigEndian((int) contUid, packet, 6);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>Sends SecureTradeInPacket (0x6f) type 2 - toggle this side's accepted
		/// checkbox. SecureTradeInPacket extends DynamicLenInPacket (same id(1) + length(2)
		/// framing as the 0xBF packets above), then type(1) + tradeBoxUid(4) + state(4). The
		/// server only ever expects type 1 (cancel) or 2 (accept toggle) from a real client, per
		/// that class's own doc comment.</summary>
		public void SendSecureTradeAccept(uint tradeBoxUid, bool accepted) {
			byte[] packet = new byte[12];
			packet[0] = 0x6f;
			EncodeUShortBigEndian(12, packet, 1);
			packet[3] = 2;
			EncodeIntBigEndian((int) tradeBoxUid, packet, 4);
			EncodeIntBigEndian(accepted ? 1 : 0, packet, 8);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>
		/// Reads SecureTradeOutPacket (0x6f) type 0 - the "trade window opened" message every
		/// participant gets exactly once, immediately and synchronously when a trade starts (see
		/// SecureTrade's constructor), before any accepted-state/gold update. Returns this
		/// client's own offered-items box uid (needed to send SendSecureTradeAccept later) and
		/// the other side's box uid/name. Mirrors SecureTradeOutPacket.WriteDynamicPart's type-0
		/// branch: type(1) + myBoxUid(4) + myBoxUid-again(4) + otherBoxUid(4) + hasName(1) +
		/// [name, ASCII null-terminated].
		/// </summary>
		/// <summary>Sends SecureTradeInPacket (0x6f) type 1 - close/cancel the trade window
		/// (the box uid is this client's own).</summary>
		public void SendSecureTradeCancel(uint tradeBoxUid) {
			byte[] packet = new byte[8];
			packet[0] = 0x6f;
			EncodeUShortBigEndian(8, packet, 1);
			packet[3] = 1;
			EncodeIntBigEndian((int) tradeBoxUid, packet, 4);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>Reads 0x6f packets until a type 1 (close) arrives; returns its box uid.</summary>
		public uint ReadSecureTradeClose(TimeSpan timeout) {
			DateTime deadline = DateTime.UtcNow + timeout;
			while (true) {
				byte[] payload = this.ReadPacketPayload(0x6f, deadline - DateTime.UtcNow);
				if (payload[2] == 1) {
					return (uint) ((payload[3] << 24) | (payload[4] << 16) | (payload[5] << 8) | payload[6]);
				}
			}
		}

		/// <summary>Reads 0x25 (item added to a container) packets until one matches; returns it.
		/// Payload: serial(4) model(2) unknown(1) amount(2) x(2) y(2) container(4) hue(2).</summary>
		public (uint ItemUid, ushort Model, uint ContUid) ReadContainerItem(Func<uint, ushort, uint, bool> match, TimeSpan timeout) {
			DateTime deadline = DateTime.UtcNow + timeout;
			while (true) {
				byte[] p = this.ReadPacketPayload(0x25, deadline - DateTime.UtcNow);
				uint itemUid = (uint) ((p[0] << 24) | (p[1] << 16) | (p[2] << 8) | p[3]);
				ushort model = (ushort) ((p[4] << 8) | p[5]);
				uint contUid = (uint) ((p[13] << 24) | (p[14] << 16) | (p[15] << 8) | p[16]);
				if (match(itemUid, model, contUid)) {
					return (itemUid, model, contUid);
				}
			}
		}

		public (uint MyBoxUid, uint OtherBoxUid, string OtherName) ReadSecureTradeOpen(TimeSpan timeout) {
			byte[] payload = this.ReadPacketPayload(0x6f, timeout);
			byte type = payload[2];
			if (type != 0) {
				throw new InvalidOperationException("Expected SecureTradeOutPacket type 0 (open), got type " + type);
			}
			uint myBoxUid = (uint) ((payload[3] << 24) | (payload[4] << 16) | (payload[5] << 8) | payload[6]);
			uint otherBoxUid = (uint) ((payload[11] << 24) | (payload[12] << 16) | (payload[13] << 8) | payload[14]);
			bool hasName = payload[15] != 0;
			string otherName = "";
			if (hasName) {
				string rest = Encoding.ASCII.GetString(payload, 16, payload.Length - 16);
				int nul = rest.IndexOf('\0');
				otherName = nul >= 0 ? rest.Substring(0, nul) : rest;
			}
			return (myBoxUid, otherBoxUid, otherName);
		}

		/// <summary>
		/// Sends GeneralInformationInPacket (0xBF) subCmd 0x0006 (Party) sub-sub-command 0x01
		/// (AddAPartyMember) - "I want to invite someone." No payload of its own; the server
		/// responds by opening a target cursor on this client (see
		/// PartyCommands.RequestAddMember -> self.Target(PartyAddTargetDef)), which the caller
		/// then answers with SendTargetUid naming who to invite. Mirrors
		/// GeneralInformationInPacket/PartySubPacket/AddAPartyMemberSubSubPacket.ReadSubPacket
		/// exactly: id(1) + length(2) + subCmd(2) + subSubId(1).
		/// </summary>
		public void SendPartyAddMemberRequest() {
			byte[] packet = new byte[6];
			packet[0] = 0xBF;
			EncodeUShortBigEndian(6, packet, 1);
			EncodeUShortBigEndian(0x0006, packet, 3);
			packet[5] = 0x01;
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>Sends GeneralInformationInPacket (0xBF) subCmd 0x0006 (Party) sub-sub-command 0x06:
		/// the party window's "can loot me" switch (#918).</summary>
		public void SendPartyCanLoot(bool canLoot) {
			byte[] packet = new byte[7];
			packet[0] = 0xBF;
			EncodeUShortBigEndian(7, packet, 1);
			EncodeUShortBigEndian(0x0006, packet, 3);
			packet[5] = 0x06;
			packet[6] = (byte) (canLoot ? 1 : 0);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>
		/// Sends GeneralInformationInPacket (0xBF) subCmd 0x0006 (Party) sub-sub-command 0x08
		/// (AcceptJoinPartyInvitation) - leaderUid names who invited this character (the client
		/// already knows this from the PartyInvitationOutPacket/cliloc message it received when
		/// invited; this harness learns it out-of-band via the inviter's own TestReportMyUid
		/// instead, since gump/cliloc text isn't decoded here). Mirrors
		/// AcceptJoinPartyInvitationSubSubPacket.ReadSubPacket exactly: id(1) + length(2) +
		/// subCmd(2) + subSubId(1) + leaderUid(4).
		/// </summary>
		public void SendPartyAcceptInvite(uint leaderUid) {
			byte[] packet = new byte[10];
			packet[0] = 0xBF;
			EncodeUShortBigEndian(10, packet, 1);
			EncodeUShortBigEndian(0x0006, packet, 3);
			packet[5] = 0x08;
			EncodeIntBigEndian((int) leaderUid, packet, 6);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>
		/// Sends RequestSkillEtcUseInPacket (0x12), type 0x24 ("use skill by id") - the same
		/// packet a real client's skill-list double-click or macro sends. Needed for taming,
		/// mining, and lumberjacking, all of which SelectSkill() + immediately open a target
		/// cursor server-side (see TargetCursorCommandsOutPacket/SendTargetUid/SendTargetGround).
		/// </summary>
		public void SendSkillUse(int skillId) {
			byte[] idBytes = Encoding.ASCII.GetBytes(skillId.ToString(System.Globalization.CultureInfo.InvariantCulture));
			byte[] packet = new byte[4 + idBytes.Length];
			packet[0] = 0x12;
			EncodeUShortBigEndian(packet.Length, packet, 1);
			packet[3] = 0x24;
			Array.Copy(idBytes, 0, packet, 4, idBytes.Length);
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>
		/// Sends GumpMenuSelectionInPacket (0xB1) with no checkboxes/switches and no text entry
		/// responses - just "I clicked button N on gump G", which is all every vendor-buy/simple
		/// confirmation dialog in this codebase actually needs from a response.
		/// </summary>
		public void SendGumpResponse(int gumpUid, int buttonId) {
			this.SendGumpResponse(gumpUid, buttonId, null);
		}

		/// <summary>Same as the 2-arg overload, but also carries text-entry responses (e.g. for
		/// D_RaceClassStats's #176 STR/DEX/INT/VIT fields) - GumpMenuSelectionInPacket.
		/// ReadDynamicPart's own entry format: per entry, id(ushort) + char-count(ushort) +
		/// that many UTF16-BE characters (NOT bytes - the server multiplies by 2 itself).</summary>
		public void SendGumpResponse(int gumpUid, int buttonId, IReadOnlyDictionary<int, string> textEntries) {
			this.SendGumpResponse(gumpUid, buttonId, null, textEntries);
		}

		/// <summary>Full form - also carries selected checkbox/switch ids (#217, D_AttrList's
		/// attribute checkboxes) - GumpMenuSelectionInPacket.ReadDynamicPart's own layout:
		/// focusUid(4, unused)/gumpUid(4)/buttonId(4)/switchesCount(4)/switchId(4) each/
		/// entriesCount(4)/entries. The switches array sits BEFORE the text entries, so its
		/// size shifts every offset after it - computed explicitly below rather than assuming
		/// the previous overload's fixed offset 19 for entryCount.</summary>
		public void SendGumpResponse(int gumpUid, int buttonId, int[] selectedSwitches, IReadOnlyDictionary<int, string> textEntries) {
			int switchCount = (selectedSwitches != null) ? selectedSwitches.Length : 0;
			int entryCount = (textEntries != null) ? textEntries.Count : 0;
			byte[][] entryTextBytes = new byte[entryCount][];
			int entriesSize = 0;
			if (textEntries != null) {
				int i = 0;
				foreach (string text in textEntries.Values) {
					entryTextBytes[i] = Encoding.BigEndianUnicode.GetBytes(text);
					entriesSize += 4 + entryTextBytes[i].Length; // id(2) + charCount(2) + text bytes
					i++;
				}
			}
			int switchesSize = 4 * switchCount;
			byte[] packet = new byte[23 + switchesSize + entriesSize];
			packet[0] = 0xB1;
			EncodeUShortBigEndian(packet.Length, packet, 1);
			// bytes 3-6: focus uid, skipped by the server, left zero.
			EncodeIntBigEndian(gumpUid, packet, 7);
			EncodeIntBigEndian(buttonId, packet, 11);
			EncodeIntBigEndian(switchCount, packet, 15);
			int offset = 19;
			if (selectedSwitches != null) {
				foreach (int switchId in selectedSwitches) {
					EncodeIntBigEndian(switchId, packet, offset);
					offset += 4;
				}
			}
			EncodeIntBigEndian(entryCount, packet, offset);
			offset += 4;
			if (textEntries != null) {
				int i = 0;
				foreach (KeyValuePair<int, string> entry in textEntries) {
					EncodeUShortBigEndian(entry.Key, packet, offset);
					EncodeUShortBigEndian(entryTextBytes[i].Length / 2, packet, offset + 2);
					Array.Copy(entryTextBytes[i], 0, packet, offset + 4, entryTextBytes[i].Length);
					offset += 4 + entryTextBytes[i].Length;
					i++;
				}
			}
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>
		/// Reads SendGumpMenuDialogPacket (0xB0) - the server opening a gump - and decodes just
		/// the gump uid and its ASCII layout string (the strings list, used for free-text entry
		/// gumps, is skipped; none of this test harness's scenarios need it). The layout string
		/// is the same grammar a real client parses to build the dialog, including each
		/// "button"/"checkbox" element's numeric id - callers scan it themselves for whatever
		/// element id they need (kept generic here rather than baking in one dialog's grammar).
		/// </summary>
		public (int GumpUid, string LayoutText) ReadGumpDialog(TimeSpan timeout) {
			byte[] payload = this.ReadPacketPayload(0xb0, timeout);
			// payload[0..1] = this packet's own length field (part of the stored payload by this
			// harness's convention - see ReadPacketPayload's doc comment); real content starts
			// at payload[2].
			int gumpUid = (payload[6] << 24) | (payload[7] << 16) | (payload[8] << 8) | payload[9];
			int layoutByteLen = (payload[18] << 8) | payload[19];
			string layoutText = Encoding.ASCII.GetString(payload, 20, layoutByteLen);
			int nul = layoutText.IndexOf('\0');
			if (nul >= 0) {
				layoutText = layoutText.Substring(0, nul);
			}
			return (gumpUid, layoutText);
		}

		/// <summary>#841 - the map number of the next SetFacetOutPacket (0xBF 0x08), the server telling the client which
		/// map it's on: payload[0..1] length, [2..3] sub-command, [4] the map.</summary>
		public int ReadFacetChange(TimeSpan timeout) {
			DateTime deadline = DateTime.UtcNow + timeout;
			while (true) {
				byte[] payload = this.ReadPacketPayload(0xBF, deadline - DateTime.UtcNow);
				if (((payload[2] << 8) | payload[3]) == 0x08) {
					return payload[4];
				}
			}
		}

		/// <summary>The quest journal's scroll (D_QuestJournalReport) in a gump's layout.</summary>
		public const string QuestScrollLayout = "button 0 0 30 30";

		/// <summary>ReadGumpDialogWithStrings for the next gump that isn't the quest journal's scroll, which can
		/// arrive at any quest step.</summary>
		public (int GumpUid, string LayoutText, List<string> Strings) ReadGumpSkippingQuestScroll(TimeSpan timeout) {
			while (true) {
				var gump = this.ReadGumpDialogWithStrings(timeout);
				if (!gump.LayoutText.Contains(QuestScrollLayout, StringComparison.OrdinalIgnoreCase)) {
					return gump;
				}
			}
		}

		/// <summary>Same packet as ReadGumpDialog, but also decodes the strings list that
		/// follows the layout text (SendGumpMenuDialogPacket.WriteDynamicPart: ushort count,
		/// then per string a ushort char-count + that many big-endian UTF16 chars) - needed for
		/// any dialog whose text is built via AddLabel/AddText(string) (Gump.AddTextLine), which
		/// embeds only a numeric textId in the layout grammar itself, not the literal text.</summary>
		public (int GumpUid, string LayoutText, List<string> Strings) ReadGumpDialogWithStrings(TimeSpan timeout) {
			byte[] payload = this.ReadPacketPayload(0xb0, timeout);
			int gumpUid = (payload[6] << 24) | (payload[7] << 16) | (payload[8] << 8) | payload[9];
			int layoutByteLen = (payload[18] << 8) | payload[19];
			string layoutText = Encoding.ASCII.GetString(payload, 20, layoutByteLen);
			int nul = layoutText.IndexOf('\0');
			if (nul >= 0) {
				layoutText = layoutText.Substring(0, nul);
			}

			int pos = 20 + layoutByteLen;
			int stringCount = (payload[pos] << 8) | payload[pos + 1];
			pos += 2;
			List<string> strings = new List<string>(stringCount);
			for (int i = 0; i < stringCount; i++) {
				int charCount = (payload[pos] << 8) | payload[pos + 1];
				pos += 2;
				strings.Add(Encoding.BigEndianUnicode.GetString(payload, pos, charCount * 2));
				pos += charCount * 2;
			}
			return (gumpUid, layoutText, strings);
		}

		/// <summary>#1604 - reads the next UnicodeSpeechOutPacket (0xAE) with what ReadSystemMessage leaves out: the uid it's
		/// over, its speech type (0 speech, 2 emote, 6 label...) and its colour.</summary>
		public (uint Uid, byte Type, ushort Color, string Text) ReadSpeech(TimeSpan timeout) {
			byte[] payload = this.ReadPacketPayload(0xAE, timeout);
			const int prefixLen = 2 + 4 + 2 + 1 + 2 + 2 + 4 + 30;
			uint uid = (uint) ((payload[2] << 24) | (payload[3] << 16) | (payload[4] << 8) | payload[5]);
			byte type = payload[8];
			ushort color = (ushort) ((payload[9] << 8) | payload[10]);
			string text = Encoding.BigEndianUnicode.GetString(payload, prefixLen, payload.Length - prefixLen - 2);
			return (uid, type, color, text);
		}

		/// <summary>Reads UnicodeSpeechOutPacket (0xAE) - the packet behind both
		/// AbstractCharacter.SysMessage and the plain-string overload of ClilocSysMessage's
		/// sibling methods, confirming the player actually received a given line of text (e.g.
		/// the leveling system's "You have gained N experience"/"You have advanced to level N!"
		/// messages, #129). Field layout: flaggedUid(4)/model(2)/type(1)/color(2)/font(2)/
		/// language ascii(4)/sourceName ascii(30)/message utf16-be(variable)/2 zero bytes (see
		/// UnicodeSpeechOutPacket.WriteDynamicPart in GameCore/Networking/OutgoingPackets.cs) -
		/// the trailing 2 zero bytes are the unicode string's own null terminator, not part of
		/// the message text.</summary>
		public string ReadSystemMessage(TimeSpan timeout) {
			byte[] payload = this.ReadPacketPayload(0xAE, timeout);
			const int prefixLen = 2 + 4 + 2 + 1 + 2 + 2 + 4 + 30;
			int messageByteLen = payload.Length - prefixLen - 2;
			return Encoding.BigEndianUnicode.GetString(payload, prefixLen, messageByteLen);
		}

		/// <summary>
		/// Reads either DrawObjectOutPacket (0x78, dynamic) or UpdatePlayerPacket (0x77, fixed) -
		/// whichever arrives first - for the given character uid, and returns its HighlightColor
		/// byte (0=innocent, criminal/murderer/enemy/etc. per the real client's own hue-mapping -
		/// see GameCore's HighlightColor enum). Both encode the same field order
		/// (uid/model/x/y/z/dir/color/flags/highlight), but 0x78's stored payload has a 2-byte
		/// length prefix ahead of that (per this harness's "payload includes the dynamic length
		/// field" convention - see ReadPacketPayload) that 0x77's fixed payload doesn't, so the
		/// two offsets differ by exactly that prefix.
		/// </summary>
		public byte ReadHighlightColor(uint forUid, TimeSpan timeout) {
			DateTime deadline = DateTime.UtcNow + timeout;
			while (true) {
				TimeSpan remaining = deadline - DateTime.UtcNow;
				if (remaining <= TimeSpan.Zero) {
					throw new TimeoutException("Did not see a highlight-color update for uid 0x" + forUid.ToString("x"));
				}
				byte[] payload = this.TryReadEither(0x78, 0x77, remaining, out byte whichId);
				int uidOffset = (whichId == 0x78) ? 2 : 0;
				uint seenUid = (uint) ((payload[uidOffset] << 24) | (payload[uidOffset + 1] << 16) | (payload[uidOffset + 2] << 8) | payload[uidOffset + 3]);
				if (seenUid != forUid) {
					continue;
				}
				int highlightOffset = uidOffset + 15; // uid(4)+model(2)+x(2)+y(2)+z(1)+dir(1)+color(2)+flags(1) = 15 bytes after uid starts
				return payload[highlightOffset];
			}
		}

		private byte[] TryReadEither(byte idA, byte idB, TimeSpan timeout, out byte whichId) {
			DateTime deadline = DateTime.UtcNow + timeout;
			while (true) {
				if (this.packetQueue.Count > 0) {
					var (id, payload) = this.packetQueue.Dequeue();
					if (id == idA || id == idB) {
						whichId = id;
						return payload;
					}
					continue;
				}
				TimeSpan remaining = deadline - DateTime.UtcNow;
				if (remaining <= TimeSpan.Zero) {
					throw new TimeoutException("Did not see packet 0x" + idA.ToString("x2") + " or 0x" + idB.ToString("x2") +
						" within " + timeout + ". Ids actually seen: " +
						string.Join(",", this.seenIds.ConvertAll(b => "0x" + b.ToString("x2"))));
				}
				this.stream.ReadTimeout = Math.Max(1, (int) remaining.TotalMilliseconds);
				this.FillQueueFromOneFrame();
			}
		}

		/// <summary>Reads DrawGamePlayerOutPacket (0x20) - the world-entry packet carrying this
		/// character's own spawn position - and returns (x, y, z). Mirrors its Write() exactly:
		/// flaggedUid(4) + model(2) + zero(1) + color(2) + flagsToSend(1) + x(2) + y(2) +
		/// zeros(2) + direction(1) + z(1).</summary>
		public (ushort X, ushort Y, sbyte Z) ReadSpawnPosition(TimeSpan timeout) {
			byte[] payload = this.ReadPacketPayload(0x20, timeout);
			ushort x = (ushort) ((payload[10] << 8) | payload[11]);
			ushort y = (ushort) ((payload[12] << 8) | payload[13]);
			sbyte z = (sbyte) payload[17];
			return (x, y, z);
		}

		/// <summary>Reads SeasonalInformationOutPacket (0xBC) and returns its season byte.</summary>
		public byte ReadSeason(TimeSpan timeout) {
			return this.ReadPacketPayload(0xBC, timeout)[0];
		}

		/// <summary>Reads OverallLightLevelOutPacket (0x4f) and returns the light level byte
		/// (0 = full daylight, higher = darker).</summary>
		public byte ReadOverallLightLevel(TimeSpan timeout) {
			return this.ReadPacketPayload(0x4f, timeout)[0];
		}

		/// <summary>Sends MoveRequestInPacket (0x02) - a real client step request. Mirrors its
		/// Read() exactly: dir-with-running-flag(1) + sequence(1) + 4 bytes of fastwalk key the
		/// server skips unconditionally. direction is 0-7 (SteamEngine.Direction's own numbering,
		/// not referenced by type here to avoid pulling in a GameCore using just for this).</summary>
		public void SendMoveRequest(int direction, bool running, byte sequence) {
			byte[] packet = new byte[7];
			packet[0] = 0x02;
			byte dirByte = (byte) (direction & 0x07);
			if (running) {
				dirByte |= 0x80;
			}
			packet[1] = dirByte;
			packet[2] = sequence;
			this.stream.Write(packet, 0, packet.Length);
		}

		/// <summary>Sends a real movement request and requires its own sequence-number acknowledgement.</summary>
		internal void MoveAndExpectAcknowledgement(int direction, bool running, byte sequence) {
			this.SendMoveRequest(direction, running, sequence);
			this.ExpectPackets((0x22, "movement acknowledgement " + sequence, p => p[0] == sequence));
		}

		/// <summary>Drains published world traffic, optionally rejecting mobile/speech packets for a specified character.</summary>
		internal void FenceWorldTraffic(int? forbiddenCharacterUid = null) {
			string token = Guid.NewGuid().ToString("N");
			this.SendSpeech(".TestWorldFence \"" + token + "\"");
			this.UntilSpeech("WORLD_FENCE:" + token, (id, payload) => {
				// Match the supplied character, allowing unrelated world traffic before the ordered response.
				if (forbiddenCharacterUid.HasValue) {
					int? uid = id switch {
						0x77 or 0x1D => WorldPackets.Uid(payload, 0),
						0x78 or 0xAE => WorldPackets.Uid(payload, 2),
						_ => null
					};
					if (uid == forbiddenCharacterUid) {
						throw new InvalidOperationException("Received packet 0x" + id.ToString("X2") +
							" for character " + forbiddenCharacterUid.Value + " before world fence " + token + ".");
					}
				}
			});
		}

		/// <summary>Reads either CharacterMoveAcknowledgeOutPacket (0x22, move accepted) or
		/// CharMoveRejectionOutPacket (0x21, move denied - carries the server's real position)
		/// in response to a move request - whichever one actually arrives. Same discard-until-
		/// match loop as ReadPacketPayload, just matching against two ids instead of one, since
		/// neither packet's arrival can be predicted ahead of time.</summary>
		public (bool Accepted, ushort X, ushort Y, sbyte Z) ReadMoveResult(TimeSpan timeout) {
			DateTime deadline = DateTime.UtcNow + timeout;
			while (true) {
				if (this.packetQueue.Count > 0) {
					var (id, payload) = this.packetQueue.Peek();
					if (id == 0x22) {
						this.packetQueue.Dequeue();
						return (true, 0, 0, 0);
					}
					if (id == 0x21) {
						this.packetQueue.Dequeue();
						ushort x = (ushort) ((payload[1] << 8) | payload[2]);
						ushort y = (ushort) ((payload[3] << 8) | payload[4]);
						sbyte z = (sbyte) payload[6];
						return (false, x, y, z);
					}
					this.packetQueue.Dequeue();
					continue;
				}
				TimeSpan remaining = deadline - DateTime.UtcNow;
				if (remaining <= TimeSpan.Zero) {
					throw new TimeoutException("Did not see packet 0x22 or 0x21 within " + timeout +
						". Ids actually seen: " + string.Join(",", this.seenIds.ConvertAll(b => "0x" + b.ToString("x2"))));
				}
				this.stream.ReadTimeout = Math.Max(1, (int) remaining.TotalMilliseconds);
				this.FillQueueFromOneFrame();
			}
		}

		public void Dispose() {
			this.stream.Dispose();
			this.tcp.Dispose();
		}
	}
}
