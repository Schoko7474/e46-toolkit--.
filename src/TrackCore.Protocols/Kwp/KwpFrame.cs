namespace TrackCore.Protocols.Kwp;

/// <summary>Ein dekodiertes KWP2000-Telegramm (ISO 14230-2).</summary>
public sealed record KwpMessage(byte Format, byte? Target, byte? Source, byte[] Data);

/// <summary>
/// KWP2000 über K-Line (ISO 14230-2):
/// [Fmt][Ziel][Quelle]([Länge])[Daten…][Summe mod 256].
/// Fmt: Bit 7..6 = Adressmodus (10 = physikalisch, 11 = funktional, 00 = ohne Adressen),
/// Bit 5..0 = Datenlänge (0 = separates Längenbyte folgt).
/// Beispiel StartCommunication an DDE: "81 12 F1 81 05".
/// </summary>
public static class KwpFrame
{
    public const byte PhysicalAddressing = 0x80;
    public const byte FunctionalAddressing = 0xC0;
    public const int MaxShortLength = 0x3F;
    public const int ExtendedLengthBytes = 2;

    public static byte Checksum(ReadOnlySpan<byte> bytes)
    {
        var sum = 0;
        foreach (var b in bytes)
        {
            sum += b;
        }

        return (byte)sum;
    }

    /// <summary>Baut ein physikalisch adressiertes Telegramm. Ab 64 Datenbytes mit Längenbyte.</summary>
    public static byte[] Encode(byte target, byte source, ReadOnlySpan<byte> data, bool forceLengthByte = false)
    {
        if (data.IsEmpty || data.Length > byte.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(data), "KWP2000 erlaubt 1 bis 255 Datenbytes.");
        }

        var useLengthByte = forceLengthByte || data.Length > MaxShortLength;
        var header = useLengthByte ? 4 : 3;
        var frame = new byte[header + data.Length + 1];
        frame[0] = (byte)(PhysicalAddressing | (useLengthByte ? 0 : data.Length));
        frame[1] = target;
        frame[2] = source;
        if (useLengthByte)
        {
            frame[3] = (byte)data.Length;
        }

        data.CopyTo(frame.AsSpan(header));
        frame[^1] = Checksum(frame.AsSpan(0, frame.Length - 1));
        return frame;
    }

    /// <summary>Anzahl Header-Bytes nach dem Format-Byte (Adressen + evtl. Längenbyte).</summary>
    public static int HeaderBytesAfterFormat(byte format)
    {
        var hasAddress = (format & 0xC0) != 0;
        var hasLengthByte = (format & 0x3F) == 0;
        return (hasAddress ? 2 : 0) + (hasLengthByte ? 1 : 0);
    }

    /// <summary>Gesamtlänge, sobald der vollständige Header vorliegt.</summary>
    public static int TotalLength(ReadOnlySpan<byte> header)
    {
        var format = header[0];
        var after = HeaderBytesAfterFormat(format);
        if (header.Length < 1 + after)
        {
            throw new ArgumentException("Header unvollständig.", nameof(header));
        }

        var length = format & 0x3F;
        if (length == 0)
        {
            length = header[after];
            if (length == 0 && header.Length >= after + ExtendedLengthBytes + 1)
            {
                // Lange Antwort: Längenbyte 0, danach die Länge in zwei Byte (D-CAN, ENET, CAN-Adapter).
                return 1 + after + ExtendedLengthBytes + ((header[after + 1] << 8) | header[after + 2]) + 1;
            }
        }

        return 1 + after + length + 1;
    }

    /// <summary>True, wenn nach dem Header noch zwei Längenbytes folgen.</summary>
    public static bool HasExtendedLength(ReadOnlySpan<byte> header) =>
        (header[0] & 0x3F) == 0 && header.Length > HeaderBytesAfterFormat(header[0]) && header[HeaderBytesAfterFormat(header[0])] == 0;

    /// <summary>Wie <see cref="Encode"/>, für Antworten der Gateways auch über 255 Byte.</summary>
    public static byte[] EncodeLong(byte target, byte source, ReadOnlySpan<byte> data)
    {
        if (data.Length <= byte.MaxValue)
        {
            return Encode(target, source, data);
        }

        byte[] frame = [PhysicalAddressing, target, source, 0, (byte)(data.Length >> 8), (byte)data.Length, .. data, 0];
        frame[^1] = Checksum(frame.AsSpan(0, frame.Length - 1));
        return frame;
    }

    /// <summary>Formatbyte und Kopflänge bei KWP2000*: [B8][Ziel][Quelle][Länge][Daten…][XOR].</summary>
    public const byte StarFormat = 0xB8;
    public const int StarHeaderLength = 4;

    /// <summary>Baut ein KWP2000*-Telegramm, z. B. „B8 12 F1 04 2C 10 00 0C …“.</summary>
    public static byte[] EncodeStar(byte target, byte source, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty || data.Length > byte.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(data), "KWP2000* erlaubt 1 bis 255 Datenbytes.");
        }

        byte[] frame = [StarFormat, target, source, (byte)data.Length, .. data, 0];
        frame[^1] = Xor(frame.AsSpan(0, frame.Length - 1));
        return frame;
    }

    public static KwpMessage DecodeStar(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < StarHeaderLength + 2 || frame[0] != StarFormat || frame[3] != frame.Length - StarHeaderLength - 1)
        {
            throw new FrameFormatException($"Kein gültiges KWP2000*-Telegramm ({frame.Length} Byte).");
        }

        var expected = Xor(frame[..^1]);
        if (expected != frame[^1])
        {
            throw new ChecksumException(frame.ToArray(), expected, frame[^1]);
        }

        return new KwpMessage(frame[0], frame[1], frame[2], frame[StarHeaderLength..^1].ToArray());
    }

    private static byte Xor(ReadOnlySpan<byte> bytes)
    {
        byte result = 0;
        foreach (var b in bytes)
        {
            result ^= b;
        }

        return result;
    }

    public static KwpMessage Decode(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 3)
        {
            throw new FrameFormatException($"KWP-Telegramm zu kurz ({frame.Length} Byte).");
        }

        var format = frame[0];
        var after = HeaderBytesAfterFormat(format);
        if (frame.Length < 1 + after + 1)
        {
            throw new FrameFormatException("KWP-Header unvollständig.");
        }

        var total = TotalLength(frame);
        if (total != frame.Length)
        {
            throw new FrameFormatException($"KWP-Länge laut Header {total}, empfangen {frame.Length}.");
        }

        var expected = Checksum(frame[..^1]);
        if (expected != frame[^1])
        {
            throw new ChecksumException(frame.ToArray(), expected, frame[^1]);
        }

        var hasAddress = (format & 0xC0) != 0;
        byte? target = hasAddress ? frame[1] : null;
        byte? source = hasAddress ? frame[2] : null;
        var start = 1 + after + (frame.Length > 1 + after + 1 && HasExtendedLength(frame) ? ExtendedLengthBytes : 0);
        var data = frame[start..^1].ToArray();
        if (data.Length == 0)
        {
            throw new FrameFormatException("KWP-Telegramm ohne Daten.");
        }

        return new KwpMessage(format, target, source, data);
    }
}
