using TrackCore.Core.Transport;
using TrackCore.Core.Vehicles;

namespace TrackCore.Core.Profiles;

/// <summary>Was die Erkennung am Fahrzeug festgestellt hat und das Live-Profil braucht.</summary>
/// <param name="EngineIsKwp">Motorsteuergerät spricht KWP2000 (sonst DS2). Nur für BMW an der K-Line.</param>
/// <param name="ModernBmw">BMW mit UDS (F-/G-Serie), sonst KWP2000 (E-Serie). Nur für D-CAN und ENET.</param>
/// <param name="ObdAddress">Adresse, unter der genormte OBD-Messwerte antworten (null = keine).</param>
/// <param name="ObdPids">Unterstützte Messwerte (Dienst 01).</param>
/// <param name="EngineIsKwpStar">Motorsteuergerät spricht KWP2000* (9600 Baud, ohne Reizung). Nur für BMW an der K-Line.</param>
public sealed record LiveCapabilities(
    bool EngineIsKwp = false,
    bool ModernBmw = false,
    byte? ObdAddress = null,
    IReadOnlySet<byte>? ObdPids = null,
    bool EngineIsKwpStar = false);

/// <summary>
/// Profile für das echte Fahrzeug: Steuergeräteadressen und Lesedienste je Diagnoseleitung. Enthalten sind nur
/// Lesedienste und das Löschen des Fehlerspeichers (das der Bus erst nach Bestätigung durchlässt). Codierung und
/// Servicefunktionen fehlen bewusst: Ihre Datenlayouts unterscheiden sich je Steuergerätestand.
/// Die Adressen stammen aus öffentlich dokumentierten Diagnoseprogrammen und sind nicht am Fahrzeug bestätigt.
/// </summary>
public static class LiveProfiles
{
    public const string EngineId = "DDE";
    public const string ObdId = "OBD";
    private const string LineId = "live";
    private const string Ds2Line = "ds2";
    private const string KwpLine = "kwp";
    private const string KwpStarLine = "kwp*";

    private sealed record Module(string Id, byte Address, string ShortName, string Name);

    private sealed record ObdValue(byte Pid, string Id, string Name, string Group, string? Chart, string Unit, RawType Type, double Factor, double Add, int Decimals, double Min, double Max);

    private static readonly ObdValue[] ObdValues =
    [
        new(0x0C, "rpm", "Drehzahl", "Motor", "rpm", "1/min", RawType.U16BE, 0.25, 0, 0, 0, 7000),
        new(0x0D, "speed", "Geschwindigkeit", "Fahrzeug", null, "km/h", RawType.U8, 1, 0, 0, 0, 260),
        new(0x05, "coolant", "Kühlmittel", "Temperaturen", "temp", "°C", RawType.U8, 1, -40, 0, -40, 130),
        new(0x0F, "iat", "Ansaugluft", "Temperaturen", "temp", "°C", RawType.U8, 1, -40, 0, -40, 100),
        new(0x5C, "oil_temp", "Motoröl", "Temperaturen", "temp", "°C", RawType.U8, 1, -40, 0, -40, 160),
        new(0x46, "outside_temp", "Außentemperatur", "Temperaturen", "temp", "°C", RawType.U8, 1, -40, 0, -40, 60),
        new(0x0B, "boost_act", "Ladedruck Ist (Saugrohr, absolut)", "Ladedruck", "boost", "hPa", RawType.U8, 10, 0, 0, 0, 2550),
        new(0x33, "patm", "Luftdruck", "Ladedruck", null, "hPa", RawType.U8, 10, 0, 0, 700, 1100),
        new(0x10, "obd_maf", "Luftmasse", "Luft", "maf", "g/s", RawType.U16BE, 0.01, 0, 1, 0, 300),
        new(0x23, "rail_act", "Raildruck Ist", "Einspritzung", "rail", "bar", RawType.U16BE, 0.1, 0, 0, 0, 2200),
        new(0x49, "pedal", "Fahrpedal", "Motor", "pedal", "%", RawType.U8, 100.0 / 255, 0, 0, 0, 100),
        new(0x11, "obd_throttle", "Drosselklappe", "Luft", "pedal", "%", RawType.U8, 100.0 / 255, 0, 0, 0, 100),
        new(0x04, "obd_load", "Motorlast (berechnet)", "Motor", "pedal", "%", RawType.U8, 100.0 / 255, 0, 0, 0, 100),
        new(0x0E, "ign_angle", "Zündwinkel", "Zündung", "ign", "°KW", RawType.U8, 0.5, -64, 1, -20, 60),
        new(0x42, "ubatt", "Bordspannung", "Elektrik", null, "V", RawType.U16BE, 0.001, 0, 1, 10, 16),
        new(0x2F, "fuel_level", "Tankinhalt", "Fahrzeug", null, "%", RawType.U8, 100.0 / 255, 0, 0, 0, 100),
        new(0x5E, "obd_fuel_rate", "Verbrauch", "Einspritzung", "inj", "l/h", RawType.U16BE, 0.05, 0, 1, 0, 60),
    ];

