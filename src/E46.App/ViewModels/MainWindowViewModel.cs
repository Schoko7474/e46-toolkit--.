using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using E46.App.Services;
using E46.Core.Vehicles;

namespace E46.App.ViewModels;

/// <summary>Eine Gruppe in der linken Navigation (Diagnose, Fahrzeug, Tuning, Protokoll).</summary>
public sealed class NavGroupViewModel(MainWindowViewModel owner, string title, IReadOnlyList<PageViewModel> pages) : ViewModelBase
{
    public string Title { get; } = title;

    public IReadOnlyList<PageViewModel> Pages { get; } = pages;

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
        Vehicles = [.. VehicleCatalog.All];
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

    public FaultMemoryViewModel Faults { get; private set; } = null!;

    public CodingViewModel Coding { get; private set; } = null!;

    public ServiceViewModel Service { get; private set; } = null!;

    public DynoViewModel Dyno { get; private set; } = null!;

    public PerformanceViewModel Performance { get; private set; } = null!;

    public ObservableCollection<PageViewModel> Pages { get; } = [];

    /// <summary>Navigation in Gruppen.</summary>
    public ObservableCollection<NavGroupViewModel> NavGroups { get; } = [];

    /// <summary>Fahrzeuge zur Auswahl (Kopfzeile, Verbindung, Prüfstand).</summary>
    public IReadOnlyList<VehicleSpec> Vehicles { get; }

    /// <summary>Gewähltes Fahrzeug. Ein Wechsel trennt die Verbindung und baut alle Seiten neu auf.</summary>
    public VehicleSpec SelectedVehicle
    {
        get => State.Vehicle;
        set
        {
            if (value is not null && !ReferenceEquals(value, State.Vehicle))
            {
                _ = SwitchVehicleAsync(value);
            }
        }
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
    /// Wechselt das Fahrzeug: laufende Abfragen stoppen, Verbindung trennen, Seiten neu aufbauen
    /// (Profil, Steuergeräte, Kennlinien, Test-Maps). Lief der Simulator, startet er mit dem neuen Fahrzeug neu.
    /// </summary>
    public async Task SwitchVehicleAsync(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        if (_switching || ReferenceEquals(vehicle, State.Vehicle))
        {
            OnPropertyChanged(nameof(SelectedVehicle));
            return;
        }

        _switching = true;
        try
        {
            var old = State;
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
            old.VehicleChangeRequested -= OnVehicleChangeRequested;
            var state = new AppState(simulatorOptions: old.SimulatorOptions with { Vehicle = vehicle }, vehicle: vehicle, carModels: old.CarModels);
            BuildWorkspace(state, pageType);
            VehicleSettings.Save(vehicle);
            AppLog.Info($"Fahrzeug gewechselt: {vehicle.Name}");
            if (wasSimulation)
            {
                await State.EnsureSimulatorAsync();
            }

            Notice = wasLive && !vehicle.RealVehicleSupported
                ? $"{vehicle.ShortName}: {vehicle.RealVehicleNote}"
                : wasLive
                    ? "Fahrzeug gewechselt – Verbindung zum Kabel wurde getrennt. Unter „Verbindung“ neu verbinden."
                    : null;
        }
        finally
        {
            _switching = false;
            UpdateStatus();
        }
    }

    /// <summary>Kurzer Hinweis unter der Kopfzeile (z. B. nach dem Fahrzeugwechsel).</summary>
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
        Faults = new FaultMemoryViewModel(state);
        Coding = new CodingViewModel(state);
        Service = new ServiceViewModel(state);
        Dyno = new DynoViewModel(state);
        Performance = new PerformanceViewModel(state);
        Trace = new TraceViewModel(state);
        var flasher = new PlaceholderViewModel(
            "ECU-Flasher",
            "Icon.Chip",
            "Phase 4",
            $"{state.Vehicle.Engine.EcuName} am echten Fahrzeug lesen und flashen – erst wenn Kennung, Layout und Checksummen-Verfahren bestätigt sind.",
            [
                "Nur Dateien, die im Prüfstand ohne Bauteilschaden durchgelaufen sind (Freigabeliste, SHA-256)",
                "Checksummen prüfen und korrigieren (nur verifizierte Algorithmen)",
                "Preflight: Ladegerät, ≥ 13,0 V, Motor aus, Backup vorhanden",
                "Zustandsautomat mit Journal und Recovery – zuerst gegen den Simulator",
            ]);
        Pages.Clear();
        foreach (var page in new PageViewModel[] { Connection, Dashboard, LiveData, Faults, Coding, Service, Dyno, Performance, flasher, Trace })
        {
            Pages.Add(page);
        }

        NavGroups.Clear();
        NavGroups.Add(new NavGroupViewModel(this, "Diagnose", [Connection, Dashboard, LiveData, Faults]));
        NavGroups.Add(new NavGroupViewModel(this, "Fahrzeug", [Coding, Service]));
        NavGroups.Add(new NavGroupViewModel(this, "Tuning", [Dyno, Performance, flasher]));
        NavGroups.Add(new NavGroupViewModel(this, "Protokoll", [Trace]));

        State.PropertyChanged += OnStateChanged;
        State.NavigationRequested += OnNavigationRequested;
        State.VehicleChangeRequested += OnVehicleChangeRequested;
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(Connection));
        OnPropertyChanged(nameof(Dashboard));
        OnPropertyChanged(nameof(LiveData));
        OnPropertyChanged(nameof(Faults));
        OnPropertyChanged(nameof(Coding));
        OnPropertyChanged(nameof(Service));
        OnPropertyChanged(nameof(Dyno));
        OnPropertyChanged(nameof(Performance));
        OnPropertyChanged(nameof(Trace));
        OnPropertyChanged(nameof(SelectedVehicle));
        OnPropertyChanged(nameof(VehicleText));
        OnPropertyChanged(nameof(VehicleDetail));
        OnPropertyChanged(nameof(VehicleAccess));
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(ModeBrush));
        OnPropertyChanged(nameof(ModeInk));
        RaiseSafeRead();
        SelectedPage = (selectType is null ? null : Pages.FirstOrDefault(selectType.IsInstanceOfType)) ?? Connection;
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

    private void OnVehicleChangeRequested(VehicleSpec vehicle) => _ = SwitchVehicleAsync(vehicle);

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
        : "Am echten Fahrzeug ist das Löschen des Fehlerspeichers nach Bestätigung möglich. Einschalten unter „Verbindung“.";

    public bool SafeReadOn => State.SafeRead;

    public bool SafeReadOff => !State.SafeRead;

    public string AppName => Branding.WordMark;

    public string Tagline => Branding.Tagline;

    public string VehicleText => State.Vehicle.Name;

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
    public string VehicleAccess => State.Vehicle.RealVehicleSupported
        ? "Echtes Fahrzeug: K-Line, nur lesen"
        : $"Nur Simulator (echtes Fahrzeug: {State.Vehicle.Connection.LineName})";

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
            UpdateStatus();
        }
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
            StatusText = "Nicht verbunden · Simulator oder K+DCAN-Kabel unter „Verbindung“ wählen";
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
