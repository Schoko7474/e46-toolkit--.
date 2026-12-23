using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Controls;
using TrackCore.App.Rendering;
using TrackCore.App.Services;
using TrackCore.Core.Tuning;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics;
using TrackCore.Simulator;
using TrackCore.Tuning;

namespace TrackCore.App.ViewModels;

/// <summary>Reglerstellung für einen Datenstand (wie <see cref="TunePresets.Adjust"/>).</summary>
public sealed record TuneSettings(
    string Name,
    double TorquePercent,
    double BoostOffsetHpa,
    double BoostMaxHpa,
    double RailOffsetBar,
    double RailMaxBar,
    double SmokeLambdaMin,
    double BoostLimitHpa,
    double TorqueTopPercent = 0)
{
    /// <summary>Reglerstellung des Seriendatenstands (E46 320cd).</summary>
    public static TuneSettings Stock { get; } = new("Eigene Einstellung (Simulator)", 0, 0, 2450, 0, 1600, 1.20, 2650);

    /// <summary>Datenstand, auf den die Regler wirken (Serie des Fahrzeugs).</summary>
    public TuneMap Baseline { get; init; } = TuneMap.Stock;

    /// <summary>Reglerstellung des Seriendatenstands eines Fahrzeugs.</summary>
    public static TuneSettings StockFor(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var t = vehicle.StockTune;
        return new TuneSettings(Stock.Name, 0, 0, t.BoostTarget.Max, 0, t.RailTarget.Max, t.SmokeLambdaMin, t.BoostLimitHpa) { Baseline = t };
    }

    public TuneMap Build(string? name = null) => TunePresets.Adjust(
        Baseline,
        name ?? Name,
        TorquePercent,
        BoostOffsetHpa,
        BoostMaxHpa,
        RailOffsetBar,
        RailMaxBar,
        SmokeLambdaMin,
        BoostLimitHpa,
        TorqueTopPercent);
}

/// <summary>Eine der vier mitgelieferten Test-Maps als Auswahlkachel.</summary>
public sealed partial class TestMapItemViewModel(TestMap map) : ViewModelBase
{
    public TestMap Map { get; } = map;

    public string Title => Map.Title;

    public string Expectation => Map.Expectation;

    public string Description => Map.Description;

    public string FileName => Map.FileName;

    public string VerdictText => Map.Verdict switch
    {
        TestMapVerdict.Passed => "Motorsicher",
        TestMapVerdict.PassedWithWarnings => "An der Grenze",
        _ => "Motorschaden",
    };

    public bool IsSafe => Map.Verdict == TestMapVerdict.Passed;

    public bool IsBorderline => Map.Verdict == TestMapVerdict.PassedWithWarnings;

    public bool IsDamaging => Map.Verdict == TestMapVerdict.Blocked;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

public sealed record BinFindingItem(string Text, BinFindingLevel Level)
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
        GaugeState.Danger => "Grenze erreicht",
        GaugeState.Warn => "Nahe an der Grenze",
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
/// Prüfstand im Simulator: Datenstände anpassen oder als .bin laden, prüfen, Checksummen korrigieren,
/// im virtuellen Prüfstand messen und gegen die Schadensgrenzen bewerten. Ein Schaden sperrt die
/// Datei dauerhaft für das echte Fahrzeug (Freigabeliste mit SHA-256).
/// </summary>
public sealed partial class DynoViewModel : PageViewModel
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private static readonly string[] LiveIds =
    [
        EngineModel.Rpm, EngineModel.Power, EngineModel.Torque, EngineModel.BoostActual, EngineModel.AtmosphericPressure,
        EngineModel.RailActual, EngineModel.ExhaustTemperature, EngineModel.Soot, EngineModel.Pedal, EngineModel.Speed,
        EngineModel.KnockRetard,
    ];

    /// <summary>Zeit je Messpunkt beim Zeichnen der Kurve.</summary>
    private static readonly TimeSpan RevealStep = TimeSpan.FromMilliseconds(140);

