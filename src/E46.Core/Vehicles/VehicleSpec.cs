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
    double ClutchTorqueNm);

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

    /// <summary>Echtes Fahrzeug über das K+DCAN-Kabel (K-Line) lesbar.</summary>
    public bool RealVehicleSupported { get; init; }

    /// <summary>Warum das echte Fahrzeug (noch) nicht unterstützt wird.</summary>
    public string RealVehicleNote { get; init; } = string.Empty;

    /// <summary>Serviceanzeige: CBS (zustandsabhängig) statt SIA.</summary>
    public bool HasCbs => Family != VehicleFamily.E46;

    /// <summary>Kurzname der Fahrgestellnummer, wie ihn die Steuergeräte speichern (letzte 7 Zeichen).</summary>
    public string ShortVin => SimulatorVin[^7..];

    public override string ToString() => Name;
}
