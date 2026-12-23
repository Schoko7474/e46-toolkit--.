using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Transport;

namespace TrackCore.App.ViewModels;

/// <summary>Ein Schritt des Hardware-Assistenten.</summary>
public sealed partial class SetupStepViewModel(int number, string title, string? confirmText = null) : ViewModelBase
{
    public int Number { get; } = number;

    public string Title { get; } = title;

    /// <summary>Beschriftung des Häkchens, wenn der Benutzer den Schritt selbst bestätigen muss.</summary>
    public string? ConfirmText { get; } = confirmText;

    public bool NeedsConfirmation => ConfirmText is not null && (!ConfirmOnlyWithSwitch || IsSwitchStep);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOk), nameof(IsWarning), nameof(StateText))]
    public partial SetupState State { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstructions))]
    public partial IReadOnlyList<string> Instructions { get; set; } = [];

    [ObservableProperty]
    public partial bool IsConfirmed { get; set; }

    /// <summary>Schritt mit der Zeichnung des Kippschalters.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsConfirmation))]
    public partial bool IsSwitchStep { get; set; }

    /// <summary>Schritt 3 braucht nur beim K+DCAN-Kabel ein Häkchen.</summary>
    public bool ConfirmOnlyWithSwitch { get; init; }

    /// <summary>Richtige Stellung: true = K-Line (Pin 7+8 gebrückt), false = D-CAN.</summary>
    public bool SwitchToKLine { get; init; }

    /// <summary>Knopf „Geräte-Manager öffnen“ zeigen.</summary>
    [ObservableProperty]
    public partial bool ShowDeviceManager { get; set; }

    public bool IsOk => State == SetupState.Ok;

    public bool IsWarning => State == SetupState.Warning;

    public bool ShowInstructions => Instructions.Count > 0;

    public string StateText => State switch
    {
        SetupState.Ok => "Erledigt",
        SetupState.Warning => "Bitte ändern",
        _ => "Offen",
    };

    internal void Apply(SetupCheck check)
    {
        State = check.State;
        Status = check.Status;
        // Nur bei Änderung neu setzen, sonst baut die Liste ihre Zeilen alle zwei Sekunden neu.
        if (!Instructions.SequenceEqual(check.Instructions, StringComparer.Ordinal))
        {
            Instructions = check.Instructions;
        }
    }
}

/// <summary>Verbindungsseite, Teil „Hardware“: Assistent, Nur-Lesen-Schutz und Raw-Trace.</summary>
public sealed partial class ConnectionViewModel
{
    private static readonly TimeSpan PortPollInterval = TimeSpan.FromSeconds(2);

    private SetupStepViewModel _cableStep = null!;
    private SetupStepViewModel _latencyStep = null!;
    private SetupStepViewModel _switchStep = null!;
    private SetupStepViewModel _vehicleStep = null!;
    private SetupStepViewModel _safeReadStep = null!;
    private DispatcherTimer? _portTimer;
    private bool _switchFlipped;

    /// <summary>Für Tests: ersetzt die Suche nach COM-Ports.</summary>
    internal Func<IReadOnlyList<SerialPortInfo>> PortSource { get; set; } = PortDiscovery.List;

    public IReadOnlyList<SetupStepViewModel> SetupSteps { get; private set; } = [];

    public bool ShowAssistant => !UseSimulator;

    public string AssistantTitle => $"Kabel einrichten für {_state.Vehicle.ShortName}";

    /// <summary>Stand in einem Satz, z. B. „3 von 5 Schritten erledigt“.</summary>
    [ObservableProperty]
    public partial string SetupSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool SetupComplete { get; set; }

    public string CableDescription => "Findet Leitung, Fahrgestellnummer und Fahrzeug selbst. Es wird nur gelesen.";

    public string IdentDescription =>
        $"Protokolle am Fahrzeug: {_state.Vehicle.Connection.Protocols}. Bei der Suche werden nur Lesebefehle gesendet.";

    // ---- Nur-Lesen-Schutz ----

    /// <summary>Schalterstellung. Ausschalten fragt erst nach, der Schalter springt bis dahin zurück.</summary>
    public bool SafeReadSwitch
    {
        get => _state.SafeRead && !_switchFlipped;
        set
        {
            if (value)
            {
                ConfirmSafeReadOff = false;
                _state.SafeRead = true;
            }
            else if (_state.SafeRead)
            {
                // Die Bindung stellt den Schalter nur zurück, wenn sie einen Wechsel aus -> an sieht.
                ConfirmSafeReadOff = true;
                _switchFlipped = true;
                OnPropertyChanged();
                Dispatcher.UIThread.Post(() =>
                {
                    _switchFlipped = false;
                    OnPropertyChanged(nameof(SafeReadSwitch));
                });
            }
        }
    }

    public bool SafeReadOn => _state.SafeRead;

    public bool SafeReadOff => !_state.SafeRead;

    public string SafeReadTitle => _state.SafeRead ? "Nur-Lesen-Schutz ist an" : "Nur-Lesen-Schutz ist aus";

    public string SafeReadText => _state.SafeRead
        ? "Am echten Fahrzeug gehen nur diese Befehle auf die Leitung: Steuergeräte identifizieren (Bosch-Nummer, Fahrgestellnummer), Live-Daten und Fehlerspeicher lesen. Löschen, Codieren, Schreiben und Flashen sind gesperrt."
        : "Am echten Fahrzeug ist jetzt auch das Löschen des Fehlerspeichers möglich, jeweils nach Bestätigung. Codieren, Schreiben und Flashen bleiben gesperrt.";

    /// <summary>Rückfrage vor dem Ausschalten ist offen.</summary>
    [ObservableProperty]
    public partial bool ConfirmSafeReadOff { get; set; }

