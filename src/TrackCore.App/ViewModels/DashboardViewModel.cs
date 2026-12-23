using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Controls;
using TrackCore.App.Services;
using TrackCore.Core.Profiles;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics;
using TrackCore.Simulator;
using TrackCore.Tuning;

namespace TrackCore.App.ViewModels;

/// <summary>Gespeicherte Einstellung eines Rundinstruments.</summary>
public sealed record GaugeConfig(
    string Measurement,
    string? Setpoint,
    double Min,
    double Max,
    double? WarnFrom = null,
    double? DangerFrom = null,
    double? LowWarnBelow = null);

/// <summary>Auswahleintrag "Messwert" (null-Id = kein Sollwert).</summary>
public sealed record MeasurementOption(string? Id, string Label, bool SimulatorOnly)
{
    public override string ToString() => Label;
}

public sealed record OptionItem<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Ein Rundinstrument im Tacho: Anzeige + Einstellungen.</summary>
public sealed partial class GaugeSlotViewModel : ViewModelBase
{
    private readonly DashboardViewModel _owner;

    public GaugeSlotViewModel(DashboardViewModel owner, GaugeConfig config)
    {
        _owner = owner;
        Measurement = owner.MeasurementOptions.FirstOrDefault(o => o.Id == config.Measurement) ?? owner.MeasurementOptions[0];
        SetpointOption = owner.SetpointOptions.FirstOrDefault(o => o.Id == config.Setpoint) ?? owner.SetpointOptions[0];
        MinimumEdit = (decimal)config.Min;
        MaximumEdit = (decimal)config.Max;
        WarnEdit = (decimal?)config.WarnFrom;
        DangerEdit = (decimal?)config.DangerFrom;
        LowWarnEdit = (decimal?)config.LowWarnBelow;
    }

    /// <summary>
    /// Gewählter Messwert. Null wird ignoriert: Eine ComboBox, die beim Seitenwechsel kurz ihre
    /// Liste verliert, schreibt sonst null zurück – danach ließ sich der Tacho nicht mehr öffnen.
    /// </summary>
    public MeasurementOption Measurement
    {
        get => _measurement;
        set
        {
            if (value is null)
            {
                RestoreBinding(nameof(Measurement));
                return;
            }

            if (SetProperty(ref _measurement, value))
            {
                OnPropertyChanged(nameof(Title));
                OnPropertyChanged(nameof(Unit));
                OnPropertyChanged(nameof(Decimals));
                OnMeasurementChanged(value);
            }
        }
    }

    private MeasurementOption _measurement = null!;

    /// <summary>Sollwert-Marke (null wird wie bei <see cref="Measurement"/> ignoriert).</summary>
    public MeasurementOption SetpointOption
    {
        get => _setpointOption;
        set
        {
            if (value is null)
            {
                RestoreBinding(nameof(SetpointOption));
                return;
            }

            if (SetProperty(ref _setpointOption, value))
            {
                OnSetpointOptionChanged(value);
            }
        }
    }

    private MeasurementOption _setpointOption = null!;

    /// <summary>Auswahllisten direkt am Eintrag (nicht über die Vorfahren-Bindung der Seite).</summary>
    public IReadOnlyList<MeasurementOption> MeasurementOptions => _owner.MeasurementOptions;

    public IReadOnlyList<MeasurementOption> SetpointOptions => _owner.SetpointOptions;

    /// <summary>Nur im Bearbeiten-Modus gesetzt: Die Einstell-Elemente werden erst dann erzeugt.</summary>
    public GaugeSlotViewModel? Editor => _owner.IsEditing ? this : null;

    internal void NotifyEditing() => OnPropertyChanged(nameof(Editor));

