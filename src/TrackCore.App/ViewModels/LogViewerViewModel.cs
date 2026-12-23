using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Diagnostics;

namespace TrackCore.App.ViewModels;

/// <summary>Aufzeichnung in der Dateiliste.</summary>
public sealed record LogFileItem(string Path, string Name, string Detail);

/// <summary>Eine Kurve: Auswahl, Farbe, Wertebereich und Wert am Fadenkreuz (zugleich Legende).</summary>
public sealed partial class LogSeriesRow(RecordingSeries series, Action<LogSeriesRow, bool> toggle) : ViewModelBase
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public RecordingSeries Series { get; } = series;

    public string Name => Series.Name;

    public string RangeText => string.Create(German, $"{Format(Series.Min)} bis {Format(Series.Max)} {Series.Unit}").TrimEnd();

    /// <summary>Sollwerte werden gestrichelt gezeichnet.</summary>
    public bool IsSetpoint => Series.Name.Contains("Soll", StringComparison.Ordinal);

    public Avalonia.Collections.AvaloniaList<double>? Dash => IsSetpoint ? [2, 1.5] : null;

    /// <summary>Farbplatz (null = nicht gezeichnet). Eine Kurve behält ihre Farbe, solange sie sichtbar ist.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Swatch))]
    public partial int? Slot { get; internal set; }

    public IBrush Swatch => Slot is { } slot ? new SolidColorBrush(Color.Parse(LogViewerViewModel.Palette[slot])) : Brushes.Transparent;

    [ObservableProperty]
    public partial string CursorText { get; internal set; } = string.Empty;

    public bool IsVisible
    {
        get => Slot is not null;
        set
        {
            toggle(this, value);
            OnPropertyChanged();
        }
    }

    internal void RaiseVisible() => OnPropertyChanged(nameof(IsVisible));

    internal string Format(double value) => double.IsNaN(value)
        ? "–"
        : value.ToString(Math.Max(Math.Abs(Series.Min), Math.Abs(Series.Max)) < 50 ? "N1" : "N0", German);
}

/// <summary>
/// Grafischer Log-Viewer: öffnet Messfahrten (Stage-Check und Live-Daten) und legt beliebige Kurven übereinander.
/// Kurven mit verschiedenen Einheiten teilen sich eine Prozentachse über ihren eigenen Bereich, Soll und Ist derselben
/// Größe immer denselben Maßstab. So gibt es nie zwei Y-Achsen.
/// </summary>
public sealed partial class LogViewerViewModel : PageViewModel
{
    /// <summary>Farbplätze in fester Reihenfolge, auf der dunklen Fläche auch bei Farbfehlsichtigkeit unterscheidbar.</summary>
    internal static readonly string[] Palette = ["#3987E5", "#D95926", "#199E70", "#C98500", "#D55181", "#008300", "#9085E9", "#E66767"];

    private const int MaxFiles = 60;
    private static readonly string[] Defaults = ["Drehzahl", "Ladedruck Soll", "Ladedruck Ist", "Raildruck Soll", "Raildruck Ist", "Einspritzmenge"];
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly AppState _state;
    private IReadOnlyList<string> _wanted = [];

    public LogViewerViewModel(AppState state)
        : base("Log-Viewer", "Icon.Curve")
    {
        _state = state;
    }

    /// <summary>Andere Aufzeichnung oder andere Auswahl: neu zeichnen. true = ganze Fahrt zeigen.</summary>
    public event Action<bool>? PlotChanged;

    public ObservableCollection<LogFileItem> Files { get; } = [];

    public ObservableCollection<LogSeriesRow> Series { get; } = [];

