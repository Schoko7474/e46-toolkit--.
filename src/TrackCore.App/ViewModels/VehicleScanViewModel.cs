using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Core;
using TrackCore.Core.Profiles;
using TrackCore.Diagnostics;

namespace TrackCore.App.ViewModels;

/// <summary>Kachel eines Steuergeräts mit Status-Ampel.</summary>
public sealed partial class ModuleTileViewModel(EcuDefinition ecu) : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOk), nameof(IsStored), nameof(IsFaults), nameof(IsUnreadable), nameof(IsScanning), nameof(IsDim), nameof(StatusText), nameof(Address), nameof(IdentText), nameof(Note), nameof(HasNote), nameof(HasEntries), nameof(Entries))]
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

    public IReadOnlyList<FaultEntryViewModel> Entries => [.. Scan.Entries.Select(e => new FaultEntryViewModel(e, new Dictionary<string, LiveChipViewModel>()))];
}

/// <summary>
/// Komplett-Fahrzeugscan: fragt mit einem Klick alle Steuergeräte ab, zeigt sie als Kacheln mit Ampel, löscht auf
/// Wunsch alle Fehlerspeicher und scannt danach zur Kontrolle noch einmal. Von hier entsteht auch der Diagnosebericht.
/// </summary>
public sealed partial class VehicleScanViewModel : WorkshopPageViewModel
{
    public VehicleScanViewModel(AppState state)
        : base(state, "Komplett-Fahrzeugscan", "Icon.Scan")
    {
        Modules = [.. VehicleScanService.Plan(state.Vehicle, state.Profile).Select(e => new ModuleTileViewModel(e))];
        Interfaces = InterfaceGuide.For(state.Vehicle);
        State.PropertyChanged += OnStateChanged;
    }

    public string VehicleName => State.Vehicle.Name;

    public ObservableCollection<ModuleTileViewModel> Modules { get; }

