using TrackCore.Core.Tuning;
using TrackCore.Core.Vehicles;

namespace TrackCore.Tuning.EcuFiles;

/// <summary>Was die Volllast einer Datei bestimmt: kleinster Begrenzer, Fahrerwunsch bei Vollgas, Druck-Sollwerte.</summary>
internal sealed class FullLoad
{
    /// <summary>Ab diesem Anteil der Lastachse zählt eine Spalte zur Volllast.</summary>
    private const double UpperLoad = 0.8;

    private readonly ILookup<MapRole, (MapGrid Grid, double[] Values)> _maps;

    /// <param name="values">Umgerechnete Werte je Kennfeld aus der untersuchten Datei.</param>
    private FullLoad(IEnumerable<(MapGrid Grid, double[] Values)> values) => _maps = values.ToLookup(v => v.Grid.Map.Role);

    public static FullLoad Read(IReadOnlyList<MapGrid> grids, byte[] file) =>
        new(grids.Select(g => (g, Values: g.Map.Read(file))).Where(v => v.Values is not null).Select(v => (v.g, v.Values!)));

    public bool Has(MapRole role) => _maps.Contains(role);

    /// <summary>Kleinster Drehmomentbegrenzer bei dieser Drehzahl: Nur er bestimmt, was ankommt.</summary>
    /// <param name="only">Beschränkt den Vergleich auf bestimmte Begrenzer (null: alle).</param>
    public double Limiter(double rpm, IReadOnlySet<MapGrid>? only = null) =>
        _maps[MapRole.Limiter].Where(m => only is null || only.Contains(m.Grid)).Min(m => m.Grid.At(m.Values, rpm, m.Grid.LoadCount - 1));

    /// <summary>Begrenzer, deren Werte sich zwischen beiden Dateien unterscheiden.</summary>
    public IReadOnlySet<MapGrid> ChangedLimiters(FullLoad other) =>
        _maps[MapRole.Limiter].Zip(other._maps[MapRole.Limiter]).Where(p => !p.First.Values.AsSpan().SequenceEqual(p.Second.Values)).Select(p => p.First.Grid).ToHashSet();

    /// <summary>Angefordertes Drehmoment bei Vollgas (ohne Fahrerwunsch-Kennfeld unbegrenzt).</summary>
    public double Wish(double rpm) => _maps[MapRole.DriverWish].Select(m => m.Grid.At(m.Values, rpm, m.Grid.LoadCount - 1)).DefaultIfEmpty(double.PositiveInfinity).Max();

    /// <summary>Höchstes Drehmoment, das alle Begrenzer zusammen zulassen.</summary>
    public double PeakLimiter() => _maps[MapRole.Limiter].SelectMany(m => m.Grid.Rpm).Distinct().Select(r => Limiter(r)).DefaultIfEmpty(0).Max();

    /// <summary>
    /// Verhältnis der Sollwerte zweier Dateien im oberen Lastbereich: je Kennfeld und Lastspalte gebildet, davon das
    /// kleinste oder das größte.
    /// </summary>
    public double Ratio(FullLoad original, MapRole role, double rpm, bool smallest)
    {
        var ratios = _maps[role].Zip(original._maps[role]).SelectMany(p =>
            Enumerable.Range(0, p.First.Grid.LoadCount)
                .Where(l => p.First.Grid.Load.Length == 0 || p.First.Grid.Load[l] >= UpperLoad * p.First.Grid.Load[^1])
                .Select(l => (Own: p.First.Grid.At(p.First.Values, rpm, l), Before: p.Second.Grid.At(p.Second.Values, rpm, l)))
                .Where(v => v.Before > 0)
                .Select(v => v.Own / v.Before)).ToList();
        return ratios.Count == 0 ? 1 : smallest ? ratios.Min() : ratios.Max();
    }
}

/// <summary>Schätzung für die Volllast des M47TU: Abgastemperatur, Leistung und Drehmoment vor und nach der Änderung.</summary>
public sealed record ThermalEstimate(double EgtBefore, double EgtAfter, double PowerPs, double TorqueNm)
{
    public double Rise => EgtAfter - EgtBefore;
}

