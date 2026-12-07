using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using SteamEngine.AuxiliaryServer.ConsoleServer;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Communication.NamedPipes;

namespace SteamEngine.AuxiliaryServer.SEGameServers {
	public sealed class SEGameServerProtocol : IProtocol<NamedPipeConnection<SEGameServerClient>, SEGameServerClient, string> {
		[SuppressMessage("Microsoft.Design", "CA1006:DoNotNestGenericTypesInMemberSignatures")]
		/// <summary>Acquires the decoder for an incoming shard-link packet ID.</summary>
		public IncomingPacket<NamedPipeConnection<SEGameServerClient>, SEGameServerClient, string> GetPacketImplementation(byte id) {
			switch (id) {
				case 0x01:
					return Pool<IdentifyGameServerPacket>.Acquire();

				case 0x02:
					return Pool<LogStringPacket>.Acquire();

				case 0x03:
					return Pool<ConsoleLoginReplyPacket>.Acquire();

				case 0x04:
					return Pool<StartupFinishedPacket>.Acquire();

				case 0x05:
					return Pool<ConsoleWriteLinePacket>.Acquire();

				case 0x06:
					return Pool<ConsoleLogStringPacket>.Acquire();
			}

			return null;
		}
	}

	public abstract class SEGameServerIncomingPacket : IncomingPacket<NamedPipeConnection<SEGameServerClient>, SEGameServerClient, string> {
	}

	public sealed class IdentifyGameServerPacket : SEGameServerIncomingPacket {
		string steamengineIniPath;

		protected override ReadPacketResult Read() {
			this.steamengineIniPath = this.DecodeUTF8String();

			return ReadPacketResult.Success;
		}

		protected override void Handle(NamedPipeConnection<SEGameServerClient> conn, SEGameServerClient state) {
			Console.WriteLine(state + " identified (steamengine.ini at '" + this.steamengineIniPath + "')");
			SEGameServerSetup setup = Settings.RememberGameServer(this.steamengineIniPath);
			state.SetIdentificationData(setup);
			state.Host.GameServers.AddGameServer(state);

			if (state.Host.Consoles.AllConsolesCount > 0) {
				foreach (ConsoleClient console in state.Host.Consoles.AllConsoles) {
					console.OpenCmdWindow(state.Setup.Name, state.ServerUid);
					console.TryLoginToGameServer(state);
				}
			}
			// A forwarding decision completes the link handshake even when no consoles are connected.
			state.RequestSendingLogStr(state.Host.Consoles.AllConsolesCount > 0);
		}
	}

	public sealed class LogStringPacket : SEGameServerIncomingPacket {
		string str;

		protected override ReadPacketResult Read() {
			this.str = this.DecodeUTF8String();
			return ReadPacketResult.Success;
		}

		protected override void Handle(NamedPipeConnection<SEGameServerClient> conn, SEGameServerClient state) {
			//Console.WriteLine(state+": "+str);
			state.WriteToMyConsoles(this.str);
		}
	}

	[SuppressMessage("Microsoft.Performance", "CA1812:AvoidUninstantiatedInternalClasses")]
	internal sealed class ConsoleLoginReplyPacket : SEGameServerIncomingPacket {
		int consoleId;
		string accName;
		bool loginSuccessful;

		protected override ReadPacketResult Read() {
			this.consoleId = this.DecodeInt();
			this.accName = this.DecodeUTF8String();
			this.loginSuccessful = this.DecodeBool();
			return ReadPacketResult.Success;
		}

		protected override void Handle(NamedPipeConnection<SEGameServerClient> conn, SEGameServerClient state) {
			state.SetStartupFinished(true);

			ConsoleClient console = state.Host.Consoles.GetClientByUid(
				(ConsoleId) this.consoleId);
			if (console != null) {
				if (this.loginSuccessful) {
					console.SetLoggedInTo(state);
				} else {
					console.CloseCmdWindow(state.ServerUid);

					ICollection<GameServer> serversLoggedIn = state.Host.GameServers.AllServersWhereLoggedIn(console);
					if (serversLoggedIn.Count == 0) {
						Settings.ForgetUser(console.AccountName);
						console.SendLoginFailedAndClose("GameServer '" + state.Setup.Name + "' rejected username '" + this.accName + "' and/or it's password.");
					}
				}
			}
		}
	}


	public sealed class StartupFinishedPacket : SEGameServerIncomingPacket {
		protected override ReadPacketResult Read() {
			return ReadPacketResult.Success;
		}

		protected override void Handle(NamedPipeConnection<SEGameServerClient> conn, SEGameServerClient state) {
			state.SetStartupFinished(true);
		}
	}

	[SuppressMessage("Microsoft.Performance", "CA1812:AvoidUninstantiatedInternalClasses")]
	internal sealed class ConsoleWriteLinePacket : SEGameServerIncomingPacket {
		int consoleId;
		string line;

		protected override ReadPacketResult Read() {
			this.consoleId = this.DecodeInt();
			this.line = this.DecodeUTF8String();
			return ReadPacketResult.Success;
		}

		protected override void Handle(NamedPipeConnection<SEGameServerClient> conn, SEGameServerClient state) {
			ConsoleClient console = state.Host.Consoles.GetClientByUid((ConsoleId) this.consoleId);
			if (console != null) {
				console.WriteLine(state.ServerUid, this.line);
			}
		}
	}

	internal sealed class ConsoleLogStringPacket : SEGameServerIncomingPacket {
		private ConsoleId consoleId;
		private string text;

		protected override ReadPacketResult Read() {
			consoleId = (ConsoleId) this.DecodeInt();
			text = this.DecodeUTF8String();
			return ReadPacketResult.Success;
		}

		protected override void Handle(NamedPipeConnection<SEGameServerClient> conn, SEGameServerClient state) {
			var console = state.Host.Consoles.GetClientByUid(consoleId);
			if (console != null && state.Host.GameServers.IsLoggedIn(console, state)) {
				console.Write(state.ServerUid, text);
			}
		}
	}
}