    public IReadOnlyList<InterfaceHint> Interfaces { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial ModuleTileViewModel? SelectedModule { get; set; }

    public bool HasSelection => SelectedModule is not null;

    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = "Noch kein Scan. Zündung an, dann „Komplett-Fahrzeugscan starten“.";

    [ObservableProperty]
    public partial bool HasFaults { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    public partial string? ReportPath { get; private set; }

    public bool HasReport => ReportPath is not null;

    /// <summary>Für Tests: Bericht nicht mit dem Standardprogramm öffnen und den Browser für das PDF vorgeben.</summary>
    internal Func<string, CancellationToken, Task<string?>> PdfPrint { get; set; } = (html, token) => PdfPrinter.PrintAsync(html, token);

    [RelayCommand]
    public Task ScanAsync() => RunAsync(async token =>
    {
        var scan = await ScanCoreAsync(token);
        SetMessage($"Scan fertig in {scan.Duration.TotalSeconds:0} s.", false);
    });

    [RelayCommand]
    public void SelectModule(ModuleTileViewModel tile) => SelectedModule = tile;

    /// <summary>Alle Fehlerspeicher löschen (nach Rückfrage), danach automatisch der Kontroll-Scan.</summary>
    [RelayCommand]
    public void ClearAll()
    {
        var modules = Modules.Where(m => m.HasEntries).ToList();
        if (modules.Count == 0)
        {
            SetMessage("Es gibt nichts zu löschen. Erst scannen.", false);
            return;
        }

        Ask(
            $"{modules.Sum(m => m.Scan.Entries.Count)} Fehler in {modules.Count} Steuergeräten löschen ({string.Join(", ", modules.Select(m => m.Label))})? " +
            "Erst löschen, wenn die Ursachen behoben sind. Die gefundenen Fehler bleiben im Diagnosebericht. Danach folgt ein Kontroll-Scan.",
            token => ClearAsync([.. modules.Select(m => m.Scan)], fullScan: true, token));
    }

    [RelayCommand]
    public void ClearModule(ModuleTileViewModel? tile)
    {
        if (tile is { HasEntries: true })
        {
            Ask(
                $"Fehlerspeicher von {tile.Name} löschen ({tile.Scan.Entries.Count} Fehler)? Danach wird dieses Steuergerät neu gelesen.",
                token => ClearAsync([tile.Scan], fullScan: false, token));
        }
    }

    [RelayCommand]
    public void OpenFaults(ModuleTileViewModel? tile) => State.RequestNavigation<FaultMemoryViewModel>(tile?.EcuId);

    [RelayCommand]
    public void OpenGuide(FaultEntryViewModel? entry) => State.RequestNavigation<GuideViewModel>(entry?.Entry);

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
        ShowJob();
        if (State.TakeArgument<string>() is { } ecuId)
        {
            SelectedModule = Modules.FirstOrDefault(m => m.EcuId == ecuId);
        }
    }

    private async Task<VehicleScan> ScanCoreAsync(CancellationToken token)
    {
        var bus = await BusAsync();
        var service = new VehicleScanService(bus, State.Knowledge);
        var plan = VehicleScanService.Plan(State.Vehicle, State.Profile);
        foreach (var tile in Modules)
        {
            tile.Scan = new ModuleScan(plan.First(e => e.Id == tile.EcuId), ModuleState.Pending, [], [], null);
        }

        var done = 0;
        Progress = 0;
        try
        {
            var scan = await service.RunAsync(plan, new Progress<ModuleScan>(m =>
            {
                Modules.First(t => t.EcuId == m.Ecu.Id).Scan = m;
                if (m.State != ModuleState.Scanning)
                {
                    Progress = 100.0 * ++done / plan.Count;
                }
            }), token);
            State.Job.AddScan(scan);
            return scan;
        }
        finally
        {
            // Auch nach einem Abbruch: letzter vollständiger Stand statt halb gefüllter Kacheln.
            ShowJob();
        }
    }

    private async Task ClearAsync(IReadOnlyList<ModuleScan> modules, bool fullScan, CancellationToken token)
    {
        var bus = await BusAsync();
        var service = new VehicleScanService(bus, State.Knowledge);
        SetMessage("Fehlerspeicher werden gelöscht …", false);
        var cleared = await service.ClearAsync(modules, token);
        foreach (var result in cleared)
        {
            State.Job.AddCleared(result.Ecu, result.Before, result.Error);
        }

        // Kurz warten, damit die Eigendiagnose neu prüfen kann, dann kontrollieren.
        await Task.Delay(State.IsSimulation ? 1500 : 3000, token);
        if (fullScan)
        {
            await ScanCoreAsync(token);
        }
        else
        {
            var faults = new FaultMemoryService(bus, State.Knowledge);
            foreach (var module in modules)
            {
                State.Job.Update(await faults.ReadAsync(module.Ecu, token));
            }

            ShowJob();
        }

        var before = cleared.Where(c => c.Error is null).SelectMany(c => c.Before.Select(e => (c.Ecu.Id, e.Code))).ToHashSet();
        var back = Modules.SelectMany(m => m.Scan.Entries.Where(e => before.Contains((m.EcuId, e.Code))).Select(e => $"{m.Label} {e.Code}")).ToList();
        var refused = cleared.Where(c => c.Error is not null).Select(c => c.Ecu.Label).ToList();
        var text = $"{before.Count} Fehler gelöscht.";
        if (back.Count > 0)
        {
            text += $" Sofort wieder da: {string.Join(", ", back)}. Dort besteht die Ursache noch, erst reparieren.";
        }

        if (refused.Count > 0)
        {
            text += $" Nicht gelöscht: {string.Join(", ", refused)} (Steuergerät hat abgelehnt).";
        }

        SetMessage(back.Count + refused.Count == 0 ? $"{text} Kontroll-Scan ohne diese Fehler." : text, back.Count + refused.Count > 0);
    }

    private void ShowJob()
    {
        if (State.Job.LastScan is not { } scan)
        {
            HasFaults = false;
            Summary = "Noch kein Scan. Zündung an, dann „Komplett-Fahrzeugscan starten“.";
            return;
        }

        foreach (var tile in Modules)
        {
            tile.Scan = scan.Modules.FirstOrDefault(m => m.Ecu.Id == tile.EcuId) ?? tile.Scan;
        }

        HasFaults = scan.FaultCount > 0;
        var unreadable = scan.Modules.Count(m => m.State == ModuleState.Unreadable);
        Summary = $"{scan.Reachable} von {scan.Modules.Count} Steuergeräten erreichbar, " +
                  (scan.FaultCount == 0 ? "keine Fehler gespeichert" : $"{scan.FaultCount} Fehler gespeichert") +
                  (unreadable == 0 ? "." : $", {unreadable} Fehlerspeicher nicht lesbar.");
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.Mode))
        {
            return;
        }

        OnPropertyChanged(nameof(IsLiveVehicle));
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
