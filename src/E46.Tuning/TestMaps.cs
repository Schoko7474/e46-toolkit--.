using E46.Core.Tuning;

namespace E46.Tuning;

/// <summary>Eine fertige Test-Map (.bin) für den Simulator-Prüfstand.</summary>
/// <param name="Id">Kurzname (auch für die Kommandozeile).</param>
/// <param name="Title">Name in der App.</param>
/// <param name="Expectation">Was der Prüfstand im Modell zeigen soll.</param>
/// <param name="Description">Wofür die Datei gedacht ist.</param>
/// <param name="FileName">Dateiname der .bin.</param>
/// <param name="Tune">Kennlinien.</param>
/// <param name="Verdict">Erwartetes Urteil: bestanden, bestanden mit Warnung, gesperrt.</param>
public sealed record TestMap(
    string Id,
    string Title,
    string Expectation,
    string Description,
    string FileName,
    TuneMap Tune,
    TestMapVerdict Verdict)
{
    /// <summary>Datei-Inhalt im Simulator-Format (Checksummen korrekt).</summary>
    public byte[] BuildBin() => SimBin.Build(Tune, Title.Length < SimBin.DescriptionLength ? Title : "Motorschaden-Test (Simulator)");
}

public enum TestMapVerdict
{
    Passed,
    PassedWithWarnings,
    Blocked,
}

/// <summary>Die vier mitgelieferten Test-Maps für den M47TU 150 PS (nur Simulator).</summary>
public static class TestMaps
{
    public static TestMap Stock { get; } = new(
        "serie",
        "Original-Serie",
        "ca. 150 PS / 330 Nm",
        "Referenz-File: Seriendatenstand M47TU 150 PS – Grundlage für jeden Vorher/Nachher-Vergleich.",
        "m47tu_original_serie.bin",
        TunePresets.Stock,
        TestMapVerdict.Passed);

    public static TestMap ClaudeStage1 { get; } = new(
        "stage1",
        "Claude Stage 1",
        "ca. 185 PS / 400 Nm",
        "Sauber abgestimmte, motorsichere Stage 1: mehr Menge und etwas mehr Ladedruck, Raildruck wie Serie, Abgastemperatur deutlich unter 850 °C.",
        "m47tu_claude_stage1.bin",
        TunePresets.ClaudeStage1,
        TestMapVerdict.Passed);

    public static TestMap Stage2 { get; } = new(
        "stage2",
        "Tuner-Map Aggressiv / Stage 2",
        "ca. 205 PS / 435 Nm",
        "Sportliches File an der Belastungsgrenze: Ladedruck, Raildruck und Abgastemperatur knapp unter den Schadensgrenzen, Kupplung/ZMS über der Serienfreigabe.",
        "m47tu_stage2_aggressiv.bin",
        TunePresets.Stage2,
        TestMapVerdict.PassedWithWarnings);

    public static TestMap Overbred { get; } = new(
        "motorschaden",
        "Überzüchtetes Test-File (Motorschaden-Test)",
        "über 240 PS – mit Bauteilschaden",
        "Extrem überzogen (2,1 bar Ladedruck, 1850 bar Raildruck, λ 1,0): testet Schadensmodell und Schutzsperre – die Datei wird dauerhaft gesperrt.",
        "m47tu_motorschaden_test.bin",
        TunePresets.Overbred,
        TestMapVerdict.Blocked);

    public static IReadOnlyList<TestMap> All { get; } = [Stock, ClaudeStage1, Stage2, Overbred];

    public static TestMap? Find(string id) =>
        All.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Legt die Test-Maps als .bin-Dateien in einem Ordner ab (fehlende oder veraltete werden neu geschrieben,
    /// eigene Dateien im Ordner bleiben unangetastet).
    /// </summary>
    public static IReadOnlyList<string> WriteTo(string folder)
    {
        Directory.CreateDirectory(folder);
        var paths = new List<string>();
        foreach (var map in All)
        {
            var path = Path.Combine(folder, map.FileName);
            var bytes = map.BuildBin();
            if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            {
                File.WriteAllBytes(path, bytes);
            }

            paths.Add(path);
        }

        return paths;
    }
}
