using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Core.Vehicles;

namespace TrackCore.App.ViewModels;

/// <summary>Eine Gruppe in der linken Navigation (Diagnose, Werkstatt, Fahrzeug, Tuning, Protokoll).</summary>
public sealed class NavGroupViewModel(MainWindowViewModel owner, string title, IEnumerable<PageViewModel> pages) : ViewModelBase
{
    public string Title { get; } = title;

    public ObservableCollection<PageViewModel> Pages { get; } = [.. pages];

    /// <summary>Ausgewählte Seite, falls sie in dieser Gruppe liegt. null aus der Liste wird ignoriert.</summary>
    public PageViewModel? Selected
    {
        get => Pages.Contains(owner.SelectedPage) ? owner.SelectedPage : null;
        set
        {
            if (value is not null && !ReferenceEquals(value, owner.SelectedPage))
            {
                owner.SelectedPage = value;
            }
        }
    }

    internal void Refresh() => OnPropertyChanged(nameof(Selected));
}

public sealed partial class MainWindowViewModel : ViewModelBase
{
    private static readonly IBrush SimulationBrush = new SolidColorBrush(Color.Parse("#F2B33D"));
    private static readonly IBrush LiveBrush = new SolidColorBrush(Color.Parse("#FF5A5F"));
    private static readonly IBrush OfflineBrush = new SolidColorBrush(Color.Parse("#283442"));
    private static readonly IBrush DarkInk = new SolidColorBrush(Color.Parse("#1B1006"));
    private static readonly IBrush LightInk = new SolidColorBrush(Color.Parse("#EEF2F6"));
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly DispatcherTimer _statusTimer;
    private bool _switching;

    public MainWindowViewModel()
        : this(new AppState(vehicle: VehicleSettings.Load()))
    {
    }

