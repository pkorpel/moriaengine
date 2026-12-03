using System;
using System.Threading;
using System.Threading.Tasks;
using SteamEngine.Communication;
using SteamEngine.Communication.NamedPipes;

namespace SteamEngine.AuxiliaryLink {
	/// <summary>One pipe session; callbacks identify this state, not a potentially reused pooled connection.</summary>
	public sealed class AuxiliaryConnection : IConnectionState<NamedPipeConnection<AuxiliaryConnection>, AuxiliaryConnection, string> {
		internal AuxiliaryLinkClient Owner { get; }
		internal NamedPipeConnection<AuxiliaryConnection> Pipe { get; private set; }
		internal TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		internal bool ForwardingKnown { get; set; }
		internal bool ReadySent { get; set; }
		private readonly CancellationTokenSource lifetime;
		internal CancellationToken Token { get; }

		public AuxiliaryConnection() => throw new InvalidOperationException("An auxiliary connection needs its owning client.");
		internal AuxiliaryConnection(AuxiliaryLinkClient owner) {
			Owner = owner;
			lifetime = CancellationTokenSource.CreateLinkedTokenSource(owner.StopToken);
			Token = lifetime.Token;
		}

		/// <summary>Publishes the session before packet reception starts.</summary>
		public void On_Init(NamedPipeConnection<AuxiliaryConnection> conn) {
			Pipe = conn;
			Owner.Connected(this);
		}

		/// <summary>Notifies the owner and releases its reconnect loop without waiting on game work.</summary>
		public void On_Close(string reason) {
			Owner.Disconnected(this);
			Closed.TrySetResult();
			lifetime.Cancel();
			lifetime.Dispose();
		}

		public IEncryption Encryption => null;
		public ICompression Compression => null;
		public bool PacketGroupsJoiningAllowed => false;
		public void On_PacketBeingHandled(IncomingPacket<NamedPipeConnection<AuxiliaryConnection>, AuxiliaryConnection, string> packet) { }
	}
}
