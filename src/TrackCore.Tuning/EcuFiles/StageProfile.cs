using TrackCore.Core.Tuning;
using TrackCore.Core.Vehicles;

namespace TrackCore.Tuning.EcuFiles;

/// <summary>Eine Tuning-Stufe, die TrackCore auf das eigene Original anwenden kann.</summary>
/// <param name="Target">Zielwerte aus dem Prüfstandsmodell.</param>
/// <param name="Notice">Voraussetzung an die Hardware (null: keine).</param>
/// <param name="Tune">Volllast-Kennlinien, aus denen das Verhältnis zur Serie stammt.</param>
/// <param name="TorqueFactor">Höchste Anhebung des Drehmoments gegenüber dem Serien-Höchstwert.</param>
/// <param name="BoostMaxHpa">Obergrenze des Ladedruck-Sollwerts, absolut.</param>
/// <param name="RailMaxBar">Obergrenze des Raildruck-Sollwerts (null: Raildruck bleibt Serie).</param>
public sealed record StageProfile(string Name, string Target, string Summary, string? Notice, TuneMap Tune, double TorqueFactor, double BoostMaxHpa, double? RailMaxBar);

/// <summary>
/// Stufen für echte Datenstände. Das überzüchtete Test-File des Prüfstands gehört ausdrücklich nicht dazu: Es
/// existiert nur als Simulator-Datei und lässt sich auf kein Original anwenden.
/// </summary>
public static class StageProfiles
{
    public static StageProfile Stage1 { get; } = new(
        "TrackCore Stage 1",
        "ca. 185 PS / 400 Nm",
        "Fahrerwunsch, Drehmomentbegrenzer und Ladedruck angehoben, Raildruck bleibt Serie.",
        null,
        TunePresets.ClaudeStage1,
        TorqueFactor: 1.21,
        BoostMaxHpa: 2710,
        RailMaxBar: null);

    public static StageProfile Stage2 { get; } = new(
        "Stage 2 Sport",
        "ca. 205 PS / 435 Nm",
        "Zusätzlich Raildruck bis 1670 bar. Im Modell knapp unter der Grenze der Abgastemperatur.",
        "Nur mit verstärkter Kupplung und intaktem Zweimassenschwungrad; Lader, Ladeluftkühler, Schläuche und Injektoren müssen in Ordnung sein.",
        TunePresets.Stage2,
        TorqueFactor: 1.30,
        BoostMaxHpa: 2750,
        RailMaxBar: 1670);

    public static IReadOnlyList<StageProfile> All { get; } = [Stage1, Stage2];

    /// <summary>Die Stufen sind auf den M47TU im EDC16C1 abgestimmt und werden nur dort angeboten.</summary>
    public static bool Fits(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return ThermalModel.Knows(vehicle) && EcuTemplates.IsMadeFor(vehicle);
    }
}
