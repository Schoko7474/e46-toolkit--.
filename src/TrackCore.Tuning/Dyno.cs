using System.Globalization;
using TrackCore.Core.Faults;
using TrackCore.Core.Tuning;
using TrackCore.Core.Vehicles;
using TrackCore.Simulator;

namespace TrackCore.Tuning;

public enum DamageSeverity
{
    /// <summary>Hinweis – Datenstand bleibt testbar.</summary>
    Warning,

    /// <summary>Bauteil würde Schaden nehmen – Datenstand wird für das Fahrzeug gesperrt.</summary>
    Damage,
}

/// <summary>Eine überwachte Grenze.</summary>
public sealed record DamageLimit(
    string Id,
    string Signal,
    string Quantity,
    string Unit,
    double Limit,
    DamageSeverity Severity,
    string Component,
    string Explanation);

/// <summary>Eine Grenzüberschreitung mit Erklärung.</summary>
public sealed record DamageEvent(DamageLimit Limit, double Peak, double AtRpm, double AtSeconds)
{
    public string Headline => Limit.Severity == DamageSeverity.Damage
        ? $"{Limit.Component}: Schaden"
        : $"{Limit.Component}: Warnung";

    public string Detail => string.Create(
        CultureInfo.GetCultureInfo("de-DE"),
        $"{Limit.Quantity} {FormatValue(Peak)} {Limit.Unit} (Grenze {FormatValue(Limit.Limit)} {Limit.Unit}) bei {AtRpm:0} 1/min. {Limit.Explanation}");

    private string FormatValue(double v) => v.ToString(
        Limit.Signal switch
        {
            DamageLimits.BoostRelSignal => "0.00",
            EngineModel.Soot or EngineModel.KnockRetard => "0.0",
            _ => "0",
        },
        CultureInfo.GetCultureInfo("de-DE"));
}

/// <summary>Einstellbare Schadensgrenzen (Standard nach Vorgabe: 1,75 bar / 1700 bar / 850 °C).</summary>
public sealed record DamageLimits
{
    /// <summary>Abgeleitetes Signal: Ladedruck relativ (Ist − Atmosphäre) in bar.</summary>
    public const string BoostRelSignal = "boost_rel";

    public double BoostRelBar { get; init; } = 1.75;

    public double RailBar { get; init; } = 1700;

    public double EgtC { get; init; } = 850;

    /// <summary>Warnung Kupplung/ZMS (Serienkupplung hält im Modell ca. 420 Nm).</summary>
    public double TorqueNm { get; init; } = 420;

    /// <summary>Warnung Rauch (Trübung).</summary>
    public double SootK { get; init; } = 2.5;

    /// <summary>So lange muss eine Grenze überschritten sein, damit sie zählt (Messrauschen).</summary>
    public double SustainSeconds { get; init; } = 0.3;

    /// <summary>Motorkennung für die Erklärtexte.</summary>
    public string EngineCode { get; init; } = "M47TU";

    /// <summary>Auslegungsdruck der Einspritzanlage (für die Erklärtexte).</summary>
    public double RailDesignBar { get; init; } = 1600;

    /// <summary>Warnung Klopfregelung (Benziner): Zündwinkelrücknahme in °KW.</summary>
    public double KnockDegrees { get; init; } = 6;

    /// <summary>Fahrzeug, für das die Grenzen gelten (Bauteilnamen und Erklärtexte).</summary>
    public VehicleSpec Vehicle { get; init; } = VehicleCatalog.Default;

    /// <summary>Lader-Bezeichnung (für die Erklärtexte).</summary>
    public string ChargerText { get; init; } = "Der VNT-Lader";

