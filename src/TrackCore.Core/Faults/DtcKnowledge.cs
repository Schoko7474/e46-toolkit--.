using System.Text.Json;
using System.Text.Json.Serialization;
using TrackCore.Core.Service;
using TrackCore.Core.Vehicles;

namespace TrackCore.Core.Faults;

public enum CauseLikelihood
{
    Hoch,
    Mittel,
    Gering,
}

/// <summary>Typische Ursache (Bauteil) eines Fehlers.</summary>
public sealed record DtcCause(string Part, CauseLikelihood Likelihood, string Why);

/// <summary>Ein Prüfschritt vor dem Löschen.</summary>
public sealed record DtcCheckStep(string Title, string How, string Expected, IReadOnlyList<string> LiveData);

/// <summary>Reparaturhilfe zu einem Fehlercode.</summary>
public sealed record DtcKnowledge
{
    public required string EcuId { get; init; }

    public required string Code { get; init; }

    public required string Title { get; init; }

    public required string Meaning { get; init; }

    public string? Warning { get; init; }

    public IReadOnlyList<string> Symptoms { get; init; } = [];

    public IReadOnlyList<DtcCause> Causes { get; init; } = [];

    public IReadOnlyList<DtcCheckStep> Steps { get; init; } = [];

    public IReadOnlyList<string> BeforeClear { get; init; } = [];

    /// <summary>Passende Stellgliedprüfung aus <see cref="WorkshopCatalog"/> (null = keine).</summary>
    public string? ActuatorId { get; init; }

    /// <summary>Lernwert, der nach der Reparatur zurückgesetzt wird (null = keiner).</summary>
    public string? AdaptationId { get; init; }

    /// <summary>False: Code-Zuordnung am echten Fahrzeug noch nicht bestätigt.</summary>
    public bool Verified { get; init; }

    /// <summary>Alle Messwerte, die in den Prüfschritten vorkommen.</summary>
    public IReadOnlyList<string> AllLiveData => [.. Steps.SelectMany(s => s.LiveData).Distinct(StringComparer.Ordinal)];

    /// <summary>Texte ohne die BMW-Bezeichnung „DDE“ (für Fahrzeuge, deren Motorsteuergerät anders heißt).</summary>
    internal DtcKnowledge WithEngineEcuWording()
    {
        static string T(string text) => text
            .Replace("Die DDE", "Das Motorsteuergerät", StringComparison.Ordinal)
            .Replace("die DDE", "das Motorsteuergerät", StringComparison.Ordinal)
            .Replace("der DDE", "des Motorsteuergeräts", StringComparison.Ordinal)
            .Replace("DDE", "Motorsteuergerät", StringComparison.Ordinal);
        return this with
        {
            Title = T(Title),
            Meaning = T(Meaning),
            Warning = Warning is null ? null : T(Warning),
            Symptoms = [.. Symptoms.Select(T)],
            Causes = [.. Causes.Select(c => c with { Part = T(c.Part), Why = T(c.Why) })],
            Steps = [.. Steps.Select(s => s with { Title = T(s.Title), How = T(s.How), Expected = T(s.Expected) })],
            BeforeClear = [.. BeforeClear.Select(T)],
        };
    }
}

/// <summary>Wissensbasis "Fehler → Bedeutung, Ursachen, Prüfschritte". Wird aus JSON geladen und streng geprüft.</summary>
public sealed class DtcKnowledgeBase
{
    public const string DefaultResource = "TrackCore.Core.Faults.dtc_m47tu.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Dictionary<(string Ecu, string Code), DtcKnowledge> _entries;

    private DtcKnowledgeBase(IEnumerable<DtcKnowledge> entries)
    {
        _entries = entries.ToDictionary(e => (e.EcuId, e.Code));
    }

    public IReadOnlyCollection<DtcKnowledge> Entries => _entries.Values;

    public static DtcKnowledgeBase LoadDefault(IReadOnlySet<string>? knownMeasurements = null) =>
        LoadResource(DefaultResource, knownMeasurements);

    /// <summary>
    /// Reparaturhilfe passend zum Fahrzeug: Common-Rail-Diesel nutzen die Grundliste, Pumpe-Düse-Motoren und
    /// Benziner bekommen eigene Einträge; Bauteile, die es dort nicht gibt, fallen weg.
    /// </summary>
    public static DtcKnowledgeBase LoadFor(VehicleSpec vehicle, IReadOnlySet<string>? knownMeasurements = null)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var engine = vehicle.Engine;
        if (!engine.IsPetrol && !engine.IsUnitInjector)
        {
            return LoadDefault(knownMeasurements);
        }

