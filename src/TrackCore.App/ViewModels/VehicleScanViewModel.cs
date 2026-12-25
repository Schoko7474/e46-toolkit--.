using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Core;
using TrackCore.Core.Faults;
using TrackCore.Core.Profiles;
using TrackCore.Core.Service;
using TrackCore.Diagnostics;
using TrackCore.Protocols.Bus;

namespace TrackCore.App.ViewModels;

/// <summary>Kachel eines Steuergeräts mit Status-Ampel.</summary>
public sealed partial class ModuleTileViewModel(EcuDefinition ecu) : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOk), nameof(IsStored), nameof(IsFaults), nameof(IsUnreadable), nameof(IsScanning), nameof(IsDim), nameof(StatusText), nameof(Address), nameof(IdentText), nameof(Note), nameof(HasNote), nameof(HasEntries))]
    public partial ModuleScan Scan { get; set; } = new(ecu, ModuleState.Pending, [], [], null);

    public string EcuId { get; } = ecu.Id;

    public string Label { get; } = ecu.Label;

    public string Name { get; } = ecu.Name;

    public string Address => $"Adresse {Hex.Format([Scan.Ecu.Address])}";

    public bool IsOk => Scan.State == ModuleState.Ok;

    public bool IsStored => Scan.State == ModuleState.Stored;

    public bool IsFaults => Scan.State == ModuleState.Faults;

    public bool IsUnreadable => Scan.State == ModuleState.Unreadable;

    public bool IsScanning => Scan.State == ModuleState.Scanning;

    public bool IsDim => Scan.State is ModuleState.Absent or ModuleState.Pending;

    public string StatusText => Scan.State switch
    {
        ModuleState.Pending => "Noch nicht abgefragt",
        ModuleState.Scanning => "Wird abgefragt …",
        ModuleState.Ok => "Kein Fehler",
        ModuleState.Stored => $"{Scan.Entries.Count} gespeichert",
        ModuleState.Faults => $"{Scan.Entries.Count} Fehler",
        ModuleState.Unreadable => "Fehlerspeicher nicht lesbar",
        _ => "Nicht verbaut / keine Antwort",
    };

    public string IdentText => Scan.Ident.Count == 0 ? "–" : string.Join(" · ", Scan.Ident.Where(i => i.Value != IdentCodec.NotAvailable).Select(i => $"{i.Name} {i.Value}"));

    public string? Note => Scan.Note;

    public bool HasNote => !string.IsNullOrWhiteSpace(Scan.Note);

    public bool HasEntries => Scan.Entries.Count > 0;
}

/// <summary>
/// Diagnose &amp; Fehlerspeicher: fragt mit einem Klick alle Steuergeräte ab und zeigt sie als Kacheln mit Ampel. Darunter
/// stehen nur die Fehler, die das Fahrzeug wirklich gemeldet hat, jeder mit Reparaturhilfe und Prüfplan (geführte
/// Fehlersuche mit Live-Werten, Sprung zu Stellglied-Test, Log und Adaption, Bewertung je Schritt). Löscht auf Wunsch
/// alle Fehlerspeicher und scannt danach zur Kontrolle noch einmal. Von hier entsteht auch der Diagnosebericht.
/// </summary>
public sealed partial class VehicleScanViewModel : WorkshopPageViewModel
{
    private readonly Dictionary<string, LiveChipViewModel> _chips;
    private readonly Dictionary<(string Ecu, int RawCode, int Index), FaultViewModel> _known = [];
    private WorkshopJob _job;
    private IDisposable? _subscription;
    private bool _scanning;

    public VehicleScanViewModel(AppState state)
        : base(state, "Diagnose & Fehlerspeicher", "Icon.Scan")
    {
        _job = state.Job;
        _chips = state.Profile.Measurements.ToDictionary(m => m.Id, m => new LiveChipViewModel(m), StringComparer.Ordinal);
        Modules = [.. VehicleScanService.Plan(state.Vehicle, state.Profile).Select(e => new ModuleTileViewModel(e))];
        Simulator = new FaultSimulatorViewModel(state);
        ShowResult();
        State.PropertyChanged += OnStateChanged;
    }

