using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Core;
using TrackCore.Core.Profiles;
using TrackCore.Diagnostics;
using TrackCore.Protocols;
using TrackCore.Protocols.Link;
using TrackCore.Simulator;
using TrackCore.Transport;

namespace TrackCore.App.ViewModels;

public sealed record EchoOption(EchoMode Mode, string Label);

public sealed record ScenarioOption(EngineScenario Scenario, string Label, string Description);

/// <summary>Ergebnis der Identifikation eines Steuergeräts für die Anzeige.</summary>
public sealed class EcuResultViewModel(EcuScanResult result)
{
    public string Id => result.Ecu.Id;

    public string Name => result.Ecu.Name;

    public string Description => result.Ecu.Description;

    public string AddressText => $"{Hex.Byte(result.Ecu.Address)} · {(result.Ecu.Protocol == EcuProtocol.Ds2 ? "DS2" : "KWP2000")}";

    public bool Reachable => result.Reachable;

    public bool NotReachable => !result.Reachable;

    public string StatusText => result.Reachable ? $"Antwort in {result.Elapsed.TotalMilliseconds:0} ms" : "keine Antwort";

    public string? Error => result.Error;

    public IReadOnlyList<IdentValue> Ident => result.Ident;

    public string RawHex => result.RawIdentHex;

    public bool Unverified => !result.Ecu.Verified;

    /// <summary>Karte aufgeklappt. Steht hier, weil Karten in Listen beim Seitenwechsel neu entstehen.</summary>
    public bool IsExpanded { get; set; } = true;
}

public sealed partial class ConnectionViewModel : PageViewModel
{
    private readonly AppState _state;

    public ConnectionViewModel(AppState state)
        : base("Verbindung", "Icon.Plug")
    {
        _state = state;
        _state.PropertyChanged += OnStateChanged;
        Scenarios = [.. AllScenarios.Where(s => s.Scenario != EngineScenario.DynoPull || state.Vehicle.TuningUnlocked)];
        SelectedScenario = Scenarios[1];
        InitializeHardware();
        LoadCableSettings();
        RefreshPorts();
        UpdateSetup();
    }

    public IReadOnlyList<EchoOption> EchoOptions { get; } =
    [
        new(EchoMode.Auto, "Automatisch erkennen"),
        new(EchoMode.Expect, "Kabel liefert Echo"),
        new(EchoMode.None, "Kabel ohne Echo"),
    ];

    public IReadOnlyList<ScenarioOption> Scenarios { get; }

    private static readonly ScenarioOption[] AllScenarios =
    [
        new(EngineScenario.IgnitionOn, "Zündung an, Motor aus", "Wie vor dem Flashen: Drehzahl 0, Batteriespannung ohne Lichtmaschine."),
        new(EngineScenario.Idle, "Leerlauf", "Motor im Leerlauf, Kaltstart bei 15 °C."),
        new(EngineScenario.FreeRev, "Gasstöße im Stand", "Wiederkehrende Gasstöße ohne Last."),
        new(EngineScenario.DynoPull, "Prüfstand: Volllastzug", "1300 → 4400 1/min unter Volllast, danach Schubabschaltung."),
        new(EngineScenario.Manual, "Fahrpedal von Hand", "Fahrpedal mit dem Schieberegler steuern (ohne Last)."),
    ];

    public ObservableCollection<SerialPortInfo> Ports { get; } = [];

    public ObservableCollection<EcuResultViewModel> Results { get; } = [];

    public string Disclaimer => _state.Profile.Disclaimer;

    public string ProfileName => _state.Profile.Name;

    public string SimulatorTitle => $"Simulator (virtueller {_state.Vehicle.ShortName})";

    public string SimulatorDescription =>
        $"{string.Join(", ", _state.Profile.Ecus.Select(e => e.Label))} werden auf Byte-Ebene nachgebildet – mit Motordaten und Kennlinien des {_state.Vehicle.Engine.Code}.";

    public bool IsConnected => _state.IsConnected;

    public bool IsDisconnected => !_state.IsConnected;

    public bool IsSimulationActive => _state.IsSimulation;

    public bool ShowSerialSettings => !UseSimulator;

