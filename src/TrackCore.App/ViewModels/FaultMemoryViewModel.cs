using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Core.Faults;
using TrackCore.Core.Profiles;
using TrackCore.Diagnostics;
using TrackCore.Protocols;
using TrackCore.Simulator;

namespace TrackCore.App.ViewModels;

/// <summary>Ein Live-Wert neben einem Prüfschritt.</summary>
public sealed partial class LiveChipViewModel(MeasurementDefinition definition) : ViewModelBase
{
    public string Id => definition.Id;

    public string Name => definition.Name;

    [ObservableProperty]
    public partial string ValueText { get; set; } = "–";

    public void Update(double value) =>
        ValueText = string.Create(
            CultureInfo.GetCultureInfo("de-DE"),
            $"{value.ToString("N" + definition.Decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.GetCultureInfo("de-DE"))} {definition.Unit}").Trim();
}

public sealed class CheckStepViewModel(int number, DtcCheckStep step, IReadOnlyList<LiveChipViewModel> live)
{
    public string Number { get; } = number.ToString(CultureInfo.InvariantCulture);

    public string Title => step.Title;

    public string How => step.How;

    public string Expected => step.Expected;

    public bool HasExpected => !string.IsNullOrWhiteSpace(step.Expected);

    public IReadOnlyList<LiveChipViewModel> Live { get; } = live;

    public bool HasLive => Live.Count > 0;
}

public sealed class CauseViewModel(DtcCause cause)
{
    public string Part => cause.Part;

    public string Why => cause.Why;

    public string Likelihood => cause.Likelihood switch
    {
        CauseLikelihood.Hoch => "Häufig",
        CauseLikelihood.Mittel => "Möglich",
        _ => "Selten",
    };

    public bool IsHigh => cause.Likelihood == CauseLikelihood.Hoch;

    public bool IsMedium => cause.Likelihood == CauseLikelihood.Mittel;

    public bool IsLow => cause.Likelihood == CauseLikelihood.Gering;
}

/// <summary>Ein Fehlerspeichereintrag in der Liste.</summary>
public sealed class FaultEntryViewModel
{
    public FaultEntryViewModel(FaultEntry entry, IReadOnlyDictionary<string, LiveChipViewModel> chips)
    {
        Entry = entry;
        var k = entry.Knowledge;
        Causes = [.. k.Causes.Select(c => new CauseViewModel(c))];
        Steps = [.. k.Steps.Select((s, i) => new CheckStepViewModel(i + 1, s, [.. s.LiveData.Where(chips.ContainsKey).Select(id => chips[id])]))];
    }

    public FaultEntry Entry { get; }

    public string Code => Entry.Code;

    public string EcuId => Entry.Ecu.Id;

    public string Title => Entry.Title;

    public string Meaning => Entry.Knowledge.Meaning;

    public string? Warning => Entry.Knowledge.Warning;

    public bool HasWarning => !string.IsNullOrWhiteSpace(Warning);

    public IReadOnlyList<string> Symptoms => Entry.Knowledge.Symptoms;

    public IReadOnlyList<string> BeforeClear => Entry.Knowledge.BeforeClear;

    public IReadOnlyList<CauseViewModel> Causes { get; }

    public IReadOnlyList<CheckStepViewModel> Steps { get; }

    public bool IsPresent => Entry.State == DtcState.Present;

    public string StateText => Entry.State switch
    {
        DtcState.Present => "Vorhanden",
        DtcState.Maturing => "Tritt auf",
        _ => "Gespeichert",
    };

    public string Summary
    {
        get
        {
            var parts = new List<string> { DtcCodec.Describe(Entry.State) };
            if (Entry.WarningLamp)
            {
                parts.Add("Warnlampe");
            }

            parts.Add($"Häufigkeit {Entry.Count}");
            return string.Join(" · ", parts);
        }
    }

    public string? EnvironmentText => Entry.Environment is { } e
        ? string.Create(
            CultureInfo.GetCultureInfo("de-DE"),
            $"Erstes Auftreten: {e.OdometerKm:N0} km · {e.Rpm} 1/min · Kühlmittel {e.CoolantC} °C · {e.BatteryV:0.0} V · {e.SpeedKmh} km/h")
        : null;

    public bool HasEnvironment => EnvironmentText is not null;

    public bool IsUnverifiedCode => !Entry.Knowledge.Verified;
}

