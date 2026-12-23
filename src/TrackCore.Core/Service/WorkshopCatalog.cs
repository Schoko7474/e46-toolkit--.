using System.Text.RegularExpressions;
using TrackCore.Core.Vehicles;

namespace TrackCore.Core.Service;

/// <summary>Motorzustand, bei dem eine Stellgliedprüfung laufen darf. Das Fahrzeug steht immer.</summary>
public enum EngineCondition
{
    /// <summary>Zündung an, Motor aus.</summary>
    Off,

    /// <summary>Motor aus oder im Leerlauf.</summary>
    Standstill,

    /// <summary>Motor läuft im Leerlauf.</summary>
    Idle,
}

/// <summary>Weg, auf dem ein Stellglied angesteuert wird.</summary>
public enum ActuatorWire
{
    /// <summary>Am verbundenen Fahrzeug nicht freigegeben.</summary>
    None,

    /// <summary>Telegramm gibt es nur im Simulator.</summary>
    Model,

    /// <summary>KWP2000 <c>30 LID …</c> (BMW DDE 5 bis 7 der E-Baureihen).</summary>
    Kwp,

    /// <summary>UDS <c>2F DID …</c> (BMW DDE 7 der F-Baureihen).</summary>
    Uds,

    /// <summary>VAG KWP1281: Stellglieddiagnose, das Steuergerät bestimmt Bauteil und Reihenfolge.</summary>
    VagSequence,
}

/// <summary>Einstellbare Stufe. Mehrere Werte werden im Sekundentakt abwechselnd angesteuert (Takten).</summary>
/// <param name="Values">Rohwerte: 0,01 % Tastverhältnis, 0/1 bei Schaltausgängen, Zylindernummer beim Selektivtest.</param>
public sealed record ActuatorLevel(string Label, IReadOnlyList<int> Values);

/// <summary>Eine Stellgliedprüfung.</summary>
public sealed record ActuatorTest
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string EcuId { get; init; }

    /// <summary>Was angesteuert wird und worauf zu achten ist.</summary>
    public required string Description { get; init; }

    /// <summary>Befund bei intaktem Bauteil.</summary>
    public required string Expected { get; init; }

    /// <summary>Was dabei Schaden nehmen kann. Gesetzt heißt: erst nach einer ausdrücklichen Sicherheitsfreigabe ansteuern.</summary>
    public string? Risk { get; init; }

    public required EngineCondition Engine { get; init; }

    public required IReadOnlyList<ActuatorLevel> Levels { get; init; }

    /// <summary>Danach gibt TrackCore das Stellglied von selbst an das Steuergerät zurück.</summary>
    public TimeSpan Duration { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>KWP2000-Kennung (0 = keine dokumentiert).</summary>
    public byte Lid { get; init; }

    /// <summary>UDS-Kennung (0 = keine dokumentiert).</summary>
    public ushort Did { get; init; }

    /// <summary>Länge des Stellwerts in Byte.</summary>
    public int Size { get; init; } = 2;

    /// <summary>Wie sich das Bauteil prüfen lässt, wenn die Ansteuerung am Fahrzeug gesperrt ist.</summary>
    public required string Alternative { get; init; }
}

/// <summary>Zurücksetzbare Lernwerte eines Steuergeräts.</summary>
public sealed record AdaptationReset
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string EcuId { get; init; }

    /// <summary>Nummer im Simulator-Modell.</summary>
    public required byte Index { get; init; }

    public required string Unit { get; init; }

    /// <summary>Wann das Zurücksetzen sinnvoll ist.</summary>
    public required string When { get; init; }

    /// <summary>Was danach zu tun ist, damit das Steuergerät neu lernt.</summary>
    public required string Afterwards { get; init; }

    /// <summary>Weg am echten Fahrzeug, wenn TrackCore das Telegramm nicht kennt.</summary>
    public required string Alternative { get; init; }
}