    private void RestoreBinding(string property) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => OnPropertyChanged(property), Avalonia.Threading.DispatcherPriority.Background);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Minimum))]
    public partial decimal MinimumEdit { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Maximum))]
    public partial decimal MaximumEdit { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WarnFrom))]
    public partial decimal? WarnEdit { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DangerFrom))]
    public partial decimal? DangerEdit { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LowWarnBelow))]
    public partial decimal? LowWarnEdit { get; set; }

    [ObservableProperty]
    public partial double? Value { get; set; }

    [ObservableProperty]
    public partial double? Setpoint { get; set; }

    [ObservableProperty]
    public partial string? Message { get; set; } = "–";

    public string Title => Definition?.Name ?? Measurement.Label;

    public string Unit => Definition?.Unit ?? string.Empty;

    public int Decimals => Definition?.Decimals ?? 0;

    public double Minimum => (double)MinimumEdit;

    public double Maximum => (double)Math.Max(MaximumEdit, MinimumEdit + 1);

    public double? WarnFrom => (double?)WarnEdit;

    public double? DangerFrom => (double?)DangerEdit;

    public double? LowWarnBelow => (double?)LowWarnEdit;

    public MeasurementDefinition? Definition => _owner.Find(Measurement.Id);

    public IEnumerable<string> RequiredIds =>
        new[] { Measurement.Id, SetpointOption.Id }.OfType<string>();

    public GaugeConfig ToConfig() => new(
        Measurement.Id ?? "rpm",
        SetpointOption.Id,
        Minimum,
        Maximum,
        WarnFrom,
        DangerFrom,
        LowWarnBelow);

    [RelayCommand]
    public void Remove() => _owner.RemoveGauge(this);

    public void Apply(LiveSample sample, bool simulation)
    {
        if (Measurement.Id is not { } id)
        {
            return;
        }

        if (sample.Values.TryGetValue(id, out var value))
        {
            Value = value;
            Message = null;
        }
        else if (sample.Errors.TryGetValue(id, out var error))
        {
            Value = null;
            Message = error.Contains("Simulator", StringComparison.Ordinal) || (!simulation && Measurement.SimulatorOnly)
                ? "nur Simulator"
                : "Fehler";
        }

        Setpoint = SetpointOption.Id is { } sid && sample.Values.TryGetValue(sid, out var set) ? set : null;
    }

    public void Clear()
    {
        Value = null;
        Setpoint = null;
        Message = "–";
    }

    private void OnMeasurementChanged(MeasurementOption value)
    {
        if (_owner.Find(value.Id) is { } definition)
        {
            MinimumEdit = (decimal)definition.Min;
            MaximumEdit = (decimal)definition.Max;
            WarnEdit = null;
            DangerEdit = null;
            LowWarnEdit = null;
        }

        Clear();
        _owner.OnLayoutChanged();
    }

    private void OnSetpointOptionChanged(MeasurementOption value) => _owner.OnLayoutChanged();
}

