using CommunityToolkit.Mvvm.ComponentModel;
using TrackCore.Core.Faults;
using TrackCore.Core.Profiles;
using TrackCore.Core.Tracing;
using TrackCore.Core.Transport;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics.Detection;
using TrackCore.Protocols.Bus;
using TrackCore.Protocols.Gateway;
using TrackCore.Protocols.Link;
using TrackCore.Simulator;
using TrackCore.Transport;
using TrackCore.Tuning;

namespace TrackCore.App.Services;

public enum ConnectionMode
{
    Disconnected,
    Simulation,
    LiveVehicle,
}

/// <summary>Letzte Verbindung (bleibt nach dem Trennen für den Trace-Export erhalten).</summary>
public sealed record DiagnosticSession(DateTimeOffset Start, string TransportName, bool IsSimulated, EchoMode EchoMode);

/// <summary>Bitte, alle Seiten für ein Fahrzeug neu aufzubauen.</summary>
/// <param name="Vehicle">Fahrzeug mit Baujahr.</param>
/// <param name="Detection">Erkanntes echtes Fahrzeug, mit dem danach verbunden wird (null = kein Kabel).</param>
/// <param name="Scenario">Simulator danach mit diesem Szenario starten.</param>
public sealed record WorkspaceRequest(VehicleSpec Vehicle, DetectionResult? Detection = null, EngineScenario? Scenario = null);

/// <summary>
/// Gemeinsamer Zustand der App: Fahrzeugprofil, Telegramm-Mitschnitt und die aktuelle
/// Verbindung (Simulator oder echtes Kabel). Alle Seiten arbeiten mit derselben Instanz.
/// </summary>
public sealed partial class AppState : ObservableObject
{
    public AppState(VehicleProfile? profile = null, SimulatorOptions? simulatorOptions = null, VehicleSpec? vehicle = null, CarModelLibrary? carModels = null, DetectionResult? detection = null)
    {
        Vehicle = vehicle ?? simulatorOptions?.Vehicle ?? VehicleCatalog.Default;
        Detection = detection;
        Profile = profile ?? detection?.ProfileFor(Vehicle) ?? ProfileLoader.Load(Vehicle);
        SimulatorOptions = (simulatorOptions ?? new SimulatorOptions()) with { Vehicle = Vehicle };

        // Am echten Fahrzeug gibt es weniger Messwerte: Die Prüfschritte bleiben, nur ohne Live-Anzeige.
        Knowledge = DtcKnowledgeBase.LoadFor(Vehicle, Profile.Link is null ? Profile.Measurements.Select(m => m.Id).ToHashSet(StringComparer.Ordinal) : null);
        Hub = new LiveDataHub(this);
        CarModels = carModels ?? new CarModelLibrary();
    }

