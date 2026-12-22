using System.Globalization;
using E46.Core.Tuning;

namespace E46.Core.Vehicles;

/// <summary>Baureihen-Familie (bestimmt Bezeichnungen der Steuergeräte und verfügbare Funktionen).</summary>
public enum VehicleFamily
{
    /// <summary>E46 (1998–2006): K-Line, DS2/KWP2000, SIA-Serviceanzeige.</summary>
    E46,

    /// <summary>E90/E91/E92/E93 (2005–2013): ab 03/2007 D-CAN, CBS, IBS.</summary>
    E9x,

    /// <summary>F-Baureihen (F01–F13, 2008–2018): D-CAN/ENET, CBS, IBS.</summary>
    F0x,

    /// <summary>VW-Konzern Plattform PQ34 (Golf 4, Bora, Leon 1M, A3 8L): K-Line, KWP1281/KWP2000, Messwertblöcke.</summary>
    Pq34,

    /// <summary>VW-Konzern Plattform PQ35 (Golf 5/6, A3 8P, Leon 1P): Diagnose über CAN (TP2.0 bzw. UDS).</summary>
    Pq35,
}

/// <summary>Kraftstoffart des Motors.</summary>
public enum FuelKind
{
    Diesel,
    Petrol,
}

/// <summary>Einspritzsystem.</summary>
public enum InjectionSystem
{
    /// <summary>Common-Rail-Diesel.</summary>
    CommonRail,

    /// <summary>Pumpe-Düse (PD): je Zylinder ein Element, kein Rail.</summary>
    UnitInjector,

    /// <summary>Benzin-Direkteinspritzung mit Hochdruckpumpe.</summary>
    GasolineDirect,
}

/// <summary>Diagnoseleitung am OBD-Stecker.</summary>
public enum DiagnosticLine
{
    /// <summary>K-Line (Pin 7, bei BMW bis 2007 zusätzlich Pin 8).</summary>
    KLine,

    /// <summary>CAN (Pin 6 und 14).</summary>
    Can,

    /// <summary>CAN oder Ethernet (ENET, Pin 3/11/12/13).</summary>
    CanOrEthernet,
}

/// <summary>Angetriebene Achse (Traktion beim Beschleunigen).</summary>
public enum DrivenAxle
{
    Rear,
    Front,
}

/// <summary>Wie das K+DCAN-Kabel für ein Fahrzeug eingestellt und angeschlossen wird.</summary>
/// <param name="Line">Diagnoseleitung des Fahrzeugs.</param>
/// <param name="Protocols">Protokolle, z. B. „DS2 und KWP2000“.</param>
/// <param name="BridgePins7And8">Kippschalter auf „K-Line“ (Pin 7 und 8 verbunden) statt „D-CAN“ (getrennt).</param>
/// <param name="ObdSocket">Wo die OBD-Buchse sitzt.</param>
/// <param name="Note">Besonderheit dieses Fahrzeugs am K+DCAN-Kabel.</param>
public sealed record DiagnosticConnection(
    DiagnosticLine Line,
    string Protocols,
    bool BridgePins7And8,
    string ObdSocket,
    string Note)
{
    /// <summary>Kurzname der Diagnoseleitung.</summary>
    public string LineName => Line switch
    {
        DiagnosticLine.KLine => "K-Line",
        DiagnosticLine.Can => "D-CAN",
        _ => "D-CAN oder Ethernet",
    };

    /// <summary>Beschriftung der richtigen Schalterstellung.</summary>
    public string SwitchPosition => BridgePins7And8 ? "K-Line (Pin 7+8 gebrückt)" : "D-CAN (Pin 7+8 nicht gebrückt)";
}

/// <summary>Batterietyp.</summary>
public enum BatteryType
{
    /// <summary>Nassbatterie (Blei-Säure).</summary>
    LeadAcid,

    /// <summary>AGM (Vlies).</summary>
    Agm,
}

/// <summary>Motordaten (Herstellerangaben gerundet, Modellwerte für den Simulator).</summary>
public sealed record EngineSpec(
    string Code,
    string Description,
    int Cylinders,
    double DisplacementCc,
    int PowerPs,
    int PowerAtRpm,
    int TorqueNm,
    string TorqueRange,
    double IdleRpm,
    double MaxRpm,
    double RailDesignBar,
    double RailPumpMaxBar,
    double BoostCapabilityHpa,
    double BoostSpoolRpm,
    string Charger,
    bool HasDpf,
    string EcuName)
{
    public FuelKind Fuel { get; init; } = FuelKind.Diesel;

    public InjectionSystem Injection { get; init; } = InjectionSystem.CommonRail;

    /// <summary>Kurzbezeichnung des Motorsteuergeräts in Texten: DDE (BMW Diesel), DME (BMW Benzin), MSG (VAG).</summary>
    public string EcuKind { get; init; } = "DDE";

    /// <summary>Wirkungsgradfaktor des Motormodells (Abstimmung auf die Werksangabe).</summary>
    public double EfficiencyFactor { get; init; } = 1.0;

    /// <summary>Zulässige Abgastemperatur vor Turbine im Dauerbetrieb [°C] (Benziner halten mehr aus als Diesel).</summary>
    public double ExhaustLimitC { get; init; } = 850;

    public bool IsPetrol => Fuel == FuelKind.Petrol;

    public bool IsUnitInjector => Injection == InjectionSystem.UnitInjector;

    /// <summary>Leerlaufregelung kann Zylinder in mg/Hub abgleichen (Diesel); Benziner in % Gemischkorrektur.</summary>
    public string InjectorCorrectionUnit => IsPetrol ? "%" : "mg/Hub";

    /// <summary>Hubraum eines Zylinders in m³.</summary>
    public double CylinderVolume => DisplacementCc / Cylinders * 1e-6;

    public string Summary => string.Create(CultureInfo.GetCultureInfo("de-DE"), $"{Code} · {DisplacementCc / 1000:0.0} l · {PowerPs} PS / {TorqueNm} Nm");
}

