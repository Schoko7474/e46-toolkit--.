using E46.Core.Tuning;

namespace E46.Tuning;

/// <summary>Beispiel-Datenstände und Regler zum Anpassen (nur Simulator).</summary>
public static class TunePresets
{
    /// <summary>Serie.</summary>
    public static TuneMap Stock => TuneMap.Stock;

    /// <summary>
    /// „Claude Stage 1“ (ca. 185 PS / 400 Nm): +21 % Menge, Ladedruck bis 1,70 bar, Rauchbegrenzer
    /// λ ≥ 1,18, Raildruck und Abregeldrehzahl wie Serie. Im Modell-Prüfstand ohne Warnung:
    /// Abgastemperatur unter 800 °C, alle Werte mit Abstand zu den Schadensgrenzen.
    /// </summary>
    public static TuneMap ClaudeStage1 { get; } = Explicit(
        "Claude Stage 1 (Simulator)",
        torque: [40, 49.6, 60.5, 68.4, 73.8, 74.4, 73.2, 70.2, 66.6, 55.7, 40],
        boost: [1180, 1540, 2100, 2610, 2710, 2710, 2710, 2680, 2640, 2510, 2410],
        rail: [700, 900, 1100, 1300, 1450, 1550, 1600, 1600, 1600, 1600, 1550],
        smokeLambdaMin: 1.18,
        boostLimitHpa: 2850,
        revLimitRpm: 4750);

    /// <summary>
    /// „Tuner-Map Aggressiv / Stage 2“ (ca. 205 PS / 435 Nm): Ladedruck 1,74 bar, Raildruck bis 1670 bar,
    /// Rauchbegrenzer λ ≥ 1,07, Menge über der Drehzahl so geformt, dass die Abgastemperatur knapp
    /// unter 850 °C bleibt. Besteht den Prüfstand – aber mit Warnungen (Kupplung/ZMS, Werte nahe Grenze).
    /// </summary>
    public static TuneMap Stage2 { get; } = Explicit(
        "Tuner-Map Aggressiv / Stage 2 (Simulator)",
        torque: [40, 52, 65, 80, 79.5, 76.8, 75, 74.4, 73.9, 65, 53],
        boost: [1200, 1650, 2250, 2700, 2750, 2750, 2750, 2750, 2745, 2620, 2470],
        rail: [750, 950, 1180, 1400, 1540, 1620, 1650, 1670, 1670, 1660, 1600],
        smokeLambdaMin: 1.07,
        boostLimitHpa: 2950,
        revLimitRpm: 4750);

    /// <summary>
    /// „Überzüchtetes Test-File (Motorschaden-Test)“: 2,1 bar Ladedruck, 1850 bar Raildruck, λ 1,0,
    /// Abregeldrehzahl 5000 1/min. Überschreitet Lader-, Rail- und Abgastemperaturgrenze – zum Testen
    /// von Schadensmodell und Schutzsperre.
    /// </summary>
    public static TuneMap Overbred { get; } = Explicit(
        "Überzüchtetes Test-File (Motorschaden-Test)",
        torque: [48, 62, 78, 92, 96, 96, 94, 90, 86, 76, 64],
        boost: [1300, 1800, 2500, 3000, 3100, 3100, 3100, 3080, 3050, 2900, 2750],
        rail: [800, 1050, 1300, 1550, 1700, 1800, 1850, 1850, 1850, 1850, 1800],
        smokeLambdaMin: 1.00,
        boostLimitHpa: 3400,
        revLimitRpm: 5000);

    public static IReadOnlyList<TuneMap> All { get; } = [Stock, ClaudeStage1, Stage2, Overbred];

    /// <summary>Datenstand mit ausdrücklich angegebenen Volllast-Kennlinien (wie ein Tuner sie abstimmt).</summary>
    public static TuneMap Explicit(
        string name,
        IReadOnlyList<double> torque,
        IReadOnlyList<double> boost,
        IReadOnlyList<double> rail,
        double smokeLambdaMin,
        double boostLimitHpa,
        double revLimitRpm)
    {
        var stock = TuneMap.Stock;
        return stock.With(
            name: name,
            torqueLimiter: stock.TorqueLimiter.With(torque),
            boostTarget: stock.BoostTarget.With(boost),
            railTarget: stock.RailTarget.With(rail),
            smokeLambdaMin: smokeLambdaMin,
            boostLimitHpa: boostLimitHpa,
            revLimitRpm: revLimitRpm);
    }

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
        double boostLimitHpa,
        double torqueTopPercent = 0,
        double? revLimitRpm = null)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        var axis = TuneMap.RpmAxis;
        // Menge: Grundaufschlag über alles, dazu ein Aufschlag "oben", der ab 2500 1/min einsetzt und ab 4000 1/min voll wirkt.
        var torque = baseline.TorqueLimiter.Values
            .Select((v, i) => v * (1 + (torquePercent / 100) + (torqueTopPercent / 100 * Math.Clamp((axis[i] - 2500) / 1500.0, 0, 1))))
            .ToArray();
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
            boostLimitHpa: boostLimitHpa,
            revLimitRpm: revLimitRpm ?? baseline.RevLimitRpm);
    }
}
