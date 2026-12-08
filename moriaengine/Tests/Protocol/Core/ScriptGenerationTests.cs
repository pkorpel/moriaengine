using System;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

using SteamEngine.Tests.Protocol;

namespace SteamEngine.Tests.Protocol.Core {
	[Collection(ScriptGenerationCollection.Name)]
	public sealed class ScriptGenerationTests {
		private const string Account = "scriptgeneration";
		private const string Load = "Loading script services...";
		private const string Unload = "Unloading script services...";
		private const string Start = "SCRIPT_GENERATION_SERVICE: started";
		private const string Dispose = "SCRIPT_GENERATION_SERVICE: disposed";
		private const string FunctionResult = "SCRIPT_GENERATION_FUNCTION: legacy=42";
		private const string FilesLoaded = "*.def and *.scp script files (";
		private readonly GameServerPairFixture fixture;

		public ScriptGenerationTests(GameServerPairFixture fixture) {
			this.fixture = fixture;
		}

		[Fact]
		public void ScriptGenerationsReplaceRecoverAndUnloadThroughTheLiveServer() {
			string boot = this.fixture.GameOutputSnapshot();
			Assert.Single(boot.Split('\n'), line => line.Contains(Start));
			AssertInOrder(boot, Load, Start, FilesLoaded);
			string resyncFile = this.ResyncFilePath;
			Assert.False(File.Exists(resyncFile), $"'{resyncFile}' is left over from an interrupted run and was loaded at boot; delete it.");
			using var client = CommandPermissionTests.Connect(Account, "GenerationTester");
			string oldFunction;
			try {
				oldFunction = CommandPermissionTests.Ask(this.fixture, client, ".TestScriptGenerationFunction",
					FunctionResult + " resync=missing");
				this.ResyncScriptFile(client, "[function f_test_script_generation_resync]\nreturn 11\n",
					FunctionResult + " resync=11");
				this.ResyncScriptFile(client, "[function f_test_script_generation_resync]\nreturn 123\n",
					FunctionResult + " resync=123");
				this.ResyncScriptFile(client, null, FunctionResult + " resync=unloaded");
			} finally {
				File.Delete(resyncFile);
			}

			int mark = this.fixture.GameOutputSnapshot().Length;
			client.SendSpeech(".serv.recompile");
			Assert.True(this.fixture.WaitForGameOutputSince(Load, mark, TimeSpan.FromSeconds(120)),
				"The server did not load a replacement generation.");

			string newFunction = CommandPermissionTests.Ask(this.fixture, client, ".TestScriptGenerationFunction", FunctionResult);
			Assert.NotEqual(oldFunction, newFunction);
			string reload = this.fixture.GameOutputSnapshot().Substring(mark);
			AssertInOrder(reload, Unload, Dispose, Load, Start, FilesLoaded);
			Assert.DoesNotMatch(@"(?im)^.*f_test_script_generation.*already exists", reload);

			this.FailGenerationAndRetry(client, newFunction);

			mark = this.fixture.GameOutputSnapshot().Length;
			client.SendSpeech(".exitnosave");
			Assert.True(this.fixture.WaitForGameExit(TimeSpan.FromSeconds(30)));
			Assert.Equal(0, this.fixture.GameProcessExitCode);
			AssertInOrder(this.fixture.GameOutputSnapshot().Substring(mark), Unload, Dispose, "Stopping core services...");
		}

		private void ResyncScriptFile(TestGameClient client, string contents, string expectedFunctionResult) {
			string filename = this.ResyncFilePath;
			if (contents == null) File.Delete(filename);
			else File.WriteAllText(filename, contents);

			int mark = this.fixture.GameOutputSnapshot().Length;
			client.SendSpeech(".TestScriptGenerationResync");
			Assert.True(this.fixture.WaitForGameOutputSince("SCRIPT_GENERATION_RESYNC: complete", mark, TimeSpan.FromSeconds(30)),
				"The live server did not complete script-file resync.");
			CommandPermissionTests.Ask(this.fixture, client, ".TestScriptGenerationFunction", expectedFunctionResult);
		}

		// Gitignored, so an interrupted run can't commit it.
		private string ResyncFilePath => Path.Combine(this.fixture.RepoRoot, "scripts", "Tests", "ScriptGenerationResync.scp");

