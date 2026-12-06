using System;
using System.Net;
using System.Threading;
using SteamEngine.Communication;
using SteamEngine.Communication.TCP;
using SteamEngine.Orchestration;

namespace SteamEngine.Networking {
	/// <summary>Accepts game client connections while the world is running.</summary>
	internal interface IGameListener {
		/// <summary>The bound local endpoint, or null when not listening.</summary>
		IPEndPoint BoundEndpoint { get; }

		/// <summary>Binds the game port. A failed bind leaves nothing running and throws.</summary>
		void StartListening();

		/// <summary>Closes the listener and cancels its connections. Does nothing when not listening.</summary>
		void StopListening();
	}

	/// <summary>Process-lifetime owner of the game client transport.</summary>
	internal sealed class GameListenerService(GameListenerConfiguration settings, ILogger log,
			IProtocol<TcpConnection<GameState>, GameState, IPEndPoint> protocol,
			IConnectionHost<TcpConnection<GameState>, GameState, IPEndPoint> host) : ICoreService, IGameListener, IDisposable {
		private TcpServer<GameState> server;
		private CancellationTokenSource stop;

		public IPEndPoint BoundEndpoint => server?.BoundTo;

		// Binding waits for the loaded world, so Main calls StartListening later.
		public void Init() { }

		public void StartListening() {
			if (server != null) {
				throw new InvalidOperationException("The game listener is already listening.");
			}

			// The listener token cancels all connections created during this run.
			stop = new CancellationTokenSource();
			server = new TcpServer<GameState>(protocol, host, stop.Token,
				new ConnectionOptions { MaxPendingBytes = settings.maxPendingBytes });
			try {
				server.Bind(new IPEndPoint(IPAddress.Any, settings.game));
			} catch {
				StopListening();
				throw;
			}
			log.WriteLine("Listening on port " + server.BoundTo.Port);
		}

		public void StopListening() {
			if (server == null) {
				return;
			}

			IPEndPoint bound = server.BoundTo;
			server.Dispose();
			stop.Cancel();
			stop.Dispose();
			server = null;
			stop = null;
			if (bound != null) {
				log.WriteLine("Stopped listening on port " + bound.Port);
			}
		}

		public void Dispose() => StopListening();
	}
}
