using System.Globalization;
using E46.Core.Faults;
using E46.Core.Tuning;
using E46.Core.Vehicles;
using E46.Simulator;

namespace E46.Tuning;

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
            EngineModel.Soot => "0.0",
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

    /// <summary>Lader-Bezeichnung (für die Erklärtexte).</summary>
    public string ChargerText { get; init; } = "Der VNT-Lader";

    /// <summary>Grenzwerte passend zum Fahrzeug (Lader, Einspritzanlage, Kupplung/Getriebe).</summary>
    public static DamageLimits For(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var engine = vehicle.Engine;
        return vehicle.Engine.Code switch
        {
            "M47TU" => new DamageLimits(),
            "N47" => new DamageLimits
            {
                BoostRelBar = 1.75,
                RailBar = engine.RailDesignBar + 100,
                TorqueNm = vehicle.Drivetrain.ClutchTorqueNm,
                EngineCode = engine.Code,
                RailDesignBar = engine.RailDesignBar,
            },
            _ => new DamageLimits
            {
                BoostRelBar = 2.65,
                RailBar = engine.RailDesignBar + 100,
                TorqueNm = vehicle.Drivetrain.ClutchTorqueNm,
                EngineCode = engine.Code,
                RailDesignBar = engine.RailDesignBar,
                ChargerText = "Die zweistufige Aufladung",
            },
        };
    }

    public IReadOnlyList<DamageLimit> ToList() =>
    [
        new("turbo", BoostRelSignal, "Ladedruck", "bar", BoostRelBar, DamageSeverity.Damage, "Turbolader",
            $"{ChargerText} arbeitet außerhalb des Kennfelds: Die Laderdrehzahl übersteigt die Freigabe – Lagerschaden, Verdichter- oder Turbinenrad kann bersten."),
        new("rail", EngineModel.RailActual, "Raildruck", "bar", RailBar, DamageSeverity.Damage, "Injektoren / Hochdruckpumpe",
            string.Create(CultureInfo.GetCultureInfo("de-DE"), $"Injektoren und Hochdruckpumpe des {EngineCode} sind für ca. {RailDesignBar:0} bar ausgelegt. Darüber drohen undichte Düsen, Nadelverschleiß und Pumpenschaden – Späne zerstören dann die ganze Einspritzanlage.")),
        new("egt", EngineModel.ExhaustTemperature, "Abgastemperatur", "°C", EgtC, DamageSeverity.Damage, "Kolben",
            "Zu viel Kraftstoff für die vorhandene Luft: Die Verbrennung läuft lange nach, Kolbenboden und Ringstege überhitzen und schmelzen an; auch die Turbine wird thermisch überlastet."),
        new("torque", EngineModel.Torque, "Drehmoment", "Nm", TorqueNm, DamageSeverity.Warning, EngineCode == "N57Z" ? "Automatikgetriebe (8HP70)" : "Kupplung / Zweimassenschwungrad",
            EngineCode == "N57Z"
                ? "Das 8HP70 ist für ca. 700 Nm freigegeben. Darüber rutschen die Kupplungen im Getriebe, Wandlerüberbrückung und Lamellen verschleißen schnell."
                : "Serienkupplung und ZMS sind für das Seriendrehmoment ausgelegt. Deutlich mehr führt zu Rutschen und ZMS-Schäden."),
        new("soot", EngineModel.Soot, "Rauchtrübung", "1/m", SootK, DamageSeverity.Warning, "Rauchbegrenzer",
            "Sichtbarer Schwarzrauch: Der Rauchbegrenzer lässt zu wenig Luftüberschuss zu. Folge: Verkokung von AGR und Ansaugtrakt, hohe Abgastemperatur."),
    ];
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
    double Lambda);

/// <summary>Ergebnis einer Prüfstandsmessung.</summary>
public sealed record DynoResult(
    TuneMap Tune,
    IReadOnlyList<DynoPoint> Points,
    IReadOnlyList<DamageEvent> Events,
    IReadOnlyList<string> DtcCodes,
    bool LimpMode)
{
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
    public const double EndRpm = 5000;
    public const double StepRpm = 250;

    public static DynoResult Run(
        TuneMap tune,
        DamageLimits? limits = null,
        IEnumerable<SimFault>? faults = null,
        double holdSeconds = 3.0,
        VehicleSpec? vehicle = null)
    {
        ArgumentNullException.ThrowIfNull(tune);
        vehicle ??= VehicleCatalog.Default;
        var engine = new EngineModel(
            new SimulatorOptions { InitialScenario = EngineScenario.Idle, InitialCoolant = 88, Seed = 4646, Vehicle = vehicle },
            new FrozenClock())
        {
            Tune = tune,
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

        // Gemessen wird bis 5000 1/min oder bis zur Abregeldrehzahl des Datenstands (Serie: 4750 1/min).
        var lastRpm = Math.Min(EndRpm, tune.RevLimitRpm);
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
        return new DynoResult(tune, points, monitor.Events, codes, engine.LimpMode);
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
            Avg(EngineModel.Lambda));
    }

    private sealed class FrozenClock : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }
}
