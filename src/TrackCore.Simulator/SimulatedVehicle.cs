using TrackCore.Core.Profiles;
using TrackCore.Core.Vehicles;

namespace TrackCore.Simulator;

/// <summary>Baut aus einem Fahrzeugprofil ein komplettes virtuelles Fahrzeug.</summary>
public static class SimulatedVehicle
{
    /// <summary>Identifikationswerte der simulierten Steuergeräte (Feldname → Wert).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> DefaultIdent { get; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            ["DDE"] = new Dictionary<string, string>
            {
                ["BMW-Teilenummer"] = "7791190",
                ["Bosch-Hardware-Nr."] = "0281010565",
                ["Bosch-Software-Nr."] = "1037SIM001",
                ["Codier-Index"] = "0B",
                ["Diagnose-Index"] = "21",
                ["Herstelldatum (KW/Jahr)"] = "2203",
            },
            ["GM5"] = Ds2Ident("6900051", "0A", "04", "12", "01", "1503", "02", "07"),
            ["LSZ"] = Ds2Ident("6900052", "05", "03", "0E", "01", "4102", "0C", "11"),
            ["KOMBI"] = Ds2Ident("6900053", "1C", "09", "2A", "02", "0903", "04", "23"),
            ["EWS"] = Ds2Ident("6901964", "03", "02", "11", "01", "3802", "07", "15"),
            ["DSC"] = Ds2Ident("6759045", "06", "04", "19", "01", "1003", "05", "18"),
            ["SRS"] = Ds2Ident("6905023", "04", "03", "13", "01", "0703", "06", "0D"),
            ["EGS"] = Ds2Ident("7551523", "07", "05", "20", "01", "1203", "08", "1A"),
            ["IHKA"] = Ds2Ident("6902664", "0B", "05", "17", "01", "2102", "03", "0A"),
            ["PDC"] = Ds2Ident("6907187", "02", "01", "0C", "01", "1103", "0D", "06"),
        };

    /// <summary>Identifikationswerte der simulierten Steuergeräte für ein Fahrzeug.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> IdentFor(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        if (!vehicle.IsReference)
        {
            return DerivedIdent(vehicle);
        }

        switch (vehicle.Engine.Code)
        {
            case "M57TU":
                return new Dictionary<string, IReadOnlyDictionary<string, string>>(DefaultIdent, StringComparer.Ordinal)
                {
                    ["DDE"] = DdeIdent("7794627", "0281011414", vehicle.SimSoftwareIdent, "0D", "23", "1104"),
                };
            case "N54":
            {
                var e90 = new Dictionary<string, IReadOnlyDictionary<string, string>>(IdentFor(VehicleCatalog.E91Touring318d), StringComparer.Ordinal);
                e90["DDE"] = DdeIdent("7584643", "5WK9360105", vehicle.SimSoftwareIdent, "0F", "2D", "2107");
                return e90;
            }

            case "ARL":
                return Vag("1J0", "038906019LJ", "7354", "0281011204", vehicle.SimSoftwareIdent, "00002", "1J0959799AH", "1J0920826C", "1J0907044CA");
            case "BKD":
                return Vag("1K0", "03G906016FE", "9397", "0281012113", vehicle.SimSoftwareIdent, "00072", "1K0959433CT", "1K0920863B", "1K0907044BS");
            case "CCZB":
                return Vag("5K0", "5K0907115E", "0020", "0261S06365", vehicle.SimSoftwareIdent, "00414", "5K0959433AB", "5K0920870B", "5K0907044BP");
        }

        return vehicle.Family switch
        {
            VehicleFamily.E46 => DefaultIdent,
            VehicleFamily.E9x => new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
            {
                ["DDE"] = DdeIdent("7811618", "0281013251", "1037SIM047", "0E", "2C", "1907"),
                ["GM5"] = Ds2Ident("9147218", "11", "07", "2E", "03", "2407", "02", "31"),
                ["LSZ"] = Ds2Ident("9164476", "0C", "05", "24", "03", "1807", "0C", "28"),
                ["KOMBI"] = Ds2Ident("9187331", "21", "0B", "3A", "03", "2207", "04", "42"),
                ["EWS"] = Ds2Ident("9147213", "07", "04", "22", "03", "1507", "07", "33"),
                ["DSC"] = Ds2Ident("6778238", "0A", "06", "2C", "03", "1707", "05", "2F"),
                ["SRS"] = Ds2Ident("9159724", "08", "05", "1F", "03", "1607", "06", "21"),
                ["EGS"] = Ds2Ident("7591595", "0B", "07", "31", "03", "2007", "08", "36"),
                ["IHKA"] = Ds2Ident("9182301", "0D", "06", "1B", "03", "1407", "03", "12"),
                ["PDC"] = Ds2Ident("9145372", "05", "02", "14", "03", "1307", "0D", "09"),
            },
            _ => new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
            {
                ["DDE"] = DdeIdent("8517843", "0281019741", "1037SIM057", "11", "3F", "0913"),
                ["GM5"] = Ds2Ident("9259027", "18", "0A", "4C", "04", "0613", "02", "52"),
                ["LSZ"] = Ds2Ident("9266961", "15", "08", "47", "04", "0713", "0C", "4E"),
                ["KOMBI"] = Ds2Ident("9283012", "2C", "0E", "61", "04", "0813", "04", "6A"),
                ["EWS"] = Ds2Ident("9258346", "0E", "09", "3C", "04", "0513", "07", "55"),
                ["DSC"] = Ds2Ident("6850332", "10", "09", "41", "04", "0813", "05", "4A"),
                ["SRS"] = Ds2Ident("9266970", "0C", "07", "38", "04", "0713", "06", "35"),
                ["IHKA"] = Ds2Ident("9257421", "12", "07", "33", "04", "0613", "03", "2B"),
                ["PDC"] = Ds2Ident("9257395", "09", "04", "26", "04", "0713", "0D", "1E"),
                ["EGS"] = Ds2Ident("8618543", "0A", "06", "35", "04", "0913", "08", "40"),
            },
        };
    }

    /// <summary>
    /// Diagnosefahrzeug: Kennungen der ähnlichen Plattform (Beispielwerte). Bei VAG steht vorn die
    /// Baureihe aus der Teilenummernlogik (z. B. 3C0 für den Passat).
    /// </summary>
    private static Dictionary<string, IReadOnlyDictionary<string, string>> DerivedIdent(VehicleSpec vehicle)
    {
        if (vehicle.IsVag)
        {
            var platform = vehicle.Generation.VinCodes[0] + "0";
            var engine = vehicle.Engine.IsPetrol ? $"{platform}907115" : $"{platform}906016";
            return Vag(platform, engine, "0010", "0281SIM001", vehicle.SimSoftwareIdent, "00072", $"{platform}959433", $"{platform}920870", $"{platform}907044");
        }

        var ident = new Dictionary<string, IReadOnlyDictionary<string, string>>(IdentFor(VehicleCatalog.Get(vehicle.BodyBaseId!)), StringComparer.Ordinal);
        ident["DDE"] = DdeIdent("7800000", "0281SIM001", vehicle.SimSoftwareIdent, "01", "10", $"25{vehicle.Year % 100:00}");
        return ident;
    }

    public static VirtualKLineBus Create(VehicleProfile profile, SimulatorOptions? options = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        options ??= new SimulatorOptions();
        time ??= TimeProvider.System;

        var engine = new EngineModel(options, time);
        var body = new BodyModel(engine, time, profile.Ecus.Where(e => e.Protocol == EcuProtocol.Ds2).Select(e => e.Id));
        var service = new ServiceModel(engine, time, body);
        var signals = new SimSignalSource(profile, engine, body, service);
        var ecus = new List<VirtualEcu>();
        var identValues = IdentFor(options.Vehicle);
        foreach (var ecu in profile.Ecus)
        {
            var line = profile.GetLine(ecu);
            var ident = identValues.TryGetValue(ecu.Id, out var values)
                ? values
                : new Dictionary<string, string>();
            ecus.Add(ecu.Protocol switch
            {
                EcuProtocol.Ds2 => new SimDs2Ecu(ecu, line, signals, ident, TimeSpan.FromMilliseconds(options.Ds2ResponseLatencyMs)),
                EcuProtocol.Kwp2000 => new SimKwpEcu(
                    ecu,
                    line,
                    signals,
                    ident,
                    TimeSpan.FromMilliseconds(options.KwpResponseLatencyMs),
                    TimeSpan.FromMilliseconds(options.WakeupWindowMs),
                    time),
                _ => throw new NotSupportedException(ecu.Protocol.ToString()),
            });
        }

        return new VirtualKLineBus(ecus, engine, body, options, time) { Service = service };
    }

    private static Dictionary<string, string> DdeIdent(string part, string hw, string sw, string coding, string diag, string date) => new()
    {
        ["BMW-Teilenummer"] = part,
        ["Bosch-Hardware-Nr."] = hw,
        ["Bosch-Software-Nr."] = sw,
        ["Hardware-Nr."] = hw,
        ["Software-Nr."] = sw,
        ["Codier-Index"] = coding,
        ["Diagnose-Index"] = diag,
        ["Herstelldatum (KW/Jahr)"] = date,
    };

    /// <summary>Kennungen eines VAG-Fahrzeugs (Teilenummern im VAG-Schema, Beispielwerte).</summary>
    private static Dictionary<string, IReadOnlyDictionary<string, string>> Vag(
        string platform, string enginePart, string engineSoftware, string hardware, string software, string coding, string comfort, string cluster, string climate)
    {
        Dictionary<string, string> Body(string part, string sw, string code) => new()
        {
            ["Teilenummer"] = part,
            ["Software-Stand"] = sw,
            ["Codierung"] = code,
        };

        return new(StringComparer.Ordinal)
        {
            ["DDE"] = new Dictionary<string, string>
            {
                ["Teilenummer"] = enginePart,
                ["Software-Stand"] = engineSoftware,
                ["Bosch-Hardware-Nr."] = hardware,
                ["Bosch-Software-Nr."] = software,
                ["Codierung"] = coding,
            },
            ["GM5"] = Body(comfort, "0001", "00259"),
            ["LSZ"] = Body($"{platform}937049", "0052", "00006"),
            ["KOMBI"] = Body(cluster, "0721", "00142"),
            ["EWS"] = Body(cluster, "0721", "00000"),
            ["DSC"] = Body($"{platform}907379", "0101", "00021"),
            ["SRS"] = Body($"{platform}909605", "0015", "00067"),
            ["EGS"] = Body($"{platform}927750", "0880", "00000"),
            ["IHKA"] = Body(climate, "0140", "00100"),
            ["PDC"] = Body($"{platform}919475", "0303", "01106"),
        };
    }

    private static Dictionary<string, string> Ds2Ident(
        string part,
        string hw,
        string coding,
        string diag,
        string bus,
        string date,
        string supplier,
        string sw) => new()
    {
        ["BMW-Teilenummer"] = part,
        ["Hardware-Index"] = hw,
        ["Codier-Index"] = coding,
        ["Diagnose-Index"] = diag,
        ["Bus-Index"] = bus,
        ["Herstelldatum (KW/Jahr)"] = date,
        ["Lieferant"] = supplier,
        ["Software-Stand"] = sw,
    };
}
