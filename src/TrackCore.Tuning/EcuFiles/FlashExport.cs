using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TrackCore.Core.Vehicles;

namespace TrackCore.Tuning.EcuFiles;

/// <summary>Fertige Datei für das Flash-Programm mit Prüfbericht.</summary>
/// <param name="BaseName">Dateiname ohne Endung: Fahrzeug, Softwarenummer, eigener Name, Zeitpunkt.</param>
/// <param name="ChecksumsDone">Alle am Original nachgewiesenen Prüfsummen stimmen in <paramref name="Data"/>.</param>
/// <param name="ChecksumText">Was mit den Prüfsummen geschehen ist, für Anzeige und Bericht.</param>
public sealed record FlashPackage(string BaseName, byte[] Data, string Report, bool ChecksumsDone, string ChecksumText);

/// <summary>
/// Schritt 4 der Kennfeld-Werkstatt: rechnet die Prüfsummen neu, vergibt einen eindeutigen Namen und schreibt den
/// Prüfbericht. Ins Steuergerät schreibt erst das Flash-Programm des Benutzers.
/// </summary>
public static class FlashExport
{
    /// <summary>Steht im Dateinamen, wenn das Flash-Programm die Prüfsummen rechnen muss.</summary>
    public const string OpenChecksumMark = "PRUEFSUMME-OFFEN";

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Was vor dem Schreiben zu erledigen ist; steht neben dem Export-Knopf und im Prüfbericht.</summary>
    public static IReadOnlyList<string> Checklist { get; } =
    [
        "Original-Backup liegt zusätzlich auf einem zweiten Datenträger. Nur damit kommst du zurück.",
        "Ladegerät angeschlossen: Bordspannung dauerhaft mindestens 13,0 V, Verbraucher aus.",
        "Zündung auf Stufe 2, Motor aus. Laptop am Netzteil, Energiesparen und Updates aus.",
        "Im Flash-Programm Steuergerätetyp und Softwarenummer mit dem Prüfbericht vergleichen.",
        "Kabel und Zündung bis zur Fertigmeldung nicht anfassen.",
    ];

    /// <exception cref="InvalidOperationException">Die Motorschutz-Sperre lässt diese Datei nicht zu.</exception>
    public static FlashPackage Create(EcuReport report, byte[] original, byte[] own, VehicleSpec vehicle, string originalName, string ownName, DateTimeOffset now, string appVersion)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(vehicle);
        if (!report.IsComparable)
        {
            throw new InvalidOperationException("Original und eigene Datei passen nicht zusammen.");
        }

        // Auch ohne Oberfläche entsteht aus einer gesperrten Datei nie eine Flash-Datei.
        var verdict = FlashLock.Judge(report, vehicle);
        if (verdict.IsLocked)
        {
            throw new InvalidOperationException($"Motorschutz-Sperre: {string.Join(" ", verdict.Locks)}");
        }

