using E46.Core.Tuning;

namespace E46.Core.Vehicles;

/// <summary>
/// Die Fahrzeuge der App. Motor- und Antriebsdaten sind Herstellerangaben (gerundet) bzw.
/// plausible Modellwerte; die Kennlinien sind Modell-Datenstände für Simulator und Prüfstand,
/// keine ausgelesenen Originaldaten.
/// </summary>
public static class VehicleCatalog
{
    // Steht vor den Fahrzeugen: Statische Initialisierer laufen in Textreihenfolge.
    private static readonly DiagnosticConnection E9xConnection = new(
        DiagnosticLine.Can,
        "KWP2000/UDS über D-CAN (500 kBaud, ab 03/2007)",
        BridgePins7And8: false,
        ObdSocket: "Fahrerfußraum links unter dem Armaturenbrett, hinter einer Klappe.",
        Note: "Ab 03/2007 läuft die Diagnose über D-CAN (Pin 6 und 14). Mit gebrückten Pins 7 und 8 bleibt das Fahrzeug stumm.");

    /// <summary>BMW E46 320cd Coupé, Baujahr 2004, M47TU (M47D20TÜ) 150 PS / 330 Nm, 5-Gang.</summary>
    public static VehicleSpec E46Coupe320cd { get; } = new()
    {
        Id = "e46-320cd",
        GenerationId = "e46",
        ModelName = "320cd Coupé",
        YearFrom = 2003,
        YearTo = 2006,
        IsTuningModel = true,
        TuningYear = 2004,
        Name = "BMW E46 320cd (2004)",
        ShortName = "E46 320cd",
        Year = 2004,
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
        SimSoftwareIdent = "1037SIM001",
        Connection = new DiagnosticConnection(
            DiagnosticLine.KLine,
            "DS2 (9600 Baud) und KWP2000 (10400 Baud, Fast-Init)",
            BridgePins7And8: true,
            ObdSocket: "Fahrerfußraum links unter dem Armaturenbrett, hinter einer Klappe (Drehverschluss).",
            Note: "Motorsteuergerät und Karosserie-Steuergeräte liegen auf zwei K-Lines (Pin 7 und Pin 8). Ohne Brücke antwortet nur ein Teil der Steuergeräte."),
        SimulatorVin = "WBABW51060JZ46320",
        SimulatorOdometerKm = 187_452,
        FuelTankLiters = 63,
        RealVehicleSupported = true,
    };

    /// <summary>BMW E91 318d Touring, Baujahr 2007, N47D20 143 PS / 300 Nm, 6-Gang, DPF.</summary>
    public static VehicleSpec E91Touring318d { get; } = new()
    {
        Id = "e91-318d",
        GenerationId = "e91",
        ModelName = "318d",
        YearFrom = 2007,
        YearTo = 2012,
        IsTuningModel = true,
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
        SimSoftwareIdent = "1037SIM047",
        Connection = E9xConnection,
        SimulatorVin = "WBAUT71070A918318",
        SimulatorOdometerKm = 214_380,
        FuelTankLiters = 51,
    };

