using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TrackCore.Core.Vehicles;

namespace TrackCore.Tuning.EcuFiles;

/// <summary>Was sich aus einer Datei ohne Kenntnis ihres Layouts sicher ablesen lässt.</summary>
public sealed record EcuFileInfo(
    int Size,
    string Sha256,
    IReadOnlyList<string> HardwareNumbers,
    IReadOnlyList<string> SoftwareNumbers,
    string? Family,
    bool LooksEncrypted,
    bool IsMostlyEmpty,
    bool IsSimulatorFile)
{
    public string SizeText => Size % 1024 == 0 ? $"{Size / 1024} KiB" : $"{Size} Byte";

    /// <summary>Kurzfassung für die Anzeige, z. B. „EDC16 · HW 0281011414 · SW 1037372345“.</summary>
    public string IdentText
    {
        get
        {
            var parts = new List<string>();
            if (Family is not null)
            {
                parts.Add(Family);
            }

            if (HardwareNumbers.Count > 0)
            {
                parts.Add("HW " + string.Join(" / ", HardwareNumbers));
            }

            if (SoftwareNumbers.Count > 0)
            {
                parts.Add("SW " + string.Join(" / ", SoftwareNumbers));
            }

            return parts.Count > 0 ? string.Join(" · ", parts) : "keine Bosch-Nummern gefunden";
        }
    }
}

/// <summary>Liest Kennungen echter Datenstände (Bosch-Nummern, Steuergerätetyp) und schätzt, ob der Inhalt lesbar ist.</summary>
public static partial class EcuFileInspector
{
    private const int MaxNumbers = 4;

    public static EcuFileInfo Inspect(ReadOnlySpan<byte> data)
    {
        var hardware = new List<string>();
        var software = new List<string>();
        string? family = null;
        foreach (var text in Strings(data))
        {
            Collect(HardwarePattern(), text, hardware);
            Collect(SoftwarePattern(), text, software);
            family ??= FamilyPattern().Match(text) is { Success: true } match ? EcuFamilies.Find(match.Value) : null;
        }

        var (entropy, filler) = Statistics(data);
        return new EcuFileInfo(
            data.Length,
            Convert.ToHexString(SHA256.HashData(data)),
            hardware,
            software,
            family,
            // Programmcode liegt um 6–7 Bit je Byte; erst Verschlüsselung oder Kompression kommt an 8 heran.
            // Eine gefundene Kennung beweist Klartext.
            LooksEncrypted: entropy > 7.95 && filler < 0.02 && hardware.Count == 0 && software.Count == 0,
            IsMostlyEmpty: filler > 0.95,
            IsSimulatorFile: data.Length == SimBin.Size && data.StartsWith(Encoding.ASCII.GetBytes(SimBin.Magic)));
    }

    private static void Collect(Regex pattern, string text, List<string> target)
    {
        foreach (Match match in pattern.Matches(text))
        {
            if (target.Count < MaxNumbers && !target.Contains(match.Value))
            {
                target.Add(match.Value);
            }
        }
    }

    /// <summary>Druckbare ASCII-Folgen ab acht Zeichen.</summary>
    private static List<string> Strings(ReadOnlySpan<byte> data)
    {
        const int minimum = 8;
        var result = new List<string>();
        var start = 0;
        for (var i = 0; i <= data.Length; i++)
        {
            if (i < data.Length && data[i] is >= 0x20 and < 0x7F)
            {
                continue;
            }

            if (i - start >= minimum)
            {
                result.Add(Encoding.ASCII.GetString(data[start..i]));
            }

            start = i + 1;
        }

        return result;
    }

    /// <summary>Entropie in Bit je Byte und Anteil der Füllbytes in Läufen (00 oder FF).</summary>
    private static (double Entropy, double Filler) Statistics(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
        {
            return (0, 1);
        }

        Span<int> counts = stackalloc int[256];
        counts.Clear();
        var filler = 0;
        for (var i = 0; i < data.Length; i++)
        {
            counts[data[i]]++;
            if (i > 0 && data[i] is 0x00 or 0xFF && data[i] == data[i - 1])
            {
                filler++;
            }
        }

        var entropy = 0.0;
        foreach (var count in counts)
        {
            if (count > 0)
            {
                var p = (double)count / data.Length;
                entropy -= p * Math.Log2(p);
            }
        }

        return (entropy, (double)filler / data.Length);
    }

    [GeneratedRegex(@"(?<![0-9A-Z])02(?:81|61)[0-9S][0-9]{5}(?![0-9])")]
    private static partial Regex HardwarePattern();

    [GeneratedRegex(@"(?<![0-9A-Z])10(?:37|39|SW)[0-9]{6}(?![0-9])")]
    private static partial Regex SoftwarePattern();

    // Kurze Namen wie ME9 oder MD1 kommen zufällig vor und zählen nur mit typischer Fortsetzung.
    [GeneratedRegex(@"EDC1[567]|MEVD17|MEV17|MED17|MED9\.|ME9\.|ME7\.|MG1C|MD1C|MSD8[0157]|MSV[789]0|MS4[1235](?![0-9A-Za-z])|MSS5[04]")]
    private static partial Regex FamilyPattern();
}
