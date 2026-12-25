using TrackCore.Core.Faults;
using TrackCore.Core.Profiles;
using TrackCore.Diagnostics;

namespace TrackCore.App.Services;

/// <summary>Eintrag im Arbeitsprotokoll (Stellgliedprüfung, Lernwert, Löschen).</summary>
/// <param name="Ok">Bewertung: in Ordnung, auffällig oder ohne (null).</param>
public sealed record WorkEntry(DateTimeOffset Time, string Title, string Result, bool? Ok);

/// <summary>Bearbeiteter Schritt eines Prüfplans.</summary>
public sealed record GuideStepRecord(string Title, bool? Ok, string Note);

/// <summary>Prüfplan zu einem Fehler mit allen bewerteten Schritten.</summary>
public sealed record GuideRecord(string EcuLabel, string Code, string Title, IReadOnlyList<GuideStepRecord> Steps);

/// <summary>Stand eines gefundenen Fehlers im Bericht.</summary>
public enum FoundFaultState
{
    /// <summary>Steht noch im Fehlerspeicher.</summary>
    Open,

    /// <summary>Gelöscht und beim letzten Lesen nicht wieder da.</summary>
    Cleared,

    /// <summary>Ohne Löschen verschwunden oder das Steuergerät antwortete zuletzt nicht.</summary>
    Unknown,
}

/// <summary>Ein Werkstattauftrag: sammelt Scans, gefundene und gelöschte Fehler, Prüfungen und Prüfpläne.</summary>
public sealed class WorkshopJob(bool isSimulated)
{
    private readonly Dictionary<(string Ecu, string Code), FaultEntry> _found = [];
    private readonly HashSet<(string Ecu, string Code)> _cleared = [];
    private readonly Dictionary<(string Ecu, string Code), GuideRecord> _guides = [];

    public bool IsSimulated { get; } = isSimulated;

    /// <summary>Letzter vollständiger Scan, mit den seither einzeln gelesenen Steuergeräten.</summary>
    public VehicleScan? LastScan { get; private set; }

    public IReadOnlyCollection<FaultEntry> Found => _found.Values;

    public List<WorkEntry> Work { get; } = [];

    public IReadOnlyCollection<GuideRecord> Guides => _guides.Values;

    public void AddScan(VehicleScan scan)
    {
        ArgumentNullException.ThrowIfNull(scan);
        LastScan = scan;
        AddFound(scan.Modules.SelectMany(m => m.Entries));
    }

    /// <summary>Ein einzelnes Steuergerät wurde neu gelesen (nach dem Löschen oder aus dem Stage-Check geöffnet).</summary>
    public void Update(FaultReadResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        AddFound(result.Entries);
        if (LastScan is { } scan)
        {
            LastScan = scan with
            {
                Modules = [.. scan.Modules.Select(m => m.Ecu.Id == result.Ecu.Id && (m.Reachable || result.Ok)
                    ? m with { State = VehicleScanService.StateOf(result), Entries = result.Entries, Note = result.Error }
                    : m)],
            };
        }
    }

    /// <param name="error">Grund, wenn das Steuergerät das Löschen nicht bestätigt hat.</param>
    public void AddCleared(EcuDefinition ecu, IReadOnlyList<FaultEntry> entries, string? error = null)
    {
        ArgumentNullException.ThrowIfNull(ecu);
        ArgumentNullException.ThrowIfNull(entries);
        AddFound(entries);
        if (error is null)
        {
            _cleared.UnionWith(entries.Select(e => (ecu.Id, e.Code)));
        }

        Work.Add(new WorkEntry(
            DateTimeOffset.Now,
            error is null ? $"Fehlerspeicher {ecu.Label} gelöscht" : $"Fehlerspeicher {ecu.Label} löschen",
            error ?? (entries.Count == 0 ? "ohne Einträge" : string.Join(", ", entries.Select(e => e.Code))),
            error is null ? null : false)); // ob der Fehler wegbleibt, zeigt erst die Fehlertabelle
    }

    public void SetGuide(string ecuId, GuideRecord guide)
    {
        ArgumentNullException.ThrowIfNull(guide);
        _guides[(ecuId, guide.Code)] = guide;
    }

    public FoundFaultState StateOf(FaultEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var module = LastScan?.Modules.FirstOrDefault(m => m.Ecu.Id == entry.Ecu.Id);
        return module?.Entries.Any(e => e.Code == entry.Code) == true ? FoundFaultState.Open
            : _cleared.Contains((entry.Ecu.Id, entry.Code)) && module?.State is ModuleState.Ok or ModuleState.Stored or ModuleState.Faults ? FoundFaultState.Cleared
            : FoundFaultState.Unknown;
    }

    private void AddFound(IEnumerable<FaultEntry> entries)
    {
        foreach (var same in entries.GroupBy(e => (e.Ecu.Id, e.Code)))
        {
            // Manche VAG-Steuergeräte melden einen Code zweimal: Im Bericht zählt der Eintrag, der gerade vorhanden ist.
            _found.TryAdd(same.Key, same.MinBy(e => e.State == DtcState.Present ? 0 : 1)!);
        }
    }
}