    /// <summary>BMW F06 640d Gran Coupé, Baujahr 2013, N57D30 TOP (Biturbo) 313 PS / 630 Nm, 8-Gang-Automatik, DPF.</summary>
    public static VehicleSpec F06GranCoupe640d { get; } = new()
    {
        Id = "f06-640d",
        GenerationId = "f06",
        ModelName = "640d",
        YearFrom = 2012,
        YearTo = 2018,
        IsTuningModel = true,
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
            ClutchTorqueNm: 720)
        {
            SpeedLimiterKmh = 250,
        },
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
        SimSoftwareIdent = "1037SIM057",
        Connection = new DiagnosticConnection(
            DiagnosticLine.CanOrEthernet,
            "UDS über D-CAN oder Ethernet (ENET)",
            BridgePins7And8: false,
            ObdSocket: "Fahrerfußraum links unter dem Armaturenbrett.",
            Note: "Für die F-Baureihe ist ein ENET-Kabel (OBD auf Netzwerkbuchse) die bessere Wahl; über D-CAN geht nur ein Teil der Diagnose."),
        SimulatorVin = "WBA6B21020D640313",
        SimulatorOdometerKm = 126_905,
        FuelTankLiters = 70,
    };

    /// <summary>BMW E46 330d, Baujahr 2004, M57TÜ (M57D30TÜ) 204 PS / 410 Nm, 6-Gang.</summary>
    public static VehicleSpec E46Sedan330d { get; } = new()
    {
        Id = "e46-330d",
        GenerationId = "e46",
        ModelName = "330d",
        YearFrom = 2003,
        YearTo = 2006,
        IsTuningModel = true,
        Name = "BMW E46 330d (2004)",
        ShortName = "E46 330d",
        Year = 2004,
        Body = "Limousine",
        Family = VehicleFamily.E46,
        Engine = new EngineSpec(
            Code: "M57TU",
            Description: "M57TÜD30, 3,0 l Reihensechszylinder-Diesel, VNT-Lader, Common-Rail (1600 bar)",
            Cylinders: 6,
            DisplacementCc: 2993,
            PowerPs: 204,
            PowerAtRpm: 4000,
            TorqueNm: 410,
            TorqueRange: "1500–3250 1/min",
            IdleRpm: 750,
            MaxRpm: 5200,
            RailDesignBar: 1600,
            RailPumpMaxBar: 1850,
            BoostCapabilityHpa: 2300,
            BoostSpoolRpm: 750,
            Charger: "VNT-Lader (Garrett GT2260V)",
            HasDpf: false,
            EcuName: "DDE 5.0 (Bosch EDC16C1)"),
        Drivetrain = new DrivetrainSpec(
            Gearbox: "6-Gang-Schaltgetriebe",
            Automatic: false,
            GearRatios: [5.08, 2.80, 1.78, 1.26, 1.00, 0.83],
            FinalDrive: 2.47,
            WheelRadius: 0.316,
            MassKg: 1565,
            DragArea: 0.63,
            DynoGear: 5,
            ClutchTorqueNm: 520),
        Battery = new BatterySpec(90, BatteryType.LeadAcid, HasIbs: false, AllowedCapacities: [80, 90, 95, 100]),
        ProfileResource = "E46.Core.Profiles.e46_m57tu.json",
        StockTune = new TuneMap(
            "Serie (M57TU 204 PS)",
            new RpmCurve(TuneMap.Ids.TorqueLimiter, "Drehmomentbegrenzer (max. Menge)", "mg/Hub", [31, 43, 51, 51, 51, 51, 52, 53, 50.7, 42, 34]),
            new RpmCurve(TuneMap.Ids.BoostTarget, "Ladedruck-Soll Volllast (absolut)", "hPa", [1150, 1550, 2000, 2250, 2320, 2350, 2350, 2330, 2300, 2180, 2080]),
            new RpmCurve(TuneMap.Ids.RailTarget, "Raildruck-Soll Volllast", "bar", [700, 900, 1100, 1300, 1450, 1550, 1600, 1600, 1600, 1600, 1550]),
            smokeLambdaMin: 1.20,
            boostLimitHpa: 2600,
            revLimitRpm: 4750),
        SimSoftwareIdent = "1037SIM157",
        Connection = new DiagnosticConnection(
            DiagnosticLine.KLine,
            "DS2 (9600 Baud) und KWP2000 (10400 Baud, Fast-Init)",
            BridgePins7And8: true,
            ObdSocket: "Fahrerfußraum links unter dem Armaturenbrett, hinter einer Klappe (Drehverschluss).",
            Note: "Motorsteuergerät und Karosserie-Steuergeräte liegen auf zwei K-Lines (Pin 7 und Pin 8). Ohne Brücke antwortet nur ein Teil der Steuergeräte."),
        SimulatorVin = "WBAET91040NJ46330",
        SimulatorOdometerKm = 243_118,
        FuelTankLiters = 63,
        RealVehicleSupported = true,
    };

    /// <summary>BMW E90 335i, Baujahr 2007, N54B30 Biturbo-Benziner 306 PS / 400 Nm, 6-Gang.</summary>
    public static VehicleSpec E90Sedan335i { get; } = new()
    {
        Id = "e90-335i",
        GenerationId = "e90",
        ModelName = "335i",
        YearFrom = 2006,
        YearTo = 2010,
        IsTuningModel = true,
        Name = "BMW E90 335i (2007)",
        ShortName = "E90 335i",
        Year = 2007,
        Body = "Limousine (gleiche Technik im E92 Coupé)",
        Family = VehicleFamily.E9x,
        Engine = new EngineSpec(
            Code: "N54",
            Description: "N54B30, 3,0 l Reihensechszylinder-Benziner, zwei parallele Turbolader, Piezo-Direkteinspritzung (200 bar)",
            Cylinders: 6,
            DisplacementCc: 2979,
            PowerPs: 306,
            PowerAtRpm: 5800,
            TorqueNm: 400,
            TorqueRange: "1300–5000 1/min",
            IdleRpm: 680,
            MaxRpm: 7300,
            RailDesignBar: 200,
            RailPumpMaxBar: 230,
            BoostCapabilityHpa: 1500,
            BoostSpoolRpm: 600,
            Charger: "zwei Turbolader (Mitsubishi TD03, parallel)",
            HasDpf: false,
            EcuName: "MSD80 (Siemens/Continental)")
        {
            Fuel = FuelKind.Petrol,
            Injection = InjectionSystem.GasolineDirect,
            EcuKind = "DME",
            ExhaustLimitC = 980,
        },
        Drivetrain = new DrivetrainSpec(
            Gearbox: "6-Gang-Schaltgetriebe",
            Automatic: false,
            GearRatios: [4.06, 2.40, 1.58, 1.19, 1.00, 0.87],
            FinalDrive: 3.08,
            WheelRadius: 0.321,
            MassKg: 1615,
            DragArea: 0.65,
            DynoGear: 5,
            ClutchTorqueNm: 550)
        {
            SpeedLimiterKmh = 250,
        },
        Battery = new BatterySpec(90, BatteryType.Agm, HasIbs: true, AllowedCapacities: [70, 80, 90, 105]),
        ProfileResource = "E46.Core.Profiles.e90_n54.json",
        StockTune = new TuneMap(
            "Serie (N54 306 PS)",
            new RpmCurve(TuneMap.Ids.TorqueLimiter, "Lastbegrenzung (max. Einspritzmenge)", "mg/Hub", [44, 67, 66, 65.5, 65.5, 67, 69, 71.5, 69.5, 64, 56], TuneMap.PetrolRpmAxis),
            new RpmCurve(TuneMap.Ids.BoostTarget, "Ladedruck-Soll Volllast (absolut)", "hPa", [1200, 1860, 1840, 1800, 1750, 1750, 1760, 1810, 1755, 1620, 1420], TuneMap.PetrolRpmAxis),
            new RpmCurve(TuneMap.Ids.RailTarget, "Raildruck-Soll Volllast", "bar", [100, 130, 150, 170, 185, 200, 200, 200, 200, 200, 200], TuneMap.PetrolRpmAxis),
            smokeLambdaMin: 0.88,
            boostLimitHpa: 2150,
            revLimitRpm: 7000),
        SimSoftwareIdent = "1037SIM054",
        Connection = E9xConnection,
        SimulatorVin = "WBAVB71060VN33530",
        SimulatorOdometerKm = 138_260,
        FuelTankLiters = 61,
    };

    /// <summary>VW Golf 4 / Bora / Seat Leon 1.9 TDI, Baujahr 2003, ARL (Pumpe-Düse) 150 PS / 320 Nm, 6-Gang.</summary>
    public static VehicleSpec Golf4TdiArl { get; } = new()
    {
        Id = "golf4-19tdi-arl",
        GenerationId = "golf4",
        ModelName = "1.9 TDI (150 PS)",
        YearFrom = 2000,
        YearTo = 2003,
        IsTuningModel = true,
        Name = "VW Golf 4 1.9 TDI ARL (2003)",
        ShortName = "Golf 4 1.9 TDI",
        Year = 2003,
        Body = "Schrägheck (gleiche Technik in Bora und Seat Leon)",
        Family = VehicleFamily.Pq34,
        Engine = new EngineSpec(
            Code: "ARL",
            Description: "ARL, 1,9 l Vierzylinder-Diesel, VNT-Lader, Pumpe-Düse (bis 2050 bar)",
            Cylinders: 4,
            DisplacementCc: 1896,
            PowerPs: 150,
            PowerAtRpm: 4000,
            TorqueNm: 320,
            TorqueRange: "1900 1/min",
            IdleRpm: 900,
            MaxRpm: 5200,
            RailDesignBar: 2050,
            RailPumpMaxBar: 2250,
            BoostCapabilityHpa: 2300,
            BoostSpoolRpm: 820,
            Charger: "VNT-Lader (Garrett GT1749VB)",
            HasDpf: false,
            EcuName: "Bosch EDC15P+")
        {
            Injection = InjectionSystem.UnitInjector,
            EcuKind = "MSG",
        },
        Drivetrain = new DrivetrainSpec(
            Gearbox: "6-Gang-Schaltgetriebe (02M)",
            Automatic: false,
            GearRatios: [3.77, 2.09, 1.32, 0.98, 0.78, 0.65],
            FinalDrive: 3.45,
            WheelRadius: 0.312,
            MassKg: 1360,
            DragArea: 0.66,
            DynoGear: 4,
            ClutchTorqueNm: 400)
        {
            DrivenAxle = DrivenAxle.Front,
        },
        Battery = new BatterySpec(70, BatteryType.LeadAcid, HasIbs: false, AllowedCapacities: [61, 70, 72, 80]),
        ProfileResource = "E46.Core.Profiles.golf4_arl.json",
        StockTune = new TuneMap(
            "Serie (ARL 150 PS)",
            new RpmCurve(TuneMap.Ids.TorqueLimiter, "Drehmomentbegrenzer (max. Menge)", "mg/Hub", [32, 42, 52, 58.5, 58.8, 58, 57.8, 57, 55, 45, 35]),
            new RpmCurve(TuneMap.Ids.BoostTarget, "Ladedruck-Soll Volllast (absolut)", "hPa", [1150, 1500, 2000, 2350, 2420, 2420, 2400, 2370, 2320, 2200, 2100]),
            new RpmCurve(TuneMap.Ids.RailTarget, "PD-Einspritzdruck Volllast", "bar", [700, 900, 1100, 1300, 1450, 1650, 1820, 1950, 2050, 2050, 2050]),
            smokeLambdaMin: 1.20,
            boostLimitHpa: 2650,
            revLimitRpm: 4750),
        SimSoftwareIdent = "1037SIM019",
        Connection = new DiagnosticConnection(
            DiagnosticLine.KLine,
            "KWP1281 (5-Baud-Init) und KWP2000",
            BridgePins7And8: true,
            ObdSocket: "Mittelkonsole unter der Radio-/Klimablende bzw. im Fahrerfußraum, Abdeckung nach unten ziehen.",
            Note: "VW nutzt nur die K-Line auf Pin 7. Die Schalterstellung K-Line ist richtig, die Brücke zu Pin 8 stört nicht."),
        SimulatorVin = "WVWZZZ1JZ3W319150",
        SimulatorOdometerKm = 268_940,
        FuelTankLiters = 55,
    };

    /// <summary>VW Golf 5 / Audi A3 2.0 TDI, Baujahr 2006, BKD (Pumpe-Düse, 16V) 140 PS / 320 Nm, 6-Gang.</summary>
    public static VehicleSpec Golf5TdiBkd { get; } = new()
    {
        Id = "golf5-20tdi-bkd",
        GenerationId = "golf5",
        ModelName = "2.0 TDI",
        YearFrom = 2003,
        YearTo = 2009,
        IsTuningModel = true,
        Name = "VW Golf 5 2.0 TDI BKD (2006)",
        ShortName = "Golf 5 2.0 TDI",
        Year = 2006,
        Body = "Schrägheck (gleiche Technik im Audi A3 8P)",
        Family = VehicleFamily.Pq35,
        Engine = new EngineSpec(
            Code: "BKD",
            Description: "BKD, 2,0 l Vierzylinder-Diesel 16V, VNT-Lader, Pumpe-Düse (bis 2050 bar)",
            Cylinders: 4,
            DisplacementCc: 1968,
            PowerPs: 140,
            PowerAtRpm: 4000,
            TorqueNm: 320,
            TorqueRange: "1750–2500 1/min",
            IdleRpm: 830,
            MaxRpm: 5200,
            RailDesignBar: 2050,
            RailPumpMaxBar: 2250,
            BoostCapabilityHpa: 2250,
            BoostSpoolRpm: 780,
            Charger: "VNT-Lader (Garrett GT1749V)",
            HasDpf: false,
            EcuName: "Bosch EDC16U1 / EDC16U34")
        {
            Injection = InjectionSystem.UnitInjector,
            EcuKind = "MSG",
        },
        Drivetrain = new DrivetrainSpec(
            Gearbox: "6-Gang-Schaltgetriebe (02Q)",
            Automatic: false,
            GearRatios: [3.77, 2.09, 1.32, 0.98, 0.79, 0.66],
            FinalDrive: 3.45,
            WheelRadius: 0.316,
            MassKg: 1415,
            DragArea: 0.70,
            DynoGear: 4,
            ClutchTorqueNm: 400)
        {
            DrivenAxle = DrivenAxle.Front,
        },
        Battery = new BatterySpec(72, BatteryType.LeadAcid, HasIbs: false, AllowedCapacities: [61, 68, 72, 80]),
        ProfileResource = "E46.Core.Profiles.golf5_bkd.json",
        StockTune = new TuneMap(
            "Serie (BKD 140 PS)",
            new RpmCurve(TuneMap.Ids.TorqueLimiter, "Drehmomentbegrenzer (max. Menge)", "mg/Hub", [32, 42, 53, 59, 59, 59, 58, 55.4, 52.4, 43, 34]),
            new RpmCurve(TuneMap.Ids.BoostTarget, "Ladedruck-Soll Volllast (absolut)", "hPa", [1150, 1500, 2000, 2330, 2400, 2400, 2350, 2300, 2250, 2130, 2030]),
            new RpmCurve(TuneMap.Ids.RailTarget, "PD-Einspritzdruck Volllast", "bar", [700, 900, 1100, 1300, 1450, 1650, 1820, 1950, 2050, 2050, 2050]),
            smokeLambdaMin: 1.20,
            boostLimitHpa: 2650,
            revLimitRpm: 4750),
        SimSoftwareIdent = "1037SIM020",
        Connection = new DiagnosticConnection(
            DiagnosticLine.Can,
            "KWP2000 über CAN (TP2.0)",
            BridgePins7And8: false,
            ObdSocket: "Fahrerfußraum, links unter der Lenksäule, offen zugänglich.",
            Note: "VAG-CAN (TP2.0) kann ein K+DCAN-Kabel mit Standard-Firmware nicht: Es beherrscht auf CAN nur das BMW-Protokoll. Nötig ist ein VAG-CAN-Interface."),
        SimulatorVin = "WVWZZZ1KZ6W520140",
        SimulatorOdometerKm = 221_675,
        FuelTankLiters = 55,
    };

    /// <summary>VW Golf 6 GTI / Audi A3 2.0 TFSI, Baujahr 2010, CCZB 211 PS / 280 Nm, 6-Gang.</summary>
    public static VehicleSpec Golf6Gti { get; } = new()
    {
        Id = "golf6-gti-cczb",
        GenerationId = "golf6",
        ModelName = "2.0 TFSI GTI",
        YearFrom = 2009,
        YearTo = 2013,
        IsTuningModel = true,
        Name = "VW Golf 6 GTI 2.0 TFSI CCZB (2010)",
        ShortName = "Golf 6 GTI",
        Year = 2010,
        Body = "Schrägheck (gleiche Technik im Audi A3 8P)",
        Family = VehicleFamily.Pq35,
        Engine = new EngineSpec(
            Code: "CCZB",
            Description: "CCZB (EA888 Gen 2), 2,0 l Vierzylinder-Benziner, Turbolader, Direkteinspritzung (150 bar), Steuerkette",
            Cylinders: 4,
            DisplacementCc: 1984,
            PowerPs: 211,
            PowerAtRpm: 5700,
            TorqueNm: 280,
            TorqueRange: "1700–5200 1/min",
            IdleRpm: 720,
            MaxRpm: 7200,
            RailDesignBar: 150,
            RailPumpMaxBar: 175,
            BoostCapabilityHpa: 1700,
            BoostSpoolRpm: 750,
            Charger: "Turbolader (KKK K03)",
            HasDpf: false,
            EcuName: "Bosch MED17.5")
        {
            Fuel = FuelKind.Petrol,
            Injection = InjectionSystem.GasolineDirect,
            EcuKind = "MSG",
            ExhaustLimitC = 970,
        },
        Drivetrain = new DrivetrainSpec(
            Gearbox: "6-Gang-Schaltgetriebe (02Q)",
            Automatic: false,
            GearRatios: [3.36, 2.09, 1.47, 1.10, 0.87, 0.73],
            FinalDrive: 3.94,
            WheelRadius: 0.317,
            MassKg: 1400,
            DragArea: 0.71,
            DynoGear: 4,
            ClutchTorqueNm: 400)
        {
            DrivenAxle = DrivenAxle.Front,
        },
        Battery = new BatterySpec(60, BatteryType.LeadAcid, HasIbs: false, AllowedCapacities: [60, 61, 70, 72]),
        ProfileResource = "E46.Core.Profiles.golf6_cczb.json",
        StockTune = new TuneMap(
            "Serie (CCZB 211 PS)",
            new RpmCurve(TuneMap.Ids.TorqueLimiter, "Lastbegrenzung (max. Einspritzmenge)", "mg/Hub", [40, 64, 69.5, 68.5, 68.5, 70.5, 72.5, 75, 72, 66, 56], TuneMap.PetrolRpmAxis),
            new RpmCurve(TuneMap.Ids.BoostTarget, "Ladedruck-Soll Volllast (absolut)", "hPa", [1150, 1760, 1930, 1890, 1840, 1840, 1850, 1920, 1830, 1670, 1420], TuneMap.PetrolRpmAxis),
            new RpmCurve(TuneMap.Ids.RailTarget, "Raildruck-Soll Volllast", "bar", [70, 90, 105, 120, 130, 140, 150, 150, 150, 150, 150], TuneMap.PetrolRpmAxis),
            smokeLambdaMin: 0.88,
            boostLimitHpa: 2250,
            revLimitRpm: 6900),
        SimSoftwareIdent = "1037SIM021",
        Connection = new DiagnosticConnection(
            DiagnosticLine.Can,
            "UDS über CAN",
            BridgePins7And8: false,
            ObdSocket: "Fahrerfußraum, links unter der Lenksäule, offen zugänglich.",
            Note: "UDS am VAG-CAN kann ein K+DCAN-Kabel mit Standard-Firmware nicht: Es beherrscht auf CAN nur das BMW-Protokoll. Nötig ist ein VAG-CAN-Interface."),
        SimulatorVin = "WVWZZZ1KZAW621100",
        SimulatorOdometerKm = 104_530,
        FuelTankLiters = 55,
    };

    /// <summary>Standardfahrzeug (das Fahrzeug, für das die App ursprünglich gebaut ist).</summary>
    public static VehicleSpec Default => E46Coupe320cd;

    /// <summary>BMW E92 335i Coupé: Technik des E90 335i in der Coupé-Karosserie.</summary>
    public static VehicleSpec E92Coupe335i { get; } = E90Sedan335i with
    {
        Id = "e92-335i",
        GenerationId = "e92",
        Name = "BMW E92 335i (2007)",
        ShortName = "E92 335i",
        Body = "Coupé",
        SimulatorVin = "WBAWB71000PV92335",
        EngineBaseId = E90Sedan335i.Id,
        BodyBaseId = E90Sedan335i.Id,
    };

    /// <summary>Freigeschaltete Motorsport-/Testfahrzeuge mit Prüfstand, Test-Maps und Performance-Timer.</summary>
    public static IReadOnlyList<VehicleSpec> Unlocked { get; } =
    [
        E46Coupe320cd, E46Sedan330d, E91Touring318d, E90Sedan335i, E92Coupe335i, F06GranCoupe640d,
        Golf4TdiArl, Golf5TdiBkd, Golf6Gti,
    ];

    /// <summary>Alle Fahrzeuge: die freigeschalteten und die reinen Diagnose-, Codier- und Servicefahrzeuge.</summary>
    public static IReadOnlyList<VehicleSpec> All { get; } = [.. Unlocked, .. DiagnosticVehicles.Build()];

    public static VehicleSpec? Find(string? id) =>
        All.FirstOrDefault(v => string.Equals(v.Id, id, StringComparison.OrdinalIgnoreCase));

    public static VehicleSpec Get(string id) =>
        Find(id) ?? throw new KeyNotFoundException($"Fahrzeug '{id}' ist nicht bekannt.");
}