    public MainWindowViewModel(AppState state)
    {
        Picker = new VehiclePickerViewModel(state.Vehicle, ApplyPickedVehicleAsync);
        Update = new UpdateViewModel(this);
        BuildWorkspace(state);
        _statusTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => UpdateStatus());
        _statusTimer.Start();
        UpdateStatus();
    }

    public AppState State { get; private set; } = null!;

    public ConnectionViewModel Connection { get; private set; } = null!;

    public LiveDataViewModel LiveData { get; private set; } = null!;

    public TraceViewModel Trace { get; private set; } = null!;

    public DashboardViewModel Dashboard { get; private set; } = null!;

    public CodingViewModel Coding { get; private set; } = null!;

    public ServiceViewModel Service { get; private set; } = null!;

    /// <summary>„Diagnose &amp; Fehlerspeicher“: Fahrzeugscan, gefundene Fehler und Prüfpläne.</summary>
    public VehicleScanViewModel Scan { get; private set; } = null!;

    public ActuatorViewModel Actuators { get; private set; } = null!;

    public LogViewerViewModel LogViewer { get; private set; } = null!;

    /// <summary>Prüfstand. Nur bei freigeschalteten Motorsport-/Testfahrzeugen vorhanden (<see cref="HasTuning"/>).</summary>
    public DynoViewModel Dyno => _dyno ?? throw new InvalidOperationException(VehicleSpec.TuningLockedNote);

    public PerformanceViewModel Performance => _performance ?? throw new InvalidOperationException(VehicleSpec.TuningLockedNote);

    private DynoViewModel? _dyno;
    private PerformanceViewModel? _performance;

    /// <summary>Kennfeld-Werkstatt; nur bei freigeschalteten Fahrzeugen vorhanden.</summary>
    public EcuFileViewModel Workshop => _workshop ?? throw new InvalidOperationException(VehicleSpec.TuningLockedNote);

    private EcuFileViewModel? _workshop;

    /// <summary>Stage-Check nach dem Flashen; nur bei freigeschalteten Fahrzeugen vorhanden.</summary>
    public StageCheckViewModel StageCheck => _stageCheck ?? throw new InvalidOperationException(VehicleSpec.TuningLockedNote);

    private StageCheckViewModel? _stageCheck;

    public bool HasTuning => _dyno is not null;

    public ObservableCollection<PageViewModel> Pages { get; } = [];

    /// <summary>Navigation in Gruppen.</summary>
    public ObservableCollection<NavGroupViewModel> NavGroups { get; } = [];

    /// <summary>Fahrzeugauswahl Marke → Baureihe → Modell → Baujahr.</summary>
    public VehiclePickerViewModel Picker { get; }

    /// <summary>App-Update über den Knopf in der Kopfzeile.</summary>
    public UpdateViewModel Update { get; }

    /// <summary>Schalter „Start-Sound“ in den Einstellungen.</summary>
    public bool StartSoundOn
    {
        get => StartSound.Enabled;
        set
        {
            StartSound.Enabled = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Auswahl in der Kopfzeile ist aufgeklappt.</summary>
    [ObservableProperty]
    public partial bool IsPickerOpen { get; set; }

    partial void OnIsPickerOpenChanged(bool value)
    {
        if (value)
        {
            Picker.Reset(State.Vehicle);
        }
    }

    private Task ApplyPickedVehicleAsync(VehicleSpec vehicle)
    {
        IsPickerOpen = false;
        return SwitchVehicleAsync(vehicle);
    }

    [ObservableProperty]
    public partial PageViewModel SelectedPage { get; set; }

    partial void OnSelectedPageChanged(PageViewModel oldValue, PageViewModel newValue)
    {
        // Beim ersten Setzen ist der alte Wert null (Feld noch nicht initialisiert).
        // Ein Fehler beim Aktivieren darf die Navigation nie blockieren: Er wird protokolliert,
        // die Seite wird trotzdem angezeigt.
        SafeSetActive(oldValue, false);
        SafeSetActive(newValue, true);
        foreach (var group in NavGroups)
        {
            group.Refresh();
        }
    }

    /// <summary>
    /// Wechselt das Fahrzeug. Ist gerade ein echtes Fahrzeug verbunden und passt die Auswahl zu dessen
    /// Diagnoseleitung, gilt sie als Korrektur der Erkennung: Die Verbindung bleibt und das Fahrzeug wird für
    /// diese Fahrgestellnummer gemerkt.
    /// </summary>
    public Task SwitchVehicleAsync(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        if (vehicle.Id == State.Vehicle.Id && vehicle.Year == State.Vehicle.Year)
        {
            return Task.CompletedTask;
        }

        var detection = State.IsLiveVehicle && State.Detection is { } live && vehicle.Generation.Links.Contains(live.Route.Link) ? live : null;
        if (detection?.Vin is { } vin)
        {
            try
            {
                State.KnownVehicles.Remember(vin, vehicle);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Error("Fahrzeug merken", ex);
            }
        }

        return RebuildAsync(new WorkspaceRequest(vehicle, detection));
    }

    /// <summary>
    /// Baut alle Seiten neu auf: laufende Abfragen stoppen, Verbindung trennen, Profil, Steuergeräte und Kennlinien
    /// laden. Danach mit dem erkannten Fahrzeug verbinden oder den Simulator wieder starten, falls er lief.
    /// </summary>
    private async Task RebuildAsync(WorkspaceRequest request)
    {
        if (_switching)
        {
            return;
        }

        _switching = true;
        try
        {
            var old = State;
            var vehicle = request.Vehicle;
            var wasSimulation = old.IsSimulation;
            var wasLive = old.IsLiveVehicle;
            var pageType = SelectedPage?.GetType();
            SafeSetActive(SelectedPage, false);
            try
            {
                await old.DisconnectAsync();
            }
            catch (Exception ex)
            {
                AppLog.Error("Fahrzeugwechsel: Trennen", ex);
            }

            foreach (var page in Pages)
            {
                try
                {
                    page.Shutdown();
                }
                catch (Exception ex)
                {
                    AppLog.Error($"Seite „{page.Title}“ beenden", ex);
                }
            }

            old.PropertyChanged -= OnStateChanged;
            old.NavigationRequested -= OnNavigationRequested;
            old.WorkspaceRequested -= RebuildAsync;
            try
            {
                BuildWorkspace(old.ForVehicle(vehicle, request.Detection), pageType);
            }
            catch (Exception ex)
            {
                // Halb aufgebaute Seiten wären unbenutzbar: zurück zum bisherigen Fahrzeug, statt die App zu beenden.
                var log = CrashGuard.Write($"Fahrzeugwechsel zu {vehicle.Name}", ex);
                BuildWorkspace(old.ForVehicle(old.Vehicle, null), pageType);
                Notice = $"{vehicle.Name} ließ sich nicht laden, {old.Vehicle.Name} bleibt ausgewählt. Einzelheiten: {log}";
                return;
            }

            VehicleSettings.Save(vehicle);
            AppLog.Info($"Fahrzeug gewechselt: {vehicle.Name}");
            Notice = null;
            if (request.Detection is not null)
            {
                await Connection.ConnectDetectedAsync();
            }
            else if (request.Scenario is { } scenario)
            {
                Connection.SelectedScenario = Connection.Scenarios.FirstOrDefault(o => o.Scenario == scenario) ?? Connection.SelectedScenario;
                await Connection.ConnectAsync();
            }
            else if (wasSimulation)
            {
                await State.EnsureSimulatorAsync();
            }
            else if (wasLive)
            {
                Notice = "Fahrzeug gewechselt, die Verbindung zum Kabel wurde getrennt. Unter „Verbindung“ neu verbinden.";
            }
        }
        finally
        {
            _switching = false;
            UpdateDashboardEntry();
            UpdateStatus();
        }
    }

    /// <summary>Kurzer Hinweis am unteren Fensterrand (z. B. nach dem Fahrzeugwechsel).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string? Notice { get; set; }

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    [RelayCommand]
    private void DismissNotice() => Notice = null;

    private void BuildWorkspace(AppState state, Type? selectType = null)
    {
        State = state;
        Connection = new ConnectionViewModel(state);
        Dashboard = new DashboardViewModel(state);
        LiveData = new LiveDataViewModel(state);
        Coding = new CodingViewModel(state);
        Service = new ServiceViewModel(state);
        Scan = new VehicleScanViewModel(state);
        Actuators = new ActuatorViewModel(state);
        LogViewer = new LogViewerViewModel(state);
        _dyno = state.Vehicle.TuningUnlocked ? new DynoViewModel(state) : null;
        _performance = state.Vehicle.TuningUnlocked ? new PerformanceViewModel(state) : null;
        _workshop = state.Vehicle.TuningUnlocked ? new EcuFileViewModel(state, _workshop) : null;
        _stageCheck = state.Vehicle.TuningUnlocked ? new StageCheckViewModel(state) : null;
        Trace = new TraceViewModel(state);
        PageViewModel[] tuning = _dyno is not null && _performance is not null && _workshop is not null && _stageCheck is not null
            ? [_dyno, _performance, _workshop, _stageCheck]
            : [new TuningLockedViewModel(state.Vehicle, () => IsPickerOpen = true)];
        Pages.Clear();
        foreach (var page in (PageViewModel[])[Connection, Scan, LiveData, Dashboard, Actuators, LogViewer, Coding, Service, .. tuning, Trace])
        {
            Pages.Add(page);
        }

        NavGroups.Clear();
        NavGroups.Add(new NavGroupViewModel(this, "Diagnose", [Connection, Scan, LiveData]));
        NavGroups.Add(new NavGroupViewModel(this, "Werkstatt", [Actuators, LogViewer]));
        NavGroups.Add(new NavGroupViewModel(this, "Fahrzeug", [Coding, Service]));
        NavGroups.Add(new NavGroupViewModel(this, "Tuning", tuning));
        NavGroups.Add(new NavGroupViewModel(this, "Protokoll", [Trace]));

        State.PropertyChanged += OnStateChanged;
        State.NavigationRequested += OnNavigationRequested;
        State.WorkspaceRequested += RebuildAsync;
        Picker.Reset(state.Vehicle);
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(Connection));
        OnPropertyChanged(nameof(Dashboard));
        OnPropertyChanged(nameof(LiveData));
        OnPropertyChanged(nameof(Coding));
        OnPropertyChanged(nameof(Service));
        OnPropertyChanged(nameof(Scan));
        OnPropertyChanged(nameof(Actuators));
        OnPropertyChanged(nameof(LogViewer));
        OnPropertyChanged(nameof(HasTuning));
        OnPropertyChanged(nameof(Trace));
        OnPropertyChanged(nameof(VehicleText));
        OnPropertyChanged(nameof(VehicleEngine));
        OnPropertyChanged(nameof(VehicleDetail));
        OnPropertyChanged(nameof(VehicleAccess));
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(ModeBrush));
        OnPropertyChanged(nameof(ModeInk));
        RaiseSafeRead();
        // Prüfstand offen und das neue Fahrzeug hat keinen: die Hinweisseite an derselben Stelle zeigen.
        var wasTuning = selectType is not null && (selectType == typeof(DynoViewModel) || selectType == typeof(PerformanceViewModel) || selectType == typeof(EcuFileViewModel) || selectType == typeof(StageCheckViewModel) || selectType == typeof(TuningLockedViewModel));
        SelectedPage = (selectType is null ? null : Pages.FirstOrDefault(selectType.IsInstanceOfType)) ?? (wasTuning ? tuning[0] : Connection);
        SafeSetActive(SelectedPage, true);
        foreach (var group in NavGroups)
        {
            group.Refresh();
        }
    }

    private void OnNavigationRequested(Type type)
    {
        if (Pages.FirstOrDefault(type.IsInstanceOfType) is { } page)
        {
            SelectedPage = page;
        }
    }

    private static void SafeSetActive(PageViewModel? page, bool active)
    {
        if (page is null)
        {
            return;
        }

        try
        {
            page.SetActive(active);
        }
        catch (Exception ex)
        {
            AppLog.Error($"Seite „{page.Title}“ {(active ? "aktivieren" : "verlassen")}", ex);
        }
    }

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    public string ModeText => State.Mode switch
    {
        ConnectionMode.Simulation => "Simulation",
        ConnectionMode.LiveVehicle => "Live-Fahrzeug",
        _ => "Nicht verbunden",
    };

    public IBrush ModeBrush => State.Mode switch
    {
        ConnectionMode.Simulation => SimulationBrush,
        ConnectionMode.LiveVehicle => LiveBrush,
        _ => OfflineBrush,
    };

    /// <summary>Schrift- und Punktfarbe im Modus-Abzeichen (dunkel auf Gelb/Rot, hell auf Grau).</summary>
    public IBrush ModeInk => State.Mode == ConnectionMode.Disconnected ? LightInk : DarkInk;

    /// <summary>Stand des Nur-Lesen-Schutzes für das echte Fahrzeug.</summary>
    public string PolicyText => State.SafeRead ? "Nur-Lesen-Schutz an" : "Nur-Lesen-Schutz aus";

    public string PolicyHint => State.SafeRead
        ? "Am echten Fahrzeug wird nur gelesen. Im Simulator ist alles erlaubt."
        : "Am echten Fahrzeug sind nach Bestätigung das Löschen von Fehlern und freigegebene Stellglied-Tests möglich. Einschalten unter „Verbindung“.";

    public bool SafeReadOn => State.SafeRead;

    public bool SafeReadOff => !State.SafeRead;

    public string AppName => Branding.WordMark;

    public string Tagline => Branding.Tagline;

    public string VehicleText => State.Vehicle.Name;

    /// <summary>Motor in einer Zeile (Kopfzeile).</summary>
    public string VehicleEngine => State.Vehicle.Engine.Summary;

    /// <summary>Motor und Antrieb in einer Zeile.</summary>
    public string VehicleDetail
    {
        get
        {
            var v = State.Vehicle;
            return string.Create(German, $"{v.Body} · {v.Engine.Code} {v.Engine.DisplacementCc / 1000:0.0} l {v.Engine.Cylinders}-Zyl. · {v.Engine.PowerPs} PS / {v.Engine.TorqueNm} Nm · {v.Drivetrain.Gearbox}");
        }
    }

    /// <summary>Was am echten Fahrzeug geht.</summary>
    public string VehicleAccess =>
        $"Am Fahrzeug: {string.Join(" oder ", State.Vehicle.Generation.Links.Select(VehicleGenerations.Describe))}, nur lesen";

    /// <summary>Programmversion, z. B. „Version 0.5.0“.</summary>
    public string VersionText => $"Version {TraceExport.AppVersion}";

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.SafeRead))
        {
            RaiseSafeRead();
        }

        if (e.PropertyName == nameof(AppState.Mode))
        {
            OnPropertyChanged(nameof(ModeText));
            OnPropertyChanged(nameof(ModeBrush));
            OnPropertyChanged(nameof(ModeInk));
            UpdateDashboardEntry();
            UpdateStatus();
        }
    }

    /// <summary>„Tacho &amp; Fahrpedal“ gehört zum virtuellen Fahrzeug und steht nur im Menü, solange die Simulation läuft.</summary>
    private void UpdateDashboardEntry()
    {
        var diagnosis = NavGroups[0];
        if (State.IsSimulation)
        {
            if (!diagnosis.Pages.Contains(Dashboard))
            {
                diagnosis.Pages.Add(Dashboard);
                diagnosis.Refresh();
            }

            return;
        }

        // Beim Fahrzeugwechsel startet die Simulation gleich wieder, dann bleibt der Tacho offen.
        if (!_switching && SelectedPage is DashboardViewModel)
        {
            SelectedPage = Connection;
        }

        diagnosis.Pages.Remove(Dashboard);
    }

    private void RaiseSafeRead()
    {
        OnPropertyChanged(nameof(PolicyText));
        OnPropertyChanged(nameof(PolicyHint));
        OnPropertyChanged(nameof(SafeReadOn));
        OnPropertyChanged(nameof(SafeReadOff));
    }

    private void UpdateStatus()
    {
        var bus = State.Bus;
        if (bus is null)
        {
            StatusText = "Nicht verbunden · unter „Verbindung“ Simulator oder echtes Fahrzeug wählen";
            return;
        }

        var s = bus.Statistics;
        var echo = bus.Link.EchoDetected switch
        {
            true => "Echo erkannt",
            false => "kein Echo",
            null => "Echo unbekannt",
        };
        StatusText = string.Create(
            CultureInfo.GetCultureInfo("de-DE"),
            $"{bus.Transport.Name} · {s.Requests} Anfragen · Ø {s.AverageResponseMs:0} ms · {s.Timeouts} Timeouts · {s.ChecksumErrors} Prüfsummenfehler · {s.Retries} Wiederholungen · {s.Blocked} blockiert · {echo}");
    }
}
