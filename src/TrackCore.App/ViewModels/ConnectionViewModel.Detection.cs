using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Core;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics.Detection;
using TrackCore.Protocols;
using TrackCore.Transport;

namespace TrackCore.App.ViewModels;

public sealed record AdapterOption(AdapterKind Kind, string Label);

/// <summary>Verbindungsseite, Teil „Erkennung“: ein Klick auf „Verbinden“ findet Leitung, FIN und Fahrzeug.</summary>
public sealed partial class ConnectionViewModel
{
    private static readonly TimeSpan DetectionTimeout = TimeSpan.FromSeconds(90);

    private CancellationTokenSource? _detection;

    public IReadOnlyList<AdapterOption> Adapters { get; } =
    [
        new(AdapterKind.Auto, "Automatisch erkennen"),
        new(AdapterKind.KdcanCable, "K+DCAN-Kabel (FTDI)"),
        new(AdapterKind.CanAdapter, "CAN-Adapter (SLCAN)"),
        new(AdapterKind.Enet, "ENET-Kabel (Netzwerk)"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesPort), nameof(UsesKLine))]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    public partial AdapterOption SelectedAdapter { get; set; }

    /// <summary>COM-Port nötig (alles außer ENET).</summary>
    public bool UsesPort => SelectedAdapter?.Kind != AdapterKind.Enet;

    /// <summary>Echo, DTR und RTS gelten nur für das K+DCAN-Kabel.</summary>
    public bool UsesKLine => SelectedAdapter?.Kind is AdapterKind.Auto or AdapterKind.KdcanCable;

    /// <summary>Passender Adapter für das eingestellte Fahrzeug.</summary>
    public string AdapterHint => ConnectionRoutes.AdapterFor(_state.Vehicle);

    /// <summary>Der gewählte Anschluss kann das eingestellte Fahrzeug nicht erreichen.</summary>
    public bool ShowAdapterMismatch => !UseSimulator && !_state.IsConnected &&
        ((SelectedPort is { IsFtdi: true } && SelectedAdapter.Kind != AdapterKind.CanAdapter && ConnectionRoutes.NeedsCanAdapter(_state.Vehicle)) ||
         (SelectedAdapter.Kind is AdapterKind.KdcanCable or AdapterKind.CanAdapter && ConnectionRoutes.NeedsEnet(_state.Vehicle)));

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelDetectionCommand))]
    public partial bool IsDetecting { get; set; }

    // ---- Ergebnis ----

    private DetectionResult? Detected => _state.Detection;

    public bool HasDetection => Detected is not null;

    public string DetectionTitle => _state.Vehicle.Name;

    public string DetectionConfidence => Detected?.Match.Confidence switch
    {
        _ when IsConfirmed => "Bestätigt",
        Diagnostics.Detection.DetectionConfidence.Certain => "Erkannt",
        Diagnostics.Detection.DetectionConfidence.Likely => "Wahrscheinlich",
        _ => "Bitte prüfen",
    };

    public bool DetectionCertain => IsConfirmed || Detected?.Match.Confidence == Diagnostics.Detection.DetectionConfidence.Certain;

    public bool DetectionOpen => HasDetection && !DetectionCertain;

    public string DetectionVin => Detected?.Vin ?? "nicht lesbar";

    public string DetectionLink => Detected is { } d ? $"{VehicleGenerations.Describe(d.Route.Link)} über {d.Route.Adapter}" : string.Empty;

    public IReadOnlyList<string> DetectionEvidence => Detected?.Match.Evidence ?? [];

    public IReadOnlyList<string> DetectionEcus =>
        Detected is { } d ? [.. d.Ecus.Select(e => $"{e.ShortName} ({Hex.Byte(e.Address)}): {(e.Ident.Length > 0 ? e.Ident : "antwortet")}")] : [];

    /// <summary>Das Fahrzeug ist für diese Fahrgestellnummer gemerkt.</summary>
    private bool IsConfirmed =>
        Detected?.Vin is { } vin && _state.KnownVehicles.Find(vin) is { } known && known.Id == _state.Vehicle.Id && known.Year == _state.Vehicle.Year;

    public bool CanConfirmVehicle => DetectionOpen && Detected?.Vin is not null;

    /// <summary>„Ja, stimmt“: Fahrzeug für diese Fahrgestellnummer merken.</summary>
    [RelayCommand]
    private void ConfirmVehicle()
    {
        if (Detected?.Vin is not { } vin)
        {
            return;
        }

        try
        {
            _state.KnownVehicles.Remember(vin, _state.Vehicle);
            StatusMessage = $"{_state.Vehicle.ShortName} ist für diese Fahrgestellnummer gemerkt.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorMessage = $"Merken fehlgeschlagen: {ex.Message}";
        }

        RaiseDetection();
    }

    [RelayCommand(CanExecute = nameof(IsDetecting))]
    private void CancelDetection() => _detection?.Cancel();

    private async Task DetectAsync()
    {
        SaveCableSettings();
        using var cts = new CancellationTokenSource(DetectionTimeout);
        _detection = cts;
        IsDetecting = true;
        StatusMessage = "Fahrzeug wird gesucht …";
        try
        {
            var progress = new Progress<string>(text =>
            {
                if (IsDetecting)
                {
                    StatusMessage = text;
                }
            });
            var result = await _state.DetectVehicleAsync(UsesPort ? SelectedPort : null, progress, cts.Token);
            SaveTraceCommand.NotifyCanExecuteChanged();
            if (result is null)
            {
                StatusMessage = null;
                ErrorMessage = NothingFoundText();
                return;
            }

            // Baut alle Seiten für das erkannte Fahrzeug neu auf und verbindet; ab hier zeigt die neue Seite den Stand.
            IsDetecting = false;
            await _state.RequestWorkspaceAsync(new WorkspaceRequest(result.Match.Vehicle, result));
        }
        catch (OperationCanceledException)
        {
            StatusMessage = null;
            ErrorMessage = "Erkennung abgebrochen.";
        }
        finally
        {
            IsDetecting = false;
            _detection = null;
        }
    }

    /// <summary>Verbindet mit dem erkannten Fahrzeug (vom Hauptfenster nach dem Neuaufbau aufgerufen).</summary>
    internal async Task ConnectDetectedAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await _state.ConnectDetectedAsync(cts.Token);
            StatusMessage = $"Verbunden: {_state.Vehicle.Name} über {DetectionLink}. {SafeReadTitle}.";
            _vehicleStep.IsConfirmed = true;
            _switchStep.IsConfirmed = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException or DiagnosticException)
        {
            StatusMessage = null;
            ErrorMessage = $"Verbindung fehlgeschlagen: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            RaiseDetection();
        }
    }

    private string NothingFoundText()
    {
        var hints = new List<string> { "Zündung an, Motor aus?" };
        if (UsesKLine && SelectedPort is { IsFtdi: true } port)
        {
            hints.Add($"Schalter am Kabel: {_state.Vehicle.ShortName} braucht {_state.Vehicle.Connection.SwitchPosition}. Beide Stellungen probieren.");
            if (port.LatencyTooHigh)
            {
                hints.Add($"Latenz-Timer steht auf {port.LatencyTimerMs} ms, nötig ist {HardwareAssistant.RecommendedLatencyMs} ms.");
            }

            hints.Add("Bringt das nichts, DTR oder RTS setzen.");
        }

        hints.Add(AdapterHint);
        hints.Add("„Raw-Trace speichern“ zeigt, ob überhaupt Bytes ankommen.");
        return $"Kein Steuergerät antwortet.\n• {string.Join("\n• ", hints)}";
    }

    private void SaveCableSettings() => _state.Cable = new CableSettings
    {
        Adapter = SelectedAdapter.Kind,
        PortName = SelectedPort?.PortName,
        Echo = SelectedEcho.Mode,
        Serial = new SerialOptions { Dtr = Dtr, Rts = Rts },
    };

    /// <summary>Kabeleinstellungen aus der vorigen Seite übernehmen.</summary>
    private void LoadCableSettings()
    {
        var cable = _state.Cable;
        SelectedAdapter = Adapters.First(a => a.Kind == cable.Adapter);
        SelectedEcho = EchoOptions.First(e => e.Mode == cable.Echo);
        Dtr = cable.Serial.Dtr;
        Rts = cable.Serial.Rts;
        UseSimulator = _state.Detection is null;
    }

    partial void OnSelectedAdapterChanged(AdapterOption value) => UpdateSetup();

    private void RaiseDetection()
    {
        OnPropertyChanged(nameof(HasDetection));
        OnPropertyChanged(nameof(DetectionTitle));
        OnPropertyChanged(nameof(DetectionConfidence));
        OnPropertyChanged(nameof(DetectionCertain));
        OnPropertyChanged(nameof(DetectionOpen));
        OnPropertyChanged(nameof(CanConfirmVehicle));
    }
}