/// <summary>
/// Stellgliedprüfungen und Lernwerte je Fahrzeug und die Regel, was davon am echten Fahrzeug gesendet werden darf.
/// <para>
/// Kennungen, Längen und Bereiche stammen aus veröffentlichten BMW-Diagnosebeschreibungen (Tabelle „STELLER“). Sie sind
/// in allen dort beschriebenen Ständen der DDE 5.0, 6.x und 7.x gleich. Die Unterfunktionen (00 = zurückgeben,
/// 01 = lesen, 07 = kurzzeitig verstellen; UDS: 00 und 03) folgen ISO 14230-3 und ISO 14229-1. Am Fahrzeug bestätigt
/// ist nichts davon. Was nicht dokumentiert ist, bleibt am Fahrzeug gesperrt.
/// </para>
/// </summary>
public static partial class WorkshopCatalog
{
    public const string Fan = "fan";
    public const string FuelPump = "fuel_pump";
    public const string Boost = "boost";
    public const string Egr = "egr";
    public const string InjectorCut = "injector_cut";
    public const string Cluster = "cluster";

    public const string AdaptMaf = "maf";
    public const string AdaptBoost = "boost";
    public const string AdaptRail = "rail";
    public const string AdaptThrottle = "throttle";
    public const string AdaptGearbox = "gearbox";
    public const string AdaptSteering = "steering";

    /// <summary>
    /// Grenzen für Tastverhältnisse. Je nach Stand der DDE 7 bedeutet derselbe Rohwert 0,01 % oder 0,0122 %; bis 7000
    /// bleibt beides im dokumentierten Bereich von 8 bis 93 %.
    /// </summary>
    public const int MinDuty = 2000;
    public const int MaxDuty = 7000;

    private const byte ShortTermAdjustment = 0x07;
    private const byte UdsShortTermAdjustment = 0x03;
    private const byte ModelCutRoutine = 0xD0;

    private static readonly ActuatorTest FanTest = new()
    {
        Id = Fan,
        Name = "Kühlerlüfter",
        EcuId = "DDE",
        Description = "Steuert den Elektrolüfter an. Hände, Werkzeug und Kleidung aus dem Lüfterbereich!",
        Expected = "Lüfter läuft in Stufe 1 ruhig, in Stufe 2 deutlich schneller, ohne Schleifen und ohne Aussetzer.",
        Engine = EngineCondition.Standstill,
        Levels = [new("Stufe 1", [3000]), new("Stufe 2", [7000])],
        Lid = 0xC7,
        Did = 0x60DA,
        Alternative = "Klimaanlage einschalten: Der Lüfter muss anlaufen. Sonst Sicherung, Plus und Masse am Lüfterstecker messen.",
    };

    private static readonly ActuatorTest PumpTest = new()
    {
        Id = FuelPump,
        Name = "Kraftstoff-Vorförderpumpe",
        EcuId = "DDE",
        Description = "Schaltet die elektrische Vorförderpumpe ein. Auch zum Entlüften nach dem Filterwechsel.",
        Expected = "Pumpe summt gleichmäßig am Tank bzw. am Unterboden, der Vordruck baut sich in wenigen Sekunden auf.",
        Engine = EngineCondition.Off,
        Levels = [new("Ein", [1])],
        Duration = TimeSpan.FromSeconds(20),
        Lid = 0xC3,
        Size = 1,
        Alternative = "Zündung einschalten: Die Pumpe läuft einige Sekunden hörbar an. Sonst Sicherung, Relais und Spannung am Pumpenstecker prüfen.",
    };

    private static readonly ActuatorTest BoostTest = new()
    {
        Id = Boost,
        Name = "Ladedrucksteller (VTG)",
        EcuId = "DDE",
        Description = "Fährt den Ladedrucksteller. Bei Unterdruckdosen den Motor im Leerlauf laufen lassen: Ohne Unterdruck bewegt sich die Dose nur kurz.",
        Expected = "Das VTG-Gestänge am Turbolader fährt zügig und ohne Haken über den ganzen Weg.",
        Engine = EngineCondition.Standstill,
        Levels = [new("Takten", [2000, 7000]), new("Kleiner Wert halten", [2000]), new("Großer Wert halten", [7000])],
        Lid = 0xC6,
        Did = 0x60B6,
        Alternative = "Handvakuumpumpe an die VTG-Dose anschließen: Das Gestänge muss leicht über den ganzen Weg fahren und die Dose den Unterdruck halten.",
    };

