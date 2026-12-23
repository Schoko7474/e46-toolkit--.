using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Core.Profiles;
using TrackCore.Diagnostics;

namespace TrackCore.App.ViewModels;

public sealed record IntervalOption(int Milliseconds, string Label);

/// <summary>Ein Messwert in der Auswahlliste und als Kachel.</summary>
public sealed partial class MeasurementItemViewModel(MeasurementDefinition definition) : ViewModelBase
{
    public MeasurementDefinition Definition { get; } = definition;

    public string Id => Definition.Id;

    public string Name => Definition.Name;

    public string Unit => Definition.Unit;

    public string Group => Definition.Group;

    public string EcuId => Definition.EcuId;

    public bool Unverified => !Definition.Verified;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial string ValueText { get; set; } = "–";

    [ObservableProperty]
    public partial string RangeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string? ErrorText { get; set; }

    public double? Minimum { get; private set; }

    public double? Maximum { get; private set; }

    public void Update(double value)
    {
        Minimum = Minimum is null ? value : Math.Min(Minimum.Value, value);
        Maximum = Maximum is null ? value : Math.Max(Maximum.Value, value);
        var format = "F" + Definition.Decimals.ToString(CultureInfo.InvariantCulture);
        var culture = CultureInfo.GetCultureInfo("de-DE");
        ValueText = value.ToString(format, culture);
        RangeText = $"min {Minimum.Value.ToString(format, culture)} · max {Maximum.Value.ToString(format, culture)}";
        HasError = false;
        ErrorText = null;
    }

    public void SetError(string error)
    {
        HasError = true;
        ErrorText = error;
        ValueText = "Fehler";
    }

    public void Reset()
    {
        Minimum = null;
        Maximum = null;
        ValueText = "–";
        RangeText = string.Empty;
        HasError = false;
        ErrorText = null;
    }
}

public sealed partial class LiveDataViewModel : PageViewModel
{
    private static readonly string[] CoreSelection =
        ["rpm", "boost_set", "boost_act", "rail_set", "rail_act", "maf_set", "maf_act", "coolant", "injq", "ubatt"];

    private readonly AppState _state;
    private IDisposable? _subscription;
    private CsvRecorder? _recorder;
    private bool _suppressRestart;

    public LiveDataViewModel(AppState state)
        : base("Live-Daten", "Icon.Chart")
    {
        _state = state;
        foreach (var m in state.Profile.Measurements)
        {
            var item = new MeasurementItemViewModel(m) { IsSelected = CoreSelection.Contains(m.Id) };
            item.PropertyChanged += OnItemChanged;
            Measurements.Add(item);
        }

        SelectedInterval = Intervals[0];
        _state.PropertyChanged += OnStateChanged;
        _state.Disconnecting += StopAsync;
    }

    /// <summary>Neue Messung auf dem UI-Thread (für die Diagramme).</summary>
    public event Action<LiveSample>? SampleReceived;

    /// <summary>Auswahl geändert oder Messung neu gestartet (Diagramme neu aufbauen).</summary>
    public event Action? ChartsReset;

    public ObservableCollection<MeasurementItemViewModel> Measurements { get; } = [];

    public IEnumerable<MeasurementItemViewModel> SelectedMeasurements => Measurements.Where(m => m.IsSelected);

    public IReadOnlyList<ChartDefinition> Charts => _state.Profile.Charts;

    public IReadOnlyList<IntervalOption> Intervals { get; } =
    [
        new(0, "So schnell wie möglich"),
        new(250, "alle 250 ms"),
        new(500, "alle 500 ms"),
        new(1000, "jede Sekunde"),
    ];

    public IReadOnlyList<int> Windows { get; } = [15, 30, 60, 120];

    public bool CanStart => _state.IsConnected && !IsRunning;

    public bool ShowUnverifiedWarning => _state.IsLiveVehicle && SelectedMeasurements.Any(m => m.Unverified);

    public bool ShowNotConnectedHint => !_state.IsConnected;

    /// <summary>Das verbundene Fahrzeug liefert keine Messwerte über die hinterlegten Abfragen.</summary>
    public bool HasNoMeasurements => Measurements.Count == 0;

    [ObservableProperty]
    public partial IntervalOption SelectedInterval { get; set; }

