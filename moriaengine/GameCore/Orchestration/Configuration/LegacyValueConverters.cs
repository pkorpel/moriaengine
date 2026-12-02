using System;
using System.Globalization;
using SharpConfig;
using SteamEngine.Common;

namespace SteamEngine.Orchestration {
	// steamengine.ini numbers and flags parse as the legacy IniFile parsed them: hex ("0x394", Sphere's "0394"),
	// and true/1/on, false/0/off.
	internal static class LegacyValueConverters {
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

		/// <summary>Replaces SharpConfig's converters for the legacy number and flag types.</summary>
		internal static void Register() {
			Replace(new BoolConverter());
			Replace(new Converter<byte>(ConvertTools.TryParseByte));
			Replace(new Converter<ushort>(ConvertTools.TryParseUInt16));
			Replace(new Converter<int>(ConvertTools.TryParseInt32));
			Replace(new Converter<double>(ConvertTools.TryParseDouble));
		}

		private static void Replace(ITypeStringConverter converter) {
			if (Configuration.FindTypeStringConverter(converter.ConvertibleType) != null) {
				Configuration.DeregisterTypeStringConverter(converter.ConvertibleType);
			}
			Configuration.RegisterTypeStringConverter(converter);
		}
	}
}