    public bool IsManualScenario => SelectedScenario.Scenario == EngineScenario.Manual;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSerialSettings), nameof(ShowAssistant), nameof(ShowAdapterMismatch))]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    public partial bool UseSimulator { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAdapterMismatch))]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    public partial SerialPortInfo? SelectedPort { get; set; }

    [ObservableProperty]
    public partial EchoOption SelectedEcho { get; set; }

    [ObservableProperty]
    public partial bool Dtr { get; set; }

    [ObservableProperty]
    public partial bool Rts { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsManualScenario))]
    public partial ScenarioOption SelectedScenario { get; set; }

    [ObservableProperty]
    public partial double ManualPedal { get; set; }

    [ObservableProperty]
    public partial int DropPercent { get; set; }

    [ObservableProperty]
    public partial int CorruptPercent { get; set; }

    [ObservableProperty]
    public partial int ExtraLatencyMs { get; set; }

    [ObservableProperty]
    public partial int PendingCount { get; set; }

    [ObservableProperty]
    public partial bool CableDisconnected { get; set; }

    [ObservableProperty]
    public partial bool EchoEnabled { get; set; } = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand), nameof(ScanCommand), nameof(DisconnectCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [RelayCommand]
    public void RefreshPorts()
    {
        var found = PortSource();
        if (!found.SequenceEqual(Ports))
        {
            var selected = SelectedPort?.PortName ?? _state.Cable.PortName;
            var known = Ports.Select(p => p.PortName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Ports.Clear();
            foreach (var port in found)
            {
                Ports.Add(port);
            }

            // Ein frisch eingestecktes FTDI-Kabel hat Vorrang vor einem gewählten Anschluss ohne FTDI-Chip.
            var kept = Ports.FirstOrDefault(p => p.PortName == selected);
            var plugged = Ports.FirstOrDefault(p => p.IsFtdi && !known.Contains(p.PortName));
            SelectedPort = kept is { IsFtdi: true } ? kept : plugged ?? kept ?? Ports.FirstOrDefault();
        }

        UpdateSetup();
    }

    [RelayCommand(CanExecute = nameof(CanConnect))]
    public async Task ConnectAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        Results.Clear();
        try
        {
            if (UseSimulator && _state.Detection is not null)
            {
                // Zurück vom echten Fahrzeug: Seiten mit dem Simulator-Profil neu aufbauen.
                await _state.RequestWorkspaceAsync(new WorkspaceRequest(_state.Vehicle, Scenario: SelectedScenario.Scenario));
            }
            else if (UseSimulator)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                await _state.ConnectSimulatorAsync(SelectedScenario.Scenario, cts.Token);
                ApplySimulatorSettings();
                StatusMessage = $"Simulator verbunden – virtueller {_state.Vehicle.ShortName}. Jetzt „Steuergeräte suchen“.";
            }
            else
            {
                await DetectAsync();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            StatusMessage = null;
            ErrorMessage = $"Verbindung fehlgeschlagen: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanUseConnection))]
    public async Task DisconnectAsync()
    {
        IsBusy = true;
        try
        {
            await _state.DisconnectAsync();
            StatusMessage = "Getrennt.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanUseConnection))]
    public async Task ScanAsync()
    {
        var bus = _state.Bus;
        if (bus is null)
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        Results.Clear();
        StatusMessage = "Suche Steuergeräte …";
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            // Progress<T> stellt die Ergebnisse einzeln auf dem UI-Thread zu.
            var progress = new Progress<EcuScanResult>(r => Results.Add(new EcuResultViewModel(r)));
            var results = await Task.Run(() => EcuScanner.ScanAsync(bus, progress, cts.Token), cts.Token);
            var found = results.Count(r => r.Reachable);
            StatusMessage = $"{found} von {results.Count} Steuergeräten antworten.";
            ConfirmFromScan(found, results.Count);
            if (found == 0 && _state.IsLiveVehicle)
            {
                ErrorMessage = $"Keine Antwort. Prüfen: Zündung an (Klemme 15)? Kabel-Schalter auf {_state.Vehicle.Connection.SwitchPosition}? " +
                               "Richtiger COM-Port? Danach Echo-Einstellung und DTR/RTS umschalten. Der Raw-Trace zeigt, ob überhaupt Bytes ankommen.";
            }
        }
        catch (Exception ex) when (ex is DiagnosticException or OperationCanceledException or InvalidOperationException)
        {
            ErrorMessage = $"Suche fehlgeschlagen: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnUseSimulatorChanged(bool value)
    {
        UpdatePortTimer();
        UpdateSetup();
    }

    partial void OnSelectedPortChanged(SerialPortInfo? value) => UpdateSetup();

    partial void OnSelectedScenarioChanged(ScenarioOption value)
    {
        if (_state.Simulator is { } sim)
        {
            sim.Engine.Scenario = value.Scenario;
        }
    }

    partial void OnManualPedalChanged(double value)
    {
        if (_state.Simulator is { } sim)
        {
            sim.Engine.ManualPedal = value;
        }
    }

    partial void OnDropPercentChanged(int value) => ApplySimulatorSettings();

    partial void OnCorruptPercentChanged(int value) => ApplySimulatorSettings();

    partial void OnExtraLatencyMsChanged(int value) => ApplySimulatorSettings();

    partial void OnPendingCountChanged(int value) => ApplySimulatorSettings();

    partial void OnCableDisconnectedChanged(bool value) => ApplySimulatorSettings();

    partial void OnEchoEnabledChanged(bool value) => ApplySimulatorSettings();

    private bool CanConnect() => !IsBusy && (UseSimulator || SelectedPort is not null || SelectedAdapter?.Kind is AdapterKind.Auto or AdapterKind.Enet);

    private bool CanUseConnection() => !IsBusy && _state.IsConnected;

    private void ApplySimulatorSettings()
    {
        if (_state.Simulator is not { } sim)
        {
            return;
        }

        sim.Faults.DropResponsePercent = DropPercent;
        sim.Faults.CorruptResponsePercent = CorruptPercent;
        sim.Faults.ExtraLatencyMs = ExtraLatencyMs;
        sim.Faults.ResponsePendingCount = PendingCount;
        sim.Faults.CableDisconnected = CableDisconnected;
        sim.Faults.EchoEnabled = EchoEnabled;
        sim.Engine.Scenario = SelectedScenario.Scenario;
        sim.Engine.ManualPedal = ManualPedal;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.SafeRead))
        {
            OnSafeReadStateChanged();
            return;
        }

        if (e.PropertyName != nameof(AppState.Mode))
        {
            return;
        }

        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(IsDisconnected));
        OnPropertyChanged(nameof(IsSimulationActive));
        OnPropertyChanged(nameof(ShowAdapterMismatch));
        ConnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
        ScanCommand.NotifyCanExecuteChanged();
        SaveTraceCommand.NotifyCanExecuteChanged();
        UpdatePortTimer();
        UpdateSetup();
    }
}