    [ObservableProperty]
    public partial int WindowSeconds { get; set; } = 30;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial bool IsRecording { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Bereit.";

    [ObservableProperty]
    public partial string? RecordingText { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [RelayCommand(CanExecute = nameof(CanStart))]
    public Task StartAsync()
    {
        var bus = _state.Bus;
        var selection = SelectedMeasurements.Select(m => m.Definition).ToList();
        if (bus is null || selection.Count == 0)
        {
            ErrorMessage = selection.Count == 0 ? "Bitte mindestens einen Messwert auswählen." : "Nicht verbunden.";
            return Task.CompletedTask;
        }

        ErrorMessage = null;
        foreach (var item in Measurements)
        {
            item.Reset();
        }

        ChartsReset?.Invoke();
        if (IsRecording)
        {
            OpenRecorder(selection);
        }

        var interval = TimeSpan.FromMilliseconds(SelectedInterval.Milliseconds);
        IsRunning = true;
        StatusText = "Messung läuft …";
        _subscription = _state.Hub.Subscribe(selection.Select(m => m.Id), OnSample, interval);
        return Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    public Task StopAsync()
    {
        if (_subscription is null)
        {
            return Task.CompletedTask;
        }

        _subscription.Dispose();
        _subscription = null;
        IsRunning = false;
        CloseRecorder();
        StatusText = "Gestoppt.";
        return Task.CompletedTask;
    }

    [RelayCommand]
    public void SelectAll() => SetSelection(_ => true);

    [RelayCommand]
    public void SelectNone() => SetSelection(_ => false);

    [RelayCommand]
    public void SelectCore() => SetSelection(m => CoreSelection.Contains(m.Id));

    partial void OnIsRecordingChanged(bool value)
    {
        if (!IsRunning)
        {
            RecordingText = value ? "Aufzeichnung startet mit der nächsten Messung." : null;
            return;
        }

        if (value)
        {
            OpenRecorder(SelectedMeasurements.Select(m => m.Definition).ToList());
        }
        else
        {
            CloseRecorder();
        }
    }

    private void OnSample(LiveSample sample)
    {
        foreach (var item in Measurements)
        {
            if (!item.IsSelected)
            {
                continue;
            }

            if (sample.Values.TryGetValue(item.Id, out var value))
            {
                item.Update(value);
            }
            else if (sample.Errors.TryGetValue(item.Id, out var error))
            {
                item.SetError(error);
            }
        }

        _recorder?.Write(sample);
        if (_recorder is not null)
        {
            RecordingText = $"Aufzeichnung: {_recorder.FilePath} ({_recorder.Rows} Zeilen)";
        }

        var rate = sample.CycleDuration.TotalSeconds > 0 ? 1 / sample.CycleDuration.TotalSeconds : 0;
        var stats = _state.Bus?.Statistics;
        StatusText = string.Create(
            CultureInfo.GetCultureInfo("de-DE"),
            $"Zyklus {sample.Cycle} · {sample.CycleDuration.TotalMilliseconds:0} ms ({rate:0.0} Hz) · Fehler {stats?.Errors ?? 0} · Wiederholungen {stats?.Retries ?? 0}");
        SampleReceived?.Invoke(sample);
    }

    private void SetSelection(Func<MeasurementItemViewModel, bool> predicate)
    {
        _suppressRestart = true;
        foreach (var item in Measurements)
        {
            item.IsSelected = predicate(item);
        }

        _suppressRestart = false;
        _ = SelectionChangedAsync();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MeasurementItemViewModel.IsSelected) && !_suppressRestart)
        {
            _ = SelectionChangedAsync();
        }
    }

    private async Task SelectionChangedAsync()
    {
        OnPropertyChanged(nameof(ShowUnverifiedWarning));
        if (IsRunning)
        {
            // Neue Auswahl: Abfrage mit den neuen Blöcken neu starten.
            await StopAsync();
            await StartAsync();
        }
        else
        {
            ChartsReset?.Invoke();
        }
    }

    private void OpenRecorder(IReadOnlyList<MeasurementDefinition> selection)
    {
        CloseRecorder();
        var folder = AppFolders.Get(AppFolders.Recordings);
        var mode = _state.IsSimulation ? "sim" : "fzg";
        var path = Path.Combine(folder, $"live_{mode}_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        _recorder = new CsvRecorder(path, selection);
        RecordingText = $"Aufzeichnung: {path}";
    }

    private void CloseRecorder()
    {
        if (_recorder is null)
        {
            return;
        }

        RecordingText = $"Gespeichert: {_recorder.FilePath} ({_recorder.Rows} Zeilen)";
        _recorder.Dispose();
        _recorder = null;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.Mode))
        {
            return;
        }

        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(ShowUnverifiedWarning));
        OnPropertyChanged(nameof(ShowNotConnectedHint));
        StartCommand.NotifyCanExecuteChanged();
    }
}
