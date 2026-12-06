using SteamEngine.Communication;
using SteamEngine.Networking;
using Xunit;

namespace SteamEngine.Tests.Networking {
	public sealed class GameEncryptionTests {
		/// <summary>A fragmented plaintext handshake is not classified until its seed can be compared.</summary>
		[Fact]
		public void WaitsForCompletePlaintextSeedBeforeChoosingEncryption() {
			byte[] handshake = [1, 2, 3, 4, 0x91, 1, 2, 3, 4];
			var encryption = new GameEncryption();
			for (int length = 5; length < handshake.Length; length++) {
				Assert.Equal(EncryptionInitResult.NotEnoughData, encryption.Init(handshake, 0, length, out int used));
				Assert.Equal(0, used);
			}
			Assert.Equal(EncryptionInitResult.SuccessNoEncryption,
				encryption.Init(handshake, 0, handshake.Length, out int consumed));
			Assert.Equal(4, consumed);
		}
	}
}
