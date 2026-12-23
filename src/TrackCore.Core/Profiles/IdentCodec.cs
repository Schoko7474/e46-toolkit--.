using System.Globalization;
using System.Text;

namespace TrackCore.Core.Profiles;

/// <summary>Ein zerlegtes Identifikationsfeld.</summary>
public sealed record IdentValue(string Name, string Value);

/// <summary>Zerlegt Identifikationsantworten anhand des Profils (und baut sie für den Simulator).</summary>
public static class IdentCodec
{
    public const string NotAvailable = "—";

    public static IReadOnlyList<IdentValue> Decode(ReadOnlySpan<byte> data, IdentDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var result = new List<IdentValue>(definition.Fields.Count);
        foreach (var field in definition.Fields)
        {
            if (field.Offset < 0 || field.Offset + field.Length > data.Length)
            {
                result.Add(new IdentValue(field.Name, NotAvailable));
                continue;
            }

            var slice = data.Slice(field.Offset, field.Length);
            result.Add(new IdentValue(field.Name, DecodeField(slice, field.Encoding)));
        }

        return result;
    }

    /// <summary>
    /// Kennung ohne bekannten Aufbau (echtes Fahrzeug): lesbarer Text, falls die Antwort überwiegend aus Text
    /// besteht, sonst die Rohbytes.
    /// </summary>
    public static string ReadableText(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return NotAvailable;
        }

        var text = new StringBuilder(data.Length);
        var printable = 0;
        foreach (var b in data)
        {
            var c = b is > 0x20 and < 0x7F ? (char)b : ' ';
            printable += c == ' ' ? 0 : 1;
            if (c != ' ' || (text.Length > 0 && text[^1] != ' '))
            {
                text.Append(c);
            }
        }

        if (printable * 2 < data.Length || printable < 4)
        {
            return Hex.Format(data);
        }

        // Einzelne Bytes zwischen den Texten (Index, Datum) sehen wie Satzzeichen aus und sagen nichts aus.
        var words = text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Any(char.IsLetterOrDigit)).ToList();
        return words.Count > 0 ? string.Join(' ', words) : Hex.Format(data);
    }

    public static string DecodeField(ReadOnlySpan<byte> slice, IdentEncoding encoding)
    {
        switch (encoding)
        {
            case IdentEncoding.Ascii:
            {
                var sb = new StringBuilder(slice.Length);
                foreach (var b in slice)
                {
                    sb.Append(b is >= 0x20 and < 0x7F ? (char)b : b == 0 ? ' ' : '.');
                }

                return sb.ToString().Trim();
            }

            case IdentEncoding.Bcd:
            {
                var sb = new StringBuilder(slice.Length * 2);
                foreach (var b in slice)
                {
                    sb.Append(BcdDigit(b >> 4)).Append(BcdDigit(b & 0x0F));
                }

                return sb.ToString();
            }

            case IdentEncoding.Hex:
                return Hex.Format(slice);

            case IdentEncoding.UInt:
            {
                ulong value = 0;
                foreach (var b in slice)
                {
                    value = (value << 8) | b;
                }

                return value.ToString(CultureInfo.InvariantCulture);
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(encoding), encoding, null);
        }
    }

    /// <summary>Baut eine Identifikationsantwort aus Feldwerten (für den Simulator).</summary>
    public static byte[] Encode(IdentDefinition definition, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(values);
        var data = new byte[definition.ResponseLength];
        foreach (var field in definition.Fields)
        {
            if (!values.TryGetValue(field.Name, out var text))
            {
                continue;
            }

            var target = data.AsSpan(field.Offset, field.Length);
            switch (field.Encoding)
            {
                case IdentEncoding.Ascii:
                    var ascii = Encoding.ASCII.GetBytes(text);
                    target.Fill((byte)' ');
                    ascii.AsSpan(0, Math.Min(ascii.Length, target.Length)).CopyTo(target);
                    break;
                case IdentEncoding.Bcd:
                    var digits = text.PadLeft(field.Length * 2, '0');
                    for (var i = 0; i < field.Length; i++)
                    {
                        target[i] = (byte)(((digits[2 * i] - '0') << 4) | (digits[(2 * i) + 1] - '0'));
                    }

                    break;
                case IdentEncoding.Hex:
                    var bytes = Hex.Parse(text);
                    bytes.AsSpan(0, Math.Min(bytes.Length, target.Length)).CopyTo(target);
                    break;
                case IdentEncoding.UInt:
                    var value = ulong.Parse(text, CultureInfo.InvariantCulture);
                    for (var i = field.Length - 1; i >= 0; i--)
                    {
                        target[i] = (byte)(value & 0xFF);
                        value >>= 8;
                    }

                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(values), field.Encoding, null);
            }
        }

        return data;
    }

    private static char BcdDigit(int nibble) => nibble <= 9 ? (char)('0' + nibble) : '?';
}