    /// <summary>Grenzwerte passend zum Fahrzeug (Lader, Einspritzanlage, Kupplung/Getriebe).</summary>
    public static DamageLimits For(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var engine = vehicle.Engine;
        if (engine.Code == "M47TU")
        {
            return new DamageLimits();
        }

        var limits = new DamageLimits
        {
            Vehicle = vehicle,
            EngineCode = engine.Code,
            RailDesignBar = engine.RailDesignBar,
            RailBar = engine.RailDesignBar + (engine.IsPetrol ? 20 : 100),
            EgtC = engine.ExhaustLimitC,
            TorqueNm = vehicle.Drivetrain.ClutchTorqueNm,
        };
        return engine.Code switch
        {
            "N57Z" => limits with { BoostRelBar = 2.65, ChargerText = "Die zweistufige Aufladung" },
            "M57TU" => limits with { BoostRelBar = 1.80 },
            "N54" => limits with { BoostRelBar = 1.30, ChargerText = "Die beiden kleinen Turbolader" },
            "CCZB" => limits with { BoostRelBar = 1.45, ChargerText = "Der K03-Lader" },
            _ when !vehicle.IsReference => limits with
            {
                // Errechnet aus dem Serien-Ladedruck; Benziner fahren ab Werk weiter unter der Laderauslegung als Diesel.
                BoostRelBar = Math.Max(0.4, ((vehicle.StockTune.BoostTarget.Max - 1013) / 1000 * (engine.IsPetrol ? 1.5 : 1.2)) + 0.05),
                ChargerText = "Der Turbolader",
            },
            _ => limits,
        };
    }

    public IReadOnlyList<DamageLimit> ToList()
    {
        var petrol = Vehicle.Engine.IsPetrol;
        var pd = Vehicle.Engine.IsUnitInjector;
        var automatic = Vehicle.Drivetrain.Automatic;
        var gearbox = Vehicle.IsReference ? "Automatikgetriebe (8HP70)" : "Automatikgetriebe";
        return
        [
            new("turbo", BoostRelSignal, "Ladedruck", "bar", BoostRelBar, DamageSeverity.Damage, "Turbolader",
                $"{ChargerText} arbeitet außerhalb des Kennfelds: Die Laderdrehzahl übersteigt die Freigabe – Lagerschaden, Verdichter- oder Turbinenrad kann bersten."),
            new("rail", EngineModel.RailActual, pd ? "PD-Einspritzdruck" : "Raildruck", "bar", RailBar, DamageSeverity.Damage,
                pd ? "PD-Elemente / Nockenwelle" : "Injektoren / Hochdruckpumpe",
                pd
                    ? string.Create(CultureInfo.GetCultureInfo("de-DE"), $"Die Pumpe-Düse-Elemente des {EngineCode} sind für ca. {RailDesignBar:0} bar ausgelegt. Darüber laufen Nocken und Rollenkipphebel ein und die Elementdichtungen versagen.")
                    : string.Create(CultureInfo.GetCultureInfo("de-DE"), $"Injektoren und Hochdruckpumpe des {EngineCode} sind für ca. {RailDesignBar:0} bar ausgelegt. Darüber drohen undichte Düsen, Nadelverschleiß und Pumpenschaden – Späne zerstören dann die ganze Einspritzanlage.")),
            new("egt", EngineModel.ExhaustTemperature, "Abgastemperatur", "°C", EgtC, DamageSeverity.Damage, petrol ? "Kolben / Turbine" : "Kolben",
                petrol
                    ? "Zu mageres Gemisch und zu späte Zündung bei hohem Ladedruck: Kolbenböden und Ringstege brennen durch, das Turbinengehäuse reißt."
                    : "Zu viel Kraftstoff für die vorhandene Luft: Die Verbrennung läuft lange nach, Kolbenboden und Ringstege überhitzen und schmelzen an; auch die Turbine wird thermisch überlastet."),
            new("torque", EngineModel.Torque, "Drehmoment", "Nm", TorqueNm, DamageSeverity.Warning, automatic ? gearbox : "Kupplung / Zweimassenschwungrad",
                automatic
                    ? $"{(Vehicle.IsReference ? "Das 8HP70 ist für ca. 700 Nm freigegeben" : string.Create(CultureInfo.GetCultureInfo("de-DE"), $"Das Automatikgetriebe ist im Modell für ca. {TorqueNm:0} Nm ausgelegt"))}. Darüber rutschen die Kupplungen im Getriebe, Wandlerüberbrückung und Lamellen verschleißen schnell."
                    : "Serienkupplung und ZMS sind für das Seriendrehmoment ausgelegt. Deutlich mehr führt zu Rutschen und ZMS-Schäden."),
            petrol
                ? new("knock", EngineModel.KnockRetard, "Zündwinkelrücknahme", "°KW", KnockDegrees, DamageSeverity.Warning, "Klopfregelung",
                    "Der Motor klopft und die Klopfregelung nimmt den Zündwinkel weit zurück: Leistung sinkt, die Abgastemperatur steigt. Mehr Ladedruck bringt hier nichts mehr.")
                : new("soot", EngineModel.Soot, "Rauchtrübung", "1/m", SootK, DamageSeverity.Warning, "Rauchbegrenzer",
                    "Sichtbarer Schwarzrauch: Der Rauchbegrenzer lässt zu wenig Luftüberschuss zu. Folge: Verkokung von AGR und Ansaugtrakt, hohe Abgastemperatur."),
        ];
    }
}

