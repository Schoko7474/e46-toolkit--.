using TrackCore.Core.Faults;
using TrackCore.Core.Tuning;
using TrackCore.Core.Vehicles;

namespace TrackCore.Simulator;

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

    /// <summary>Volllastbeschleunigung auf der Straße mit automatischem Hochschalten (Performance-Timer).</summary>
    Sprint,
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
/// Physikalisch vereinfachtes, aber in sich stimmiges Modell eines Turbomotors (Standard: M47TU,
/// 2,0 l, 150 PS; über <see cref="SimulatorOptions.Vehicle"/> alle Motoren aus dem Fahrzeugkatalog).
/// Diesel (Common-Rail und Pumpe-Düse): Drehmomentbegrenzer, Rauchbegrenzer, VNT-Lader, AGR, Ruß.
/// Benziner (Direkteinspritzung): Luftmenge führt über Drosselklappe und Lader, λ ≈ 1 mit
/// Volllastanreicherung, Klopfregelung. Dazu Antriebsstrang (Gänge, Fahrzeugmasse, Traktion, Prüfstand),
/// Mengenabgleich je Zylinder, typische Defekte und die Eigendiagnose des Motorsteuergeräts
/// (Fehlerspeicher, Notlauf). Kein Ersatz für echte Messwerte: Es dient dazu, Abläufe,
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

    /// <summary>Abgasgegendruck nach der Turbine in hPa.</summary>
    public const string Backpressure = "exh_bp";

    /// <summary>Zündwinkel (Benziner) in °KW vor OT.</summary>
    public const string IgnitionAngle = "ign_angle";

    /// <summary>Zündwinkelrücknahme der Klopfregelung (Benziner) in °KW.</summary>
    public const string KnockRetard = "knock";

    /// <summary>Gemischkorrektur langfristig (Benziner) in %.</summary>
    public const string FuelTrim = "fuel_trim";

    /// <summary>Einspritz-/Förderbeginn in °KW vor OT.</summary>
    public const string InjectionStart = "inj_start";

    /// <summary>Einspritz-/Förderdauer in °KW.</summary>
    public const string InjectionDuration = "inj_dur";

    /// <summary>Synchronwinkel Nockenwelle zu Kurbelwelle (Pumpe-Düse) in °KW.</summary>
    public const string SyncAngle = "sync_angle";

    /// <summary>Tastverhältnis AGR-Ventil in %.</summary>
    public const string EgrDuty = "egr_duty";

    /// <summary>Tastverhältnis Ladedruckregelung (N75 / VNT-Steller) in %.</summary>
    public const string BoostDuty = "boost_duty";

    /// <summary>Fahrerwunschmenge in mg/Hub.</summary>
    public const string DriverDemand = "q_driver";

    /// <summary>Drehmomentbegrenzung in mg/Hub.</summary>
    public const string TorqueLimitQuantity = "q_limit";

    /// <summary>Rauchbegrenzung in mg/Hub.</summary>
    public const string SmokeLimitQuantity = "q_smoke";

    /// <summary>Glühanlage: 1 = Vorglühen aktiv.</summary>
    public const string GlowActive = "glow";

    /// <summary>Höchste Zylinderzahl, für die es Zylindersignale gibt.</summary>
    public const int MaxCylinders = 6;

    private static readonly string[] CorrectionIds = [.. Enumerable.Range(1, MaxCylinders).Select(i => $"inj_corr_{i}")];
    private static readonly string[] SmoothnessIds = [.. Enumerable.Range(1, MaxCylinders).Select(i => $"smooth_{i}")];
    private static readonly string[] SwitchTimeIds = [.. Enumerable.Range(1, MaxCylinders).Select(i => $"pd_dev_{i}")];

    /// <summary>Mengenkorrektur des Leerlaufreglers je Zylinder (Diesel: mg/Hub, Benziner: %). Zylinder ab 1.</summary>
    public static string CorrectionSignal(int cylinder) => CorrectionIds[cylinder - 1];

    /// <summary>Laufruhe: Drehzahlabweichung je Zylinder in 1/min. Zylinder ab 1.</summary>
    public static string SmoothnessSignal(int cylinder) => SmoothnessIds[cylinder - 1];

    /// <summary>Pumpe-Düse: Schaltzeitabweichung des Magnetventils in µs. Zylinder ab 1.</summary>
    public static string SwitchTimeSignal(int cylinder) => SwitchTimeIds[cylinder - 1];

    /// <summary>Rußbeladung, ab der die DDE selbst eine Regeneration anfordert (g).</summary>
    public const double DpfRegenThreshold = 24;

    /// <summary>Kühlmitteltemperatur, die eine Zwangsregeneration mindestens verlangt (°C).</summary>
    public const double DpfMinCoolant = 75;

    /// <summary>Wirkungsgrad des Antriebsstrangs vom Motor zum Rad.</summary>
    public const double DrivelineEfficiency = 0.92;

    private const double DynoInertia = 6.0;
    private const double VolumetricEfficiency = 0.85;
    private const double PetrolVolumetricEfficiency = 0.92;
    private const double FuelEnergyPerMg = EnginePhysics.FuelEnergyPerMg;

    /// <summary>Verzögerung beim Ausrollen ohne Antrieb (Fahrer bremst sanft), m/s².</summary>
    private const double CoastBrake = 1.2;

    /// <summary>Auslaufen der Prüfstandsrollen ohne Antrieb, m/s².</summary>
    private const double RollerCoastDown = 2.5;

    private const double StepSeconds = 0.01;
    private const double MaxCatchUpSeconds = 10;
    private const double FreeRevPeriod = 8;
    private const double DynoPeriod = 22;

    /// <summary>Abgasgegendruck nach der Turbine bei Nennleistung in hPa: Serie mit Katalysator, Downpipe mit Sportkat.</summary>
    private const double StockPipeHpa = 190;
    private const double DownpipeHpa = 70;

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
    private RaceHardware _hardware = RaceHardware.Stock;
    private readonly VehicleSpec _vehicle;
    private readonly IReadOnlyList<double> _ratios;
    private readonly double _finalDrive;
    private readonly double _wheelRadius;
    private readonly double _mass;
    private readonly double _cylinderVolume;
    private readonly double _cylinderFactor;
    private readonly double _engineInertia;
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
    private double _shiftTimer;
    private double _knock;
    private double _fuelTrim;
    private double _driverQ;
    private double _smokeQ;
    private readonly bool _petrol;
    private readonly bool _unitInjector;
    private readonly double _stoich;
    private readonly double _volumetricEfficiency;
    private readonly double _idleRail;
    private readonly double _pullEndRpm;
    private readonly double _shiftRpm;
    private readonly double _displacement;
    private readonly int _cylinders;
    private readonly double[] _wear;       // eingebauter Verschleiß je Zylinder (mg/Hub bzw. %)
    private readonly double[] _correction; // Mengenkorrektur des Leerlaufreglers
    private readonly IReadOnlyDictionary<SimFault, SimFaultInfo> _faultInfo;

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
        _idleRpm = engine.IdleRpm;
        _maxRpm = engine.MaxRpm;
        _dynoGear = Math.Clamp(drive.DynoGear, 1, _ratios.Count);
        _tune = _vehicle.StockTune;
        _exhaustReferenceQ = 0.68 * _vehicle.StockTune.TorqueLimiter.Max;
        _boostReferenceQ = 45 * _vehicle.StockTune.TorqueLimiter.Max / 61.5;
        _petrol = engine.IsPetrol;
        _unitInjector = engine.IsUnitInjector;
        _stoich = _petrol ? EnginePhysics.PetrolStoichiometry : EnginePhysics.DieselStoichiometry;
        _volumetricEfficiency = engine.VolumetricEfficiency ?? (_petrol ? PetrolVolumetricEfficiency : VolumetricEfficiency);
        _idleRail = _petrol ? 45 : 230;
        _displacement = engine.DisplacementCc * 1e-6;
        _cylinders = Math.Min(engine.Cylinders, MaxCylinders);
        _pullEndRpm = _vehicle.StockTune.RevLimitRpm - 350;
        _shiftRpm = Math.Min(_vehicle.StockTune.RevLimitRpm - 120, engine.PowerAtRpm * 1.12);
        _wear = [.. NaturalSpread.Take(_cylinders).Select(v => _petrol ? v * 3 : v)];
        _correction = new double[_cylinders];
        for (var i = 0; i < _cylinders; i++)
        {
            _correction[i] = _wear[i] - _wear.Average();
        }

        _faultInfo = SimFaultCatalog.For(_vehicle).ToDictionary(f => f.Fault);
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
            _railAct = _railSet = _petrol ? 50 : 280;
            _egt = _petrol ? 420 : 180;
            if (_petrol)
            {
                _boostAct = _boostSet = 330;
                _mafAct = _mafSet = 120;
            }
        }

        _lastTimestamp = _time.GetTimestamp();
    }

    /// <summary>Normale Streuung neuwertiger Injektoren (mg/Hub, Diesel).</summary>
    private static readonly double[] NaturalSpread = [0.32, -0.48, 0.41, -0.22, 0.27, -0.30];

    public static IReadOnlyList<string> Signals { get; } =
    [
        Rpm, InjectionQuantity, Pedal, Coolant, IntakeAir, FuelTemperature, BatteryVoltage, BoostSetpoint,
        BoostActual, AirMassSetpoint, AirMassActual, AtmosphericPressure, RailSetpoint, RailActual, Speed,
        OutsideTemperature, FuelLevel, OilTemperature, ExhaustTemperature, Torque, Power, Soot, Lambda,
        GearSignal, LoadSignal, DpfSoot, DpfAsh, DpfPressure, DpfTemperature, DpfRegeneration, DpfDistance,
        IgnitionAngle, KnockRetard, FuelTrim, InjectionStart, InjectionDuration, SyncAngle, EgrDuty, BoostDuty,
        DriverDemand, TorqueLimitQuantity, SmokeLimitQuantity, GlowActive, Backpressure,
        .. CorrectionIds, .. SmoothnessIds, .. SwitchTimeIds,
    ];

    /// <summary>Das simulierte Fahrzeug (Motor, Antrieb, Batterie).</summary>
    public VehicleSpec Vehicle => _vehicle;

    /// <summary>Übersetzungen der Gänge.</summary>
    public IReadOnlyList<double> GearRatios => _ratios;

    /// <summary>Gang, in dem der Prüfstand fährt.</summary>
    public int DynoGear => _dynoGear;

    /// <summary>Kraftstoffverbrauch in l/h bei Einspritzmenge (mg/Hub) und Drehzahl.</summary>
    public double FuelRateLph(double milligramsPerStroke, double rpm) =>
        milligramsPerStroke * _vehicle.Engine.Cylinders / 2 * rpm * 60 / 1e6 / (_petrol ? 0.745 : 0.835);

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
                _shiftTimer = 0;
                if (value == EngineScenario.Sprint)
                {
                    _autoGear = LaunchGear();
                }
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

    /// <summary>Hardware-Setup des virtuellen Prüfstands (nur freigegebene Fahrzeuge, sonst Serienzustand).</summary>
    public RaceHardware Hardware
    {
        get => Read(() => _hardware);
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Write(() =>
            {
                _hardware = value.For(_vehicle);
                if (_hardware.Downpipe)
                {
                    _dpfState = DpfRegenerationState.Off;
                }
            });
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

    /// <summary>Drehzahl, bei der im Szenario <see cref="EngineScenario.Sprint"/> hochgeschaltet wird.</summary>
    public double ShiftRpm => _shiftRpm;

    /// <summary>
    /// Verschlissenen Injektor bzw. PD-Element nachbilden: Mindermenge eines Zylinders (Diesel mg/Hub, Benziner %),
    /// die der Leerlaufregler ausgleichen muss. 0 = Neuzustand.
    /// </summary>
    public void SetInjectorWear(int cylinder, double amount) => Write(() =>
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cylinder, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cylinder, _cylinders);
        var natural = NaturalSpread[cylinder - 1] * (_petrol ? 3 : 1);
        _wear[cylinder - 1] = natural + amount;
    });

    /// <summary>Alle Injektoren wieder im Neuzustand.</summary>
    public void ResetInjectorWear() => Write(() =>
    {
        for (var i = 0; i < _cylinders; i++)
        {
            _wear[i] = NaturalSpread[i] * (_petrol ? 3 : 1);
        }
    });

    /// <summary>
    /// Eingriff der Stellgliedprüfung (Kennungen aus <see cref="WorkshopCatalog"/>, Tastverhältnis in 0,01 %). Gilt, bis das
    /// Stellglied zurückgegeben wird oder die Diagnosesitzung endet. false = Bedingungen nicht erfüllt.
    /// </summary>
    public bool TryControlActuator(byte lid, int value) => Control(lid == PumpLid && IsRunningLocked, () => _actuators[lid] = value);

    /// <summary>Zylinder abschalten (ab 1); 0 = alle Zylinder wieder an.</summary>
    public bool TryCutCylinder(int cylinder) => cylinder == 0
        ? Control(false, () => _cutCylinder = 0)
        : Control(!IsRunningLocked || cylinder > _cylinders, () => _cutCylinder = cylinder);

    public int ActuatorValue(byte lid) => Read(() => _actuators.GetValueOrDefault(lid));

    public void ReleaseActuator(byte lid) => Write(() => _actuators.Remove(lid));

    public void ReleaseActuators() => Write(() =>
    {
        _actuators.Clear();
        _cutCylinder = 0;
    });

    private const byte PumpLid = 0xC3;
    private const byte FanLid = 0xC7;
    private const byte BoostLid = 0xC6;
    private const byte EgrLid = 0xC2;
    private readonly Dictionary<byte, int> _actuators = [];
    private int _cutCylinder;

    private bool IsRunningLocked => _scenario != EngineScenario.IgnitionOn;

    private bool Control(bool refused, Action apply)
    {
        lock (_gate)
        {
            CatchUp();
            if (refused || _vehicleSpeed > 0.5 || (IsRunningLocked && _rpm > _idleRpm + 600))
            {
                return false;
            }

            apply();
            return true;
        }
    }

    /// <summary>Ausfall eines Zylinders im Leerlauf: Ein verschlissener Zylinder trägt weniger bei und fehlt weniger.</summary>
    private double CutCylinderDrop()
    {
        if (_cutCylinder == 0)
        {
            return 0;
        }

        var mean = Enumerable.Range(0, _cylinders).Average(EffectiveWear);
        var weak = Math.Clamp((EffectiveWear(_cutCylinder - 1) - mean) / (_petrol ? 16 : 5), 0, 0.75);
        return 480.0 / _cylinders * (1 - weak);
    }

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
        var info = FaultInfo(fault);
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

    /// <summary>Beschreibung eines Defekts, passend zum Fahrzeug (Titel, Fehlercode).</summary>
    public SimFaultInfo FaultInfo(SimFault fault) =>
        _faultInfo.TryGetValue(fault, out var info)
            ? info
            : throw new ArgumentException($"{fault} gibt es am {_vehicle.ShortName} ({_vehicle.Engine.Code}) nicht.", nameof(fault));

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

    /// <summary>
    /// Simulationszeit [s], Geschwindigkeit [km/h] und Gang im selben Augenblick und ohne Messrauschen –
    /// für die Zeitmessung (Performance-Timer).
    /// </summary>
    public (double Time, double SpeedKmh, int Gear) Motion()
    {
        lock (_gate)
        {
            CatchUp();
            return (_simTime, _vehicleSpeed * 3.6, _scenario is EngineScenario.Drive or EngineScenario.Sprint ? _autoGear : _gear);
        }
    }

    /// <summary>Fahrzeug steht sofort (Startaufstellung für den Performance-Timer), Motor im Leerlauf.</summary>
    public void PlaceAtStandstill() => Write(() =>
    {
        _scenario = EngineScenario.Idle;
        _scenarioTime = 0;
        _loadMode = LoadMode.Neutral;
        _manualPedal = 0;
        _targetSpeed = null;
        _vehicleSpeed = 0;
        _shiftTimer = 0;
        _rpm = _idleRpm;

        // Auch der Lader steht wieder im Leerlauf. Sonst bliebe nach einem Lauf der volle Ladedruck stehen und das
        // Steuergerät meldete Überladung (P0234).
        _boostAct = _boostSet = _petrol ? Math.Min(_boostAct, 330) : Math.Min(_boostAct, _patm + 15);
        _railAct = _railSet = _petrol ? 50 : 280;
    });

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
                    < 14 => (100.0, 1300 + ((phase - 4) * (_pullEndRpm - 1300) / 10)),
                    < 17 => (0.0, Math.Max(1300, _pullEndRpm - ((phase - 14) * _pullEndRpm / 4))),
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

            case EngineScenario.Sprint:
                load = LoadMode.Road;
                pedalTarget = 100;
                SprintShift(dt);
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
        var lambdaTarget = _petrol ? PetrolLambdaTarget() : _tune.SmokeLambdaMin;
        var smokeLimit = mafMeasured / (_stoich * lambdaTarget);
        var airDemand = 0.0;
        double injTarget = 0;
        if (running)
        {
            var idleTarget = _dpfState == DpfRegenerationState.Active && _vehicleSpeed < 0.5 ? _idleRpm + 350 : _idleRpm - CutCylinderDrop();
            var idleError = idleTarget - _rpm;
            _idleIntegral = Math.Clamp(_idleIntegral + (idleError * dt * 0.01), -3, 6);
            var idleQ = Math.Clamp(4.5 + (idleError * 0.03) + _idleIntegral, 0, 18);
            var driverQ = _pedal / 100 * torqueLimit;
            var demand = Math.Max(driverQ, idleQ);
            if ((_pedal < 1 && _rpm > Math.Max(1100, _idleRpm + 300)) || (_shiftTimer > 0 && !_vehicle.Drivetrain.Automatic))
            {
                demand = 0; // Schubabschaltung bzw. Gaswegnahme beim Schalten
            }

            if (load == LoadMode.Road && _vehicle.Drivetrain.SpeedLimiterKmh is { } limit && !_hardware.SpeedLimiterRemoved)
            {
                demand *= Math.Clamp((limit - (_vehicleSpeed * 3.6)) / 2, 0, 1);
            }

            _driverQ = driverQ;
            _smokeQ = smokeLimit;
            airDemand = Math.Max(demand, _shiftTimer > 0 ? driverQ : 0) * _stoich * lambdaTarget; // Drosselklappe hält beim Schalten offen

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
            _driverQ = 0;
            _smokeQ = 0;
        }

        _injq += (Math.Max(0, injTarget) - _injq) * Lag(dt, 0.04);

        // 3. Drehmoment
        var lambdaNow = LambdaNow();
        UpdateKnock(dt, running, lambdaNow);
        var burned = _petrol ? Math.Pow(Math.Min(1, lambdaNow), 0.85) : 1 - (0.6 * Math.Pow(Math.Max(0, 1.25 - lambdaNow), 2));
        var eta = (_petrol ? EnginePhysics.PetrolEfficiency(_rpm) * (1 - (0.006 * _knock)) : EnginePhysics.DieselEfficiency(_rpm)) * _vehicle.Engine.EfficiencyFactor * burned * MisfireFactor();

        // Hardware-Setup: weniger Gegendruck heißt weniger Ausschiebearbeit und weniger Restgas im Zylinder.
        var relief = running ? ExhaustRelief() : 0;
        eta *= 1 + (0.065 * relief / 1000);
        if (_hardware.SwirlFlapsRemoved)
        {
            // Ohne Drall verbrennt das Gemisch unten herum schlechter, oben strömt mehr Luft durch.
            eta *= 1 - (0.02 * Math.Clamp((2000 - _rpm) / 500, 0, 1)) + (0.006 * Math.Clamp((_rpm - 2800) / 1000, 0, 1));
        }

        var indicated = EnginePhysics.IndicatedTorque(_injq, _vehicle.Engine.Cylinders, eta);
        var friction = EnginePhysics.Friction(_rpm, _vehicle.Engine.DisplacementCc) - (relief * 100 * _displacement / (4 * Math.PI));
        if (_petrol && running)
        {
            friction += Math.Max(0, _patm - _boostAct) * 100 * _displacement / (4 * Math.PI); // Drosselverluste
        }

        _torque = indicated - friction;

        // 4. Drehzahl und Fahrzeug
        UpdateDrivetrain(dt, running, load, brake, brakeRpm);
        UpdateWheels(dt);

        // 5. Ladedruck (absolut, hPa)
        var engineLoad = Math.Clamp(_injq / Math.Max(1, _tune.TorqueLimiter.At(_rpm)), 0, 1.3);
        if (running && _petrol)
        {
            // Benziner: Saugrohrdruck folgt dem Luftbedarf (Drosselklappe), darüber lädt der Turbo auf.
            var needed = airDemand / (_volumetricEfficiency * _cylinderVolume * 1e6) * 287 * (_iat + 273.15) / 100;
            _boostSet = Math.Clamp(needed, 190, _tune.BoostTarget.At(_rpm));
            if (limp)
            {
                _boostSet = Math.Min(_boostSet, _patm + 100);
            }
        }
        else if (running)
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
        // Freier Abgasweg: mehr Druckgefälle an der Turbine, der Lader läuft früher und schneller hoch.
        var spoolRpm = engineSpec.BoostSpoolRpm - (_hardware.Downpipe ? engineSpec.HasDpf ? 130 : 80 : 0);
        var capability = engineSpec.BoostCapabilityHpa * Math.Clamp((_rpm - spoolRpm) / (_petrol ? 900 : 1150), 0, 1) *
                         Math.Clamp(Math.Pow(_injq / _boostReferenceQ, 0.8), 0, 1.15);
        if (Has(SimFault.VntVacuumLeak))
        {
            capability *= 0.3;
        }

        if (Has(SimFault.ChargePipeLeak))
        {
            capability *= _petrol ? 0.3 : 0.35; // Benziner: kleiner Lader kann das Leck nicht ausgleichen
        }

        var wanted = _boostSet - _patm;
        if (Has(SimFault.VntSticking) && running && (!_petrol || wanted > 0))
        {
            wanted += 420 * Math.Clamp(engineLoad, 0, 1); // Leitschaufeln bzw. Wastegate regeln nicht ab
        }

        double boostTarget;
        double boostLag;
        if (_petrol && running)
        {
            boostTarget = wanted <= 0 ? _patm + wanted : _patm + Math.Min(wanted, capability);
            boostLag = Math.Min(_boostAct, boostTarget) < _patm - 5 ? 0.08 : boostTarget > _boostAct ? 0.4 : 0.25;
        }
        else
        {
            boostTarget = running ? _patm + Math.Min(Math.Max(0, wanted), capability) : _patm;
            boostLag = boostTarget > _boostAct ? 0.7 : 0.4;
        }

        if (running && _actuators.TryGetValue(BoostLid, out var vane) && !Has(SimFault.VntVacuumLeak) && !Has(SimFault.VntSticking))
        {
            boostTarget += 0.006 * vane; // Leitschaufeln schließen: im Leerlauf nur ein paar Zehn hPa
        }

        if (_shiftTimer > 0 && boostTarget < _boostAct)
        {
            boostLag = 1.2; // kurze Zugkraftunterbrechung: Lader dreht weiter
        }

        if (_hardware.Downpipe && boostTarget > _boostAct)
        {
            boostLag *= 0.75;
        }

        _boostAct += (boostTarget - _boostAct) * Lag(dt, boostLag);

        // 6. Luft, AGR
        var normalEgr = running && !_petrol && _rpm < 3200 && !_hardware.EgrClosed
            ? Math.Clamp(0.32 * (1 - (engineLoad / 0.55)), 0, 0.32)
            : 0;
        _egr = Has(SimFault.EgrStuckOpen) && running && !_hardware.EgrClosed ? Math.Max(normalEgr, 0.24) : normalEgr;
        if (running && _actuators.TryGetValue(EgrLid, out var valve) && !Has(SimFault.EgrStuckOpen))
        {
            _egr = 0.45 * valve / 10_000;
        }

        var chargeKelvin = _iat + 273.15;
        var filling = _volumetricEfficiency * (_hardware.SwirlFlapsRemoved ? 1 + (0.025 * Math.Clamp((_rpm - 2800) / 1000, 0, 1)) : 1);
        var freshAir = filling * (_boostAct * 100 / (287 * chargeKelvin)) * _cylinderVolume * 1e6;
        var airTarget = running ? freshAir * (1 - _egr) : 0;
        _mafAct += (airTarget - _mafAct) * Lag(dt, _petrol ? 0.05 : 0.15);
        var setAir = _volumetricEfficiency * (_boostSet * 100 / (287 * chargeKelvin)) * _cylinderVolume * 1e6;
        _mafSet = running ? setAir * (1 - normalEgr) : 0;

        // 7. Raildruck (bar)
        if (running)
        {
            var full = _tune.RailTarget.At(_rpm);
            var railShare = Math.Pow(Math.Clamp(engineLoad, 0, 1), 0.8);
            _railSet = _idleRail + ((full - _idleRail) * railShare) + (_rpm * (_petrol ? 0.004 : 0.03) * (1 - railShare));
            var pumpLimit = engineSpec.RailPumpMaxBar;
            if (Has(SimFault.FuelFilterClogged))
            {
                pumpLimit = _petrol
                    ? Math.Max(45, engineSpec.RailPumpMaxBar - (_injq * _rpm * 0.0009 * _cylinderFactor))
                    : Math.Max(250, (engineSpec.RailPumpMaxBar - 150) - (_injq * _rpm * 0.0075 * _cylinderFactor));
            }

            var railTarget = Math.Min(_railSet, pumpLimit);
            if (Has(SimFault.RailRegulator))
            {
                railTarget = _railSet + ((250 + (80 * Math.Sin(2 * Math.PI * 1.4 * _simTime))) * (_petrol ? 0.16 : 1));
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
        if (running && _petrol && _injq > 0.3)
        {
            // λ < 1: nur der mit Luft verbrannte Teil heizt, überschüssiger Kraftstoff kühlt; Spätzündung (Klopfregelung) heizt.
            var share = (0.31 + (0.055 * _rpm / 7000)) * (1 - (0.45 * Math.Exp(-_rpm * _injq / 28_000)));
            var heat = Math.Min(_injq, _mafAct / _stoich) * FuelEnergyPerMg * share;
            var mass = (_mafAct + _injq) * 1.15e-3;
            egtTarget = _iat + (heat / Math.Max(1e-3, mass)) + 40 + (0.01 * _rpm) - (650 * Math.Max(0, 1 - LambdaNow())) + (11 * _knock);
        }
        else if (running && _injq > 0.3)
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

        egtTarget -= relief * (_petrol ? 0.2 : 0.13); // weniger Restgas, das Abgas strömt schneller ab
        _egt += (egtTarget - _egt) * Lag(dt, running ? 1.2 : 30);

        // 8b. Dieselpartikelfilter
        if (engineSpec.HasDpf && !_hardware.Downpipe)
        {
            UpdateDpf(dt, running, engineLoad);
        }

        // 8c. Leerlaufregler: Mengenabgleich je Zylinder, Gemischadaption
        UpdateCylinderBalance(dt, running);

        // 9. Verbrauch, Kilometer
        var fuelMgPerSecond = _injq * engineSpec.Cylinders / 2 * _rpm / 60; // Viertakt: jeder Zylinder jede zweite Umdrehung
        _fuelLevel = Math.Max(0, _fuelLevel - (fuelMgPerSecond * dt / 1e6 / (_petrol ? 0.745 : 0.835)));
        _odometerKm += _vehicleSpeed * dt / 1000;
        if (engineSpec.HasDpf)
        {
            _dpfKm += _vehicleSpeed * dt / 1000;
        }

        // 10. Eigendiagnose des Motorsteuergeräts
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
                    var brakeTorque = (10 + (230 * Math.Pow(_rpm / (_petrol ? 6200 : 4500), 2))) * (_vehicle.Engine.TorqueNm / 330.0);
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

                var gear = _scenario is EngineScenario.Drive or EngineScenario.Sprint ? _autoGear : _gear;
                var ratio = _ratios[gear - 1] * _finalDrive;
                var coupledRpm = _vehicleSpeed / _wheelRadius * ratio * 60 / (2 * Math.PI);
                var slipRpm = _idleRpm + 200 + (_pedal * (_scenario == EngineScenario.Sprint ? _petrol ? 22 : 12 : _petrol ? 11 : 8));
                if (_shiftTimer > 0)
                {
                    // Schalten unter Volllast: Handschalter unterbrechen die Zugkraft, Wandlerautomaten kaum.
                    _clutchSlipping = true;
                    _rpm += (Math.Max(coupledRpm, _idleRpm) - _rpm) * Lag(dt, 0.12);
                    var pull = _vehicle.Drivetrain.Automatic ? Math.Max(0, _torque) * 0.7 * ratio * DrivelineEfficiency / _wheelRadius : 0;
                    _vehicleSpeed = Math.Max(0, _vehicleSpeed + ((Math.Min(pull, TractionLimit()) - resistance) / _mass * dt));
                }
                else if (coupledRpm >= slipRpm || (coupledRpm >= 900 && _pedal < 5))
                {
                    _clutchSlipping = false;
                    var wheelForce = _torque * ratio * DrivelineEfficiency / _wheelRadius;
                    var effectiveMass = _mass + (_engineInertia * Math.Pow(ratio / _wheelRadius, 2));
                    // Mehr als die Reifen übertragen geht nicht (die Motorträgheit steckt dann im Radschlupf).
                    var acceleration = Math.Min((wheelForce - resistance) / effectiveMass, (TractionLimit() - resistance) / _mass);
                    _vehicleSpeed = Math.Max(0, _vehicleSpeed + (acceleration * dt));
                    _rpm = _vehicleSpeed / _wheelRadius * ratio * 60 / (2 * Math.PI);
                }
                else
                {
                    // Kupplung schleift (Anfahren) bzw. Fahrzeug steht und Fahrer kuppelt aus.
                    _clutchSlipping = _pedal >= 5;
                    var target = _pedal >= 5 ? slipRpm : _idleRpm;
                    _rpm += (target - _rpm) * Lag(dt, 0.3);
                    var transmitted = _clutchSlipping ? Math.Max(0, _torque) * 0.9 : 0;
                    var wheelForce = Math.Min(transmitted * ratio * DrivelineEfficiency / _wheelRadius, TractionLimit());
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
        if (rpm > (_petrol ? 2700 : 2300) && _autoGear < _ratios.Count)
        {
            _autoGear++;
        }
        else if (rpm < (_petrol ? 1250 : 1100) && _autoGear > 1 && _vehicleSpeed > 1)
        {
            _autoGear--;
        }
        else if (_vehicleSpeed < 0.5)
        {
            _autoGear = 1;
        }

        return pedal;
    }

    /// <summary>Niedrigster Gang, der bei der aktuellen Geschwindigkeit noch Drehzahlreserve hat.</summary>
    private int LaunchGear()
    {
        for (var gear = 1; gear <= _ratios.Count; gear++)
        {
            var rpm = _vehicleSpeed / _wheelRadius * _ratios[gear - 1] * _finalDrive * 60 / (2 * Math.PI);
            if (rpm < _shiftRpm * 0.85)
            {
                return gear;
            }
        }

        return _ratios.Count;
    }

    /// <summary>Hochschalten im Sprint: kurz über der Nennleistungsdrehzahl.</summary>
    private void SprintShift(double dt)
    {
        if (_shiftTimer > 0)
        {
            _shiftTimer = Math.Max(0, _shiftTimer - dt);
            return;
        }

        if (_rpm >= _shiftRpm && !_clutchSlipping && _autoGear < _ratios.Count)
        {
            _autoGear++;
            _shiftTimer = _vehicle.Drivetrain.ShiftSeconds;
        }
    }

    /// <summary>Übertragbare Antriebskraft (μ ≈ 0,95, trockener Asphalt) mit dynamischer Achslastverlagerung.</summary>
    private double TractionLimit()
    {
        const double mu = 0.95;
        var share = _vehicle.Drivetrain.DrivenAxle == DrivenAxle.Rear
            ? mu * 0.50 / (1 - (mu * 0.20))
            : mu * 0.61 / (1 + (mu * 0.20));
        return _mass * 9.81 * share;
    }

    private double LambdaNow() => _injq > 0.5 ? Math.Min(9.99, _mafAct / (_stoich * _injq)) : 9.99;

    /// <summary>Benziner: λ = 1 bei Teillast, Anreicherung bis zum Kennlinienwert bei Volllast und Drehzahl.</summary>
    private double PetrolLambdaTarget()
    {
        var load = Math.Clamp((_pedal - 65) / 30, 0, 1);
        var rpm = Math.Clamp((_rpm - 1500) / 2500, 0.35, 1);
        return 1 - ((1 - _tune.SmokeLambdaMin) * load * rpm);
    }

    /// <summary>Klopfregelung: mehr Ladedruck als Serie, heiße Ansaugluft und mageres Gemisch kosten Zündwinkel.</summary>
    private void UpdateKnock(double dt, bool running, double lambda)
    {
        if (!_petrol)
        {
            return;
        }

        var target = 0.0;
        if (running && _boostAct > _patm + 50)
        {
            var stock = _vehicle.StockTune.BoostTarget.At(_rpm);
            target = (Math.Max(0, (_boostAct / stock) - 1) * 24)
                     + (Math.Max(0, _iat - 48) * 0.07)
                     + (Math.Max(0, Math.Min(1.05, lambda) - 0.93) * 30 * Math.Clamp((_boostAct - _patm) / 400, 0, 1));
        }

        if (Has(SimFault.KnockSensor) && running)
        {
            target = Math.Max(target, 8); // Sicherheitszündwinkel ohne Klopfsignal
        }

        _knock += (Math.Clamp(target, 0, 15) - _knock) * Lag(dt, 0.3);
    }

    /// <summary>Drehmomentverlust durch einzelne schlecht arbeitende Zylinder.</summary>
    private double MisfireFactor()
    {
        var factor = 1.0;
        if (Has(SimFault.InjectorCylinder3))
        {
            factor *= _petrol ? 1 - (0.35 / _cylinders) : 0.97;
        }

        if (Has(SimFault.IgnitionCoilCylinder2))
        {
            factor *= 1 - (0.85 / _cylinders);
        }

        if (Has(SimFault.CamshaftTiming))
        {
            factor *= 0.95;
        }

        return factor;
    }

    /// <summary>
    /// Leerlaufregler: gleicht im Leerlauf die Mengen der Zylinder an (Laufruheregelung). Oberhalb davon
    /// bleiben die gelernten Werte stehen. Begrenzung wie im Steuergerät: ±5 mg/Hub bzw. ±25 %.
    /// </summary>
    private void UpdateCylinderBalance(double dt, bool running)
    {
        var limit = _petrol ? 25.0 : 5.0;
        if (running && _rpm < _idleRpm + 450 && _pedal < 6)
        {
            var mean = Enumerable.Range(0, _cylinders).Average(EffectiveWear);
            var cold = _petrol ? 1 : 1 + (0.25 * Math.Clamp((60 - _coolant) / 60, 0, 1)); // kalt streuen Diesel stärker
            for (var i = 0; i < _cylinders; i++)
            {
                var target = Math.Clamp((EffectiveWear(i) - mean) * cold, -limit, limit);
                _correction[i] += (target - _correction[i]) * Lag(dt, 2.5);
            }
        }

        var trim = Has(SimFault.CrankcaseVentLeak) ? 18.0 : Has(SimFault.MafDrift) ? 14.0 : 1.4;
        if (running && _petrol)
        {
            _fuelTrim += (trim - _fuelTrim) * Lag(dt, 6);
        }
    }

    /// <summary>Verschleiß eines Zylinders (Index ab 0) einschließlich eingebauter Defekte.</summary>
    private double EffectiveWear(int index) =>
        _wear[index] + (index == 2 && Has(SimFault.InjectorCylinder3) ? _petrol ? 17 : 4.9 : 0);

    /// <summary>Laufunruhe eines Zylinders in 1/min (Restabweichung nach dem Abgleich).</summary>
    private double Smoothness(int index)
    {
        if (_scenario == EngineScenario.IgnitionOn)
        {
            return 0;
        }

        var mean = Enumerable.Range(0, _cylinders).Average(EffectiveWear);
        var unit = _petrol ? 1.0 / 3 : 1.0;
        var need = (EffectiveWear(index) - mean) * unit;
        var rest = need - (_correction[index] * unit);
        var rough = -((rest * 6) + (need * 1.6));
        if (index == 1 && Has(SimFault.IgnitionCoilCylinder2))
        {
            rough -= 38;
        }

        if (index == 1 && Has(SimFault.GlowPlugCylinder2) && _coolant < 30 && _runTime < 90)
        {
            rough -= 14;
        }

        return rough * Math.Clamp(1.4 - (_rpm / 3500), 0.2, 1);
    }

    /// <summary>Pumpe-Düse: Abweichung des Schaltzeitpunkts (Magnetventil) in µs.</summary>
    private double SwitchTimeDeviation(int index)
    {
        if (!_unitInjector || _scenario == EngineScenario.IgnitionOn)
        {
            return 0;
        }

        return _wear[index] * 18 + (index == 2 && Has(SimFault.InjectorCylinder3) ? 118 : 0);
    }

    private void RunMonitors(double dt, bool running)
    {
        var load = Math.Clamp(_injq / Math.Max(1, _tune.TorqueLimiter.At(_rpm)), 0, 1.3);
        var charged = !_petrol || _boostSet > _patm + 150;
        Monitor("P0299", (running && charged && load > (_petrol ? 0.35 : 0.55) && _rpm > 1700 && _boostAct < _boostSet - (_petrol ? 180 : 300)) || Latched(SimFault.VntVacuumLeak) || Latched(SimFault.ChargePipeLeak), 2.0, dt);
        Monitor("P0234", (running && ((_boostAct > _patm + 50 && _boostAct > _boostSet + 250) || _boostAct > _tune.BoostLimitHpa)) || Latched(SimFault.VntSticking), 1.0, dt);
        Monitor("P0101", (running && Has(SimFault.MafDrift) && _rpm > 1200) || Latched(SimFault.MafDrift), 3.0, dt);
        Monitor("P0128", (running && Has(SimFault.ThermostatStuckOpen) && _runTime > 15) || Latched(SimFault.ThermostatStuckOpen), 1.0, dt);
        Monitor("P0562", (running && Has(SimFault.AlternatorWeak)) || Latched(SimFault.AlternatorWeak), 5.0, dt);
        if (!_unitInjector)
        {
            var (low, high) = _petrol ? (28.0, 25.0) : (200.0, 150.0);
            Monitor("P0087", (running && _railAct < _railSet - low) || Latched(SimFault.FuelFilterClogged), 1.5, dt);
            Monitor("P0088", (running && _railAct > _railSet + high) || Latched(SimFault.RailRegulator), 1.0, dt);
        }

        if (_petrol)
        {
            Monitor("P0303", (running && Has(SimFault.InjectorCylinder3)) || Latched(SimFault.InjectorCylinder3), 4.0, dt);
            Monitor("P0302", (running && Has(SimFault.IgnitionCoilCylinder2)) || Latched(SimFault.IgnitionCoilCylinder2), 3.0, dt);
            Monitor("P0327", (running && Has(SimFault.KnockSensor)) || Latched(SimFault.KnockSensor), 3.0, dt);
            Monitor("P0016", (running && Has(SimFault.CamshaftTiming)) || Latched(SimFault.CamshaftTiming), 4.0, dt);
            Monitor("P0171", (running && Has(SimFault.CrankcaseVentLeak)) || Latched(SimFault.CrankcaseVentLeak), 5.0, dt);
            return;
        }

        Monitor("P0402", (running && Has(SimFault.EgrStuckOpen)) || Latched(SimFault.EgrStuckOpen), 3.0, dt);
        Monitor("P0269", (running && Has(SimFault.InjectorCylinder3)) || Latched(SimFault.InjectorCylinder3), 4.0, dt);
        Monitor("P0672", Has(SimFault.GlowPlugCylinder2), 2.0, dt);
        Monitor("P0670", Has(SimFault.GlowControlUnit), 2.0, dt);
        Monitor("P2008", (running && Has(SimFault.SwirlFlapActuator)) || Latched(SimFault.SwirlFlapActuator), 2.0, dt);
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
            return Math.Max(11.8, 12.45 - Math.Min(0.4, _ignitionTime * 0.0005)) - (_actuators.GetValueOrDefault(FanLid) * 0.0001);
        }

        var fan = _actuators.GetValueOrDefault(FanLid) * 0.00006; // Lüfter zieht das Bordnetz sichtbar herunter
        return (Has(SimFault.AlternatorWeak) ? Math.Max(11.0, 11.7 - Math.Min(0.5, _runTime * 0.002)) : 14.05) - fan;
    }

    private Dictionary<string, double> BuildSnapshot()
    {
        var running = _scenario != EngineScenario.IgnitionOn;
        var rough = running && _rpm < 1200 &&
                    (Has(SimFault.InjectorCylinder3) || Has(SimFault.IgnitionCoilCylinder2) || Has(SimFault.CamshaftTiming) ||
                     ((Has(SimFault.GlowPlugCylinder2) || Has(SimFault.GlowControlUnit)) && _coolant < 30 && _runTime < 90))
            ? 30 * Math.Sin(2 * Math.PI * 2.7 * _simTime)
            : 0;
        var lambda = LambdaNow();
        var soot = _petrol
            ? 0.02
            : _injq > 1
            ? Math.Min(10, 0.12 + (4.0 * Math.Exp(-(lambda - 1.0) / 0.12)) + (Has(SimFault.InjectorCylinder3) ? 0.25 : 0))
            : 0.05;
        var power = Math.Max(0, _torque) * _rpm / 9549.3 * 1.35962;
        var gear = _scenario switch
        {
            EngineScenario.Drive or EngineScenario.Sprint => _autoGear,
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

        var torqueLimit = _tune.TorqueLimiter.At(_rpm);
        var loadShare = Math.Clamp(_injq / Math.Max(1, torqueLimit), 0, 1);
        var snapshot = new Dictionary<string, double>(StringComparer.Ordinal)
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
            [LoadSignal] = loadShare * 100,
            [DpfSoot] = _dpfSoot,
            [DpfAsh] = _dpfAsh,
            [DpfPressure] = DpfDifferentialPressure() + (running && _vehicle.Engine.HasDpf ? Noise(0.6) : 0),
            [DpfTemperature] = _vehicle.Engine.HasDpf ? _dpfTemp : 0,
            [DpfRegeneration] = (int)_dpfState,
            [DpfDistance] = Math.Min(1000, _dpfKm),
            [Backpressure] = running ? BackpressureNow() : 0,
            [IgnitionAngle] = _petrol && running ? 8 + (_rpm / 7000 * 18) - (loadShare * 9) - _knock : 0,
            [KnockRetard] = _knock,
            [FuelTrim] = _fuelTrim,
            [InjectionStart] = running && _injq > 0.5 ? 1.5 + (_rpm / 4000 * 14) + (loadShare * 2) : 0,
            [InjectionDuration] = running ? _injq * (0.14 + (_rpm / 4000 * 0.16)) + (_injq > 0.5 ? 1.8 : 0) : 0,
            [SyncAngle] = _unitInjector && running ? -0.6 + Noise(0.05) : 0,
            [EgrDuty] = running && !_petrol ? 5 + (_egr / 0.32 * 75) : 0,
            [BoostDuty] = running ? Math.Clamp(92 - (loadShare * 48) + (Math.Max(0, _boostSet - _boostAct) * 0.03), 5, 95) : 0,
            [DriverDemand] = _driverQ,
            [TorqueLimitQuantity] = running ? torqueLimit * (IsLimp() ? 0.6 : 1) : 0,
            [SmokeLimitQuantity] = Math.Min(_smokeQ, 120),
            [GlowActive] = !_petrol && _coolant < 50 && (_scenario == EngineScenario.IgnitionOn ? _ignitionTime < 6 : _runTime < 20) ? 1 : 0,
        };
        for (var i = 0; i < _cylinders; i++)
        {
            var noise = _petrol ? 0.25 : 0.05;
            snapshot[CorrectionIds[i]] = running ? _correction[i] + Noise(noise) : 0;
            snapshot[SmoothnessIds[i]] = running ? Smoothness(i) + Noise(0.7) : 0;
            snapshot[SwitchTimeIds[i]] = SwitchTimeDeviation(i) + (_unitInjector && running ? Noise(3) : 0);
        }

        return snapshot;
    }

    private void UpdateDpf(double dt, bool running, double engineLoad)
    {
        // Rußeintrag: abhängig von Menge, Lambda (Rauch) und Drehzahl; Teil verbrennt passiv ab ~350 °C.
        var lambda = LambdaNow();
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

    private double DpfDifferentialPressure() => _hardware.Downpipe ? 0 : FilterPressure();

    /// <summary>Gegendruck der Abgasanlage ohne Partikelfilter: wächst mit dem Quadrat des Abgasstroms.</summary>
    private double PipePressure(double atRatedPower)
    {
        var flow = _rpm / 120 * _vehicle.Engine.Cylinders * _mafAct * 1e-6; // kg/s
        var share = flow / (_vehicle.Engine.PowerPs * (_petrol ? 0.00075 : 0.00088));
        return atRatedPower * Math.Min(share * share, 2.5);
    }

    private double BackpressureNow() => _scenario == EngineScenario.IgnitionOn
        ? 0
        : _hardware.Downpipe ? PipePressure(DownpipeHpa) : PipePressure(StockPipeHpa) + FilterPressure();

    /// <summary>Um so viel hPa ist der Gegendruck niedriger als mit der Serienanlage (0 = Serie).</summary>
    private double ExhaustRelief() => _hardware.Downpipe ? PipePressure(StockPipeHpa - DownpipeHpa) + FilterPressure() : 0;

    private double FilterPressure()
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

        if (_hardware.Downpipe)
        {
            reasons.Add("Im Hardware-Setup des Prüfstands ist kein Partikelfilter eingebaut. Zurück auf Serie stellen.");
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

    /// <summary>Fahrwiderstand (Rollen + Luft) in N.</summary>
    private double RoadResistance(double speed) => RoadResistance(_vehicle, speed);

    /// <summary>Fahrwiderstand (Rollen + Luft) in N bei einer Geschwindigkeit in m/s.</summary>
    public static double RoadResistance(VehicleSpec vehicle, double speed)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return speed < 0.05 ? 0 : (vehicle.Drivetrain.MassKg * 9.81 * 0.012) + (0.5 * 1.2 * vehicle.Drivetrain.DragArea * speed * speed);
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