    private static readonly Dictionary<string, ChartDefinition> Charts = new(StringComparer.Ordinal)
    {
        ["rpm"] = new("rpm", "Drehzahl", "1/min"),
        ["boost"] = new("boost", "Ladedruck", "hPa"),
        ["rail"] = new("rail", "Raildruck", "bar"),
        ["maf"] = new("maf", "Luftmasse", "g/s"),
        ["temp"] = new("temp", "Temperaturen", "°C"),
        ["pedal"] = new("pedal", "Fahrpedal und Last", "%"),
        ["ign"] = new("ign", "Zündwinkel", "°KW"),
        ["inj"] = new("inj", "Verbrauch", "l/h"),
    };

    /// <summary>OBD-Messwerte, die das Profil kennt (für die Abfrage der unterstützten Werte).</summary>
    public static IReadOnlyList<byte> KnownPids { get; } = [.. ObdValues.Select(v => v.Pid)];

    /// <summary>Profil für ein erkanntes Fahrzeug.</summary>
    public static VehicleProfile Create(VehicleSpec vehicle, LiveLink link, LiveCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(capabilities);
        var generation = vehicle.Generation;
        var ecus = Modules(link, capabilities)
            .Select(m => Rename(m, generation, vehicle.Engine))
            .Select(m => Define(m, link, capabilities))
            .ToList();
        var measurements = new List<MeasurementDefinition>();
        AddMeasuringBlocks(vehicle, link, ecus, measurements);
        AddObd(link, capabilities, ecus, measurements);
        return new VehicleProfile
        {
            Id = $"live-{vehicle.Id}",
            Name = $"{vehicle.Name} · {VehicleGenerations.Describe(link)}",
            Description = $"Echtes Fahrzeug über {VehicleGenerations.Describe(link)}",
            Disclaimer = "Adressen und Dienste folgen öffentlich dokumentierten Diagnoseprogrammen und sind an diesem Fahrzeug nicht bestätigt. Gesendet werden nur Lesebefehle.",
            Link = link,
            Lines = Lines(link),
            Ecus = ecus,
            Measurements = measurements,
            Charts = ChartsFor(vehicle, measurements),
        };
    }

    /// <summary>Profil für die Erkennung: nur die Leitungen und Steuergeräte, noch ohne Fahrzeug.</summary>
    public static VehicleProfile Probe(LiveLink link, LiveCapabilities capabilities) => new()
    {
        Id = "live-probe",
        Name = $"Erkennung · {VehicleGenerations.Describe(link)}",
        Link = link,
        Lines = Lines(link),
        Ecus = [.. Modules(link, capabilities).Select(m => Define(m, link, capabilities)), ObdEcu(link, 0x33)],
        Measurements = [],
    };

    /// <summary>OBD-Steuergerät zum Abfragen genormter Messwerte unter einer Adresse.</summary>
    public static EcuDefinition ObdEcu(LiveLink link, byte address) => new()
    {
        Id = ObdId,
        Name = "OBD – genormte Messwerte",
        ShortName = "OBD",
        Protocol = EcuProtocol.Kwp2000,
        Address = address,
        LineId = link == LiveLink.BmwKLine ? KwpLine : LineId,
        Ident = new IdentDefinition([0x01, 0x00], 1, 4, []),
    };

