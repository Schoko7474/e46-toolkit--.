using System.Globalization;
using System.Text;

namespace TrackCore.Core;

/// <summary>Hilfsfunktionen für Hex-Darstellung von Telegrammen.</summary>
public static class Hex
{
    /// <summary>Formatiert Bytes als "12 05 0B 03 1F".</summary>
    public static string Format(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(data.Length * 3);
        for (var i = 0; i < data.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }

            sb.Append(data[i].ToString("X2", CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }

    /// <summary>Parst "21 01", "2101" oder "0x21 0x01" in Bytes.</summary>
    public static byte[] Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var cleaned = text.Replace("0x", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("0X", string.Empty, StringComparison.Ordinal);
        var digits = new StringBuilder(cleaned.Length);
        foreach (var c in cleaned)
        {
            if (char.IsWhiteSpace(c) || c == '-' || c == ',' || c == ':')
            {
                continue;
            }

            if (!Uri.IsHexDigit(c))
            {
                throw new FormatException($"Ungültiges Hex-Zeichen '{c}' in \"{text}\".");
            }

            digits.Append(c);
        }

        if (digits.Length % 2 != 0)
        {
            throw new FormatException($"Ungerade Anzahl Hex-Ziffern in \"{text}\".");
        }

        return Convert.FromHexString(digits.ToString());
    }

    /// <summary>Parst ein einzelnes Byte, z. B. "0x12" oder "12".</summary>
    public static byte ParseByte(string text)
    {
        var bytes = Parse(text);
        if (bytes.Length != 1)
        {
            throw new FormatException($"\"{text}\" ist kein einzelnes Byte.");
        }

        return bytes[0];
    }

    /// <summary>Formatiert ein Byte als "0x12".</summary>
    public static string Byte(byte value) => "0x" + value.ToString("X2", CultureInfo.InvariantCulture);
}
