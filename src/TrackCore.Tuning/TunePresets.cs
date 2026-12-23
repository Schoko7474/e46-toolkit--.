using TrackCore.Core.Tuning;
using TrackCore.Core.Vehicles;

namespace TrackCore.Tuning;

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

    /// <summary>
    /// Serie, Stage 1, Stage 2 und Motorschaden-Test für ein Fahrzeug (E46: die abgestimmten Kennlinien oben).
    /// Abgeleitete Fahrzeuge bekommen errechnete Datenstände, Saugmotoren nur Serie und Stage 1, gesperrte nur Serie.
    /// </summary>
    public static IReadOnlyList<TuneMap> For(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        if (!vehicle.IsReference)
        {
            return vehicle.TuningUnlocked ? Derived(vehicle) : [vehicle.StockTune];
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
            _ => [vehicle.StockTune],
        };
    }

    /// <summary>Mehr Drehmoment in der errechneten Stage 1 gegenüber Serie [%].</summary>
    internal static double DerivedStage1Percent(EngineSpec engine) => !engine.Turbocharged ? 1 : engine.IsPetrol ? 10 : 12;

    /// <summary>Mehr Drehmoment in der errechneten Stage 2 gegenüber Serie [%].</summary>
    internal static double DerivedStage2Percent(EngineSpec engine) => engine.IsPetrol ? 21 : 20;

    /// <summary>
    /// Test-Maps für Motoren ohne eigene Abstimmung: Menge in Prozent, Ladedruck im Verhältnis zum
    /// Serien-Überdruck. Die Grenzen dazu stehen in <see cref="DamageLimits.For"/>.
    /// </summary>
    private static IReadOnlyList<TuneMap> Derived(VehicleSpec vehicle)
    {
        var stock = vehicle.StockTune;
        var engine = vehicle.Engine;
        if (!engine.Turbocharged)
        {
            return [stock, Adjust(stock, Stage1Name, DerivedStage1Percent(engine), 0, 0, 0, 0, stock.SmokeLambdaMin, stock.BoostLimitHpa, revLimitRpm: stock.RevLimitRpm + 200)];
        }

        var boost = stock.BoostTarget.Max - 1013;
        var rail = stock.RailTarget.Max;
        TuneMap Tuned(string name, double torque, double boostPart, double railOffset, double lambda, double? revLimit = null, double topPercent = 0)
        {
            var target = stock.BoostTarget.Max + (boost * boostPart);
            return Adjust(stock, name, torque, boost * boostPart, target, railOffset, rail + railOffset, lambda, target + 300, topPercent, revLimit);
        }

        return engine.IsPetrol
            ?
            [
                stock,
                Tuned(Stage1Name, DerivedStage1Percent(engine), 0.28, 0, stock.SmokeLambdaMin),
                Tuned(Stage2Name, DerivedStage2Percent(engine), 0.46, 10, stock.SmokeLambdaMin - 0.02),
                Tuned(OverbredName, 60, 0.95, 60, 0.97, stock.RevLimitRpm + 400),
            ]
            :
            [
                stock,
                Tuned(Stage1Name, DerivedStage1Percent(engine), 0.10, 0, stock.SmokeLambdaMin),
                Tuned(Stage2Name, DerivedStage2Percent(engine), 0.16, 60, Math.Min(stock.SmokeLambdaMin, 1.12), topPercent: -5),
                Tuned(OverbredName, 70, 0.6, 300, 1.0, 5000),
            ];
    }

    private static readonly Lazy<IReadOnlyList<TuneMap>> N47 = new(() =>
    {
        var stock = VehicleCatalog.E91Touring318d.StockTune;
        return
        [
            stock,
            Adjust(stock, "Claude Stage 1 (Simulator)", 19, 230, 2700, 0, 1800, 1.17, 2900, revLimitRpm: 4800),
            Adjust(stock, "Tuner-Map Aggressiv / Stage 2 (Simulator)", 31, 300, 2740, 60, 1860, 1.07, 2950, torqueTopPercent: -3, revLimitRpm: 4800),
            Adjust(stock, "Überzüchtetes Test-File (Motorschaden-Test)", 58, 700, 3150, 300, 2100, 1.00, 3400, revLimitRpm: 5000),
        ];
    });

    private static readonly Lazy<IReadOnlyList<TuneMap>> N57 = new(() =>
    {
        var stock = VehicleCatalog.F06GranCoupe640d.StockTune;
        return
        [
            stock,
            Adjust(stock, "Claude Stage 1 (Simulator)", 11, 150, 3400, 0, 2000, 1.16, 3700, revLimitRpm: 5000),
            Adjust(stock, "Tuner-Map Aggressiv / Stage 2 (Simulator)", 18, 250, 3480, 70, 2070, 1.12, 3750, torqueTopPercent: -5, revLimitRpm: 5000),
            Adjust(stock, "Überzüchtetes Test-File (Motorschaden-Test)", 46, 700, 3950, 250, 2250, 1.00, 4100, revLimitRpm: 5000),
        ];
    });

    private const string Stage1Name = "Claude Stage 1 (Simulator)";
    private const string Stage2Name = "Tuner-Map Aggressiv / Stage 2 (Simulator)";
    private const string OverbredName = "Überzüchtetes Test-File (Motorschaden-Test)";

    private static readonly Lazy<IReadOnlyList<TuneMap>> M57 = new(() =>
    {
        var stock = VehicleCatalog.E46Sedan330d.StockTune;
        return
        [
            stock,
            Adjust(stock, Stage1Name, 18, 270, 2650, 0, 1600, 1.18, 2850),
            Adjust(stock, Stage2Name, 30, 400, 2760, 70, 1670, 1.08, 2950, torqueTopPercent: -3),
            Adjust(stock, OverbredName, 62, 800, 3200, 300, 1900, 1.00, 3400, revLimitRpm: 5000),
        ];
    });

    private static readonly Lazy<IReadOnlyList<TuneMap>> Arl = new(() =>
    {
        var stock = VehicleCatalog.Golf4TdiArl.StockTune;
        return
        [
            stock,
            Adjust(stock, Stage1Name, 18, 260, 2650, 0, 2050, 1.17, 2850),
            Adjust(stock, Stage2Name, 28, 330, 2750, 70, 2120, 1.09, 2950, torqueTopPercent: -4),
            Adjust(stock, OverbredName, 60, 750, 3150, 300, 2350, 1.00, 3400, revLimitRpm: 5000),
        ];
    });

    private static readonly Lazy<IReadOnlyList<TuneMap>> Bkd = new(() =>
    {
        var stock = VehicleCatalog.Golf5TdiBkd.StockTune;
        return
        [
            stock,
            Adjust(stock, Stage1Name, 19, 270, 2650, 0, 2050, 1.17, 2850),
            Adjust(stock, Stage2Name, 30, 350, 2750, 70, 2120, 1.08, 2950, torqueTopPercent: -3),
            Adjust(stock, OverbredName, 62, 750, 3150, 300, 2350, 1.00, 3400, revLimitRpm: 5000),
        ];
    });

    private static readonly Lazy<IReadOnlyList<TuneMap>> N54 = new(() =>
    {
        var stock = VehicleCatalog.E90Sedan335i.StockTune;
        return
        [
            stock,
            Adjust(stock, Stage1Name, 13, 240, 2060, 0, 200, 0.86, 2350),
            Adjust(stock, Stage2Name, 25, 460, 2260, 10, 210, 0.83, 2550),
            Adjust(stock, OverbredName, 62, 1150, 2950, 50, 260, 0.97, 3200, revLimitRpm: 7400),
        ];
    });

    private static readonly Lazy<IReadOnlyList<TuneMap>> Cczb = new(() =>
    {
        var stock = VehicleCatalog.Golf6Gti.StockTune;
        return
        [
            stock,
            Adjust(stock, Stage1Name, 15, 280, 2220, 0, 150, 0.86, 2450),
            Adjust(stock, Stage2Name, 25, 480, 2420, 10, 160, 0.83, 2650),
            Adjust(stock, OverbredName, 55, 1100, 3000, 50, 210, 0.97, 3300, revLimitRpm: 7200),
        ];
    });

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
        var axis = baseline.Axis;
        // Menge: Grundaufschlag über alles, dazu ein Aufschlag "oben": Diesel ab 2500 bis 4000 1/min einsetzend, Benziner ab 4000 bis 6000 1/min.
        var (topFrom, topRange) = axis[^1] > 6000 ? (4000.0, 2000.0) : (2500.0, 1500.0);
        var torque = baseline.TorqueLimiter.Values
            .Select((v, i) => v * (1 + (torquePercent / 100) + (torqueTopPercent / 100 * Math.Clamp((axis[i] - topFrom) / topRange, 0, 1))))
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
