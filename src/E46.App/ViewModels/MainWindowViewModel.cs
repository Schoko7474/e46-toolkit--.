using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using E46.App.Services;

namespace E46.App.ViewModels;

public sealed partial class MainWindowViewModel : ViewModelBase
{
    private static readonly IBrush SimulationBrush = new SolidColorBrush(Color.Parse("#F5A524"));
    private static readonly IBrush LiveBrush = new SolidColorBrush(Color.Parse("#E5484D"));
    private static readonly IBrush OfflineBrush = new SolidColorBrush(Color.Parse("#3A404B"));

    private readonly DispatcherTimer _statusTimer;

    public MainWindowViewModel()
        : this(new AppState())
    {
    }

    public MainWindowViewModel(AppState state)
    {
        State = state;
        Connection = new ConnectionViewModel(state);
        Dashboard = new DashboardViewModel(state);
        LiveData = new LiveDataViewModel(state);
        Faults = new FaultMemoryViewModel(state);
        Coding = new CodingViewModel(state);
        Dyno = new DynoViewModel(state);
        Trace = new TraceViewModel(state);
        Pages =
        [
            Connection,
            Dashboard,
            LiveData,
            Faults,
            Coding,
            Dyno,
            Trace,
            new PlaceholderViewModel(
                "ECU-Flasher",
                "Icon.Chip",
                "Phase 4",
                "DDE 5.0 (EDC16C1) am echten Fahrzeug lesen und flashen – erst wenn Kennung, Layout und Checksummen-Verfahren bestätigt sind.",
                [
                    "Nur Dateien, die im Prüfstand ohne Bauteilschaden durchgelaufen sind (Freigabeliste, SHA-256)",
                    "Checksummen prüfen und korrigieren (nur verifizierte Algorithmen)",
                    "Preflight: Ladegerät, ≥ 13,0 V, Motor aus, Backup vorhanden",
                    "Zustandsautomat mit Journal und Recovery – zuerst gegen den Simulator",
                ]),
        ];
        SelectedPage = Connection;
        State.PropertyChanged += OnStateChanged;
        State.NavigationRequested += type =>
        {
            if (Pages.FirstOrDefault(type.IsInstanceOfType) is { } page)
            {
                SelectedPage = page;
            }
        };
        _statusTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => UpdateStatus());
        _statusTimer.Start();
        UpdateStatus();
    }

    public AppState State { get; }

    public ConnectionViewModel Connection { get; }

    public LiveDataViewModel LiveData { get; }

    public TraceViewModel Trace { get; }

    public DashboardViewModel Dashboard { get; }

    public FaultMemoryViewModel Faults { get; }

    public CodingViewModel Coding { get; }

    public DynoViewModel Dyno { get; }

    public ObservableCollection<PageViewModel> Pages { get; }

    [ObservableProperty]
    public partial PageViewModel SelectedPage { get; set; }

    partial void OnSelectedPageChanged(PageViewModel oldValue, PageViewModel newValue)
    {
        // Beim ersten Setzen ist der alte Wert null (Feld noch nicht initialisiert).
        // Ein Fehler beim Aktivieren darf die Navigation nie blockieren: Er wird protokolliert,
        // die Seite wird trotzdem angezeigt.
        SafeSetActive(oldValue, false);
        SafeSetActive(newValue, true);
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
        ConnectionMode.Simulation => "SIMULATION",
        ConnectionMode.LiveVehicle => "LIVE-FAHRZEUG",
        _ => "NICHT VERBUNDEN",
    };

    public IBrush ModeBrush => State.Mode switch
    {
        ConnectionMode.Simulation => SimulationBrush,
        ConnectionMode.LiveVehicle => LiveBrush,
        _ => OfflineBrush,
    };

    public string PolicyText => "NUR LESEN · FREIGABE JE AKTION";

    public string AppName => Branding.WordMark;

    public string Tagline => Branding.Tagline;

    public string VehicleText => $"Fahrzeugprofil: {State.Profile.Name}";

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Mode))
        {
            OnPropertyChanged(nameof(ModeText));
            OnPropertyChanged(nameof(ModeBrush));
            UpdateStatus();
        }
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
