using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Core.Vehicles;
using TrackCore.Simulator;

namespace TrackCore.App.ViewModels;

/// <summary>
/// Hardware-Setup des virtuellen Prüfstands (Downpipe, AGR, Drallklappen, Vmax). Gilt gemeinsam für Prüfstand,
/// Performance-Timer und den laufenden Simulator; am echten Fahrzeug und an .bin-Dateien ändert es nichts.
/// </summary>
public sealed partial class HardwareSetupViewModel : ViewModelBase, IDisposable
{
    private readonly AppState _state;

    public HardwareSetupViewModel(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
        _state.PropertyChanged += OnStateChanged;
    }

    private VehicleSpec Vehicle => _state.Vehicle;

    private RaceHardware Current
    {
        get => _state.Hardware;
        set => _state.Hardware = value;
    }

    public bool HasDownpipe => Vehicle.Engine.Turbocharged;

    public string DownpipeText => Vehicle.Engine.HasDpf ? "Downpipe mit Sportkat, ohne Partikelfilter" : "Downpipe mit Sportkat";

    public bool HasEgr => RaceHardware.HasEgr(Vehicle);

    public bool HasSwirlFlaps => RaceHardware.HasSwirlFlaps(Vehicle);

    public bool HasSpeedLimiter => RaceHardware.HasSpeedLimiter(Vehicle);

    public string SpeedLimiterText => $"Vmax-Begrenzung ({Vehicle.Drivetrain.SpeedLimiterKmh:0} km/h) aufgehoben";

    public bool Downpipe
    {
        get => Current.Downpipe;
        set => Current = Current with { Downpipe = value };
    }

    public bool EgrClosed
    {
        get => Current.EgrClosed;
        set => Current = Current with { EgrClosed = value };
    }

    public bool SwirlFlapsRemoved
    {
        get => Current.SwirlFlapsRemoved;
        set => Current = Current with { SwirlFlapsRemoved = value };
    }

    public bool SpeedLimiterRemoved
    {
        get => Current.SpeedLimiterRemoved;
        set => Current = Current with { SpeedLimiterRemoved = value };
    }

    public bool IsModified => !Current.IsStock;

    /// <summary>Kurzform für Ergebnisse, z. B. „Downpipe, AGR zu“ (leer = Serie).</summary>
    public string Summary => Describe(Current);

    public static string Describe(RaceHardware hardware)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        string?[] parts =
        [
            hardware.Downpipe ? "Downpipe" : null,
            hardware.EgrClosed ? "AGR verschlossen" : null,
            hardware.SwirlFlapsRemoved ? "ohne Drallklappen" : null,
            hardware.SpeedLimiterRemoved ? "Vmax offen" : null,
        ];
        return string.Join(", ", parts.Where(p => p is not null));
    }

    [RelayCommand(CanExecute = nameof(IsModified))]
    private void Reset() => Current = RaceHardware.Stock;

    public void Dispose() => _state.PropertyChanged -= OnStateChanged;

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.Hardware))
        {
            return;
        }

        OnPropertyChanged(nameof(Downpipe));
        OnPropertyChanged(nameof(EgrClosed));
        OnPropertyChanged(nameof(SwirlFlapsRemoved));
        OnPropertyChanged(nameof(SpeedLimiterRemoved));
        OnPropertyChanged(nameof(IsModified));
        OnPropertyChanged(nameof(Summary));
        ResetCommand.NotifyCanExecuteChanged();
    }
}
