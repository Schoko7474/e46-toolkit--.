using System.Globalization;

namespace TrackCore.Core.Tuning;

/// <summary>Eine Kennlinie über der Drehzahl (lineare Interpolation, außen konstant).</summary>
public sealed class RpmCurve
{
    /// <param name="axis">Drehzahlachse (Standard: <see cref="TuneMap.RpmAxis"/>, Diesel).</param>
    public RpmCurve(string id, string name, string unit, IReadOnlyList<double> values, IReadOnlyList<double>? axis = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        Axis = axis ?? TuneMap.RpmAxis;
        if (values.Count != Axis.Count)
        {
            throw new ArgumentException($"Kennlinie '{id}' braucht {Axis.Count} Stützstellen, hat {values.Count}.", nameof(values));
        }

        Id = id;
        Name = name;
        Unit = unit;
        Values = [.. values];
    }

    public string Id { get; }

    public string Name { get; }

    public string Unit { get; }

    public IReadOnlyList<double> Values { get; }

    /// <summary>Drehzahlen der Stützstellen [1/min].</summary>
    public IReadOnlyList<double> Axis { get; }

    public double Max => Values.Max();

    public double At(double rpm)
    {
        var axis = Axis;
        if (rpm <= axis[0])
        {
            return Values[0];
        }

        for (var i = 1; i < axis.Count; i++)
        {
            if (rpm <= axis[i])
            {
                var t = (rpm - axis[i - 1]) / (axis[i] - axis[i - 1]);
                return Values[i - 1] + ((Values[i] - Values[i - 1]) * t);
            }
        }

        return Values[^1];
    }

    public RpmCurve With(IReadOnlyList<double> values) => new(Id, Name, Unit, values, Axis);

    public RpmCurve Scale(double factor) => With([.. Values.Select(v => v * factor)]);

    public override string ToString() =>
        $"{Name}: {string.Join(" ", Values.Select(v => v.ToString("0.#", CultureInfo.InvariantCulture)))} {Unit}";
}

/// <summary>
/// Vereinfachter Datenstand der DDE für Simulator und Prüfstand: die Volllast-Kennlinien,
/// die Leistung, Ladedruck, Raildruck und Abgastemperatur bestimmen.
/// Echte EDC16-Kennfelder sind meist zweidimensional (Drehzahl × Menge); hier werden nur die
/// Volllast-Schnitte betrachtet – genau die, die bei Stage 1 verändert werden.
/// </summary>
public sealed class TuneMap
{
    /// <summary>Drehzahlachse der Diesel-Kennlinien [1/min] (Standard).</summary>
    public static IReadOnlyList<double> RpmAxis { get; } = [1000, 1250, 1500, 1750, 2000, 2500, 3000, 3500, 4000, 4500, 4750];

    /// <summary>Drehzahlachse der Benziner-Kennlinien [1/min] (gleich viele Stützstellen, bis 7000).</summary>
    public static IReadOnlyList<double> PetrolRpmAxis { get; } = [1000, 1500, 2000, 2500, 3000, 3500, 4000, 5000, 6000, 6500, 7000];

    public TuneMap(
        string name,
        RpmCurve torqueLimiter,
        RpmCurve boostTarget,
        RpmCurve railTarget,
        double smokeLambdaMin,
        double boostLimitHpa,
        double revLimitRpm)
    {
        ArgumentNullException.ThrowIfNull(torqueLimiter);
        ArgumentNullException.ThrowIfNull(boostTarget);
        ArgumentNullException.ThrowIfNull(railTarget);
        if (!torqueLimiter.Axis.SequenceEqual(boostTarget.Axis) || !torqueLimiter.Axis.SequenceEqual(railTarget.Axis))
        {
            throw new ArgumentException("Alle Kennlinien eines Datenstands brauchen dieselbe Drehzahlachse.", nameof(boostTarget));
        }

        Name = name;
        TorqueLimiter = torqueLimiter;
        BoostTarget = boostTarget;
        RailTarget = railTarget;
        SmokeLambdaMin = smokeLambdaMin;
        BoostLimitHpa = boostLimitHpa;
        RevLimitRpm = revLimitRpm;
    }

    /// <summary>Serienstand M47TU 150 PS (Modellannahme, plausibel abgestimmt: ~150 PS / ~330 Nm).</summary>
    public static TuneMap Stock { get; } = new(
        "Serie (M47TU 150 PS)",
        new RpmCurve(Ids.TorqueLimiter, "Drehmomentbegrenzer (max. Menge)", "mg/Hub", [33, 41, 50, 56.5, 61, 61.5, 60.5, 58, 55, 46, 33]),
        new RpmCurve(Ids.BoostTarget, "Ladedruck-Soll Volllast (absolut)", "hPa", [1150, 1500, 1950, 2350, 2450, 2450, 2450, 2420, 2380, 2250, 2150]),
        new RpmCurve(Ids.RailTarget, "Raildruck-Soll Volllast", "bar", [700, 900, 1100, 1300, 1450, 1550, 1600, 1600, 1600, 1600, 1550]),
        smokeLambdaMin: 1.20,
        boostLimitHpa: 2650,
        revLimitRpm: 4750);

    public string Name { get; }

    /// <summary>Drehzahlachse dieses Datenstands [1/min].</summary>
    public IReadOnlyList<double> Axis => TorqueLimiter.Axis;

    /// <summary>Maximale Einspritzmenge je Drehzahl (bestimmt das Drehmoment).</summary>
    public RpmCurve TorqueLimiter { get; }

    /// <summary>Ladedruck-Sollwert bei Volllast (absolut).</summary>
    public RpmCurve BoostTarget { get; }

    /// <summary>Raildruck-Sollwert bei Volllast.</summary>
    public RpmCurve RailTarget { get; }

    /// <summary>Rauchbegrenzer: kleinstes zugelassenes Lambda (Luft/Kraftstoff-Verhältnis).</summary>
    public double SmokeLambdaMin { get; }

    /// <summary>Ladedruck-Abschaltschwelle der DDE (Überladeschutz, absolut).</summary>
    public double BoostLimitHpa { get; }

    /// <summary>Abregeldrehzahl.</summary>
    public double RevLimitRpm { get; }

    public IEnumerable<RpmCurve> Curves => [TorqueLimiter, BoostTarget, RailTarget];

    public TuneMap With(
        string? name = null,
        RpmCurve? torqueLimiter = null,
        RpmCurve? boostTarget = null,
        RpmCurve? railTarget = null,
        double? smokeLambdaMin = null,
        double? boostLimitHpa = null,
        double? revLimitRpm = null) =>
        new(
            name ?? Name,
            torqueLimiter ?? TorqueLimiter,
            boostTarget ?? BoostTarget,
            railTarget ?? RailTarget,
            smokeLambdaMin ?? SmokeLambdaMin,
            boostLimitHpa ?? BoostLimitHpa,
            revLimitRpm ?? RevLimitRpm);

    /// <summary>Kennungen der Kennlinien (für Definitionsdateien).</summary>
    public static class Ids
    {
        public const string TorqueLimiter = "torque_limiter";
        public const string BoostTarget = "boost_target";
        public const string RailTarget = "rail_target";
        public const string SmokeLambdaMin = "smoke_lambda_min";
        public const string BoostLimit = "boost_limit";
        public const string RevLimit = "rev_limit";
    }
}
