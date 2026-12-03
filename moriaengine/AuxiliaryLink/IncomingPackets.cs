using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Communication.NamedPipes;

namespace SteamEngine.AuxiliaryLink {
	internal sealed class AuxiliaryProtocol : IProtocol<NamedPipeConnection<AuxiliaryConnection>, AuxiliaryConnection, string> {
		/// <summary>Maps the auxiliary peer's packet IDs to pooled request decoders.</summary>
		public IncomingPacket<NamedPipeConnection<AuxiliaryConnection>, AuxiliaryConnection, string> GetPacketImplementation(
				byte id, NamedPipeConnection<AuxiliaryConnection> conn, AuxiliaryConnection state, out bool discardAfterReading) {
			discardAfterReading = false;
			return id switch {
				0x01 => Pool<ForwardingRequest>.Acquire(),
				0x02 => Pool<LoginRequest>.Acquire(),
				0x03 => Pool<CommandRequest>.Acquire(),
				_ => null,
			};
		}
	}

	public abstract class AuxiliaryIncomingPacket : IncomingPacket<NamedPipeConnection<AuxiliaryConnection>, AuxiliaryConnection, string> {
	}

	public sealed class ForwardingRequest : AuxiliaryIncomingPacket {
		private bool enabled;
		protected override ReadPacketResult Read() {
			enabled = DecodeByte() != 0;
			return ReadPacketResult.Success;
		}
		protected override void Handle(NamedPipeConnection<AuxiliaryConnection> conn, AuxiliaryConnection state) =>
			state.Owner.SetForwarding(state, enabled);
	}

	public sealed class LoginRequest : AuxiliaryIncomingPacket {
		private int consoleId;
		private string account, password;
		protected override ReadPacketResult Read() {
			consoleId = DecodeInt();
			account = DecodeUTF8String();
			password = DecodeUTF8String();
			return ReadPacketResult.Success;
		}
		protected override void Handle(NamedPipeConnection<AuxiliaryConnection> conn, AuxiliaryConnection state) =>
			state.Owner.Login(state, consoleId, account, password);
	}

	public sealed class CommandRequest : AuxiliaryIncomingPacket {
		private int consoleId;
		private string account, password, command;
		protected override ReadPacketResult Read() {
			consoleId = DecodeInt();
			account = DecodeUTF8String();
			password = DecodeUTF8String();
			command = DecodeUTF8String();
			return ReadPacketResult.Success;
		}
		protected override void Handle(NamedPipeConnection<AuxiliaryConnection> conn, AuxiliaryConnection state) =>
			state.Owner.Execute(state, consoleId, account, password, command);
	}
}
