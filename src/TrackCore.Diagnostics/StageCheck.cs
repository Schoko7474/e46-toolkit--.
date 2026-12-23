using System.Globalization;
using TrackCore.Core.Faults;
using TrackCore.Core.Vehicles;

namespace TrackCore.Diagnostics;

/// <summary>Was der Stage-Check überwacht.</summary>
public enum StageTopic
{
    Boost,
    Rail,
    AirMass,
    Coolant,
    LimpMode,
    Faults,
}

public enum StageSeverity
{
    /// <summary>Beobachtung ohne Einfluss auf das Urteil.</summary>
    Hint,

    /// <summary>Abweichung: Die Stage läuft nicht sauber.</summary>
    Deviation,

    /// <summary>Sofort vom Gas.</summary>
    Stop,
}

/// <summary>Ein Vorkommnis während der Testfahrt. Mehrere Takte derselben Abweichung sind ein Eintrag.</summary>
/// <param name="Seconds">Beginn, gerechnet ab dem Start der Testfahrt.</param>
/// <param name="Peak">Größte Abweichung (Einheit des Messwerts, Vorzeichen Ist minus Soll) bzw. Höchstwert.</param>
public sealed record StageEvent(double Seconds, double Duration, StageTopic Topic, StageSeverity Severity, string Text, double Peak, double Rpm);

/// <summary>Zustand einer überwachten Größe.</summary>
public enum StageState
{
    /// <summary>Soll- oder Istwert fehlt am Fahrzeug: keine Aussage möglich.</summary>
    NotAvailable,

    /// <summary>Noch nicht lange genug unter Volllast gemessen.</summary>
    TooLittleData,

    /// <summary>Das Steuergerät hat die Leistung zurückgenommen: Die Stage selbst wurde nicht gemessen.</summary>
    Limited,

    Ok,

    Deviation,
}

/// <summary>Auswertung einer Größe über die ganze Testfahrt.</summary>
/// <param name="JudgedSeconds">Zeit unter Volllast, in der Soll und Ist verglichen wurden.</param>
/// <param name="MeanDeviation">Mittlere Abweichung Ist minus Soll in dieser Zeit.</param>
/// <param name="WorstDeviation">Größter Fehlbetrag (negativ) oder größter Überschuss.</param>
public sealed record StageChannelResult(StageTopic Topic, StageState State, double JudgedSeconds, double MeanDeviation, double WorstDeviation, double PeakSet, double PeakActual);

public enum StageVerdict
{
    /// <summary>Zu wenig Volllast oder fehlende Messwerte: ausdrücklich kein „in Ordnung“.</summary>
    NotAssessable,

    Clean,

    Deviation,

    LimpMode,
}

/// <summary>Gesamtergebnis der Testfahrt.</summary>
public sealed record StageResult(
    StageVerdict Verdict,
    string Headline,
    string Detail,
    IReadOnlyList<StageChannelResult> Channels,
    IReadOnlyList<StageEvent> Events,
    double DurationSeconds,
    double FullLoadSeconds,
    int Pulls,
    double MaxCoolant,
    int Samples,
    int Gaps);

/// <summary>Grenzen der Bewertung. Es sind bewusst weite Faustwerte: Kurze Regelschwingungen sind normal.</summary>
public sealed record StageLimits
{
    public double FullLoadPedal { get; init; } = 70;

    /// <summary>Ab diesem Anteil der Höchstdrehzahl kann ein Turbomotor seinen Ladedruck liefern.</summary>
    public double FullLoadRpmShare { get; init; } = 0.35;

    /// <summary>So lange darf der Lader nach dem Gasgeben aufbauen.</summary>
    public double SpoolSeconds { get; init; } = 1.5;

    /// <summary>So lange gilt ein noch steigender Ladedruck danach als Aufbau und nicht als Abweichung.</summary>
    public double BuildSeconds { get; init; } = 3;

    public double BoostHpa { get; init; } = 150;

    public double BoostShare { get; init; } = 0.08;

    public double OverBoostHpa { get; init; } = 200;

    public double BoostSeconds { get; init; } = 1.0;

    public double OverBoostSeconds { get; init; } = 0.5;

    /// <summary>Diesel mit Common Rail (bis 1600 bar und mehr). Benziner siehe <see cref="For"/>.</summary>
    public double RailBar { get; init; } = 100;