/// <summary>Fehlerspeicher eines Steuergeräts.</summary>
public sealed partial class EcuFaultGroupViewModel(EcuDefinition ecu) : ViewModelBase
{
    public EcuDefinition Ecu { get; } = ecu;

    public string Name => Ecu.Name;

    public string Id => Ecu.Id;

    public ObservableCollection<FaultEntryViewModel> Entries { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "noch nicht gelesen";

    [ObservableProperty]
    public partial bool HasBeenRead { get; set; }

    public bool HasError => Error is not null;

    public bool IsEmptyAfterRead => HasBeenRead && Entries.Count == 0 && !HasError;

    public void RaiseEmpty() => OnPropertyChanged(nameof(IsEmptyAfterRead));
}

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
/// Fehlerspeicher mit Reparaturhilfe (Phase 2): Lesen aller Steuergeräte, Klartext, typische
/// M47TU-Ursachen, Prüfschritte mit Live-Werten, Löschen erst nach Bestätigung (Freigabe je Anfrage),
/// Vorher/Nachher-Vergleich, Bericht. Im Simulator lassen sich typische Defekte einbauen.
/// </summary>
public sealed partial class FaultMemoryViewModel : PageViewModel
{
    private readonly AppState _state;
    private readonly Dictionary<string, LiveChipViewModel> _chips = new(StringComparer.Ordinal);
    private IDisposable? _subscription;
    private bool _syncingToggles;

    public FaultMemoryViewModel(AppState state)
        : base("Fehlerspeicher", "Icon.Alert")
    {
        _state = state;
        foreach (var m in state.Profile.Measurements)
        {
            _chips[m.Id] = new LiveChipViewModel(m);
        }

        foreach (var ecu in state.Profile.Ecus.Where(e => e.Faults is not null))
        {
            Groups.Add(new EcuFaultGroupViewModel(ecu));
        }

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
        _state.PropertyChanged += OnStateChanged;
    }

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
                       "Jetzt „Alle Fehlerspeicher lesen“, Reparaturhilfe ansehen und löschen.";
    }

    private SimFault PickRandomFault(EngineModel engine)
    {
        var candidates = SimFaultCatalog.For(_state.Vehicle).Where(f => f.EcuId == "DDE").Select(f => f.Fault).ToList();
        var fresh = candidates.Where(f => !engine.IsFaultActive(f)).ToList();
        var pool = fresh.Count > 0 ? fresh : candidates;
        return pool[Random.Shared.Next(pool.Count)];
    }

    public ObservableCollection<EcuFaultGroupViewModel> Groups { get; } = [];

    public IReadOnlyList<SimFaultToggleViewModel> SimFaults { get; }

    public bool IsSimulation => _state.IsSimulation;

    public bool IsLiveVehicle => _state.IsLiveVehicle;

    public bool CanRead => _state.IsConnected && !IsBusy;

    public bool ShowNotConnectedHint => !_state.IsConnected;

    public bool HasSelection => SelectedEntry is not null;

    public bool ShowClearConfirm => PendingClear is not null;

