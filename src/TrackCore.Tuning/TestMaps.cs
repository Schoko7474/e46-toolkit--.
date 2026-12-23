using TrackCore.Core.Tuning;
using TrackCore.Core.Vehicles;

namespace TrackCore.Tuning;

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
    /// <summary>Software-Kennung der DDE, für die die Datei gebaut ist.</summary>
    public string SoftwareIdent { get; init; } = SimBin.SoftwareIdent;

    /// <summary>Datei-Inhalt im Simulator-Format (Checksummen korrekt).</summary>
    public byte[] BuildBin() => SimBin.Build(Tune, Title.Length < SimBin.DescriptionLength ? Title : "Motorschaden-Test (Simulator)", SoftwareIdent);
}

public enum TestMapVerdict
{
    Passed,
    PassedWithWarnings,
    Blocked,
}

/// <summary>
/// Mitgelieferte Test-Maps je Motor (nur Simulator); <see cref="All"/> gilt für den M47TU 150 PS. Referenzfahrzeuge
/// haben vier von Hand abgestimmte, abgeleitete BMW mit Aufladung vier errechnete und Saugmotoren zwei.
/// </summary>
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

    /// <summary>Test-Maps für ein Fahrzeug (Serie, Stage 1, Stage 2, Motorschaden-Test); leer, wenn Tuning gesperrt ist.</summary>
    public static IReadOnlyList<TestMap> For(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        if (!vehicle.IsReference)
        {
            return vehicle.TuningUnlocked ? Derived(vehicle) : [];
        }

        return vehicle.Engine.Code switch
        {
            "M47TU" => All,
            "N47" => N47.Value,
            "N57Z" => N57.Value,
            "M57TU" => M57.Value,
            "N54" => N54.Value,
            "ARL" => Arl.Value,
            "BKD" => Bkd.Value,
            "CCZB" => Cczb.Value,
            _ => [],
        };
    }

    /// <summary>Errechnete Test-Maps für ein abgeleitetes Fahrzeug (siehe <see cref="TunePresets.For"/>).</summary>
    private static IReadOnlyList<TestMap> Derived(VehicleSpec vehicle)
    {
        var engine = vehicle.Engine;
        var prefix = vehicle.Id.Replace('-', '_');
        string Around(double factor) => $"ca. {engine.PowerPs * factor:0} PS / {engine.TorqueNm * factor:0} Nm";
        return Build(
            vehicle,
            prefix,
            [
                $"ca. {engine.PowerPs} PS / {engine.TorqueNm} Nm",
                Around(1 + (TunePresets.DerivedStage1Percent(engine) / 100)),
                Around(1 + (TunePresets.DerivedStage2Percent(engine) / 100)),
                "mit Bauteilschaden",
            ],
            engine.Turbocharged
                ? "Errechnete Stage 1: etwas mehr Menge und Ladedruck mit Abstand zu den Grenzen des Motormodells. Kein Tuning-File für das echte Fahrzeug."
                : "Saugmotor: Ohne Aufladung begrenzt die Luft. Errechnet sind nur eine leicht höhere Füllung und eine angehobene Abregeldrehzahl.",
            "Errechnetes File an der Belastungsgrenze des Motormodells: Drehmoment über der Freigabe von Kupplung oder Getriebe.",
            "Extrem überzogen (Ladedruck, Einspritzdruck und Menge weit über den Grenzen): testet Schadensmodell und Schutzsperre.");
    }

    private static readonly Lazy<IReadOnlyList<TestMap>> N47 = new(() => Build(
        VehicleCatalog.E91Touring318d,
        "n47",
        ["ca. 143 PS / 300 Nm", "ca. 175 PS / 365 Nm", "ca. 190 PS / 400 Nm", "über 230 PS – mit Bauteilschaden"],
        "Sauber abgestimmte Stage 1 für den N47: mehr Menge und Ladedruck bis 1,7 bar, Raildruck wie Serie, Abgastemperatur unter 800 °C.",
        "Sportliches File an der Belastungsgrenze: Ladedruck und Abgastemperatur knapp unter den Grenzen, Kupplung/ZMS über der Freigabe.",
        "Extrem überzogen (2,1 bar Ladedruck, 2100 bar Raildruck, λ 1,0): testet Schadensmodell und Schutzsperre."));

    private static readonly Lazy<IReadOnlyList<TestMap>> N57 = new(() => Build(
        VehicleCatalog.F06GranCoupe640d,
        "n57",
        ["ca. 313 PS / 630 Nm", "ca. 350 PS / 705 Nm", "ca. 360 PS / 750 Nm", "über 450 PS – mit Bauteilschaden"],
        "Sauber abgestimmte Stage 1 für den N57Z: +11 % Menge, Ladedruck bis 2,4 bar, Raildruck wie Serie – unter der Getriebefreigabe des 8HP70.",
        "Sportliches File an der Belastungsgrenze: Abgastemperatur knapp unter 850 °C, Drehmoment über der Freigabe des Automatikgetriebes.",
        "Extrem überzogen (2,9 bar Ladedruck, 2250 bar Raildruck, λ 1,0): testet Schadensmodell und Schutzsperre."));

    private static readonly Lazy<IReadOnlyList<TestMap>> M57 = new(() => Build(
        VehicleCatalog.E46Sedan330d,
        "m57tu",
        ["ca. 205 PS / 410 Nm", "ca. 248 PS / 490 Nm", "ca. 270 PS / 540 Nm", "über 340 PS – mit Bauteilschaden"],
        "Sauber abgestimmte Stage 1 für den M57TÜ: mehr Menge und Ladedruck, Raildruck wie Serie, Abgastemperatur mit Reserve.",
        "Sportliches File an der Belastungsgrenze: Ladedruck und Abgastemperatur knapp unter den Grenzen, Kupplung/ZMS über der Freigabe.",
        "Extrem überzogen (Ladedruck, Raildruck und Menge weit über den Grenzen, λ 1,0): testet Schadensmodell und Schutzsperre."));

    private static readonly Lazy<IReadOnlyList<TestMap>> N54 = new(() => Build(
        VehicleCatalog.E90Sedan335i,
        "n54",
        ["ca. 309 PS / 405 Nm", "ca. 343 PS / 450 Nm", "ca. 365 PS / 485 Nm", "über 520 Nm – Klopfen, Bauteilschaden, Notlauf"],
        "Sauber abgestimmte Stage 1 für den Biturbo-Benziner: mehr Ladedruck, λ-Bauteilschutz unverändert, Klopfregelung im unauffälligen Bereich.",
        "Sportliches File an der Belastungsgrenze: Die Klopfregelung nimmt sichtbar Zündwinkel zurück, Abgastemperatur knapp unter der Grenze.",
        "Extrem überzogener Ladedruck: starkes Klopfen, Lader und Kolben über der Grenze – testet Schadensmodell und Schutzsperre."));

    private static readonly Lazy<IReadOnlyList<TestMap>> Arl = new(() => Build(
        VehicleCatalog.Golf4TdiArl,
        "arl",
        ["ca. 150 PS / 320 Nm", "ca. 180 PS / 375 Nm", "ca. 190 PS / 410 Nm", "über 240 PS – mit Bauteilschaden"],
        "Sauber abgestimmte Stage 1 für den Pumpe-Düse-TDI: mehr Menge und Ladedruck, Rauchbegrenzung aktiv, Abgastemperatur mit Reserve.",
        "Sportliches File an der Belastungsgrenze: Ladedruck knapp unter der Grenze, Drehmoment über der Freigabe von Kupplung und ZMS.",
        "Extrem überzogen (Ladedruck und Menge weit über den Grenzen, λ 1,0): testet Schadensmodell und Schutzsperre."));

    private static readonly Lazy<IReadOnlyList<TestMap>> Bkd = new(() => Build(
        VehicleCatalog.Golf5TdiBkd,
        "bkd",
        ["ca. 142 PS / 320 Nm", "ca. 173 PS / 385 Nm", "ca. 185 PS / 420 Nm", "über 230 PS – mit Bauteilschaden"],
        "Sauber abgestimmte Stage 1 für den 2.0 TDI 16V: mehr Menge und Ladedruck, Rauchbegrenzung aktiv, Abgastemperatur mit Reserve.",
        "Sportliches File an der Belastungsgrenze: Ladedruck knapp unter der Grenze, Drehmoment über der Freigabe von Kupplung und ZMS.",
        "Extrem überzogen (Ladedruck und Menge weit über den Grenzen, λ 1,0): testet Schadensmodell und Schutzsperre."));

    private static readonly Lazy<IReadOnlyList<TestMap>> Cczb = new(() => Build(
        VehicleCatalog.Golf6Gti,
        "cczb",
        ["ca. 215 PS / 285 Nm", "ca. 242 PS / 320 Nm", "ca. 255 PS / 340 Nm", "über 300 PS – mit Bauteilschaden"],
        "Sauber abgestimmte Stage 1 für den 2.0 TFSI: mehr Ladedruck, λ-Bauteilschutz unverändert, Klopfregelung im unauffälligen Bereich.",
        "Sportliches File an der Belastungsgrenze: Die Klopfregelung nimmt sichtbar Zündwinkel zurück, Abgastemperatur knapp unter der Grenze.",
        "Extrem überzogener Ladedruck: starkes Klopfen, Lader und Kolben über der Grenze – testet Schadensmodell und Schutzsperre."));

    private static IReadOnlyList<TestMap> Build(VehicleSpec vehicle, string prefix, string[] expectations, string stage1, string stage2, string overbred)
    {
        var tunes = TunePresets.For(vehicle);
        var code = vehicle.Engine.Code;
        List<TestMap> maps =
        [
            new("serie", "Original-Serie", expectations[0],
                $"Referenz-File: Seriendatenstand {code} {vehicle.Engine.PowerPs} PS – Grundlage für jeden Vorher/Nachher-Vergleich.",
                $"{prefix}_original_serie.bin", tunes[0], TestMapVerdict.Passed),
            new("stage1", "Claude Stage 1", expectations[1], stage1, $"{prefix}_claude_stage1.bin", tunes[1], TestMapVerdict.Passed),
        ];
        if (tunes.Count > 2)
        {
            maps.Add(new("stage2", "Tuner-Map Aggressiv / Stage 2", expectations[2], stage2, $"{prefix}_stage2_aggressiv.bin", tunes[2], TestMapVerdict.PassedWithWarnings));
            maps.Add(new("motorschaden", "Überzüchtetes Test-File (Motorschaden-Test)", expectations[3], overbred, $"{prefix}_motorschaden_test.bin", tunes[3], TestMapVerdict.Blocked));
        }

        return [.. maps.Select(m => m with { SoftwareIdent = vehicle.SimSoftwareIdent })];
    }

    /// <summary>
    /// Legt die Test-Maps als .bin-Dateien in einem Ordner ab (fehlende oder veraltete werden neu geschrieben,
    /// eigene Dateien im Ordner bleiben unangetastet).
    /// </summary>
    public static IReadOnlyList<string> WriteTo(string folder, VehicleSpec? vehicle = null)
    {
        Directory.CreateDirectory(folder);
        var paths = new List<string>();
        foreach (var map in vehicle is null ? All : For(vehicle))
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