    public double RailShare { get; init; } = 0.08;

    public double RailSeconds { get; init; } = 0.5;

    public double AirShare { get; init; } = 0.15;

    public double AirSeconds { get; init; } = 1.5;

    public double CoolantWarm { get; init; } = 70;

    public double CoolantHigh { get; init; } = 105;

    public double CoolantStop { get; init; } = 110;

    /// <summary>So viel Volllast mit Soll und Ist braucht ein Urteil.</summary>
    public double MinimumJudgedSeconds { get; init; } = 4;

    /// <summary>Grenzen für diesen Motor: Benzin-Direkteinspritzer arbeiten nur mit 50 bis 200 bar.</summary>
    public static StageLimits For(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return vehicle.Engine.IsPetrol ? new StageLimits { RailBar = 25 } : new StageLimits();
    }
}

/// <summary>
/// Stage-Check: vergleicht während einer Testfahrt Soll- und Istwerte und urteilt am Ende. Bewertet wird nur unter
/// Volllast bei warmem Motor. Fehlende Messwerte zählen nie als „in Ordnung“.
/// </summary>
public sealed class StageCheck
{
    /// <summary>Messwerte der Testfahrt (soweit das Fahrzeug sie liefert), in der Reihenfolge der Spalten im Log.</summary>
    public static IReadOnlyList<string> MeasurementIds { get; } =
    [
        "rpm", "pedal", "boost_set", "boost_act", "rail_set", "rail_act", "maf_set", "maf_act", "injq", "coolant", "iat", "patm", "speed_dde",
    ];

    private const double MaxGapSeconds = 1.5;
    private const double StandardAtmosphere = 1013;
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly VehicleSpec _vehicle;
    private readonly StageLimits _limits;
    private readonly List<StageEvent> _events = [];
    private readonly HashSet<string> _faults = new(StringComparer.Ordinal);
    private readonly Channel _boost = new(StageTopic.Boost);
    private readonly Channel _rail = new(StageTopic.Rail);
    private readonly Channel _air = new(StageTopic.AirMass);
    private readonly Watch _boostLow;
    private readonly Watch _boostHigh;
    private readonly Watch _railLow;
    private readonly Watch _airLow;
    private readonly Watch _hot;
    private readonly Watch _overheated;
    private readonly Watch _limp;
    private readonly Queue<(double Time, double Actual)> _boostHistory = new();
    private double? _boostSteadySince;
    private bool _boostSettled;
    private double? _start;
    private double _last;
    private double _loadSince;
    private bool _underLoad;
    private bool _pullCounted;
    private double _fullLoad;
    private double _maxCoolant = double.NaN;
    private int _pulls;
    private int _samples;
    private int _gaps;
    private int _engineSamples;
    private bool _coldLoadNoted;

    public StageCheck(VehicleSpec vehicle, StageLimits? limits = null)
    {
        _vehicle = vehicle ?? throw new ArgumentNullException(nameof(vehicle));
        _limits = limits ?? StageLimits.For(vehicle);
        _boostLow = new Watch(this, StageTopic.Boost, StageSeverity.Deviation, _limits.BoostSeconds);
        _boostHigh = new Watch(this, StageTopic.Boost, StageSeverity.Deviation, _limits.OverBoostSeconds);
        _railLow = new Watch(this, StageTopic.Rail, StageSeverity.Deviation, _limits.RailSeconds);
        _airLow = new Watch(this, StageTopic.AirMass, StageSeverity.Hint, _limits.AirSeconds);
        _hot = new Watch(this, StageTopic.Coolant, StageSeverity.Hint, 1);
        _overheated = new Watch(this, StageTopic.Coolant, StageSeverity.Stop, 1);
        _limp = new Watch(this, StageTopic.LimpMode, StageSeverity.Deviation, 2);
    }

    /// <summary>Vorkommnisse bisher, das älteste zuerst.</summary>
    public IReadOnlyList<StageEvent> Events => _events;

    /// <summary>Volllast mit warmem Motor im letzten Takt.</summary>
    public bool UnderLoad => _underLoad;

    public double FullLoadSeconds => _fullLoad;

    public int Pulls => _pulls;

