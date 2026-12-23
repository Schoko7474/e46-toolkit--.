using TrackCore.Core.Tuning;
using TrackCore.Core.Vehicles;
using TrackCore.Simulator;

namespace TrackCore.Tuning;

/// <summary>Eine Zeitmessung zwischen zwei Geschwindigkeiten.</summary>
public sealed record SpeedMark(string Id, string Label, double FromKmh, double ToKmh);

/// <summary>Ein Messpunkt: Zeit [s], Geschwindigkeit [km/h], Weg [m] seit dem Anrollen.</summary>
public readonly record struct SpeedSample(double Time, double SpeedKmh, double DistanceM);

/// <summary>Auswertung eines Laufs. Fehlende Zeiten sind null (noch nicht oder gar nicht erreicht).</summary>
public sealed record PerformanceResult(
    double Elapsed,
    double SpeedKmh,
    double DistanceM,
    IReadOnlyDictionary<string, double?> Splits,
    double? QuarterMileSeconds,
    double? QuarterMileKmh)
{
    public double? this[string id] => Splits.TryGetValue(id, out var v) ? v : null;
}

/// <summary>
/// Beschleunigungsmessung wie mit einer GPS-Box: Die Uhr startet mit dem Anrollen, jede Marke wird zwischen
/// zwei Messpunkten interpoliert. Die Klasse kennt nur Zeit und Geschwindigkeit – woher sie kommen, ist egal.
/// </summary>
public sealed class PerformanceTimer
{
    /// <summary>Ab dieser Geschwindigkeit gilt das Fahrzeug als angerollt [km/h].</summary>
    public const double StartKmh = 0.5;

    /// <summary>Ein Fuß Anrollweg (1 ft) – üblich auf der Dragstrip.</summary>
    public const double RolloutM = 0.3048;

    public const double QuarterMileM = 402.336;

    private readonly List<SpeedSample> _samples = [];
    private double _startTime = double.NaN;
    private double _lastTime = double.NaN;
    private double _lastSpeed;

    public static SpeedMark ZeroTo50 { get; } = new("0-50", "0–50 km/h", 0, 50);

    public static SpeedMark ZeroTo100 { get; } = new("0-100", "0–100 km/h", 0, 100);

    public static SpeedMark ZeroTo200 { get; } = new("0-200", "0–200 km/h", 0, 200);

    public static SpeedMark Rolling80To120 { get; } = new("80-120", "80–120 km/h", 80, 120);

    public static SpeedMark Rolling100To200 { get; } = new("100-200", "100–200 km/h", 100, 200);

    public static IReadOnlyList<SpeedMark> Marks { get; } = [ZeroTo50, ZeroTo100, Rolling80To120, Rolling100To200, ZeroTo200];

    /// <summary>Messpunkte ab dem Anrollen (Zeit 0 = Anrollen).</summary>
    public IReadOnlyList<SpeedSample> Samples => _samples;

    /// <summary>Fahrzeug rollt, die Uhr läuft.</summary>
    public bool Started => !double.IsNaN(_startTime);

    /// <summary>Neuer Messpunkt. Zeitstempel müssen steigen; ältere oder gleiche werden übergangen.</summary>
    public void Feed(double timeSeconds, double speedKmh)
    {
        if (double.IsNaN(timeSeconds) || double.IsNaN(speedKmh) || timeSeconds <= _lastTime)
        {
            return;
        }

        var speed = Math.Max(0, speedKmh);
        if (!Started)
        {
            if (speed >= StartKmh)
            {
                // Anrollen zwischen dem letzten Punkt im Stand und diesem Punkt.
                _startTime = double.IsNaN(_lastTime) || _lastSpeed >= speed
                    ? timeSeconds
                    : _lastTime + ((timeSeconds - _lastTime) * Math.Clamp((StartKmh - _lastSpeed) / (speed - _lastSpeed), 0, 1));
                _samples.Add(new SpeedSample(0, StartKmh, 0));
                if (timeSeconds > _startTime)
                {
                    Append(timeSeconds - _startTime, speed);
                }
            }
        }
        else
        {
            Append(timeSeconds - _startTime, speed);
        }

        _lastTime = timeSeconds;
        _lastSpeed = speed;
    }