/// <summary>
/// Überwacht Messwerte gegen die Schadensgrenzen. Funktioniert mit Simulator-Snapshots (Prüfstand)
/// und mit Live-Daten; für den Ladedruck werden boost_act und patm benötigt.
/// </summary>
public sealed class DamageMonitor(DamageLimits? limits = null)
{
    private readonly Dictionary<string, double> _exceedSince = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DamageEvent> _events = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _peaks = new(StringComparer.Ordinal);

    public DamageLimits Limits { get; } = limits ?? new DamageLimits();

    public IReadOnlyList<DamageEvent> Events => [.. _events.Values.OrderByDescending(e => e.Limit.Severity).ThenBy(e => e.AtSeconds)];

    public bool HasDamage => _events.Values.Any(e => e.Limit.Severity == DamageSeverity.Damage);

    /// <summary>Höchstwert je Grenze (Id → Wert).</summary>
    public IReadOnlyDictionary<string, double> Peaks => _peaks;

    public void Reset()
    {
        _exceedSince.Clear();
        _events.Clear();
        _peaks.Clear();
    }

    /// <summary>Prüft einen Messzeitpunkt. Gibt neu erkannte Grenzüberschreitungen zurück.</summary>
    public IReadOnlyList<DamageEvent> Check(IReadOnlyDictionary<string, double> values, double seconds)
    {
        ArgumentNullException.ThrowIfNull(values);
        var fresh = new List<DamageEvent>();
        var rpm = values.GetValueOrDefault(EngineModel.Rpm);
        foreach (var limit in Limits.ToList())
        {
            if (!TryGet(values, limit.Signal, out var value))
            {
                continue;
            }

            _peaks[limit.Id] = Math.Max(_peaks.GetValueOrDefault(limit.Id, double.MinValue), value);
            if (value <= limit.Limit)
            {
                _exceedSince.Remove(limit.Id);
                continue;
            }

            if (!_exceedSince.TryGetValue(limit.Id, out var since))
            {
                _exceedSince[limit.Id] = seconds;
                since = seconds;
            }

            if (seconds - since < Limits.SustainSeconds)
            {
                continue;
            }

            if (_events.TryGetValue(limit.Id, out var existing))
            {
                if (value > existing.Peak)
                {
                    _events[limit.Id] = existing with { Peak = value, AtRpm = rpm };
                }

                continue;
            }

            var e = new DamageEvent(limit, value, rpm, seconds);
            _events[limit.Id] = e;
            fresh.Add(e);
        }

        return fresh;
    }

    private static bool TryGet(IReadOnlyDictionary<string, double> values, string signal, out double value)
    {
        if (signal == DamageLimits.BoostRelSignal)
        {
            if (values.TryGetValue(EngineModel.BoostActual, out var boost))
            {
                value = (boost - values.GetValueOrDefault(EngineModel.AtmosphericPressure, 1013)) / 1000.0;
                return true;
            }

            value = 0;
            return false;
        }

        return values.TryGetValue(signal, out value);
    }
}

/// <summary>Ein Messpunkt der Volllastkurve.</summary>
public sealed record DynoPoint(
    double Rpm,
    double PowerPs,
    double TorqueNm,
    double BoostRelBar,
    double RailBar,
    double EgtC,
    double SootK,
    double Lambda,
    double KnockDegrees = 0,
    double BackpressureHpa = 0);

/// <summary>Ergebnis einer Prüfstandsmessung.</summary>
public sealed record DynoResult(
    TuneMap Tune,
    IReadOnlyList<DynoPoint> Points,
    IReadOnlyList<DamageEvent> Events,
    IReadOnlyList<string> DtcCodes,
    bool LimpMode)
{
    /// <summary>Hardware-Setup der Messung (Serie, wenn nichts umgebaut ist).</summary>
    public RaceHardware Hardware { get; init; } = RaceHardware.Stock;

    public DynoPoint PeakPower => Points.MaxBy(p => p.PowerPs)!;

    public DynoPoint PeakTorque => Points.MaxBy(p => p.TorqueNm)!;

    public bool HasDamage => Events.Any(e => e.Limit.Severity == DamageSeverity.Damage);

    public string Summary => string.Create(
        CultureInfo.GetCultureInfo("de-DE"),
        $"{PeakPower.PowerPs:0} PS bei {Math.Round(PeakPower.Rpm / 10) * 10:0} 1/min · {PeakTorque.TorqueNm:0} Nm bei {Math.Round(PeakTorque.Rpm / 10) * 10:0} 1/min");
}

