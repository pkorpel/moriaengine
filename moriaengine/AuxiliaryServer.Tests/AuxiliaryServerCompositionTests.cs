using System;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using SteamEngine.AuxiliaryServer;
using SteamEngine.Common;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Networking {
	public sealed class AuxiliaryServerCompositionTests {
		/// <summary>Separate hosts attach and detach their own console and shard sessions independently.</summary>
		[Fact]
		public async Task DisposingOneHostDetachesOnlyItsSessions() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var firstGate = new object();
			var secondGate = new object();
			string firstPipe = PipeName();
			string secondPipe = PipeName();
			using var first = CreateHost(firstGate, firstPipe);
			using var second = CreateHost(secondGate, secondPipe);
			first.Start();
			second.Start();

			// Real connections must be attached to both process registries before either is disposed.
			using var firstShard = new NamedPipeClientStream(".", firstPipe, PipeDirection.InOut, PipeOptions.Asynchronous);
			using var secondShard = new NamedPipeClientStream(".", secondPipe, PipeDirection.InOut, PipeOptions.Asynchronous);
			await firstShard.ConnectAsync(timeout.Token);
			await secondShard.ConnectAsync(timeout.Token);
			using var firstConsole = new TcpClient();
			using var secondConsole = new TcpClient();
			await firstConsole.ConnectAsync(IPAddress.Loopback, first.ConsoleEndpoint.Port, timeout.Token);
			await secondConsole.ConnectAsync(IPAddress.Loopback, second.ConsoleEndpoint.Port, timeout.Token);
			await WaitUntilAsync(() => HasSessions(first, firstGate, 1, 1)
				&& HasSessions(second, secondGate, 1, 1), timeout.Token);

			lock (firstGate) lock (secondGate) {
				Assert.NotSame(first.GameServers.AllRunningGameServers.Single(), second.GameServers.AllRunningGameServers.Single());
			}

			// Closing one host synchronously detaches its sessions without affecting the other host.
			first.Dispose();
			Assert.True(HasSessions(first, firstGate, 0, 0));
			Assert.True(HasSessions(second, secondGate, 1, 1));
			second.Dispose();
			Assert.True(HasSessions(second, secondGate, 0, 0));
		}

		/// <summary>A failed console bind releases the earlier login listener and leaves another host running.</summary>
		[Fact]
		public async Task FailedBindReleasesPartialHostWithoutStoppingAnother() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var gate = new object();
			using var running = CreateHost(gate, PipeName());
			running.Start();

			// Reserve the second host's console port and choose an otherwise free login port.
			using var blocker = NewListeningSocket();
			int blockedPort = ((IPEndPoint) blocker.LocalEndPoint).Port;
			int loginPort;
			using (var probe = NewListeningSocket()) {
				loginPort = ((IPEndPoint) probe.LocalEndPoint).Port;
			}
			using var failing = new AuxiliaryServerHost(new object(), CancellationToken.None,
				new IPEndPoint(IPAddress.Loopback, loginPort), new IPEndPoint(IPAddress.Loopback, blockedPort),
				PipeName(), 0, () => { }, Array.Empty<IGameServerSetup>(), new RecordingLogger());
			Assert.Throws<FatalException>(failing.Start);

			// The failed host is still in scope, so rebinding proves startup performed its own cleanup.
			using var rebound = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
			rebound.Bind(new IPEndPoint(IPAddress.Loopback, loginPort));
			using var console = new TcpClient();
			await console.ConnectAsync(IPAddress.Loopback, running.ConsoleEndpoint.Port, timeout.Token);
			await WaitUntilAsync(() => HasSessions(running, gate, 1, 0), timeout.Token);
		}

		/// <summary>Logger forwarding does not wait for the host gate and tolerates concurrent session churn.</summary>
		[Fact]
		public async Task LoggerForwardingSurvivesConcurrentAttachAndClose() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
			var gate = new object();
			using var host = CreateHost(gate, PipeName());
			host.Start();

			// A logger caller must finish even while another thread owns the host gate.
			Task underGate;
			lock (gate) {
				underGate = Task.Run(() => SteamEngine.Common.Logger.WriteLine((LogStr) "aux-gate-probe"));
				Assert.True(underGate.Wait(TimeSpan.FromSeconds(5)));
			}
			await underGate;

			// Repeated authenticated attachments and closes overlap real logger callbacks.
			using var stop = new CancellationTokenSource();
			int writes = 0;
			Task writer = Task.Run(() => {
				while (!stop.IsCancellationRequested) {
					SteamEngine.Common.Logger.WriteLine((LogStr) "aux-forward-probe");
					Interlocked.Increment(ref writes);
					Thread.Sleep(1);
				}
			});
			try {
				for (int i = 0; i < 12; i++) {
					using var console = new TcpClient();
					await console.ConnectAsync(IPAddress.Loopback, host.ConsoleEndpoint.Port, timeout.Token);
					await WaitUntilAsync(() => HasSessions(host, gate, 1, 0), timeout.Token);
					lock (gate) host.Consoles.AllConsoles.Single().SetLoggedInToAux(false);
					int before = Volatile.Read(ref writes);
					await WaitUntilAsync(() => Volatile.Read(ref writes) > before, timeout.Token);
					console.Close();
					await WaitUntilAsync(() => HasSessions(host, gate, 0, 0), timeout.Token);
				}
			} finally {
				stop.Cancel();
				await writer.WaitAsync(timeout.Token);
			}
			Assert.True(writes > 0);
		}

		/// <summary>Sphere scheduling starts with the owning host, retries callback failures, and stops with it.</summary>
		[Fact]
		public async Task SphereSchedulerUsesPublishedHostAndReschedulesAfterFailure() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
			var section = new IniFileSection("SphereServer", "");
			section.SetValue("exitLaterParam", 0, null);
			section.SetValue("exitLaterDailySchedule", "2000-01-01T00:00:00", null);
			int calls = 0;
			var second = new TaskCompletionSource<GameServersManager>(TaskCreationOptions.RunContinuationsAsynchronously);
			var third = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var sphere = new SphereServerSetup(section, _ => ("Test sphere", 2595), manager => {
				int count = Interlocked.Increment(ref calls);
				if (count == 1) throw new InvalidOperationException("test callback failure");
				if (count == 2) second.TrySetResult(manager);
				else third.TrySetResult();
			});
			using var host = new AuxiliaryServerHost(new object(), CancellationToken.None,
				new IPEndPoint(IPAddress.Loopback, 0), new IPEndPoint(IPAddress.Loopback, 0),
				PipeName(), 0, () => { }, new IGameServerSetup[] { sphere }, new RecordingLogger());

			// Construction alone must not arm a timer before the host is published and started.
			await Task.Delay(1300, timeout.Token);
			Assert.Equal(0, Volatile.Read(ref calls));
			host.Start();
			Assert.Same(host.GameServers, await second.Task.WaitAsync(timeout.Token));

			// A disposed host must not dispatch the next timer callback.
			host.Dispose();
			Assert.NotSame(third.Task, await Task.WhenAny(third.Task, Task.Delay(1300, timeout.Token)));
		}

		private static AuxiliaryServerHost CreateHost(object gate, string pipe) =>
			new(gate, CancellationToken.None, new IPEndPoint(IPAddress.Loopback, 0),
				new IPEndPoint(IPAddress.Loopback, 0), pipe, 0, () => { }, Array.Empty<IGameServerSetup>(), new RecordingLogger());

		private static string PipeName() => "moria-aux-composition-" + Guid.NewGuid().ToString("N");

		/// <summary>Returns a listening loopback socket with an OS-selected port.</summary>
		private static Socket NewListeningSocket() {
			var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
			socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
			socket.Listen(1);
			return socket;
		}

		/// <summary>Reads both session registries while holding their host's dispatch gate.</summary>
		private static bool HasSessions(AuxiliaryServerHost host, object gate, int consoles, int shards) {
			lock (gate) {
				return host.Consoles.AllConsolesCount == consoles && host.GameServers.AllRunningGameServers.Count == shards;
			}
		}

		/// <summary>Waits for an asynchronous attachment or fails when the test deadline expires.</summary>
		private static async Task WaitUntilAsync(Func<bool> predicate, CancellationToken timeout) {
			while (!predicate()) {
				await Task.Delay(10, timeout);
			}
		}
	}
}