    /// <summary>Genug Volllast für ein Urteil über Lade- und Raildruck?</summary>
    public bool HasEnoughData => Main().All(c => c.State(_limits, _fullLoad) != StageState.TooLittleData) && Main().Any(c => c.State(_limits, _fullLoad) == StageState.Ok);

    /// <summary>Läuft gerade eine Abweichung in diesem Bereich?</summary>
    public bool IsActive(StageTopic topic) => new[] { _boostLow, _boostHigh, _railLow, _airLow, _hot, _overheated, _limp }.Any(w => w.Topic == topic && w.IsActive);

    /// <summary>Während der Fahrt gemeldete Fehlereinträge (<see cref="ReportFaults"/>).</summary>
    public IReadOnlyCollection<string> NewFaultsSoFar => _faults;

    /// <summary>
    /// Nimmt neue Fehlereinträge auf, sobald sie gelesen sind. Jeder Eintrag zählt einmal, egal wie oft er gemeldet wird.
    /// </summary>
    /// <returns>true, wenn etwas dazugekommen ist.</returns>
    public bool ReportFaults(IReadOnlyList<string> newFaults)
    {
        ArgumentNullException.ThrowIfNull(newFaults);
        var fresh = newFaults.Where(_faults.Add).ToList();
        if (fresh.Count > 0)
        {
            _events.Add(new StageEvent(_last, 0, StageTopic.Faults, StageSeverity.Deviation, $"Neu im Fehlerspeicher: {string.Join(", ", fresh)}", fresh.Count, 0));
        }

        return fresh.Count > 0;
    }

    /// <summary>Liegt der Istwert so nah am Sollwert, dass er nicht als Abweichung zählt?</summary>
    public bool IsOnTarget(StageTopic topic, double set, double actual) => topic switch
    {
        StageTopic.Boost => actual >= set - BoostTolerance(set) && actual <= set + _limits.OverBoostHpa,
        StageTopic.Rail => actual >= set - RailTolerance(set),
        StageTopic.AirMass => set > 0 && actual >= (1 - _limits.AirShare) * set,
        _ => false,
    };

    /// <summary>Welche Messwerte das Fahrzeug überhaupt liefert. Fehlt Soll oder Ist, ist die Größe nicht prüfbar.</summary>
    public void SetAvailable(IReadOnlySet<string> measurementIds)
    {
        ArgumentNullException.ThrowIfNull(measurementIds);
        _boost.IsAvailable = measurementIds.Contains("boost_set") && measurementIds.Contains("boost_act");
        _rail.IsAvailable = measurementIds.Contains("rail_set") && measurementIds.Contains("rail_act");
        _air.IsAvailable = measurementIds.Contains("maf_set") && measurementIds.Contains("maf_act");
    }

    /// <summary>Wertet einen Abfragezyklus aus. Zyklen ohne Drehzahl oder Fahrpedal unterbrechen die Bewertung.</summary>
    public void Feed(LiveSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        var values = sample.Values;
        _start ??= sample.Seconds;
        var time = sample.Seconds - _start.Value;
        var dt = _samples == 0 ? 0 : time - _last;
        _samples++;
        _last = time;
        if (dt > MaxGapSeconds)
        {
            // In der Lücke kann alles passiert sein: Laufende Beobachtungen beginnen von vorn.
            _gaps++;
            Interrupt();
            dt = 0;
        }

        if (values.TryGetValue("coolant", out var coolant))
        {
            _maxCoolant = double.IsNaN(_maxCoolant) ? coolant : Math.Max(_maxCoolant, coolant);
            var rpmNow = values.GetValueOrDefault("rpm");
            _hot.Update(coolant >= _limits.CoolantHigh && coolant < _limits.CoolantStop, time, dt, coolant, rpmNow, p => $"Kühlmittel {F(p, "0")} °C, Motor abkühlen lassen");
            _overheated.Update(coolant >= _limits.CoolantStop, time, dt, coolant, rpmNow, p => $"Kühlmittel {F(p, "0")} °C, sofort vom Gas");
        }

        if (!values.TryGetValue("rpm", out var rpm) || !values.TryGetValue("pedal", out var pedal))
        {
            Interrupt();
            return;
        }

        _engineSamples++;
        var load = pedal >= _limits.FullLoadPedal && rpm >= _limits.FullLoadRpmShare * _vehicle.Engine.MaxRpm;
        if (load && values.ContainsKey("coolant") && coolant < _limits.CoolantWarm)
        {
            if (!_coldLoadNoted)
            {
                _coldLoadNoted = true;
                _events.Add(new StageEvent(time, 0, StageTopic.Coolant, StageSeverity.Hint, $"Volllast bei {F(coolant, "0")} °C Kühlmittel wird nicht bewertet. Motor erst warm fahren", coolant, rpm));
            }

            load = false;
        }

        if (!load)
        {
            Interrupt();
            return;
        }

        if (!_underLoad)
        {
            (_underLoad, _loadSince, _pullCounted) = (true, time, false);
            dt = 0;
        }

        _fullLoad += dt;
        var held = time - _loadSince;
        if (held >= 2 && !_pullCounted)
        {
            _pullCounted = true;
            _pulls++;
        }

        CheckBoost(values, time, dt, held, rpm, pedal);
        CheckRail(values, time, dt, held, rpm);
        CheckAir(values, time, dt, held, rpm);
    }

