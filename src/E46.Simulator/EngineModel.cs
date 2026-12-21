using E46.Core.Faults;
using E46.Core.Tuning;
using E46.Core.Vehicles;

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

    /// <summary>Fahrpedal, Last und Gang von Hand.</summary>
    Manual,

    /// <summary>Fahren mit Zielgeschwindigkeit (automatisch schalten, z. B. "Losfahren").</summary>
    Drive,
}

/// <summary>Was am Motor hängt.</summary>
public enum LoadMode
{
    /// <summary>Ausgekuppelt / Leerlauf: Motor dreht frei.</summary>
    Neutral,

    /// <summary>Gang eingelegt, Fahrzeug auf der Straße (Masse, Roll- und Luftwiderstand).</summary>
    Road,

    /// <summary>Leistungsprüfstand im 4. Gang mit Wirbelstrombremse.</summary>
    Dyno,
}

/// <summary>Betriebsart der Prüfstandsbremse.</summary>
public enum DynoBrakeMode
{
    /// <summary>Bremse simuliert Fahrwiderstand – Drehzahl stellt sich ein.</summary>
    Load,

    /// <summary>Bremse hält/führt die Drehzahl (Volllastzug mit Rampe).</summary>
    Hold,
}

/// <summary>
/// Physikalisch vereinfachtes, aber in sich stimmiges Modell eines Common-Rail-Diesels (Standard: M47TU,
/// 2,0 l, 150 PS; über <see cref="SimulatorOptions.Vehicle"/> auch N47 und N57Z) mit
/// Drehmomentbegrenzer, Rauchbegrenzer, VNT-Lader, Common-Rail, AGR, Abgastemperatur, Ruß,
/// Antriebsstrang (Gänge, Fahrzeugmasse, Prüfstand), typischen Defekten und der Eigendiagnose
/// der DDE (Fehlerspeicher, Notlauf). Kein Ersatz für echte Messwerte: Es dient dazu, Abläufe,
/// Grenzwerte und Diagnosen gefahrlos am PC zu üben. Alle Zahlen sind Modellannahmen.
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
    public const string OilTemperature = "oil_temp";
    public const string ExhaustTemperature = "egt";
    public const string Torque = "torque";
    public const string Power = "power";
    public const string Soot = "soot";
    public const string Lambda = "lambda";
    public const string GearSignal = "gear";
    public const string LoadSignal = "load";
    public const string DpfSoot = "dpf_soot";
    public const string DpfAsh = "dpf_ash";
    public const string DpfPressure = "dpf_dp";
    public const string DpfTemperature = "dpf_temp";
    public const string DpfRegeneration = "dpf_regen";
    public const string DpfDistance = "dpf_km";

    /// <summary>Rußbeladung, ab der die DDE selbst eine Regeneration anfordert (g).</summary>
    public const double DpfRegenThreshold = 24;

    /// <summary>Kühlmitteltemperatur, die eine Zwangsregeneration mindestens verlangt (°C).</summary>
    public const double DpfMinCoolant = 75;

    private const double DrivelineEfficiency = 0.92;
    private const double DynoInertia = 6.0;
    private const double VolumetricEfficiency = 0.85;
    private const double FuelEnergyPerMg = 42.8;

    /// <summary>Verzögerung beim Ausrollen ohne Antrieb (Fahrer bremst sanft), m/s².</summary>
    private const double CoastBrake = 1.2;

    /// <summary>Auslaufen der Prüfstandsrollen ohne Antrieb, m/s².</summary>
    private const double RollerCoastDown = 2.5;

    private const double StepSeconds = 0.01;
    private const double MaxCatchUpSeconds = 10;
    private const double FreeRevPeriod = 8;
    private const double DynoPeriod = 22;

    private static readonly ushort[] LimpCodes =
    [
        DtcCodec.FromSae("P0299"), DtcCodec.FromSae("P0234"), DtcCodec.FromSae("P0087"), DtcCodec.FromSae("P0088"),
    ];

    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly Random _noise;
    private readonly double _ambient;
    private readonly double _patm;
    private readonly HashSet<SimFault> _faults = [];
    private readonly HashSet<SimFault> _latched = [];
    private readonly Dictionary<ushort, double> _monitorTimers = [];
    private long _lastTimestamp;
    private EngineScenario _scenario;
    private double _manualPedal;
    private double _scenarioTime;
    private double _ignitionTime;
    private double _runTime;
    private double _simTime;
    private LoadMode _loadMode = LoadMode.Neutral;
    private int _gear = 1;
    private double? _targetSpeed;
    private DynoBrakeMode _brakeMode = DynoBrakeMode.Load;
    private double _brakeRpm = 1300;
    private TuneMap _tune;
    private readonly VehicleSpec _vehicle;
    private readonly IReadOnlyList<double> _ratios;
    private readonly double _finalDrive;
    private readonly double _wheelRadius;
    private readonly double _mass;
    private readonly double _cylinderVolume;
    private readonly double _cylinderFactor;
    private readonly double _engineInertia;
    private readonly double _frictionScale;
    private readonly double _idleRpm;
    private readonly double _maxRpm;
    private readonly int _dynoGear;
    private readonly double _exhaustReferenceQ;
    private readonly double _boostReferenceQ;
    private double _dpfSoot;
    private double _dpfAsh;
    private double _dpfTemp;
    private double _dpfKm;
    private DpfRegenerationState _dpfState;
    private double _dpfRegenTime;
    private int _dpfRegenerations;

    private double _rpm;
    private double _pedal;
    private double _injq;
    private double _idleIntegral;
    private double _cruiseIntegral;
    private double _torque;
    private double _boostSet;
    private double _boostAct;
    private double _mafSet;
    private double _mafAct;
    private double _egr;
    private double _railSet;
    private double _railAct;
    private double _coolant;
    private double _oil;
    private double _iat;
    private double _fuelTemp;
    private double _egt;
    private double _vehicleSpeed; // m/s
    private double _wheelAngle; // rad, für die 3D-Ansicht
    private double _odometerKm;
    private double _fuelLevel;
    private bool _clutchSlipping;
    private int _autoGear = 1;

    public EngineModel(SimulatorOptions options, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _time = time ?? TimeProvider.System;
        _noise = new Random(options.Seed);
        _vehicle = options.Vehicle;
        var engine = _vehicle.Engine;
        var drive = _vehicle.Drivetrain;
        _ratios = drive.GearRatios;
        _finalDrive = drive.FinalDrive;
        _wheelRadius = drive.WheelRadius;
        _mass = drive.MassKg;
        _cylinderVolume = engine.CylinderVolume;
        _cylinderFactor = engine.Cylinders / 4.0;
        _engineInertia = 0.22 * engine.DisplacementCc / 1995 * (engine.Cylinders > 4 ? 1.25 : 1.0);
        _frictionScale = engine.DisplacementCc / 1995;
        _idleRpm = engine.IdleRpm;
        _maxRpm = engine.MaxRpm;
        _dynoGear = Math.Clamp(drive.DynoGear, 1, _ratios.Count);
        _tune = _vehicle.StockTune;
        _exhaustReferenceQ = 0.68 * _vehicle.StockTune.TorqueLimiter.Max;
        _boostReferenceQ = 45 * _vehicle.StockTune.TorqueLimiter.Max / 61.5;
        _odometerKm = _vehicle.SimulatorOdometerKm;
        _fuelLevel = Math.Round(_vehicle.FuelTankLiters * 0.66);
        _dpfSoot = engine.HasDpf ? options.InitialDpfSootGrams : 0;
        _dpfAsh = engine.HasDpf ? 38 + ((_odometerKm - 100_000) / 1000 * 0.12) : 0;
        _dpfKm = engine.HasDpf ? 180 : 0;
        _ambient = options.AmbientTemperature;
        _patm = options.AtmosphericPressure;
        _coolant = options.InitialCoolant ?? _ambient;
        _oil = _coolant;
        _iat = _ambient + 3;
        _fuelTemp = _ambient;
        _egt = _ambient;
        _boostSet = _patm;
        _boostAct = _patm;
        _scenario = options.InitialScenario;
        if (_scenario != EngineScenario.IgnitionOn)
        {
            // Motor läuft bereits im Leerlauf.
            _rpm = _idleRpm;
            _injq = 4.5;
            _mafAct = _mafSet = 350;
            _railAct = _railSet = 280;
            _egt = 180;
        }

        _lastTimestamp = _time.GetTimestamp();
    }

    public static IReadOnlyList<string> Signals { get; } =
    [
        Rpm, InjectionQuantity, Pedal, Coolant, IntakeAir, FuelTemperature, BatteryVoltage, BoostSetpoint,
        BoostActual, AirMassSetpoint, AirMassActual, AtmosphericPressure, RailSetpoint, RailActual, Speed,
        OutsideTemperature, FuelLevel, OilTemperature, ExhaustTemperature, Torque, Power, Soot, Lambda,
        GearSignal, LoadSignal, DpfSoot, DpfAsh, DpfPressure, DpfTemperature, DpfRegeneration, DpfDistance,
    ];

    /// <summary>Das simulierte Fahrzeug (Motor, Antrieb, Batterie).</summary>
    public VehicleSpec Vehicle => _vehicle;

    /// <summary>Übersetzungen der Gänge.</summary>
    public IReadOnlyList<double> GearRatios => _ratios;

    /// <summary>Gang, in dem der Prüfstand fährt.</summary>
    public int DynoGear => _dynoGear;

    /// <summary>Fahrgeschwindigkeit in km/h bei Drehzahl und Gang (ohne Schlupf).</summary>
    public double SpeedKmhAt(double rpm, int gear) => SpeedKmhAt(_vehicle, rpm, gear);

    /// <summary>Fahrgeschwindigkeit in km/h bei Drehzahl und Gang (ohne Schlupf).</summary>
    public static double SpeedKmhAt(VehicleSpec vehicle, double rpm, int gear)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var d = vehicle.Drivetrain;
        return rpm * 2 * Math.PI / 60 * d.WheelRadius / (d.GearRatios[Math.Clamp(gear, 1, d.GearRatios.Count) - 1] * d.FinalDrive) * 3.6;
    }

    /// <summary>Fehlerspeicher der simulierten DDE.</summary>
    public DtcMemory Dtc { get; } = new();

    public EngineScenario Scenario
    {
        get => Read(() => _scenario);
        set => Write(() =>
        {
            if (_scenario != value)
            {
                _scenario = value;
                _scenarioTime = 0;
                _cruiseIntegral = 0;
            }
        });
    }

    /// <summary>Fahrpedal 0–100 % im Szenario <see cref="EngineScenario.Manual"/>.</summary>
    public double ManualPedal
    {
        get => Read(() => _manualPedal);
        set => Write(() => _manualPedal = Math.Clamp(value, 0, 100));
    }

    /// <summary>Last am Motor im Szenario <see cref="EngineScenario.Manual"/>.</summary>
    public LoadMode Load
    {
        get => Read(() => _loadMode);
        set => Write(() => _loadMode = value);
    }

    /// <summary>Eingelegter Gang (Straße), 1 bis Anzahl der Gänge.</summary>
    public int Gear
    {
        get => Read(() => _gear);
        set => Write(() => _gear = Math.Clamp(value, 1, _ratios.Count));
    }

    /// <summary>Zielgeschwindigkeit im Szenario <see cref="EngineScenario.Drive"/>.</summary>
    public double? TargetSpeedKmh
    {
        get => Read(() => _targetSpeed);
        set => Write(() => _targetSpeed = value is { } v ? Math.Clamp(v, 0, 200) : null);
    }

    public DynoBrakeMode BrakeMode
    {
        get => Read(() => _brakeMode);
        set => Write(() => _brakeMode = value);
    }

    /// <summary>Drehzahl, die die Prüfstandsbremse im Modus <see cref="DynoBrakeMode.Hold"/> führt.</summary>
    public double BrakeRpm
    {
        get => Read(() => _brakeRpm);
        set => Write(() => _brakeRpm = Math.Clamp(value, 700, _maxRpm));
    }

    /// <summary>Datenstand (Kennlinien) der simulierten DDE.</summary>
    public TuneMap Tune
    {
        get => Read(() => _tune);
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Write(() => _tune = value);
        }
    }

    public bool IsRunning => Read(() => _scenario != EngineScenario.IgnitionOn);

    /// <summary>Notlauf aktiv (Leistung reduziert), bis der Fehlerspeicher gelöscht ist.</summary>
    public bool LimpMode => Read(IsLimp);

    public double OdometerKm => Read(() => _odometerKm);

    /// <summary>Kühlmitteltemperatur (ohne Rauschen).</summary>
    public double CoolantTemperature => Read(() => _coolant);

    /// <summary>Zustand des Dieselpartikelfilters (null = kein DPF verbaut).</summary>
    public DpfStatus? Dpf
    {
        get
        {
            lock (_gate)
            {
                CatchUp();
                return _vehicle.Engine.HasDpf ? DpfNow() : null;
            }
        }
    }

    /// <summary>
    /// Zwangsregeneration anfordern (Werkstattfunktion, nur Simulator). Vorbedingungen wie im echten Ablauf:
    /// DPF verbaut, Motor läuft im Stand, Kühlmittel über <see cref="DpfMinCoolant"/>, kein Notlauf,
    /// keine Regeneration aktiv, Tank nicht fast leer.
    /// </summary>
    public DpfRequestResult RequestDpfRegeneration()
    {
        lock (_gate)
        {
            CatchUp();
            var reasons = DpfPreconditions();
            if (reasons.Count > 0)
            {
                return new DpfRequestResult(false, reasons);
            }

            _dpfState = DpfRegenerationState.Requested;
            _dpfRegenTime = 0;
            return new DpfRequestResult(true, []);
        }
    }

    /// <summary>Vorbedingungen der Zwangsregeneration, die gerade nicht erfüllt sind (leer = alles erfüllt).</summary>
    public IReadOnlyList<string> DpfRegenerationBlockers()
    {
        lock (_gate)
        {
            CatchUp();
            return DpfPreconditions();
        }
    }

    /// <summary>Laufende Regeneration abbrechen.</summary>
    public void CancelDpfRegeneration() => Write(() =>
    {
        _dpfState = DpfRegenerationState.Off;
        _dpfRegenTime = 0;
    });

    /// <summary>Motor sofort betriebswarm (Kühlmittel 90 °C, Öl 92 °C) – erspart im Simulator das Warmfahren.</summary>
    public void WarmUp() => Write(() =>
    {
        _coolant = Math.Max(_coolant, 90);
        _oil = Math.Max(_oil, 92);
    });

    /// <summary>Rußbeladung setzen (Simulator: z. B. viel Kurzstrecke nachbilden).</summary>
    public void SetDpfSoot(double grams) => Write(() =>
    {
        if (_vehicle.Engine.HasDpf)
        {
            _dpfSoot = Math.Clamp(grams, 0, 60);
        }
    });

    public IReadOnlyCollection<SimFault> ActiveFaults => Read(() => (IReadOnlyCollection<SimFault>)[.. _faults]);

    public bool IsFaultActive(SimFault fault) => Read(() => _faults.Contains(fault));

    /// <summary>Defekt einbauen (true) oder reparieren (false). Gespeicherte Fehler bleiben bis zum Löschen.</summary>
    public void SetFault(SimFault fault, bool active) => Write(() =>
    {
        if (active)
        {
            _faults.Add(fault);
        }
        else
        {
            _faults.Remove(fault);
            _latched.Remove(fault);
        }
    });

    /// <summary>
    /// Fehler sofort auslösen (Testknöpfe in der Fahrzeugansicht): baut den Defekt ein und schreibt den
    /// zugehörigen Fehlercode direkt als "vorhanden" in den Fehlerspeicher – unabhängig vom Betriebspunkt.
    /// Der Code bleibt vorhanden, bis der Defekt repariert ist; Löschen vorher bringt ihn sofort zurück.
    /// </summary>
    public SimFaultInfo InjectFault(SimFault fault)
    {
        var info = SimFaultCatalog.Get(fault);
        Write(() =>
        {
            _faults.Add(fault);
            if (info.EcuId != "DDE")
            {
                return;
            }

            _latched.Add(fault);
            var raw = SimFaultCatalog.RawCode(info);
            _monitorTimers[raw] = 999;
            Dtc.Report(raw, WarningLamp(info.Code), CurrentEnvironment);
        });
        return info;
    }

    /// <summary>Radwinkel der Antriebsräder (für drehende Räder in der 3D-Ansicht).</summary>
    public double WheelAngle => Read(() => _wheelAngle);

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

    /// <summary>Simulationszeit gezielt vorspulen (für Tests und Prüfstand, unabhängig von der Uhr).</summary>
    public void Advance(TimeSpan duration)
    {
        lock (_gate)
        {
            CatchUp();
            Integrate(duration.TotalSeconds);
        }
    }

    private T Read<T>(Func<T> read)
    {
        lock (_gate)
        {
            return read();
        }
    }

    private void Write(Action write)
    {
        lock (_gate)
        {
            CatchUp();
            write();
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

    private bool Has(SimFault fault) => _faults.Contains(fault);

    private bool IsLimp()
    {
        foreach (var entry in Dtc.Entries)
        {
            if (LimpCodes.Contains(entry.Code))
            {
                return true;
            }
        }

        return false;
    }

    private void Step(double dt)
    {
        _scenarioTime += dt;
        _simTime += dt;
        var running = _scenario != EngineScenario.IgnitionOn;
        _runTime = running ? _runTime + dt : 0;
        _ignitionTime = running ? 0 : _ignitionTime + dt;
        var limp = IsLimp();

        // 1. Betriebsart und Fahrpedal aus dem Szenario
        var load = _loadMode;
        var brake = _brakeMode;
        var brakeRpm = _brakeRpm;
        double pedalTarget;
        switch (_scenario)
        {
            case EngineScenario.FreeRev:
                load = LoadMode.Neutral;
                pedalTarget = FreeRevPedal(_scenarioTime % FreeRevPeriod);
                break;

            case EngineScenario.DynoPull:
                (load, brake) = (LoadMode.Dyno, DynoBrakeMode.Hold);
                var phase = _scenarioTime % DynoPeriod;
                (pedalTarget, brakeRpm) = phase switch
                {
                    < 4 => (18.0, 1300.0),
                    < 14 => (100.0, 1300 + ((phase - 4) * 310)),
                    < 17 => (0.0, Math.Max(1300, 4400 - ((phase - 14) * 1100))),
                    _ => (18.0, 1300.0),
                };
                break;

            case EngineScenario.Manual:
                pedalTarget = _manualPedal;
                break;

            case EngineScenario.Drive:
                load = LoadMode.Road;
                pedalTarget = CruisePedal(dt);
                break;

            default:
                load = _vehicleSpeed > 0.5 && _scenario == EngineScenario.Idle && _loadMode == LoadMode.Road
                    ? LoadMode.Road
                    : LoadMode.Neutral;
                pedalTarget = 0;
                break;
        }

        if (!running)
        {
            pedalTarget = 0;
        }

        _pedal += (pedalTarget - _pedal) * Lag(dt, 0.05);

        // 2. Einspritzmenge: Fahrerwunsch, Leerlaufregler, Begrenzer
        var mafMeasured = _mafAct * (Has(SimFault.MafDrift) ? 0.72 : 1.0);
        var torqueLimit = _tune.TorqueLimiter.At(_rpm) * (limp ? 0.6 : 1.0);
        var smokeLimit = mafMeasured / (14.5 * _tune.SmokeLambdaMin);
        double injTarget = 0;
        if (running)
        {
            var idleTarget = _dpfState == DpfRegenerationState.Active && _vehicleSpeed < 0.5 ? _idleRpm + 350 : _idleRpm;
            var idleError = idleTarget - _rpm;
            _idleIntegral = Math.Clamp(_idleIntegral + (idleError * dt * 0.01), -3, 6);
            var idleQ = Math.Clamp(4.5 + (idleError * 0.03) + _idleIntegral, 0, 18);
            var driverQ = _pedal / 100 * torqueLimit;
            var demand = Math.Max(driverQ, idleQ);
            if (_pedal < 1 && _rpm > 1100)
            {
                demand = 0; // Schubabschaltung
            }

            var revCut = Math.Clamp(1 - ((_rpm - _tune.RevLimitRpm) / 150), 0, 1);
            injTarget = Math.Min(demand, Math.Min(torqueLimit, Math.Max(smokeLimit, 8))) * revCut;
            if (_runTime < 0.6 && _rpm < 600)
            {
                injTarget = Math.Max(injTarget, 14); // Startmenge beim Anlassen
            }
        }
        else
        {
            _idleIntegral = 0;
        }

        _injq += (Math.Max(0, injTarget) - _injq) * Lag(dt, 0.04);

        // 3. Drehmoment
        var lambdaNow = _injq > 0.5 ? _mafAct / (14.5 * _injq) : 9.99;
        var lambdaPenalty = 1 - (0.6 * Math.Pow(Math.Max(0, 1.25 - lambdaNow), 2));
        var eta = Efficiency(_rpm) * lambdaPenalty * (Has(SimFault.InjectorCylinder3) ? 0.97 : 1.0);
        var indicated = _injq * (FuelEnergyPerMg / Math.PI) * _cylinderFactor * eta;
        var friction = _rpm > 1 ? (18 + (0.0045 * _rpm)) * _frictionScale : 0;
        _torque = indicated - friction;

        // 4. Drehzahl und Fahrzeug
        UpdateDrivetrain(dt, running, load, brake, brakeRpm);
        UpdateWheels(dt);

        // 5. Ladedruck (absolut, hPa)
        var engineLoad = Math.Clamp(_injq / Math.Max(1, _tune.TorqueLimiter.At(_rpm)), 0, 1.3);
        if (running)
        {
            var fullTarget = _tune.BoostTarget.At(_rpm);
            var share = Math.Clamp((engineLoad - 0.15) / 0.75, 0, 1);
            _boostSet = _patm + 15 + ((fullTarget - _patm - 15) * share);
            if (limp)
            {
                _boostSet = Math.Min(_boostSet, _patm + 400);
            }
        }
        else
        {
            _boostSet = _patm;
        }

        var engineSpec = _vehicle.Engine;
        var capability = engineSpec.BoostCapabilityHpa * Math.Clamp((_rpm - engineSpec.BoostSpoolRpm) / 1150, 0, 1) *
                         Math.Clamp(Math.Pow(_injq / _boostReferenceQ, 0.8), 0, 1.15);
        if (Has(SimFault.VntVacuumLeak))
        {
            capability *= 0.3;
        }

        if (Has(SimFault.ChargePipeLeak))
        {
            capability *= 0.35;
        }

        var wanted = _boostSet - _patm;
        if (Has(SimFault.VntSticking) && running)
        {
            wanted += 420 * Math.Clamp(engineLoad, 0, 1); // Leitschaufeln regeln nicht ab
        }

        var boostTarget = running ? _patm + Math.Min(Math.Max(0, wanted), capability) : _patm;
        _boostAct += (boostTarget - _boostAct) * Lag(dt, boostTarget > _boostAct ? 0.7 : 0.4);

        // 6. Luft, AGR
        var normalEgr = running && _rpm < 3200
            ? Math.Clamp(0.32 * (1 - (engineLoad / 0.55)), 0, 0.32)
            : 0;
        _egr = Has(SimFault.EgrStuckOpen) && running ? Math.Max(normalEgr, 0.24) : normalEgr;
        var chargeKelvin = _iat + 273.15;
        var freshAir = VolumetricEfficiency * (_boostAct * 100 / (287 * chargeKelvin)) * _cylinderVolume * 1e6;
        var airTarget = running ? freshAir * (1 - _egr) : 0;
        _mafAct += (airTarget - _mafAct) * Lag(dt, 0.15);
        var setAir = VolumetricEfficiency * (_boostSet * 100 / (287 * chargeKelvin)) * _cylinderVolume * 1e6;
        _mafSet = running ? setAir * (1 - normalEgr) : 0;

        // 7. Raildruck (bar)
        if (running)
        {
            var full = _tune.RailTarget.At(_rpm);
            var railShare = Math.Pow(Math.Clamp(engineLoad, 0, 1), 0.8);
            _railSet = 230 + ((full - 230) * railShare) + (_rpm * 0.03 * (1 - railShare));
            var pumpLimit = engineSpec.RailPumpMaxBar;
            if (Has(SimFault.FuelFilterClogged))
            {
                pumpLimit = Math.Max(250, (engineSpec.RailPumpMaxBar - 150) - (_injq * _rpm * 0.0075 * _cylinderFactor));
            }

            var railTarget = Math.Min(_railSet, pumpLimit);
            if (Has(SimFault.RailRegulator))
            {
                railTarget = _railSet + 250 + (80 * Math.Sin(2 * Math.PI * 1.4 * _simTime));
            }

            _railAct += (railTarget - _railAct) * Lag(dt, 0.08);
        }
        else
        {
            _railSet = 0;
            _railAct += (0 - _railAct) * Lag(dt, 1.5);
        }

        // 8. Temperaturen
        var regulation = Has(SimFault.ThermostatStuckOpen) ? 68 : 88;
        double coolantRate;
        if (running)
        {
            var heat = 0.035 + (0.35 * (_injq / 56));
            coolantRate = _coolant > regulation ? heat - ((_coolant - regulation) * 0.6) : heat;
        }
        else
        {
            coolantRate = -(_coolant - _ambient) * 0.0008;
        }

        _coolant += coolantRate * dt;
        var oilTarget = running ? _coolant + 3 + (22 * Math.Clamp(engineLoad, 0, 1)) + (_rpm / 4500 * 8) : _coolant;
        _oil += (oilTarget - _oil) * Lag(dt, running ? 90 : 300);
        var boostRel = Math.Max(0, (_boostAct - _patm) / 1450);
        var iatTarget = running ? _ambient + 6 + (boostRel * 28) : _ambient + 3;
        _iat += (iatTarget - _iat) * Lag(dt, 4);
        _fuelTemp += (_ambient + ((_coolant - _ambient) * 0.45) - _fuelTemp) * Lag(dt, 60);

        double egtTarget;
        if (running && _injq > 0.3)
        {
            var exhaustShare = 0.22 + (0.10 * Math.Clamp((_injq - _exhaustReferenceQ) / 40, 0, 1)) + (0.04 * _rpm / 4500);
            var heat = _injq * FuelEnergyPerMg * exhaustShare;
            var mass = ((_mafAct / Math.Max(0.3, 1 - _egr)) + _injq) * 1.15e-3;
            egtTarget = _iat + (heat / mass) + 40 + (0.01 * _rpm);
        }
        else
        {
            egtTarget = running ? _iat + 60 + (0.01 * _rpm) : _ambient;
        }

        _egt += (egtTarget - _egt) * Lag(dt, running ? 1.2 : 30);

        // 8b. Dieselpartikelfilter
        if (engineSpec.HasDpf)
        {
            UpdateDpf(dt, running, engineLoad);
        }

        // 9. Verbrauch, Kilometer
        var fuelMgPerSecond = _injq * engineSpec.Cylinders / 2 * _rpm / 60; // Viertakt: jeder Zylinder jede zweite Umdrehung
        _fuelLevel = Math.Max(0, _fuelLevel - (fuelMgPerSecond * dt / 1e6 / 0.835));
        _odometerKm += _vehicleSpeed * dt / 1000;
        if (engineSpec.HasDpf)
        {
            _dpfKm += _vehicleSpeed * dt / 1000;
        }

        // 10. Eigendiagnose der DDE
        RunMonitors(dt, running);
    }

    private void UpdateDrivetrain(double dt, bool running, LoadMode load, DynoBrakeMode brake, double brakeRpm)
    {
        var resistance = RoadResistance(_vehicleSpeed);
        if (!running)
        {
            // Motor aus: Drehzahl fällt sofort ab, das Fahrzeug rollt aus (Fahrer bremst sanft bis zum Stillstand).
            _rpm = Math.Max(0, _rpm - (2500 * dt));
            _clutchSlipping = false;
            _vehicleSpeed = Math.Max(0, _vehicleSpeed - (((resistance / _mass) + CoastBrake) * dt));
            return;
        }

        switch (load)
        {
            case LoadMode.Dyno:
            {
                var ratio = _ratios[_dynoGear - 1] * _finalDrive;

                // Ohne Gas ist ausgekuppelt: Die Rollen laufen aus, das Fahrzeug steht still.
                // Die Bremse treibt den Motor nie an – erst Gas geben kuppelt ein.
                var engaged = _pedal >= 3 || _scenario == EngineScenario.DynoPull;
                if (!engaged)
                {
                    _clutchSlipping = false;
                    _rpm += _torque / _engineInertia * dt * 60 / (2 * Math.PI);
                    _vehicleSpeed = Math.Max(0, _vehicleSpeed - (RollerCoastDown * dt));
                    break;
                }

                if (brake == DynoBrakeMode.Hold)
                {
                    _rpm += (brakeRpm - _rpm) * Lag(dt, 0.15);
                }
                else
                {
                    var brakeTorque = (10 + (230 * Math.Pow(_rpm / 4500, 2))) * (_vehicle.Engine.TorqueNm / 330.0);
                    _rpm += (_torque - brakeTorque) / DynoInertia * dt * 60 / (2 * Math.PI);
                }

                _rpm = Math.Max(_rpm, 700);
                var rollerSpeed = _rpm * 2 * Math.PI / 60 * _wheelRadius / ratio;
                _vehicleSpeed += (rollerSpeed - _vehicleSpeed) * Lag(dt, 0.6);
                _clutchSlipping = Math.Abs(rollerSpeed - _vehicleSpeed) > 1;
                break;
            }

            case LoadMode.Road:
            {
                // Fahrszenario: Fahrer bremst, wenn er langsamer werden will (bis ca. 3 m/s²).
                if (_scenario == EngineScenario.Drive)
                {
                    var overspeed = _vehicleSpeed - ((_targetSpeed ?? 0) / 3.6);
                    if (overspeed > 0.3)
                    {
                        resistance += _mass * Math.Min(3.0, overspeed * 0.8 + 0.5);
                    }
                }

                var gear = _scenario == EngineScenario.Drive ? _autoGear : _gear;
                var ratio = _ratios[gear - 1] * _finalDrive;
                var coupledRpm = _vehicleSpeed / _wheelRadius * ratio * 60 / (2 * Math.PI);
                var slipRpm = 1000 + (_pedal * 8);
                if (coupledRpm >= slipRpm || (coupledRpm >= 900 && _pedal < 5))
                {
                    _clutchSlipping = false;
                    var wheelForce = _torque * ratio * DrivelineEfficiency / _wheelRadius;
                    var effectiveMass = _mass + (_engineInertia * Math.Pow(ratio / _wheelRadius, 2));
                    _vehicleSpeed = Math.Max(0, _vehicleSpeed + ((wheelForce - resistance) / effectiveMass * dt));
                    _rpm = _vehicleSpeed / _wheelRadius * ratio * 60 / (2 * Math.PI);
                }
                else
                {
                    // Kupplung schleift (Anfahren) bzw. Fahrzeug steht und Fahrer kuppelt aus.
                    _clutchSlipping = _pedal >= 5;
                    var target = _pedal >= 5 ? slipRpm : _idleRpm;
                    _rpm += (target - _rpm) * Lag(dt, 0.3);
                    var transmitted = _clutchSlipping ? Math.Max(0, _torque) * 0.9 : 0;
                    var wheelForce = transmitted * ratio * DrivelineEfficiency / _wheelRadius;
                    var driverBrake = _clutchSlipping ? 0 : CoastBrake * _mass; // ausgekuppelt ohne Gas: Fahrer bremst bis zum Stand
                    _vehicleSpeed = Math.Max(0, _vehicleSpeed + ((wheelForce - resistance - driverBrake) / _mass * dt));
                }

                break;
            }

            default:
                _clutchSlipping = false;
                _rpm += _torque / _engineInertia * dt * 60 / (2 * Math.PI);
                _vehicleSpeed = Math.Max(0, _vehicleSpeed - (((resistance / _mass) + CoastBrake) * dt));
                break;
        }

        _rpm = Math.Clamp(_rpm, 0, _maxRpm);
        if (_rpm < 350)
        {
            _rpm = 350; // Leerlaufregler fängt ab (kein Abwürgen im Modell)
        }
    }

    private void UpdateWheels(double dt) => _wheelAngle = (_wheelAngle + (_vehicleSpeed / _wheelRadius * dt)) % (2 * Math.PI);

    private double CruisePedal(double dt)
    {
        var target = (_targetSpeed ?? 0) / 3.6;
        var error = target - _vehicleSpeed;
        _cruiseIntegral = Math.Clamp(_cruiseIntegral + (error * dt * 2.5), 0, 40);
        var pedal = target < 0.1 ? 0 : Math.Clamp((error * 12) + _cruiseIntegral, 0, 60);

        // Automatisch schalten: zwischen ~1100 und ~2300 1/min halten.
        var ratio = _ratios[_autoGear - 1] * _finalDrive;
        var rpm = _vehicleSpeed / _wheelRadius * ratio * 60 / (2 * Math.PI);
        if (rpm > 2300 && _autoGear < _ratios.Count)
        {
            _autoGear++;
        }
        else if (rpm < 1100 && _autoGear > 1 && _vehicleSpeed > 1)
        {
            _autoGear--;
        }
        else if (_vehicleSpeed < 0.5)
        {
            _autoGear = 1;
        }

        return pedal;
    }

    private void RunMonitors(double dt, bool running)
    {
        var load = Math.Clamp(_injq / Math.Max(1, _tune.TorqueLimiter.At(_rpm)), 0, 1.3);
        Monitor("P0299", (running && load > 0.55 && _rpm > 1700 && _boostAct < _boostSet - 300) || Latched(SimFault.VntVacuumLeak) || Latched(SimFault.ChargePipeLeak), 2.0, dt);
        Monitor("P0234", (running && (_boostAct > _boostSet + 250 || _boostAct > _tune.BoostLimitHpa)) || Latched(SimFault.VntSticking), 1.0, dt);
        Monitor("P0087", (running && _railAct < _railSet - 200) || Latched(SimFault.FuelFilterClogged), 1.5, dt);
        Monitor("P0088", (running && _railAct > _railSet + 150) || Latched(SimFault.RailRegulator), 1.0, dt);
        Monitor("P0101", (running && Has(SimFault.MafDrift) && _rpm > 1200) || Latched(SimFault.MafDrift), 3.0, dt);
        Monitor("P0402", (running && Has(SimFault.EgrStuckOpen)) || Latched(SimFault.EgrStuckOpen), 3.0, dt);
        Monitor("P0269", (running && Has(SimFault.InjectorCylinder3)) || Latched(SimFault.InjectorCylinder3), 4.0, dt);
        Monitor("P0672", Has(SimFault.GlowPlugCylinder2), 2.0, dt);
        Monitor("P0670", Has(SimFault.GlowControlUnit), 2.0, dt);
        Monitor("P2008", (running && Has(SimFault.SwirlFlapActuator)) || Latched(SimFault.SwirlFlapActuator), 2.0, dt);
        Monitor("P0128", (running && Has(SimFault.ThermostatStuckOpen) && _runTime > 15) || Latched(SimFault.ThermostatStuckOpen), 1.0, dt);
        Monitor("P0562", (running && Has(SimFault.AlternatorWeak)) || Latched(SimFault.AlternatorWeak), 5.0, dt);
    }

    /// <summary>Per Testknopf ausgelöst und noch nicht repariert: Code bleibt vorhanden.</summary>
    private bool Latched(SimFault fault) => _latched.Contains(fault) && _faults.Contains(fault);

    /// <summary>Codes, bei denen die DDE die Motorkontrollleuchte einschaltet.</summary>
    private static bool WarningLamp(string code) => code switch
    {
        "P0269" or "P0672" or "P2008" or "P0128" or "P0562" => false,
        _ => true,
    };

    private void Monitor(string code, bool condition, double debounceSeconds, double dt)
    {
        var raw = DtcCodec.FromSae(code);
        var warningLamp = WarningLamp(code);
        if (condition)
        {
            var t = _monitorTimers.GetValueOrDefault(raw) + dt;
            _monitorTimers[raw] = t;
            if (t >= debounceSeconds)
            {
                Dtc.Report(raw, warningLamp, CurrentEnvironment);
            }
        }
        else
        {
            _monitorTimers.Remove(raw);

            // Fehler, die den Notlauf ausgelöst haben, bleiben bis "Zündung aus" als vorhanden
            // markiert (im Notlauf verschwindet die Regelabweichung ja nur wegen der Begrenzung).
            if (!(_scenario != EngineScenario.IgnitionOn && LimpCodes.Contains(raw)))
            {
                Dtc.MarkNotPresent(raw);
            }
        }
    }

    private DtcEnvironment CurrentEnvironment() =>
        new(1, (int)_odometerKm, (int)_rpm, (int)Math.Round(_coolant), Math.Round(BatteryVoltageNow(), 1), (int)Math.Round(_vehicleSpeed * 3.6));

    private double BatteryVoltageNow()
    {
        if (_scenario == EngineScenario.IgnitionOn)
        {
            return Math.Max(11.8, 12.45 - Math.Min(0.4, _ignitionTime * 0.0005));
        }

        return Has(SimFault.AlternatorWeak) ? Math.Max(11.0, 11.7 - Math.Min(0.5, _runTime * 0.002)) : 14.05;
    }

    private Dictionary<string, double> BuildSnapshot()
    {
        var running = _scenario != EngineScenario.IgnitionOn;
        var rough = running && _rpm < 1200 &&
                    (Has(SimFault.InjectorCylinder3) ||
                     ((Has(SimFault.GlowPlugCylinder2) || Has(SimFault.GlowControlUnit)) && _coolant < 30 && _runTime < 90))
            ? 30 * Math.Sin(2 * Math.PI * 2.7 * _simTime)
            : 0;
        var lambda = _injq > 0.5 ? Math.Min(9.99, _mafAct / (14.5 * _injq)) : 9.99;
        var soot = _injq > 1
            ? Math.Min(10, 0.12 + (4.0 * Math.Exp(-(lambda - 1.0) / 0.12)) + (Has(SimFault.InjectorCylinder3) ? 0.25 : 0))
            : 0.05;
        var power = Math.Max(0, _torque) * _rpm / 9549.3 * 1.35962;
        var gear = _scenario switch
        {
            EngineScenario.Drive => _autoGear,
            EngineScenario.DynoPull => _dynoGear,
            _ => _loadMode switch
            {
                LoadMode.Road => _gear,
                LoadMode.Dyno => _dynoGear,
                _ => 0,
            },
        };
        if (_scenario is EngineScenario.Idle or EngineScenario.FreeRev or EngineScenario.IgnitionOn && _loadMode != LoadMode.Road)
        {
            gear = 0;
        }

        return new Dictionary<string, double>(StringComparer.Ordinal)
        {
            [Rpm] = Math.Max(0, _rpm + rough + (running ? Noise(_rpm > 1500 ? 12 : 6) : 0)) * (running || _rpm > 1 ? 1 : 0),
            [InjectionQuantity] = Math.Max(0, _injq + (_injq > 0 ? Noise(0.15) : 0)),
            [Pedal] = _pedal,
            [Coolant] = _coolant,
            [IntakeAir] = _iat,
            [FuelTemperature] = _fuelTemp,
            [BatteryVoltage] = BatteryVoltageNow() + Noise(0.03),
            [BoostSetpoint] = _boostSet,
            [BoostActual] = _boostAct + Noise(running ? 6 : 1),
            [AirMassSetpoint] = _mafSet,
            [AirMassActual] = Math.Max(0, (_mafAct * (Has(SimFault.MafDrift) ? 0.72 : 1.0)) + (running ? Noise(6) : 0)),
            [AtmosphericPressure] = _patm + Noise(0.5),
            [RailSetpoint] = _railSet,
            [RailActual] = Math.Max(0, _railAct + (running ? Noise(5) : 0)),
            [Speed] = _vehicleSpeed * 3.6,
            [OutsideTemperature] = _ambient,
            [FuelLevel] = _fuelLevel,
            [OilTemperature] = _oil,
            [ExhaustTemperature] = _egt + (running ? Noise(3) : 0),
            [Torque] = Math.Max(-80, _torque),
            [Power] = power,
            [Soot] = soot,
            [Lambda] = lambda,
            [GearSignal] = gear,
            [LoadSignal] = Math.Clamp(_injq / Math.Max(1, _tune.TorqueLimiter.At(_rpm)) * 100, 0, 100),
            [DpfSoot] = _dpfSoot,
            [DpfAsh] = _dpfAsh,
            [DpfPressure] = DpfDifferentialPressure() + (running && _vehicle.Engine.HasDpf ? Noise(0.6) : 0),
            [DpfTemperature] = _vehicle.Engine.HasDpf ? _dpfTemp : 0,
            [DpfRegeneration] = (int)_dpfState,
            [DpfDistance] = Math.Min(1000, _dpfKm),
        };
    }

    private void UpdateDpf(double dt, bool running, double engineLoad)
    {
        // Rußeintrag: abhängig von Menge, Lambda (Rauch) und Drehzahl; Teil verbrennt passiv ab ~350 °C.
        var lambda = _injq > 0.5 ? Math.Min(9.99, _mafAct / (14.5 * _injq)) : 9.99;
        var smoke = _injq > 1 ? 0.12 + (4.0 * Math.Exp(-(lambda - 1.0) / 0.12)) : 0;
        var exhaustFlow = running ? _rpm / 60 / 2 * _vehicle.Engine.Cylinders * _mafAct * 1e-6 : 0; // kg/s Luft (grob)
        var sootIn = running ? (0.0006 + (smoke * 0.0012)) * exhaustFlow * 60 : 0; // g/s
        var target = running ? _egt - 25 - (12 * (1 - Math.Clamp(engineLoad, 0, 1))) : _ambient;

        switch (_dpfState)
        {
            case DpfRegenerationState.Requested:
                // DDE hebt erst Leerlauf und Nacheinspritzung an; nach kurzer Aufheizphase aktiv.
                _dpfRegenTime += dt;
                target = Math.Max(target, 380 + (_dpfRegenTime * 25));
                if (!running || IsLimp())
                {
                    _dpfState = DpfRegenerationState.Off;
                }
                else if (_dpfTemp > 560)
                {
                    _dpfState = DpfRegenerationState.Active;
                    _dpfRegenTime = 0;
                }

                break;

            case DpfRegenerationState.Active:
                _dpfRegenTime += dt;
                target = 625 + (8 * Math.Sin(_simTime * 0.7));
                if (!running || IsLimp())
                {
                    _dpfState = DpfRegenerationState.Off;
                    break;
                }

                if (_dpfSoot < 0.8 || _dpfRegenTime > 900)
                {
                    _dpfState = DpfRegenerationState.Off;
                    _dpfRegenerations++;
                    _dpfAsh += 0.35;
                    _dpfKm = 0;
                }

                break;
        }

        _dpfTemp += (target - _dpfTemp) * Lag(dt, _dpfState == DpfRegenerationState.Off ? 6 : 3.5);
        var burnRate = _dpfTemp > 560 ? (_dpfTemp - 540) / 85 * 0.35 * (0.4 + (_dpfSoot / 25)) // aktive Regeneration (O2)
            : _dpfTemp > 330 ? (_dpfTemp - 330) / 200 * 0.00015 * _dpfSoot // passiv (NO2)
            : 0;
        _dpfSoot = Math.Clamp(_dpfSoot + ((sootIn - burnRate) * dt), 0, 60);

        if (_dpfState == DpfRegenerationState.Off && running && _dpfSoot >= DpfRegenThreshold && _vehicleSpeed > 13 && _coolant > DpfMinCoolant)
        {
            _dpfState = DpfRegenerationState.Requested; // DDE startet die Regeneration im Fahrbetrieb selbst
            _dpfRegenTime = 0;
        }
    }

    private double DpfDifferentialPressure()
    {
        if (!_vehicle.Engine.HasDpf || _scenario == EngineScenario.IgnitionOn)
        {
            return 0;
        }

        // Volumenstrom ~ Drehzahl × Hubraum × Ladedruck; Widerstand steigt mit Ruß und Asche.
        var flow = _rpm / 1000 * _vehicle.Engine.DisplacementCc / 2000 * (_boostAct / 1013) * (1 + ((_egt - 200) / 900));
        var resistance = 6 + (_dpfSoot * 0.55) + (_dpfAsh * 0.045);
        return Math.Max(0, flow * resistance);
    }

    private DpfStatus DpfNow() => new(
        _dpfSoot,
        _dpfAsh,
        DpfDifferentialPressure(),
        _dpfTemp,
        _dpfState,
        _dpfKm,
        _dpfRegenerations,
        Math.Clamp(_dpfSoot / DpfRegenThreshold * 100, 0, 250));

    private List<string> DpfPreconditions()
    {
        var reasons = new List<string>();
        if (!_vehicle.Engine.HasDpf)
        {
            reasons.Add($"{_vehicle.ShortName} hat keinen Dieselpartikelfilter.");
            return reasons;
        }

        if (_scenario == EngineScenario.IgnitionOn)
        {
            reasons.Add("Motor läuft nicht – Motor starten.");
        }

        if (_coolant <= DpfMinCoolant)
        {
            reasons.Add(string.Create(System.Globalization.CultureInfo.GetCultureInfo("de-DE"), $"Kühlmitteltemperatur {_coolant:0} °C – mindestens {DpfMinCoolant:0} °C nötig (Motor warmfahren)."));
        }

        if (_vehicleSpeed > 0.5 || _loadMode == LoadMode.Dyno)
        {
            reasons.Add("Fahrzeug muss stehen (Stand-Regeneration, nicht auf dem Prüfstand).");
        }

        if (IsLimp())
        {
            reasons.Add("Notlauf aktiv – zuerst Fehler beheben und Fehlerspeicher löschen.");
        }

        if (_dpfState != DpfRegenerationState.Off)
        {
            reasons.Add("Regeneration läuft bereits.");
        }

        if (_fuelLevel < _vehicle.FuelTankLiters * 0.15)
        {
            reasons.Add("Tankinhalt zu gering (mindestens 1/4 Tank empfohlen).");
        }

        return reasons;
    }

    /// <summary>Wirkungsgrad (indiziert) über der Drehzahl.</summary>
    private static double Efficiency(double rpm) => rpm switch
    {
        < 1500 => 0.41 + ((rpm - 1000) / 500 * 0.01),
        < 2000 => 0.42 + ((rpm - 1500) / 500 * 0.01),
        < 2500 => 0.43,
        _ => Math.Max(0.37, 0.43 - ((rpm - 2500) / 500 * 0.01)),
    };

    /// <summary>Fahrwiderstand (Rollen + Luft) in N.</summary>
    private double RoadResistance(double speed) =>
        speed < 0.05 ? 0 : (_mass * 9.81 * 0.012) + (0.5 * 1.2 * _vehicle.Drivetrain.DragArea * speed * speed);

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

/// <summary>Stand der Regeneration des Dieselpartikelfilters.</summary>
public enum DpfRegenerationState
{
    Off = 0,
    Requested = 1,
    Active = 2,
}

/// <summary>Zustand des Dieselpartikelfilters.</summary>
/// <param name="SootGrams">berechnete Rußmasse.</param>
/// <param name="AshGrams">Aschemasse (verbrennt nicht, nimmt über die Laufleistung zu).</param>
/// <param name="DifferentialPressureMbar">Differenzdruck über dem Filter.</param>
/// <param name="TemperatureC">Abgastemperatur vor DPF.</param>
/// <param name="State">Regeneration.</param>
/// <param name="KmSinceRegeneration">Strecke seit der letzten Regeneration.</param>
/// <param name="Regenerations">abgeschlossene Regenerationen in dieser Sitzung.</param>
/// <param name="LoadPercent">Beladung bezogen auf die Regenerationsschwelle.</param>
public sealed record DpfStatus(
    double SootGrams,
    double AshGrams,
    double DifferentialPressureMbar,
    double TemperatureC,
    DpfRegenerationState State,
    double KmSinceRegeneration,
    int Regenerations,
    double LoadPercent);

/// <summary>Ergebnis einer Anforderung der Zwangsregeneration.</summary>
public sealed record DpfRequestResult(bool Accepted, IReadOnlyList<string> Blockers);
