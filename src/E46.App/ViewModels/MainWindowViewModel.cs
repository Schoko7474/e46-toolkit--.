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
        LiveData = new LiveDataViewModel(state);
        Trace = new TraceViewModel(state);
        Pages =
        [
            Connection,
            LiveData,
            Trace,
            new PlaceholderViewModel(
                "Fehlerspeicher",
                "Icon.Alert",
                "Phase 2",
                "Fehlerspeicher aller Steuergeräte lesen, Klartexte und Umweltbedingungen anzeigen, gezielt löschen.",
                [
                    "Lesen über KWP 0x18 (DDE) bzw. DS2 (GM5, LSZ, Kombi)",
                    "Klartexte und Umweltbedingungen (km-Stand, Häufigkeit)",
                    "Löschen nur nach Bestätigung, Vorher/Nachher-Vergleich",
                    "Bericht exportieren",
                ]),
            new PlaceholderViewModel(
                "Codierung",
                "Icon.Wrench",
                "Phase 3",
                "Codierdaten von GM5, LSZ und Kombi lesen, sichern, gezielt ändern und zurückschreiben.",
                [
                    "Automatisches Backup vor jeder Änderung (Rohdaten + Hash)",
                    "US-Tagfahrlicht, Verriegeln beim Anfahren, Blinkerquittierung",
                    "Nur geprüfte Bitpositionen je Codier-Index, Rücklese-Vergleich",
                    "Ein-Klick-Wiederherstellung",
                ]),
            new PlaceholderViewModel(
                "ECU-Flasher",
                "Icon.Chip",
                "Phase 4",
                "DDE 5.0 (EDC16C1) lesen, .bin-Dateien prüfen, Checksummen korrigieren und sicher flashen – erst im Simulator.",
                [
                    "Bin-Analyse: Kennung, Bereichskarte, Hex-Vergleich mit Backup",
                    "Checksummen prüfen und korrigieren (nur verifizierte Algorithmen)",
                    "Preflight: Ladegerät, ≥ 13,0 V, Motor aus, Backup vorhanden",
                    "Zustandsautomat mit Journal und Recovery – zuerst gegen den Simulator",
                ]),
        ];
        SelectedPage = Connection;
        State.PropertyChanged += OnStateChanged;
        _statusTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => UpdateStatus());
        _statusTimer.Start();
        UpdateStatus();
    }

    public AppState State { get; }

    public ConnectionViewModel Connection { get; }

    public LiveDataViewModel LiveData { get; }

    public TraceViewModel Trace { get; }

    public ObservableCollection<PageViewModel> Pages { get; }

    [ObservableProperty]
    public partial PageViewModel SelectedPage { get; set; }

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

    public string PolicyText => "NUR LESEN";

    public string VehicleText => "E46 320cd · M47TU 150 PS · DDE 5.0";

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