    /// <summary>Beendet die Testfahrt und urteilt.</summary>
    /// <param name="newFaults">Fehlercodes, die während der Fahrt dazugekommen sind (null: nicht gelesen).</param>
    public StageResult Finish(IReadOnlyList<string>? newFaults = null)
    {
        Interrupt();
        ReportFaults(newFaults ?? []);

        var limp = _events.Any(e => e.Topic == StageTopic.LimpMode);
        var channels = new List<StageChannelResult>();
        foreach (var channel in Expected())
        {
            var state = _events.Any(e => e.Topic == channel.Topic && e.Severity != StageSeverity.Hint) ? StageState.Deviation : channel.State(_limits, _fullLoad);
            channels.Add(channel.Result(limp && (state is StageState.Ok or StageState.TooLittleData) ? StageState.Limited : state));
        }

        var bad = _events.Where(e => e.Severity != StageSeverity.Hint).Select(e => e.Topic).Distinct().Where(t => t != StageTopic.LimpMode).ToList();
        var main = channels.Where(c => c.Topic is StageTopic.Boost or StageTopic.Rail).ToList();
        var (verdict, headline, detail) = Judge(bad, limp, main);
        return new StageResult(verdict, headline, detail, channels, [.. _events.OrderBy(e => e.Seconds)], _last, _fullLoad, _pulls, _maxCoolant, _samples, _gaps);
    }

    /// <summary>
    /// Fehlercodes, die während der Fahrt dazugekommen oder wieder aufgetreten sind. null: Der Fehlerspeicher ließ
    /// sich vorher oder nachher nicht lesen, ein Vergleich ist nicht möglich.
    /// </summary>
    public static IReadOnlyList<string>? NewFaults(FaultReadResult? before, FaultReadResult? after)
    {
        if (before is not { Ok: true } || after is not { Ok: true })
        {
            return null;
        }

        return [.. after.Entries
            .Where(a => !before.Entries.Any(b => b.Code == a.Code && (b.State == a.State || a.State != DtcState.Present)))
            .Select(a => a.HasKnowledge ? $"{a.Code} ({a.Title})" : a.Code)];
    }

    /// <summary>Geregelte Größen, die es an diesem Motor gibt: Ein Sauger hat keinen Ladedruck, Pumpe-Düse keinen Raildruck.</summary>
    public static IReadOnlyList<StageTopic> TopicsFor(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var topics = new List<StageTopic>();
        if (vehicle.Engine.Turbocharged)
        {
            topics.Add(StageTopic.Boost);
        }

        if (vehicle.Engine.Injection is InjectionSystem.CommonRail or InjectionSystem.GasolineDirect)
        {
            topics.Add(StageTopic.Rail);
        }

        topics.Add(StageTopic.AirMass);
        return topics;
    }

    /// <summary>Bezeichnung für Anzeige und Bericht.</summary>
    public static string Name(StageTopic topic) => topic switch
    {
        StageTopic.Boost => "Ladedruck",
        StageTopic.Rail => "Raildruck",
        StageTopic.AirMass => "Luftmasse",
        StageTopic.Coolant => "Kühlmittel",
        StageTopic.LimpMode => "Leistungsrücknahme",
        _ => "Fehlerspeicher",
    };

