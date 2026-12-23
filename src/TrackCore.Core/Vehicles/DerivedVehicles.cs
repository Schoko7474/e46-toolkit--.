using System.Globalization;
using System.Text;
using TrackCore.Core.Tuning;

namespace TrackCore.Core.Vehicles;

/// <summary>
/// Baut die abgeleiteten Fahrzeuge aus <c>Data/models.txt</c>. Jedes nutzt das Motormodell eines ähnlichen
/// Referenzfahrzeugs, abgestimmt auf Hubraum, Leistung und Drehmoment des eigenen Motors.
/// </summary>
internal static class DerivedVehicles
{
    private const double StandardPressure = 1013;

    public static IEnumerable<VehicleSpec> Build() => DataTable.Read("models.txt").Select((f, i) => Create(f, i));

    private static VehicleSpec Create(string[] f, int index)
    {
        var generation = VehicleGenerations.Get(f[0]);
        var from = Int(f[2]);
        var to = Int(f[3]);
        var kind = f[5];
        var cylinders = Int(f[6]);
        var displacement = Int(f[7]);
        var power = Int(f[8]);
        var torque = Int(f[10]);
        var petrol = kind[0] is 'T' or 'N';
        var turbo = kind[0] != 'N';
        var engineBase = EngineBase(generation, kind, cylinders, f[12] == "dpf");
        var bodyBase = BodyBase(generation, petrol);
        var year = from + ((to - from) / 2);
        var mass = generation.MassKg + (cylinders > 4 ? 60 : 0);
        var ecu = generation.IsBmw ? EcuFamilies.ForBmw(f[4], generation) : petrol ? "Motorsteuergerät Benzin" : "Motorsteuergerät Diesel";
        var engine = engineBase.Engine with
        {
            Code = f[4],
            Description = $"{f[4]}, {(displacement / 1000.0).ToString("0.0", CultureInfo.GetCultureInfo("de-DE"))} l {CylinderText(cylinders)}, {KindText(kind)}{(f[12].Length > 0 ? ", Dieselpartikelfilter" : string.Empty)}",
            Cylinders = cylinders,
            DisplacementCc = displacement,
            PowerPs = power,
            PowerAtRpm = Int(f[9]),
            TorqueNm = torque,
            TorqueRange = f[11] + " 1/min",
            Charger = turbo ? "Turbolader" : "ohne Aufladung",
            HasDpf = f[12] == "dpf",
            EcuName = ecu,
            EcuKind = generation.IsBmw ? petrol ? "DME" : "DDE" : "MSG",
            Turbocharged = turbo,
            Injection = kind switch
            {
                "CR" => InjectionSystem.CommonRail,
                "PD" => InjectionSystem.UnitInjector,
                "TD" or "ND" => InjectionSystem.GasolineDirect,
                _ => InjectionSystem.PortInjection,
            },
        };
        (var tune, engine) = Calibrate(engineBase, engine);
        var shortName = $"{generation.ShortName} {f[1]}";
        var brand = generation.Brand;
        return engineBase with
        {
            Id = Slug($"{generation.Id}-{f[1]}"),
            GenerationId = generation.Id,
            ModelName = f[1],
            Name = $"{brand} {shortName} ({year})",
            ShortName = shortName,
            Year = year,
            YearFrom = from,
            YearTo = to,
            IsReference = false,
            SimSoftwareIdent = SoftwareIdentFor(Slug($"{generation.Id}-{f[1]}")),
            EngineBaseId = engineBase.Id,
            BodyBaseId = bodyBase.Id,
            Body = BodyText(generation),
            Family = generation.Family,
            Engine = engine,
            Drivetrain = DrivetrainBase(generation, engineBase) with
            {
                MassKg = mass,
                ClutchTorqueNm = torque * 1.17,
                DrivenAxle = generation.IsBmw ? DrivenAxle.Rear : DrivenAxle.Front,
            },
            Battery = bodyBase.Battery,
            StockTune = tune,
            Connection = ConnectionFor(generation, bodyBase),
            SimulatorVin = VinFor(generation, year, index),
            SimulatorOdometerKm = 60_000 + (((index * 7_919) + 13_337) % 180_000),
            RealVehicleSupported = false,
        };
    }

    /// <summary>Motormodell, das dem Motor am nächsten kommt.</summary>
    private static VehicleSpec EngineBase(VehicleGeneration generation, string kind, int cylinders, bool dpf) => kind switch
    {
        "PD" => generation.Family == VehicleFamily.Pq34 ? VehicleCatalog.Golf4TdiArl : VehicleCatalog.Golf5TdiBkd,
        "CR" when generation.Family == VehicleFamily.E46 && !dpf => cylinders > 4 ? VehicleCatalog.E46Sedan330d : VehicleCatalog.E46Coupe320cd,
        "CR" => cylinders > 4 ? VehicleCatalog.F06GranCoupe640d : VehicleCatalog.E91Touring318d,
        _ => cylinders > 4 ? VehicleCatalog.E90Sedan335i : VehicleCatalog.Golf6Gti,
    };

