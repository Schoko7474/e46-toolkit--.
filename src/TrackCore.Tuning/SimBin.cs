using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using TrackCore.Core.Tuning;
using TrackCore.Core.Vehicles;

namespace TrackCore.Tuning;

public enum BinFindingLevel
{
    Info,
    Warning,
    Error,
}

/// <summary>Ein Prüfergebnis der Bin-Analyse.</summary>
public sealed record BinFinding(BinFindingLevel Level, string Text);

/// <summary>Ergebnis der Prüfung einer Datei.</summary>
public sealed record BinAnalysis(
    string Sha256,
    int Size,
    bool IsSimulatorBin,
    string? Ident,
    string? Description,
    bool MapChecksumOk,
    bool TotalChecksumOk,
    TuneMap? Tune,
    IReadOnlyList<BinFinding> Findings)
{
    public bool ChecksumsOk => MapChecksumOk && TotalChecksumOk;

    public bool HasErrors => Findings.Any(f => f.Level == BinFindingLevel.Error);

    /// <summary>Lässt sich im Prüfstand testen (Format bekannt, Kennlinien lesbar).</summary>
    public bool CanTest => IsSimulatorBin && Tune is not null;
}

/// <summary>
/// Datenstand der <b>simulierten</b> DDE als 64-KiB-.bin – mit Kennung, Kennlinienbereich und zwei
/// Checksummen wie bei einem echten Steuergerät (Bereichssumme über die Kennlinien + CRC32 über alles).
/// <para>
/// Echte EDC16C1-Dateien haben ein anderes Layout und andere (nicht öffentliche) Checksummen-Verfahren,
/// die hier NICHT umgesetzt sind. Solche Dateien werden erkannt und abgelehnt; geprüft und verglichen
/// werden sie in der Kennfeld-Werkstatt (<see cref="EcuFiles.EcuFileInspector"/>).
/// </para>
/// </summary>
public static class SimBin
{
    public const int Size = 0x10000;
    public const string Magic = "E46-SIM-DDE";
    public const string SoftwareIdent = "1037SIM001";

    public const int IdentOffset = 0x0010;
    public const int VersionOffset = 0x0020;
    public const int DescriptionOffset = 0x0030;
    public const int DescriptionLength = 32;

    public const int MapStart = 0x1000;
    public const int MapEnd = 0x1FFF;
    public const int AxisOffset = 0x1000;
    public const int TorqueOffset = 0x1020;
    public const int BoostOffset = 0x1040;
    public const int RailOffset = 0x1060;
    public const int LambdaOffset = 0x1080;
    public const int BoostLimitOffset = 0x1082;
    public const int RevLimitOffset = 0x1084;

    public const int CodeStart = 0x2000;
    public const int CodeEnd = 0xEFFF;

    /// <summary>CRC32 (IEEE) über 0x0000–0xFFEF, Big Endian.</summary>
    public const int TotalChecksumOffset = 0xFFF0;

    /// <summary>16-Bit-Summe über den Kennlinienbereich 0x1000–0x1FFF, Big Endian.</summary>
    public const int MapChecksumOffset = 0xFFF4;

    private const double TorqueScale = 100;  // mg/Hub × 100
    private const double RailScale = 10;     // bar × 10
    private const double LambdaScale = 1000; // λ × 1000

    /// <summary>Fahrzeug, für das eine Software-Kennung gilt (null: unbekannt).</summary>
    public static VehicleSpec? VehicleFor(string? softwareIdent) =>
        VehicleCatalog.All.FirstOrDefault(v => v.SimSoftwareIdent == softwareIdent);

    /// <summary>Baut eine vollständige Datei aus einem Datenstand (Checksummen korrekt).</summary>
    public static byte[] Build(TuneMap tune, string? description = null, string? softwareIdent = null)
    {
        ArgumentNullException.ThrowIfNull(tune);
        var data = new byte[Size];
        data.AsSpan().Fill(0xFF);
        Encoding.ASCII.GetBytes(Magic).CopyTo(data, 0);
        data[Magic.Length] = 0;
        Encoding.ASCII.GetBytes(softwareIdent ?? SoftwareIdent).CopyTo(data, IdentOffset);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(VersionOffset), 1);
        WriteText(data, description ?? tune.Name);

        // "Programmcode": deterministische Bytes, damit ein Hex-Vergleich realistisch aussieht.
        var rng = new Random(0x46);
        rng.NextBytes(data.AsSpan(CodeStart, CodeEnd - CodeStart + 1));