    [RelayCommand]
    private void TurnSafeReadOff()
    {
        ConfirmSafeReadOff = false;
        _state.SafeRead = false;
    }

    [RelayCommand]
    private void KeepSafeRead() => ConfirmSafeReadOff = false;

    // ---- Raw-Trace ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTraceMessage))]
    public partial string? TraceMessage { get; set; }

    public bool HasTraceMessage => TraceMessage is not null;

    public bool CanOpenFolders => SystemTools.IsAvailable;

    public string TraceFolder => AppFolders.Get(AppFolders.Traces);

    private bool CanSaveTrace() => _state.LastSession is not null;

    /// <summary>Alle Telegramme der laufenden oder letzten Verbindung speichern.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveTrace))]
    private async Task SaveTraceAsync()
    {
        try
        {
            TraceMessage = $"Gespeichert: {await TraceExport.SaveSessionAsync(_state, _state.LastSession is { IsSimulated: false } ? SelectedPort : null)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TraceMessage = $"Speichern fehlgeschlagen: {ex.Message}";
        }
    }

    [RelayCommand]
    private void OpenTraceFolder() => SystemTools.OpenFolder(TraceFolder);

    [RelayCommand]
    private void OpenDeviceManager() => SystemTools.OpenDeviceManager();

    // ---- Ablauf ----

    protected override void OnActivated() => UpdatePortTimer();

    protected override void OnDeactivated() => UpdatePortTimer();

    public override void Shutdown()
    {
        _portTimer?.Stop();
        _detection?.Cancel();
        _state.PropertyChanged -= OnStateChanged;
    }

    private void InitializeHardware()
    {
        _cableStep = new SetupStepViewModel(1, "Adapter erkennen");
        _latencyStep = new SetupStepViewModel(2, "Latenz-Timer auf 1 ms");
        _switchStep = new SetupStepViewModel(3, "Schalter am Kabel stellen", "Schalter steht richtig")
        {
            ConfirmOnlyWithSwitch = true,
            IsSwitchStep = true,
            SwitchToKLine = _state.Vehicle.Connection.BridgePins7And8,
        };
        _vehicleStep = new SetupStepViewModel(4, "Am Fahrzeug anschließen", "Kabel steckt, Zündung ist an, Motor ist aus");
        _safeReadStep = new SetupStepViewModel(5, "Nur-Lesen-Schutz");
        SetupSteps = [_cableStep, _latencyStep, _switchStep, _vehicleStep, _safeReadStep];
        foreach (var step in new[] { _switchStep, _vehicleStep })
        {
            step.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SetupStepViewModel.IsConfirmed))
                {
                    UpdateSetup();
                }
            };
        }
    }

    private void UpdateSetup()
    {
        if (SetupSteps.Count == 0)
        {
            return;
        }

        var adapter = HardwareAssistant.AdapterInUse(SelectedAdapter?.Kind ?? AdapterKind.Auto, _state.Vehicle, SelectedPort);
        _cableStep.Apply(HardwareAssistant.CheckAdapter(adapter, SelectedAdapter?.Kind == adapter, [.. Ports], SelectedPort, _state.IsLiveVehicle));
        _latencyStep.Apply(adapter == AdapterKind.KdcanCable ? HardwareAssistant.CheckLatency(SelectedPort) : HardwareAssistant.NotNeeded(adapter));
        _latencyStep.ShowDeviceManager = _latencyStep.IsWarning && SystemTools.IsAvailable;
        _switchStep.Apply(adapter == AdapterKind.KdcanCable ? HardwareAssistant.CheckSwitch(_state.Vehicle, _switchStep.IsConfirmed) : HardwareAssistant.NotNeeded(adapter));
        _switchStep.IsSwitchStep = adapter == AdapterKind.KdcanCable;
        _vehicleStep.Apply(HardwareAssistant.CheckVehicle(_state.Vehicle, _vehicleStep.IsConfirmed));
        _safeReadStep.Apply(HardwareAssistant.CheckSafeRead(_state.SafeRead));
        var done = SetupSteps.Count(s => s.IsOk);
        SetupComplete = done == SetupSteps.Count;
        SetupSummary = !SetupComplete
            ? string.Create(CultureInfo.InvariantCulture, $"{done} von {SetupSteps.Count} Schritten erledigt")
            : _state.IsLiveVehicle
                ? "Verbunden, alles richtig eingestellt."
                : "Alles bereit. Jetzt links „Verbinden“.";
    }

    /// <summary>Antworten vom echten Fahrzeug belegen Zündung und Schalterstellung, dann muss niemand mehr Häkchen setzen.</summary>
    private void ConfirmFromScan(int found, int total)
    {
        if (!_state.IsLiveVehicle || found == 0)
        {
            return;
        }

        _vehicleStep.IsConfirmed = true;
        if (found == total)
        {
            _switchStep.IsConfirmed = true;
        }
    }

    private void OnSafeReadStateChanged()
    {
        OnPropertyChanged(nameof(SafeReadSwitch));
        OnPropertyChanged(nameof(SafeReadOn));
        OnPropertyChanged(nameof(SafeReadOff));
        OnPropertyChanged(nameof(SafeReadTitle));
        OnPropertyChanged(nameof(SafeReadText));
        UpdateSetup();
    }

    /// <summary>Solange die Seite offen und kein Kabel verbunden ist, alle zwei Sekunden nach Kabeln sehen.</summary>
    private void UpdatePortTimer()
    {
        if (IsActive && !UseSimulator && !_state.IsConnected)
        {
            _portTimer ??= new DispatcherTimer(PortPollInterval, DispatcherPriority.Background, (_, _) => RefreshPorts());
            _portTimer.Start();
        }
        else
        {
            _portTimer?.Stop();
        }
    }
}
