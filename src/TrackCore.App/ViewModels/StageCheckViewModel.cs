using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Core;
using TrackCore.Core.Profiles;
using TrackCore.Diagnostics;
using TrackCore.Simulator;

namespace TrackCore.App.ViewModels;

/// <summary>Kachel mit Soll, Ist und Abweichung einer geregelten Größe.</summary>
public sealed partial class StagePairTile(StageTopic topic, string setId, string actualId) : ObservableObject
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public StageTopic Topic { get; } = topic;

    public string SetId { get; } = setId;

    public string ActualId { get; } = actualId;

    public string Label { get; } = StageCheck.Name(topic);

    public string Unit { get; } = StageCheck.Unit(topic);

    /// <summary>Das Fahrzeug liefert Soll und Ist.</summary>
    public bool IsAvailable { get; set; } = true;

    [ObservableProperty]
    public partial string SetText { get; set; } = "–";

    [ObservableProperty]
    public partial string ActualText { get; set; } = "–";

    [ObservableProperty]
    public partial string StateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsDeviating { get; set; }

    /// <summary>Istwert liegt gerade innerhalb der Toleranz.</summary>
    [ObservableProperty]
    public partial bool IsOnTarget { get; set; }

    public void Reset()
    {
        (SetText, ActualText, IsDeviating, IsOnTarget) = ("–", "–", false, false);
        StateText = IsAvailable ? string.Empty : "nicht prüfbar";
    }

    public void Update(IReadOnlyDictionary<string, double> values, StageCheck check)
    {
        double? set = values.TryGetValue(SetId, out var s) ? s : null;
        double? actual = values.TryGetValue(ActualId, out var a) ? a : null;
        SetText = set?.ToString("0", German) ?? "–";
        ActualText = actual?.ToString("0", German) ?? "–";
        IsDeviating = check.IsActive(Topic);
        IsOnTarget = !IsDeviating && set is { } wanted && actual is { } measured && check.IsOnTarget(Topic, wanted, measured);
        StateText = set is null || actual is null
            ? IsAvailable ? "keine Werte" : "nicht prüfbar"
            : $"{(actual.Value - set.Value).ToString("+0;−0;±0", German)} {Unit}";
    }
}

/// <summary>Eine Zeile der Auswertung.</summary>
public sealed record StageRow(string Name, string Text, bool IsOk, bool IsDeviation)
{
    public bool IsOpen => !IsOk && !IsDeviation;
}

/// <summary>Ein Vorkommnis für die Liste.</summary>
public sealed record StageEventItem(string Text, bool IsSerious);

/// <summary>Ein Messpunkt für die Diagramme.</summary>
public readonly record struct StagePoint(double Seconds, double? BoostSet, double? BoostActual, double? RailSet, double? RailActual);

public enum StagePhase
{
    Idle,

    /// <summary>Fehlerspeicher wird vor der Fahrt gelesen.</summary>
    Preparing,

    Running,

    /// <summary>Fehlerspeicher wird nach der Fahrt gelesen, der Bericht entsteht.</summary>
    Finishing,

    Done,
}

/// <summary>
/// Live Stage-Check: Testfahrt nach dem Flashen. Vergleicht Soll- und Istwerte des Motors, meldet Abweichungen und neue
/// Fehlereinträge sofort und speichert am Ende Messprotokoll und Bericht. Am Fahrzeug werden nur Messwerte und Fehlercodes gelesen.
/// </summary>
public sealed partial class StageCheckViewModel : PageViewModel
{
    private const int DemoRuns = 2;
    private const double DemoRunSeconds = 13;