        for (var i = 0; i < tune.Axis.Count; i++)
        {
            WriteU16(data, AxisOffset + (i * 2), tune.Axis[i]);
            WriteU16(data, TorqueOffset + (i * 2), tune.TorqueLimiter.Values[i] * TorqueScale);
            WriteU16(data, BoostOffset + (i * 2), tune.BoostTarget.Values[i]);
            WriteU16(data, RailOffset + (i * 2), tune.RailTarget.Values[i] * RailScale);
        }

        WriteU16(data, LambdaOffset, tune.SmokeLambdaMin * LambdaScale);
        WriteU16(data, BoostLimitOffset, tune.BoostLimitHpa);
        WriteU16(data, RevLimitOffset, tune.RevLimitRpm);
        CorrectChecksums(data);
        return data;
    }

    /// <summary>Prüft Format, Kennung, Kennlinien und beide Checksummen.</summary>
    public static BinAnalysis Analyze(ReadOnlySpan<byte> data, string? expectedIdent = null)
    {
        expectedIdent ??= SoftwareIdent;
        var sha = Convert.ToHexString(SHA256.HashData(data));
        var findings = new List<BinFinding>();
        if (data.Length != Size || !data.StartsWith(Encoding.ASCII.GetBytes(Magic)))
        {
            findings.Add(new BinFinding(BinFindingLevel.Error, data.Length switch
            {
                0x80000 or 0x100000 or 0x200000 =>
                    $"Größe {data.Length / 1024} KiB passt zu einem echten EDC16-Abbild. Dessen Layout und Checksummen kennt der Prüfstand nicht – er testet nur Simulator-Datenstände. Echte Dateien prüft die Seite „Kennfeld-Werkstatt“.",
                _ => $"Unbekanntes Format ({data.Length} Byte). Erwartet wird ein Simulator-Datenstand mit {Size} Byte und Kennung '{Magic}'.",
            }));
            return new BinAnalysis(sha, data.Length, false, null, null, false, false, null, findings);
        }

        var ident = Encoding.ASCII.GetString(data.Slice(IdentOffset, expectedIdent.Length));
        if (ident != expectedIdent)
        {
            var other = VehicleFor(ident) is { } match ? $" – die Datei ist für den {match.Engine.Code} ({match.ShortName})" : string.Empty;
            findings.Add(new BinFinding(BinFindingLevel.Error, $"Software-Kennung '{ident}' passt nicht zum simulierten Motorsteuergerät ({expectedIdent}){other}."));
        }

        // Kennlinien werden mit Achse und Namen des Fahrzeugs gelesen, für das die Datei gebaut ist.
        var vehicle = VehicleFor(ident) ?? VehicleFor(expectedIdent) ?? VehicleCatalog.Default;
        var axis = vehicle.StockTune.Axis;

        var description = ReadText(data);
        var mapOk = ReadU16Raw(data, MapChecksumOffset) == MapSum(data);
        var totalOk = BinaryPrimitives.ReadUInt32BigEndian(data[TotalChecksumOffset..]) == TotalCrc(data);
        findings.Add(mapOk
            ? new BinFinding(BinFindingLevel.Info, "Bereichs-Checksumme Kennlinien (0x1000–0x1FFF): in Ordnung.")
            : new BinFinding(BinFindingLevel.Error, "Bereichs-Checksumme Kennlinien falsch – Datei wurde verändert, ohne die Checksumme anzupassen."));
        findings.Add(totalOk
            ? new BinFinding(BinFindingLevel.Info, "Gesamt-Checksumme (CRC32): in Ordnung.")
            : new BinFinding(BinFindingLevel.Error, "Gesamt-Checksumme (CRC32) falsch."));

        for (var i = 0; i < axis.Count; i++)
        {
            if (ReadU16Raw(data, AxisOffset + (i * 2)) != (ushort)axis[i])
            {
                findings.Add(new BinFinding(BinFindingLevel.Error, "Drehzahlachse verändert – Kennlinien können nicht sicher gelesen werden."));
                return new BinAnalysis(sha, data.Length, true, ident, description, mapOk, totalOk, null, findings);
            }
        }

        var tune = ReadTune(data, description, vehicle.StockTune);
        findings.AddRange(Plausibility(tune, vehicle));
        return new BinAnalysis(sha, data.Length, true, ident, description, mapOk, totalOk, tune, findings);
    }

    /// <summary>Berechnet beide Checksummen neu und schreibt sie in die Datei (zuerst Bereich, dann CRC).</summary>
    public static void CorrectChecksums(Span<byte> data)
    {
        if (data.Length != Size)
        {
            throw new ArgumentException($"Simulator-Datenstand muss {Size} Byte lang sein.", nameof(data));
        }

        BinaryPrimitives.WriteUInt16BigEndian(data[MapChecksumOffset..], MapSum(data));
        BinaryPrimitives.WriteUInt32BigEndian(data[TotalChecksumOffset..], TotalCrc(data));
    }

    /// <summary>Name des Dateibereichs an einer Adresse (für den Hex-Vergleich).</summary>
    public static string DescribeRegion(int offset)
    {
        var points = TuneMap.RpmAxis.Count * 2;
        return offset switch
        {
            < IdentOffset => "Kopf / Kennung",
            < VersionOffset => "Software-Kennung",
            < DescriptionOffset => "Version",
            < DescriptionOffset + DescriptionLength => "Beschreibung",
            < MapStart => "Kopfbereich",
            >= AxisOffset and < AxisOffset + 0x20 when offset < AxisOffset + points => "Drehzahlachse",
            >= TorqueOffset and < BoostOffset when offset < TorqueOffset + points => "Drehmomentbegrenzer",
            >= BoostOffset and < RailOffset when offset < BoostOffset + points => "Ladedruck-Soll",
            >= RailOffset and < LambdaOffset when offset < RailOffset + points => "Raildruck-Soll",
            >= LambdaOffset and < BoostLimitOffset => "Rauchbegrenzer λmin",
            >= BoostLimitOffset and < RevLimitOffset => "Überladeschutz",
            >= RevLimitOffset and < RevLimitOffset + 2 => "Abregeldrehzahl",
            <= MapEnd => "Kennlinienbereich (unbelegt)",
            >= CodeStart and <= CodeEnd => "Programmcode",
            >= TotalChecksumOffset and < TotalChecksumOffset + 4 => "Gesamt-Checksumme (CRC32)",
            >= MapChecksumOffset and < MapChecksumOffset + 2 => "Bereichs-Checksumme",
            _ => "Sonstiger Bereich",
        };
    }

    /// <summary>Abweichende Bytes gegenüber einer Referenz (z. B. Serie), zusammengefasst zu Bereichen.</summary>
    public static IReadOnlyList<(int Start, int Length)> Diff(ReadOnlySpan<byte> reference, ReadOnlySpan<byte> data)
    {
        var result = new List<(int, int)>();
        var length = Math.Min(reference.Length, data.Length);
        var start = -1;
        for (var i = 0; i < length; i++)
        {
            if (reference[i] != data[i])
            {
                if (start < 0)
                {
                    start = i;
                }
            }
            else if (start >= 0)
            {
                result.Add((start, i - start));
                start = -1;
            }
        }

        if (start >= 0)
        {
            result.Add((start, length - start));
        }

        return result;
    }

    private static IEnumerable<BinFinding> Plausibility(TuneMap tune, VehicleSpec vehicle)
    {
        // Die Obergrenzen wachsen mit dem Motor: Ein M550d braucht schon in Serie mehr als ein 320d nach dem Tuning.
        var stock = vehicle.StockTune;
        var torqueMax = Math.Max(120, Math.Ceiling(stock.TorqueLimiter.Max * 0.2) * 10);
        var boostMax = Math.Max(4000, Math.Ceiling((1013 + ((stock.BoostTarget.Max - 1013) * 1.8)) / 100) * 100);
        if (tune.TorqueLimiter.Values.Any(v => v <= 0 || v > torqueMax))
        {
            yield return new BinFinding(BinFindingLevel.Error, $"Drehmomentbegrenzer enthält unplausible Werte (0 oder > {torqueMax:0} mg/Hub).");
        }

        if (tune.BoostTarget.Values.Any(v => v < 900 || v > boostMax))
        {
            yield return new BinFinding(BinFindingLevel.Error, $"Ladedruck-Sollwerte unplausibel (< 900 oder > {boostMax:0} hPa absolut).");
        }

        var petrol = vehicle.Engine.IsPetrol;
        var (railLow, railHigh) = petrol ? (40, 350) : (200, 2500);
        if (tune.RailTarget.Values.Any(v => v < railLow || v > railHigh))
        {
            yield return new BinFinding(BinFindingLevel.Error, $"{(vehicle.Engine.IsUnitInjector ? "Einspritzdruck" : "Raildruck")}-Sollwerte unplausibel (< {railLow} oder > {railHigh} bar).");
        }

        if (petrol && tune.SmokeLambdaMin is (< 0.7 or > 1.0))
        {
            yield return new BinFinding(BinFindingLevel.Warning, $"Volllast-Lambda {tune.SmokeLambdaMin:0.00} liegt außerhalb von 0,70–1,00.");
        }

        if (!petrol && tune.SmokeLambdaMin < 1.0)
        {
            yield return new BinFinding(BinFindingLevel.Warning, $"Rauchbegrenzer λmin {tune.SmokeLambdaMin:0.00} < 1,0: Der Motor würde fett laufen (starker Ruß, sehr hohe Abgastemperatur).");
        }

        if (tune.BoostLimitHpa < tune.BoostTarget.Max)
        {
            yield return new BinFinding(BinFindingLevel.Warning, $"Ladedruck-Abschaltschwelle liegt unter dem Sollwert: {(vehicle.Engine.EcuKind == "DDE" ? "Die DDE" : "Das Motorsteuergerät")} wird bei Volllast in den Notlauf gehen.");
        }
    }

    private static TuneMap ReadTune(ReadOnlySpan<byte> data, string? description, TuneMap stock)
    {
        var torque = new double[stock.Axis.Count];
        var boost = new double[stock.Axis.Count];
        var rail = new double[stock.Axis.Count];
        for (var i = 0; i < torque.Length; i++)
        {
            torque[i] = ReadU16Raw(data, TorqueOffset + (i * 2)) / TorqueScale;
            boost[i] = ReadU16Raw(data, BoostOffset + (i * 2));
            rail[i] = ReadU16Raw(data, RailOffset + (i * 2)) / RailScale;
        }

        return new TuneMap(
            string.IsNullOrWhiteSpace(description) ? "Datei" : description,
            stock.TorqueLimiter.With(torque),
            stock.BoostTarget.With(boost),
            stock.RailTarget.With(rail),
            ReadU16Raw(data, LambdaOffset) / LambdaScale,
            ReadU16Raw(data, BoostLimitOffset),
            ReadU16Raw(data, RevLimitOffset));
    }

    private static ushort MapSum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        foreach (var b in data[MapStart..(MapEnd + 1)])
        {
            sum += b;
        }

        return (ushort)sum;
    }

    private static uint TotalCrc(ReadOnlySpan<byte> data) => Crc32Ieee.Compute(data[..TotalChecksumOffset]);

    private static void WriteU16(byte[] data, int offset, double value) =>
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), (ushort)Math.Clamp(Math.Round(value), 0, ushort.MaxValue));

    private static ushort ReadU16Raw(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

    private static void WriteText(byte[] data, string text)
    {
        var bytes = Encoding.ASCII.GetBytes(Ascii(text));
        var span = data.AsSpan(DescriptionOffset, DescriptionLength);
        span.Clear();
        bytes.AsSpan(0, Math.Min(bytes.Length, DescriptionLength - 1)).CopyTo(span);
    }

    private static string ReadText(ReadOnlySpan<byte> data)
    {
        var span = data.Slice(DescriptionOffset, DescriptionLength);
        var end = span.IndexOf((byte)0);
        return Encoding.ASCII.GetString(end < 0 ? span : span[..end]).Trim();
    }

    private static string Ascii(string text) => text
        .Replace("ä", "ae", StringComparison.Ordinal).Replace("ö", "oe", StringComparison.Ordinal)
        .Replace("ü", "ue", StringComparison.Ordinal).Replace("Ä", "Ae", StringComparison.Ordinal)
        .Replace("Ö", "Oe", StringComparison.Ordinal).Replace("Ü", "Ue", StringComparison.Ordinal)
        .Replace("ß", "ss", StringComparison.Ordinal).Replace("–", "-", StringComparison.Ordinal);
}

/// <summary>CRC-32 nach IEEE 802.3 (Polynom 0xEDB88320, wie ZIP/PNG).</summary>
public static class Crc32Ieee
{
    private static readonly uint[] Table = BuildTable();

    public static uint Compute(ReadOnlySpan<byte> data) => ~Update(0xFFFFFFFFu, data);

    /// <summary>Schiebt Daten durch das CRC-Register – ohne Startwert und Schluss-Invertierung.</summary>
    public static uint Update(uint register, ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
        {
            register = Table[(register ^ b) & 0xFF] ^ (register >> 8);
        }

        return register;
    }

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[i] = c;
        }

        return table;
    }
}
