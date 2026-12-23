using TrackCore.Core.Vehicles;

namespace TrackCore.Simulator;

/// <summary>
/// Hardware-Setup für den virtuellen Rollenprüfstand: reine Rennstrecken- und Testfahrzeuge ohne Straßenzulassung.
/// <para>
/// Verändert ausschließlich das Motormodell des Simulators (Abgasgegendruck, Füllung, Ansprechverhalten,
/// Temperaturen). Es entsteht kein Datenstand: Weder .bin-Dateien noch Fehlerspeicher oder Diagnose am echten
/// Fahrzeug ändern sich, und Messungen damit zählen nicht für die Freigabe eines Datenstands.
/// </para>
/// </summary>
public sealed record RaceHardware
{
    /// <summary>Serienzustand.</summary>
    public static RaceHardware Stock { get; } = new();

    /// <summary>Downpipe mit Sportkat ohne Gegendruck des Partikelfilters.</summary>
    public bool Downpipe { get; init; }

    /// <summary>Abgasrückführung verschlossen (nur Diesel).</summary>
    public bool EgrClosed { get; init; }

    /// <summary>Drallklappen entfernt (nur Common-Rail-Diesel).</summary>
    public bool SwirlFlapsRemoved { get; init; }

    /// <summary>Elektronische Höchstgeschwindigkeitsbegrenzung aufgehoben.</summary>
    public bool SpeedLimiterRemoved { get; init; }

    public bool IsStock => this == Stock;

    public static bool HasEgr(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return !vehicle.Engine.IsPetrol;
    }

    public static bool HasSwirlFlaps(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return !vehicle.Engine.IsPetrol && !vehicle.Engine.IsUnitInjector;
    }

    public static bool HasSpeedLimiter(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return vehicle.Drivetrain.SpeedLimiterKmh is not null;
    }

    /// <summary>Nur was es an diesem Fahrzeug gibt; gesperrte Fahrzeuge bleiben immer im Serienzustand.</summary>
    public RaceHardware For(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return vehicle.TuningUnlocked
            ? new RaceHardware
            {
                Downpipe = Downpipe && vehicle.Engine.Turbocharged,
                EgrClosed = EgrClosed && HasEgr(vehicle),
                SwirlFlapsRemoved = SwirlFlapsRemoved && HasSwirlFlaps(vehicle),
                SpeedLimiterRemoved = SpeedLimiterRemoved && HasSpeedLimiter(vehicle),
            }
            : Stock;
    }
}
