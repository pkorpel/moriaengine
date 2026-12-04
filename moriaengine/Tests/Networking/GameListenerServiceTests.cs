using System.Linq;
using System.Net;
using System.Net.Sockets;
using SteamEngine.Common;
using SteamEngine.Networking;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Networking {
	[Collection(EngineCollection.Name)]
	public sealed class GameListenerServiceTests {
		/// <summary>The service holds the game port only between StartListening and StopListening, and logs both.</summary>
		[Fact]
		public void ListensUntilStoppedThenReleasesThePort() {
			var log = new RecordingLogger();
			using var service = new GameListenerService(new GameListenerConfiguration { game = 0 }, log);
			service.Init();
			Assert.Null(service.BoundEndpoint);

			service.StartListening();
			int port = service.BoundEndpoint.Port;
			Assert.False(CanBind(port));

			service.StopListening();
			Assert.Null(service.BoundEndpoint);
			Assert.True(CanBind(port));
			Assert.Equal(["Listening on port " + port, "Stopped listening on port " + port],
				log.Entries.Select(e => e.Message.ToString()));
		}

		/// <summary>A taken port fails the start without leaving a half-started transport, so a later start works.</summary>
		[Fact]
		public void FailedBindLeavesNothingRunning() {
			using var blocker = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
			blocker.Bind(new IPEndPoint(IPAddress.Any, 0));
			blocker.Listen(1);
			ushort port = (ushort) ((IPEndPoint) blocker.LocalEndPoint).Port;
			using var service = new GameListenerService(new GameListenerConfiguration { game = port }, new RecordingLogger());

			Assert.Throws<FatalException>(service.StartListening);
			Assert.Null(service.BoundEndpoint);

			blocker.Close();
			service.StartListening();
			Assert.Equal(port, service.BoundEndpoint.Port);
		}

		private static bool CanBind(int port) {
			using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
			try {
				probe.Bind(new IPEndPoint(IPAddress.Any, port));
				return true;
			} catch (SocketException) {
				return false;
			}
		}
	}
}