/// <summary>Antriebsstrang und Fahrwiderstand.</summary>
public sealed record DrivetrainSpec(
    string Gearbox,
    bool Automatic,
    IReadOnlyList<double> GearRatios,
    double FinalDrive,
    double WheelRadius,
    double MassKg,
    double DragArea,
    int DynoGear,
    double ClutchTorqueNm)
{
    public DrivenAxle DrivenAxle { get; init; } = DrivenAxle.Rear;

    /// <summary>Zugkraftunterbrechung beim Schalten unter Volllast [s].</summary>
    public double ShiftSeconds { get; init; } = Automatic ? 0.12 : 0.40;
}

/// <summary>Starterbatterie und Energiemanagement.</summary>
/// <param name="CapacityAh">Serienkapazität.</param>
/// <param name="Type">Serientyp.</param>
/// <param name="HasIbs">Intelligenter Batteriesensor vorhanden: Batteriewechsel muss registriert werden.</param>
/// <param name="AllowedCapacities">Kapazitäten, die das Energiemanagement kennt.</param>
public sealed record BatterySpec(int CapacityAh, BatteryType Type, bool HasIbs, IReadOnlyList<int> AllowedCapacities);

/// <summary>Ein Fahrzeug, das die App kennt (Simulator und – soweit unterstützt – echtes Fahrzeug).</summary>
public sealed record VehicleSpec
{
    public required string Id { get; init; }

    /// <summary>z. B. „BMW E46 320cd“.</summary>
    public required string Name { get; init; }

    /// <summary>z. B. „E46 320cd“.</summary>
    public required string ShortName { get; init; }

    public required int Year { get; init; }

    /// <summary>Karosserie (Coupé, Touring, Gran Coupé).</summary>
    public required string Body { get; init; }

    public required VehicleFamily Family { get; init; }

    public required EngineSpec Engine { get; init; }

    public required DrivetrainSpec Drivetrain { get; init; }

    public required BatterySpec Battery { get; init; }

    /// <summary>Eingebettetes Fahrzeugprofil (Steuergeräte, Messwerte).</summary>
    public required string ProfileResource { get; init; }

    /// <summary>Seriendatenstand der DDE (Volllastkennlinien, Modell).</summary>
    public required TuneMap StockTune { get; init; }

    /// <summary>Fahrgestellnummer des virtuellen Fahrzeugs (Simulator).</summary>
    public required string SimulatorVin { get; init; }

    /// <summary>Kilometerstand des virtuellen Fahrzeugs beim Start.</summary>
    public double SimulatorOdometerKm { get; init; } = 150_000;

    /// <summary>Tankinhalt (Nennvolumen) in Litern.</summary>
    public double FuelTankLiters { get; init; } = 63;

    /// <summary>Software-Kennung des simulierten Motorsteuergeräts (in den Test-Maps geprüft).</summary>
    public required string SimSoftwareIdent { get; init; }

    /// <summary>Diagnoseanschluss und Kabeleinstellung (Verbindungsassistent).</summary>
    public required DiagnosticConnection Connection { get; init; }

    /// <summary>Echtes Fahrzeug über das K+DCAN-Kabel (K-Line) lesbar.</summary>
    public bool RealVehicleSupported { get; init; }

    /// <summary>Warum das echte Fahrzeug (noch) nicht unterstützt wird.</summary>
    public string RealVehicleNote { get; init; } = string.Empty;

    /// <summary>Fahrzeug des VW-Konzerns (VW, Audi, Seat, Škoda).</summary>
    public bool IsVag => Family is VehicleFamily.Pq34 or VehicleFamily.Pq35;

    /// <summary>Serviceanzeige: CBS (zustandsabhängig, BMW ab E9x) statt fester Intervalle.</summary>
    public bool HasCbs => Family is VehicleFamily.E9x or VehicleFamily.F0x;

    /// <summary>Name der Serviceanzeige: CBS, SIA (E46) oder WIV (VAG LongLife).</summary>
    public string ServiceSystem => HasCbs ? "CBS" : IsVag ? "WIV" : "SIA";

    /// <summary>Kurzname des Lichtmoduls (Rolle LSZ).</summary>
    public string LightModuleName => Family switch
    {
        VehicleFamily.E46 => "LSZ",
        VehicleFamily.E9x => "FRM2",
        VehicleFamily.F0x => "FRM3",
        _ => "BNS",
    };

    /// <summary>Kurzname der Zugangsberechtigung (Rolle EWS; wird nur gelesen).</summary>
    public string AccessModuleName => Family switch
    {
        VehicleFamily.E46 => "EWS",
        VehicleFamily.E9x or VehicleFamily.F0x => "CAS",
        _ => "WFS",
    };

    /// <summary>Kurzname der Fahrgestellnummer, wie ihn die Steuergeräte speichern (letzte 7 Zeichen).</summary>
    public string ShortVin => SimulatorVin[^7..];

    public override string ToString() => Name;
}