/// <summary>
/// Virtueller Leistungsprüfstand: Stufenmessung bei Volllast im 4. Gang. Die Bremse hält jede
/// Drehzahl, bis sich Ladedruck und Abgastemperatur eingestellt haben; dabei läuft der
/// <see cref="DamageMonitor"/> in jedem Rechenschritt mit. Läuft unabhängig von der Uhr in Sekundenbruchteilen.
/// </summary>
public static class DynoRunner
{
    public const double StartRpm = 1500;
    public const double StepRpm = 250;

    /// <summary>Höchste Messdrehzahl: Diesel 5000 1/min, Benziner 7000 1/min.</summary>
    public static double EndRpm(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return vehicle.Engine.IsPetrol ? 7000 : 5000;
    }

    public static DynoResult Run(
        TuneMap tune,
        DamageLimits? limits = null,
        IEnumerable<SimFault>? faults = null,
        double holdSeconds = 3.0,
        VehicleSpec? vehicle = null,
        RaceHardware? hardware = null)
    {
        ArgumentNullException.ThrowIfNull(tune);
        vehicle ??= VehicleCatalog.Default;
        var engine = new EngineModel(
            new SimulatorOptions { InitialScenario = EngineScenario.Idle, InitialCoolant = 88, Seed = 4646, Vehicle = vehicle },
            new FrozenClock())
        {
            Tune = tune,
            Hardware = hardware ?? RaceHardware.Stock,
            Load = LoadMode.Dyno,
            BrakeMode = DynoBrakeMode.Hold,
            BrakeRpm = StartRpm,
        };
        foreach (var fault in faults ?? [])
        {
            engine.SetFault(fault, true);
        }

        engine.Scenario = EngineScenario.Manual;
        engine.ManualPedal = 100;
        var monitor = new DamageMonitor(limits ?? DamageLimits.For(vehicle));
        var points = new List<DynoPoint>();
        var time = 0.0;
        const double dt = 0.05;
        engine.Advance(TimeSpan.FromSeconds(3)); // Anfahren der ersten Stufe
        time += 3;

        // Gemessen wird bis zur Enddrehzahl oder bis zur Abregeldrehzahl des Datenstands (M47TU Serie: 4750 1/min).
        var lastRpm = Math.Min(EndRpm(vehicle), tune.RevLimitRpm);
        for (var rpm = StartRpm; rpm <= lastRpm + 1; rpm += StepRpm)
        {
            engine.BrakeRpm = rpm;
            var samples = new List<IReadOnlyDictionary<string, double>>();
            for (var t = 0.0; t < holdSeconds; t += dt)
            {
                engine.Advance(TimeSpan.FromSeconds(dt));
                time += dt;
                var snapshot = engine.Snapshot();
                monitor.Check(snapshot, time);
                if (t >= holdSeconds - 0.5)
                {
                    samples.Add(snapshot);
                }
            }

            points.Add(Average(samples));
        }

        engine.ManualPedal = 0;
        engine.Advance(TimeSpan.FromSeconds(1));
        var codes = engine.Dtc.Entries.Select(e => DtcCodec.ToSae(e.Code)).ToList();
        return new DynoResult(tune, points, monitor.Events, codes, engine.LimpMode) { Hardware = engine.Hardware };
    }

    private static DynoPoint Average(List<IReadOnlyDictionary<string, double>> samples)
    {
        double Avg(string key) => samples.Average(s => s.GetValueOrDefault(key));
        return new DynoPoint(
            Avg(EngineModel.Rpm),
            Avg(EngineModel.Power),
            Avg(EngineModel.Torque),
            (Avg(EngineModel.BoostActual) - Avg(EngineModel.AtmosphericPressure)) / 1000.0,
            Avg(EngineModel.RailActual),
            Avg(EngineModel.ExhaustTemperature),
            Avg(EngineModel.Soot),
            Avg(EngineModel.Lambda),
            Avg(EngineModel.KnockRetard),
            Avg(EngineModel.Backpressure));
    }

    private sealed class FrozenClock : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }
}
