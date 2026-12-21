using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using E46.App.Controls;
using E46.App.Services;
using E46.Core.Tuning;
using E46.Diagnostics;
using E46.Simulator;
using E46.Tuning;

namespace E46.App.ViewModels;

/// <summary>Reglerstellung für einen Datenstand (wie <see cref="TunePresets.Adjust"/>).</summary>
public sealed record TuneSettings(
    string Name,
    double TorquePercent,
    double BoostOffsetHpa,
    double BoostMaxHpa,
    double RailOffsetBar,
    double RailMaxBar,
    double SmokeLambdaMin,
    double BoostLimitHpa)
{
    public TuneMap Build(string? name = null) => TunePresets.Adjust(
        TuneMap.Stock,
        name ?? Name,
        TorquePercent,
        BoostOffsetHpa,
        BoostMaxHpa,
        RailOffsetBar,
        RailMaxBar,
        SmokeLambdaMin,
        BoostLimitHpa);
}

public sealed record BinFindingItem(string Icon, string Text, BinFindingLevel Level)
{
    public bool IsError => Level == BinFindingLevel.Error;

    public bool IsWarning => Level == BinFindingLevel.Warning;

    public bool IsInfo => Level == BinFindingLevel.Info;
}

public sealed record DamageItem(string Headline, string Detail, bool IsDamage);

public sealed record LimitItem(string Component, string Text, bool IsDamage);

/// <summary>Live-Kachel am Prüfstand mit Zustand gegen die Schadensgrenze.</summary>
public sealed partial class DynoTileViewModel(string id, string label, string unit, string format, double? warnFrom, double? limit)
    : ViewModelBase
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public string Id { get; } = id;

    public string Label { get; } = label;

    public string Unit { get; } = unit;

    public string LimitText => limit is { } l ? "Grenze " + l.ToString(format, German) + " " + Unit : "keine Grenze";

    [ObservableProperty]
    public partial string ValueText { get; set; } = "–";

    [ObservableProperty]
    public partial GaugeState State { get; set; }

    public string StateText => State switch
    {
        GaugeState.Danger => "▲ GRENZE",
        GaugeState.Warn => "▲ NAHE GRENZE",
        _ => string.Empty,
    };

    public bool IsNormal => State == GaugeState.Normal;

    public bool IsWarning => State == GaugeState.Warn;

    public bool IsDanger => State == GaugeState.Danger;

    public void Set(double? value)
    {
        if (value is not { } v)
        {
            ValueText = "–";
            State = GaugeState.Normal;
            return;
        }

        ValueText = v.ToString(format, German);
        State = limit is { } l && v > l ? GaugeState.Danger
            : warnFrom is { } w && v > w ? GaugeState.Warn
            : GaugeState.Normal;
    }

    partial void OnStateChanged(GaugeState value)
    {
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(IsNormal));
        OnPropertyChanged(nameof(IsWarning));
        OnPropertyChanged(nameof(IsDanger));
    }
}