    /// <summary>
    /// Neuer Zustand für ein anderes Fahrzeug. Mitschnitt, letzte Sitzung, Kabeleinstellungen, 3D-Modell und
    /// gemerkte Fahrzeuge gehen mit.
    /// </summary>
    public AppState ForVehicle(VehicleSpec vehicle, DetectionResult? detection)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return new AppState(simulatorOptions: SimulatorOptions with { Vehicle = vehicle }, vehicle: vehicle, carModels: CarModels, detection: detection)
        {
            Trace = Trace,
            LastSession = LastSession,
            Cable = Cable,
            KnownVehicles = KnownVehicles,
            Job = detection?.Vin is { } vin && vin == Detection?.Vin ? Job : new WorkshopJob(isSimulated: false),
            TransportFactory = TransportFactory,
            EnetDiscovery = EnetDiscovery,
        };
    }

    /// <summary>Erkanntes echtes Fahrzeug, dessen Steuergeräte und Messwerte die Seiten zeigen (null = Simulator-Profil).</summary>
    public DetectionResult? Detection { get; }

    /// <summary>Bestätigte Fahrgestellnummern (nur auf diesem Rechner).</summary>
    public KnownVehicles KnownVehicles
    {
        get => _knownVehicles ??= new KnownVehicles(Path.Combine(AppFolders.Get(AppFolders.Settings), "fahrgestellnummern.json"));
        private init => _knownVehicles = value;
    }

    private KnownVehicles? _knownVehicles;

    /// <summary>Einstellungen für das Kabel.</summary>
    public CableSettings Cable { get; set; } = new();

    /// <summary>Ausgewähltes Fahrzeug (Motor, Antrieb, Steuergeräte, Kennlinien).</summary>
    public VehicleSpec Vehicle { get; }

    public VehicleProfile Profile { get; }

    /// <summary>Reparaturhilfe zu den Fehlercodes.</summary>
    public DtcKnowledgeBase Knowledge { get; }

    /// <summary>Gemeinsame Live-Datenabfrage aller Seiten.</summary>
    public LiveDataHub Hub { get; }

    /// <summary>Freigabeliste der Datenstände (Prüfstand → gesperrt/bestanden).</summary>
    public ApprovalStore Approvals => _approvals ??= new ApprovalStore(Path.Combine(AppFolders.Get(AppFolders.Dyno), "freigaben.json"));

    private ApprovalStore? _approvals;

    /// <summary>3D-Modell der Fahrzeugansicht (eingebaut oder importiert).</summary>
    public CarModelLibrary CarModels { get; }

    public SimulatorOptions SimulatorOptions { get; }

    /// <summary>Telegramm-Mitschnitt der laufenden Sitzung.</summary>
    public TraceBuffer Trace { get; private init; } = new(20_000);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected), nameof(IsSimulation), nameof(IsLiveVehicle))]
    public partial ConnectionMode Mode { get; private set; } = ConnectionMode.Disconnected;

    public DiagnosticBus? Bus { get; private set; }

    /// <summary>Nur im Simulationsmodus gesetzt.</summary>
    public VirtualKLineBus? Simulator { get; private set; }

    public bool IsConnected => Mode != ConnectionMode.Disconnected;

    public bool IsSimulation => Mode == ConnectionMode.Simulation;

    public bool IsLiveVehicle => Mode == ConnectionMode.LiveVehicle;

    /// <summary>
    /// Nur-Lesen-Schutz für das echte Fahrzeug. An beim Programmstart und nach jedem Trennen vom Kabel;
    /// im Simulator ohne Wirkung.
    /// </summary>
    [ObservableProperty]
    public partial bool SafeRead { get; set; } = true;

    /// <summary>Hardware-Setup des virtuellen Prüfstands (wirkt nur im Simulator, nach jedem Fahrzeugwechsel Serie).</summary>
    [ObservableProperty]
    public partial RaceHardware Hardware { get; set; } = RaceHardware.Stock;

    partial void OnHardwareChanged(RaceHardware value)
    {
        if (Simulator is { } simulator)
        {
            simulator.Engine.Hardware = value;
        }
    }

    /// <summary>Daten der laufenden oder letzten Verbindung.</summary>
    public DiagnosticSession? LastSession { get; private set; }

    /// <summary>Für Tests: ersetzt das serielle Kabel.</summary>
    internal Func<string, SerialOptions, IKLineTransport> TransportFactory { get; set; } =
        (port, options) => new SerialKLineTransport(port, options);

    /// <summary>Für Tests: ersetzt die Suche nach BMW am Netzwerkanschluss.</summary>
    internal Func<CancellationToken, Task<IReadOnlyList<EnetVehicle>>> EnetDiscovery { get; set; } =
        token => EnetTransport.DiscoverAsync(TimeSpan.FromMilliseconds(800), token);

    partial void OnSafeReadChanged(bool value)
    {
        if (Bus is not { } bus)
        {
            return;
        }

        bus.SafeRead = value;
        if (!bus.Transport.IsSimulated)
        {
            Trace.Info("BUS", value ? "Nur-Lesen-Schutz eingeschaltet." : "Nur-Lesen-Schutz vom Benutzer ausgeschaltet.");
        }
    }

    /// <summary>Wird vor dem Trennen ausgelöst, damit laufende Abfragen sauber stoppen können.</summary>
    public event Func<Task>? Disconnecting;

    /// <summary>Eine Seite möchte zu einer anderen Seite wechseln (Typ des Seiten-ViewModels).</summary>
    public event Action<Type>? NavigationRequested;

    /// <param name="argument">Was die Seite dort gleich zeigen soll; sie holt es sich mit <see cref="TakeArgument{T}"/>.</param>
    public void RequestNavigation<TPage>(object? argument = null)
    {
        _navigationArgument = argument;
        NavigationRequested?.Invoke(typeof(TPage));
        _navigationArgument = null;
    }

    public T? TakeArgument<T>()
        where T : class
    {
        var argument = _navigationArgument as T;
        _navigationArgument = argument is null ? _navigationArgument : null;
        return argument;
    }

    private object? _navigationArgument;

    /// <summary>Werkstattauftrag: was an diesem Fahrzeug gefunden, geprüft und gelöscht wurde (für den Diagnosebericht).</summary>
    public WorkshopJob Job { get; private set; } = new(isSimulated: false);

    /// <summary>Eine Seite möchte Fahrzeug oder Profil wechseln (Hauptfenster baut alle Seiten neu auf).</summary>
    public event Func<WorkspaceRequest, Task>? WorkspaceRequested;

    public Task RequestWorkspaceAsync(WorkspaceRequest request) => WorkspaceRequested?.Invoke(request) ?? Task.CompletedTask;

    /// <summary>
    /// Startet den Simulator, wenn gerade nichts verbunden ist (das virtuelle Fahrzeug ist dann sofort
    /// bedienbar). Eine Verbindung zum echten Fahrzeug bleibt unangetastet. Gibt true zurück, wenn der
    /// Simulator danach läuft.
    /// </summary>
    public async Task<bool> EnsureSimulatorAsync(CancellationToken cancellationToken = default)
    {
        if (IsSimulation)
        {
            return true;
        }

        if (IsLiveVehicle || _connecting)
        {
            return false;
        }

        if (Detection is not null)
        {
            // Nach der Sitzung am Fahrzeug zeigen die Seiten noch dessen Messwerte: erst zurück zum Simulator-Profil.
            // Die neu aufgebaute Seite startet den Simulator dann selbst.
            await RequestWorkspaceAsync(new WorkspaceRequest(Vehicle));
            return false;
        }

        _connecting = true;
        try
        {
            await ConnectSimulatorAsync(EngineScenario.Idle, cancellationToken);
            return true;
        }
        finally
        {
            _connecting = false;
        }
    }

    private bool _connecting;

    public async Task ConnectSimulatorAsync(EngineScenario scenario, CancellationToken cancellationToken)
    {
        await DisconnectAsync();
        var profile = Detection is null ? Profile : ProfileLoader.Load(Vehicle);
        var simulator = SimulatedVehicle.Create(profile, SimulatorOptions with { InitialScenario = scenario });
        await ConnectAsync(simulator, profile, EchoMode.Auto, cancellationToken);
        simulator.Engine.Hardware = Hardware;
        Simulator = simulator;
        Mode = ConnectionMode.Simulation;
    }

    /// <summary>Sucht das Fahrzeug an allen passenden Leitungen (nur Lesebefehle). null = nichts antwortet.</summary>
    public async Task<DetectionResult?> DetectVehicleAsync(SerialPortInfo? port, IProgress<string> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        await DisconnectAsync();
        LastSession = new DiagnosticSession(DateTimeOffset.Now, port?.PortName ?? "ENET", false, Cable.Echo);
        Trace.Info("ERKENNUNG", "Fahrzeugerkennung gestartet (nur Lesebefehle).");
        IReadOnlyList<EnetVehicle> enet = [];
        if (Cable.Adapter is AdapterKind.Auto or AdapterKind.Enet)
        {
            progress.Report("Netzwerkanschluss wird nach einem ENET-Kabel abgesucht …");
            enet = await EnetDiscovery(cancellationToken);
        }

        var routes = ConnectionRoutes.Build(Cable, port, enet, Vehicle, TransportFactory);
        if (routes.Count == 0)
        {
            throw new InvalidOperationException(Cable.Adapter == AdapterKind.Enet
                ? "Am Netzwerkanschluss antwortet kein BMW. ENET-Kabel einstecken, Zündung einschalten, etwa 30 Sekunden warten."
                : "Kein Adapter gefunden. Kabel einstecken und „Aktualisieren“ drücken.");
        }

        var detector = new VehicleDetector(KnownVehicles, Trace);
        var vehicle = Vehicle;
        return await Task.Run(() => detector.DetectAsync(routes, vehicle, progress, cancellationToken), cancellationToken);
    }

    /// <summary>Verbindet mit dem erkannten Fahrzeug (<see cref="Detection"/>).</summary>
    public async Task ConnectDetectedAsync(CancellationToken cancellationToken)
    {
        var route = Detection?.Route ?? throw new InvalidOperationException("Es wurde noch kein Fahrzeug erkannt.");
        await DisconnectAsync();

        // Die Sitzung beginnt mit der Erkennung, damit der Raw-Trace sie enthält.
        var start = LastSession is { IsSimulated: false } session ? session.Start : DateTimeOffset.Now;
        await ConnectAsync(route.Open(), Profile, route.Echo, cancellationToken);
        LastSession = LastSession! with { Start = start };
        Mode = ConnectionMode.LiveVehicle;
    }

    public async Task DisconnectAsync()
    {
        if (Bus is null)
        {
            return;
        }

        if (Disconnecting is { } handlers)
        {
            foreach (var handler in handlers.GetInvocationList().Cast<Func<Task>>())
            {
                await handler();
            }
        }

        var bus = Bus;
        var wasLive = IsLiveVehicle;
        Bus = null;
        Simulator = null;
        await bus.DisposeAsync();
        await bus.Transport.DisposeAsync();
        Mode = ConnectionMode.Disconnected;
        if (wasLive)
        {
            // Jede neue Verbindung zum Fahrzeug beginnt wieder geschützt.
            SafeRead = true;
        }
    }

    private async Task ConnectAsync(IKLineTransport transport, VehicleProfile profile, EchoMode echoMode, CancellationToken cancellationToken)
    {
        LastSession = new DiagnosticSession(DateTimeOffset.Now, transport.Name, transport.IsSimulated, echoMode);
        if (transport.IsSimulated || Job.IsSimulated)
        {
            Job = new WorkshopJob(transport.IsSimulated); // Simulator und echtes Fahrzeug nie in einem Bericht mischen
        }

        var bus = new DiagnosticBus(
            transport,
            profile,
            Trace,
            new BusOptions { EchoMode = echoMode, Policy = RequestPolicy.ReadOnly, KeepAlive = true, SafeRead = SafeRead });
        try
        {
            await bus.ConnectAsync(cancellationToken);
        }
        catch
        {
            await transport.DisposeAsync();
            throw;
        }

        Bus = bus;
    }
}