    public void Reset()
    {
        _samples.Clear();
        _startTime = double.NaN;
        _lastTime = double.NaN;
        _lastSpeed = 0;
    }

    /// <summary>Auswertung der bisherigen Messpunkte.</summary>
    /// <param name="rollout">true: Die Uhr startet erst nach einem Fuß Anrollweg (Dragstrip-Messung).</param>
    public PerformanceResult Evaluate(bool rollout = false) => Evaluate(_samples, rollout);

    public static PerformanceResult Evaluate(IReadOnlyList<SpeedSample> samples, bool rollout = false)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.Count == 0)
        {
            return new PerformanceResult(0, 0, 0, Marks.ToDictionary(m => m.Id, _ => (double?)null), null, null);
        }

        var zero = rollout ? TimeAtDistance(samples, RolloutM) : 0.0;
        var last = samples[^1];
        var splits = Marks.ToDictionary(m => m.Id, m => zero is { } start ? Split(samples, m, start) : null);
        // Mit Rollout beginnt auch die Viertelmeile erst nach dem Anrollweg.
        var quarterDistance = QuarterMileM + (rollout ? RolloutM : 0);
        var quarter = zero is null ? null : TimeAtDistance(samples, quarterDistance);
        return new PerformanceResult(
            Math.Max(0, last.Time - (zero ?? last.Time)),
            last.SpeedKmh,
            last.DistanceM,
            splits,
            quarter - zero,
            quarter is { } t ? SpeedAt(samples, t) : null);
    }

    private void Append(double time, double speed)
    {
        var previous = _samples[^1];
        var distance = previous.DistanceM + ((previous.SpeedKmh + speed) / 2 / 3.6 * (time - previous.Time));
        _samples.Add(new SpeedSample(time, speed, distance));
    }

    private static double? Split(IReadOnlyList<SpeedSample> samples, SpeedMark mark, double zero)
    {
        // Aus dem Stand zählt die Uhr ab dem Start, sonst ab dem letzten Durchgang durch die untere Marke.
        double? from = mark.FromKmh <= 0 ? zero : null;
        for (var i = 1; i < samples.Count; i++)
        {
            var (a, b) = (samples[i - 1], samples[i]);
            if (mark.FromKmh > 0 && a.SpeedKmh < mark.FromKmh && b.SpeedKmh >= mark.FromKmh)
            {
                from = Interpolate(a, b, mark.FromKmh);
            }

            if (from is { } start && a.SpeedKmh < mark.ToKmh && b.SpeedKmh >= mark.ToKmh)
            {
                return Interpolate(a, b, mark.ToKmh) - start;
            }
        }

        return null;
    }

    private static double Interpolate(SpeedSample a, SpeedSample b, double speed) =>
        a.Time + ((b.Time - a.Time) * (speed - a.SpeedKmh) / (b.SpeedKmh - a.SpeedKmh));

    private static double? TimeAtDistance(IReadOnlyList<SpeedSample> samples, double distance)
    {
        for (var i = 1; i < samples.Count; i++)
        {
            var (a, b) = (samples[i - 1], samples[i]);
            if (b.DistanceM >= distance)
            {
                return b.DistanceM > a.DistanceM ? a.Time + ((b.Time - a.Time) * (distance - a.DistanceM) / (b.DistanceM - a.DistanceM)) : b.Time;
            }
        }

        return null;
    }

    private static double SpeedAt(IReadOnlyList<SpeedSample> samples, double time)
    {
        for (var i = 1; i < samples.Count; i++)
        {
            var (a, b) = (samples[i - 1], samples[i]);
            if (b.Time >= time)
            {
                return b.Time > a.Time ? a.SpeedKmh + ((b.SpeedKmh - a.SpeedKmh) * (time - a.Time) / (b.Time - a.Time)) : b.SpeedKmh;
            }
        }

        return samples[^1].SpeedKmh;
    }
}