/// <summary>
/// Phase 4 (Simulator): Datenstände anpassen oder als .bin laden, prüfen, Checksummen korrigieren,
/// im virtuellen Prüfstand messen und gegen die Schadensgrenzen bewerten. Ein Schaden sperrt die
/// Datei dauerhaft für das echte Fahrzeug (Freigabeliste mit SHA-256).
/// </summary>
public sealed partial class DynoViewModel : PageViewModel
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private static readonly string[] LiveIds =
    [
        EngineModel.Rpm, EngineModel.Power, EngineModel.Torque, EngineModel.BoostActual, EngineModel.AtmosphericPressure,
        EngineModel.RailActual, EngineModel.ExhaustTemperature, EngineModel.Soot, EngineModel.Pedal,
    ];

    private readonly AppState _state;
    private readonly DamageLimits _limits = new();
    private readonly DamageMonitor _liveMonitor;
    private IDisposable? _subscription;
    private bool _applyingPreset;
    private byte[]? _fileBytes;
    private BinAnalysis? _analysis;
    private Task<DynoResult>? _stockRun;
    private string? _liveSha;
    private string? _liveFileName;

    public DynoViewModel(AppState state)
        : base("Prüfstand", "Icon.Dyno")
    {
        _state = state;
        _liveMonitor = new DamageMonitor(_limits);
        Presets =
        [
            new OptionItem<TuneSettings>(new TuneSettings(TuneMap.Stock.Name, 0, 0, 2450, 0, 1600, 1.20, 2650), "Serie"),
            new OptionItem<TuneSettings>(new TuneSettings(TunePresets.Stage1.Name, 14, 200, 2650, 0, 1600, 1.15, 2800), "Stage 1 (moderat)"),
            new OptionItem<TuneSettings>(new TuneSettings(TunePresets.TooAggressive.Name, 30, 620, 3060, 200, 1800, 1.05, 3300), "Zu aggressiv (Schadenstest)"),
        ];
        Limits = [.. _limits.ToList().Select(l => new LimitItem(
            l.Component,
            string.Create(German, $"{l.Quantity} > {l.Limit.ToString(l.Signal == DamageLimits.BoostRelSignal ? "0.00" : "0.#", German)} {l.Unit}"),
            l.Severity == DamageSeverity.Damage))];
        Tiles =
        [
            new DynoTileViewModel(EngineModel.Power, "Leistung", "PS", "0", null, null),
            new DynoTileViewModel(EngineModel.Torque, "Drehmoment", "Nm", "0", _limits.TorqueNm * 0.95, _limits.TorqueNm),
            new DynoTileViewModel(DamageLimits.BoostRelSignal, "Ladedruck rel.", "bar", "0.00", _limits.BoostRelBar * 0.94, _limits.BoostRelBar),
            new DynoTileViewModel(EngineModel.RailActual, "Raildruck", "bar", "0", _limits.RailBar * 0.96, _limits.RailBar),
            new DynoTileViewModel(EngineModel.ExhaustTemperature, "Abgastemp.", "°C", "0", _limits.EgtC * 0.92, _limits.EgtC),
            new DynoTileViewModel(EngineModel.Soot, "Rauch", "1/m", "0.0", _limits.SootK * 0.8, _limits.SootK),
        ];
        SelectedPreset = Presets[1];
        _state.PropertyChanged += OnStateChanged;
    }

    /// <summary>Neues Messergebnis (für die Diagramme).</summary>
    public event Action? ResultChanged;

    public IReadOnlyList<OptionItem<TuneSettings>> Presets { get; }

    public IReadOnlyList<LimitItem> Limits { get; }

    public IReadOnlyList<DynoTileViewModel> Tiles { get; }

    public DamageLimits DamageLimits => _limits;

    [ObservableProperty]
    public partial OptionItem<TuneSettings> SelectedPreset { get; set; }

    [ObservableProperty]
    public partial double TorquePercent { get; set; }

    [ObservableProperty]
    public partial double BoostOffset { get; set; }

    [ObservableProperty]
    public partial double BoostMax { get; set; }

    [ObservableProperty]
    public partial double RailOffset { get; set; }

    [ObservableProperty]
    public partial double RailMax { get; set; }

    [ObservableProperty]
    public partial double LambdaMin { get; set; }

    [ObservableProperty]
    public partial double BoostLimit { get; set; }

    [ObservableProperty]
    public partial bool IsCustom { get; set; }

    /// <summary>True: Datenstand aus geladener Datei, Regler sind gesperrt.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesSliders))]
    public partial bool UsesFile { get; set; }

    public bool UsesSliders => !UsesFile;

    [ObservableProperty]
    public partial string? FileName { get; set; }

    [ObservableProperty]
    public partial string FileInfo { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<BinFindingItem> Findings { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> DiffLines { get; set; } = [];

    [ObservableProperty]
    public partial bool ChecksumsWrong { get; set; }

    [ObservableProperty]
    public partial bool FileModified { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial DynoResult? Result { get; set; }

    [ObservableProperty]
    public partial DynoResult? StockResult { get; set; }

    [ObservableProperty]
    public partial string ResultSummary { get; set; } = "Noch keine Messung.";

    [ObservableProperty]
    public partial string? ResultDelta { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<DamageItem> DamageItems { get; set; } = [];

    [ObservableProperty]
    public partial string? DtcText { get; set; }

    [ObservableProperty]
    public partial string ApprovalText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ApprovalDetail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBlocked { get; set; }

    [ObservableProperty]
    public partial bool IsPassed { get; set; }

    [ObservableProperty]
    public partial string? Message { get; set; }

    [ObservableProperty]
    public partial bool MessageIsError { get; set; }

    // ---- Live-Betrieb im Simulator ----

    [ObservableProperty]
    public partial bool IsSimulation { get; set; }

    [ObservableProperty]
    public partial bool IsLiveVehicle { get; set; }

    [ObservableProperty]
    public partial bool LiveActive { get; set; }

    [ObservableProperty]
    public partial string LiveTuneName { get; set; } = "Serie";

    [ObservableProperty]
    public partial double LivePedal { get; set; }

    [ObservableProperty]
    public partial double LiveBrakeRpm { get; set; } = 2500;

    [ObservableProperty]
    public partial string LiveRpmText { get; set; } = "–";

    [ObservableProperty]
    public partial IReadOnlyList<DamageItem> LiveDamage { get; set; } = [];

    [ObservableProperty]
    public partial bool LiveHasDamage { get; set; }

    public bool HasResult => Result is not null;

    public bool HasDamage => Result?.HasDamage == true;

    public bool HasLiveDamage => LiveDamage.Count > 0;

    public bool HasDiff => DiffLines.Count > 0;

    public bool HasDtc => DtcText is not null;

    public bool HasMessage => Message is not null;

    /// <summary>Datenstand, der gemessen bzw. exportiert wird.</summary>
    public TuneMap? CurrentTune => UsesFile ? _analysis?.Tune : CurrentSettings.Build(IsCustom ? "Eigene Einstellung (Simulator)" : null);

    public TuneSettings CurrentSettings => new(
        SelectedPreset.Value.Name, TorquePercent, BoostOffset, BoostMax, RailOffset, RailMax, LambdaMin, BoostLimit);

    /// <summary>Dateiinhalt des aktuellen Datenstands (geladen oder aus den Reglern gebaut).</summary>
    public byte[]? CurrentBytes => UsesFile ? _fileBytes : CurrentTune is { } tune ? SimBin.Build(tune) : null;

    public string SuggestedFileName
    {
        get
        {
            if (UsesFile && FileName is { } name)
            {
                return FileModified ? Path.GetFileNameWithoutExtension(name) + "_cs.bin" : name;
            }

            string[] slugs = ["serie", "stage1", "aggressiv"];
            var index = Presets is null ? -1 : Presets.ToList().IndexOf(SelectedPreset);
            var label = IsCustom || index < 0 ? "eigene" : slugs[index];
            return $"m47tu_sim_{label}.bin";
        }
    }

    public string CurrentSha => CurrentBytes is { } bytes ? Convert.ToHexString(SHA256.HashData(bytes)) : string.Empty;

    private bool CanRun => !IsRunning && CurrentTune is not null && (!UsesFile || (_analysis?.CanTest == true && !ChecksumsWrong));

    /// <summary>Lädt eine Datei (vom Datei-Dialog der Ansicht).</summary>
    public void LoadFile(string name, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        FileName = name;
        FileModified = false;
        SetFile(data);
        SetMessage(
            _analysis!.CanTest
                ? ChecksumsWrong ? "Datei geladen – die Checksummen stimmen nicht. Erst korrigieren, dann messen." : "Datei geladen und geprüft. Jetzt „Volllast-Messung“ starten."
                : "Diese Datei lässt sich nicht testen – siehe Prüfergebnis.",
            !_analysis.CanTest || ChecksumsWrong);
    }

    /// <summary>Bytes für „Speichern unter“.</summary>
    public byte[]? GetExportBytes() => CurrentBytes;

    public void ReportSaved(string name)
    {
        if (UsesFile)
        {
            FileName = name;
            FileModified = false;
            UpdateFileInfo();
        }

        SetMessage($"Gespeichert: {name} (SHA-256 {CurrentSha[..12]}…).", false);
    }

    public void ReportError(string text) => SetMessage(text, true);

    [RelayCommand]
    private void UseSliders()
    {
        UsesFile = false;
        _fileBytes = null;
        _analysis = null;
        FileName = null;
        Findings = [];
        DiffLines = [];
        ChecksumsWrong = false;
        FileModified = false;
        OnTuneChanged();
    }

    [RelayCommand]
    private void CorrectChecksums()
    {
        if (_fileBytes is null || _analysis?.IsSimulatorBin != true)
        {
            return;
        }

        var copy = (byte[])_fileBytes.Clone();
        SimBin.CorrectChecksums(copy);
        FileModified = true;
        SetFile(copy);
        SetMessage("Checksummen neu berechnet (Bereichssumme, dann CRC32). Die Datei hat jetzt einen neuen SHA-256 – zum Behalten „Als .bin speichern“.", false);
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (CurrentTune is not { } tune || CurrentBytes is not { } bytes)
        {
            return;
        }

        IsRunning = true;
        SetMessage(null, false);
        try
        {
            var sha = Convert.ToHexString(SHA256.HashData(bytes));
            var fileName = UsesFile && FileName is not null ? FileName : SuggestedFileName;
            _stockRun ??= Task.Run(() => DynoRunner.Run(TuneMap.Stock, _limits));
            var run = Task.Run(() => DynoRunner.Run(tune, _limits));
            var stock = await _stockRun;
            var result = await run;
            StockResult = stock;
            Result = result;
            var record = _state.Approvals.Record(sha, fileName, result);
            ShowResult(result, stock);
            ShowApproval(record);
            ResultChanged?.Invoke();
        }
        catch (IOException ex)
        {
            SetMessage($"Freigabeliste konnte nicht gespeichert werden: {ex.Message}", true);
        }
        finally
        {
            IsRunning = false;
        }
    }

    // ---- Live ----

    /// <summary>Aktuellen Datenstand in den simulierten Motor laden und auf den Prüfstand stellen.</summary>
    [RelayCommand]
    private void ApplyLive()
    {
        if (_state.Simulator is not { } sim || CurrentTune is not { } tune)
        {
            return;
        }

        var engine = sim.Engine;
        engine.Tune = tune;
        sim.Body.StartEngine();
        TakeLiveControl(engine);
        _liveSha = CurrentSha;
        _liveFileName = UsesFile && FileName is not null ? FileName : SuggestedFileName;
        LiveTuneName = tune.Name;
        LiveActive = true;
        _liveMonitor.Reset();
        LiveDamage = [];
        LiveHasDamage = false;
        Resubscribe();
        SetMessage($"„{tune.Name}“ läuft jetzt im simulierten Motor auf dem Prüfstand. Fahrpedal hochziehen und Bremsdrehzahl verschieben.", false);
    }

    [RelayCommand]
    private void RestoreStockLive()
    {
        if (_state.Simulator is { } sim)
        {
            sim.Engine.ManualPedal = 0;
            sim.Engine.Tune = TuneMap.Stock;
        }

        LivePedal = 0;
        LiveTuneName = TuneMap.Stock.Name;
        _liveSha = null;
        _liveFileName = null;
        _liveMonitor.Reset();
        LiveDamage = [];
        LiveHasDamage = false;
        SetMessage("Simulator läuft wieder mit dem Seriendatenstand.", false);
    }

    [RelayCommand]
    private void SetLivePedal(string value) => LivePedal = double.Parse(value, CultureInfo.InvariantCulture);

    partial void OnLivePedalChanged(double value)
    {
        if (LiveActive && _state.Simulator is { } sim)
        {
            TakeLiveControl(sim.Engine);
        }
    }

    partial void OnLiveBrakeRpmChanged(double value)
    {
        if (LiveActive && _state.Simulator is { } sim)
        {
            TakeLiveControl(sim.Engine);
        }
    }

    /// <summary>Motor auf den Prüfstand stellen: 4. Gang, Bremse hält die Drehzahl, Pedal von dieser Seite.</summary>
    private void TakeLiveControl(EngineModel engine)
    {
        if (!engine.IsRunning)
        {
            return;
        }

        if (engine.Scenario != EngineScenario.Manual)
        {
            engine.Scenario = EngineScenario.Manual;
        }

        engine.Load = LoadMode.Dyno;
        engine.BrakeMode = DynoBrakeMode.Hold;
        engine.BrakeRpm = LiveBrakeRpm;
        engine.ManualPedal = LivePedal;
    }

    partial void OnLiveDamageChanged(IReadOnlyList<DamageItem> value) => OnPropertyChanged(nameof(HasLiveDamage));

    partial void OnSelectedPresetChanged(OptionItem<TuneSettings> value)
    {
        if (value is null)
        {
            return;
        }

        _applyingPreset = true;
        var s = value.Value;
        TorquePercent = s.TorquePercent;
        BoostOffset = s.BoostOffsetHpa;
        BoostMax = s.BoostMaxHpa;
        RailOffset = s.RailOffsetBar;
        RailMax = s.RailMaxBar;
        LambdaMin = s.SmokeLambdaMin;
        BoostLimit = s.BoostLimitHpa;
        _applyingPreset = false;
        IsCustom = false;
        OnTuneChanged();
    }

    partial void OnTorquePercentChanged(double value) => OnSliderChanged();

    partial void OnBoostOffsetChanged(double value) => OnSliderChanged();

    partial void OnBoostMaxChanged(double value) => OnSliderChanged();

    partial void OnRailOffsetChanged(double value) => OnSliderChanged();

    partial void OnRailMaxChanged(double value) => OnSliderChanged();

    partial void OnLambdaMinChanged(double value) => OnSliderChanged();

    partial void OnBoostLimitChanged(double value) => OnSliderChanged();

    partial void OnResultChanged(DynoResult? value)
    {
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(HasDamage));
    }

    partial void OnDiffLinesChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasDiff));

    partial void OnDtcTextChanged(string? value) => OnPropertyChanged(nameof(HasDtc));

    partial void OnMessageChanged(string? value) => OnPropertyChanged(nameof(HasMessage));

    partial void OnUsesFileChanged(bool value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnChecksumsWrongChanged(bool value) => RunCommand.NotifyCanExecuteChanged();

    protected override void OnActivated()
    {
        UpdateMode();
        Resubscribe();
    }

    protected override void OnDeactivated()
    {
        _subscription?.Dispose();
        _subscription = null;
    }

    private void OnSliderChanged()
    {
        if (_applyingPreset)
        {
            return;
        }

        IsCustom = true;
        OnTuneChanged();
    }

    private void OnTuneChanged()
    {
        OnPropertyChanged(nameof(CurrentTune));
        OnPropertyChanged(nameof(SuggestedFileName));
        RunCommand.NotifyCanExecuteChanged();
        ShowApproval(CurrentSha is { Length: > 0 } sha ? _state.Approvals.Get(sha) : null);
    }

    private void SetFile(byte[] data)
    {
        _fileBytes = data;
        _analysis = SimBin.Analyze(data);
        UsesFile = true;
        ChecksumsWrong = _analysis.IsSimulatorBin && !_analysis.ChecksumsOk;
        Findings = [.. _analysis.Findings.Select(f => new BinFindingItem(
            f.Level switch
            {
                BinFindingLevel.Error => "✕",
                BinFindingLevel.Warning => "▲",
                _ => "✓",
            },
            f.Text,
            f.Level))];
        DiffLines = _analysis.IsSimulatorBin ? BuildDiff(data) : [];
        UpdateFileInfo();
        OnTuneChanged();
    }

    private void UpdateFileInfo()
    {
        if (_analysis is not { } a)
        {
            FileInfo = string.Empty;
            return;
        }

        var parts = new List<string> { $"{a.Size:N0} Byte".Replace('\u00A0', '.'), $"SHA-256 {a.Sha256[..12]}…" };
        if (a.Ident is not null)
        {
            parts.Add($"Kennung {a.Ident}");
        }

        if (a.Description is { Length: > 0 } d)
        {
            parts.Add($"„{d}“");
        }

        if (FileModified)
        {
            parts.Add("geändert, nicht gespeichert");
        }

        FileInfo = string.Join(" · ", parts);
    }

    private static IReadOnlyList<string> BuildDiff(byte[] data)
    {
        var stock = SimBin.Build(TuneMap.Stock);
        var ranges = SimBin.Diff(stock, data);
        if (ranges.Count == 0)
        {
            return ["Identisch mit dem Seriendatenstand."];
        }

        var lines = new List<string>
        {
            $"{ranges.Sum(r => r.Length)} Byte in {ranges.Count} Bereichen abweichend von Serie:",
        };
        foreach (var group in ranges.GroupBy(r => SimBin.DescribeRegion(r.Start)))
        {
            var first = group.First().Start;
            var last = group.Last().Start + group.Last().Length - 1;
            lines.Add($"0x{first:X4}–0x{last:X4} {group.Key}: {group.Sum(r => r.Length)} Byte");
        }

        return lines;
    }

    private void ShowResult(DynoResult result, DynoResult stock)
    {
        ResultSummary = result.Summary;
        var dPs = result.PeakPower.PowerPs - stock.PeakPower.PowerPs;
        var dNm = result.PeakTorque.TorqueNm - stock.PeakTorque.TorqueNm;
        ResultDelta = string.Create(German, $"gegenüber Serie {dPs:+0;-0;±0} PS · {dNm:+0;-0;±0} Nm");
        DamageItems = [.. result.Events.Select(e => new DamageItem(e.Headline, e.Detail, e.Limit.Severity == DamageSeverity.Damage))];
        DtcText = result.DtcCodes.Count == 0
            ? null
            : $"Fehlerspeicher der simulierten DDE nach der Messung: {string.Join(", ", result.DtcCodes)}" + (result.LimpMode ? " · Notlauf aktiv" : string.Empty);
    }

    private void ShowApproval(ApprovalRecord? record)
    {
        IsBlocked = record?.Status == BinApproval.Blocked;
        IsPassed = record?.Status == BinApproval.PassedSimulation;
        ApprovalText = record?.Status switch
        {
            BinApproval.Blocked => "✕ FÜR DAS FAHRZEUG GESPERRT",
            BinApproval.PassedSimulation => "✓ PRÜFSTAND BESTANDEN",
            _ => "NOCH NICHT GEMESSEN",
        };
        ApprovalDetail = record switch
        {
            { Status: BinApproval.Blocked } r => $"{r.Reason}. Die Sperre ist endgültig (SHA-256 {r.Sha256[..12]}…) – der spätere Flasher verweigert diese Datei. Erst eine geänderte Datei bekommt eine neue Chance.",
            { Status: BinApproval.PassedSimulation } r => $"{r.Reason}. Das ist keine Flash-Freigabe – nur die Voraussetzung dafür.",
            _ => "Vor einer späteren Verwendung muss jeder Datenstand hier ohne Bauteilschaden durchlaufen.",
        };
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Mode))
        {
            UpdateMode();
            if (IsActive)
            {
                Resubscribe();
            }
        }
    }

    private void UpdateMode()
    {
        IsSimulation = _state.IsSimulation;
        IsLiveVehicle = _state.IsLiveVehicle;
        if (!IsSimulation)
        {
            LiveActive = false;
            LiveTuneName = TuneMap.Stock.Name;
        }
    }

    private void Resubscribe()
    {
        _subscription?.Dispose();
        _subscription = null;
        foreach (var tile in Tiles)
        {
            tile.Set(null);
        }

        if (IsActive && IsSimulation && LiveActive)
        {
            _subscription = _state.Hub.Subscribe(LiveIds, OnLiveSample, TimeSpan.FromMilliseconds(100));
        }
    }

    private void OnLiveSample(LiveSample sample)
    {
        var values = new Dictionary<string, double>(sample.Values, StringComparer.Ordinal);
        if (values.TryGetValue(EngineModel.BoostActual, out var boost) && values.TryGetValue(EngineModel.AtmosphericPressure, out var patm))
        {
            values[DamageLimits.BoostRelSignal] = (boost - patm) / 1000.0;
        }

        foreach (var tile in Tiles)
        {
            tile.Set(values.TryGetValue(tile.Id, out var v) ? v : null);
        }

        LiveRpmText = values.TryGetValue(EngineModel.Rpm, out var rpm) ? rpm.ToString("0", German) + " 1/min" : "–";
        var fresh = _liveMonitor.Check(values, sample.Seconds);
        if (fresh.Count == 0)
        {
            return;
        }

        var events = _liveMonitor.Events;
        LiveDamage = [.. events.Select(e => new DamageItem(e.Headline, e.Detail, e.Limit.Severity == DamageSeverity.Damage))];
        if (_liveMonitor.HasDamage && !LiveHasDamage)
        {
            LiveHasDamage = true;
            if (_liveSha is { } sha)
            {
                try
                {
                    var record = _state.Approvals.Block(sha, _liveFileName ?? "Live-Datenstand", events, "Live-Prüfstand (Simulator)");
                    if (sha == CurrentSha)
                    {
                        ShowApproval(record);
                    }
                }
                catch (IOException ex)
                {
                    SetMessage($"Sperre konnte nicht gespeichert werden: {ex.Message}", true);
                }
            }
        }
    }

    private void SetMessage(string? text, bool error)
    {
        Message = text;
        MessageIsError = error;
    }
}
