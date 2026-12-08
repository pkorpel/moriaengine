using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SteamEngine.AuxiliaryLink;
using SteamEngine.Common;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Networking {
	[Collection(EngineCollection.Name)]
	public sealed class AuxiliaryLinkTests {
		/// <summary>
		/// When GameCore runs without AuxiliaryServer, remote consoles can miss both startup and runtime output.
		/// Each successful console login should get that recent output without rebroadcasting it to existing consoles
		/// or consuming it before the next console logs in.
		/// </summary>
		[Fact]
		public async Task EachSuccessfulLoginReceivesItsOwnRecentLogHistory() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
			using var capture = new ConsoleLogRelay(1000);
			capture.Start();
			AssertSubscribed(capture, expected: true);
			// Capture a partial write and the file-open banner before the link starts.
			Logger.Write(LogStr.Raw("early fragment "));
			using var folder = new TempDirectory();
			using var fileLogger = new LoggerService();
			var settings = new LoggerConfiguration { LogToFiles = true, LogPath = folder.Path };
			settings.Validate();
			fileLogger.Configure(settings);
			fileLogger.Init();
			var host = new ConsoleHost();
			string name = NewPipeName();
			using var link = new AuxiliaryLinkClient(name, "/test-shard", capture, host, new RecordingLogger());
			link.Start();
			Logger.StaticWriteLine("startup while aux is absent");
			link.AnnounceReady();
			Logger.StaticWriteLine("runtime while aux is absent");

			// Connect only after readiness, and send the login request before opting in to forwarding.
			using var peer = NewPeer(name);
			await peer.WaitForConnectionAsync(timeout.Token);
			Assert.Equal(1, await ReadByte(peer, timeout.Token));
			Assert.Equal("/test-shard", await ReadText(peer, timeout.Token));
			await SendLogin(peer, timeout.Token);
			await peer.WriteAsync(new byte[] { 1, 1 }, timeout.Token);

			// Require readiness and authentication before any replay, and check its recipient on every packet.
			Assert.Equal(4, await ReadByte(peer, timeout.Token));
			await AssertLoginReply(peer, 42, true, timeout.Token);
			// A live marker sent after the reply marks the end of replay, even with Debug packet logging.
			Logger.Write(LogStr.Raw("live fragment"));
			string replay = await ReadHistoryBeforeLiveMarker(peer, 42, "live fragment", timeout.Token);
			Assert.Contains("early fragment ", replay);
			Assert.Contains("startup while aux is absent" + Environment.NewLine, replay);
			Assert.Contains(Environment.NewLine + Environment.NewLine + "Log file open - " + fileLogger.FilePath + Environment.NewLine, replay);
			Assert.Contains("runtime while aux is absent" + Environment.NewLine, replay);
			Assert.Equal(("admin", "secret"), host.Login);

			// A second console on the same pipe receives history again, including text already forwarded live.
			await SendLogin(peer, timeout.Token, consoleId: 43);
			await AssertLoginReply(peer, 43, true, timeout.Token);
			Logger.Write(LogStr.Raw("second live fragment"));
			string secondReplay = await ReadHistoryBeforeLiveMarker(peer, 43, "second live fragment", timeout.Token);
			Assert.StartsWith(replay, secondReplay);
			Assert.Contains("live fragment", secondReplay);

			await SendCommand(peer, "status", timeout.Token);
			Assert.Equal(5, await ReadNonLogPacket(peer, timeout.Token));
			Assert.Equal(42, await ReadInt(peer, timeout.Token));
			Assert.Equal("command: status", await ReadText(peer, timeout.Token));
			link.Dispose();
			Assert.Equal(0, await ReadEnd(peer, timeout.Token));
			Logger.Write(LogStr.Raw("after link disposal"));
		}

		/// <summary>
		/// If AuxiliaryServer restarts while the world is running, it needs the shard's identity and readiness
		/// again. Console IDs can be reused after reconnect, so a delayed reply from the old session must not
		/// reach a console in the new session.
		/// </summary>
		[Fact]
		public async Task ReconnectKeepsReadyStateButRejectsOldConsoleOutput() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
			using var logs = new ConsoleLogRelay(10);
			var host = new ConsoleHost();
			string name = NewPipeName();
			using var link = new AuxiliaryLinkClient(name, "/reconnect", logs, host, new RecordingLogger());
			link.Start();
			link.AnnounceReady();
			Action<string> oldOutput;
			using (var first = NewPeer(name)) {
				await Handshake(first, timeout.Token);
				await SendCommand(first, "old", timeout.Token);
				Assert.Equal(5, await ReadNonLogPacket(first, timeout.Token));
				Assert.Equal(42, await ReadInt(first, timeout.Token));
				Assert.Equal("command: old", await ReadText(first, timeout.Token));
				oldOutput = host.Output;
			}

			using var second = NewPeer(name);
			await Handshake(second, timeout.Token);
			// Send through the old reply callback and the active link using the same console ID.
			oldOutput("stale output");
			link.SendConsoleLine(42, "new output");
			Assert.Equal(5, await ReadByte(second, timeout.Token));
			Assert.Equal(42, await ReadInt(second, timeout.Token));
			Assert.Equal("new output", await ReadText(second, timeout.Token));
		}

		/// <summary>An oversized response may close its pipe, but the link reconnects and accepts later commands.</summary>
		[Fact]
		public async Task OversizedConsoleResponseDoesNotStopReconnectingService() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
			using var logs = new ConsoleLogRelay(0);
			string name = NewPipeName();
			using var link = new AuxiliaryLinkClient(name, "/reconnect", logs, new ConsoleHost(), new RecordingLogger());
			link.Start();
			link.AnnounceReady();

			// Serialization exceeds the transport's scratch buffer inside the action dispatcher.
			using (var first = NewPeer(name)) {
				await Handshake(first, timeout.Token);
				link.SendConsoleLine(42, new string('x', 60 * 1024));
				Assert.Equal(0, await ReadEnd(first, timeout.Token));
			}

			// A new handshake and command prove both reconnect and action workers survived the bad output.
			using var second = NewPeer(name);
			await Handshake(second, timeout.Token);
			await SendCommand(second, "after oversized response", timeout.Token);
			await AssertConsoleLine(second, "command: after oversized response", timeout.Token);
		}

		/// <summary>A dispatcher failure closes the active transport without waiting for the failing worker.</summary>
		[Fact]
		public async Task DispatcherFailureClosesActiveConnection() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
			using var logs = new ConsoleLogRelay(0);
			var log = new RecordingLogger();
			string name = NewPipeName();
			using var link = new AuxiliaryLinkClient(name, "/reconnect", logs, new ConsoleHost(), log);
			link.Start();
			link.AnnounceReady();
			using var peer = NewPeer(name);
			await Handshake(peer, timeout.Token);

			// A failing dispatcher action stops the worker and its active session.
			var post = typeof(AuxiliaryLinkClient).GetMethod("Post", BindingFlags.Instance | BindingFlags.NonPublic);
			post.Invoke(link, [(Action) (() => throw new InvalidOperationException("test dispatcher failure"))]);
			Assert.Equal(0, await ReadEnd(peer, timeout.Token));
			Assert.Contains(log.Entries, entry => entry.Kind == LogKind.Error && entry.Display.Contains("Auxiliary link dispatch failed"));
			await Task.Run(link.Dispose).WaitAsync(timeout.Token);
		}

		/// <summary>
		/// If GameCore shuts down while AuxiliaryServer is offline, a pending connect must not hold up shutdown
		/// or reconnect afterward. The logger must also release the console capture even if no peer ever connected.
		/// </summary>
		[Fact]
		public async Task DisposalWhileConnectingDoesNotWaitForAPeerOrReconnect() {
			using var capture = new ConsoleLogRelay(1000);
			capture.Start();
			AssertSubscribed(capture, expected: true);
			string name = NewPipeName();
			var link = new AuxiliaryLinkClient(name, "/absent", capture, new ConsoleHost(), new RecordingLogger());
			link.Start();
			await Task.Run(link.Dispose).WaitAsync(TimeSpan.FromSeconds(5));
			capture.Dispose();
			AssertSubscribed(capture, expected: false);
			Logger.Write(LogStr.Raw("capture disposed safely"));
			Assert.Throws<ObjectDisposedException>(link.Start);
			// Open a peer only after disposal so a leftover attempt would be observable.
			using var peer = NewPeer(name);
			using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => peer.WaitForConnectionAsync(timeout.Token));
		}

		/// <summary>
		/// A remote console can request login before the world's accounts are loaded. The request must wait until
		/// startup is ready, but declining log forwarding must not leave the console waiting for its login result.
		/// A rejected console must not get retained log history.
		/// </summary>
		[Fact]
		public async Task LoginWaitsForReadinessAndCanBeDeniedWithoutLogForwarding() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
			using var logs = new ConsoleLogRelay(10);
			logs.Write("private history\n");
			var host = new ConsoleHost { AllowLogin = false };
			string name = NewPipeName();
			using var peer = NewPeer(name);
			using var link = new AuxiliaryLinkClient(name, "/pending", logs, host, new RecordingLogger());
			link.Start();
			await peer.WaitForConnectionAsync(timeout.Token);
			Assert.Equal(1, await ReadByte(peer, timeout.Token));
			Assert.Equal("/pending", await ReadText(peer, timeout.Token));
			await SendLogin(peer, timeout.Token);

			// A command reply is a barrier: the preceding login request has reached the dispatcher.
			await SendCommand(peer, "barrier", timeout.Token);
			Assert.Equal(5, await ReadByte(peer, timeout.Token));
			Assert.Equal(42, await ReadInt(peer, timeout.Token));
			Assert.Equal("command: barrier", await ReadText(peer, timeout.Token));
			Assert.Null(host.Login.Account);
			// Complete the handshake without enabling log forwarding.
			link.AnnounceReady();
			await peer.WriteAsync(new byte[] { 1, 0 }, timeout.Token);
			Assert.Equal(4, await ReadByte(peer, timeout.Token));
			await AssertLoginReply(peer, 42, false, timeout.Token);
			// A later command reply must be next, not a replay packet attributed to the denied console.
			await SendCommand(peer, "after denial", timeout.Token);
			await AssertConsoleLine(peer, "command: after denial", timeout.Token);
		}

		/// <summary>
		/// A busy shard must forget old writes whether or not a console is listening. Turning history off must
		/// discard retained writes without interrupting live forwarding.
		/// </summary>
		[Theory]
		[InlineData(2)]
		[InlineData(0)]
		public void HistoryKeepsOnlyTheConfiguredNumberOfWrites(int limit) {
			using var logs = new ConsoleLogRelay(10);
			logs.Write("old\n");
			logs.Write("before");
			logs.SetCapacity(limit);
			logs.Write(" settings\nlast offline\n");
			logs.QueueSnapshot(history => Assert.Equal(
				limit == 0 ? [] : new[] { "before", " settings\nlast offline\n" }, history));

			// A multiline write and an unterminated fragment each occupy one slot.
			var forwarded = new List<string>();
			logs.SetForwarding(forwarded.Add);
			logs.Write("first live\nsecond live\n");
			logs.Write("partial");
			Assert.Equal(new[] { "first live\nsecond live\n", "partial" }, forwarded);
			logs.QueueSnapshot(history => Assert.Equal(
				limit == 0 ? [] : new[] { "first live\nsecond live\n", "partial" }, history));
		}

		private static string NewPipeName() => "moria-link-test-" + Guid.NewGuid().ToString("N");

		private static void AssertSubscribed(ConsoleLogRelay capture, bool expected) {
			foreach (string name in new[] { nameof(Logger.OnConsoleWrite), nameof(Logger.OnConsoleWriteLine) }) {
				var subscribers = (Delegate) typeof(Logger).GetField(name, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
				bool subscribed = Array.Exists(subscribers?.GetInvocationList() ?? [], handler => ReferenceEquals(handler.Target, capture));
				Assert.Equal(expected, subscribed);
			}
		}
		private static NamedPipeServerStream NewPeer(string name) =>
			new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

		private static async Task Handshake(NamedPipeServerStream peer, CancellationToken token) {
			await peer.WaitForConnectionAsync(token);
			Assert.Equal(1, await ReadByte(peer, token));
			Assert.Equal("/reconnect", await ReadText(peer, token));
			await peer.WriteAsync(new byte[] { 1, 1 }, token);
			Assert.Equal(4, await ReadNonLogPacket(peer, token));
		}

		private static async Task<int> ReadEnd(Stream peer, CancellationToken token) =>
			await peer.ReadAsync(new byte[1], token);

		private static async Task<int> ReadNonLogPacket(Stream peer, CancellationToken token) {
			int id;
			while ((id = await ReadByte(peer, token)) == 2) await ReadText(peer, token);
			return id;
		}

		private static async Task AssertConsoleLine(Stream peer, string expected, CancellationToken token) {
			Assert.Equal(5, await ReadNonLogPacket(peer, token));
			Assert.Equal(42, await ReadInt(peer, token));
			Assert.Equal(expected, await ReadText(peer, token));
		}

		private static async Task AssertLoginReply(Stream peer, int consoleId, bool success, CancellationToken token) {
			Assert.Equal(3, await ReadNonLogPacket(peer, token));
			Assert.Equal(consoleId, await ReadInt(peer, token));
			Assert.Equal("admin", await ReadText(peer, token));
			Assert.Equal(success ? 1 : 0, await ReadByte(peer, token));
		}

		private static async Task<string> ReadHistoryBeforeLiveMarker(Stream peer, int consoleId, string marker, CancellationToken token) {
			var replay = new StringBuilder();
			bool liveStarted = false;
			while (true) {
				int packet = await ReadByte(peer, token);
				if (packet == 2) {
					liveStarted = true;
					if (await ReadText(peer, token) == marker) return replay.ToString();
					continue;
				}
				Assert.False(liveStarted, "A live log overtook replay.");
				Assert.Equal(6, packet);
				Assert.Equal(consoleId, await ReadInt(peer, token));
				replay.Append(await ReadText(peer, token));
			}
		}

		private static async Task<int> ReadByte(Stream peer, CancellationToken token) {
			byte[] bytes = new byte[1];
			await peer.ReadExactlyAsync(bytes, token);
			return bytes[0];
		}

		private static async Task<int> ReadInt(Stream peer, CancellationToken token) {
			byte[] bytes = new byte[4];
			await peer.ReadExactlyAsync(bytes, token);
			return BinaryPrimitives.ReadInt32BigEndian(bytes);
		}

		private static async Task<string> ReadText(Stream peer, CancellationToken token) {
			int count = await ReadInt(peer, token);
			Assert.InRange(count, 0, 100000);
			byte[] bytes = new byte[count];
			await peer.ReadExactlyAsync(bytes, token);
			return Encoding.UTF8.GetString(bytes);
		}

		private static async Task SendLogin(Stream peer, CancellationToken token, int consoleId = 42) {
			using var packet = new MemoryStream();
			packet.WriteByte(2);
			WriteInt(packet, consoleId);
			WriteText(packet, "admin");
			WriteText(packet, "secret");
			await peer.WriteAsync(packet.ToArray(), token);
		}

		private static async Task SendCommand(Stream peer, string command, CancellationToken token) {
			using var packet = new MemoryStream();
			packet.WriteByte(3);
			WriteInt(packet, 42);
			WriteText(packet, "admin");
			WriteText(packet, "secret");
			WriteText(packet, command);
			await peer.WriteAsync(packet.ToArray(), token);
		}

		private static void WriteInt(Stream stream, int value) {
			Span<byte> bytes = stackalloc byte[4];
			BinaryPrimitives.WriteInt32BigEndian(bytes, value);
			stream.Write(bytes);
		}

		private static void WriteText(Stream stream, string text) {
			byte[] bytes = Encoding.UTF8.GetBytes(text);
			WriteInt(stream, bytes.Length);
			stream.Write(bytes);
		}

		private sealed class ConsoleHost : IAuxiliaryConsoleHost {
			internal bool AllowLogin = true;
			internal (string Account, string Password) Login;
			internal Action<string> Output;

			public Task<bool> TryLoginAsync(string account, string password, CancellationToken cancellationToken) {
				Login = (account, password);
				return Task.FromResult(AllowLogin);
			}

			public Task ExecuteAsync(int consoleId, string account, string password, string command,
					Action<string> writeLine, CancellationToken cancellationToken) {
				Output = writeLine;
				writeLine("command: " + command);
				return Task.CompletedTask;
			}
		}
	}
}
