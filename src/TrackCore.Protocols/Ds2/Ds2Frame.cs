namespace TrackCore.Protocols.Ds2;

/// <summary>Ein dekodiertes DS2-Telegramm.</summary>
public sealed record Ds2Message(byte Address, byte[] Data);

/// <summary>
/// BMW DS2-Telegramm: [Adresse][Länge][Daten…][XOR-Prüfsumme].
/// Die Länge zählt das gesamte Telegramm inklusive Adresse, Länge und Prüfsumme.
/// Beispiel: Kombi-Ident "80 04 00 84".
/// </summary>
public static class Ds2Frame
{
    public const int Overhead = 3;
    public const int MaxDataLength = byte.MaxValue - Overhead;

    public static byte Checksum(ReadOnlySpan<byte> bytes)
    {
        byte x = 0;
        foreach (var b in bytes)
        {
            x ^= b;
        }

        return x;
    }

    public static byte[] Encode(byte address, ReadOnlySpan<byte> data)
    {
        if (data.Length > MaxDataLength)
        {
            throw new ArgumentOutOfRangeException(nameof(data), $"DS2 erlaubt höchstens {MaxDataLength} Datenbytes.");
        }

        var frame = new byte[data.Length + Overhead];
        frame[0] = address;
        frame[1] = (byte)frame.Length;
        data.CopyTo(frame.AsSpan(2));
        frame[^1] = Checksum(frame.AsSpan(0, frame.Length - 1));
        return frame;
    }

    /// <summary>Gesamtlänge laut Header (nach 2 Bytes bekannt).</summary>
    public static int TotalLength(ReadOnlySpan<byte> header)
    {
        if (header.Length < 2)
        {
            throw new ArgumentException("DS2-Header braucht 2 Bytes.", nameof(header));
        }

        return header[1];
    }

    public static Ds2Message Decode(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < Overhead)
        {
            throw new FrameFormatException($"DS2-Telegramm zu kurz ({frame.Length} Byte).");
        }

        if (frame[1] != frame.Length)
        {
            throw new FrameFormatException($"DS2-Längenbyte {frame[1]} passt nicht zur Telegrammlänge {frame.Length}.");
        }

        var expected = Checksum(frame[..^1]);
        if (expected != frame[^1])
        {
            throw new ChecksumException(frame.ToArray(), expected, frame[^1]);
        }

        return new Ds2Message(frame[0], frame[2..^1].ToArray());
    }
}

/// <summary>DS2-Statusbytes (erstes Datenbyte der Antwort).</summary>
public static class Ds2Status
{
    public const byte Ok = 0xA0;
    public const byte Busy = 0xA1;
    public const byte Rejected = 0xA2;
    public const byte ParameterError = 0xB0;
    public const byte UnknownCommand = 0xFF;

    public static string Describe(byte status) => status switch
    {
        Ok => "OK",
        Busy => "beschäftigt",
        Rejected => "abgelehnt",
        ParameterError => "Parameterfehler",
        UnknownCommand => "unbekanntes Kommando",
        _ => "unbekannter Status",
    };
}
