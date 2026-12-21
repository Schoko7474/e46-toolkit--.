using E46.Core.Profiles;

namespace E46.Simulator;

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
        };

    public static VirtualKLineBus Create(VehicleProfile profile, SimulatorOptions? options = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        options ??= new SimulatorOptions();
        time ??= TimeProvider.System;

        var engine = new EngineModel(options, time);
        var body = new BodyModel(engine, time);
        var signals = new SimSignalSource(profile, engine, body);
        var ecus = new List<VirtualEcu>();
        foreach (var ecu in profile.Ecus)
        {
            var line = profile.GetLine(ecu);
            var ident = DefaultIdent.TryGetValue(ecu.Id, out var values)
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

        return new VirtualKLineBus(ecus, engine, body, options, time);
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