    private static readonly ActuatorTest EgrTest = new()
    {
        Id = Egr,
        Name = "AGR-Ventil",
        EcuId = "DDE",
        Description = "Taktet das AGR-Ventil. Im Leerlauf wird der Motor bei offenem Ventil unruhiger und die Luftmasse sinkt.",
        Expected = "Ventil klackt hörbar im Takt. Im Leerlauf fällt die Luftmasse beim Öffnen und kommt beim Schließen zurück.",
        Engine = EngineCondition.Standstill,
        Levels = [new("Takten", [2000, 7000]), new("Halten", [7000])],
        Lid = 0xC2,
        Did = 0x60BE,
        Alternative = "Unterdruckdose mit der Handvakuumpumpe ziehen und Luftmasse im Leerlauf beobachten, elektrische Ventile ausbauen und auf Verkokung prüfen.",
    };

    private static readonly ActuatorTest ClusterTest = new()
    {
        Id = Cluster,
        Name = "Kombi-Zeigertest",
        EcuId = "KOMBI",
        Description = "Alle Zeiger laufen einmal bis zum Anschlag und zurück.",
        Expected = "Zeiger laufen gleichmäßig ohne Ruckeln und kommen genau auf null zurück.",
        Engine = EngineCondition.Off,
        Levels = [new("Zeiger durchlaufen lassen", [1])],
        Duration = TimeSpan.FromSeconds(4),
        Size = 0,
        Alternative = "BMW E46: linken Knopf am Kombi gedrückt halten, Zündung einschalten, zu Test 2 schalten (Systemtest: Zeiger und Kontrollleuchten). Die Tests ab 3 brauchen die Entsperrung über Test 19 (Quersumme der letzten fünf Stellen der Fahrgestellnummer).",
    };

    /// <summary>Stellgliedprüfungen für ein Fahrzeug.</summary>
    public static IReadOnlyList<ActuatorTest> TestsFor(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var engine = vehicle.Engine;
        var tests = new List<ActuatorTest> { FanTest, PumpTest };
        if (engine.Turbocharged)
        {
            tests.Add(engine.IsPetrol
                ? BoostTest with
                {
                    Name = "Ladedrucksteller (Wastegate)",
                    Description = "Taktet die Ladedruckregelung (Wastegate).",
                    Expected = "Das Wastegate-Gestänge bewegt sich im Takt und ohne Spiel.",
                    Alternative = "Handpumpe an die Wastegate-Dose anschließen: Das Gestänge muss leicht laufen und den Druck halten.",
                }
                : BoostTest);
        }

        if (!engine.IsPetrol)
        {
            tests.Add(EgrTest);
        }

        tests.Add(new ActuatorTest
        {
            Id = InjectorCut,
            Name = "Injektor-Abschaltung (Zylinder-Selektivtest)",
            EcuId = "DDE",
            Description = "Schaltet im Leerlauf einen Zylinder ab und misst den Drehzahlabfall. Alle Zylinder nacheinander prüfen und vergleichen.",
            Expected = "Die Drehzahl fällt bei jedem Zylinder ähnlich stark. Der Zylinder mit dem kleinsten Abfall arbeitet am schlechtesten.",
            Risk = "Der Motor läuft kurz auf einem Zylinder weniger und schüttelt stark. Das belastet Zweimassenschwungrad, Motorlager und Kurbeltrieb" +
                   (engine.IsPetrol ? ", und unverbrannter Kraftstoff kann den Katalysator überhitzen. " : ". ") +
                   "Nur bei warmem Motor im Leerlauf, Auto steht, kein Gas geben. Schlägt der Motor hart oder geht eine Warnleuchte an: sofort „Stopp“ und Motor aus.",
            Engine = EngineCondition.Idle,
            Levels = [.. Enumerable.Range(1, engine.Cylinders).Select(c => new ActuatorLevel($"Zylinder {c}", [c]))],
            Duration = TimeSpan.FromSeconds(5),
            Size = 0,
            Alternative = engine.IsPetrol
                ? "Im Leerlauf nacheinander die Stecker der Zündspulen abziehen (kurz, sonst gelangt Kraftstoff in den Katalysator) und den Drehzahlabfall vergleichen."
                : "Laufruhe und Mengenkorrektur je Zylinder unter „Service & Check“ ansehen und den Rücklaufmengentest machen.",
        });
        tests.Add(ClusterTest);
        return tests;
    }