    public IReadOnlyList<LogSeriesRow> VisibleSeries => [.. Series.Where(s => s.IsVisible)];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecording), nameof(RecordingTitle))]
    public partial RecordingFile? Recording { get; private set; }

    public bool HasRecording => Recording is not null;

    public string RecordingTitle => Recording is { } r
        ? string.Create(German, $"{Path.GetFileName(r.Path)} · {r.Duration:0.0} s · {r.Seconds.Count:N0} Messpunkte")
        : "Keine Aufzeichnung geöffnet";

    [ObservableProperty]
    public partial LogFileItem? SelectedFile { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; private set; }

    public bool HasMessage => Message is not null;

    public bool HasFiles => Files.Count > 0;

    public bool HasNoFiles => !HasFiles;

    /// <summary>Alle sichtbaren Kurven haben dieselbe Einheit: Die Achse zeigt echte Werte statt Prozent.</summary>
    public string? CommonUnit => VisibleSeries.Select(s => s.Series.Unit).Distinct().ToList() is [var unit] ? unit : null;

    public string AxisLabel => CommonUnit is { } unit
        ? (VisibleSeries.Count == 1 ? VisibleSeries[0].Series.Label : unit.Length == 0 ? "Wert" : $"[{unit}]")
        : "Anteil am eigenen Bereich [%]";

    /// <summary>Kurve, wie sie gezeichnet wird: Lücken entfernt, bei gemischten Einheiten auf den gemeinsamen Bereich ihrer Einheit bezogen.</summary>
    public (double[] Xs, double[] Ys) Curve(LogSeriesRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var recording = Recording ?? throw new InvalidOperationException("Keine Aufzeichnung geöffnet.");
        var (low, span) = (0.0, 100.0); // eine Einheit: echte Werte
        if (CommonUnit is null)
        {
            var group = VisibleSeries.Where(s => s.Series.Unit == row.Series.Unit).ToList();
            low = group.Min(s => s.Series.Min);
            span = group.Max(s => s.Series.Max) - low;
            span = span > 0 ? span : 1;
        }

        var xs = new List<double>();
        var ys = new List<double>();
        for (var i = 0; i < recording.Seconds.Count; i++)
        {
            if (double.IsFinite(row.Series.Values[i]))
            {
                xs.Add(recording.Seconds[i]);
                ys.Add((row.Series.Values[i] - low) / span * 100);
            }
        }

        return ([.. xs], [.. ys]);
    }

    /// <summary>Werte zum Zeitpunkt unter dem Fadenkreuz in die Legende schreiben. Gibt den Zeitpunkt der Messzeile zurück.</summary>
    public double? SetCursor(double? seconds)
    {
        if (Recording is not { } recording || seconds is not { } time)
        {
            foreach (var row in Series)
            {
                row.CursorText = string.Empty;
            }

            return null;
        }

        var index = recording.NearestRow(time);
        foreach (var row in Series)
        {
            row.CursorText = row.IsVisible ? $"{row.Format(row.Series.Values[index])} {row.Series.Unit}".TrimEnd() : string.Empty;
        }

        return recording.Seconds[index];
    }

    public async Task OpenAsync(string path)
    {
        Message = null;
        try
        {
            var recording = await Task.Run(() => RecordingFile.Load(path));
            Recording = recording;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            Message = $"{Path.GetFileName(path)} lässt sich nicht öffnen: {ex.Message}";
            return;
        }

        Series.Clear();
        foreach (var series in Recording.Series)
        {
            Series.Add(new LogSeriesRow(series, Toggle));
        }

        SelectDefaults();
        Changed(showAll: true);
    }

    [RelayCommand]
    public void RefreshFiles()
    {
        var selected = SelectedFile?.Path;
        var files = new[] { AppFolders.Logs, AppFolders.Recordings }
            .SelectMany(folder => new DirectoryInfo(AppFolders.Get(folder)).EnumerateFiles("*.csv"))
            .OrderByDescending(f => f.LastWriteTime)
            .Take(MaxFiles)
            .Select(f => new LogFileItem(
                f.FullName,
                f.Name.StartsWith("stagecheck", StringComparison.OrdinalIgnoreCase) ? "Live Stage-Check" : f.Name.StartsWith("live", StringComparison.OrdinalIgnoreCase) ? "Live-Daten" : f.Name,
                string.Create(German, $"{f.LastWriteTime:dd.MM.yyyy HH:mm} · {Math.Max(1, f.Length / 1024):N0} KB{(f.Name.Contains("_sim_", StringComparison.Ordinal) ? " · Simulator" : f.Name.Contains("_fzg_", StringComparison.Ordinal) ? " · Fahrzeug" : string.Empty)}")));
        Files.Clear();
        foreach (var file in files)
        {
            Files.Add(file);
        }

        SelectedFile = Files.FirstOrDefault(f => f.Path == selected);
        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(HasNoFiles));
    }

    [RelayCommand]
    public void ShowAll() => PlotChanged?.Invoke(true);

    [RelayCommand]
    public void OpenFolder() => SystemTools.OpenFolder(AppFolders.Get(AppFolders.Logs));

    protected override void OnActivated()
    {
        try
        {
            RefreshFiles();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = $"Die Aufzeichnungen lassen sich nicht auflisten: {ex.Message}";
        }

        if (_state.TakeArgument<IReadOnlyList<string>>() is { } ids)
        {
            // Aus der geführten Fehlersuche: genau die Kurven zeigen, um die es im Prüfplan geht.
            _wanted = [.. _state.Profile.Measurements.Where(m => ids.Contains(m.Id)).Select(m => m.Name)];
            SelectDefaults();
            Changed(showAll: true);
        }

        if (Recording is null && Files.Count > 0)
        {
            SelectedFile = Files[0];
        }
    }

    partial void OnSelectedFileChanged(LogFileItem? value)
    {
        if (value is not null && value.Path != Recording?.Path)
        {
            _ = OpenAsync(value.Path);
        }
    }

    private void SelectDefaults()
    {
        foreach (var row in Series)
        {
            row.Slot = null;
        }

        var matches = Series.Where(s => _wanted.Contains(s.Name)).ToList();
        if (matches.Count == 0)
        {
            matches = [.. Defaults.Select(d => Series.FirstOrDefault(s => s.Name.StartsWith(d, StringComparison.OrdinalIgnoreCase))).OfType<LogSeriesRow>()];
        }

        if (matches.Count == 0)
        {
            matches = [.. Series.Take(3)];
        }

        for (var i = 0; i < Math.Min(matches.Count, Palette.Length); i++)
        {
            matches[i].Slot = i;
        }
    }

    private void Toggle(LogSeriesRow row, bool visible)
    {
        if (visible == row.IsVisible)
        {
            return;
        }

        if (!visible)
        {
            row.Slot = null;
        }
        else if (Enumerable.Range(0, Palette.Length).Except(Series.Select(s => s.Slot).OfType<int>()).ToList() is [var free, ..])
        {
            row.Slot = free;
        }
        else
        {
            Message = $"Höchstens {Palette.Length} Kurven gleichzeitig, sonst sind sie nicht mehr zu unterscheiden. Erst eine andere abwählen.";
            return;
        }

        Message = null;
        row.CursorText = string.Empty;
        Changed(showAll: false);
    }

    private void Changed(bool showAll)
    {
        OnPropertyChanged(nameof(VisibleSeries));
        OnPropertyChanged(nameof(AxisLabel));
        foreach (var row in Series)
        {
            row.RaiseVisible();
        }

        PlotChanged?.Invoke(showAll);
    }
}
