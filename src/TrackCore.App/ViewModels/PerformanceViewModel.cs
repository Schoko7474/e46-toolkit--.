using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Core.Tuning;
using TrackCore.Core.Vehicles;
using TrackCore.Simulator;
using TrackCore.Tuning;

namespace TrackCore.App.ViewModels;

/// <summary>Zeitkachel (z. B. 0–100 km/h) mit Serienzeit als Bezug.</summary>
public sealed partial class SplitTileViewModel(string id, string label) : ViewModelBase
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public string Id { get; } = id;

    public string Label { get; } = label;

    [ObservableProperty]
    public partial string ValueText { get; set; } = "–";

    [ObservableProperty]
    public partial string ReferenceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DifferenceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsFaster { get; set; }

    [ObservableProperty]
    public partial bool IsDone { get; set; }

    public void Set(double? seconds, double? reference)
    {
        IsDone = seconds is not null;
        ValueText = seconds is { } s ? s.ToString("0.00", German) + " s" : "–";
        var difference = seconds - reference;
        IsFaster = difference < -0.005;
        ReferenceText = reference is { } r ? string.Create(German, $"Serie {r:0.00} s") : string.Empty;
        DifferenceText = difference is { } d && Math.Abs(d) >= 0.005
            ? string.Create(German, $"{Math.Abs(d):0.00} s {(d < 0 ? "schneller" : "langsamer")}")
            : string.Empty;
    }
}

/// <summary>Zeile in den Tabellen „Vergleich“ und „Gefahrene Läufe“.</summary>
public sealed record PerformanceRow(string Name, string Detail, string ZeroTo100, string Rolling80, string Rolling100, string QuarterMile, bool IsSelected)
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static PerformanceRow From(string name, string detail, PerformanceResult result, bool selected)
    {
        ArgumentNullException.ThrowIfNull(result);
        static string Text(double? v) => v is { } s ? s.ToString("0.00", German) : "–";
        var quarter = result.QuarterMileSeconds is { } q && result.QuarterMileKmh is { } v
            ? string.Create(German, $"{q:0.00} @ {v:0}")
            : "–";
        return new PerformanceRow(
            name,
            detail,
            Text(result[PerformanceTimer.ZeroTo100.Id]),
            Text(result[PerformanceTimer.Rolling80To120.Id]),
            Text(result[PerformanceTimer.Rolling100To200.Id]),
            quarter,
            selected);
    }
}

public enum PerformancePhase
{
    /// <summary>Fahrzeug steht oder rollt ohne Messung.</summary>
    Idle,

    /// <summary>Startaufstellung, gleich geht es los.</summary>
    Ready,

    /// <summary>Volllast, die Uhr läuft.</summary>
    Running,

    /// <summary>Lauf beendet, das Fahrzeug bremst ab.</summary>
    Braking,
}

/// <summary>
/// Performance-Timer: Volllastlauf aus dem Stand auf der simulierten Straße mit Zeiten wie von einer GPS-Box
/// (0–50, 0–100, 80–120, 100–200 km/h, Viertelmeile). Dazu der berechnete Vergleich Serie gegen Test-Map.
/// Läuft nur im Simulator; der vorherige Datenstand wird nach jedem Lauf wieder eingesetzt.
/// </summary>
public sealed partial class PerformanceViewModel : PageViewModel
{
    public const string QuarterMileId = "quarter";

    private const double ReadySeconds = 1.0;
    private const double MaxRunSeconds = 90;
    private const int MaxRuns = 8;
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly AppState _state;
    private readonly PerformanceTimer _timer = new();
    private readonly List<(string Name, string Detail, IReadOnlyList<SpeedSample> Samples)> _finished = [];
    private readonly CancellationTokenSource _shutdown = new();
    private DispatcherTimer? _clock;
    private EngineModel? _engine;
    private TuneMap? _previousTune;
    private Dictionary<string, PerformanceRun> _computed = [];
    private PerformanceRun? _reference;
    private RaceHardware _computedHardware = RaceHardware.Stock;
    private Task? _computeTask;
    private double _launchAt;
    private string? _runMapId;