    /// <summary>Antriebsstrang: Die 8-Gang-Automatik gab es erst in den F-Baureihen, davor zählt das Schaltgetriebe des 330d.</summary>
    private static DrivetrainSpec DrivetrainBase(VehicleGeneration generation, VehicleSpec engineBase) =>
        !engineBase.Drivetrain.Automatic ? engineBase.Drivetrain
        : generation.Family == VehicleFamily.F0x ? engineBase.Drivetrain with { Gearbox = "8-Gang-Automatik" }
        : VehicleCatalog.E46Sedan330d.Drivetrain;

    /// <summary>
    /// Eigene Software-Kennung je Fahrzeug, damit eine Test-Map nie beim falschen Motor landet. Sie folgt nur aus
    /// der Fahrzeug-Id (FNV-1a) und bleibt deshalb über Programmversionen gleich.
    /// </summary>
    private static string SoftwareIdentFor(string id)
    {
        const string alphabet = "0123456789ABCDEFGHJKLMNPQRSTVWXY";
        var hash = 2166136261u;
        foreach (var c in id)
        {
            hash = (hash ^ c) * 16777619u;
        }

        return "1037S" + string.Create(5, hash ^ (hash >> 25), (span, value) =>
        {
            foreach (ref var slot in span)
            {
                slot = alphabet[(int)(value & 31)];
                value >>= 5;
            }
        });
    }

    /// <summary>Fahrzeug mit den passenden Karosserie-Steuergeräten.</summary>
    private static VehicleSpec BodyBase(VehicleGeneration generation, bool petrol) => generation.Family switch
    {
        VehicleFamily.E46 => VehicleCatalog.E46Coupe320cd,
        VehicleFamily.E9x => VehicleCatalog.E91Touring318d,
        VehicleFamily.F0x => VehicleCatalog.F06GranCoupe640d,
        VehicleFamily.Pq34 => VehicleCatalog.Golf4TdiArl,
        _ => petrol ? VehicleCatalog.Golf6Gti : VehicleCatalog.Golf5TdiBkd,
    };

    /// <summary>
    /// Volllastkennlinien aus der Werksangabe rückwärts rechnen: Aus dem Drehmomentverlauf folgt über Wirkungsgrad
    /// und Reibung die Einspritzmenge je Hub, daraus der Luftbedarf und der nötige Ladedruck.
    /// </summary>
    private static (TuneMap Tune, EngineSpec Engine) Calibrate(VehicleSpec source, EngineSpec engine)
    {
        var stock = source.StockTune;
        var petrol = engine.IsPetrol;
        var volumetric = !petrol ? 0.85 : engine.Turbocharged ? 0.92 : 1.06;
        var quantity = new double[stock.Axis.Count];
        var boost = new double[stock.Axis.Count];
        var factor = 1.0;
        for (var i = 0; i < quantity.Length; i++)
        {
            var rpm = stock.Axis[i];
            var lambda = petrol ? EnginePhysics.PetrolFullLoadLambda(rpm, stock.SmokeLambdaMin) : 1.45;
            var efficiency = petrol ? EnginePhysics.PetrolEfficiency(rpm) * Math.Pow(lambda, 0.85) : EnginePhysics.DieselEfficiency(rpm);
            var torque = FullLoadTorque(engine, rpm) + EnginePhysics.Friction(rpm, engine.DisplacementCc);
            quantity[i] = torque / EnginePhysics.IndicatedTorque(1, engine.Cylinders, efficiency);
            var air = quantity[i] * lambda * (petrol ? EnginePhysics.PetrolStoichiometry : EnginePhysics.DieselStoichiometry);
            if (engine.Turbocharged)
            {
                // Ladeluft im Modell etwa 45 °C; 3 % Reserve für die Regelung.
                boost[i] = Math.Max(StandardPressure + 40, air * 1.03 / EnginePhysics.AirMass(1, 318, engine.CylinderVolume, volumetric));
            }
            else
            {
                // Saugmotor: Der Luftdruck begrenzt die Füllung, den Rest gleicht der Wirkungsgradfaktor aus.
                boost[i] = StandardPressure - 8;
                factor = Math.Max(factor, air * 1.02 / EnginePhysics.AirMass(boost[i], 301, engine.CylinderVolume, volumetric));
            }
        }

        var boostMax = boost.Max();
        var start = TorqueStart(engine);
        var tune = new TuneMap(
            $"Serie ({engine.Code} {engine.PowerPs} PS)",
            stock.TorqueLimiter.With([.. quantity.Select(q => q / factor)]),
            stock.BoostTarget.With(boost),
            stock.RailTarget,
            stock.SmokeLambdaMin,
            boostMax + 300,
            petrol ? Math.Clamp(engine.PowerAtRpm + 700, 6300, 8000) : stock.RevLimitRpm);
        return (tune, engine with
        {
            EfficiencyFactor = factor,
            VolumetricEfficiency = volumetric,
            MaxRpm = Math.Max(engine.MaxRpm, tune.RevLimitRpm + 200),
            BoostCapabilityHpa = Math.Max(300, boostMax - StandardPressure) * 1.5,
            BoostSpoolRpm = Math.Min(source.Engine.BoostSpoolRpm, Math.Max(450, start - 850)),
        });
    }