    public static string Unit(StageTopic topic) => topic switch
    {
        StageTopic.Boost => "hPa",
        StageTopic.Rail => "bar",
        StageTopic.AirMass => "mg/Hub",
        _ => "°C",
    };

    private (StageVerdict Verdict, string Headline, string Detail) Judge(List<StageTopic> bad, bool limp, List<StageChannelResult> main)
    {
        if (limp)
        {
            return (StageVerdict.LimpMode,
                bad.Count == 0 ? "Notlauf oder Leistungsbegrenzung erkannt" : $"Notlauf oder Leistungsbegrenzung erkannt. {Problems(bad)}",
                "Das Motorsteuergerät hat unter Vollgas den Ladedruck-Sollwert stark zurückgenommen. Fehlerspeicher auslesen und Ursache beheben, bevor du weiter testest.");
        }

        if (bad.Count > 0)
        {
            return (StageVerdict.Deviation, Problems(bad), "Nicht weiter unter Volllast fahren, bis die Ursache gefunden ist. Die Einträge unten zeigen Zeitpunkt, Drehzahl und Größe der Abweichung.");
        }

        if (_samples > 0 && _engineSamples == 0)
        {
            return (StageVerdict.NotAssessable, "Keine Messwerte vom Motorsteuergerät", "Drehzahl und Fahrpedal kamen in keiner Abfrage an. Zündung und Verbindung prüfen und unter „Live-Daten“ nachsehen, welche Werte ankommen.");
        }

        var missing = main.Where(c => c.State == StageState.NotAvailable).Select(c => c.Topic).ToList();
        if (missing.Count == main.Count)
        {
            return (StageVerdict.NotAssessable, "Kein Urteil möglich", $"Dieses Fahrzeug liefert keine Soll- und Istwerte für {(main.Count == 0 ? "Ladedruck oder Raildruck" : Names(missing))}.");
        }

        if (main.Any(c => c.State == StageState.TooLittleData))
        {
            return (StageVerdict.NotAssessable, "Zu wenig Volllast für ein Urteil",
                $"Nötig sind mindestens {F(_limits.MinimumJudgedSeconds, "0")} Sekunden Vollgas mit aufgebautem Ladedruck bei warmem Motor, am besten im 3. oder 4. Gang ab {F(Math.Ceiling(_limits.FullLoadRpmShare * _vehicle.Engine.MaxRpm / 100) * 100, "0")} 1/min.");
        }

        var good = main.Where(c => c.State == StageState.Ok).Select(c => c.Topic).ToList();
        return missing.Count > 0
            ? (StageVerdict.NotAssessable, $"{Names(good)} in Ordnung, {Names(missing)} nicht prüfbar", $"Für {Names(missing)} liefert das Fahrzeug nicht beide Werte (Soll und Ist).")
            : (StageVerdict.Clean, "Stage läuft sauber", $"{Names(good)} {(good.Count == 1 ? "folgt" : "folgen")} unter Volllast dem Sollwert.{(_events.Count > 0 ? " Die Hinweise unten trotzdem ansehen." : string.Empty)}");
    }

    /// <summary>„Abweichung bei Ladedruck erkannt“, dazu Überhitzung und neue Fehlereinträge.</summary>
    private static string Problems(List<StageTopic> bad)
    {
        var parts = new List<string>();
        var channels = bad.Where(t => t is StageTopic.Boost or StageTopic.Rail).ToList();
        if (channels.Count > 0)
        {
            parts.Add($"Abweichung bei {Names(channels)} erkannt");
        }

        if (bad.Contains(StageTopic.Coolant))
        {
            parts.Add("Motor zu heiß");
        }

        if (bad.Contains(StageTopic.Faults))
        {
            parts.Add("Neuer Fehlereintrag während der Testfahrt");
        }

        return string.Join(". ", parts);
    }

    private static string Names(IEnumerable<StageTopic> topics)
    {
        var names = topics.Select(Name).ToList();
        return names.Count < 2 ? string.Concat(names) : $"{string.Join(", ", names[..^1])} und {names[^1]}";
    }

    private IEnumerable<Channel> Expected() => new[] { _boost, _rail, _air }.Where(c => TopicsFor(_vehicle).Contains(c.Topic));