        var correction = ChecksumCorrector.Correct(original, own, [.. report.Checksums.Select(c => c.Block)]);
        var done = correction is { Success: true, Data: not null };
        var data = done ? correction.Data! : (byte[])own.Clone();
        var software = report.Original.SoftwareNumbers.Count > 0 ? "SW" + report.Original.SoftwareNumbers[0] : "SW-unbekannt";
        var parts = new List<string> { Clean(vehicle.ShortName), software, Clean(Path.GetFileNameWithoutExtension(ownName)), now.ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture) };
        if (!done)
        {
            parts.Add(OpenChecksumMark);
        }

        var name = string.Join('_', parts);
        var checksums = done
            ? correction.Message
            : $"{correction.Message} Im Flash-Programm (MPPS, KESS …) die Prüfsummen-Korrektur einschalten; ohne sie startet der Motor womöglich nicht.";
        return new FlashPackage(name, data, Describe(report, verdict, data, vehicle, originalName, ownName, name, checksums, done, now, appVersion), done, checksums);
    }

    private static string Describe(EcuReport report, FlashVerdict verdict, byte[] data, VehicleSpec vehicle, string originalName, string ownName, string name, string checksums, bool checksumsDone, DateTimeOffset now, string appVersion)
    {
        var text = new StringBuilder();
        void Line(string line = "") => text.AppendLine(line);
        void Head(string title)
        {
            Line();
            Line(title);
            Line(new string('-', title.Length));
        }

        Line($"TrackCore {appVersion} – Prüfbericht zur Flash-Datei");
        Line(now.ToString("dd.MM.yyyy HH:mm", German));
        Line();
        Line($"Fahrzeug:      {vehicle.Name} ({vehicle.Engine.EcuName})");
        Line($"Flash-Datei:   {name}.bin");
        Line($"               {data.Length:N0} Byte, SHA-256 {Convert.ToHexString(SHA256.HashData(data))}".Replace(',', '.'));
        Line($"Original:      {originalName}");
        Line($"               {report.Original.IdentText}, SHA-256 {report.Original.Sha256}");
        Line($"Eigene Datei:  {ownName}");
        Line($"               {report.Own.IdentText}, SHA-256 {report.Own.Sha256}");

        Head("Prüfsummen");
        Line(checksums);
        foreach (var state in report.Checksums)
        {
            Line($"  {state.Block.RangeText}  {state.Block.MethodText}: {(state.Block.IsValid(data) ? "stimmt" : "FALSCH")}");
        }

        Head("Motorschutz-Check");
        foreach (var row in report.Guard)
        {
            var status = row.Status switch
            {
                GuardStatus.Ok => "in Ordnung",
                GuardStatus.Exceeded => "GRENZE ÜBERSCHRITTEN",
                GuardStatus.Caution => "NUR MIT PASSENDER HARDWARE",
                _ => "NICHT PRÜFBAR",
            };
            Line($"{row.Subject}: {status}{(row.Suspected ? " (Adresse vermutet)" : string.Empty)}");
            foreach (var line in row.Text.Split('\n'))
            {
                Line($"  {line.TrimEnd('\r')}");
            }
        }

        if (report.Guard.Any(g => g.Suspected))
        {
            Line();
            Line("„Vermutet“: Das Kennfeld ist am Aufbau erkannt, die Adresse ist nicht bestätigt. Das Ergebnis gilt nur, wenn sie stimmt.");
        }

        if (verdict.Cautions.Count > 0)
        {
            Head("Vor dem Export bestätigt");
            foreach (var caution in verdict.Cautions)
            {
                Line($"- {caution.ReplaceLineEndings(" ")}");
            }
        }

        Head("Befunde");
        foreach (var finding in report.Findings.OrderByDescending(f => f.Level))
        {
            var level = finding.Level switch
            {
                BinFindingLevel.Error => "FEHLER",
                BinFindingLevel.Warning => "Warnung",
                _ => "Hinweis",
            };
            Line($"{level}: {finding.Text}");
        }

        if (report.Findings.Count == 0)
        {
            Line("Keine.");
        }

        Head("Geänderte Bereiche gegenüber dem Original");
        foreach (var area in report.Areas)
        {
            Line($"{area.AddressText}  {area.Title}: {area.Detail}");
        }

        if (report.Areas.Count == 0)
        {
            Line("Keine: Die Datei entspricht dem Original.");
        }

        Head("Vor dem Schreiben");
        foreach (var item in Checklist)
        {
            Line($"[ ] {item}");
        }

        if (!checksumsDone)
        {
            Line("[ ] Prüfsummen-Korrektur im Flash-Programm eingeschaltet (TrackCore konnte sie nicht rechnen).");
        }

        Line();
        Line("Nach dem Schreiben: Zündung aus, eine Minute warten, Zündung an, Fehlerspeicher lesen, dann den Live Stage-Check fahren.");
        Line();
        Line("Der Bericht bewertet Dateien, nicht den Motor. Er ersetzt keine Messung und keine Abstimmung auf dem Prüfstand.");
        Line("Nur für Fahrzeuge ohne Straßenzulassung auf abgesperrtem Gelände.");
        return text.ToString();
    }

    /// <summary>Nur Buchstaben, Ziffern, Punkt und Bindestrich: Manche Flash-Programme stolpern über Umlaute und Leerzeichen.</summary>
    private static string Clean(string text)
    {
        var plain = text.Replace("ä", "ae", StringComparison.Ordinal).Replace("ö", "oe", StringComparison.Ordinal).Replace("ü", "ue", StringComparison.Ordinal)
            .Replace("Ä", "Ae", StringComparison.Ordinal).Replace("Ö", "Oe", StringComparison.Ordinal).Replace("Ü", "Ue", StringComparison.Ordinal).Replace("ß", "ss", StringComparison.Ordinal);
        var result = new StringBuilder();
        foreach (var c in plain)
        {
            var keep = char.IsAsciiLetterOrDigit(c) || c == '.';
            if (keep || (result.Length > 0 && result[^1] != '-'))
            {
                result.Append(keep ? c : '-');
            }
        }

        var clean = result.ToString().Trim('-', '.');
        clean = clean.Length > 40 ? clean[..40].TrimEnd('-', '.') : clean;
        return clean.Length == 0 ? "Datenstand" : clean;
    }
}
