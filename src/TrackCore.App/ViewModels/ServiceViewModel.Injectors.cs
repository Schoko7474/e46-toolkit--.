using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Controls;
using TrackCore.Diagnostics;

namespace TrackCore.App.ViewModels;

/// <summary>Service-Seite, Teil „Injektoren und Laufruhe“: Zylinderabgleich live mit Bewertung.</summary>
public sealed partial class ServiceViewModel
{
    /// <summary>Verschleiß, den der Knopf im Simulator einbaut (deutlich über dem Richtwert).</summary>
    private double SimulatedWear => Vehicle.Engine.IsPetrol ? 21 : 5.6;

    public InjectorBalanceLimits InjectorLimits { get; private set; } = null!;

    public string InjectorNote => Vehicle.Engine switch
    {
        { IsPetrol: true } => "Gemischkorrektur und Laufruhe je Zylinder im Leerlauf. Große Korrekturen weisen auf einen verschlissenen Injektor hin, Laufunruhe allein eher auf Zündung oder Kompression.",
        { IsUnitInjector: true } => "Der Leerlaufregler gleicht schwache Zylinder mit Mehrmenge aus (MWB 013), dazu Laufruhe und Schaltzeitabweichung der PD-Elemente (MWB 023).",
        _ => "Der Leerlaufregler gleicht schwache Zylinder mit Mehrmenge aus. Je größer die Korrektur, desto weiter weicht der Injektor von den anderen ab.",
    };

    public string CorrectionTitle => Vehicle.Engine.IsPetrol ? "Gemischkorrektur [%]" : "Mengenkorrektur [mg/Hub]";

    public string CorrectionFormat => Vehicle.Engine.IsPetrol ? "+0;-0;0" : "+0.0;-0.0;0.0";

    public double CorrectionRange => Vehicle.Engine.IsPetrol ? 25 : 5;

    public bool HasSwitchTime => Vehicle.Engine.IsUnitInjector;

    /// <summary>Legende mit den Richtwerten.</summary>
    public string InjectorLegend => string.Create(
        German,
        $"Richtwerte im warmen Leerlauf: bis ±{InjectorLimits.Observe:0.#} {InjectorLimits.Unit} unauffällig, ab ±{InjectorLimits.Worn:0.#} {InjectorLimits.Unit} verschlissen (gestrichelt).{(HasSwitchTime ? $" Schaltzeit ab ±{InjectorLimits.SwitchTime:0} µs auffällig." : string.Empty)} Es sind Werkstatt-Faustwerte, keine Herstellervorgaben.");

    [ObservableProperty]
    public partial IReadOnlyList<CylinderBar> CorrectionBars { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<CylinderBar> SmoothnessBars { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<CylinderBar> SwitchTimeBars { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InjectorsOk), nameof(InjectorsObserve), nameof(InjectorsWorn), nameof(InjectorsUnknown), nameof(HasInjectorHints))]
    public partial InjectorBalanceReport? Injectors { get; set; }

    public bool InjectorsOk => Injectors?.Overall == CylinderVerdict.Ok;

    public bool InjectorsObserve => Injectors?.Overall == CylinderVerdict.Observe;

    public bool InjectorsWorn => Injectors?.Overall == CylinderVerdict.Worn;

    public bool InjectorsUnknown => Injectors is null || Injectors.Overall == CylinderVerdict.Unknown;

    public bool HasInjectorHints => Injectors is { Hints.Count: > 0 };

    /// <summary>Zylinder zur Auswahl (Simulator).</summary>
    public IReadOnlyList<int> CylinderOptions { get; private set; } = [];

    [ObservableProperty]
    public partial int SelectedCylinder { get; set; } = 1;

    private void InitializeInjectors()
    {
        InjectorLimits = InjectorBalanceLimits.For(Vehicle);
        CylinderOptions = [.. Enumerable.Range(1, Vehicle.Engine.Cylinders)];
        UpdateInjectors(new Dictionary<string, double>());
    }

    private void UpdateInjectors(IReadOnlyDictionary<string, double> values)
    {
        var report = InjectorBalance.Evaluate(Vehicle, values, InjectorValuesTrusted);
        Injectors = report;
        CorrectionBars = [.. report.Cylinders.Select(c => new CylinderBar(c.Cylinder, c.Correction, Level(report, c.Correction, InjectorLimits.Observe, InjectorLimits.Worn)))];
        SmoothnessBars = [.. report.Cylinders.Select(c => new CylinderBar(c.Cylinder, c.Smoothness, Level(report, c.Smoothness, InjectorLimits.Smoothness, double.MaxValue)))];
        if (HasSwitchTime)
        {
            SwitchTimeBars = [.. report.Cylinders.Select(c => new CylinderBar(c.Cylinder, c.SwitchTime, Level(report, c.SwitchTime, InjectorLimits.SwitchTime * 0.7, InjectorLimits.SwitchTime)))];
        }
    }

    /// <summary>Am echten Fahrzeug wird nur bewertet, wenn der Messblock bestätigt ist.</summary>
    private bool InjectorValuesTrusted =>
        !_state.IsLiveVehicle ||
        _state.Profile.Measurements.Where(m => m.Id == InjectorBalance.CorrectionId(1)).All(m => _state.Profile.GetBlock(m).Verified);

    private static CylinderVerdict Level(InjectorBalanceReport report, double? value, double observe, double worn) =>
        !report.Valid || value is not { } v ? CylinderVerdict.Unknown
        : Math.Abs(v) >= worn ? CylinderVerdict.Worn
        : Math.Abs(v) >= observe ? CylinderVerdict.Observe
        : CylinderVerdict.Ok;

    /// <summary>Simulator: Motor warm im Leerlauf laufen lassen – die Voraussetzung für brauchbare Werte.</summary>
    [RelayCommand]
    private async Task SimWarmIdleAsync()
    {
        await SimWarmUpAsync();
        if (_state.Simulator is { } sim)
        {
            sim.Engine.Scenario = TrackCore.Simulator.EngineScenario.Idle;
        }
    }

    /// <summary>Simulator: Verschleiß am gewählten Zylinder nachbilden.</summary>
    [RelayCommand]
    private async Task SimWearInjectorAsync()
    {
        await SimWarmIdleAsync();
        if (_state.Simulator is { } sim)
        {
            sim.Engine.SetInjectorWear(SelectedCylinder, SimulatedWear);
            SetMessage($"Simulator: {(Vehicle.Engine.IsUnitInjector ? "PD-Element" : "Injektor")} an Zylinder {SelectedCylinder} verschlissen. Der Abgleich lernt die Abweichung in wenigen Sekunden.", false);
        }
    }

    [RelayCommand]
    private async Task SimResetInjectorsAsync()
    {
        if (await SimulatorAsync() is { } sim)
        {
            sim.Engine.ResetInjectorWear();
            sim.Engine.SetFault(TrackCore.Simulator.SimFault.InjectorCylinder3, false);
            SetMessage("Simulator: Alle Injektoren wieder im Neuzustand.", false);
        }
    }
}
