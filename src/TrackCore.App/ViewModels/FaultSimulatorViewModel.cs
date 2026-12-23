using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Simulator;

namespace TrackCore.App.ViewModels;

/// <summary>Knopf "Defekt einbauen" im Simulator.</summary>
public sealed partial class SimFaultToggleViewModel(SimFaultInfo info, Action<SimFault, bool> apply) : ViewModelBase
{
    public SimFaultInfo Info { get; } = info;

    public string Title => Info.Title;

    public string Symptom => Info.Symptom;

    public string Code => $"{Info.EcuId} {Info.Code}";

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    partial void OnIsActiveChanged(bool value) => apply(Info.Fault, value);
}

/// <summary>Testknopf „Fehler auslösen“ (Fault null = zufälliger Motorfehler).</summary>
public sealed record FaultTriggerItem(string Label, string Code, SimFault? Fault, bool IsRandom = false);

/// <summary>
/// Virtuelles Fahrzeug: Fehler sofort ins Steuergerät schreiben, typische Defekte einbauen, unter Last erkennen lassen
/// und wieder reparieren. Am echten Fahrzeug gibt es das alles nicht.
/// </summary>
public sealed partial class FaultSimulatorViewModel : ViewModelBase
{
    private readonly AppState _state;
    private bool _syncingToggles;

    public FaultSimulatorViewModel(AppState state)
    {
        _state = state;
        SimFaults = [.. SimFaultCatalog.For(state.Vehicle).Select(info => new SimFaultToggleViewModel(info, ApplySimFault))];
        (string Label, SimFault Fault)[] triggers =
        [
            ("Fehler auslösen: LMM", SimFault.MafDrift),
            ("Fehler: Ladedruck", SimFault.VntVacuumLeak),
            .. state.Vehicle.Engine switch
            {
                { IsPetrol: true } => new[]
                {
                    ("Fehler: Zündspule", SimFault.IgnitionCoilCylinder2),
                    ("Fehler: Klopfsensor", SimFault.KnockSensor),
                    ("Fehler: Raildruck", SimFault.FuelFilterClogged),
                },
                { IsUnitInjector: true } =>
                [
                    ("Fehler: Glühkerze", SimFault.GlowPlugCylinder2),
                    ("Fehler: AGR-Ventil", SimFault.EgrStuckOpen),
                    ("Fehler: PD-Element", SimFault.InjectorCylinder3),
                ],
                _ =>
                [
                    ("Fehler: Glühkerze", SimFault.GlowPlugCylinder2),
                    ("Fehler: AGR-Ventil", SimFault.EgrStuckOpen),
                    ("Fehler: Raildruck", SimFault.FuelFilterClogged),
                ],
            },
            ("Fehler: Abblendlicht links", SimFault.LowBeamLeft),
        ];

        // Nur Defekte, die es an diesem Motor gibt: Ein Saugmotor hat keinen Ladedruck, eine Saugrohreinspritzung keinen Raildruck.
        var possible = SimFaults.Select(f => f.Info.Fault).ToHashSet();
        FaultTriggers = [.. triggers.Where(t => possible.Contains(t.Fault)).Select(t => Trigger(t.Label, t.Fault))];
        RandomFaultTrigger = new($"Zufälligen {state.Vehicle.Engine.Code}-Fehler erzeugen", state.Vehicle.Engine.EcuKind, null, IsRandom: true);
    }

    public IReadOnlyList<SimFaultToggleViewModel> SimFaults { get; }

    private FaultTriggerItem Trigger(string label, SimFault fault)
    {
        var info = SimFaultCatalog.Get(fault, _state.Vehicle);
        var ecu = _state.Profile.Ecus.FirstOrDefault(e => e.Id == info.EcuId)?.Label ?? info.EcuId;
        return new FaultTriggerItem(label, info.EcuId == "DDE" ? info.Code : $"{ecu} {info.Code}", fault);
    }

    /// <summary>Testknöpfe (Simulator): Fehler sofort ins Steuergerät schreiben.</summary>
    public IReadOnlyList<FaultTriggerItem> FaultTriggers { get; }

    public FaultTriggerItem RandomFaultTrigger { get; }

    /// <summary>Zuletzt ausgelöster Fehler (für Anzeige und Tests).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFaultMessage))]
    public partial string? FaultMessage { get; set; }

