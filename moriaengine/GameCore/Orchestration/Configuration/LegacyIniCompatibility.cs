using System;
using System.Globalization;
using System.IO;
using System.Text;
using SharpConfig;
using SteamEngine.Common;

namespace SteamEngine.Orchestration {
	/// <summary>
	/// Temporary compatibility layer for the old <c>steamengine.ini</c> format. Once all installations have
	/// migrated off that format, remove this class and let the store use SharpConfig directly.
	/// </summary>
	internal static class LegacyIniCompatibility {
		/// <summary>
		/// Preserves literal quotes and semicolons and registers the legacy scalar conversions:
		/// <c>0x394</c> and <c>0394</c> read as 916, and <c>on</c>/<c>off</c> read as <c>True</c>/<c>False</c>.
		/// </summary>
		internal static void ConfigureSharpConfig() {
			// Match the IniFile reader's treatment of quotes and semicolons in scalar values.
			Configuration.ValidCommentChars.Remove(';');
			Configuration.OutputRawStringValues = true;

			// Keep the legacy spellings on input; write decimal numbers and standard Boolean strings.
			Replace(new BoolConverter());
			Replace(new Converter<byte>(ConvertTools.TryParseByte));
			Replace(new Converter<ushort>(ConvertTools.TryParseUInt16));
			Replace(new Converter<int>(ConvertTools.TryParseInt32));
			Replace(new Converter<double>(ConvertTools.TryParseDouble));
		}

		internal static Configuration Load(string path) => Configuration.LoadFromString(ReadLegacyIni(path));

		/// <summary>
		/// Normalizes legacy assignments and comments without changing line numbers or comment text:
		/// <c>maxConnections 123 // cap</c> becomes <c>maxConnections=123 # cap</c>.
		/// </summary>
		private static string ReadLegacyIni(string path) {
			var source = new StringBuilder();
			bool multiline = false;
			foreach (string rawLine in File.ReadLines(path)) {
				// Leave multiline value contents verbatim up to the exact closing delimiter.
				if (multiline) {
					source.AppendLine(rawLine);
					multiline = rawLine != "]]";
					continue;
				}

				// Section comments start after the closing bracket; on other lines the first marker wins.
				string line = rawLine.Trim();
				bool isSection = line.StartsWith('[');
				int commentSearchStart = isSection ? line.IndexOf(']') + 1 : 0;
				int slash = line.IndexOf("//", commentSearchStart, StringComparison.Ordinal);
				int hash = line.IndexOf('#', commentSearchStart);
				bool legacyComment = slash >= 0 && (hash < 0 || slash < hash);
				int contentEnd = legacyComment ? slash : hash >= 0 ? hash : line.Length;
				if (legacyComment) line = string.Concat(line.AsSpan(0, slash), "#", line.AsSpan(slash + 2));

				if (!isSection && contentEnd > 0) {
					multiline = NormalizeAssignment(ref line, contentEnd);
				}
				source.AppendLine(line);
			}
			return source.ToString();
		}

		/// <summary>Adds an equals sign to a bare key followed by whitespace and checks for a multiline value.</summary>
		private static bool NormalizeAssignment(ref string line, int contentEnd) {
			int equals = line.IndexOf('=');
			if (line.StartsWith('"')) {
				int close = 0;
				do {
					close = line.IndexOf('"', close + 1);
				} while (close > 0 && line[close - 1] == '\\');
				equals = close > 0 ? line.IndexOf('=', close + 1) : -1;
			} else {
				int separator = 0;
				while (separator < contentEnd && line[separator] != '=' && !char.IsWhiteSpace(line[separator])) {
					separator++;
				}
				if (separator < contentEnd && line[separator] != '=') {
					var value = line.AsSpan(separator, contentEnd - separator).TrimStart();
					if (value.IsEmpty || value[0] != '=') {
						line = line.Insert(separator, "=");
						equals = separator;
						contentEnd++;
					}
				}
			}
			return equals >= 0 && equals < contentEnd
				&& line.AsSpan(equals + 1, contentEnd - equals - 1).Trim().SequenceEqual("[[");
		}

		private static void Replace(ITypeStringConverter converter) {
			if (Configuration.FindTypeStringConverter(converter.ConvertibleType) != null) {
				Configuration.DeregisterTypeStringConverter(converter.ConvertibleType);
			}
			Configuration.RegisterTypeStringConverter(converter);
		}

		private delegate bool TryParse<T>(string input, out T value);

		private sealed class Converter<T>(TryParse<T> tryParse) : TypeStringConverter<T> where T : IFormattable {
			public override string ConvertToString(object value) => ((T) value).ToString(null, CultureInfo.InvariantCulture);

			// An out-of-range hex value overflows in ConvertTools; it is a value SharpConfig reports as invalid.
			public override object TryConvertFromString(string value, Type hint) {
				try {
					return tryParse(value?.Trim(), out T result) ? result : null;
				} catch (OverflowException) {
					return null;
				}
			}
		}

		private sealed class BoolConverter : TypeStringConverter<bool> {
			public override string ConvertToString(object value) => ((bool) value).ToString(CultureInfo.InvariantCulture);

			public override object TryConvertFromString(string value, Type hint) =>
				ConvertTools.TryParseBoolean(value?.Trim(), out bool result) ? result : null;
		}
	}
}
