using System.Buffers.Binary;
using System.Globalization;

namespace TrackCore.Core.Faults;

/// <summary>Zustand eines Fehlerspeichereintrags.</summary>
public enum DtcState
{
    /// <summary>Gespeichert, aber im Moment nicht vorhanden (sporadisch oder behoben, noch nicht gelöscht).</summary>
    Stored,

    /// <summary>Wird gerade entprellt (tritt auf, aber noch nicht bestätigt).</summary>
    Maturing,

    /// <summary>Aktuell vorhanden – Löschen bringt nichts, solange die Ursache besteht.</summary>
    Present,
}

/// <summary>
/// Fehlercodes und Statusbyte. KWP2000 (ISO 14230-3): Statusbit 7 = Warnlampe, Bits 6–5 = Speicherzustand
/// (01 gespeichert/nicht vorhanden, 10 entprellt, 11 vorhanden). Die 2-Byte-Codes der DDE werden nach SAE J2012
/// gelesen (z. B. 0x0299 = P0299) – das ist für die DDE 5.0 eine **Annahme**, bis ein echter Mitschnitt vorliegt.
/// Für die DS2-Steuergeräte wird dasselbe Statusbyte angenommen (ebenfalls unbestätigt).
/// </summary>
public static class DtcCodec
{
    public const byte WarningLampBit = 0x80;

    /// <summary>2-Byte-Code nach SAE J2012 als Text (P/C/B/U + vier Stellen).</summary>
    public static string ToSae(ushort raw)
    {
        var system = (raw >> 14) switch
        {
            0 => 'P',
            1 => 'C',
            2 => 'B',
            _ => 'U',
        };
        var firstDigit = (raw >> 12) & 0x3;
        return string.Create(CultureInfo.InvariantCulture, $"{system}{firstDigit}{raw & 0x0FFF:X3}");
    }

    /// <summary>Text wie "P0299" in den 2-Byte-Code nach SAE J2012.</summary>
    public static ushort FromSae(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        code = code.Trim().ToUpperInvariant();
        if (code.Length != 5)
        {
            throw new FormatException($"'{code}' ist kein SAE-Fehlercode (Format P0299).");
        }

        var system = code[0] switch
        {
            'P' => 0,
            'C' => 1,
            'B' => 2,
            'U' => 3,
            _ => throw new FormatException($"'{code}': unbekannter Bereich '{code[0]}'."),
        };
        var first = code[1] - '0';
        if (first is < 0 or > 3)
        {
            throw new FormatException($"'{code}': zweite Stelle muss 0–3 sein.");
        }

        var rest = ushort.Parse(code.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (ushort)((system << 14) | (first << 12) | rest);
    }

    public static byte EncodeStatus(DtcState state, bool warningLamp)
    {
        var storage = state switch
        {
            DtcState.Stored => 0b01,
            DtcState.Maturing => 0b10,
            _ => 0b11,
        };
        return (byte)((warningLamp ? WarningLampBit : 0) | (storage << 5));
    }

    public static (DtcState State, bool WarningLamp) DecodeStatus(byte status)
    {
        var state = ((status >> 5) & 0b11) switch
        {
            0b11 => DtcState.Present,
            0b10 => DtcState.Maturing,
            _ => DtcState.Stored,
        };
        return (state, (status & WarningLampBit) != 0);
    }

    /// <summary>UDS-Statusbyte (ISO 14229): Bit 0 = steht an, Bit 2 = wird geprüft, Bit 3 = bestätigt, Bit 7 = Warnlampe.</summary>
    public static (DtcState State, bool WarningLamp) DecodeUdsStatus(byte status) => (
        (status & 0x01) != 0 ? DtcState.Present : (status & 0x0C) == 0x04 ? DtcState.Maturing : DtcState.Stored,
        (status & WarningLampBit) != 0);

    /// <summary>
    /// VAG-Fehlernummer von Motor und Getriebe: ab 16384 stehen P-Codes in 1024er-Blöcken (17964 = P1556),
    /// darunter liefern neuere Steuergeräte den SAE-Code direkt (665 = P0299).
    /// </summary>
    public static string VagEngineCode(int number)
    {
        if (number is < 0x4000 or >= 0x5000)
        {
            return ToSae((ushort)number);
        }

        var offset = number - 0x4000;
        return string.Create(CultureInfo.InvariantCulture, $"P{(offset / 1024 * 1000) + (offset % 1024):0000}");
    }

    public static string Describe(DtcState state) => state switch
    {
        DtcState.Present => "aktuell vorhanden",
        DtcState.Maturing => "tritt auf (wird geprüft)",
        _ => "gespeichert, derzeit nicht vorhanden",
    };
}

/// <summary>
/// Umweltbedingungen beim ersten Auftreten (Freeze Frame). Byte-Layout ist eine Annahme des
/// Toolkits (KWP 0x17 / DS2), bis es am Fahrzeug bestätigt ist.
/// </summary>
public sealed record DtcEnvironment(int Count, int OdometerKm, int Rpm, int CoolantC, double BatteryV, int SpeedKmh)
{
    public const int Length = 9;

    public byte[] Encode()
    {
        var data = new byte[Length];
        data[0] = (byte)Math.Clamp(Count, 0, 255);
        var km = Math.Clamp(OdometerKm, 0, 0xFFFFFF);
        data[1] = (byte)(km >> 16);
        data[2] = (byte)(km >> 8);
        data[3] = (byte)km;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), (ushort)Math.Clamp(Rpm, 0, ushort.MaxValue));
        data[6] = (byte)Math.Clamp(CoolantC + 40, 0, 255);
        data[7] = (byte)Math.Clamp(Math.Round(BatteryV * 10), 0, 255);
        data[8] = (byte)Math.Clamp(SpeedKmh, 0, 255);
        return data;
    }

    public static DtcEnvironment Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < Length)
        {
            throw new FormatException($"Umweltbedingungen: {Length} Byte erwartet, {data.Length} erhalten.");
        }

        return new DtcEnvironment(
            data[0],
            (data[1] << 16) | (data[2] << 8) | data[3],
            BinaryPrimitives.ReadUInt16BigEndian(data[4..]),
            data[6] - 40,
            data[7] / 10.0,
            data[8]);
    }
}