    public PerformanceViewModel(AppState state)
        : base("Performance-Timer", "Icon.Timer")
    {
        _state = state;
        MapItems = [.. TestMaps.For(state.Vehicle).Where(m => m.Verdict != TestMapVerdict.Blocked).Select(m => new TestMapItemViewModel(m))];
        Tiles =
        [
            new SplitTileViewModel(PerformanceTimer.ZeroTo50.Id, PerformanceTimer.ZeroTo50.Label),
            new SplitTileViewModel(PerformanceTimer.ZeroTo100.Id, PerformanceTimer.ZeroTo100.Label),
            new SplitTileViewModel(PerformanceTimer.Rolling80To120.Id, PerformanceTimer.Rolling80To120.Label),
            new SplitTileViewModel(PerformanceTimer.Rolling100To200.Id, PerformanceTimer.Rolling100To200.Label),
            new SplitTileViewModel(QuarterMileId, "Viertelmeile (402 m)"),
        ];
        SelectedMap = MapItems[0];
        MapItems[0].IsSelected = true;
        IsLiveVehicle = state.IsLiveVehicle;
        Hardware = new HardwareSetupViewModel(state);
        _state.PropertyChanged += OnStateChanged;
    }

    /// <summary>Hardware-Setup (nur Simulator).</summary>
    public HardwareSetupViewModel Hardware { get; }

    /// <summary>Kurven neu zeichnen (neue Messpunkte, anderer Datenstand, Vergleich fertig).</summary>
    public event Action? ChartChanged;

    public VehicleSpec Vehicle => _state.Vehicle;

    public CarModelLibrary CarModels => _state.CarModels;

    public IReadOnlyList<TestMapItemViewModel> MapItems { get; }

    public IReadOnlyList<SplitTileViewModel> Tiles { get; }

    /// <summary>Berechnete Zeiten aller Datenstände.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PerformanceRow> Comparison { get; set; } = [];

    /// <summary>Hardware-Setup, mit dem der Vergleich gerechnet ist (leer = Serie).</summary>
    [ObservableProperty]
    public partial string ComparisonNote { get; set; } = string.Empty;

    /// <summary>Gefahrene Läufe dieser Sitzung, der neueste zuerst.</summary>
    public ObservableCollection<PerformanceRow> Runs { get; } = [];

    public bool HasRuns => Runs.Count > 0;

    [ObservableProperty]
    public partial TestMapItemViewModel SelectedMap { get; set; }

    /// <summary>Zielgeschwindigkeit des Laufs [km/h].</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetIs100), nameof(TargetIs120), nameof(TargetIs200))]
    public partial double TargetKmh { get; set; } = 200;

    public bool TargetIs100
    {
        get => TargetKmh == 100;
        set => SetTarget(value, 100);
    }

    public bool TargetIs120
    {
        get => TargetKmh == 120;
        set => SetTarget(value, 120);
    }

    public bool TargetIs200
    {
        get => TargetKmh == 200;
        set => SetTarget(value, 200);
    }

