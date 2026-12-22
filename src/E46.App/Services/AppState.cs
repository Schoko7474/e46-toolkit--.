using CommunityToolkit.Mvvm.ComponentModel;
using E46.Core.Faults;
using E46.Core.Profiles;
using E46.Core.Tracing;
using E46.Core.Transport;
using E46.Core.Vehicles;
using E46.Protocols.Bus;
using E46.Protocols.Link;
using E46.Simulator;
using E46.Transport;
using E46.Tuning;

namespace E46.App.Services;

public enum ConnectionMode
{
    Disconnected,
    Simulation,
    LiveVehicle,
}

/// <summary>Letzte Verbindung (bleibt nach dem Trennen für den Trace-Export erhalten).</summary>
public sealed record DiagnosticSession(DateTimeOffset Start, string TransportName, bool IsSimulated, EchoMode EchoMode);

/// <summary>
/// Gemeinsamer Zustand der App: Fahrzeugprofil, Telegramm-Mitschnitt und die aktuelle
/// Verbindung (Simulator oder echtes Kabel). Alle Seiten arbeiten mit derselben Instanz.
/// </summary>
public sealed partial class AppState : ObservableObject
{
    public AppState(VehicleProfile? profile = null, SimulatorOptions? simulatorOptions = null, VehicleSpec? vehicle = null, CarModelLibrary? carModels = null)
    {
        Vehicle = vehicle ?? simulatorOptions?.Vehicle ?? VehicleCatalog.Default;
        Profile = profile ?? ProfileLoader.Load(Vehicle);
        SimulatorOptions = (simulatorOptions ?? new SimulatorOptions()) with { Vehicle = Vehicle };
        Knowledge = DtcKnowledgeBase.LoadFor(Vehicle, Profile.Measurements.Select(m => m.Id).ToHashSet(StringComparer.Ordinal));
        Hub = new LiveDataHub(this);
        CarModels = carModels ?? new CarModelLibrary();
    }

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
    public TraceBuffer Trace { get; } = new(20_000);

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

    /// <summary>Daten der laufenden oder letzten Verbindung.</summary>
    public DiagnosticSession? LastSession { get; private set; }

    /// <summary>Für Tests: ersetzt das serielle Kabel.</summary>
    internal Func<string, SerialOptions, IKLineTransport> TransportFactory { get; set; } =
        (port, options) => new SerialKLineTransport(port, options);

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

    public void RequestNavigation<TPage>() => NavigationRequested?.Invoke(typeof(TPage));

    /// <summary>Eine Seite möchte das Fahrzeug wechseln (Auswahl im Simulator oder Prüfstand).</summary>
    public event Action<VehicleSpec>? VehicleChangeRequested;

    public void RequestVehicle(VehicleSpec vehicle) => VehicleChangeRequested?.Invoke(vehicle);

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
        var simulator = SimulatedVehicle.Create(Profile, SimulatorOptions with { InitialScenario = scenario });
        await ConnectAsync(simulator, EchoMode.Auto, cancellationToken);
        Simulator = simulator;
        Mode = ConnectionMode.Simulation;
    }

    public async Task ConnectSerialAsync(string portName, SerialOptions serialOptions, EchoMode echoMode, CancellationToken cancellationToken)
    {
        if (!Vehicle.RealVehicleSupported)
        {
            throw new InvalidOperationException(Vehicle.RealVehicleNote);
        }

        await DisconnectAsync();
        var transport = TransportFactory(portName, serialOptions);
        await ConnectAsync(transport, echoMode, cancellationToken);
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

    private async Task ConnectAsync(IKLineTransport transport, EchoMode echoMode, CancellationToken cancellationToken)
    {
        LastSession = new DiagnosticSession(DateTimeOffset.Now, transport.Name, transport.IsSimulated, echoMode);
        var bus = new DiagnosticBus(
            transport,
            Profile,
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