    /// <summary>
    /// So oft wird der Fehlerspeicher außerhalb der Volllast gelesen; nach einer Beschleunigung schon früher. Unter
    /// Volllast nie: Jede Anfrage kostet auf der K-Line einen Teil der Messrate.
    /// </summary>
    private const double FaultPollSeconds = 15;
    private const double FaultPollAfterPullSeconds = 4;
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly AppState _state;
    private readonly List<StagePoint> _points = [];
    private readonly CancellationTokenSource _shutdown = new();
    private readonly StageLimits _limits;
    private StageCheck _check;
    private IReadOnlyList<MeasurementDefinition> _columns = [];
    private IDisposable? _subscription;
    private CsvRecorder? _recorder;
    private FaultReadResult? _faultsBefore;
    private double _lastFaultPoll;
    private bool _pollingFaults;
    private bool _pullSincePoll;
    private string? _basePath;
    private string? _logProblem;
    private string _source = string.Empty;
    private DateTimeOffset _started;
    private double? _firstSample;
    private int _withoutEngine;
    private DispatcherTimer? _demoClock;
    private EngineModel? _demoEngine;
    private int _demoRun;
    private double _demoNext;
    private DemoStep _demoStep;

    private enum DemoStep
    {
        Standing,
        Accelerating,
        Braking,
    }

    public StageCheckViewModel(AppState state)
        : base("Live Stage-Check", "Icon.Service")
    {
        _state = state;
        _limits = StageLimits.For(state.Vehicle);
        _check = new StageCheck(state.Vehicle, _limits);
        PairTiles = [.. new StagePairTile[]
        {
            new(StageTopic.Boost, "boost_set", "boost_act"),
            new(StageTopic.Rail, "rail_set", "rail_act"),
            new(StageTopic.AirMass, "maf_set", "maf_act"),
        }.Where(t => StageCheck.TopicsFor(state.Vehicle).Contains(t.Topic))];
        RefreshSource();
        _state.PropertyChanged += OnStateChanged;
        _state.Disconnecting += OnDisconnectingAsync;
    }

    /// <summary>Diagramme neu zeichnen.</summary>
    public event Action? ChartChanged;

    public IReadOnlyList<StagePairTile> PairTiles { get; }

    public bool HasBoost => PairTiles.Any(t => t.Topic == StageTopic.Boost);

    public bool HasRail => PairTiles.Any(t => t.Topic == StageTopic.Rail);

    public bool HasCharts => HasBoost || HasRail;

    /// <summary>Messpunkte der Testfahrt für die Diagramme.</summary>
    public IReadOnlyList<StagePoint> Points => _points;

    /// <summary>Vorkommnisse der laufenden oder letzten Fahrt.</summary>
    public IReadOnlyList<StageEvent> StageEvents => _check.Events;

    public ObservableCollection<StageEventItem> Events { get; } = [];

    public bool HasEvents => Events.Count > 0;

    public ObservableCollection<StageRow> Rows { get; } = [];

    public string Intro => $"{_state.Vehicle.Name}: prüft nach dem Flashen auf einer Testfahrt, ob der Motor den Sollwerten der Stage folgt.";

