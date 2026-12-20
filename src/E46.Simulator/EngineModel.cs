namespace E46.Simulator;

/// <summary>Was der virtuelle Motor gerade tut.</summary>
public enum EngineScenario
{
    /// <summary>Zündung an, Motor aus (z. B. Vorbereitung zum Flashen).</summary>
    IgnitionOn,

    /// <summary>Leerlauf.</summary>
    Idle,

    /// <summary>Gasstöße im Stand (ohne Last).</summary>
    FreeRev,

    /// <summary>Prüfstand: wiederholter Volllastzug 1300 → 4400 1/min, danach Schub.</summary>
    DynoPull,

    /// <summary>Fahrpedal von Hand (Schieberegler), ohne Last.</summary>
    Manual,
}

/// <summary>
/// Vereinfachtes, aber plausibles Modell eines M47TU (150 PS) mit Turbolader, Common-Rail,
/// Rauchbegrenzung, Schubabschaltung und Warmlauf. Kein Ersatz für echte Messwerte –
/// nur dafür da, dass Diagramme, Grenzwerte und Abläufe realistisch getestet werden können.
/// </summary>
public sealed class EngineModel
{
    public const string Rpm = "rpm";
    public const string InjectionQuantity = "injq";
    public const string Pedal = "pedal";
    public const string Coolant = "coolant";
    public const string IntakeAir = "iat";
    public const string FuelTemperature = "fuel_temp";
    public const string BatteryVoltage = "ubatt";
    public const string BoostSetpoint = "boost_set";
    public const string BoostActual = "boost_act";
    public const string AirMassSetpoint = "maf_set";
    public const string AirMassActual = "maf_act";
    public const string AtmosphericPressure = "patm";
    public const string RailSetpoint = "rail_set";
    public const string RailActual = "rail_act";
    public const string Speed = "speed";
    public const string OutsideTemperature = "outside_temp";
    public const string FuelLevel = "fuel_level";

    private const double StepSeconds = 0.02;
    private const double MaxCatchUpSeconds = 10;
    private const double FreeRevPeriod = 8;
    private const double DynoPeriod = 22;

    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly Random _noise;
    private readonly double _ambient;
    private readonly double _patm;
    private long _lastTimestamp;
    private EngineScenario _scenario;
    private double _manualPedal;
    private double _scenarioTime;
    private double _ignitionTime;

    private double _rpm;
    private double _pedal;
    private double _injq;
    private double _boostSet;
    private double _boostAct;
    private double _mafSet;
    private double _mafAct;
    private double _railSet;
    private double _railAct;
    private double _coolant;
    private double _iat;
    private double _fuelTemp;
    private double _speed;
    private double _fuelLevel = 42;

    public EngineModel(SimulatorOptions options, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _time = time ?? TimeProvider.System;
        _noise = new Random(options.Seed);
        _ambient = options.AmbientTemperature;
        _patm = options.AtmosphericPressure;
        _coolant = options.InitialCoolant ?? _ambient;
        _iat = _ambient + 3;
        _fuelTemp = _ambient;
        _boostSet = _patm;
        _boostAct = _patm;
        _scenario = options.InitialScenario;
        if (_scenario != EngineScenario.IgnitionOn)
        {
            // Motor läuft bereits im Leerlauf.
            _rpm = 800;
            _injq = 5.5;
            _mafAct = _mafSet = 350;
            _railAct = _railSet = 300;
        }

        _lastTimestamp = _time.GetTimestamp();
    }

    public static IReadOnlyList<string> Signals { get; } =
    [
        Rpm, InjectionQuantity, Pedal, Coolant, IntakeAir, FuelTemperature, BatteryVoltage, BoostSetpoint,
        BoostActual, AirMassSetpoint, AirMassActual, AtmosphericPressure, RailSetpoint, RailActual, Speed,
        OutsideTemperature, FuelLevel,
    ];

    public EngineScenario Scenario
    {
        get
        {
            lock (_gate)
            {
                return _scenario;
            }
        }

        set
        {
            lock (_gate)
            {
                CatchUp();
                if (_scenario != value)
                {
                    _scenario = value;
                    _scenarioTime = 0;
                }
            }
        }
    }

