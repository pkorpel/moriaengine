using System.Diagnostics.CodeAnalysis;
using SteamEngine.Communication;

namespace SteamEngine.AuxiliaryLink {

	public class IdentifyGameServerPacket : OutgoingPacket {
		string steamengineIniPath;

		public void Prepare(string shardDirectory) {
			this.steamengineIniPath = shardDirectory;
		}

		public override byte Id {
			get {
				return 0x01;
			}
		}

		protected override void Write() {
			this.EncodeUTF8String(this.steamengineIniPath);
		}
	}


	public class LogStringPacket : OutgoingPacket {
		string str;

		[SuppressMessage("Microsoft.Maintainability", "CA1500:VariableNamesShouldNotMatchFieldNames", MessageId = "str")]
		public void Prepare(string str) {
			this.str = str;
		}

		public override byte Id {
			get {
				return 0x02;
			}
		}

		protected override void Write() {
			this.EncodeUTF8String(this.str);
		}
	}

	public class ReplyAccountLoginPacket : OutgoingPacket {
		int consoleId;
		string accName;
		bool loginSuccessful;

		[SuppressMessage("Microsoft.Maintainability", "CA1500:VariableNamesShouldNotMatchFieldNames", MessageId = "accName"), SuppressMessage("Microsoft.Maintainability", "CA1500:VariableNamesShouldNotMatchFieldNames", MessageId = "loginSuccessful"), SuppressMessage("Microsoft.Maintainability", "CA1500:VariableNamesShouldNotMatchFieldNames", MessageId = "consoleId")]
		public void Prepare(int consoleId, string accName, bool loginSuccessful) {
			this.consoleId = consoleId;
			this.accName = accName;
			this.loginSuccessful = loginSuccessful;
		}

		public override byte Id {
			get {
				return 0x03;
			}
		}

		protected override void Write() {
			this.EncodeInt(this.consoleId);
			this.EncodeUTF8String(this.accName);
			this.EncodeBool(this.loginSuccessful);
		}
	}

	internal class StartupFinishedPacket : OutgoingPacket {
		public static readonly PacketGroup group = InitGroup();

		private static PacketGroup InitGroup() {
			PacketGroup group = PacketGroup.CreateFreePG();
			group.AddPacket(new StartupFinishedPacket());
			return group;
		}

		public override byte Id {
			get {
				return 0x04;
			}
		}

		protected override void Write() {
		}
	}

	public class ConsoleWriteLinePacket : OutgoingPacket {
		int consoleId;
		string line;

		[SuppressMessage("Microsoft.Maintainability", "CA1500:VariableNamesShouldNotMatchFieldNames", MessageId = "consoleId"), SuppressMessage("Microsoft.Maintainability", "CA1500:VariableNamesShouldNotMatchFieldNames", MessageId = "line")]
		public void Prepare(int consoleId, string line) {
			this.consoleId = consoleId;
			this.line = line;
		}

		public override byte Id {
			get {
				return 0x05;
			}
		}

		protected override void Write() {
			this.EncodeInt(this.consoleId);
			this.EncodeUTF8String(this.line);
		}
	}

	public sealed class ConsoleLogStringPacket : OutgoingPacket {
		private int consoleId;
		private string text;

		public void Prepare(int target, string fragment) {
			consoleId = target;
			text = fragment;
		}

		public override byte Id => 0x06;

		protected override void Write() {
			EncodeInt(consoleId);
			EncodeUTF8String(text);
		}
	}
}
