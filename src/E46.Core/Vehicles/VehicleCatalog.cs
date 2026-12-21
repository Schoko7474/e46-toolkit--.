using E46.Core.Tuning;

namespace E46.Core.Vehicles;

/// <summary>
/// Die Fahrzeuge der App. Motor- und Antriebsdaten sind Herstellerangaben (gerundet) bzw.
/// plausible Modellwerte; die Kennlinien sind Modell-Datenstände für Simulator und Prüfstand,
/// keine ausgelesenen Originaldaten.
/// </summary>
public static class VehicleCatalog
{
    /// <summary>BMW E46 320cd Coupé, Baujahr 2003, M47TU (M47D20TÜ) 150 PS / 330 Nm, 5-Gang.</summary>
    public static VehicleSpec E46Coupe320cd { get; } = new()
    {
        Id = "e46-320cd",
        Name = "BMW E46 320cd (2003)",
        ShortName = "E46 320cd",
        Year = 2003,
        Body = "Coupé",
        Family = VehicleFamily.E46,
        Engine = new EngineSpec(
            Code: "M47TU",
            Description: "M47D20TÜ, 2,0 l Vierzylinder-Diesel, VNT-Lader, Common-Rail (1600 bar)",
            Cylinders: 4,
            DisplacementCc: 1995,
            PowerPs: 150,
            PowerAtRpm: 4000,
            TorqueNm: 330,
            TorqueRange: "2000–2500 1/min",
            IdleRpm: 800,
            MaxRpm: 5200,
            RailDesignBar: 1600,
            RailPumpMaxBar: 1850,
            BoostCapabilityHpa: 2350,
            BoostSpoolRpm: 850,
            Charger: "VNT-Lader (Garrett GT1749V)",
            HasDpf: false,
            EcuName: "DDE 5.0 (Bosch EDC16C1)"),
        Drivetrain = new DrivetrainSpec(
            Gearbox: "5-Gang-Schaltgetriebe",
            Automatic: false,
            GearRatios: [4.23, 2.52, 1.66, 1.22, 1.00],
            FinalDrive: 2.35,
            WheelRadius: 0.316,
            MassKg: 1500,
            DragArea: 0.58,
            DynoGear: 4,
            ClutchTorqueNm: 420),
        Battery = new BatterySpec(90, BatteryType.LeadAcid, HasIbs: false, AllowedCapacities: [70, 80, 90, 100]),
        ProfileResource = "E46.Core.Profiles.e46_m47tu.json",
        StockTune = TuneMap.Stock,
        SimulatorVin = "WBABW51060JZ46320",
        SimulatorOdometerKm = 187_452,
        FuelTankLiters = 63,
        RealVehicleSupported = true,
    };

    /// <summary>BMW E91 318d Touring, Baujahr 2007, N47D20 143 PS / 300 Nm, 6-Gang, DPF.</summary>
    public static VehicleSpec E91Touring318d { get; } = new()
    {
        Id = "e91-318d",
        Name = "BMW E91 318d (2007)",
        ShortName = "E91 318d",
        Year = 2007,
        Body = "Touring",
        Family = VehicleFamily.E9x,
        Engine = new EngineSpec(
            Code: "N47",
            Description: "N47D20, 2,0 l Vierzylinder-Diesel, VNT-Lader, Common-Rail (1800 bar), Dieselpartikelfilter",
            Cylinders: 4,
            DisplacementCc: 1995,
            PowerPs: 143,
            PowerAtRpm: 4000,
            TorqueNm: 300,
            TorqueRange: "1750–3000 1/min",
            IdleRpm: 780,
            MaxRpm: 5200,
            RailDesignBar: 1800,
            RailPumpMaxBar: 2000,
            BoostCapabilityHpa: 2350,
            BoostSpoolRpm: 800,
            Charger: "VNT-Lader (Garrett GT1749V)",
            HasDpf: true,
            EcuName: "DDE 7.1 (Bosch EDC17C06)"),
        Drivetrain = new DrivetrainSpec(
            Gearbox: "6-Gang-Schaltgetriebe",
            Automatic: false,
            GearRatios: [4.11, 2.25, 1.40, 1.00, 0.80, 0.66],
            FinalDrive: 3.07,
            WheelRadius: 0.316,
            MassKg: 1580,
            DragArea: 0.66,
            DynoGear: 4,
            ClutchTorqueNm: 380),
        Battery = new BatterySpec(80, BatteryType.Agm, HasIbs: true, AllowedCapacities: [70, 80, 90]),
        ProfileResource = "E46.Core.Profiles.e91_n47.json",
        StockTune = new TuneMap(
            "Serie (N47 143 PS)",
            new RpmCurve(TuneMap.Ids.TorqueLimiter, "Drehmomentbegrenzer (max. Menge)", "mg/Hub", [30, 39.6, 51.5, 56.6, 55.8, 56.2, 57.9, 54.8, 52.6, 44.2, 39.3]),
            new RpmCurve(TuneMap.Ids.BoostTarget, "Ladedruck-Soll Volllast (absolut)", "hPa", [1150, 1500, 2000, 2350, 2450, 2480, 2480, 2450, 2400, 2280, 2200]),
            new RpmCurve(TuneMap.Ids.RailTarget, "Raildruck-Soll Volllast", "bar", [700, 900, 1150, 1400, 1550, 1700, 1800, 1800, 1800, 1800, 1750]),
            smokeLambdaMin: 1.20,
            boostLimitHpa: 2700,
            revLimitRpm: 4800),
        SimulatorVin = "WBAUT71070A918318",
        SimulatorOdometerKm = 214_380,
        FuelTankLiters = 51,
        RealVehicleSupported = false,
        RealVehicleNote = "Der E91 ab 03/2007 wird über D-CAN (UDS/KWP2000 auf CAN) diagnostiziert. Diese Version spricht am echten Fahrzeug nur K-Line (E46) – E91 läuft im Simulator.",
    };