    /// <summary>Volllastdrehmoment aus Werksangaben: Anstieg, Plateau, Abfall auf das Moment bei Nennleistung.</summary>
    private static double FullLoadTorque(EngineSpec engine, double rpm)
    {
        var start = TorqueStart(engine);
        var rated = engine.PowerPs * EnginePhysics.PowerConstant / engine.PowerAtRpm;
        var full = Math.Min(engine.TorqueNm, engine.PowerPs * EnginePhysics.PowerConstant / rpm);
        if (rpm >= engine.PowerAtRpm)
        {
            return rated * Math.Pow(engine.PowerAtRpm / rpm, 1.25);
        }

        if (rpm <= start)
        {
            return engine.TorqueNm * (engine.Turbocharged ? 0.62 + (0.38 * rpm / start) : 0.80 + (0.20 * rpm / start));
        }

        // Turbomotoren halten das Moment bis zum Ende des Plateaus, Saugmotoren fallen vom Scheitel weg ab.
        var end = engine.Turbocharged ? TorqueEnd(engine) : start;
        var fade = Math.Clamp((rpm - end) / Math.Max(1, engine.PowerAtRpm - end), 0, 1);
        return Math.Min(full, engine.TorqueNm + ((rated - engine.TorqueNm) * fade));
    }

    private static double TorqueStart(EngineSpec engine) => Int(Range(engine)[0]);

    private static double TorqueEnd(EngineSpec engine) => Math.Max(Int(Range(engine)[^1]), engine.IsPetrol ? 4000 : 2500);

    private static string[] Range(EngineSpec engine) => engine.TorqueRange.Replace(" 1/min", string.Empty, StringComparison.Ordinal).Split('–');

    private static DiagnosticConnection ConnectionFor(VehicleGeneration generation, VehicleSpec bodyBase)
    {
        var first = generation.Links[0];
        var kLine = first is LiveLink.BmwKLine or LiveLink.VagKwp1281;
        var line = kLine ? DiagnosticLine.KLine : generation.Links.Contains(LiveLink.BmwEnet) ? DiagnosticLine.CanOrEthernet : DiagnosticLine.Can;
        return new DiagnosticConnection(
            line,
            string.Join(" / ", generation.Links.Select(VehicleGenerations.Describe)),
            BridgePins7And8: kLine,
            bodyBase.Connection.ObdSocket,
            generation.CableNote);
    }

    /// <summary>Erfundene, aber formal passende FIN für das virtuelle Fahrzeug.</summary>
    private static string VinFor(VehicleGeneration generation, int year, int index)
    {
        var serial = (100_000 + (index * 37)).ToString(CultureInfo.InvariantCulture);
        if (generation.IsBmw)
        {
            return $"WBA{generation.Id.ToUpperInvariant().PadRight(4, '0')[..4]}00X{(char)('A' + (index % 8))}{serial}";
        }

        var maker = generation.Brand switch
        {
            "Audi" => "WAU",
            "Seat" => "VSS",
            "Škoda" => "TMB",
            _ => "WVW",
        };
        return $"{maker}ZZZ{generation.VinCodes[0]}Z{VinDecoder.YearCode(year)}W{serial}";
    }

    private static string BodyText(VehicleGeneration generation)
    {
        var name = generation.Name;
        foreach (var body in (ReadOnlySpan<string>)["Gran Coupé", "Coupé / Sportback", "Coupé", "Cabrio", "Touring", "Limousine"])
        {
            if (name.Contains(body, StringComparison.Ordinal))
            {
                return body;
            }
        }

        return name;
    }

    private static string CylinderText(int cylinders) => cylinders switch
    {
        3 => "Dreizylinder",
        4 => "Vierzylinder",
        _ => "Sechszylinder",
    };

    private static string KindText(string kind) => kind switch
    {
        "CR" => "Common-Rail-Diesel mit Turbolader",
        "PD" => "Pumpe-Düse-Diesel mit Turbolader",
        "TD" => "Benziner mit Direkteinspritzung und Aufladung",
        "TP" => "Benziner mit Saugrohreinspritzung und Aufladung",
        "ND" => "Saugbenziner mit Direkteinspritzung",
        _ => "Saugbenziner mit Saugrohreinspritzung",
    };

    private static string Slug(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                result.Append(c);
            }
            else if (result.Length > 0 && result[^1] != '-')
            {
                result.Append('-');
            }
        }

        return result.ToString().TrimEnd('-');
    }

    private static int Int(string text) => int.Parse(text, CultureInfo.InvariantCulture);
}
