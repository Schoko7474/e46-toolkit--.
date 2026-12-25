using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;

namespace TrackCore.App.ViewModels;

/// <summary>
/// Gemeinsames der Werkstatt-Seiten, die Befehle ans Fahrzeug senden: immer nur ein Vorgang, Abbruch (auch beim Trennen
/// der Verbindung), Meldung und Rückfrage vor allem, was etwas verändert.
/// </summary>
public abstract partial class WorkshopPageViewModel : PageViewModel
{
    private CancellationTokenSource? _cancel;
    private Task _running = Task.CompletedTask;
    private Func<CancellationToken, Task>? _pendingAction;

    protected WorkshopPageViewModel(AppState state, string title, string iconKey)
        : base(title, iconKey)
    {
        State = state;
        State.Disconnecting += OnDisconnectingAsync;
    }

    protected AppState State { get; }

    public bool IsLiveVehicle => State.IsLiveVehicle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; private set; }

    public bool IsIdle => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial bool MessageIsError { get; private set; }

    public bool HasMessage => !string.IsNullOrEmpty(Message);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingConfirmation))]
    public partial string? ConfirmText { get; private set; }

    public bool HasPendingConfirmation => ConfirmText is not null;

    [RelayCommand]
    public Task ConfirmAsync()
    {
        var action = _pendingAction;
        ClearConfirmation();
        return action is null ? Task.CompletedTask : RunAsync(action);
    }

    [RelayCommand]
    public void CancelConfirm()
    {
        ClearConfirmation();
        SetMessage("Abgebrochen, es wurde nichts gesendet.", false);
    }

    /// <summary>Laufenden Vorgang abbrechen.</summary>
    [RelayCommand]
    public void Stop() => _cancel?.Cancel();

    public override void Shutdown()
    {
        Stop();
        State.Disconnecting -= OnDisconnectingAsync;
    }

    protected void SetMessage(string? text, bool error)
    {
        Message = text;
        MessageIsError = error;
    }

    /// <summary>Rückfrage zeigen. Am echten Fahrzeug nur, wenn der Nur-Lesen-Schutz aus ist.</summary>
    protected void Ask(string text, Func<CancellationToken, Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        if (IsBlockedBySafeRead())
        {
            return;
        }

        _pendingAction = action;
        ConfirmText = text;
        SetMessage(null, false);
    }

    protected bool IsBlockedBySafeRead()
    {
        if (State is not { IsLiveVehicle: true, SafeRead: true })
        {
            return false;
        }

        ClearConfirmation();
        SetMessage("Der Nur-Lesen-Schutz ist an. Zuerst unter „Verbindung“ ausschalten.", true);
        return true;
    }

    /// <summary>Führt einen Vorgang aus. Läuft schon einer, passiert nichts.</summary>
    protected async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearConfirmation(); // Eine offene Rückfrage nennt den Stand vor diesem Vorgang.
        SetMessage(null, false);
        var done = new TaskCompletionSource();
        _running = done.Task;
        using var cancel = _cancel = new CancellationTokenSource();
        try
        {
            await action(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            SetMessage("Abgebrochen.", false);
        }
        catch (Exception ex) when (ex is DiagnosticException or InvalidOperationException or ArgumentException or KeyNotFoundException or TimeoutException or IOException or UnauthorizedAccessException)
        {
            SetMessage(ex.Message, true);
        }
        finally
        {
            _cancel = null;
            IsBusy = false;
            done.SetResult();
        }
    }

    /// <summary>Bus der Verbindung. Ist nichts verbunden, startet der Simulator.</summary>
    protected async Task<DiagnosticBus> BusAsync()
    {
        if (!State.IsConnected && State.Job is { IsSimulated: false, LastScan: not null })
        {
            // Der Simulator würde den Auftrag des echten Fahrzeugs ersetzen und dessen Fehler gegen simulierte tauschen.
            throw new InvalidOperationException("Die Verbindung zum Fahrzeug ist getrennt. Unter „Verbindung“ neu verbinden oder dort den Simulator starten.");
        }

        if (!State.IsConnected && !await State.EnsureSimulatorAsync())
        {
            throw new InvalidOperationException("Nicht verbunden. Unter „Verbindung“ Simulator oder Kabel wählen.");
        }

        return State.Bus ?? throw new InvalidOperationException("Nicht verbunden.");
    }

    private void ClearConfirmation()
    {
        _pendingAction = null;
        ConfirmText = null;
    }

    /// <summary>Vor dem Trennen abwarten, bis der Vorgang beendet und ein Stellglied zurückgegeben ist.</summary>
    private async Task OnDisconnectingAsync()
    {
        ClearConfirmation();
        Stop();
        await _running;
    }
}
