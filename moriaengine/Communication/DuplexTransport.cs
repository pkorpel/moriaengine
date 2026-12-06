using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace SteamEngine.Communication {
	/// <summary>One full-duplex byte stream. Writes report their progress and may be partial.</summary>
	public interface IDuplexTransport : IDisposable {
		bool IsConnected { get; }
		ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);
		ValueTask<int> WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken);
	}

	internal sealed class SocketTransport(Socket socket) : IDuplexTransport {
		public bool IsConnected => socket.Connected;
		public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
			socket.ReceiveAsync(buffer, SocketFlags.None, cancellationToken);
		public ValueTask<int> WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken) =>
			socket.SendAsync(buffer, SocketFlags.None, cancellationToken);
		public void Dispose() => socket.Dispose();
	}

	internal sealed class StreamTransport(Stream stream, Func<bool> isConnected) : IDuplexTransport {
		public bool IsConnected => isConnected();
		public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
			stream.ReadAsync(buffer, cancellationToken);

		/// <summary>Writes the entire stream segment and reports its length.</summary>
		public async ValueTask<int> WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken) {
			await stream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
			return buffer.Length;
		}

		public void Dispose() => stream.Dispose();
	}
}
