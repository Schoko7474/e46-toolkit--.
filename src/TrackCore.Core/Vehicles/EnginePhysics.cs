namespace TrackCore.Core.Vehicles;

/// <summary>Grundgrößen des Motormodells, die Simulator und Fahrzeugkatalog gemeinsam nutzen.</summary>
public static class EnginePhysics
{
    /// <summary>Heizwert in kJ/g bzw. J/mg.</summary>
    public const double FuelEnergyPerMg = 42.8;

    public const double DieselStoichiometry = 14.5;
    public const double PetrolStoichiometry = 14.7;

    /// <summary>PS = Nm × 1/min ÷ 7023,5.</summary>
    public const double PowerConstant = 7023.5;

    /// <summary>Indizierter Wirkungsgrad eines Turbodiesels über der Drehzahl.</summary>
    public static double DieselEfficiency(double rpm) => rpm switch
    {
        < 1500 => 0.41 + ((rpm - 1000) / 500 * 0.01),
        < 2000 => 0.42 + ((rpm - 1500) / 500 * 0.01),
        < 2500 => 0.43,
        _ => Math.Max(0.37, 0.43 - ((rpm - 2500) / 500 * 0.01)),
    };

    /// <summary>Indizierter Wirkungsgrad eines Benziners über der Drehzahl.</summary>
    public static double PetrolEfficiency(double rpm) => rpm switch
    {
        < 1500 => 0.330,
        < 3000 => 0.330 + ((rpm - 1500) / 1500 * 0.028),
        < 4500 => 0.358,
        _ => Math.Max(0.315, 0.358 - ((rpm - 4500) / 500 * 0.007)),
    };

    /// <summary>Reibmoment in Nm.</summary>
    public static double Friction(double rpm, double displacementCc) =>
        rpm > 1 ? (18 + (0.0045 * rpm)) * displacementCc / 1995 : 0;

    /// <summary>Indiziertes Drehmoment in Nm bei einer Einspritzmenge in mg/Hub.</summary>
    public static double IndicatedTorque(double milligrams, int cylinders, double efficiency) =>
        milligrams * (FuelEnergyPerMg / Math.PI) * (cylinders / 4.0) * efficiency;

    /// <summary>Frischluft je Hub in mg bei absolutem Ladedruck in hPa.</summary>
    public static double AirMass(double pressureHpa, double chargeKelvin, double cylinderVolume, double volumetricEfficiency) =>
        volumetricEfficiency * (pressureHpa * 100 / (287 * chargeKelvin)) * cylinderVolume * 1e6;

    /// <summary>λ-Sollwert des Benziners bei Volllast: Anreicherung nimmt mit der Drehzahl zu.</summary>
    public static double PetrolFullLoadLambda(double rpm, double richest) =>
        1 - ((1 - richest) * Math.Clamp((rpm - 1500) / 2500, 0.35, 1));
}