    /// <summary>Lernwerte, die es an einem Fahrzeug gibt.</summary>
    public static IReadOnlyList<AdaptationReset> AdaptationsFor(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var engine = vehicle.Engine;
        const string relearn = "Zündung 30 s aus, Motor starten, warmfahren und einige Kilometer im Teillastbereich fahren. Danach Fehlerspeicher erneut lesen.";
        var list = new List<AdaptationReset>
        {
            new()
            {
                Id = AdaptMaf, Name = engine.IsPetrol ? "Luftmasse / Gemisch" : "Luftmassenmesser (LMM)", EcuId = "DDE", Index = 1, Unit = "%",
                When = "Nach dem Tausch oder der Reinigung des Luftmassenmessers, nach behobener Falschluft.",
                Afterwards = relearn,
                Alternative = "Neuen Luftmassenmesser einbauen und fahren: Das Steuergerät lernt über die Laufzeit neu, bis dahin die Werte im Live Stage-Check beobachten.",
            },
        };
        if (engine.Turbocharged)
        {
            list.Add(new()
            {
                Id = AdaptBoost, Name = "Ladedruck-Regeladaption", EcuId = "DDE", Index = 2, Unit = "%",
                When = "Nach Arbeiten an Turbolader, Steller, Unterdruckschläuchen oder Ladeluftstrecke.",
                Afterwards = relearn,
                Alternative = "Fehlerspeicher löschen, Zündung 30 s aus und eine Testfahrt mit mehreren ruhigen Beschleunigungen machen.",
            });
        }

        if (engine.Injection is InjectionSystem.CommonRail or InjectionSystem.GasolineDirect)
        {
            list.Add(new()
            {
                Id = AdaptRail, Name = "Raildruck-Regelung", EcuId = "DDE", Index = 3, Unit = "%",
                When = "Nach dem Tausch von Druckregelventil, Raildrucksensor, Hochdruckpumpe oder Kraftstofffilter.",
                Afterwards = relearn,
                Alternative = "Mit ISTA (Servicefunktionen, Motorsteuerung) zurücksetzen.",
            });
        }

        list.Add(new()
        {
            Id = AdaptThrottle, Name = engine.IsPetrol ? "Drosselklappe" : "Drosselklappe / AGR", EcuId = "DDE", Index = 4, Unit = "%",
            When = "Nach Reinigung oder Tausch von Drosselklappe oder AGR-Ventil.",
            Afterwards = "Zündung 60 s an lassen (Motor aus, Pedal nicht berühren), dann 10 s aus. Danach starten und im Leerlauf warmlaufen lassen.",
            Alternative = vehicle.IsVag
                ? "Grundeinstellung mit VCDS oder ODIS, Messwertblock laut Reparaturleitfaden."
                : "Zündung 60 s an (Motor aus, Pedal nicht berühren), dann 10 s aus: Viele Steuergeräte lernen die Endanschläge dabei neu.",
        });
        if (vehicle.Drivetrain.Automatic)
        {
            list.Add(new()
            {
                Id = AdaptGearbox, Name = "Getriebe-Schaltadaption (EGS)", EcuId = "EGS", Index = 1, Unit = "%",
                When = "Nach Ölwechsel, Mechatronik- oder Wandlertausch.",
                Afterwards = "Adaptionsfahrt: Getriebeöl auf 60 bis 90 °C bringen, dann alle Gänge mit leichtem und mittlerem Gas mehrmals hoch- und zurückschalten.",
                Alternative = "Mit ISTA oder dem Werkzeug des Getriebeherstellers. Ohne passende Adaptionsfahrt schaltet das Getriebe danach schlechter.",
            });
        }

        list.Add(new()
        {
            Id = AdaptSteering, Name = "Lenkwinkelsensor-Kalibrierung", EcuId = "DSC", Index = 1, Unit = "°",
            When = "Nach Achsvermessung, Arbeiten an Lenkung oder Lenkwinkelsensor, nach dem Tausch des DSC.",
            Afterwards = "Kurze Probefahrt geradeaus und mit je einer Kurve links und rechts. Die DSC-Leuchte muss aus bleiben.",
            Alternative = "Lenkrad gerade, Räder geradeaus, dann mit ISTA (DSC, Lenkwinkelabgleich) durchführen. Falsch kalibriert greift das DSC in Kurven falsch ein, deshalb sendet TrackCore hier nichts Ungeprüftes.",
        });
        return list;
    }

