using TrackCore.Core.Faults;
using TrackCore.Core.Profiles;
using TrackCore.Core.Vehicles;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;

namespace TrackCore.Diagnostics;

/// <summary>Ampel eines Steuergeräts im Komplett-Fahrzeugscan.</summary>
public enum ModuleState
{
    /// <summary>Noch nicht abgefragt.</summary>
    Pending,

    Scanning,

    /// <summary>Grün: antwortet, kein Fehler gespeichert.</summary>
    Ok,

    /// <summary>Gelb: nur Fehler, die im Moment nicht vorhanden sind.</summary>
    Stored,

    /// <summary>Rot: mindestens ein Fehler ist jetzt vorhanden.</summary>
    Faults,

    /// <summary>Antwortet, aber der Fehlerspeicher ließ sich nicht lesen. Das ist kein „fehlerfrei“.</summary>
    Unreadable,

    /// <summary>Grau: nicht verbaut oder antwortet nicht.</summary>
    Absent,
}

/// <summary>Ergebnis für ein Steuergerät.</summary>
public sealed record ModuleScan(EcuDefinition Ecu, ModuleState State, IReadOnlyList<IdentValue> Ident, IReadOnlyList<FaultEntry> Entries, string? Note)
{
    public bool Reachable => State is ModuleState.Ok or ModuleState.Stored or ModuleState.Faults or ModuleState.Unreadable;
}

/// <summary>Ein vollständiger Durchlauf über alle Steuergeräte.</summary>
public sealed record VehicleScan(DateTimeOffset Started, TimeSpan Duration, IReadOnlyList<ModuleScan> Modules)
{
    public int Reachable => Modules.Count(m => m.Reachable);
}

/// <summary>Löschversuch an einem Steuergerät (<paramref name="Error"/> null = gelöscht).</summary>
public sealed record ModuleClear(EcuDefinition Ecu, IReadOnlyList<FaultEntry> Before, string? Error);

/// <summary>
/// Komplett-Fahrzeugscan: fragt jedes Steuergerät nacheinander ab (Kennung, dann Fehlerspeicher) und löscht auf Wunsch
/// alle Fehlerspeicher. Der Scan selbst sendet nur Lesebefehle.
/// </summary>
public sealed class VehicleScanService(DiagnosticBus bus, DtcKnowledgeBase knowledge)
{
    private readonly FaultMemoryService _faults = new(bus, knowledge);

    /// <summary>
    /// Steuergeräte in der Reihenfolge des Scans. Ein Automatikgetriebe steht auch beim Schaltwagen in der Liste
    /// (grau, „nicht verbaut“), damit der Baum vollständig ist.
    /// </summary>
    public static IReadOnlyList<EcuDefinition> Plan(VehicleSpec vehicle, VehicleProfile profile)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(profile);
        var ecus = profile.Ecus.Where(e => e.Id != LiveProfiles.ObdId).ToList();
        if (ecus.All(e => e.Id != "EGS") && LiveProfiles.GearboxFor(vehicle, profile) is { } gearbox)
        {
            ecus.Insert(1, gearbox);
        }

        return ecus;
    }

    public async Task<VehicleScan> RunAsync(IReadOnlyList<EcuDefinition> plan, IProgress<ModuleScan>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var started = DateTimeOffset.Now;
        var results = new List<ModuleScan>();
        foreach (var ecu in plan)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new ModuleScan(ecu, ModuleState.Scanning, [], [], null));
            var result = await ScanModuleAsync(ecu, cancellationToken).ConfigureAwait(false);
            results.Add(result);
            progress?.Report(result);
        }

        return new VehicleScan(started, DateTimeOffset.Now - started, results);
    }

    public async Task<ModuleScan> ScanModuleAsync(EcuDefinition ecu, CancellationToken cancellationToken)
    {
        var ident = await EcuScanner.IdentifyAsync(bus, ecu, cancellationToken).ConfigureAwait(false);
        if (!ident.Reachable && !bus.Transport.IsSimulated && LiveProfiles.AlternateFor(bus.Profile, ecu) is { } alternate)
        {
            var second = await EcuScanner.IdentifyAsync(bus, alternate, cancellationToken).ConfigureAwait(false);
            (ecu, ident) = second.Reachable ? (alternate, second) : (ecu, ident);
        }

        if (!ident.Reachable)
        {
            return new ModuleScan(ecu, ModuleState.Absent, [], [], ident.Error);
        }

        if (ecu.Faults is null)
        {
            return new ModuleScan(ecu, ModuleState.Unreadable, ident.Ident, [], "Für dieses Steuergerät ist kein Fehlerspeicher hinterlegt.");
        }

        var faults = await _faults.ReadAsync(ecu, cancellationToken).ConfigureAwait(false);
        return new ModuleScan(ecu, StateOf(faults), ident.Ident, faults.Entries, faults.Error);
    }

    public static ModuleState StateOf(FaultReadResult faults)
    {
        ArgumentNullException.ThrowIfNull(faults);
        return !faults.Ok ? ModuleState.Unreadable
            : faults.Entries.Count == 0 ? ModuleState.Ok
            : faults.Entries.Any(e => e.State == DtcState.Present) ? ModuleState.Faults
            : ModuleState.Stored;
    }

    /// <summary>
    /// Löscht nacheinander die Fehlerspeicher (nach Bestätigung durch den Benutzer). Ein Steuergerät, das ablehnt oder
    /// nicht antwortet, hält die übrigen nicht auf. Ein Abbruch wirkt vor dem nächsten Steuergerät: Das Ergebnis nennt
    /// immer alles, was schon gelöscht ist.
    /// </summary>
    public async Task<IReadOnlyList<ModuleClear>> ClearAsync(IEnumerable<ModuleScan> modules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        var results = new List<ModuleClear>();
        foreach (var module in modules.Where(m => m.Entries.Count > 0).TakeWhile(_ => !cancellationToken.IsCancellationRequested))
        {
            try
            {
                // Ein begonnenes Löschen läuft zu Ende, sonst bliebe offen, ob es gewirkt hat.
                await _faults.ClearAsync(module.Ecu, CancellationToken.None).ConfigureAwait(false);
                results.Add(new ModuleClear(module.Ecu, module.Entries, null));
            }
            catch (Exception ex) when (ex is DiagnosticException or IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException)
            {
                results.Add(new ModuleClear(module.Ecu, module.Entries, ex.Message));
            }
        }

        return results;
    }
}