    public static bool CanOpenFolders => SystemTools.IsAvailable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(IsBusy), nameof(IsDone), nameof(ShowLiveStart), nameof(ShowDemoStart), nameof(ShowConnect))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StartDemoCommand), nameof(StopCommand))]
    public partial StagePhase Phase { get; set; }

    public bool IsRunning => Phase == StagePhase.Running;

    public bool IsBusy => Phase is StagePhase.Preparing or StagePhase.Running or StagePhase.Finishing;

    public bool IsDone => Phase == StagePhase.Done;

    public bool ShowLiveStart => !IsBusy && _state.IsLiveVehicle;

    public bool ShowDemoStart => !IsBusy && !_state.IsLiveVehicle;

    public bool ShowConnect => !IsBusy && !_state.IsConnected;

    /// <summary>Große Zeile während der Fahrt: was gerade zu tun ist.</summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = "Noch keine Testfahrt.";

    [ObservableProperty]
    public partial string StatusDetail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsAlarm { get; set; }

    /// <summary>Genug Volllast gemessen und bisher keine Abweichung.</summary>
    [ObservableProperty]
    public partial bool IsGood { get; set; }

    [ObservableProperty]
    public partial string RpmText { get; set; } = "–";

    [ObservableProperty]
    public partial string PedalText { get; set; } = "–";

    [ObservableProperty]
    public partial string InjectionText { get; set; } = "–";

    [ObservableProperty]
    public partial string CoolantText { get; set; } = "–";

    [ObservableProperty]
    public partial bool IsCoolantHigh { get; set; }

    /// <summary>Betriebswarm und unter der Warnschwelle.</summary>
    [ObservableProperty]
    public partial bool IsCoolantGood { get; set; }

    /// <summary>Wann der Fehlerspeicher zuletzt gelesen wurde und mit welchem Ergebnis.</summary>
    [ObservableProperty]
    public partial string FaultStatus { get; set; } = "–";

    [ObservableProperty]
    public partial bool HasNewFaults { get; set; }

    /// <summary>Messdauer, Volllast und Messrate.</summary>
    [ObservableProperty]
    public partial string ProgressText { get; set; } = string.Empty;

    /// <summary>Was dieses Fahrzeug nicht liefert (leer: alles prüfbar).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCoverageNote))]
    public partial string CoverageNote { get; set; } = string.Empty;

    public bool HasCoverageNote => CoverageNote.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Headline), nameof(Detail), nameof(IsClean), nameof(IsDeviation), nameof(IsOpenVerdict))]
    public partial StageResult? Result { get; set; }

    public string Headline => Result?.Headline ?? string.Empty;

    public string Detail => Result?.Detail ?? string.Empty;

    public bool IsClean => Result?.Verdict == StageVerdict.Clean;

    public bool IsDeviation => Result?.Verdict is StageVerdict.Deviation or StageVerdict.LimpMode;

    public bool IsOpenVerdict => Result?.Verdict == StageVerdict.NotAssessable;

    [ObservableProperty]
    public partial string FaultNote { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LogText { get; set; } = string.Empty;

    /// <summary>Bericht der letzten Fahrt (null: nicht gespeichert).</summary>
    public string? ReportPath { get; private set; }

    public string? LogPath { get; private set; }

    /// <summary>Für Tests: Messungen kommen nur über <see cref="OnSample"/>, der Simulator läuft nicht nach der Uhr.</summary>
    internal bool ManualFeed { get; set; }

    [RelayCommand]
    private void OpenConnection() => _state.RequestNavigation<ConnectionViewModel>();

    [RelayCommand]
    private void OpenFaults() => _state.RequestNavigation<VehicleScanViewModel>(LiveProfiles.EngineId);

    [RelayCommand]
    private static void OpenLogFolder() => SystemTools.OpenFolder(AppFolders.Get(AppFolders.Logs));

    private bool CanStart() => !IsBusy && _state.IsLiveVehicle;

    private bool CanStartDemo() => !IsBusy && !_state.IsLiveVehicle;

    /// <summary>Testfahrt am verbundenen Fahrzeug.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        _source = _state.LastSession?.TransportName is { Length: > 0 } name ? $"Fahrzeug über {name}" : "Fahrzeug";
        await BeginAsync(TimeSpan.Zero);
    }

    /// <summary>Dieselbe Prüfung im Simulator: zwei Beschleunigungen, dann Auswertung.</summary>
    [RelayCommand(CanExecute = nameof(CanStartDemo))]
    private async Task StartDemoAsync()
    {
        if (!await _state.EnsureSimulatorAsync(_shutdown.Token) || _state.Simulator is not { } sim)
        {
            Status("Simulator nicht verfügbar", "Die Verbindung zum Fahrzeug trennen und erneut starten.", alarm: true);
            return;
        }

        sim.Body.StartEngine();
        sim.Engine.WarmUp();
        sim.Engine.PlaceAtStandstill();
        _source = $"Simulator, Datenstand „{sim.Engine.Tune.Name}“";
        await BeginAsync(TimeSpan.FromMilliseconds(100));
        if (Phase != StagePhase.Running)
        {
            return;
        }

        (_demoEngine, _demoRun, _demoStep) = (sim.Engine, 0, DemoStep.Standing);
        _demoNext = sim.Engine.Motion().Time + 1.5;
        if (!ManualFeed)
        {
            _demoClock ??= new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => DriveDemo());
            _demoClock.Start();
        }
    }

    /// <summary>Testfahrt beenden und auswerten.</summary>
    [RelayCommand(CanExecute = nameof(IsRunning))]
    private Task StopAsync() => FinishAsync(readFaults: true);

    public override void Shutdown()
    {
        StopMeasuring();
        _shutdown.Cancel();
        _state.PropertyChanged -= OnStateChanged;
        _state.Disconnecting -= OnDisconnectingAsync;
    }

    private async Task BeginAsync(TimeSpan interval)
    {
        Phase = StagePhase.Preparing;
        Status("Fehlerspeicher wird gelesen …", "Danach beginnt die Aufzeichnung.");
        _check = new StageCheck(_state.Vehicle, _limits);
        RefreshSource();
        _points.Clear();
        Events.Clear();
        Rows.Clear();
        OnPropertyChanged(nameof(HasEvents));
        (Result, FaultNote, LogText, ReportPath, LogPath, _logProblem) = (null, string.Empty, string.Empty, null, null, null);
        (_firstSample, _withoutEngine, _basePath) = (null, 0, null);
        (_lastFaultPoll, _pullSincePoll, FaultStatus, HasNewFaults) = (0, false, "–", false);
        ChartChanged?.Invoke();
        foreach (var tile in PairTiles)
        {
            tile.Reset();
        }

        _faultsBefore = await ReadFaultsAsync();
        if (Phase != StagePhase.Preparing || !_state.IsConnected)
        {
            // Während des Lesens getrennt oder Fahrzeug gewechselt.
            Phase = StagePhase.Idle;
            Status("Verbindung getrennt", "Neu verbinden und die Testfahrt noch einmal starten.", alarm: true);
            return;
        }

        FaultStatus = _faultsBefore switch
        {
            null => "nicht im Profil",
            { Ok: false } => "nicht lesbar",
            { Entries.Count: 0 } => "leer",
            { Entries.Count: var n } => $"{n} alte",
        };
        _started = DateTimeOffset.Now;
        OpenLog();
        Phase = StagePhase.Running;
        ShowWaiting(null);
        if (!ManualFeed)
        {
            _subscription = _state.Hub.Subscribe(_columns.Select(c => c.Id), OnSample, interval);
        }
    }

    /// <summary>Ein Abfragezyklus (auch von Tests aufgerufen).</summary>
    internal void OnSample(LiveSample sample)
    {
        if (Phase != StagePhase.Running)
        {
            return;
        }

        _firstSample ??= sample.Seconds;
        var local = sample with { Seconds = sample.Seconds - _firstSample.Value };
        var known = _check.Events.Count;
        _check.Feed(local);
        WriteLog(local);
        var v = local.Values;
        _points.Add(new StagePoint(local.Seconds, Get("boost_set"), Get("boost_act"), Get("rail_set"), Get("rail_act")));
        foreach (var tile in PairTiles)
        {
            tile.Update(v, _check);
        }

        RpmText = Get("rpm")?.ToString("0", German) ?? "–";
        PedalText = Get("pedal")?.ToString("0", German) ?? "–";
        InjectionText = Get("injq")?.ToString("0.0", German) ?? "–";
        CoolantText = Get("coolant")?.ToString("0", German) ?? "–";
        IsCoolantHigh = _check.IsActive(StageTopic.Coolant);
        IsCoolantGood = !IsCoolantHigh && Get("coolant") is { } temperature && temperature >= _limits.CoolantWarm && temperature < _limits.CoolantHigh;
        var rate = local.CycleDuration.TotalSeconds > 0 ? 1 / local.CycleDuration.TotalSeconds : 0;
        ProgressText = string.Create(German, $"{local.Seconds:0} s gemessen · {_check.FullLoadSeconds:0.0} s Volllast · {rate:0.0} Messungen je Sekunde");
        RefreshEvents(known);
        ShowState(local);
        ChartChanged?.Invoke();
        if (IsFaultPollDue(local.Seconds))
        {
            _ = PollFaultsAsync(local.Seconds);
        }

        double? Get(string id) => v.TryGetValue(id, out var value) ? value : null;
    }

    private bool IsFaultPollDue(double seconds)
    {
        _pullSincePoll |= _check.UnderLoad;
        return !_check.UnderLoad && !_pollingFaults && _faultsBefore is { Ok: true } &&
               seconds - _lastFaultPoll >= (_pullSincePoll ? FaultPollAfterPullSeconds : FaultPollSeconds);
    }

    /// <summary>
    /// Liest während der Fahrt nur die Fehlercodes des Motorsteuergeräts und meldet neue sofort. Klappt eine Abfrage
    /// nicht, bleibt es beim nächsten Versuch; die Auswertung liest am Ende ohnehin noch einmal.
    /// </summary>
    internal async Task PollFaultsAsync(double seconds)
    {
        var check = _check;
        (_pollingFaults, _lastFaultPoll, _pullSincePoll) = (true, seconds, false);
        try
        {
            var now = await ReadFaultsAsync(codesOnly: true);
            if (Phase != StagePhase.Running || !ReferenceEquals(check, _check) || StageCheck.NewFaults(_faultsBefore, now) is not { } news)
            {
                return;
            }

            var known = _check.Events.Count;
            if (_check.ReportFaults(news))
            {
                RefreshEvents(known);
                ShowNewFaults();
            }

            HasNewFaults = _check.NewFaultsSoFar.Count > 0;
            FaultStatus = HasNewFaults ? $"{_check.NewFaultsSoFar.Count} neu" : "nichts Neues";
        }
        finally
        {
            _pollingFaults = false;
        }
    }

    private void ShowNewFaults() =>
        Status("Vom Gas gehen", $"Neu im Fehlerspeicher des Motorsteuergeräts: {string.Join(", ", _check.NewFaultsSoFar)}. Sicher anhalten, Testfahrt beenden und die Ursache klären.", alarm: true);

    private void ShowState(LiveSample sample)
    {
        if (!sample.Values.ContainsKey("rpm"))
        {
            if (++_withoutEngine >= 5)
            {
                Status("Das Motorsteuergerät liefert keine Werte", sample.Errors.GetValueOrDefault("rpm") ?? "Zündung und Verbindung prüfen.", alarm: true);
            }

            return;
        }

        _withoutEngine = 0;
        var active = PairTiles.Select(t => t.Topic).Append(StageTopic.LimpMode).Append(StageTopic.Coolant)
            .Where(_check.IsActive)
            .Select(t => _check.Events.LastOrDefault(e => e.Topic == t))
            .OfType<StageEvent>()
            .Where(e => e.Severity != StageSeverity.Hint)
            .ToList();
        if (active.Count > 0)
        {
            Status("Vom Gas gehen", string.Join(". ", active.Select(e => e.Text)), alarm: true);
        }
        else if (_check.NewFaultsSoFar.Count > 0)
        {
            ShowNewFaults();
        }
        else if (_check.UnderLoad)
        {
            Status("Volllast", "Soll und Ist werden verglichen.", good: _check.HasEnoughData && !HasSeriousEvents);
        }
        else
        {
            ShowWaiting(sample.Values.TryGetValue("coolant", out var coolant) ? coolant : null);
        }
    }

    private bool HasSeriousEvents => _check.Events.Any(e => e.Severity != StageSeverity.Hint);

    private void ShowWaiting(double? coolant)
    {
        if (HasSeriousEvents)
        {
            Status("Abweichung aufgezeichnet", "Du kannst die Testfahrt beenden und die Auswertung ansehen.", alarm: true);
        }
        else if (_check.HasEnoughData)
        {
            Status("Genug gemessen, bisher keine Abweichung", "Du kannst die Testfahrt beenden oder weiter beschleunigen.", good: true);
        }
        else if (coolant < _limits.CoolantWarm)
        {
            Status("Motor erst warm fahren", $"Kühlmittel {coolant.Value.ToString("0", German)} °C. Bewertet wird ab {_limits.CoolantWarm.ToString("0", German)} °C.");
        }
        else
        {
            var rpm = Math.Ceiling(_limits.FullLoadRpmShare * _state.Vehicle.Engine.MaxRpm / 100) * 100;
            Status("Bereit für die Beschleunigung", $"Im 3. oder 4. Gang ab {rpm.ToString("0", German)} 1/min Vollgas geben und einige Sekunden halten.");
        }
    }

    private void Status(string text, string detail, bool alarm = false, bool good = false) =>
        (StatusText, StatusDetail, IsAlarm, IsGood) = (text, detail, alarm, good);

    /// <summary>Neue Einträge anhängen, laufende fortschreiben.</summary>
    private void RefreshEvents(int known)
    {
        for (var i = 0; i < _check.Events.Count; i++)
        {
            var entry = _check.Events[i];
            var item = new StageEventItem(StageReport.Describe(entry), entry.Severity != StageSeverity.Hint);
            if (i >= Events.Count)
            {
                Events.Add(item);
            }
            else if (Events[i] != item)
            {
                Events[i] = item;
            }
        }

        if (_check.Events.Count != known)
        {
            OnPropertyChanged(nameof(HasEvents));
        }
    }

    /// <summary>Ein Takt der Simulator-Fahrt: aufstellen, beschleunigen, bremsen (auch von Tests aufgerufen).</summary>
    internal void DriveDemo()
    {
        if (_demoEngine is not { } engine || Phase != StagePhase.Running)
        {
            _demoClock?.Stop();
            return;
        }

        var (time, speed, _) = engine.Motion();
        switch (_demoStep)
        {
            case DemoStep.Standing when time >= _demoNext:
                engine.Scenario = EngineScenario.Sprint;
                (_demoStep, _demoNext) = (DemoStep.Accelerating, time + DemoRunSeconds);
                break;

            case DemoStep.Accelerating when engine.Scenario != EngineScenario.Sprint:
                // Eine andere Bedienung (z. B. Zündung aus) hat die Fahrt beendet.
                _ = FinishAsync(readFaults: true);
                break;

            case DemoStep.Accelerating when time >= _demoNext:
                _state.Simulator?.Body.Halt();
                _demoRun++;
                (_demoStep, _demoNext) = (DemoStep.Braking, time + 12);
                break;

            case DemoStep.Braking when _demoRun >= DemoRuns && (speed < 60 || time >= _demoNext):
                _ = FinishAsync(readFaults: true);
                break;

            case DemoStep.Braking when _demoRun < DemoRuns && (speed < 0.5 || time >= _demoNext):
                (_demoStep, _demoNext) = (DemoStep.Standing, time + 1);
                break;
        }
    }

    private async Task FinishAsync(bool readFaults)
    {
        if (Phase != StagePhase.Running)
        {
            return;
        }

        Phase = StagePhase.Finishing;
        StopMeasuring();
        Status("Auswertung läuft …", "Der Fehlerspeicher wird noch einmal gelesen.");
        var after = readFaults ? await ReadFaultsAsync() : null;
        var news = StageCheck.NewFaults(_faultsBefore, after);
        FaultNote = news switch
        {
            null when _check.NewFaultsSoFar.Count > 0 => $"Während der Fahrt neu im Fehlerspeicher: {string.Join(", ", _check.NewFaultsSoFar)}. Am Ende ließ er sich nicht noch einmal lesen.",
            null when !readFaults => "Fehlerspeicher nicht verglichen: Die Verbindung wurde vorher getrennt.",
            null => $"Fehlerspeicher nicht verglichen: {(_faultsBefore is { Ok: true } ? after : _faultsBefore)?.Error ?? "Das Fahrzeugprofil kennt keinen."}",
            { Count: 0 } => "Kein neuer Eintrag im Fehlerspeicher des Motorsteuergeräts.",
            _ => $"Neu im Fehlerspeicher: {string.Join(", ", news)}",
        };
        var result = _check.Finish(news);
        SaveReport(result);
        RefreshEvents(-1);
        Rows.Clear();
        foreach (var c in result.Channels)
        {
            Rows.Add(new StageRow(StageCheck.Name(c.Topic), StageReport.Describe(c), c.State == StageState.Ok, c.State == StageState.Deviation));
        }

        var (coolantText, coolantState) = StageReport.DescribeCoolant(result, _limits);
        Rows.Add(new StageRow(StageCheck.Name(StageTopic.Coolant), coolantText, coolantState == StageState.Ok, coolantState == StageState.Deviation));

        Result = result;
        Status(result.Headline, string.Empty, alarm: result.Verdict is StageVerdict.Deviation or StageVerdict.LimpMode, good: result.Verdict == StageVerdict.Clean);
        Phase = StagePhase.Done;
        ChartChanged?.Invoke();
    }

    private void StopMeasuring()
    {
        _subscription?.Dispose();
        _subscription = null;
        _demoClock?.Stop();
        if (_demoEngine is not null)
        {
            _demoEngine = null;
            _state.Simulator?.Body.Halt();
        }

        _recorder?.Dispose();
        _recorder = null;
    }

    /// <summary>Fehlerspeicher des Motorsteuergeräts (nur lesen). null: das Profil kennt keinen.</summary>
    private async Task<FaultReadResult?> ReadFaultsAsync(bool codesOnly = false)
    {
        if (_state.Bus is not { } bus || _state.Profile.Ecus.FirstOrDefault(e => e.Id == LiveProfiles.EngineId) is not { Faults: not null } ecu)
        {
            return null;
        }

        try
        {
            return await new FaultMemoryService(bus, _state.Knowledge).ReadAsync(ecu, _shutdown.Token, codesOnly);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
            return new FaultReadResult(ecu, [], "Verbindung getrennt", DateTimeOffset.Now);
        }
    }

    private void OpenLog()
    {
        try
        {
            var name = $"stagecheck_{(_state.IsSimulation ? "sim" : "fzg")}_{_started.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}";
            _basePath = Path.Combine(AppFolders.Get(AppFolders.Logs), name);
            _recorder = new CsvRecorder(_basePath + ".csv", _columns);
            LogPath = _recorder.FilePath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFailed(ex);
        }
    }

    private void WriteLog(LiveSample sample)
    {
        try
        {
            _recorder?.Write(sample);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _recorder = null;
            LogFailed(ex);
        }
    }

    private void LogFailed(Exception ex)
    {
        AppLog.Error("Stage-Check: Log schreiben", ex);
        _logProblem = $"Das Log ließ sich nicht vollständig speichern: {ex.Message}";
    }

    private void SaveReport(StageResult result)
    {
        try
        {
            if (_basePath is null)
            {
                return;
            }

            var logName = LogPath is null ? null : Path.GetFileName(LogPath);
            var path = _basePath + ".txt";
            File.WriteAllText(path, StageReport.Create(result, _state.Vehicle, _source, _started, logName, FaultNote, TraceExport.AppVersion), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            ReportPath = path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFailed(ex);
        }
        finally
        {
            LogText = _logProblem ?? $"Gespeichert in {AppFolders.Get(AppFolders.Logs)}: {Path.GetFileName(ReportPath)} (Auswertung) und {Path.GetFileName(LogPath)} (alle Messwerte).";
        }
    }

    /// <summary>Welche Messwerte dieses Fahrzeug auf dieser Leitung liefert.</summary>
    private void RefreshSource()
    {
        _columns = [.. StageCheck.MeasurementIds
            .Select(id => _state.Profile.Measurements.FirstOrDefault(m => m.Id == id))
            .OfType<MeasurementDefinition>()
            .Where(m => !m.SimulatorOnly || !_state.IsLiveVehicle)];
        var ids = _columns.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        _check.SetAvailable(ids);
        foreach (var tile in PairTiles)
        {
            tile.IsAvailable = ids.Contains(tile.SetId) && ids.Contains(tile.ActualId);
        }

        var missing = PairTiles.Where(t => !t.IsAvailable).Select(t => t.Label).ToList();
        CoverageNote = missing.Count == 0
            ? string.Empty
            : $"Nicht prüfbar an diesem Fahrzeug: {string.Join(", ", missing)}. Dafür fehlen Soll- oder Istwert.";
    }

    private Task OnDisconnectingAsync() => FinishAsync(readFaults: false);

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.Mode))
        {
            return;
        }

        if (!IsBusy)
        {
            RefreshSource();
            foreach (var tile in PairTiles.Where(_ => Phase == StagePhase.Idle))
            {
                tile.Reset();
            }
        }

        OnPropertyChanged(nameof(ShowLiveStart));
        OnPropertyChanged(nameof(ShowDemoStart));
        OnPropertyChanged(nameof(ShowConnect));
        StartCommand.NotifyCanExecuteChanged();
        StartDemoCommand.NotifyCanExecuteChanged();
    }
}