        // Die Messwerte prüft erst die fertige Liste: Einträge, die es am Fahrzeug nicht gibt, fallen vorher weg.
        var own = LoadResource(engine.IsPetrol ? PetrolResource : UnitInjectorResource, null);
        string[] dropped = engine.IsPetrol ? ["P0402", "P0269", "P0672", "P0670", "P2008"] : ["P0087", "P0088", "P2008"];
        var shared = LoadResource(DefaultResource, null).Entries
            .Where(e => !dropped.Contains(e.Code) && own.Find(e.EcuId, e.Code) is null)
            .Select(e => engine.EcuKind == "DDE" ? e : e.WithEngineEcuWording());
        // Saugrohreinspritzung hat kein Hochdrucksystem, Saugmotoren haben keinen Ladedruck.
        string[] absent =
        [
            .. engine.Injection == InjectionSystem.PortInjection ? ["P0087", "P0088"] : Array.Empty<string>(),
            .. engine.Turbocharged ? Array.Empty<string>() : ["P0234", "P0299"],
        ];
        var all = new DtcKnowledgeBase([.. own.Entries.Concat(shared)
            .Where(e => !absent.Contains(e.Code))
            .Where(e => vehicle.IsReference || knownMeasurements is null || e.AllLiveData.All(knownMeasurements.Contains))]);
        if (knownMeasurements is not null && all.Entries.SelectMany(e => e.AllLiveData).FirstOrDefault(id => !knownMeasurements.Contains(id)) is { } unknown)
        {
            throw new FormatException($"Wissensbasis: unbekannter Messwert '{unknown}' für {vehicle.ShortName}.");
        }