    public bool CanConfirmClear => ConfirmRepaired && ConfirmNoted && !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRead), nameof(CanConfirmClear))]
    [NotifyCanExecuteChangedFor(nameof(ReadAllCommand), nameof(ConfirmClearCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial FaultEntryViewModel? SelectedEntry { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowClearConfirm), nameof(PendingClearText))]
    public partial EcuFaultGroupViewModel? PendingClear { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirmClear))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmClearCommand))]
    public partial bool ConfirmRepaired { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirmClear))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmClearCommand))]
    public partial bool ConfirmNoted { get; set; }

    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial string? ClearResult { get; set; }

    [ObservableProperty]
    public partial bool ClearResultIsBad { get; set; }

    public string PendingClearText => PendingClear is { } g
        ? $"Fehlerspeicher von {g.Name} löschen? Vorher ({g.Entries.Count} Einträge) wird im Bericht festgehalten."
        : string.Empty;

    [RelayCommand(CanExecute = nameof(CanRead))]
    public async Task ReadAllAsync()
    {
        if (_state.Bus is null)
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        ClearResult = null;
        try
        {
            foreach (var group in Groups)
            {
                await ReadGroupAsync(group);
            }

            var total = Groups.Sum(g => g.Entries.Count);
            StatusMessage = total == 0
                ? $"Alle Fehlerspeicher leer ({DateTime.Now:HH:mm:ss})."
                : $"{total} Einträge in {Groups.Count(g => g.Entries.Count > 0)} Steuergeräten ({DateTime.Now:HH:mm:ss}).";
            SelectedEntry ??= Groups.SelectMany(g => g.Entries).FirstOrDefault();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void RequestClear(EcuFaultGroupViewModel group)
    {
        if (_state is { IsLiveVehicle: true, SafeRead: true })
        {
            PendingClear = null;
            ClearResultIsBad = true;
            ClearResult = "Der Nur-Lesen-Schutz ist an, Löschen ist gesperrt. Erst Fehler sichern und Trace speichern, dann den Schutz unter „Verbindung“ ausschalten.";
            return;
        }

        PendingClear = group;
        ConfirmRepaired = false;
        ConfirmNoted = false;
        ClearResult = null;
    }

    [RelayCommand]
    public void CancelClear() => PendingClear = null;

    [RelayCommand]
    public void SelectEntry(FaultEntryViewModel entry) => SelectedEntry = entry;

    [RelayCommand(CanExecute = nameof(CanConfirmClear))]
    public async Task ConfirmClearAsync()
    {
        if (PendingClear is not { } group || _state.Bus is not { } bus)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var before = group.Entries.Select(e => e.Code).ToList();
            var cleared = group.Entries.Select(e => e.Entry).ToList();
            var report = WriteReport($"vor dem Löschen ({group.Id})");
            await new FaultMemoryService(bus, _state.Knowledge).ClearAsync(group.Ecu, CancellationToken.None);
            _state.Job.AddCleared(group.Ecu, cleared);

            // Kurz warten, damit die Eigendiagnose neu prüfen kann, dann Nachher-Stand lesen.
            await Task.Delay(_state.IsSimulation ? 1500 : 3000);
            await ReadGroupAsync(group);
            var after = group.Entries.Select(e => e.Code).ToList();
            var back = after.Intersect(before).ToList();
            ClearResultIsBad = back.Count > 0;
            ClearResult = back.Count > 0
                ? $"Gelöscht – aber {string.Join(", ", back)} ist sofort wieder da: Die Ursache besteht noch. Erst reparieren, dann erneut löschen."
                : $"Gelöscht. Vorher {before.Count}, nachher {after.Count} Einträge. Bericht: {report}";
            PendingClear = null;
        }
        catch (DiagnosticException ex)
        {
            ErrorMessage = $"Löschen fehlgeschlagen: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void OpenGuide(FaultEntryViewModel? entry) => _state.RequestNavigation<GuideViewModel>(entry?.Entry);

    [RelayCommand]
    public void SaveReport() => StatusMessage = $"Bericht gespeichert: {WriteReport("Stand")}";

    [RelayCommand]
    public void StartLoadTest()
    {
        if (_state.Simulator is { } sim)
        {
            sim.Body.StartEngine();
            sim.Engine.Scenario = EngineScenario.DynoPull;
            StatusMessage = "Simulator: Volllastzüge auf dem Prüfstand laufen – Defekte, die nur unter Last auffallen, werden jetzt erkannt. Danach Fehlerspeicher lesen.";
        }
    }

    [RelayCommand]
    public void StopLoadTest()
    {
        if (_state.Simulator is { } sim)
        {
            sim.Engine.Scenario = EngineScenario.Idle;
            StatusMessage = "Simulator: Leerlauf.";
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
        FaultMessage = "Alle Defekte repariert. Die gespeicherten Fehler bleiben, bis sie hier gelöscht werden.";
    }

    protected override void OnActivated()
    {
        SyncToggles();
        Resubscribe();
        if (_state.TakeArgument<string>() is { } ecuId && Groups.FirstOrDefault(g => g.Id == ecuId) is { } group)
        {
            _ = OpenGroupAsync(group);
        }
    }

    /// <summary>Aus dem Fahrzeugscan geöffnet: dieses Steuergerät gleich lesen und den ersten Fehler zeigen.</summary>
    private async Task OpenGroupAsync(EcuFaultGroupViewModel group)
    {
        try
        {
            await ReadGroupAsync(group);
            SelectedEntry = group.Entries.FirstOrDefault() ?? SelectedEntry;
        }
        catch (DiagnosticException ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    protected override void OnDeactivated()
    {
        _subscription?.Dispose();
        _subscription = null;
    }

    partial void OnSelectedEntryChanged(FaultEntryViewModel? value)
    {
        if (IsActive)
        {
            Resubscribe();
        }
    }

    private async Task ReadGroupAsync(EcuFaultGroupViewModel group)
    {
        if (_state.Bus is not { } bus)
        {
            return;
        }

        group.Status = "wird gelesen …";
        var result = await new FaultMemoryService(bus, _state.Knowledge).ReadAsync(group.Ecu, CancellationToken.None);
        var selectedCode = SelectedEntry?.EcuId == group.Id ? SelectedEntry.Code : null;
        group.Entries.Clear();
        foreach (var entry in result.Entries)
        {
            group.Entries.Add(new FaultEntryViewModel(entry, _chips));
        }

        _state.Job.Update(result);
        group.Error = result.Error;
        group.HasBeenRead = true;
        group.Status = result.Ok
            ? result.Entries.Count == 0 ? "kein Fehler" : $"{result.Entries.Count} Einträge"
            : "Lesen fehlgeschlagen";
        group.RaiseEmpty();
        if (selectedCode is not null || SelectedEntry?.EcuId == group.Id)
        {
            SelectedEntry = group.Entries.FirstOrDefault(e => e.Code == selectedCode) ?? group.Entries.FirstOrDefault();
        }
    }

    private string WriteReport(string label)
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"TrackCore – Fehlerspeicher {label}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"{DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", de)} · {(_state.IsSimulation ? "Simulator" : "Fahrzeug")}");
        sb.AppendLine("Hinweis: Code-Zuordnung am echten Fahrzeug noch unbestätigt.");
        sb.AppendLine();
        foreach (var group in Groups)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"{group.Name}: {group.Status}{(group.Error is { } e ? " – " + e : string.Empty)}");
            foreach (var entry in group.Entries)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  {entry.Code}  {entry.Title}  [{entry.Summary}]");
                if (entry.EnvironmentText is { } env)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"        {env}");
                }
            }
        }

        var path = Path.Combine(AppFolders.Get(AppFolders.Reports), $"fehlerspeicher_{DateTime.Now:yyyyMMdd_HHmmss_fff}.txt");
        File.WriteAllText(path, sb.ToString());
        return path;
    }

    private void Resubscribe()
    {
        _subscription?.Dispose();
        _subscription = null;
        if (SelectedEntry is not { } entry)
        {
            return;
        }

        var ids = entry.Entry.Knowledge.AllLiveData.Where(_chips.ContainsKey).ToList();
        foreach (var id in ids)
        {
            _chips[id].ValueText = "–";
        }

        if (ids.Count > 0)
        {
            _subscription = _state.Hub.Subscribe(ids, sample =>
            {
                foreach (var (id, value) in sample.Values)
                {
                    if (_chips.TryGetValue(id, out var chip))
                    {
                        chip.Update(value);
                    }
                }

                foreach (var (id, error) in sample.Errors)
                {
                    if (_chips.TryGetValue(id, out var chip))
                    {
                        chip.ValueText = error;
                    }
                }
            }, TimeSpan.FromMilliseconds(250));
        }
    }

    private void ApplySimFault(SimFault fault, bool active)
    {
        if (_syncingToggles || _state.Simulator is not { } sim)
        {
            return;
        }

        sim.Engine.SetFault(fault, active);
        var info = SimFaultCatalog.Get(fault, _state.Vehicle);
        StatusMessage = active
            ? $"Simulator: Defekt eingebaut – {info.Title}. Symptom: {info.Symptom}."
            : $"Simulator: {info.Title} repariert. Der gespeicherte Fehler bleibt bis zum Löschen.";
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

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.Mode))
        {
            return;
        }

        OnPropertyChanged(nameof(IsSimulation));
        OnPropertyChanged(nameof(IsLiveVehicle));
        OnPropertyChanged(nameof(CanRead));
        OnPropertyChanged(nameof(ShowNotConnectedHint));
        OnPropertyChanged(nameof(CanTriggerFaults));
        ReadAllCommand.NotifyCanExecuteChanged();
        foreach (var group in Groups)
        {
            group.Entries.Clear();
            group.Error = null;
            group.HasBeenRead = false;
            group.Status = "noch nicht gelesen";
            group.RaiseEmpty();
        }

        SelectedEntry = null;
        PendingClear = null;
        ClearResult = null;
        SyncToggles();
    }
}