    private static IReadOnlyDictionary<string, LineSettings> Lines(LiveLink link) => link switch
    {
        LiveLink.BmwKLine => new Dictionary<string, LineSettings>(StringComparer.Ordinal)
        {
            [Ds2Line] = new() { Id = Ds2Line, BaudRate = 9600, Parity = SerialParity.Even, ResponseTimeoutMs = 700 },
            [KwpLine] = new() { Id = KwpLine, BaudRate = 10400, Wakeup = WakeupMode.FastInit },
            [KwpStarLine] = KwpStar,
        },
        LiveLink.BmwDcan => Single(new LineSettings { Id = LineId, BaudRate = 115200, Sessionless = true, ResponseTimeoutMs = 700, MinRequestGapMs = 10 }),
        LiveLink.BmwEnet => Single(new LineSettings { Id = LineId, BaudRate = 115200, Sessionless = true, ResponseTimeoutMs = 1000, InterByteTimeoutMs = 100, MinRequestGapMs = 5 }),
        LiveLink.VagKwp1281 => Single(new LineSettings { Id = LineId, BaudRate = 10400, Sessionless = true, ResponseTimeoutMs = 1500, InterByteTimeoutMs = 100, MinRequestGapMs = 5 }),
        _ => Single(new LineSettings { Id = LineId, BaudRate = 115200, Sessionless = true, ResponseTimeoutMs = 800, InterByteTimeoutMs = 100, MinRequestGapMs = 5 }),
    };

    /// <summary>KWP2000*: 9600 Baud wie DS2. Die Baudrate ist überliefert, nicht am Fahrzeug bestätigt.</summary>
    private static LineSettings KwpStar { get; } = new()
    {
        Id = KwpStarLine,
        BaudRate = 9600,
        Parity = SerialParity.Even,
        Framing = KwpFraming.BmwStar,
        Sessionless = true,
        ResponseTimeoutMs = 700,
        MinRequestGapMs = 10,
    };

    /// <summary>
    /// Stellt das Motorsteuergerät eines Fahrzeugprofils auf KWP2000* um. Fehlercodes sind auf diesem Weg
    /// BMW-Nummern (z. B. 4B90), keine P-Codes.
    /// </summary>
    public static VehicleProfile OverKwpStar(VehicleProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var lines = profile.Lines.ToDictionary(StringComparer.Ordinal);
        lines[KwpStarLine] = KwpStar;
        return Copy(
            profile,
            lines,
            [.. profile.Ecus.Select(e => e.Id == EngineId ? e with { LineId = KwpStarLine, Faults = Kwp([0xFF, 0xFF], DtcFormat.BmwHex2) } : e)]);
    }

    /// <summary>
    /// Ergänzt ein Fahrzeugprofil um Bremse, Airbag und (bei Automatik) Getriebe. Die Adressen stehen nur hier in
    /// <see cref="Modules"/>; Aufbau von Kennung und Fehlerspeicher wie bei den übrigen Karosserie-Steuergeräten des Profils.
    /// </summary>
    internal static VehicleProfile WithChassisModules(VehicleSpec vehicle, VehicleProfile profile)
    {
        var link = SimulatorLink(vehicle);
        string[] ids = vehicle.Drivetrain.Automatic ? ["EGS", "DSC", "SRS"] : ["DSC", "SRS"];
        var added = ids.Where(id => profile.Ecus.All(e => e.Id != id)).Select(id => ChassisModule(link, id, profile));
        var lines = profile.Lines.ToDictionary(StringComparer.Ordinal);
        if (link == LiveLink.BmwKLine)
        {
            lines[KwpStarLine] = KwpStar;
        }

        return Copy(profile, lines, [profile.Ecus[0], .. added, .. profile.Ecus.Skip(1)]);
    }