    public string VehicleName => State.Vehicle.Name;

    public string? DisconnectedHint => State.IsConnected ? null
        : State.Job.IsSimulated || State.Job.LastScan is null
            ? "Nicht verbunden: Der Scan läuft am virtuellen Fahrzeug. Für dein Auto zuerst unter „Verbindung“ das Kabel verbinden."
            : "Nicht verbunden: Zu sehen ist der letzte Scan deines Fahrzeugs. Für einen neuen Scan unter „Verbindung“ neu verbinden.";

    public ObservableCollection<ModuleTileViewModel> Modules { get; }

    /// <summary>Fehler aus dem letzten Lesen, vorhandene zuerst.</summary>
    public ObservableCollection<FaultViewModel> Faults { get; } = [];

    /// <summary>Fehler am virtuellen Fahrzeug einbauen.</summary>
    public FaultSimulatorViewModel Simulator { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial ModuleTileViewModel? SelectedModule { get; set; }

    public bool HasSelection => SelectedModule is not null;

    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    /// <summary>Satz unter „Gefundene Fehler“.</summary>
    [ObservableProperty]
    public partial string FaultsHint { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClear))]
    public partial bool HasFaults { get; private set; }

    public bool CanClear => HasFaults && IsIdle && State.IsConnected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    public partial string? ReportPath { get; private set; }

    public bool HasReport => ReportPath is not null;

    /// <summary>Für Tests: Bericht nicht mit dem Standardprogramm öffnen und den Browser für das PDF vorgeben.</summary>
    internal Func<string, CancellationToken, Task<string?>> PdfPrint { get; set; } = (html, token) => PdfPrinter.PrintAsync(html, token);

    [RelayCommand]
    public Task ScanAsync() => RunAsync(ScanCoreAsync);

    /// <summary>Einzelheiten zum Steuergerät zeigen und seine Fehler aufklappen.</summary>
    [RelayCommand]
    public void SelectModule(ModuleTileViewModel tile)
    {
        SelectedModule = tile;
        foreach (var fault in Faults.Where(f => f.EcuId == tile.EcuId))
        {
            fault.IsExpanded = true;
        }
    }

    /// <summary>Alle Fehlerspeicher löschen (nach Rückfrage), danach automatisch der Kontroll-Scan.</summary>
    [RelayCommand]
    public void ClearAll()
    {
        var tiles = Modules.Where(m => m.HasEntries).ToList();
        AskClear(
            $"{Faults.Count} Fehler in {tiles.Count} Steuergeräten löschen ({string.Join(", ", tiles.Select(m => m.Label))})?",
            "Danach folgt ein Kontroll-Scan.",
            tiles,
            fullScan: true);
    }

    [RelayCommand]
    public void ClearModule(ModuleTileViewModel? tile)
    {
        if (tile is not null)
        {
            AskClear(
                $"Fehlerspeicher von {tile.Name} löschen ({tile.Scan.Entries.Count} Fehler)?",
                "Danach wird dieses Steuergerät neu gelesen.",
                tile.HasEntries ? [tile] : [],
                fullScan: false);
        }
    }

    private void AskClear(string question, string afterwards, IReadOnlyList<ModuleTileViewModel> tiles, bool fullScan)
    {
        if (!State.IsConnected || tiles.Count == 0)
        {
            SetMessage(State.IsConnected ? "Es gibt nichts zu löschen. Erst scannen." : "Nicht verbunden. Zum Löschen unter „Verbindung“ neu verbinden und noch einmal scannen.", !State.IsConnected);
            return;
        }

        Ask(
            $"{question} Erst löschen, wenn die Ursachen behoben und die Hinweise im Prüfplan gelesen sind. " +
            $"TrackCore sichert die Fehler vorher in einer Textdatei, im Diagnosebericht bleiben sie stehen. {afterwards}",
            token => ClearAsync(tiles, fullScan, token));
    }

    /// <summary>Knopf eines Prüfschritts: zum Stellglied-Test, zum Log, zur Adaption oder das Steuergerät löschen.</summary>
    [RelayCommand]
    public void RunStep(GuideStepViewModel? row)
    {
        switch (row?.Step)
        {
            case { Kind: GuideStepKind.Actuator } step when WorkshopCatalog.FindTest(State.Vehicle, step.TargetId) is { } test:
                State.RequestNavigation<ActuatorViewModel>(test);
                break;
            case { Kind: GuideStepKind.Adaptation } step when WorkshopCatalog.FindAdaptation(State.Vehicle, step.TargetId) is { } adaptation:
                State.RequestNavigation<ActuatorViewModel>(adaptation);
                break;
            case { Kind: GuideStepKind.Log } step:
                State.RequestNavigation<LogViewerViewModel>(step.Signals);
                break;
            case { Kind: GuideStepKind.Clear }:
                ClearModule(Modules.FirstOrDefault(m => Faults.Any(f => f.EcuId == m.EcuId && f.Steps.Contains(row))));
                break;
        }
    }

    [RelayCommand]
    public Task CreateReportAsync() => RunAsync(async token =>
    {
        var bus = await BusAsync();
        if (State.Job.LastScan is null)
        {
            await ScanCoreAsync(token);
        }

        SetMessage("Kilometerstände, Fahrgestellnummern, Batterie und Wartung werden gelesen …", false);
        var html = await WorkshopReport.CreateAsync(State, bus, token);
        var path = Path.Combine(AppFolders.Get(AppFolders.Reports), $"diagnosebericht_{DateTime.Now:yyyyMMdd_HHmmss}.html");
        await File.WriteAllTextAsync(path, html, token);
        SetMessage("PDF wird erzeugt …", false);
        ReportPath = await PdfPrint(path, token) ?? path;
        var pdf = ReportPath != path;
        var opened = SystemTools.OpenFile(ReportPath);
        SetMessage(
            $"Diagnosebericht gespeichert{(opened ? " und geöffnet" : string.Empty)}: {ReportPath}" +
            (pdf ? string.Empty : ". Ein PDF ließ sich nicht erzeugen (Edge oder Chrome nicht gefunden). Im Browser mit Strg+P als PDF drucken."),
            false);
    });

    [RelayCommand]
    public void OpenReport()
    {
        if (ReportPath is { } path)
        {
            SystemTools.OpenFile(path);
        }
    }

    [RelayCommand]
    public void OpenReportFolder() => SystemTools.OpenFolder(AppFolders.Get(AppFolders.Reports));

    public override void Shutdown()
    {
        base.Shutdown();
        State.PropertyChanged -= OnStateChanged;
    }

    protected override void OnActivated()
    {
        Simulator.Refresh();
        if (!_scanning)
        {
            ShowJob();
        }

        Resubscribe();
        if (State.TakeArgument<string>() is { } ecuId && Modules.FirstOrDefault(m => m.EcuId == ecuId) is { } tile)
        {
            _ = OpenModuleAsync(tile);
        }
    }

    protected override void OnDeactivated() => Resubscribe();

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(IsBusy))
        {
            // Während eines Scans ruhen die Live-Werte, sonst dauert er länger.
            OnPropertyChanged(nameof(CanClear));
            Resubscribe();
        }
    }

    /// <summary>Aus dem Stage-Check geöffnet: dieses Steuergerät gleich lesen und seine Fehler aufklappen.</summary>
    private async Task OpenModuleAsync(ModuleTileViewModel tile)
    {
        if (State.IsConnected && tile.Scan.Ecu.Faults is not null)
        {
            await RunAsync(async token =>
            {
                await ReadModuleAsync(await BusAsync(), tile, token);
                ShowResult();
            });
        }

        SelectModule(tile);
    }

    private async Task ReadModuleAsync(DiagnosticBus bus, ModuleTileViewModel tile, CancellationToken token)
    {
        var result = await new FaultMemoryService(bus, State.Knowledge).ReadAsync(tile.Scan.Ecu, token);
        State.Job.Update(result);
        tile.Scan = tile.Scan with { State = VehicleScanService.StateOf(result), Entries = result.Entries, Note = result.Error };
    }

    private async Task ScanCoreAsync(CancellationToken token)
    {
        Simulator.FaultMessage = null; // Sein „Jetzt … starten“ ist damit erledigt.
        var bus = await BusAsync();
        var service = new VehicleScanService(bus, State.Knowledge);
        var plan = VehicleScanService.Plan(State.Vehicle, State.Profile);
        foreach (var tile in Modules)
        {
            tile.Scan = new ModuleScan(plan.First(e => e.Id == tile.EcuId), ModuleState.Pending, [], [], null);
        }

        var done = 0;
        Progress = 0;
        _scanning = true;
        ShowResult();
        try
        {
            State.Job.AddScan(await service.RunAsync(plan, new Progress<ModuleScan>(m =>
            {
                Modules.First(t => t.EcuId == m.Ecu.Id).Scan = m;
                if (m.State != ModuleState.Scanning)
                {
                    Progress = 100.0 * ++done / plan.Count;
                    ShowResult();
                }
            }), token));
        }
        finally
        {
            // Auch nach einem Abbruch: letzter vollständiger Stand statt halb gefüllter Kacheln.
            _scanning = false;
            ShowJob();
            if (Faults.Count == 1)
            {
                Faults[0].IsExpanded = true;
            }
        }
    }

    private async Task ClearAsync(IReadOnlyList<ModuleTileViewModel> tiles, bool fullScan, CancellationToken token)
    {
        var bus = await BusAsync();
        var service = new VehicleScanService(bus, State.Knowledge);

        // Erst sichern: Klappt das nicht, wird auch nichts gelöscht.
        var report = await SaveFaultsAsync($"vor dem Löschen ({string.Join(", ", tiles.Select(t => t.Label))})", token);
        SetMessage("Fehlerspeicher werden gelöscht …", false);
        var results = await service.ClearAsync([.. tiles.Select(t => t.Scan)], token);
        foreach (var result in results)
        {
            State.Job.AddCleared(result.Ecu, result.Before, result.Error);
        }

        var cleared = results.Where(r => r.Error is null).ToList();
        try
        {
            // Kurz warten, damit die Eigendiagnose neu prüfen kann, dann kontrollieren.
            await Task.Delay(State.IsSimulation ? 1500 : 3000, token);
            if (fullScan)
            {
                await ScanCoreAsync(token);
            }
            else
            {
                foreach (var tile in tiles)
                {
                    await ReadModuleAsync(bus, tile, token);
                }

                ShowResult();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException)
        {
            var stopped = ex is OperationCanceledException;
            SetMessage(
                $"{(stopped ? "Abgebrochen." : ex.Message)} " +
                (cleared.Count == 0
                    ? "Kein Steuergerät hat das Löschen bestätigt."
                    : $"Schon gelöscht: {string.Join(", ", cleared.Select(c => c.Ecu.Label))}. Die Anzeige ist noch von vorher, bitte neu scannen. Stand vor dem Löschen: {report}"),
                !stopped || cleared.Count > 0);
            return;
        }

        var before = cleared.SelectMany(c => c.Before.Select(e => (c.Ecu.Id, e.Code))).ToHashSet();
        var back = Modules.SelectMany(m => m.Scan.Entries.Where(e => before.Contains((m.EcuId, e.Code))).Select(e => $"{m.Label} {e.Code}")).ToList();
        var silent = Modules.Where(m => m.Scan.State is ModuleState.Absent or ModuleState.Unreadable && cleared.Any(c => c.Ecu.Id == m.EcuId)).Select(m => m.Label).ToList();
        var text = $"{cleared.Sum(c => c.Before.Count)} Fehler gelöscht.";
        if (back.Count > 0)
        {
            text += $" Sofort wieder da: {string.Join(", ", back)}. Dort besteht die Ursache noch, erst reparieren.";
        }

        foreach (var failed in results.Where(r => r.Error is not null).GroupBy(r => r.Error))
        {
            text += $" {string.Join(", ", failed.Select(r => r.Ecu.Label))} nicht gelöscht: {failed.Key}";
        }

        if (silent.Count > 0)
        {
            text += $" Kontrolle nicht möglich: {string.Join(", ", silent)}. Zündung und Kabel prüfen, dann neu scannen.";
        }

        var clean = back.Count + silent.Count == 0 && cleared.Count == results.Count;
        SetMessage($"{text}{(clean ? " Kontroll-Scan ohne diese Fehler." : string.Empty)} Stand vor dem Löschen: {report}", !clean);
    }

    /// <summary>Hält alle gelesenen Fehler mit Umgebungsdaten in einer Textdatei fest.</summary>
    private async Task<string> SaveFaultsAsync(string label, CancellationToken token)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"TrackCore – Fehlerspeicher {label}");
        text.AppendLine(CultureInfo.InvariantCulture, $"{DateTime.Now:dd.MM.yyyy HH:mm:ss} · {VehicleName} · {(State.IsSimulation ? "Simulator" : "Fahrzeug")}");
        text.AppendLine("Hinweis: Code-Zuordnung am echten Fahrzeug noch unbestätigt.");
        text.AppendLine();
        foreach (var tile in Modules)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{tile.Name}: {tile.StatusText}{(tile.HasNote ? " – " + tile.Note : string.Empty)}");
            foreach (var fault in Faults.Where(f => f.EcuId == tile.EcuId))
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  {fault.Code}  {fault.Title}  [{fault.Summary}]");
                if (fault.EnvironmentText is { } environment)
                {
                    text.AppendLine(CultureInfo.InvariantCulture, $"        {environment}");
                }
            }
        }

        var path = Path.Combine(AppFolders.Get(AppFolders.Reports), $"fehlerspeicher_{DateTime.Now:yyyyMMdd_HHmmss_fff}.txt");
        await File.WriteAllTextAsync(path, text.ToString(), token);
        return path;
    }

    private void ShowJob()
    {
        foreach (var tile in Modules)
        {
            tile.Scan = State.Job.LastScan?.Modules.FirstOrDefault(m => m.Ecu.Id == tile.EcuId)
                        ?? (tile.IsScanning ? tile.Scan with { State = ModuleState.Pending } : tile.Scan);
        }

        ShowResult();
    }

    /// <summary>Fehlerliste und Zusammenfassung folgen den Kacheln.</summary>
    private void ShowResult()
    {
        if (!ReferenceEquals(_job, State.Job))
        {
            // Neuer Auftrag (Simulator neu gestartet oder anderes Fahrzeug): alte Bewertungen gelten nicht mehr.
            _job = State.Job;
            _known.Clear();
        }

        var faults = Modules.SelectMany(m => m.Scan.Entries).GroupBy(e => (e.Ecu.Id, e.RawCode)).SelectMany(g => g.Select(FaultFor))
            .OrderBy(f => f.IsPresent ? 0 : 1).ToList();
        if (!faults.SequenceEqual(Faults))
        {
            Faults.Clear();
            foreach (var fault in faults)
            {
                Faults.Add(fault);
            }

            Resubscribe();
        }

        HasFaults = Faults.Count > 0;
        var read = Modules.Where(m => m.Scan.State is not (ModuleState.Pending or ModuleState.Scanning)).ToList();
        var reachable = read.Count(m => m.Scan.Reachable);
        var unreadable = read.Count(m => m.IsUnreadable);
        var found = reachable == 0 ? "." // Ohne eine einzige Antwort wäre „keine Fehler“ eine falsche Entwarnung.
            : (HasFaults ? $", {Faults.Count} Fehler gespeichert" : ", keine Fehler gespeichert") +
              (unreadable == 0 ? "." : $", {unreadable} Fehlerspeicher nicht lesbar.");
        Summary = read.Count == Modules.Count ? $"{reachable} von {Modules.Count} Steuergeräten erreichbar{found}"
            : read.Count > 0 ? $"{(_scanning ? "Scan läuft: " : string.Empty)}{read.Count} von {Modules.Count} Steuergeräten abgefragt{found}"
            : _scanning ? "Scan läuft …"
            : "Noch kein Scan. Zündung an, dann „Komplett-Fahrzeugscan starten“.";
        FaultsHint = HasFaults ? "Fehler anklicken: Der Prüfplan öffnet sich direkt darunter."
            : read.Count == 0 ? "Nach dem Scan stehen hier nur die Fehler, die im Fahrzeug wirklich gespeichert sind."
            : reachable == 0 ? "Es hat kein Steuergerät geantwortet. Zündung und Kabel prüfen."
            : unreadable > 0 ? "In den lesbaren Steuergeräten ist kein Fehler gespeichert."
            : "Kein Fehler gespeichert.";
    }

    /// <summary>Derselbe Fehler behält über mehrere Scans seine Bewertungen und bleibt auf- oder zugeklappt.</summary>
    /// <param name="index">Manche VAG-Steuergeräte melden einen Code zweimal, mit verschiedenem Zustand: Jeder Eintrag bekommt seine Karte.</param>
    private FaultViewModel FaultFor(FaultEntry entry, int index)
    {
        if (_known.TryGetValue((entry.Ecu.Id, entry.RawCode, index), out var known))
        {
            known.Entry = entry;
            return known;
        }

        var fault = new FaultViewModel(entry, State.Vehicle, _chips);
        fault.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FaultViewModel.IsExpanded))
            {
                Resubscribe();
            }
            else if (e.PropertyName == nameof(FaultViewModel.ProgressText))
            {
                _job.SetGuide(fault.EcuId, new GuideRecord(
                    fault.EcuLabel, fault.Code, fault.Title, [.. fault.Steps.Select(s => new GuideStepRecord(s.Title, s.Verdict, s.Note.Trim()))]));
            }
        };
        return _known[(entry.Ecu.Id, entry.RawCode, index)] = fault;
    }

    /// <summary>Live-Werte nur für die aufgeklappten Fehler abfragen.</summary>
    private void Resubscribe()
    {
        _subscription?.Dispose();
        _subscription = null;
        var ids = Faults.Where(f => f.IsExpanded).SelectMany(f => f.Steps).SelectMany(s => s.Live).Select(c => c.Id).Distinct(StringComparer.Ordinal).ToList();
        if (!IsActive || IsBusy || ids.Count == 0)
        {
            return;
        }

        _subscription = State.Hub.Subscribe(ids, sample =>
        {
            foreach (var id in ids)
            {
                if (sample.Values.TryGetValue(id, out var value))
                {
                    _chips[id].Update(value);
                }
                else if (sample.Errors.TryGetValue(id, out var error))
                {
                    _chips[id].ValueText = error;
                }
            }
        }, TimeSpan.FromMilliseconds(250));
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.Mode))
        {
            return;
        }

        OnPropertyChanged(nameof(IsLiveVehicle));
        OnPropertyChanged(nameof(DisconnectedHint));
        OnPropertyChanged(nameof(CanClear));
        Simulator.Refresh();
        foreach (var chip in _chips.Values)
        {
            chip.ValueText = "–";
        }

        if (State.Job.LastScan is null && !IsBusy)
        {
            foreach (var tile in Modules)
            {
                tile.Scan = new ModuleScan(tile.Scan.Ecu, ModuleState.Pending, [], [], null);
            }

            SelectedModule = null;
            ReportPath = null;
            Progress = 0;
            ShowJob();
        }
    }
}