/// <summary>Ein vorausberechneter Lauf (ohne Echtzeit) mit einem Datenstand.</summary>
public sealed record PerformanceRun(TuneMap Tune, IReadOnlyList<SpeedSample> Samples, IReadOnlyList<string> DtcCodes)
{
    public PerformanceResult Evaluate(bool rollout) => PerformanceTimer.Evaluate(Samples, rollout);
}

/// <summary>Rechnet einen Volllastlauf aus dem Stand auf der ebenen, trockenen Straße – für den Vergleich der Datenstände.</summary>
public static class PerformanceRunner
{
    public static PerformanceRun Run(
        VehicleSpec vehicle,
        TuneMap tune,
        double targetKmh = 200,
        double maxSeconds = 90,
        RaceHardware? hardware = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(tune);
        var engine = new EngineModel(
            new SimulatorOptions { InitialScenario = EngineScenario.Idle, InitialCoolant = 90, Seed = 4646, Vehicle = vehicle },
            new FrozenClock())
        {
            Tune = tune,
            Hardware = hardware ?? RaceHardware.Stock,
        };
        engine.Advance(TimeSpan.FromSeconds(2));
        var timer = new PerformanceTimer();
        var start = engine.Motion();
        timer.Feed(start.Time, start.SpeedKmh);
        engine.Scenario = EngineScenario.Sprint;
        var step = TimeSpan.FromSeconds(0.02);
        for (var t = 0.0; t < maxSeconds; t += step.TotalSeconds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            engine.Advance(step);
            var motion = engine.Motion();
            timer.Feed(motion.Time, motion.SpeedKmh);
            if (motion.SpeedKmh >= targetKmh + 0.5)
            {
                break;
            }
        }

        return new PerformanceRun(tune, timer.Samples, [.. engine.Dtc.Entries.Select(e => Core.Faults.DtcCodec.ToSae(e.Code))]);
    }

    private sealed class FrozenClock : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }
}

/// <summary>Rechnerische Höchstgeschwindigkeit aus der Volllastkurve, den Übersetzungen und dem Fahrwiderstand.</summary>
/// <param name="Kmh">Höchstgeschwindigkeit.</param>
/// <param name="Gear">Gang, in dem sie erreicht wird.</param>
/// <param name="Limited">true: Die elektronische Begrenzung greift.</param>
public sealed record TopSpeed(double Kmh, int Gear, bool Limited)
{
    public static TopSpeed From(VehicleSpec vehicle, DynoResult result)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(result);
        var drive = vehicle.Drivetrain;
        var best = (Kmh: 0.0, Gear: 1);
        for (var gear = 1; gear <= drive.GearRatios.Count; gear++)
        {
            var ratio = drive.GearRatios[gear - 1] * drive.FinalDrive;
            for (var i = 1; i < result.Points.Count; i++)
            {
                var (a, b) = (result.Points[i - 1], result.Points[i]);
                for (var share = 0.0; share <= 1; share += 0.05)
                {
                    var speed = (a.Rpm + ((b.Rpm - a.Rpm) * share)) * 2 * Math.PI / 60 * drive.WheelRadius / ratio;
                    var force = (a.TorqueNm + ((b.TorqueNm - a.TorqueNm) * share)) * ratio * EngineModel.DrivelineEfficiency / drive.WheelRadius;
                    if (force >= EngineModel.RoadResistance(vehicle, speed) && speed * 3.6 > best.Kmh)
                    {
                        best = (speed * 3.6, gear);
                    }
                }
            }
        }

        return drive.SpeedLimiterKmh is { } limit && !result.Hardware.SpeedLimiterRemoved && best.Kmh > limit
            ? new TopSpeed(limit, best.Gear, true)
            : new TopSpeed(best.Kmh, best.Gear, false);
    }
}