    private IEnumerable<Channel> Main() => Expected().Where(c => c.Topic != StageTopic.AirMass);

    private void CheckBoost(IReadOnlyDictionary<string, double> values, double time, double dt, double held, double rpm, double pedal)
    {
        if (!_vehicle.Engine.Turbocharged || !values.TryGetValue("boost_set", out var set))
        {
            _boostLow.Stop();
            _boostHigh.Stop();
            _limp.Stop();
            return;
        }

        // Notlauf: Vollgas, aber das Steuergerät fordert viel weniger Ladedruck an als schon die Serie.
        var ambient = values.TryGetValue("patm", out var p) ? p : StandardAtmosphere;
        var stock = _vehicle.StockTune.BoostTarget.At(rpm) - ambient;
        _limp.Update(pedal >= 90 && stock > 300 && set - ambient < 0.55 * stock && rpm < 0.85 * _vehicle.Engine.MaxRpm, time, dt, set, rpm,
            v => $"Vollgas, aber höchstens {F(v, "0")} hPa Ladedruck angefordert (Serie rund {F(stock + ambient, "0")} hPa)");

        if (!values.TryGetValue("boost_act", out var actual))
        {
            _boostLow.Stop();
            _boostHigh.Stop();
            return;
        }

        _boostHistory.Enqueue((time, actual));
        while (_boostHistory.Count > 1 && time - _boostHistory.Peek().Time > 1)
        {
            _boostHistory.Dequeue();
        }

        var steady = _boost.IsSteady(time, set, 200) && held >= _limits.SpoolSeconds;

        // Nach dem Gasgeben und nach dem Schalten baut der Lader den Druck erst auf. Das gilt nur für begrenzte Zeit:
        // Danach zählt eine Abweichung auch dann, wenn der Druck schwankt.
        _boostSteadySince = steady ? _boostSteadySince ?? time : null;
        var building = time - _boostSteadySince < _limits.BuildSeconds && actual - _boostHistory.Min(h => h.Actual) > 60;
        if (!steady)
        {
            _boostSettled = false;
            _boostLow.Stop();
            _boostHigh.Stop();
            return;
        }

        // In die Auswertung geht der Druck ein, sobald er den Sollwert einmal erreicht hat oder die Aufbauzeit vorbei ist.
        var limit = BoostTolerance(set);
        _boostSettled |= Math.Abs(actual - set) <= limit || time - _boostSteadySince >= _limits.BuildSeconds;
        if (_boostSettled)
        {
            _boost.Add(set, actual, dt);
        }

        _boostLow.Update(actual < set - limit && !building, time, dt, actual - set, rpm, d => $"Ladedruck wird nicht gehalten: {F(-d, "0")} hPa unter Soll", lowest: true);
        _boostHigh.Update(actual > set + _limits.OverBoostHpa, time, dt, actual - set, rpm, d => $"Überladung: {F(d, "0")} hPa über Soll");
    }

    private void CheckRail(IReadOnlyDictionary<string, double> values, double time, double dt, double held, double rpm)
    {
        if (!values.TryGetValue("rail_set", out var set) || !values.TryGetValue("rail_act", out var actual) || held < 0.5)
        {
            _railLow.Stop();
            return;
        }

        if (_rail.IsSteady(time, set, 0.15 * set))
        {
            _rail.Add(set, actual, dt);
        }

        var limit = RailTolerance(set);
        _railLow.Update(actual < set - limit, time, dt, actual - set, rpm, d => $"Raildruck bricht ein: {F(-d, "0")} bar unter Soll", lowest: true);
    }

    private void CheckAir(IReadOnlyDictionary<string, double> values, double time, double dt, double held, double rpm)
    {
        if (!values.TryGetValue("maf_set", out var set) || !values.TryGetValue("maf_act", out var actual) || held < _limits.SpoolSeconds || set <= 0)
        {
            _airLow.Stop();
            return;
        }

        if (_air.IsSteady(time, set, 0.15 * set))
        {
            _air.Add(set, actual, dt);
        }

        _airLow.Update(actual < (1 - _limits.AirShare) * set, time, dt, actual - set, rpm, d => $"Luftmasse {F(-d, "0")} mg/Hub unter Soll. Luftmassenmesser und Ladeluftstrecke ansehen", lowest: true);
    }