/// <summary>
/// Tacho-Seite: frei belegbare Rundinstrumente + (im Simulator) Fahrpedal, Lastart, Gang und
/// Prüfstandsbremse, um den virtuellen Motor frei zu drehen oder unter Volllast zu testen.
/// </summary>
public sealed partial class DashboardViewModel : PageViewModel
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly AppState _state;
    private readonly DispatcherTimer _statusTimer;
    private IDisposable? _subscription;
    private bool _applyingFromEngine;

    public DashboardViewModel(AppState state)
        : base("Tacho & Fahrpedal", "Icon.Gauge")
    {
        _state = state;
        var vehicle = state.Vehicle;
        LoadOptions =
        [
            new(LoadMode.Neutral, "Leerlauf (ausgekuppelt, frei drehen)"),
            new(LoadMode.Road, "Straße (Gang eingelegt)"),
            .. vehicle.TuningUnlocked
                ? new[] { new OptionItem<LoadMode>(LoadMode.Dyno, $"Prüfstand ({vehicle.Drivetrain.DynoGear}. Gang, Wirbelstrombremse)") }
                : [],
        ];
        GearOptions = [.. Enumerable.Range(1, vehicle.Drivetrain.GearRatios.Count)];
        MeasurementOptions = [.. state.Profile.Measurements.Select(m => new MeasurementOption(m.Id, $"{m.Name} ({m.Group})", m.SimulatorOnly))];
        SetpointOptions = [new MeasurementOption(null, "kein Sollwert", false), .. MeasurementOptions.Where(o => o.Id!.EndsWith("_set", StringComparison.Ordinal))];
        foreach (var config in LoadLayout())
        {
            Gauges.Add(new GaugeSlotViewModel(this, config));
        }

        SelectedLoad = LoadOptions[0];
        SelectedBrake = BrakeOptions[0];
        _state.PropertyChanged += OnStateChanged;
        _statusTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) => RefreshEngineStatus());
    }

    public static IReadOnlyList<GaugeConfig> DefaultLayout { get; } =
    [
        new("rpm", null, 0, 6000, 4500, 4750),
        new("speed", null, 0, 240),
        new("boost_act", "boost_set", 900, 3000, 2600, 2760),
        new("rail_act", "rail_set", 0, 2000, 1650, 1700),
        new("maf_act", "maf_set", 0, 1400),
        new("coolant", null, 40, 130, 105, 115),
        new("oil_temp", null, 40, 150, 130, 140),
        new("egt", null, 0, 1000, 750, 850),
        new("ubatt", null, 10, 16, 14.8, 15.5, 12.0),
    ];

    /// <summary>Standardbelegung mit den Skalen und Grenzen des Fahrzeugs.</summary>
    public static IReadOnlyList<GaugeConfig> DefaultLayoutFor(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        if (vehicle.Id == VehicleCatalog.Default.Id)
        {
            return DefaultLayout;
        }

        var engine = vehicle.Engine;
        var cluster = ClusterStyle.For(vehicle);
        var limits = DamageLimits.For(vehicle);
        var boostLimit = Math.Round(limits.BoostRelBar * 100) * 10 + 1010;
        var railTop = engine.IsPetrol ? 250 : Math.Ceiling((limits.RailBar + 200) / 500) * 500;
        GaugeConfig[] middle = engine.IsPetrol
            ? [new("rail_act", "rail_set", 0, railTop, limits.RailBar - 10, limits.RailBar), new("lambda", null, 0.7, 1.3), new("knock", null, 0, 12, limits.KnockDegrees * 0.7, limits.KnockDegrees)]
            : engine.IsUnitInjector
                ? [new("injq", null, 0, 100), new("maf_act", "maf_set", 0, 1400)]
                : [new("rail_act", "rail_set", 0, railTop, limits.RailBar - 50, limits.RailBar), new("maf_act", "maf_set", 0, 1400)];
        return
        [
            new("rpm", null, 0, cluster.TachMaxRpm, cluster.TachWarnRpm, cluster.TachRedRpm),
            new("speed", null, 0, cluster.SpeedMax),
            new("boost_act", "boost_set", engine.IsPetrol ? 0 : 900, Math.Ceiling((boostLimit + 150) / 500) * 500, boostLimit - 150, boostLimit),
            .. middle,
            new("coolant", null, 40, 130, 112, 118),
            new("oil_temp", null, 40, 150, 130, 140),
            new("egt", null, 0, engine.IsPetrol ? 1200 : 1000, limits.EgtC - 100, limits.EgtC),
            new("ubatt", null, 10, 16, 14.9, 15.5, 12.0),
        ];
    }

    public ObservableCollection<GaugeSlotViewModel> Gauges { get; } = [];

    public IReadOnlyList<MeasurementOption> MeasurementOptions { get; }

    public IReadOnlyList<MeasurementOption> SetpointOptions { get; }

    public IReadOnlyList<OptionItem<LoadMode>> LoadOptions { get; }

    public IReadOnlyList<OptionItem<DynoBrakeMode>> BrakeOptions { get; } =
    [
        new(DynoBrakeMode.Load, "Fahrwiderstand – Drehzahl stellt sich ein"),
        new(DynoBrakeMode.Hold, "Drehzahl halten"),
    ];

    public IReadOnlyList<int> GearOptions { get; }

    /// <summary>Höchste Drehzahl, die die Prüfstandsbremse hält (knapp unter dem Drehzahlbegrenzer).</summary>
    public double BrakeRpmMaximum => _state.Vehicle.StockTune.RevLimitRpm;

    /// <summary>Kurzanleitung für den Volllasttest mit der passenden Drehzahl und Einspritzanlage.</summary>
    public string FullLoadHint => string.Create(
        CultureInfo.GetCultureInfo("de-DE"),
        $"1. Last „Prüfstand“ wählen, Bremse „Drehzahl halten“. 2. Vollgas. 3. Bremsdrehzahl langsam von 1500 auf {(_state.Vehicle.Engine.IsPetrol ? 6500 : 4500)} schieben und {(_state.Vehicle.Engine.IsPetrol ? "Ladedruck, Zündwinkelrücknahme" : _state.Vehicle.Engine.IsUnitInjector ? "Ladedruck, Einspritzmenge" : "Ladedruck, Rail")} und Abgastemperatur beobachten.");

    /// <summary>Volllasttest auf dem Prüfstand gibt es nur bei freigeschalteten Fahrzeugen.</summary>
    public bool ShowFullLoadHint => _state.Vehicle.TuningUnlocked && _state.Detection is null;

    /// <summary>Das verbundene Fahrzeug liefert keine Messwerte über die hinterlegten Abfragen.</summary>
    public bool HasNoMeasurements => MeasurementOptions.Count == 0;

    public bool CanEdit => MeasurementOptions.Count > 0;

    public bool IsSimulation => _state.IsSimulation;

    public bool IsLiveVehicle => _state.IsLiveVehicle;

    public bool ShowNotConnectedHint => !_state.IsConnected;

    public bool IsRoad => SelectedLoad.Value == LoadMode.Road;

    public bool IsDyno => SelectedLoad.Value == LoadMode.Dyno;

    public bool IsHoldBrake => IsDyno && SelectedBrake.Value == DynoBrakeMode.Hold;

    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    partial void OnIsEditingChanged(bool value)
    {
        foreach (var gauge in Gauges)
        {
            gauge.NotifyEditing();
        }
    }

    [ObservableProperty]
    public partial double Pedal { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRoad), nameof(IsDyno), nameof(IsHoldBrake))]
    public partial OptionItem<LoadMode> SelectedLoad { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHoldBrake))]
    public partial OptionItem<DynoBrakeMode> SelectedBrake { get; set; }

    [ObservableProperty]
    public partial int Gear { get; set; } = 3;

    [ObservableProperty]
    public partial double BrakeRpm { get; set; } = 2500;

    [ObservableProperty]
    public partial string EngineStatus { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool LimpMode { get; set; }

    [ObservableProperty]
    public partial bool EngineRunning { get; set; }

    [ObservableProperty]
    public partial string? LayoutMessage { get; set; }

    public MeasurementDefinition? Find(string? id) =>
        id is null ? null : _state.Profile.Measurements.FirstOrDefault(m => m.Id == id);

    [RelayCommand(CanExecute = nameof(CanEdit))]
    public void AddGauge()
    {
        var config = Find("injq") is not null
            ? new GaugeConfig("injq", null, 0, 80)
            : ConfigFor(_state.Profile.Measurements.FirstOrDefault(m => Gauges.All(g => g.Measurement.Id != m.Id)) ?? _state.Profile.Measurements[0]);
        Gauges.Add(new GaugeSlotViewModel(this, config));
        OnLayoutChanged();
    }

    [RelayCommand]
    public void ResetLayout()
    {
        Gauges.Clear();
        foreach (var config in DefaultLayoutForProfile())
        {
            Gauges.Add(new GaugeSlotViewModel(this, config));
        }

        OnLayoutChanged();
        SaveLayout();
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    public void ToggleEditing()
    {
        IsEditing = !IsEditing;
        if (!IsEditing)
        {
            SaveLayout();
        }
    }

    [RelayCommand]
    public void SetPedal(string percent) => Pedal = double.Parse(percent, CultureInfo.InvariantCulture);

    [RelayCommand]
    public void StartEngine()
    {
        if (_state.Simulator is not { } sim)
        {
            return;
        }

        sim.Body.StartEngine();
        TakeControl(sim.Engine);
        RefreshEngineStatus();
    }

    [RelayCommand]
    public void StopEngine()
    {
        if (_state.Simulator is not { } sim)
        {
            return;
        }

        Pedal = 0;
        sim.Body.StopEngine();
        RefreshEngineStatus();
    }

    public void RemoveGauge(GaugeSlotViewModel gauge)
    {
        Gauges.Remove(gauge);
        OnLayoutChanged();
    }

    internal void OnLayoutChanged()
    {
        if (IsActive)
        {
            Resubscribe();
        }
    }

    internal void SaveLayout()
    {
        try
        {
            var path = LayoutPath();
            File.WriteAllText(path, JsonSerializer.Serialize(Gauges.Select(g => g.ToConfig()).ToList(), JsonOptions));
            LayoutMessage = $"Gespeichert: {path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LayoutMessage = $"Speichern fehlgeschlagen: {ex.Message}";
        }
    }

    protected override void OnActivated()
    {
        Resubscribe();
        _statusTimer.Start();
        RefreshEngineStatus();
    }

    protected override void OnDeactivated()
    {
        // Seite verlassen = Fuß vom Gas: Das virtuelle Auto bleibt nicht unbemerkt in Fahrt.
        if (Pedal > 0 && _state.Simulator is { } sim && sim.Engine.Scenario == EngineScenario.Manual)
        {
            Pedal = 0;
        }

        _statusTimer.Stop();
        _subscription?.Dispose();
        _subscription = null;
    }

    partial void OnPedalChanged(double value)
    {
        if (_applyingFromEngine || _state.Simulator is not { } sim)
        {
            return;
        }

        TakeControl(sim.Engine);
        sim.Engine.ManualPedal = value;
    }

    partial void OnSelectedLoadChanged(OptionItem<LoadMode> value) => ApplyDrivetrain();

    partial void OnSelectedBrakeChanged(OptionItem<DynoBrakeMode> value) => ApplyDrivetrain();

    partial void OnGearChanged(int value) => ApplyDrivetrain();

    partial void OnBrakeRpmChanged(double value) => ApplyDrivetrain();

    /// <summary>Je Fahrzeug eine eigene Belegung (Skalen unterscheiden sich); der E46 320cd behält die bisherige Datei.</summary>
    private string LayoutPath()
    {
        // Am echten Fahrzeug gibt es andere Messwerte als im Simulator: eigene Belegung.
        var live = _state.Profile.Link is null ? string.Empty : "_live";
        var vehicle = _state.Vehicle.Id == VehicleCatalog.Default.Id ? string.Empty : $"_{_state.Vehicle.Id}";
        return Path.Combine(AppFolders.Get(AppFolders.Settings), $"tacho{vehicle}{live}.json");
    }

    private static GaugeConfig ConfigFor(MeasurementDefinition measurement) => new(measurement.Id, null, measurement.Min, measurement.Max);

    /// <summary>Standardbelegung, beschränkt auf vorhandene Messwerte; am echten Fahrzeug mit dessen übrigen Werten aufgefüllt.</summary>
    private List<GaugeConfig> DefaultLayoutForProfile()
    {
        var layout = Available(DefaultLayoutFor(_state.Vehicle));
        if (_state.Profile.Link is not null)
        {
            layout.AddRange(_state.Profile.Measurements
                .Where(m => layout.All(g => g.Measurement != m.Id) && !m.Id.EndsWith("_set", StringComparison.Ordinal))
                .Take(Math.Max(0, 9 - layout.Count))
                .Select(ConfigFor)
                .ToList());
        }

        return layout;
    }

    private List<GaugeConfig> Available(IEnumerable<GaugeConfig> layout) => [.. layout.Where(g => Find(g.Measurement) is not null)];

    private List<GaugeConfig> LoadLayout()
    {
        try
        {
            var path = LayoutPath();
            if (File.Exists(path) &&
                JsonSerializer.Deserialize<List<GaugeConfig?>>(File.ReadAllText(path), JsonOptions) is { Count: > 0 } saved &&
                Available(saved.OfType<GaugeConfig>().Where(HasUsableScale).Select(Migrate)) is { Count: > 0 } usable)
            {
                return usable;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Beschädigte Einstellung: Standard verwenden.
            AppLog.Error("Tacho-Belegung lesen", ex);
        }

        return DefaultLayoutForProfile();
    }

    /// <summary>Skalenwerte, die sich anzeigen und bearbeiten lassen (die Eingabefelder rechnen mit decimal).</summary>
    private static bool HasUsableScale(GaugeConfig config) =>
        new[] { config.Min, config.Max, config.WarnFrom ?? 0, config.DangerFrom ?? 0, config.LowWarnBelow ?? 0 }.All(v => Math.Abs(v) < 1e9);

    /// <summary>Alte Standardskalen (bis 0.1) auf die E46-Diesel-Skalen heben; eigene Einstellungen bleiben.</summary>
    private static GaugeConfig Migrate(GaugeConfig config) => config switch
    {
        { Measurement: "rpm", Min: 0, Max: 5000, WarnFrom: 4300, DangerFrom: 4600 } => DefaultLayout[0] with { Setpoint = config.Setpoint },
        { Measurement: "speed", Min: 0, Max: 260, WarnFrom: null, DangerFrom: null } => DefaultLayout[1] with { Setpoint = config.Setpoint },
        _ => config,
    };

    /// <summary>Fahrpedal/Last aus dieser Seite übernehmen (Szenario "von Hand").</summary>
    private void TakeControl(EngineModel engine)
    {
        if (!engine.IsRunning)
        {
            return;
        }

        if (engine.Scenario != EngineScenario.Manual)
        {
            engine.Scenario = EngineScenario.Manual;
        }

        engine.Load = SelectedLoad.Value;
        engine.Gear = Gear;
        engine.BrakeMode = SelectedBrake.Value;
        engine.BrakeRpm = BrakeRpm;
        engine.ManualPedal = Pedal;
    }

    private void ApplyDrivetrain()
    {
        if (_state.Simulator is { } sim && sim.Engine.Scenario == EngineScenario.Manual)
        {
            TakeControl(sim.Engine);
        }
    }

    private void Resubscribe()
    {
        _subscription?.Dispose();
        _subscription = null;
        foreach (var gauge in Gauges)
        {
            gauge.Clear();
        }

        var ids = Gauges.SelectMany(g => g.RequiredIds).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count > 0)
        {
            _subscription = _state.Hub.Subscribe(ids, OnSample, TimeSpan.FromMilliseconds(100));
        }
    }

    private void OnSample(LiveSample sample)
    {
        var simulation = _state.IsSimulation;
        foreach (var gauge in Gauges)
        {
            gauge.Apply(sample, simulation);
        }
    }

    private void RefreshEngineStatus()
    {
        if (_state.Simulator is not { } sim)
        {
            EngineStatus = _state.IsLiveVehicle
                ? "Echtes Fahrzeug: Der Tacho zeigt nur Ist-Werte. Fahrpedal und Last lassen sich nur im Simulator steuern."
                : "Nicht verbunden.";
            LimpMode = false;
            EngineRunning = false;
            return;
        }

        var engine = sim.Engine;
        EngineRunning = engine.IsRunning;
        LimpMode = engine.LimpMode;
        var scenario = engine.Scenario switch
        {
            EngineScenario.IgnitionOn => "Motor aus (Zündung an)",
            EngineScenario.Idle => "Leerlauf (Szenario)",
            EngineScenario.FreeRev => "Gasstöße (Szenario)",
            EngineScenario.DynoPull => "Volllastzug (Szenario)",
            EngineScenario.Drive => "Fahren (Szenario aus 'Codierung & Fahrzeug')",
            _ => "Fahrpedal von Hand",
        };
        var dtcs = engine.Dtc.Entries.Count;
        EngineStatus = dtcs > 0 ? $"{scenario} · {dtcs} Fehler im Motorsteuergerät ({_state.Vehicle.Engine.EcuKind})" : scenario;

        // Läuft ein anderes Szenario, Pedal-Regler mitlaufen lassen (ohne die Steuerung zu übernehmen).
        if (engine.Scenario != EngineScenario.Manual)
        {
            _applyingFromEngine = true;
            Pedal = Math.Round(engine.Get(EngineModel.Pedal));
            _applyingFromEngine = false;
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.Mode))
        {
            return;
        }

        OnPropertyChanged(nameof(IsSimulation));
        OnPropertyChanged(nameof(IsLiveVehicle));
        OnPropertyChanged(nameof(ShowNotConnectedHint));
        foreach (var gauge in Gauges)
        {
            gauge.Clear();
        }

        RefreshEngineStatus();
    }
}