/// <summary>
/// Überträgt die Änderungen eines echten Datenstands auf das Motormodell des Prüfstands: Die Serienkurven des M47TU
/// werden im selben Verhältnis angehoben wie Begrenzer, Ladedruck und Raildruck in der Datei. Der Rauchbegrenzer
/// gilt dabei als offen, weil seine Lage in der Datei nicht bekannt ist; die Schätzung liegt damit eher zu hoch.
/// Eine Messung ersetzt sie nicht.
/// </summary>
internal static class ThermalModel
{
    /// <summary>Größere Verhältnisse stammen von aufgehobenen Begrenzern; das Modell rechnet dann mit diesem Wert.</summary>
    private const double MaxRatio = 2.0;

    private static readonly Lazy<DynoResult> Stock = new(() => DynoRunner.Run(TuneMap.Stock.With(smokeLambdaMin: 1.0)));

    /// <summary>Für diesen Motor sind Modell und Schadensgrenzen abgestimmt.</summary>
    public static bool Knows(VehicleSpec vehicle) => vehicle.Engine.Code == "M47TU";

    public static ThermalEstimate Estimate(FullLoad before, FullLoad after)
    {
        var stock = TuneMap.Stock;
        var raised = before.ChangedLimiters(after);
        var torque = stock.TorqueLimiter.With([.. stock.TorqueLimiter.Values.Select((v, i) => v * Torque(before, after, raised, stock.Axis[i]))]);

        // Weniger Luft macht heißer: Beim Ladedruck zählt die kleinste Anhebung, beim Raildruck die größte.
        var boost = stock.BoostTarget.With([.. stock.BoostTarget.Values.Select((v, i) => v * Limit(after.Ratio(before, MapRole.Boost, stock.Axis[i], smallest: true)))]);
        var rail = stock.RailTarget.With([.. stock.RailTarget.Values.Select((v, i) => v * Limit(after.Ratio(before, MapRole.Rail, stock.Axis[i], smallest: false)))]);
        var changed = torque.Values.Zip(stock.TorqueLimiter.Values).Concat(boost.Values.Zip(stock.BoostTarget.Values)).Concat(rail.Values.Zip(stock.RailTarget.Values))
            .Any(p => Math.Abs((p.First / p.Second) - 1) > 0.002);
        var result = changed
            ? DynoRunner.Run(stock.With(torqueLimiter: torque, boostTarget: boost, railTarget: rail, smokeLambdaMin: 1.0, boostLimitHpa: 5000))
            : Stock.Value;
        return new ThermalEstimate(Stock.Value.Points.Max(p => p.EgtC), result.Points.Max(p => p.EgtC), result.PeakPower.PowerPs, result.PeakTorque.TorqueNm);
    }

    /// <summary>
    /// Anhebung des Drehmoments bei einer Drehzahl, vorsichtig gerechnet: Es zählt der höchste Wert aus allen
    /// Begrenzern, aus den geänderten allein und aus dem Fahrerwunsch. Ein unverändert niedriger Begrenzer, der an
    /// diesem Auto gar nicht wirkt (z. B. für ein Automatikgetriebe), darf eine Anhebung nicht verdecken.
    /// </summary>
    private static double Torque(FullLoad before, FullLoad after, IReadOnlySet<MapGrid> raised, double rpm)
    {
        double Part(double own, double serial) => serial > 0 ? own / serial : own > 0 ? MaxRatio : 1;
        var limiter = Part(after.Limiter(rpm), before.Limiter(rpm));
        var reached = Part(Math.Min(after.Limiter(rpm), after.Wish(rpm)), Math.Min(before.Limiter(rpm), before.Wish(rpm)));
        var changed = raised.Count == 0 ? 1 : Part(after.Limiter(rpm, raised), before.Limiter(rpm, raised));
        return Limit(Math.Max(limiter, Math.Max(reached, changed)));
    }

    private static double Limit(double ratio) => Math.Clamp(ratio, 0.5, MaxRatio);
}