		private void FailGenerationAndRetry(TestGameClient client, string previousFunction) {
			// Log in before pausing the game; the same session must still be able to issue retry.
			using var console = new TcpClient();
			console.Connect(IPAddress.Loopback, 2594);
			using NetworkStream stream = console.GetStream();
			stream.ReadTimeout = 10_000;
			using var request = new MemoryStream();
			request.WriteByte(0); // RequestLoginPacket
			WriteConsoleString(request, Account);
			WriteConsoleString(request, Account);
			request.WriteTo(stream);
			int serverId = ReadEnabledGameConsole(stream);

			string failureFile = Path.Combine(Path.GetTempPath(),
				"moria-script-generation-fail-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
			int mark = this.fixture.GameOutputSnapshot().Length;
			try {
				using (File.Create(failureFile)) { }
				client.SendSpeech(".serv.recompile");
				const string paused = "Script recompiling failed, pausing until it has been retried and succeeds.";
				Assert.True(this.fixture.WaitForGameOutputSince(paused, mark, TimeSpan.FromSeconds(120)),
					"The failed replacement generation did not pause the game for retry.");
				string failed = this.fixture.GameOutputSnapshot().Substring(mark);
				AssertInOrder(failed, Unload, Dispose, Load, "SCRIPT_GENERATION_SERVICE: forced failure", Dispose, paused);
				Assert.DoesNotContain(Start, failed);
				Assert.DoesNotContain(FilesLoaded, failed);
				Assert.False(this.fixture.GameProcessHasExited);
			} finally {
				File.Delete(failureFile);
			}

			mark = this.fixture.GameOutputSnapshot().Length;
			request.SetLength(0);
			request.WriteByte(3); // CommandLinePacket
			WriteConsoleInt(request, serverId);
			WriteConsoleString(request, "retry");
			request.WriteTo(stream);
			Assert.True(this.fixture.WaitForGameOutputSince("Compiling scripts...", mark, TimeSpan.FromSeconds(15)),
				"The console did not deliver retry to the paused game server.");
			Assert.True(this.fixture.WaitForGameOutputSince(FilesLoaded, mark, TimeSpan.FromSeconds(120)),
				"Retry did not start a fresh script generation.");
			string recovered = CommandPermissionTests.Ask(this.fixture, client, ".TestScriptGenerationFunction", FunctionResult);
			Assert.NotEqual(previousFunction, recovered);
			string retry = this.fixture.GameOutputSnapshot().Substring(mark);
			AssertInOrder(retry, Load, Start, FilesLoaded, FunctionResult);
			Assert.DoesNotContain("Starting core services...", retry);
		}

		private static int ReadEnabledGameConsole(Stream stream) {
			Span<byte> field = stackalloc byte[4];
			while (true) {
				int packet = stream.ReadByte();
				switch (packet) {
					case 1: // OpenCommandWindow
					case 4: // SendString
					case 5: // SendStringLine
						stream.ReadExactly(field); // window id
						stream.ReadExactly(field); // UTF-8 byte length
						stream.ReadExactly(new byte[BinaryPrimitives.ReadInt32BigEndian(field)]);
						break;
					case 3: // EnableCommandLine
						stream.ReadExactly(field);
						int serverId = BinaryPrimitives.ReadInt32BigEndian(field);
						if (serverId != 0) { // zero identifies the auxiliary server itself
							return serverId;
						}
						break;
					default:
						throw new InvalidDataException($"Unexpected remote-console packet {packet} during login.");
				}
			}
		}

		private static void WriteConsoleString(Stream stream, string value) {
			byte[] encoded = Encoding.UTF8.GetBytes(value);
			WriteConsoleInt(stream, encoded.Length);
			stream.Write(encoded);
		}

		private static void WriteConsoleInt(Stream stream, int value) {
			Span<byte> field = stackalloc byte[4];
			BinaryPrimitives.WriteInt32BigEndian(field, value);
			stream.Write(field);
		}

		private static void AssertInOrder(string output, params string[] markers) {
			int position = 0;
			foreach (string marker in markers) {
				int found = output.IndexOf(marker, position, StringComparison.Ordinal);
				Assert.True(found >= 0, $"Expected '{marker}' after offset {position}.");
				position = found + marker.Length;
			}
		}

		[CollectionDefinition(Name, DisableParallelization = true)]
		public sealed class ScriptGenerationCollection : ICollectionFixture<GameServerPairFixture> {
			public const string Name = "ScriptGeneration";
		}
	}
}