    private readonly AppState _state;
    private readonly VehicleSpec _vehicle;
    private readonly TuneMap _stock;
    private readonly TuneSettings _stockSettings;
    private readonly string _softwareIdent;
    private readonly DamageLimits _limits;
    private readonly DamageMonitor _liveMonitor;
    private IDisposable? _subscription;
    private bool _applyingPreset;
    private byte[]? _fileBytes;
    private BinAnalysis? _analysis;
    private Task<DynoResult>? _stockRun;
    private string? _liveSha;
    private string? _liveFileName;
    private DispatcherTimer? _revealTimer;
    private ApprovalRecord? _pendingApproval;
    private bool _mapsWritten;

    public DynoViewModel(AppState state)
        : base("Prüfstand", "Icon.Dyno")
    {
        _state = state;
        _vehicle = state.Vehicle;
        _stock = _vehicle.StockTune;
        _stockSettings = TuneSettings.StockFor(_vehicle);
        _softwareIdent = _vehicle.SimSoftwareIdent;
        _limits = DamageLimits.For(_vehicle);
        _liveMonitor = new DamageMonitor(_limits);
        TestMapItems = [.. TestMaps.For(_vehicle).Select(m => new TestMapItemViewModel(m))];
        var boostTop = Math.Ceiling(_stock.BoostTarget.Max / 100) * 100;
        var railTop = Math.Ceiling(_stock.RailTarget.Max / 100) * 100;
        BoostMaxRange = (boostTop - 250, boostTop + 750);
        var petrol = _vehicle.Engine.IsPetrol;
        RailMaxRange = petrol ? (railTop - 50, railTop + 50) : (railTop - 200, railTop + 300);
        RailOffsetMaximum = petrol ? 50 : 300;
        BoostLimitRange = (Math.Ceiling(_stock.BoostLimitHpa / 100) * 100 - 250, Math.Ceiling(_stock.BoostLimitHpa / 100) * 100 + 750);
        Limits = [.. _limits.ToList().Select(l => new LimitItem(
            l.Component,
            string.Create(German, $"{l.Quantity} > {l.Limit.ToString(l.Signal == DamageLimits.BoostRelSignal ? "0.00" : "0.#", German)} {l.Unit}"),
            l.Severity == DamageSeverity.Damage))];
        Tiles =
        [
            new DynoTileViewModel(EngineModel.Power, "Leistung", "PS", "0", null, null),
            new DynoTileViewModel(EngineModel.Torque, "Drehmoment", "Nm", "0", _limits.TorqueNm * 0.95, _limits.TorqueNm),
            new DynoTileViewModel(DamageLimits.BoostRelSignal, "Ladedruck rel.", "bar", "0.00", _limits.BoostRelBar * 0.94, _limits.BoostRelBar),
            new DynoTileViewModel(EngineModel.RailActual, _vehicle.Engine.IsUnitInjector ? "PD-Druck" : "Raildruck", "bar", "0", _limits.RailBar * 0.96, _limits.RailBar),
            new DynoTileViewModel(EngineModel.ExhaustTemperature, "Abgastemp.", "°C", "0", _limits.EgtC * 0.92, _limits.EgtC),
            petrol
                ? new DynoTileViewModel(EngineModel.KnockRetard, "Klopfregelung", "°KW", "0.0", _limits.KnockDegrees * 0.8, _limits.KnockDegrees)
                : new DynoTileViewModel(EngineModel.Soot, "Rauch", "1/m", "0.0", _limits.SootK * 0.8, _limits.SootK),
        ];
        ApplySettings(_stockSettings);
        SelectMap(TestMapItems[1], announce: false);
        SetMessage("„Claude Stage 1“ ist geladen. „Volllast-Messung starten“ – oder links eine andere Test-Map wählen.", false);
        Hardware = new HardwareSetupViewModel(state);
        _state.PropertyChanged += OnStateChanged;
    }

    /// <summary>Hardware-Setup (nur Simulator).</summary>
    public HardwareSetupViewModel Hardware { get; }

    /// <summary>Neues Messergebnis (für die Diagramme).</summary>
    public event Action? ResultChanged;

    /// <summary>Die vier mitgelieferten Test-Maps.</summary>
    public IReadOnlyList<TestMapItemViewModel> TestMapItems { get; }

    /// <summary>Gewählte Test-Map (null: eigene Einstellung oder eigene Datei).</summary>
    [ObservableProperty]
    public partial TestMapItemViewModel? SelectedMap { get; set; }

    /// <summary>Wo die Test-Maps als Datei liegen.</summary>
    public string MapsFolderText => $"Die Test-Maps liegen auch als .bin in {AppFolders.Get(AppFolders.Maps)}.";

    /// <summary>Für Tests: Kurve ohne Animation sofort komplett zeigen.</summary>
    public bool AnimateRun { get; set; } = true;

    public IReadOnlyList<LimitItem> Limits { get; }

    public IReadOnlyList<DynoTileViewModel> Tiles { get; }

    public DamageLimits DamageLimits => _limits;

    /// <summary>Fahrzeug, dessen Motor auf dem Prüfstand steht.</summary>
    public VehicleSpec Vehicle => _vehicle;

    public double BoostMaxMinimum => BoostMaxRange.Min;

    public double BoostMaxMaximum => BoostMaxRange.Max;

    public double RailMaxMinimum => RailMaxRange.Min;

    public double RailMaxMaximum => RailMaxRange.Max;

    public double BoostLimitMinimum => BoostLimitRange.Min;

    public double BoostLimitMaximum => BoostLimitRange.Max;

    public double LiveBrakeRpmMaximum => _stock.RevLimitRpm;

    /// <summary>Größter Raildruck-Aufschlag des Reglers (Benziner: kleiner Bereich um 150–200 bar).</summary>
    public double RailOffsetMaximum { get; }

    public double LambdaMinimum => _vehicle.Engine.IsPetrol ? 0.75 : 1.0;

    public double LambdaMaximum => _vehicle.Engine.IsPetrol ? 1.0 : 1.4;

    public string RailLabel => _vehicle.Engine.IsUnitInjector ? "PD-Einspritzdruck" : "Raildruck";

    public string RailOffsetLabel => $"{RailLabel}-Aufschlag";

    public string RailMaxLabel => $"{RailLabel}-Obergrenze";

    public string LambdaLabel => _vehicle.Engine.IsPetrol ? "Volllast-Gemisch λ (Bauteilschutz)" : "Rauchbegrenzer λ min";

    public string TorqueTopLabel => _vehicle.Engine.IsPetrol ? "Menge oben (4000–6000 1/min)" : "Menge oben (2500–4000 1/min)";

    private (double Min, double Max) BoostMaxRange { get; }

    private (double Min, double Max) RailMaxRange { get; }

    private (double Min, double Max) BoostLimitRange { get; }

    /// <summary>Beschreibung der Messung (Gang, Motor).</summary>
    public string MeasurementInfo => string.Create(
        German,
        $"Volllast-Stufenmessung {DynoRunner.StartRpm:0}–{DynoRunner.EndRpm(_vehicle):0} 1/min im {_vehicle.Drivetrain.DynoGear}. Gang (bis zur Abregeldrehzahl des Datenstands). Der simulierte {_vehicle.Engine.Code} ({_vehicle.ShortName}, Serie {_vehicle.Engine.PowerPs} PS / {_vehicle.Engine.TorqueNm} Nm) läuft mit dem Datenstand; ein Schadensmodell bewertet Lader, Einspritzanlage, {(_vehicle.Drivetrain.Automatic ? "Getriebe" : "Kupplung")} und Kolben.");

    [ObservableProperty]
    public partial double TorquePercent { get; set; }

    [ObservableProperty]
    public partial double TorqueTopPercent { get; set; }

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
    [NotifyPropertyChangedFor(nameof(IsMeasuring))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial DynoResult? Result { get; set; }

    /// <summary>Wie viele Messpunkte die Kurve schon zeigt (Animation während der Messung).</summary>
    [ObservableProperty]
    public partial int RevealCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDamage), nameof(IsMeasuring))]
    public partial bool IsAnimating { get; set; }

    /// <summary>Drehzahl für die 3D-Szene (Messlauf oder Live-Simulator).</summary>
    [ObservableProperty]
    public partial double SceneRpm { get; set; }

    /// <summary>Rollen-/Fahrgeschwindigkeit für die 3D-Szene.</summary>
    [ObservableProperty]
    public partial double SceneSpeedKmh { get; set; }

    /// <summary>3D-Szene: Prüfstand (true) oder Straße (false).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SceneOnRoad), nameof(SceneKind))]
    public partial bool SceneOnDyno { get; set; } = true;

    public CarScene SceneKind => SceneOnDyno ? CarScene.Dyno : CarScene.Road;

    /// <summary>3D-Modell (eingebaut oder importiert).</summary>
    public CarModelLibrary CarModels => _state.CarModels;

    /// <summary>Messung läuft oder Kurve wird noch gezeichnet.</summary>
    public bool IsMeasuring => IsRunning || IsAnimating;

    public bool SceneOnRoad
    {
        get => !SceneOnDyno;
        set => SceneOnDyno = !value;
    }

    [ObservableProperty]
    public partial string SceneText { get; set; } = "Steht · 0 km/h";

    [ObservableProperty]
    public partial DynoResult? StockResult { get; set; }

    [ObservableProperty]
    public partial string ResultSummary { get; set; } = "Noch keine Messung.";

    [ObservableProperty]
    public partial string? ResultDelta { get; set; }

    [ObservableProperty]
    public partial string? TopSpeedText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHardwareNote))]
    public partial string? HardwareNote { get; set; }

    public bool HasHardwareNote => HardwareNote is not null;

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

    public bool HasDamage => Result?.HasDamage == true && !IsAnimating;

    /// <summary>Punkte, die die Diagramme gerade zeigen.</summary>
    public IReadOnlyList<DynoPoint> VisiblePoints => Result is { } r ? r.Points.Take(Math.Clamp(RevealCount, 0, r.Points.Count)).ToList() : [];

    public bool HasLiveDamage => LiveDamage.Count > 0;

    public bool HasDiff => DiffLines.Count > 0;

    public bool HasDtc => DtcText is not null;

    public bool HasMessage => Message is not null;

    /// <summary>Datenstand, der gemessen bzw. exportiert wird.</summary>
    public TuneMap? CurrentTune => UsesFile ? _analysis?.Tune : CurrentSettings.Build();

    public TuneSettings CurrentSettings => new(
        TuneSettings.Stock.Name, TorquePercent, BoostOffset, BoostMax, RailOffset, RailMax, LambdaMin, BoostLimit, TorqueTopPercent) { Baseline = _stock };

    /// <summary>Dateiinhalt des aktuellen Datenstands (geladen oder aus den Reglern gebaut).</summary>
    public byte[]? CurrentBytes => UsesFile ? _fileBytes : CurrentTune is { } tune ? SimBin.Build(tune, null, _softwareIdent) : null;

    public string SuggestedFileName
    {
        get
        {
            if (UsesFile && FileName is { } name)
            {
                return FileModified ? Path.GetFileNameWithoutExtension(name) + "_cs.bin" : name;
            }

            return $"{TestMapItems[0].FileName.Split('_')[0]}_eigene_einstellung.bin";
        }
    }

    public string CurrentSha => CurrentBytes is { } bytes ? Convert.ToHexString(SHA256.HashData(bytes)) : string.Empty;

    private bool CanRun => !IsRunning && !IsAnimating && CurrentTune is not null && (!UsesFile || (_analysis?.CanTest == true && !ChecksumsWrong));

    /// <summary>Lädt eine Datei (vom Datei-Dialog der Ansicht).</summary>
    public void LoadFile(string name, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        LoadFileCore(name, data);
        SelectedMap = TestMapItems.FirstOrDefault(m => m.Map.BuildBin().AsSpan().SequenceEqual(data));
    }

    private void LoadFileCore(string name, byte[] data)
    {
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

    /// <summary>Eine der Test-Maps laden (wie eine .bin-Datei).</summary>
    [RelayCommand]
    private void SelectTestMap(TestMapItemViewModel? item)
    {
        if (item is not null)
        {
            SelectMap(item, announce: true);
        }
    }

    /// <summary>Regler auf Serie zurücksetzen.</summary>
    [RelayCommand]
    private void ResetSliders()
    {
        UseSliders();
        ApplySettings(_stockSettings);
        OnTuneChanged();
        SetMessage("Regler stehen wieder auf Serie.", false);
    }

    [RelayCommand]
    private void UseSliders()
    {
        SelectedMap = null;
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
        StopReveal();
        try
        {
            var sha = Convert.ToHexString(SHA256.HashData(bytes));
            var fileName = UsesFile && FileName is not null ? FileName : SuggestedFileName;
            _stockRun ??= Task.Run(() => DynoRunner.Run(_stock, _limits, vehicle: _vehicle));
            var hardware = _state.Hardware;
            var run = Task.Run(() => DynoRunner.Run(tune, _limits, vehicle: _vehicle, hardware: hardware));
            var stock = await _stockRun;
            var result = await run;

            // Freigaben gelten für das Serienfahrzeug: Mit umgebauter Hardware wird nichts eingetragen.
            var record = result.Hardware.IsStock ? _state.Approvals.Record(sha, fileName, result) : _state.Approvals.Get(sha);
            StockResult = stock;
            if (AnimateRun && result.Points.Count > 1)
            {
                _pendingApproval = record;
                IsAnimating = true;
                RevealCount = 1;
                Result = result;
                ResultSummary = "Messung läuft …";
                ResultDelta = null;
                TopSpeedText = null;
                HardwareNote = null;
                DamageItems = [];
                DtcText = null;
                UpdateRevealScene();
                ResultChanged?.Invoke();
                _revealTimer = new DispatcherTimer(RevealStep, DispatcherPriority.Normal, OnRevealTick);
                _revealTimer.Start();
                return;
            }

            RevealCount = result.Points.Count;
            Result = result;
            ShowResult(result, stock);
            ShowApproval(record);
            ResultChanged?.Invoke();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetMessage($"Freigabeliste konnte nicht gespeichert werden: {ex.Message}", true);
        }
        finally
        {
            IsRunning = false;
        }
    }

    private void OnRevealTick(object? sender, EventArgs e)
    {
        if (Result is not { } result)
        {
            StopReveal();
            return;
        }

        if (RevealCount < result.Points.Count)
        {
            RevealCount++;
            UpdateRevealScene();
            ResultChanged?.Invoke();
            return;
        }

        FinishReveal();
    }

    /// <summary>Animation beenden und das Ergebnis anzeigen.</summary>
    public void FinishReveal()
    {
        StopReveal();
        if (Result is not { } result)
        {
            return;
        }

        RevealCount = result.Points.Count;
        if (IsAnimating)
        {
            IsAnimating = false;
            if (StockResult is { } stock)
            {
                ShowResult(result, stock);
            }

            ShowApproval(_pendingApproval);
            _pendingApproval = null;
        }

        SceneSpeedKmh = 0;
        SceneRpm = 0;
        UpdateSceneText();
        RunCommand.NotifyCanExecuteChanged();
        ResultChanged?.Invoke();
    }

    private void StopReveal()
    {
        _revealTimer?.Stop();
        _revealTimer = null;
    }

    private void UpdateRevealScene()
    {
        if (Result is not { } result || RevealCount < 1)
        {
            return;
        }

        var point = result.Points[Math.Min(RevealCount, result.Points.Count) - 1];
        SceneRpm = point.Rpm;
        SceneSpeedKmh = EngineModel.SpeedKmhAt(_vehicle, point.Rpm, _vehicle.Drivetrain.DynoGear);
        ResultSummary = string.Create(German, $"Messung läuft … {point.Rpm:0} 1/min · {point.PowerPs:0} PS · {point.TorqueNm:0} Nm");
        UpdateSceneText();
    }

    private void UpdateSceneText() => SceneText = SceneSpeedKmh < 0.5
        ? "Steht · 0 km/h"
        : string.Create(German, $"{(SceneOnDyno ? "Rolle" : "Straße")} {SceneSpeedKmh:0} km/h · {SceneRpm:0} 1/min · {_vehicle.Drivetrain.DynoGear}. Gang");

    partial void OnSceneOnDynoChanged(bool value) => UpdateSceneText();

    partial void OnIsAnimatingChanged(bool value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnRevealCountChanged(int value) => OnPropertyChanged(nameof(VisiblePoints));
    // ---- Live ----

    /// <summary>Aktuellen Datenstand in den simulierten Motor laden und auf den Prüfstand stellen.</summary>
    [RelayCommand]
    private async Task ApplyLiveAsync(CancellationToken cancellationToken)
    {
        if (CurrentTune is not { } tune)
        {
            return;
        }

        if (_state.Simulator is null && !_state.IsLiveVehicle)
        {
            SetMessage("Simulator wird gestartet …", false);
            await _state.EnsureSimulatorAsync(cancellationToken);
            UpdateMode();
        }

        if (_state.Simulator is not { } sim)
        {
            SetMessage(_state.IsLiveVehicle
                ? "Live-Prüfstand geht nur im Simulator – am echten Fahrzeug wird nichts geladen."
                : "Simulator konnte nicht gestartet werden.", true);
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
            sim.Engine.Tune = _stock;
        }

        LivePedal = 0;
        LiveTuneName = _stock.Name;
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

    private void ApplySettings(TuneSettings s)
    {
        _applyingPreset = true;
        TorquePercent = s.TorquePercent;
        TorqueTopPercent = s.TorqueTopPercent;
        BoostOffset = s.BoostOffsetHpa;
        BoostMax = s.BoostMaxHpa;
        RailOffset = s.RailOffsetBar;
        RailMax = s.RailMaxBar;
        LambdaMin = s.SmokeLambdaMin;
        BoostLimit = s.BoostLimitHpa;
        _applyingPreset = false;
    }

    private void SelectMap(TestMapItemViewModel item, bool announce)
    {
        LoadFileCore(item.FileName, item.Map.BuildBin());
        SelectedMap = item;
        if (announce)
        {
            SetMessage($"Test-Map „{item.Title}“ geladen ({item.Expectation}). Jetzt „Volllast-Messung starten“.", false);
        }
    }

    partial void OnSelectedMapChanged(TestMapItemViewModel? value)
    {
        foreach (var item in TestMapItems)
        {
            item.IsSelected = ReferenceEquals(item, value);
        }
    }

    partial void OnTorquePercentChanged(double value) => OnSliderChanged();

    partial void OnTorqueTopPercentChanged(double value) => OnSliderChanged();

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
        WriteTestMapsOnce();
        _ = ShowStockCurveAsync();
    }

    /// <summary>Serienkurve vorab rechnen, damit das große Diagramm sofort die gestrichelte Referenz zeigt.</summary>
    public async Task ShowStockCurveAsync()
    {
        if (StockResult is not null)
        {
            return;
        }

        _stockRun ??= Task.Run(() => DynoRunner.Run(_stock, _limits, vehicle: _vehicle));
        var stock = await _stockRun;
        if (StockResult is null)
        {
            StockResult = stock;
            ResultChanged?.Invoke();
        }
    }

    public override void Shutdown()
    {
        Hardware.Dispose();
        _revealTimer?.Stop();
        _subscription?.Dispose();
        _subscription = null;
    }

    protected override void OnDeactivated()
    {
        _subscription?.Dispose();
        _subscription = null;

        // Seite verlassen: Fahrpedal los, der Simulator rollt aus.
        if (LivePedal > 0)
        {
            LivePedal = 0;
        }

        if (IsAnimating)
        {
            FinishReveal();
        }
    }

    private void WriteTestMapsOnce()
    {
        if (_mapsWritten)
        {
            return;
        }

        _mapsWritten = true;
        try
        {
            TestMaps.WriteTo(AppFolders.Get(AppFolders.Maps), _vehicle);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Test-Maps konnten nicht abgelegt werden", ex);
        }
    }

    private void OnSliderChanged()
    {
        if (_applyingPreset || UsesFile)
        {
            return;
        }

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
        _analysis = SimBin.Analyze(data, _softwareIdent);
        UsesFile = true;
        ChecksumsWrong = _analysis.IsSimulatorBin && !_analysis.ChecksumsOk;
        Findings = [.. _analysis.Findings.Select(f => new BinFindingItem(f.Text, f.Level))];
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

    private IReadOnlyList<string> BuildDiff(byte[] data)
    {
        var stock = SimBin.Build(_stock, null, _softwareIdent);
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
            : $"Fehlerspeicher des simulierten Motorsteuergeräts nach der Messung: {string.Join(", ", result.DtcCodes)}" + (result.LimpMode ? " · Notlauf aktiv" : string.Empty);
        var top = TopSpeed.From(_vehicle, result);
        TopSpeedText = string.Create(German, $"Höchstgeschwindigkeit (gerechnet): {top.Kmh:0} km/h im {top.Gear}. Gang{(top.Limited ? ", elektronisch begrenzt" : string.Empty)}");
        HardwareNote = result.Hardware.IsStock
            ? null
            : $"Gemessen mit Hardware-Setup: {HardwareSetupViewModel.Describe(result.Hardware)}. Nur für den Simulator, zählt nicht für die Freigabe des Datenstands.";
    }

    private void ShowApproval(ApprovalRecord? record)
    {
        IsBlocked = record?.Status == BinApproval.Blocked;
        IsPassed = record?.Status == BinApproval.PassedSimulation;
        ApprovalText = record?.Status switch
        {
            BinApproval.Blocked => "Für das Fahrzeug gesperrt",
            BinApproval.PassedSimulation => "Prüfstand bestanden",
            _ => "Noch nicht gemessen",
        };
        ApprovalDetail = record switch
        {
            { Status: BinApproval.Blocked } r => $"{r.Reason}. Die Sperre ist endgültig (SHA-256 {r.Sha256[..12]}…) – der Prüfstand gibt diese Datei nicht mehr frei. Erst eine geänderte Datei bekommt eine neue Chance.",
            { Status: BinApproval.PassedSimulation } r => $"{r.Reason}. Das gilt nur für das Motormodell und ist keine Freigabe für ein echtes Fahrzeug.",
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
            LiveTuneName = _stock.Name;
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
        if (!IsAnimating)
        {
            SceneRpm = rpm;
            SceneSpeedKmh = values.TryGetValue(EngineModel.Speed, out var speed) ? speed : 0;
            UpdateSceneText();
        }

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
            if (_liveSha is { } sha && _state.Hardware.IsStock)
            {
                try
                {
                    var record = _state.Approvals.Block(sha, _liveFileName ?? "Live-Datenstand", events, "Live-Prüfstand (Simulator)");
                    if (sha == CurrentSha)
                    {
                        ShowApproval(record);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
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