    /// <summary>BMW F06 640d Gran Coupé, Baujahr 2013, N57D30 TOP (Biturbo) 313 PS / 630 Nm, 8-Gang-Automatik, DPF.</summary>
    public static VehicleSpec F06GranCoupe640d { get; } = new()
    {
        Id = "f06-640d",
        Name = "BMW F06 640d Gran Coupé (2013)",
        ShortName = "F06 640d",
        Year = 2013,
        Body = "Gran Coupé",
        Family = VehicleFamily.F0x,
        Engine = new EngineSpec(
            Code: "N57Z",
            Description: "N57D30 TOP, 3,0 l Reihensechszylinder-Diesel, zweistufige Aufladung (Biturbo), Piezo-Common-Rail (2000 bar), Dieselpartikelfilter",
            Cylinders: 6,
            DisplacementCc: 2993,
            PowerPs: 313,
            PowerAtRpm: 4400,
            TorqueNm: 630,
            TorqueRange: "1500–2500 1/min",
            IdleRpm: 700,
            MaxRpm: 5400,
            RailDesignBar: 2000,
            RailPumpMaxBar: 2200,
            BoostCapabilityHpa: 2650,
            BoostSpoolRpm: 700,
            Charger: "zweistufig: kleiner Hochdruck- und großer Niederdrucklader (Biturbo)",
            HasDpf: true,
            EcuName: "DDE 7.31 (Bosch EDC17CP45)"),
        Drivetrain = new DrivetrainSpec(
            Gearbox: "8-Gang-Automatik (ZF 8HP70)",
            Automatic: true,
            GearRatios: [4.71, 3.14, 2.11, 1.67, 1.29, 1.00, 0.84, 0.67],
            FinalDrive: 2.81,
            WheelRadius: 0.339,
            MassKg: 1940,
            DragArea: 0.67,
            DynoGear: 6,
            ClutchTorqueNm: 720),
        Battery = new BatterySpec(90, BatteryType.Agm, HasIbs: true, AllowedCapacities: [80, 90, 105]),
        ProfileResource = "E46.Core.Profiles.f06_n57.json",
        StockTune = new TuneMap(
            "Serie (N57Z 313 PS)",
            new RpmCurve(TuneMap.Ids.TorqueLimiter, "Drehmomentbegrenzer (max. Menge)", "mg/Hub", [54.2, 70.2, 77.7, 77.5, 76.3, 76.7, 75.4, 74.1, 71.5, 68.4, 63.4]),
            new RpmCurve(TuneMap.Ids.BoostTarget, "Ladedruck-Soll Volllast (absolut)", "hPa", [1500, 2150, 2850, 3150, 3250, 3250, 3220, 3180, 3120, 3000, 2900]),
            new RpmCurve(TuneMap.Ids.RailTarget, "Raildruck-Soll Volllast", "bar", [800, 1100, 1400, 1650, 1800, 1950, 2000, 2000, 2000, 2000, 1950]),
            smokeLambdaMin: 1.18,
            boostLimitHpa: 3550,
            revLimitRpm: 5000),
        SimulatorVin = "WBA6B21020D640313",
        SimulatorOdometerKm = 126_905,
        FuelTankLiters = 70,
        RealVehicleSupported = false,
        RealVehicleNote = "Der F06 wird über D-CAN bzw. Ethernet (ENET, UDS) diagnostiziert. Diese Version spricht am echten Fahrzeug nur K-Line (E46) – F06 läuft im Simulator.",
    };

    /// <summary>Standardfahrzeug (das Fahrzeug, für das die App ursprünglich gebaut ist).</summary>
    public static VehicleSpec Default => E46Coupe320cd;

    public static IReadOnlyList<VehicleSpec> All { get; } = [E46Coupe320cd, E91Touring318d, F06GranCoupe640d];

    public static VehicleSpec? Find(string? id) =>
        All.FirstOrDefault(v => string.Equals(v.Id, id, StringComparison.OrdinalIgnoreCase));

    public static VehicleSpec Get(string id) =>
        Find(id) ?? throw new KeyNotFoundException($"Fahrzeug '{id}' ist nicht bekannt.");
}