    public static ActuatorTest? FindTest(VehicleSpec vehicle, string? id) => TestsFor(vehicle).FirstOrDefault(t => t.Id == id);

    public static AdaptationReset? FindAdaptation(VehicleSpec vehicle, string? id) => AdaptationsFor(vehicle).FirstOrDefault(a => a.Id == id);

    /// <summary>Kennungen aller Stellgliedprüfungen und Lernwerte (zum Prüfen der Wissensbasis).</summary>
    public static IReadOnlySet<string> ActuatorIds { get; } = new HashSet<string>(StringComparer.Ordinal) { Fan, FuelPump, Boost, Egr, InjectorCut, Cluster };

    public static IReadOnlySet<string> AdaptationIds { get; } = new HashSet<string>(StringComparer.Ordinal) { AdaptMaf, AdaptBoost, AdaptRail, AdaptThrottle, AdaptGearbox, AdaptSteering };

    /// <summary>Weg für eine Stellgliedprüfung am echten Fahrzeug; bei <see cref="ActuatorWire.None"/> mit Begründung.</summary>
    public static (ActuatorWire Wire, string? Reason) LiveWire(ActuatorTest test, VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(test);
        ArgumentNullException.ThrowIfNull(vehicle);
        if (test.Lid == 0)
        {
            return (ActuatorWire.None, "Für diese Prüfung ist kein Telegramm dokumentiert.");
        }

        if (!vehicle.Generation.IsBmw)
        {
            return (ActuatorWire.None, "Bei VAG bestimmt das Steuergerät Bauteil und Reihenfolge: Stellglieddiagnose benutzen (KWP1281).");
        }

        var generation = DieselEcuGeneration(vehicle);
        return (vehicle.Generation.Id[0], generation) switch
        {
            ('e', 5 or 6 or 7) => (ActuatorWire.Kwp, null),
            ('f', 7) when test.Did != 0 => (ActuatorWire.Uds, null),
            ('f', 7) => (ActuatorWire.None, "Bei den F-Baureihen ist für dieses Bauteil keine Kennung dokumentiert."),
            _ => (ActuatorWire.None, $"Dokumentiert sind die Kennungen für DDE 5 bis 7. {vehicle.Engine.EcuName} gehört nicht dazu."),
        };
    }

    /// <summary>
    /// Telegramm zum Zurücksetzen am echten Fahrzeug oder die Begründung, warum es keines gibt. Vollständig dokumentiert
    /// (mit allen Bytes) ist nur die Mengenmittelwert-Adaption der DDE 6.
    /// </summary>
    public static (byte[]? Request, string? Reason) LiveReset(AdaptationReset adaptation, VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(adaptation);
        ArgumentNullException.ThrowIfNull(vehicle);
        if (adaptation.Id == AdaptMaf && vehicle.Generation.IsBmw && vehicle.Generation.Id[0] == 'e' && DieselEcuGeneration(vehicle) == 6)
        {
            return ([.. MassAdaptationReset], null);
        }

        return (null, adaptation.Id == AdaptSteering
            ? "Der Abgleich besteht aus mehreren Telegrammen, die nicht vollständig dokumentiert sind, und betrifft die Bremse."
            : "Das Telegramm ist für dieses Steuergerät nicht vollständig dokumentiert.");
    }

    /// <summary>DDE 6 (M47TÜ2, M57TÜ2): Mengenmittelwert-Adaption (Luft- und Einspritzmenge) zurücksetzen.</summary>
    private static readonly byte[] MassAdaptationReset = [0x30, 0xF6, 0x07, 0x01];

    public static byte[] ProbeRequest(ActuatorTest test, ActuatorWire wire) => wire switch
    {
        ActuatorWire.Uds => [0x22, (byte)(test.Did >> 8), (byte)test.Did],
        _ => [0x30, test.Lid, 0x01],
    };

