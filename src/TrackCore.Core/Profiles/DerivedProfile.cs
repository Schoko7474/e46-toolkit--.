using TrackCore.Core.Vehicles;

namespace TrackCore.Core.Profiles;

/// <summary>
/// Simulator-Profil eines abgeleiteten Fahrzeugs: Motorsteuergerät und Motormesswerte vom Fahrzeug mit ähnlichem
/// Motor, Karosserie-Steuergeräte von der ähnlichen Plattform. Alles bleibt als „nicht bestätigt“ markiert.
/// Für das echte Fahrzeug gelten die Adressen aus <see cref="LiveProfiles"/>.
/// </summary>
internal static class DerivedProfile
{
    private const string EngineEcu = "DDE";

    public static VehicleProfile Create(VehicleSpec vehicle, VehicleProfile engineProfile, VehicleProfile bodyProfile)
    {
        var generation = vehicle.Generation;
        var engine = vehicle.Engine;
        var bodyEngine = bodyProfile.GetEcu(EngineEcu);
        var ecus = bodyProfile.Ecus
            .Where(e => e.Id != "EGS" || vehicle.Drivetrain.Automatic)
            .Where(e => e.Id != "EWS" || generation.AccessModule != "–")
            .Select(e => e.Id switch
            {
                EngineEcu => engineProfile.GetEcu(EngineEcu) with
                {
                    Address = bodyEngine.Address,
                    TesterAddress = bodyEngine.TesterAddress,
                    Ident = bodyEngine.Ident,
                    Odometer = bodyEngine.Odometer,
                    Vin = bodyEngine.Vin,
                    ShortName = engine.EcuKind,
                    Name = $"{engine.EcuKind} – {engine.EcuName} ({engine.Code})",
                },
                "GM5" => Rename(e, BodyModule(generation), "Karosserie- und Komfortelektronik"),
                "LSZ" => Rename(e, generation.LightModule, "Lichtsteuerung"),
                "EWS" => Rename(e, generation.AccessModule, "Zugang und Wegfahrsperre"),
                _ => e,
            })
            .ToList();
        var measurements = engineProfile.Measurements
            .Where(m => m.EcuId == EngineEcu && Applies(m.Id, engine))
            .Concat(bodyProfile.Measurements.Where(m => m.EcuId != EngineEcu))
            .ToList();
        var charts = engineProfile.Charts.Where(c => measurements.Any(m => m.Chart == c.Id)).ToList();
        return new VehicleProfile
        {
            Id = vehicle.Id,
            Name = $"{vehicle.Name} – {engine.Code} ({engine.PowerPs} PS)",
            Description = bodyProfile.Description,
            Disclaimer = bodyProfile.Disclaimer,
            Lines = bodyProfile.Lines,
            Ecus = ecus,
            Measurements = measurements,
            Charts = charts,
        };
    }

    /// <summary>Bezeichnung des zentralen Karosserie-Steuergeräts je Baureihe.</summary>
    internal static string BodyModule(VehicleGeneration generation) => generation switch
    {
        { Id: "e36" or "e39" } => "ZKE",
        { Family: VehicleFamily.E46 } => "GM5",
        { Id: "e60" or "e61" or "e63" or "e64" } => "KGM",
        { Family: VehicleFamily.E9x } => "JBE",
        { LightModule: "FEM" or "BDC" } => generation.LightModule,
        { Family: VehicleFamily.F0x } => "JBBF",
        _ => "KSG",
    };

    private static EcuDefinition Rename(EcuDefinition ecu, string shortName, string purpose) =>
        ecu.Label == shortName ? ecu : ecu with { ShortName = shortName, Name = $"{shortName} – {purpose}" };

    private static bool Applies(string id, EngineSpec engine)
    {
        foreach (var perCylinder in (ReadOnlySpan<string>)["inj_corr_", "smooth_", "pd_dev_"])
        {
            if (id.StartsWith(perCylinder, StringComparison.Ordinal))
            {
                return id[^1] - '0' <= engine.Cylinders;
            }
        }

        return (engine.HasDpf || !id.StartsWith("dpf_", StringComparison.Ordinal)) &&
               (engine.Injection != InjectionSystem.PortInjection || !id.StartsWith("rail_", StringComparison.Ordinal));
    }
}