    [ObservableProperty]
    public partial SimFaultInfo? LastTriggeredFault { get; set; }

    public bool HasFaultMessage => FaultMessage is not null;

    public bool IsSimulation => _state.IsSimulation;

    /// <summary>Fehler auslösen geht ohne Verbindung (startet den Simulator) und im Simulator – nie am echten Fahrzeug.</summary>
    public bool CanTriggerFaults => !_state.IsLiveVehicle;

    /// <summary>Defekt einbauen und den Fehlercode sofort ins Steuergerät schreiben (nur Simulator).</summary>
    [RelayCommand]
    public async Task TriggerFaultAsync(FaultTriggerItem? item)
    {
        if (item is null || _state.IsLiveVehicle)
        {
            return;
        }

        if (_state.Simulator is null && !await _state.EnsureSimulatorAsync())
        {
            FaultMessage = "Simulator startet nicht – unter „Verbindung“ prüfen.";
            return;
        }

        if (_state.Simulator is not { } sim)
        {
            return;
        }

        var fault = item.Fault ?? PickRandomFault(sim.Engine);
        var info = sim.Body.TriggerFault(fault);
        LastTriggeredFault = info;
        SyncToggles();
        var ecu = _state.Profile.Ecus.FirstOrDefault(e => e.Id == info.EcuId)?.Label ?? info.EcuId;
        FaultMessage = $"{ecu} {info.Code} geschrieben: {info.Title}. Symptom: {info.Symptom}. " +
                       "Jetzt „Komplett-Fahrzeugscan starten“ und dem Prüfplan folgen.";
    }

    private SimFault PickRandomFault(EngineModel engine)
    {
        var candidates = SimFaultCatalog.For(_state.Vehicle).Where(f => f.EcuId == "DDE").Select(f => f.Fault).ToList();
        var fresh = candidates.Where(f => !engine.IsFaultActive(f)).ToList();
        var pool = fresh.Count > 0 ? fresh : candidates;
        return pool[Random.Shared.Next(pool.Count)];
    }

    [RelayCommand]
    public void StartLoadTest()
    {
        if (_state.Simulator is { } sim)
        {
            sim.Body.StartEngine();
            sim.Engine.Scenario = EngineScenario.DynoPull;
            FaultMessage = "Simulator: Volllastzüge auf dem Prüfstand laufen – Defekte, die nur unter Last auffallen, werden jetzt erkannt. Danach neu scannen.";
        }
    }

    [RelayCommand]
    public void StopLoadTest()
    {
        if (_state.Simulator is { } sim)
        {
            sim.Engine.Scenario = EngineScenario.Idle;
            FaultMessage = "Simulator: Leerlauf.";
        }
    }

    /// <summary>Alle simulierten Defekte reparieren (gespeicherte Fehler bleiben bis zum Löschen).</summary>
    [RelayCommand]
    public void RepairAll()
    {
        foreach (var toggle in SimFaults)
        {
            toggle.IsActive = false;
        }

        if (_state.Simulator is { } sim)
        {
            foreach (var fault in sim.Engine.ActiveFaults)
            {
                sim.Engine.SetFault(fault, false);
            }
        }

        SyncToggles();
        FaultMessage = "Alle Defekte repariert. Die gespeicherten Fehler bleiben, bis sie oben gelöscht werden.";
    }

    private void ApplySimFault(SimFault fault, bool active)
    {
        if (_syncingToggles || _state.Simulator is not { } sim)
        {
            return;
        }

        sim.Engine.SetFault(fault, active);
        var info = SimFaultCatalog.Get(fault, _state.Vehicle);
        FaultMessage = active
            ? $"Simulator: Defekt eingebaut – {info.Title}. Symptom: {info.Symptom}."
            : $"Simulator: {info.Title} repariert. Der gespeicherte Fehler bleibt bis zum Löschen.";
    }

    /// <summary>Schalter und Anzeige an den Simulator angleichen (nach Verbinden, Trennen oder beim Öffnen der Seite).</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(IsSimulation));
        OnPropertyChanged(nameof(CanTriggerFaults));
        SyncToggles();
    }

    private void SyncToggles()
    {
        _syncingToggles = true;
        var active = _state.Simulator?.Engine.ActiveFaults ?? [];
        foreach (var toggle in SimFaults)
        {
            toggle.IsActive = active.Contains(toggle.Info.Fault);
        }

        _syncingToggles = false;
    }
}