    public static byte[] StartRequest(ActuatorTest test, int value, ActuatorWire wire)
    {
        ArgumentNullException.ThrowIfNull(test);
        byte[] data = test.Size == 1 ? [(byte)value] : [(byte)(value >> 8), (byte)value];
        return test.Id switch
        {
            InjectorCut => [0x31, ModelCutRoutine, (byte)value],
            Cluster => [ServiceTelegrams.ResetServiceCommand, 0x30, (byte)value],
            _ when wire == ActuatorWire.Uds => [0x2F, (byte)(test.Did >> 8), (byte)test.Did, UdsShortTermAdjustment, .. data],
            _ => [0x30, test.Lid, ShortTermAdjustment, .. data],
        };
    }

    public static byte[] StopRequest(ActuatorTest test, ActuatorWire wire)
    {
        ArgumentNullException.ThrowIfNull(test);
        return test.Id switch
        {
            InjectorCut or Cluster => StartRequest(test, 0, wire),
            _ when wire == ActuatorWire.Uds => [0x2F, (byte)(test.Did >> 8), (byte)test.Did, 0x00],
            _ => [0x30, test.Lid, 0x00],
        };
    }

    /// <summary>VAG KWP1281: nächstes Stellglied. Antwort: zwei Byte Bauteilnummer, ohne Daten = Ende.</summary>
    public static byte[] VagNextActuatorRequest() => [0x30, 0x00];

    /// <summary>
    /// Ist das genau eines der dokumentierten Ansteuer-Telegramme? Alles andere mit Dienst 30 oder 2F bleibt gesperrt,
    /// auch mit Freigabe.
    /// </summary>
    public static bool IsActuatorControl(ReadOnlySpan<byte> request)
    {
        switch (request)
        {
            case [0x30, 0x00]:
            case [0x30, 0xC2 or 0xC3 or 0xC6 or 0xC7, 0x00 or 0x01]:
            case [0x30, 0xC3, ShortTermAdjustment, 0x00 or 0x01]:
            case [0x2F, 0x60, 0xB6 or 0xBE or 0xDA, 0x00]:
                return true;
            case [0x30, 0xC2 or 0xC6 or 0xC7, ShortTermAdjustment, _, _]:
            case [0x2F, 0x60, 0xB6 or 0xBE or 0xDA, UdsShortTermAdjustment, _, _]:
                return ((request[^2] << 8) | request[^1]) is >= MinDuty and <= MaxDuty;
            default:
                return false;
        }
    }

    public static bool IsAdaptationReset(ReadOnlySpan<byte> request) => request.SequenceEqual(MassAdaptationReset);

    /// <summary>Simulator-Modell: Lernwert lesen bzw. zurücksetzen (Motor über KWP, Getriebe und DSC über DS2).</summary>
    public static byte[] ReadLearnedRequest(AdaptationReset adaptation) =>
        adaptation.EcuId == "DDE" ? [0x21, (byte)(ModelCutRoutine + adaptation.Index)] : [0x0B, 0x31];

    public static byte[] ResetLearnedRequest(AdaptationReset adaptation) =>
        adaptation.EcuId == "DDE" ? [0x31, (byte)(ModelCutRoutine + adaptation.Index)] : [ServiceTelegrams.ResetServiceCommand, 0x31];

    /// <summary>Name zu einer VAG-Bauteilnummer der Stellglieddiagnose (übliche Nummern, ohne Gewähr).</summary>
    public static string VagActuatorName(int number) => number switch
    {
        1247 => "Magnetventil für Aktivkohlebehälter (N80)",
        >= 1249 and <= 1252 => $"Einspritzventil Zylinder {number - 1248} (N{number - 1219})",
        1257 => "Ventil für Leerlaufstabilisierung (N71)",
        1259 => "Kraftstoffpumpenrelais (J17)",
        1262 => "Magnetventil für Ladedruckbegrenzung (N75)",
        1265 => "Ventil für Abgasrückführung (N18)",
        1268 => "Mengenstellwerk (N146)",
        1269 => "Ventil für Spritzbeginn (N108)",
        _ => "Bauteil laut Reparaturleitfaden",
    };

    /// <summary>Generation der BMW-Dieselelektronik (5 für „DDE 5.0“), null bei Benzinern und anderen Marken.</summary>
    private static int? DieselEcuGeneration(VehicleSpec vehicle) =>
        DdePattern().Match(vehicle.Engine.EcuName) is { Success: true } match ? match.Groups[1].Value[0] - '0' : null;

    [GeneratedRegex(@"DDE (\d)")]
    private static partial Regex DdePattern();
}