        return all;
    }

    private const string PetrolResource = "TrackCore.Core.Faults.dtc_petrol.json";
    private const string UnitInjectorResource = "TrackCore.Core.Faults.dtc_pd.json";

    private static DtcKnowledgeBase LoadResource(string resource, IReadOnlySet<string>? knownMeasurements)
    {
        using var stream = typeof(DtcKnowledgeBase).Assembly.GetManifestResourceStream(resource)
                           ?? throw new InvalidOperationException($"Ressource {resource} fehlt.");
        return Load(stream, knownMeasurements);
    }

    /// <summary>Lädt und prüft die Wissensbasis. Optional werden die Messwert-IDs gegen das Profil geprüft.</summary>
    public static DtcKnowledgeBase Load(Stream json, IReadOnlySet<string>? knownMeasurements = null)
    {
        Dto dto;
        try
        {
            dto = JsonSerializer.Deserialize<Dto>(json, JsonOptions) ?? throw new FormatException("Leere Wissensbasis.");
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Wissensbasis: JSON-Fehler: {ex.Message}", ex);
        }

        var errors = new List<string>();
        if (dto.SchemaVersion != 1)
        {
            errors.Add($"schemaVersion {dto.SchemaVersion} nicht unterstützt.");
        }

        var result = new List<DtcKnowledge>();
        foreach (var e in dto.Entries ?? [])
        {
            var key = $"{e.Ecu}/{e.Code}";
            if (string.IsNullOrWhiteSpace(e.Ecu) || string.IsNullOrWhiteSpace(e.Code) ||
                string.IsNullOrWhiteSpace(e.Title) || string.IsNullOrWhiteSpace(e.Meaning))
            {
                errors.Add($"{key}: ecu, code, title und meaning sind Pflicht.");
                continue;
            }

            if (result.Any(r => r.EcuId == e.Ecu && r.Code == e.Code))
            {
                errors.Add($"{key}: doppelt.");
                continue;
            }

            if (e.Causes is not { Count: > 0 } || e.Causes.Any(c => string.IsNullOrWhiteSpace(c.Part)))
            {
                errors.Add($"{key}: mindestens eine Ursache mit 'part' nötig.");
            }

            if (e.Steps is not { Count: > 0 } || e.Steps.Any(s => string.IsNullOrWhiteSpace(s.Title) || string.IsNullOrWhiteSpace(s.How)))
            {
                errors.Add($"{key}: mindestens ein Prüfschritt mit title und how nötig.");
            }

            if (e.BeforeClear is not { Count: > 0 })
            {
                errors.Add($"{key}: 'beforeClear' fehlt.");
            }

            if (e.Actuator is not null && !WorkshopCatalog.ActuatorIds.Contains(e.Actuator))
            {
                errors.Add($"{key}: unbekannte Stellgliedprüfung '{e.Actuator}'.");
            }

            if (e.Adaptation is not null && !WorkshopCatalog.AdaptationIds.Contains(e.Adaptation))
            {
                errors.Add($"{key}: unbekannter Lernwert '{e.Adaptation}'.");
            }

            foreach (var id in (e.Steps ?? []).SelectMany(s => s.LiveData ?? []))
            {
                if (knownMeasurements is not null && !knownMeasurements.Contains(id))
                {
                    errors.Add($"{key}: unbekannter Messwert '{id}'.");
                }
            }

            result.Add(new DtcKnowledge
            {
                EcuId = e.Ecu,
                Code = e.Code.ToUpperInvariant(),
                Title = e.Title,
                Meaning = e.Meaning,
                Warning = e.Warning,
                Symptoms = e.Symptoms ?? [],
                Causes = [.. (e.Causes ?? []).Select(c => new DtcCause(c.Part ?? string.Empty, c.Likelihood, c.Why ?? string.Empty))],
                Steps = [.. (e.Steps ?? []).Select(s => new DtcCheckStep(s.Title ?? string.Empty, s.How ?? string.Empty, s.Expected ?? string.Empty, s.LiveData ?? []))],
                BeforeClear = e.BeforeClear ?? [],
                ActuatorId = e.Actuator,
                AdaptationId = e.Adaptation,
                Verified = e.Verified,
            });
        }

        if (errors.Count > 0)
        {
            throw new FormatException("Wissensbasis ungültig:" + Environment.NewLine + string.Join(Environment.NewLine, errors));
        }

        return new DtcKnowledgeBase(result);
    }

    public DtcKnowledge? Find(string ecuId, string code) =>
        _entries.TryGetValue((ecuId, code.ToUpperInvariant()), out var entry) ? entry : null;

    /// <summary>Allgemeine Hinweise für Codes ohne Eintrag.</summary>
    public static DtcKnowledge Unknown(string ecuId, string code) => new()
    {
        EcuId = ecuId,
        Code = code,
        Title = "Unbekannter Fehlercode",
        Meaning = "Für diesen Code gibt es noch keine Reparaturhilfe. Die Zuordnung der Rohcodes ist am echten Fahrzeug noch nicht bestätigt.",
        Causes = [new DtcCause("Unbekannt", CauseLikelihood.Mittel, "Code und Umweltbedingungen notieren und in Werkstattunterlagen nachschlagen.")],
        Steps =
        [
            new DtcCheckStep(
                "Fehler dokumentieren",
                "Code, Zustand, Häufigkeit und km-Stand notieren (Bericht speichern).",
                "Alle Angaben gesichert.",
                []),
            new DtcCheckStep(
                "Wiederholbarkeit prüfen",
                "Fehler löschen ist erst sinnvoll, wenn die Ursache bekannt ist. Zustand 'aktuell vorhanden' bedeutet: Der Fehler besteht jetzt.",
                "Ursache gefunden.",
                []),
        ],
        BeforeClear = ["Erst Ursache klären, dann löschen und erneut lesen."],
    };

    private sealed class Dto
    {
        public int SchemaVersion { get; set; }

        public List<EntryDto>? Entries { get; set; }
    }

    private sealed class EntryDto
    {
        public string? Ecu { get; set; }

        public string? Code { get; set; }

        public string? Title { get; set; }

        public string? Meaning { get; set; }

        public string? Warning { get; set; }

        public List<string>? Symptoms { get; set; }

        public List<CauseDto>? Causes { get; set; }

        public List<StepDto>? Steps { get; set; }

        public List<string>? BeforeClear { get; set; }

        public string? Actuator { get; set; }

        public string? Adaptation { get; set; }

        public bool Verified { get; set; }
    }

    private sealed class CauseDto
    {
        public string? Part { get; set; }

        public CauseLikelihood Likelihood { get; set; }

        public string? Why { get; set; }
    }

    private sealed class StepDto
    {
        public string? Title { get; set; }

        public string? How { get; set; }

        public string? Expected { get; set; }

        public List<string>? LiveData { get; set; }
    }
}
