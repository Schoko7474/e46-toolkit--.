namespace TrackCore.Core.Vehicles;

/// <summary>Eine Baureihe mit den Generationen, die in einem Baujahr gebaut wurden (2012: 3er mit E91, E92, F30 …).</summary>
public sealed record VehicleSeries(string Name, IReadOnlyList<VehicleGeneration> Generations)
{
    /// <summary>Baureihencodes, z. B. „E91 · E92 · F30“.</summary>
    public string Codes => string.Join(" · ", Generations.Select(g => g.ShortName));

    public override string ToString() => $"{Name} ({Codes})";
}

/// <summary>
/// Stufenweise Auswahl Marke → Baujahr → Baureihe → Modell/Motor. Maßgeblich sind immer die Bauzeiten der
/// einzelnen Modelle, nicht die der Generation: So erscheint nie ein Fahrzeug, das es in dem Jahr nicht gab.
/// </summary>
public static class VehicleSelection
{
    /// <summary>Baujahre mit mindestens einem Modell der Marke, aufsteigend.</summary>
    public static IReadOnlyList<int> YearsOf(string brand) =>
        [.. VehicleCatalog.All.Where(v => v.Generation.Brand == brand).SelectMany(v => v.Years).Distinct().Order()];

    /// <summary>Baureihen, die in diesem Jahr gebaut wurden, in Katalogreihenfolge.</summary>
    public static IReadOnlyList<VehicleSeries> SeriesOf(string brand, int year)
    {
        var built = VehicleCatalog.All.Where(v => WasBuilt(v, year)).Select(v => v.GenerationId).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. VehicleGenerations.OfBrand(brand)
                .Where(g => built.Contains(g.Id))
                .GroupBy(g => g.Series)
                .Select(g => new VehicleSeries(g.Key, [.. g])),
        ];
    }

    /// <summary>Alle Modelle mit Motor für Baureihe und Baujahr: je Generation erst Diesel, dann Benziner, nach Leistung.</summary>
    public static IReadOnlyList<VehicleSpec> ModelsOf(string brand, int year, string series) =>
    [
        .. VehicleGenerations.OfBrand(brand)
            .Where(g => g.Series == series)
            .SelectMany(g => VehicleCatalog.All
                .Where(v => v.GenerationId == g.Id && WasBuilt(v, year))
                .OrderBy(v => v.Engine.IsPetrol)
                .ThenBy(v => v.Engine.PowerPs)
                .ThenBy(v => v.YearFrom)),
    ];

    /// <summary>
    /// Modell, das der bisherigen Auswahl am nächsten kommt: dasselbe, sonst gleicher Name in derselben
    /// Generation (320d mit dem Motor des Jahres), dann gleicher Name in einer anderen, dann gleicher Kraftstoff.
    /// </summary>
    public static VehicleSpec? Closest(IReadOnlyList<VehicleSpec> models, VehicleSpec? previous)
    {
        ArgumentNullException.ThrowIfNull(models);
        if (previous is null)
        {
            return models.FirstOrDefault();
        }

        var name = BaseName(previous);
        return models
            .OrderByDescending(m => m.Id == previous.Id)
            .ThenByDescending(m => BaseName(m) == name && m.GenerationId == previous.GenerationId)
            .ThenByDescending(m => BaseName(m) == name)
            .ThenByDescending(m => m.Engine.IsPetrol == previous.Engine.IsPetrol && m.GenerationId == previous.GenerationId)
            .ThenByDescending(m => m.Engine.IsPetrol == previous.Engine.IsPetrol)
            .ThenBy(m => Math.Abs(m.Engine.PowerPs - previous.Engine.PowerPs))
            .FirstOrDefault();
    }

    private static bool WasBuilt(VehicleSpec vehicle, int year) => vehicle.YearFrom <= year && year <= vehicle.YearTo;

    /// <summary>Modellname ohne Zusatz in Klammern: „320d (163 PS)“ → „320d“.</summary>
    private static string BaseName(VehicleSpec vehicle)
    {
        var name = vehicle.ModelName;
        var bracket = name.IndexOf(" (", StringComparison.Ordinal);
        return bracket < 0 ? name : name[..bracket];
    }
}
