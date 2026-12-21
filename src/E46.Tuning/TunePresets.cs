using E46.Core.Tuning;

namespace E46.Tuning;

/// <summary>Beispiel-Datenstände und Regler zum Anpassen (nur Simulator).</summary>
public static class TunePresets
{
    /// <summary>Serie.</summary>
    public static TuneMap Stock => TuneMap.Stock;

    /// <summary>Moderat: mehr Menge und etwas mehr Ladedruck, Raildruck wie Serie. Bleibt im Prüfstand unter allen Grenzen.</summary>
    public static TuneMap Stage1 { get; } = Adjust(
        TuneMap.Stock,
        "Stage 1 moderat (Simulator)",
        torquePercent: 14,
        boostOffsetHpa: 200,
        boostMaxHpa: 2650,
        railOffsetBar: 0,
        railMaxBar: 1600,
        smokeLambdaMin: 1.15,
        boostLimitHpa: 2800);

    /// <summary>Absichtlich zu aggressiv: überschreitet Lader-, Rail- und Abgastemperaturgrenze.</summary>
    public static TuneMap TooAggressive { get; } = Adjust(
        TuneMap.Stock,
        "Zu aggressiv (Schadenstest)",
        torquePercent: 30,
        boostOffsetHpa: 620,
        boostMaxHpa: 3060,
        railOffsetBar: 200,
        railMaxBar: 1800,
        smokeLambdaMin: 1.05,
        boostLimitHpa: 3300);

    public static IReadOnlyList<TuneMap> All { get; } = [Stock, Stage1, TooAggressive];

    /// <summary>
    /// Passt einen Datenstand an (wie die Regler im Prüfstand): Menge in %, Ladedruck und Raildruck
    /// als Aufschlag mit Obergrenze, Rauchbegrenzer λmin und Überladeschutz.
    /// Der Ladedruck wird nur im Bereich ab 1750 1/min voll angehoben (darunter anteilig), weil
    /// der Lader unten ohnehin nicht mehr liefern kann.
    /// </summary>
    public static TuneMap Adjust(
        TuneMap baseline,
        string name,
        double torquePercent,
        double boostOffsetHpa,
        double boostMaxHpa,
        double railOffsetBar,
        double railMaxBar,
        double smokeLambdaMin,
        double boostLimitHpa)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        var axis = TuneMap.RpmAxis;
        var torque = baseline.TorqueLimiter.Values.Select(v => v * (1 + (torquePercent / 100))).ToArray();
        // Anheben um den Aufschlag, gedeckelt auf die Obergrenze – aber nie unter den Ausgangswert.
        var boost = baseline.BoostTarget.Values
            .Select((v, i) => Math.Max(v, Math.Min(v + (boostOffsetHpa * Math.Clamp((axis[i] - 1000) / 750.0, 0, 1)), boostMaxHpa)))
            .ToArray();
        var rail = baseline.RailTarget.Values
            .Select((v, i) => Math.Max(v, Math.Min(v + (railOffsetBar * Math.Clamp((axis[i] - 1000) / 1000.0, 0, 1)), railMaxBar)))
            .ToArray();
        return baseline.With(
            name: name,
            torqueLimiter: baseline.TorqueLimiter.With(torque),
            boostTarget: baseline.BoostTarget.With(boost),
            railTarget: baseline.RailTarget.With(rail),
            smokeLambdaMin: smokeLambdaMin,
            boostLimitHpa: boostLimitHpa);
    }
}