    /// <summary>Fahrpedal 0–100 % im Szenario <see cref="EngineScenario.Manual"/>.</summary>
    public double ManualPedal
    {
        get
        {
            lock (_gate)
            {
                return _manualPedal;
            }
        }

        set
        {
            lock (_gate)
            {
                CatchUp();
                _manualPedal = Math.Clamp(value, 0, 100);
            }
        }
    }

    public bool IsRunning => Scenario != EngineScenario.IgnitionOn;

    /// <summary>Alle Signale zum aktuellen Zeitpunkt (inkl. Messrauschen).</summary>
    public IReadOnlyDictionary<string, double> Snapshot()
    {
        lock (_gate)
        {
            CatchUp();
            return BuildSnapshot();
        }
    }

    public double Get(string signal) =>
        Snapshot().TryGetValue(signal, out var value)
            ? value
            : throw new KeyNotFoundException($"Unbekanntes Simulator-Signal '{signal}'.");

    /// <summary>Simulationszeit gezielt vorspulen (für Tests, unabhängig von der Uhr).</summary>
    public void Advance(TimeSpan duration)
    {
        lock (_gate)
        {
            CatchUp();
            Integrate(duration.TotalSeconds);
        }
    }

    private void CatchUp()
    {
        var now = _time.GetTimestamp();
        var elapsed = _time.GetElapsedTime(_lastTimestamp, now).TotalSeconds;
        _lastTimestamp = now;
        Integrate(Math.Min(elapsed, MaxCatchUpSeconds));
    }

    private void Integrate(double seconds)
    {
        while (seconds > 1e-9)
        {
            var dt = Math.Min(StepSeconds, seconds);
            Step(dt);
            seconds -= dt;
        }
    }

    private void Step(double dt)
    {
        _scenarioTime += dt;
        var running = _scenario != EngineScenario.IgnitionOn;
        _ignitionTime = running ? 0 : _ignitionTime + dt;

        // 1. Fahrpedal
        var dyno = _scenario == EngineScenario.DynoPull;
        var dynoPhase = _scenarioTime % DynoPeriod;
        var pedalTarget = _scenario switch
        {
            EngineScenario.FreeRev => FreeRevPedal(_scenarioTime % FreeRevPeriod),
            EngineScenario.DynoPull => dynoPhase switch
            {
                < 4 => 18,
                < 14 => 100,
                < 17 => 0,
                _ => 18,
            },
            EngineScenario.Manual => _manualPedal,
            _ => 0,
        };
        _pedal += (pedalTarget - _pedal) * Lag(dt, 0.05);

        // 2. Drehzahl
        if (!running)
        {
            _rpm = Math.Max(0, _rpm - (2500 * dt));
        }
        else if (dyno)
        {
            if (_rpm < 1250)
            {
                _rpm += (1300 - _rpm) * Lag(dt, 0.6);
            }
            else if (dynoPhase is >= 4 and < 14)
            {
                _rpm = Math.Min(4400, _rpm + (310 * dt * Math.Clamp(_injq / 40, 0.3, 1.2)));
            }
            else if (dynoPhase is >= 14 and < 17)
            {
                _rpm = Math.Max(1300, _rpm - (420 * dt));
            }
            else
            {
                _rpm += (1300 - _rpm) * Lag(dt, 1.0);
            }
        }
        else
        {
            var target = 800 + (_pedal / 100 * 3800);
            _rpm += (target - _rpm) * Lag(dt, target > _rpm ? 0.35 : 0.8);
        }

        _rpm = Math.Min(_rpm, 4700);

        // 3. Einspritzmenge (mit Schubabschaltung, Rauch- und Drehmomentbegrenzung)
        double injTarget;
        if (!running || (_pedal < 1 && _rpm > 1050))
        {
            injTarget = 0;
        }
        else
        {
            var idleQ = Math.Clamp(5.5 + ((800 - _rpm) * 0.02), 3, 14);
            var load = dyno ? 1.0 : Math.Clamp(0.25 + ((800 + (_pedal / 100 * 3800) - _rpm) / 1500), 0.25, 1.0);
            var demand = idleQ + (_pedal / 100 * 50 * load);
            var smokeLimit = _mafAct / (14.5 * 1.2);
            injTarget = Math.Min(demand, Math.Min(56, Math.Max(idleQ, smokeLimit)));
        }

        _injq += (injTarget - _injq) * Lag(dt, 0.05);

        // 4. Ladedruck (absolut, hPa)
        if (running)
        {
            var rpmFactor = Math.Clamp((_rpm - 1000) / 900, 0, 1) *
                            (_rpm > 3800 ? 1 - ((_rpm - 3800) / 3000 * 0.25) : 1);
            var loadFactor = Math.Clamp((_injq - 8) / 45, 0, 1);
            _boostSet = _patm + 15 + (1450 * rpmFactor * loadFactor);
        }
        else
        {
            _boostSet = _patm;
        }

        _boostAct += (_boostSet - _boostAct) * Lag(dt, _boostSet > _boostAct ? 0.9 : 0.5);

        // 5. Luftmasse (mg/Hub)
        var boostRel = (_boostAct - _patm) / 1450;
        _mafSet = running ? Math.Min(1150, 340 + ((_boostSet - _patm) / 1450 * 720) + (_injq * 2.0)) : 0;
        var mafTarget = running ? 330 + (boostRel * 740) + (_injq * 1.8) : 0;
        _mafAct += (mafTarget - _mafAct) * Lag(dt, 0.25);

        // 6. Raildruck (bar)
        _railSet = running ? Math.Min(1600, 160 + (_injq / 56 * 1050) + (_rpm / 4500 * 300)) : 0;
        _railAct += (_railSet - _railAct) * Lag(dt, 0.12);

        // 7. Temperaturen
        double coolantRate;
        if (running)
        {
            var heat = 0.035 + (0.35 * (_injq / 56));
            coolantRate = _coolant > 88 ? heat - ((_coolant - 88) * 0.6) : heat;
        }
        else
        {
            coolantRate = -(_coolant - _ambient) * 0.0008;
        }

        _coolant += coolantRate * dt;
        var iatTarget = running ? _ambient + 6 + (Math.Max(0, boostRel) * 28) : _ambient + 3;
        _iat += (iatTarget - _iat) * Lag(dt, 4);
        _fuelTemp += (_ambient + ((_coolant - _ambient) * 0.45) - _fuelTemp) * Lag(dt, 60);

        // 8. Rollen-Geschwindigkeit (Prüfstand, 4. Gang) und Verbrauch
        var speedTarget = dyno && running ? _rpm / 1000 * 42 : 0;
        _speed += (speedTarget - _speed) * Lag(dt, 0.3);
        var fuelMgPerSecond = _injq * 2 * _rpm / 60; // 4 Zylinder, Viertakt
        _fuelLevel = Math.Max(0, _fuelLevel - (fuelMgPerSecond * dt / 1e6 / 0.835));
    }

