using System;
using System.Buffers.Binary;
using System.Text;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>Stateless payload readers and matchers for public world packets.</summary>
	internal static class WorldPackets {
		/// <summary>Matches a ground-item packet, accounting for optional stack amount and direction fields.</summary>
		internal static bool GroundItem(byte[] p, int uid, int model, int x, int y, int z) {
			// Payloads omit the opcode but retain the dynamic packet's two-byte length.
			// The serial's high bit inserts an amount after the model; X's high bit inserts a direction before Z.
			int offset = (BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(2)) & 0x80000000) != 0 ? 10 : 8;
			int rawX = U16(p, offset);
			int rawY = U16(p, offset + 2);
			int zOffset = offset + 4 + ((rawX & 0x8000) != 0 ? 1 : 0);
			return Uid(p, 2) == uid && U16(p, 6) == model &&
				(rawX & 0x7FFF) == x && (rawY & 0x3FFF) == y && (sbyte) p[zOffset] == z;
		}

		/// <summary>Matches a mobile update's serial, position and facing, optionally checking its running flag.</summary>
		internal static bool MobileAt(byte[] p, int uid, int x, int y, int z, int direction, bool? running = null) =>
			Uid(p, 0) == uid && U16(p, 6) == x && U16(p, 8) == y && (sbyte) p[10] == z &&
			(p[11] & 7) == direction && (!running.HasValue || ((p[11] & 0x80) != 0) == running.Value);

		/// <summary>Matches a newly visible mobile's serial, position and facing.</summary>
		internal static bool DrawMobileAt(byte[] p, int uid, int x, int y, int z, int direction) =>
			Uid(p, 2) == uid && U16(p, 8) == x && U16(p, 10) == y && (sbyte) p[12] == z && (p[13] & 7) == direction;

		/// <summary>Matches Unicode speech text and, when supplied, the speaker's serial.</summary>
		internal static bool Speech(byte[] p, string text, int? uid = null) =>
			(!uid.HasValue || Uid(p, 2) == uid.Value) && Encoding.BigEndianUnicode.GetString(p, 47, p.Length - 49) == text;

		/// <summary>Decodes a raw big-endian serial: bytes 40 00 00 09 at offset zero yield 1073741833.</summary>
		internal static uint Serial(byte[] p, int offset) => BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(offset));

		/// <summary>Decodes a flagged big-endian serial: bytes 40 00 00 09 at offset zero yield 9.</summary>
		internal static int Uid(byte[] p, int offset) => (int) (Serial(p, offset) & 0x3FFFFFFF);

		/// <summary>Decodes a big-endian unsigned word: bytes 0A 12 at offset zero yield 2578.</summary>
		internal static int U16(byte[] p, int offset) => BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(offset));
	}
}