    /// <summary>Volllast zu Ende oder Messung unterbrochen.</summary>
    private void Interrupt()
    {
        _underLoad = false;
        _boostHistory.Clear();
        _boostSteadySince = null;
        _boostSettled = false;
        _boostLow.Stop();
        _boostHigh.Stop();
        _railLow.Stop();
        _airLow.Stop();
        _limp.Stop();
    }

    private double BoostTolerance(double set) => Math.Max(_limits.BoostHpa, _limits.BoostShare * set);

    private double RailTolerance(double set) => Math.Max(_limits.RailBar, _limits.RailShare * set);

    private static string F(double value, string format) => value.ToString(format, German);

    /// <summary>Sammelt Soll und Ist einer Größe unter Volllast.</summary>
    private sealed class Channel(StageTopic topic)
    {
        private double _seconds;
        private double _sum;
        private double _worst;
        private double _peakSet;
        private double _peakActual;
        private bool _seen;
        private readonly Queue<(double Time, double Set)> _setpoints = new();

        public StageTopic Topic { get; } = topic;

        /// <summary>
        /// Stand der Sollwert in der letzten Sekunde annähernd still? Beim Schalten springt er, dann sagt der Vergleich
        /// nichts über die Regelung aus.
        /// </summary>
        public bool IsSteady(double time, double set, double tolerance)
        {
            _setpoints.Enqueue((time, set));
            while (time - _setpoints.Peek().Time > 1)
            {
                _setpoints.Dequeue();
            }

            return _setpoints.All(s => Math.Abs(s.Set - set) < tolerance);
        }

        public void Add(double set, double actual, double dt)
        {
            var deviation = actual - set;
            _seen = true;
            _seconds += dt;
            _sum += deviation * dt;
            _worst = Math.Abs(deviation) > Math.Abs(_worst) ? deviation : _worst;
            _peakSet = Math.Max(_peakSet, set);
            _peakActual = Math.Max(_peakActual, actual);
        }

        public bool IsAvailable { get; set; } = true;

        /// <summary>Kam trotz genug Volllast nie ein Wertepaar an, ist die Größe an diesem Fahrzeug nicht prüfbar.</summary>
        public StageState State(StageLimits limits, double fullLoad) => !_seen && (!IsAvailable || fullLoad >= limits.MinimumJudgedSeconds)
            ? StageState.NotAvailable
            : _seconds < limits.MinimumJudgedSeconds ? StageState.TooLittleData : StageState.Ok;

        public StageChannelResult Result(StageState state) => new(Topic, state, _seconds, _seconds > 0 ? _sum / _seconds : 0, _worst, _peakSet, _peakActual);
    }

    /// <summary>
    /// Meldet eine Bedingung erst, wenn sie lange genug und über mindestens drei Messungen anhält, und fasst sie bis
    /// zu ihrem Ende zu einem Vorkommnis zusammen.
    /// </summary>
    private sealed class Watch(StageCheck owner, StageTopic topic, StageSeverity severity, double seconds)
    {
        private double _held;
        private int _count;
        private double _since;
        private double _peak;
        private double _rpm;
        private int _index = -1;

        public StageTopic Topic { get; } = topic;

        public bool IsActive => _index >= 0;

        public void Update(bool condition, double time, double dt, double value, double rpm, Func<double, string> text, bool lowest = false)
        {
            if (!condition)
            {
                Stop();
                return;
            }

            if (_count++ == 0)
            {
                (_since, _peak, _rpm, _held) = (time, value, rpm, 0);
            }
            else
            {
                _held += dt;
                if (lowest ? value < _peak : value > _peak)
                {
                    (_peak, _rpm) = (value, rpm);
                }
            }

            if (_held < seconds || _count < 3)
            {
                return;
            }

            var entry = new StageEvent(_since, time - _since, Topic, severity, text(_peak), _peak, _rpm);
            if (_index < 0)
            {
                _index = owner._events.Count;
                owner._events.Add(entry);
            }
            else
            {
                owner._events[_index] = entry;
            }
        }

        public void Stop()
        {
            _count = 0;
            _held = 0;
            _index = -1;
        }
    }
}