    private Dictionary<string, double> BuildSnapshot()
    {
        var running = _scenario != EngineScenario.IgnitionOn;
        var ubatt = running ? 14.05 : Math.Max(11.8, 12.45 - Math.Min(0.4, _ignitionTime * 0.0005));
        return new Dictionary<string, double>(StringComparer.Ordinal)
        {
            [Rpm] = Math.Max(0, _rpm + (running ? Noise(_rpm > 1500 ? 12 : 6) : 0)),
            [InjectionQuantity] = Math.Max(0, _injq + (_injq > 0 ? Noise(0.15) : 0)),
            [Pedal] = _pedal,
            [Coolant] = _coolant,
            [IntakeAir] = _iat,
            [FuelTemperature] = _fuelTemp,
            [BatteryVoltage] = ubatt + Noise(0.03),
            [BoostSetpoint] = _boostSet,
            [BoostActual] = _boostAct + Noise(running ? 6 : 1),
            [AirMassSetpoint] = _mafSet,
            [AirMassActual] = Math.Max(0, _mafAct + (running ? Noise(6) : 0)),
            [AtmosphericPressure] = _patm + Noise(0.5),
            [RailSetpoint] = _railSet,
            [RailActual] = Math.Max(0, _railAct + (running ? Noise(5) : 0)),
            [Speed] = _speed,
            [OutsideTemperature] = _ambient,
            [FuelLevel] = _fuelLevel,
        };
    }

    private static double FreeRevPedal(double t) => t switch
    {
        < 2 => 0,
        < 2.6 => 100,
        < 4.5 => 0,
        < 5.5 => 55,
        _ => 0,
    };

    private static double Lag(double dt, double tau) => Math.Min(1, dt / tau);

    private double Noise(double amplitude) => ((_noise.NextDouble() * 2) - 1) * amplitude;
}