    /// <summary>
    /// Automatikgetriebe eines Schaltwagens für den Steuergeräte-Baum: Es wird abgefragt und meldet sich nicht. null = das
    /// Profil führt seine Steuergeräte selbst vollständig (echtes Fahrzeug).
    /// </summary>
    public static EcuDefinition? GearboxFor(VehicleSpec vehicle, VehicleProfile profile)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Link is null ? ChassisModule(SimulatorLink(vehicle), "EGS", profile) : null;
    }

    private static LiveLink SimulatorLink(VehicleSpec vehicle) => vehicle.IsVag ? LiveLink.VagKwp1281 : vehicle.Generation.Links[0];

    private static EcuDefinition ChassisModule(LiveLink link, string id, VehicleProfile profile)
    {
        var module = Modules(link, new LiveCapabilities()).Single(m => m.Id == id);
        return profile.GetEcu("PDC") with
        {
            Id = id,
            ShortName = module.ShortName,
            Name = $"{module.ShortName} – {module.Name}",
            Description = string.Empty,
            Address = module.Address,
            Blocks = [],
            Odometer = null,
            Vin = null,
        };
    }

    /// <summary>
    /// Zweite Adresse, unter der ein Steuergerät je nach Bauart antwortet: Das DSC MK60 (E46 etwa ab Ende 2002) spricht
    /// KWP2000* unter 0x29 statt DS2 unter 0x56. null = keine bekannt.
    /// </summary>
    public static EcuDefinition? AlternateFor(VehicleProfile profile, EcuDefinition ecu)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(ecu);
        return ecu.Id == "DSC" && ecu.Protocol == EcuProtocol.Ds2 && profile.Lines.ContainsKey(KwpStarLine)
            ? ecu with
            {
                Protocol = EcuProtocol.Kwp2000,
                Address = 0x29,
                LineId = KwpStarLine,
                Ident = Ident([0x1A, 0x80], 1),
                Faults = Kwp([0xFF, 0xFF], DtcFormat.BmwHex2),
            }
            : null;
    }

    private static VehicleProfile Copy(VehicleProfile profile, IReadOnlyDictionary<string, LineSettings> lines, IReadOnlyList<EcuDefinition> ecus) => new()
    {
        Id = profile.Id,
        Name = profile.Name,
        Description = profile.Description,
        Disclaimer = profile.Disclaimer,
        Link = profile.Link,
        Lines = lines,
        Measurements = profile.Measurements,
        Charts = profile.Charts,
        Ecus = ecus,
    };

    private static Dictionary<string, LineSettings> Single(LineSettings line) => new(StringComparer.Ordinal) { [line.Id] = line };

    private static IReadOnlyList<Module> Modules(LiveLink link, LiveCapabilities capabilities) => link switch
    {
        LiveLink.BmwKLine =>
        [
            new(EngineId, 0x12, "DDE/DME", "Motorsteuergerät"),
            new("KOMBI", 0x80, "KOMBI", "Instrumentenkombination"),
            new("GM5", 0x00, "ZKE", "Grundmodul"),
            new("LSZ", 0xD0, "LSZ", "Lichtsteuergerät"),
            new("EWS", 0x44, "EWS", "Wegfahrsperre"),
            new("DSC", 0x56, "DSC", "ABS und Fahrstabilität"),
            new("SRS", 0xA4, "MRS", "Airbag"),
            new("IHKA", 0x5B, "IHKA", "Klimaautomatik"),
            new("PDC", 0x60, "PDC", "Einparkhilfe"),
            new("EGS", 0x32, "EGS", "Automatikgetriebe"),
        ],
        LiveLink.BmwDcan or LiveLink.BmwEnet =>
        [
            new(EngineId, 0x12, "DDE/DME", "Motorsteuergerät"),
            .. capabilities.ModernBmw
                ? new[] { new Module("ZGW", 0x10, "ZGW", "Zentrales Gateway") }
                : [new Module("GM5", 0x00, "JBE", "Karosserie-Elektronik")],
            new("EWS", 0x40, "CAS", "Zugang und Wegfahrsperre"),
            new("KOMBI", 0x60, "KOMBI", "Instrumentenkombination"),
            new("LSZ", 0x72, "FRM", "Lichtsteuergerät"),
            new("DSC", 0x29, "DSC", "ABS und Fahrstabilität"),
            new("SRS", 0x01, "ACSM", "Airbag"),
            new("IHKA", 0x78, "IHKA", "Klimaautomatik"),
            new("PDC", 0x64, "PDC", "Einparkhilfe"),
            new("EGS", 0x18, "EGS", "Automatikgetriebe"),
        ],
        LiveLink.VagKwp1281 =>
        [
            new(EngineId, 0x01, "MSG", "Motorelektronik"),
            new("KOMBI", 0x17, "KOMBI", "Schalttafeleinsatz"),
            new("DSC", 0x03, "ABS", "Bremsenelektronik"),
            new("LSZ", 0x09, "BNS", "Zentralelektrik"),
            new("GM5", 0x46, "KSG", "Komfortsystem"),
            new("SRS", 0x15, "SRS", "Airbag"),
            new("IHKA", 0x08, "KLIMA", "Klimaanlage"),
            new("EGS", 0x02, "AG", "Automatikgetriebe"),
        ],
        LiveLink.VagTp20 =>
        [
            new(EngineId, 0x01, "MSG", "Motorelektronik"),
            new("GATEWAY", 0x19, "GATEWAY", "Diagnose-Interface für Datenbus"),
            new("KOMBI", 0x17, "KOMBI", "Schalttafeleinsatz"),
            new("DSC", 0x03, "ABS", "Bremsenelektronik"),
            new("LSZ", 0x09, "BNS", "Zentralelektrik"),
            new("GM5", 0x46, "KSG", "Komfortsystem"),
            new("LENKUNG", 0x44, "EPS", "Lenkhilfe"),
            new("EGS", 0x02, "AG", "Automatikgetriebe"),
        ],
        _ =>
        [
            new(EngineId, 0x01, "MSG", "Motorelektronik"),
            new("GATEWAY", 0x19, "GATEWAY", "Diagnose-Interface für Datenbus"),
            new("KOMBI", 0x17, "KOMBI", "Schalttafeleinsatz"),
            new("DSC", 0x03, "ABS", "Bremsenelektronik"),
            new("LSZ", 0x09, "BCM", "Zentralelektrik"),
            new("SRS", 0x15, "SRS", "Airbag"),
            new("IHKA", 0x08, "KLIMA", "Klimaanlage"),
            new("LENKUNG", 0x44, "EPS", "Lenkhilfe"),
            new("EGS", 0x02, "AG", "Automatikgetriebe"),
        ],
    };

    private static Module Rename(Module module, VehicleGeneration generation, EngineSpec engine) => module.Id switch
    {
        EngineId => module with { ShortName = engine.EcuKind, Name = $"{engine.EcuKind} – Motorsteuergerät ({engine.Code})" },
        "LSZ" => module with { ShortName = generation.LightModule },
        "EWS" => module with { ShortName = generation.AccessModule },
        "GM5" => module with { ShortName = DerivedProfile.BodyModule(generation) },
        _ => module,
    };

    private static EcuDefinition Define(Module module, LiveLink link, LiveCapabilities capabilities)
    {
        var star = link == LiveLink.BmwKLine && module.Id == EngineId && capabilities.EngineIsKwpStar;
        var ds2 = link == LiveLink.BmwKLine && !star && !(module.Id == EngineId && capabilities.EngineIsKwp);
        var engine = module.Id is EngineId or "EGS";
        var (ident, vin, faults) = link switch
        {
            LiveLink.BmwKLine when ds2 => (Ident([0x00], 0), null, new FaultMemoryDefinition([0x04], [0x05], null, DtcFormat.Byte1StatusCount, false)),
            LiveLink.BmwKLine when star => (Ident([0x1A, 0x80], 1), Vin([0x1A, 0x90], 1), Kwp([0xFF, 0xFF], DtcFormat.BmwHex2)),
            LiveLink.BmwKLine => (Ident([0x1A, 0x80], 1), Vin([0x1A, 0x90], 1), Kwp([0xFF, 0x00], DtcFormat.Sae2Status)),
            LiveLink.BmwDcan or LiveLink.BmwEnet when capabilities.ModernBmw => (Ident([0x22, 0xF1, 0x50], 2), Vin([0x22, 0xF1, 0x90], 2), Uds(DtcFormat.BmwUds)),
            LiveLink.BmwDcan or LiveLink.BmwEnet => (Ident([0x1A, 0x80], 1), Vin([0x1A, 0x90], 1), Kwp([0xFF, 0xFF], DtcFormat.BmwHex2)),
            LiveLink.VagUds => (Ident([0x22, 0xF1, 0x87], 2), Vin([0x22, 0xF1, 0x90], 2), Uds(DtcFormat.VagUds)),
            _ => (Ident([0x1A, 0x9B], 1), Vin([0x1A, 0x90], 1), Kwp([0xFF, 0x00], engine ? DtcFormat.VagEngine : DtcFormat.VagBody)),
        };
        return new EcuDefinition
        {
            Id = module.Id,
            Name = module.Name.Contains('–', StringComparison.Ordinal) ? module.Name : $"{module.ShortName} – {module.Name}",
            ShortName = module.ShortName,
            Protocol = ds2 ? EcuProtocol.Ds2 : EcuProtocol.Kwp2000,
            Address = module.Address,
            LineId = link == LiveLink.BmwKLine ? ds2 ? Ds2Line : star ? KwpStarLine : KwpLine : LineId,
            Ident = ident,
            Vin = module.Id is EngineId or "KOMBI" or "EWS" or "GATEWAY" or "ZGW" ? vin : null,
            Faults = faults,
        };
    }

    private static IdentDefinition Ident(byte[] request, int echo) => new(request, echo, 1, []);

    private static EcuRecordDefinition Vin(byte[] request, int echo) => new(request, echo, 17, 0, 17, RawType.U8, 1, false);

    private static FaultMemoryDefinition Kwp(byte[] group, DtcFormat format) => new([0x18, 0x02, .. group], [0x14, .. group], null, format, false);

    private static FaultMemoryDefinition Uds(DtcFormat format) => new([0x19, 0x02, 0x0D], [0x14, 0xFF, 0xFF, 0xFF], null, format, false);

    /// <summary>VAG-Messwertblöcke über KWP2000/KWP1281: bei Pumpe-Düse vollständig, sonst die allgemeingültigen Felder aus Gruppe 1.</summary>
    private static void AddMeasuringBlocks(VehicleSpec vehicle, LiveLink link, List<EcuDefinition> ecus, List<MeasurementDefinition> measurements)
    {
        if (link is not (LiveLink.VagKwp1281 or LiveLink.VagTp20))
        {
            return;
        }

        var source = ProfileLoader.Load(vehicle.Engine.IsUnitInjector ? vehicle : VehicleCatalog.Golf5TdiBkd);
        var blocks = source.GetEcu(EngineId).Blocks.Where(b => !b.SimulatorOnly).ToList();
        var usable = source.Measurements.Where(m => m.EcuId == EngineId && !m.SimulatorOnly).ToList();
        if (!vehicle.Engine.IsUnitInjector)
        {
            // Gruppe 1 beginnt bei allen Motoren mit der Drehzahl; bei Benzinern folgt die Kühlmitteltemperatur.
            var rpm = usable.First(m => m.Id == "rpm");
            blocks = [.. blocks.Where(b => b.Id == rpm.BlockId)];
            usable = vehicle.Engine.IsPetrol
                ? [rpm, usable.First(m => m.Id == "coolant") with { Offset = rpm.Offset + VagFormula.Size }]
                : [rpm];
        }

        ecus[0] = ecus[0] with { Blocks = blocks };
        measurements.AddRange(usable);
    }

    private static void AddObd(LiveLink link, LiveCapabilities capabilities, List<EcuDefinition> ecus, List<MeasurementDefinition> measurements)
    {
        if (capabilities.ObdAddress is not { } address || capabilities.ObdPids is not { Count: > 0 } pids)
        {
            return;
        }

        var values = ObdValues.Where(v => pids.Contains(v.Pid) && measurements.All(m => m.Id != v.Id)).ToList();
        if (values.Count == 0)
        {
            return;
        }

        ecus.Add(ObdEcu(link, address) with
        {
            Blocks = [.. values.Select(v => new DataBlockDefinition(BlockId(v), [0x01, v.Pid], 1, ValueCodec.SizeOf(v.Type), false))],
        });
        measurements.AddRange(values.Select(v => new MeasurementDefinition
        {
            Id = v.Id,
            Name = v.Name,
            Group = v.Group,
            Chart = v.Chart,
            Unit = v.Unit,
            EcuId = ObdId,
            BlockId = BlockId(v),
            Offset = 0,
            Type = v.Type,
            Factor = v.Factor,
            Add = v.Add,
            Decimals = v.Decimals,
            Min = v.Min,
            Max = v.Max,
        }));
    }

    private static string BlockId(ObdValue value) => $"PID_{value.Pid:X2}";

    private static List<ChartDefinition> ChartsFor(VehicleSpec vehicle, List<MeasurementDefinition> measurements)
    {
        var known = vehicle.Engine.IsUnitInjector ? ProfileLoader.Load(vehicle).Charts : ProfileLoader.Load(VehicleCatalog.Golf5TdiBkd).Charts;
        return [.. measurements.Select(m => m.Chart).OfType<string>().Distinct(StringComparer.Ordinal)
            .Select(id => known.FirstOrDefault(c => c.Id == id) is { } chart && measurements.Any(m => m.Chart == id && m.EcuId != ObdId) ? chart : Charts.GetValueOrDefault(id))
            .OfType<ChartDefinition>()];
    }
}