    /// <summary>Uhr erst nach einem Fuß Anrollweg starten.</summary>
    [ObservableProperty]
    public partial bool UseRollout { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanChoose), nameof(PhaseText))]
    [NotifyCanExecuteChangedFor(nameof(StartRunCommand), nameof(StopRunCommand))]
    public partial PerformancePhase Phase { get; set; }

    /// <summary>Startaufstellung oder Messung läuft.</summary>
    public bool IsBusy => Phase is PerformancePhase.Ready or PerformancePhase.Running;

    public bool CanChoose => !IsBusy;

    public string PhaseText => Phase switch
    {
        PerformancePhase.Ready => "Bereit",
        PerformancePhase.Running => "Volllast",
        PerformancePhase.Braking => "Lauf beendet, Fahrzeug bremst",
        _ => "Steht",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUse))]
    [NotifyCanExecuteChangedFor(nameof(StartRunCommand))]
    public partial bool IsLiveVehicle { get; set; }

    public bool CanUse => !IsLiveVehicle;

    [ObservableProperty]
    public partial double SpeedKmh { get; set; }

    [ObservableProperty]
    public partial string SpeedText { get; set; } = "0";

    [ObservableProperty]
    public partial string ClockText { get; set; } = "0,00";

    [ObservableProperty]
    public partial string SceneText { get; set; } = "Steht";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; set; }

    [ObservableProperty]
    public partial bool MessageIsWarning { get; set; }

    public bool HasMessage => Message is not null;

    public string Intro => $"{Vehicle.Name}: Volllast aus dem Stand auf ebener, trockener Straße. Die Uhr startet mit dem Anrollen.";

    /// <summary>Kurve der Serie ohne Umbauten (berechnet).</summary>
    public IReadOnlyList<SpeedSample> StockCurve => _reference?.Samples ?? [];

    /// <summary>True: Die blaue Kurve zeigt einen gefahrenen Lauf, sonst die Berechnung.</summary>
    public bool CurveIsDriven => _timer.Samples.Count > 1 && _runMapId == SelectedMap.Map.Id;

    /// <summary>Kurve des gewählten Datenstands: der gefahrene Lauf, sonst die Berechnung.</summary>
    public IReadOnlyList<SpeedSample> Curve => CurveIsDriven
        ? _timer.Samples
        : _computed.TryGetValue(SelectedMap.Map.Id, out var run) ? run.Samples : [];

    public string CurveLabel => $"{SelectedMap.Title}{(_computedHardware.IsStock ? string.Empty : " mit Hardware-Setup")} ({(CurveIsDriven ? "gefahren" : "berechnet")})";

    public string StockCurveLabel => _computedHardware.IsStock ? "Original-Serie (berechnet)" : "Serie ohne Umbau (berechnet)";

    /// <summary>Auswertung des laufenden oder letzten Laufs.</summary>
    public PerformanceResult? LastResult { get; private set; }

    /// <summary>Warten, bis der Vergleich gerechnet ist (für Tests).</summary>
    public Task ComparisonReady => _computeTask ?? Task.CompletedTask;

    protected override void OnActivated()
    {
        if (_computeTask is null || _computedHardware != _state.Hardware)
        {
            _computeTask = ComputeAsync(_state.Hardware);
        }

        IsLiveVehicle = _state.IsLiveVehicle;
    }

    protected override void OnDeactivated() => Abort(null);

    public override void Shutdown()
    {
        Abort(null);
        Hardware.Dispose();
        _shutdown.Cancel();
        _state.PropertyChanged -= OnStateChanged;
    }

    [RelayCommand]
    private void SelectMap(TestMapItemViewModel item)
    {
        if (CanChoose)
        {
            SelectedMap = item;
        }
    }

    partial void OnSelectedMapChanged(TestMapItemViewModel value)
    {
        foreach (var item in MapItems)
        {
            item.IsSelected = ReferenceEquals(item, value);
        }

        RefreshResults();
    }

    partial void OnUseRolloutChanged(bool value) => RefreshResults();

    partial void OnTargetKmhChanged(double value) => ChartChanged?.Invoke();

    private bool CanStart() => !IsBusy && !IsLiveVehicle;

    /// <summary>Fahrzeug aufstellen und den Volllastlauf starten.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartRunAsync()
    {
        if (!await _state.EnsureSimulatorAsync(_shutdown.Token) || _state.Simulator is not { } sim)
        {
            Show("Der Timer läuft nur im Simulator. Verbindung zum Fahrzeug trennen und erneut starten.", true);
            return;
        }

        RestoreTune();
        _engine = sim.Engine;
        _previousTune = _engine.Tune;
        sim.Body.StartEngine();
        _engine.PlaceAtStandstill();
        _engine.Tune = SelectedMap.Map.Tune;
        _timer.Reset();
        _runMapId = SelectedMap.Map.Id;
        _launchAt = _engine.Motion().Time + ReadySeconds;
        Phase = PerformancePhase.Ready;
        if (_engine.LimpMode)
        {
            Show("Der Motor ist im Notlauf und fährt mit reduzierter Leistung. Für echte Zeiten zuerst den Fehlerspeicher löschen.", true);
        }
        else
        {
            Message = null;
        }

        RefreshResults();
        _clock ??= new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Step());
        _clock.Start();
        Step();
    }

    /// <summary>Lauf vorzeitig beenden (vom Gas gehen und bremsen).</summary>
    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void StopRun() => FinishRun(stopped: true);

    /// <summary>Ein Takt: Bewegung lesen, Uhr und Marken fortschreiben (auch von Tests aufgerufen).</summary>
    internal void Step()
    {
        if (_engine is not { } engine)
        {
            _clock?.Stop();
            return;
        }

        var (time, speed, gear) = engine.Motion();
        SpeedKmh = speed;
        SpeedText = speed.ToString("0", German);
        switch (Phase)
        {
            case PerformancePhase.Ready:
                _timer.Feed(time, speed);
                if (time >= _launchAt)
                {
                    engine.Scenario = EngineScenario.Sprint;
                    Phase = PerformancePhase.Running;
                }

                break;

            case PerformancePhase.Running:
                var before = _timer.Samples.Count;
                _timer.Feed(time, speed);
                if (engine.Scenario != EngineScenario.Sprint)
                {
                    // Eine andere Bedienung (z. B. Zündung aus) hat den Lauf beendet.
                    FinishRun(stopped: true);
                    return;
                }

                if (speed >= TargetKmh || time - _launchAt > MaxRunSeconds)
                {
                    FinishRun(stopped: speed < TargetKmh);
                    return;
                }

                if (_timer.Samples.Count > before)
                {
                    UpdateTiles();
                    ChartChanged?.Invoke();
                }

                break;

            case PerformancePhase.Braking when speed < 0.3:
                Phase = PerformancePhase.Idle;
                _engine = null;
                _clock?.Stop();
                break;
        }

        SceneText = Phase == PerformancePhase.Running ? $"{gear}. Gang · Volllast" : PhaseText;
    }

    private void FinishRun(bool stopped)
    {
        if (!IsBusy)
        {
            return;
        }

        RestoreTune();
        _state.Simulator?.Body.Halt();
        Phase = PerformancePhase.Braking;
        SceneText = PhaseText;
        if (_timer.Samples.Count > 1)
        {
            var name = SelectedMap.Title;
            var detail = stopped
                ? string.Create(German, $"bis {_timer.Samples[^1].SpeedKmh:0} km/h, abgebrochen")
                : string.Create(German, $"bis {TargetKmh:0} km/h");
            if (Hardware.IsModified)
            {
                detail += $" · {Hardware.Summary}";
            }

            _finished.Insert(0, (name, detail, [.. _timer.Samples]));
            if (_finished.Count > MaxRuns)
            {
                _finished.RemoveAt(_finished.Count - 1);
            }
        }

        RefreshResults();
        if (stopped)
        {
            Show("Lauf abgebrochen. Die bis dahin erreichten Zeiten zählen.", false);
        }
    }

    /// <summary>Lauf ohne Auswertung beenden (Seite verlassen, Verbindung getrennt).</summary>
    private void Abort(string? reason)
    {
        _clock?.Stop();
        if (_engine is not null)
        {
            RestoreTune();
            if (Phase != PerformancePhase.Idle)
            {
                _state.Simulator?.Body.Halt();
            }

            _engine = null;
        }

        if (Phase != PerformancePhase.Idle)
        {
            Phase = PerformancePhase.Idle;
            SpeedKmh = 0;
            SpeedText = "0";
            SceneText = PhaseText;
            if (reason is not null)
            {
                Show(reason, true);
            }
        }
    }

    private void RestoreTune()
    {
        if (_engine is not null && _previousTune is { } tune)
        {
            _engine.Tune = tune;
        }

        _previousTune = null;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Hardware) && IsActive)
        {
            _computeTask = ComputeAsync(_state.Hardware);
        }

        if (e.PropertyName == nameof(AppState.Mode))
        {
            IsLiveVehicle = _state.IsLiveVehicle;
            if (_state.Simulator is null)
            {
                Abort("Verbindung getrennt, der Lauf wurde beendet.");
            }
        }
    }

    private async Task ComputeAsync(RaceHardware hardware)
    {
        _computedHardware = hardware;
        var vehicle = Vehicle;
        var maps = MapItems.Select(i => i.Map).ToList();
        try
        {
            var token = _shutdown.Token;
            var computed = await Task.Run(
                () => maps
                    .AsParallel()
                    .WithDegreeOfParallelism(2)
                    .Select(m => (m.Id, Run: PerformanceRunner.Run(vehicle, m.Tune, hardware: hardware, cancellationToken: token)))
                    .ToDictionary(r => r.Id, r => r.Run, StringComparer.Ordinal),
                token);
            var reference = _reference ?? (hardware.IsStock
                ? computed[maps[0].Id]
                : await Task.Run(() => PerformanceRunner.Run(vehicle, maps[0].Tune, cancellationToken: token), token));
            if (hardware != _computedHardware)
            {
                return; // Setup wurde inzwischen wieder geändert: Der neuere Lauf liefert das Ergebnis.
            }

            _reference = reference;
            _computed = computed;
            RefreshResults();
        }
        catch (OperationCanceledException)
        {
            // Fahrzeug gewechselt, während gerechnet wurde.
        }
        catch (AggregateException ex) when (ex.InnerExceptions.All(i => i is OperationCanceledException))
        {
            // Dasselbe, aus der parallelen Abfrage.
        }
    }

    private void RefreshResults()
    {
        var rows = MapItems
            .Where(i => _computed.ContainsKey(i.Map.Id))
            .Select(i => PerformanceRow.From(i.Title, i.Expectation, _computed[i.Map.Id].Evaluate(UseRollout), i.IsSelected));
        Comparison = _computed.Count > 0 && !_computedHardware.IsStock && _reference is { } reference
            ? [PerformanceRow.From("Serie ohne Umbau", "Bezug für alle Zeiten", reference.Evaluate(UseRollout), false), .. rows]
            : [.. rows];
        ComparisonNote = _computedHardware.IsStock ? string.Empty : $"Hardware-Setup: {HardwareSetupViewModel.Describe(_computedHardware)}";
        Runs.Clear();
        foreach (var (name, detail, samples) in _finished)
        {
            Runs.Add(PerformanceRow.From(name, detail, PerformanceTimer.Evaluate(samples, UseRollout), false));
        }

        OnPropertyChanged(nameof(HasRuns));
        UpdateTiles();
        ChartChanged?.Invoke();
    }

    private void UpdateTiles()
    {
        var result = CurveIsDriven || IsBusy ? _timer.Evaluate(UseRollout) : null;
        LastResult = result;
        var stock = _reference?.Evaluate(UseRollout);
        foreach (var tile in Tiles)
        {
            tile.Set(Pick(result, tile.Id), Pick(stock, tile.Id));
        }

        ClockText = (result?.Elapsed ?? 0).ToString("0.00", German);
    }

    private static double? Pick(PerformanceResult? result, string id) =>
        id == QuarterMileId ? result?.QuarterMileSeconds : result?[id];

    private void SetTarget(bool selected, double target)
    {
        if (selected && CanChoose)
        {
            TargetKmh = target;
        }
    }

    private void Show(string text, bool warning)
    {
        MessageIsWarning = warning;
        Message = text;
    }
}
