using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Rendering;
using TrackCore.App.Services;
using TrackCore.Core.Lighting;
using TrackCore.Core.Vehicles;

namespace TrackCore.App.ViewModels;

/// <summary>Eine Zelle im Lichtspiel-Raster: Leuchte an/aus in einem Schritt.</summary>
public sealed partial class LightCellViewModel(LightChannelInfo channel, IBrush onBrush, Action<LightCellViewModel> changed) : ViewModelBase
{
    private static readonly IBrush OffBrush = new SolidColorBrush(Color.Parse("#202A36"));

    public LightChannelInfo Channel { get; } = channel;

    public string Tip => Channel.Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Fill))]
    public partial bool IsOn { get; set; }

    public IBrush Fill => IsOn ? onBrush : OffBrush;

    partial void OnIsOnChanged(bool value) => changed(this);
}

/// <summary>Ein Schritt (Spalte) im Lichtspiel.</summary>
public sealed partial class LightStepViewModel : ViewModelBase
{
    public LightStepViewModel(int index, IReadOnlyList<LightCellViewModel> cells)
    {
        Index = index;
        Cells = cells;
    }

    public int Index { get; set; }

    public string Number => (Index + 1).ToString(CultureInfo.InvariantCulture);

    public IReadOnlyList<LightCellViewModel> Cells { get; }

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }

    public LightChannels Value => Cells.Where(c => c.IsOn).Aggregate(LightChannels.None, (acc, c) => acc | c.Channel.Channel);

    public void Renumber(int index)
    {
        Index = index;
        OnPropertyChanged(nameof(Number));
    }
}

/// <summary>
/// Lichtspiel-Editor (Show-Modus: BMW „BimmerLights“, VAG mit Coming/Leaving Home): Schritte × Leuchten,
/// einstellbarer Takt, Wiederholung, Vorlagen, Speichern als JSON. Abspielen live am 3D-Modell
/// über <see cref="Lights"/> – nur am virtuellen Fahrzeug.
/// </summary>
public sealed partial class LightShowViewModel : ViewModelBase
{
    private static readonly Dictionary<LightChannels, IBrush> Colors = new()
    {
        [LightChannels.LowBeamLeft] = Brush("#F4EFE2"),
        [LightChannels.LowBeamRight] = Brush("#F4EFE2"),
        [LightChannels.HighBeam] = Brush("#DCE7FF"),
        [LightChannels.AngelEyes] = Brush("#BFE3FF"),
        [LightChannels.IndicatorLeft] = Brush("#FFA21A"),
        [LightChannels.IndicatorRight] = Brush("#FFA21A"),
        [LightChannels.Fog] = Brush("#FFE58A"),
        [LightChannels.Tail] = Brush("#D9262C"),
        [LightChannels.Brake] = Brush("#FF4747"),
    };

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private readonly Action? _onPlay;
    private LightShow _playing = new();
    private int _currentStep = -1;
    private TimeSpan _offset;
    private bool _loading;

    public LightShowViewModel(VehicleSpec vehicle, Action? onPlay = null)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        _onPlay = onPlay;
        Channels = LightShow.ChannelsFor(vehicle);
        Title = vehicle.IsVag ? "VAG-Lichtspiel (Show-Modus)" : "BimmerLights (Show-Modus)";
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Render, (_, _) => Tick());
        Presets = LightShowPresets.For(vehicle);
        Load(Presets[0]);
        RefreshSaved();
    }

    public string Title { get; }

    public IReadOnlyList<LightChannelInfo> Channels { get; }

    public ObservableCollection<LightStepViewModel> Steps { get; } = [];

    public IReadOnlyList<LightShow> Presets { get; }

    public ObservableCollection<string> SavedShows { get; } = [];

    public string Folder => AppFolders.Get(AppFolders.LightShows);

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>Dauer eines Schritts in Millisekunden.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TempoText))]
    public partial double StepMs { get; set; } = 200;

    [ObservableProperty]
    public partial bool Loop { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayText))]
    public partial bool IsPlaying { get; set; }

    /// <summary>Leuchten für die 3D-Vorschau (null = normale Fahrzeugbeleuchtung).</summary>
    [ObservableProperty]
    public partial CarLights? Lights { get; set; }

    [ObservableProperty]
    public partial string? Message { get; set; }

    [ObservableProperty]
    public partial string? SelectedSaved { get; set; }

    public string PlayText => IsPlaying ? "Stopp" : "Abspielen";

    public string TempoText => string.Create(CultureInfo.GetCultureInfo("de-DE"), $"{StepMs:0} ms je Schritt ({60_000 / Math.Max(StepMs, 1):0} pro Minute)");

    public string StepCountText => $"{Steps.Count} Schritte";

    /// <summary>Aktuelles Lichtspiel aus dem Editor.</summary>
    public LightShow Current => new()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Lichtspiel" : Name.Trim(),
        StepMs = (int)Math.Round(Math.Clamp(StepMs, LightShow.MinStepMs, LightShow.MaxStepMs)),
        Loop = Loop,
        Steps = [.. Steps.Select(s => s.Value)],
    };

    public void Load(LightShow show)
    {
        ArgumentNullException.ThrowIfNull(show);
        Stop();
        _loading = true;
        try
        {
            Name = show.Name;
            StepMs = show.StepMs;
            Loop = show.Loop;
            Steps.Clear();
            foreach (var value in show.Steps)
            {
                Steps.Add(CreateStep(Steps.Count, value));
            }
        }
        finally
        {
            _loading = false;
        }

        OnPropertyChanged(nameof(StepCountText));
        Lights = null;
    }

    [RelayCommand]
    private void ApplyPreset(LightShow? preset)
    {
        if (preset is not null)
        {
            Load(preset);
            Message = $"Vorlage „{preset.Name}“ geladen – Zellen anklicken zum Ändern, dann „Abspielen“.";
        }
    }

    [RelayCommand]
    private void TogglePlay()
    {
        if (IsPlaying)
        {
            Stop();
        }
        else
        {
            Play();
        }
    }

    public void Play()
    {
        if (Steps.Count == 0)
        {
            return;
        }

        _playing = Current;
        _currentStep = -1;
        _offset = TimeSpan.Zero;
        _clock.Restart();
        IsPlaying = true;
        _onPlay?.Invoke();
        Tick();
        _timer.Start();
    }

    public void Stop()
    {
        _timer.Stop();
        _clock.Stop();
        IsPlaying = false;
        SetCurrent(-1);
        Lights = null;
    }

    /// <summary>Einen Schritt am Modell ansehen (beim Bearbeiten).</summary>
    [RelayCommand]
    private void PreviewStep(LightStepViewModel? step)
    {
        if (step is null)
        {
            return;
        }

        if (IsPlaying)
        {
            Stop();
        }

        SetCurrent(step.Index);
        Lights = ToCarLights(step.Value);
    }

    [RelayCommand]
    private void AddStep()
    {
        if (Steps.Count >= LightShow.MaxSteps)
        {
            Message = $"Höchstens {LightShow.MaxSteps} Schritte.";
            return;
        }

        // Neuer Schritt übernimmt den letzten – so lassen sich Muster schnell verlängern.
        Steps.Add(CreateStep(Steps.Count, Steps.Count > 0 ? Steps[^1].Value : LightChannels.None));
        OnPropertyChanged(nameof(StepCountText));
    }

    [RelayCommand]
    private void RemoveStep()
    {
        if (Steps.Count <= LightShow.MinSteps)
        {
            Message = $"Mindestens {LightShow.MinSteps} Schritte.";
            return;
        }

        Steps.RemoveAt(Steps.Count - 1);
        if (_currentStep >= Steps.Count)
        {
            SetCurrent(-1);
        }

        OnPropertyChanged(nameof(StepCountText));
    }

    [RelayCommand]
    private void Clear()
    {
        foreach (var cell in Steps.SelectMany(s => s.Cells))
        {
            cell.IsOn = false;
        }

        Lights = IsPlaying ? Lights : null;
    }

    [RelayCommand]
    private void Save()
    {
        try
        {
            var show = Current.Validated();
            var path = Path.Combine(Folder, FileNameFor(show.Name));
            File.WriteAllText(path, show.ToJson());
            RefreshSaved();
            SelectedSaved = Path.GetFileNameWithoutExtension(path);
            Message = $"Gespeichert: {path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            Message = "Speichern fehlgeschlagen: " + ex.Message;
        }
    }

    [RelayCommand]
    private void LoadSaved()
    {
        if (SelectedSaved is not { } name)
        {
            Message = "Erst ein gespeichertes Lichtspiel auswählen.";
            return;
        }

        LoadFile(Path.Combine(Folder, name + ".json"));
    }

    public void LoadFile(string path)
    {
        try
        {
            Load(LightShow.FromJson(File.ReadAllText(path)));
            Message = $"Geladen: {Path.GetFileName(path)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException)
        {
            Message = "Laden fehlgeschlagen: " + ex.Message;
        }
    }

    public static CarLights ToCarLights(LightChannels c) => new(
        c.HasFlag(LightChannels.AngelEyes),
        c.HasFlag(LightChannels.LowBeamLeft),
        c.HasFlag(LightChannels.LowBeamRight),
        c.HasFlag(LightChannels.HighBeam),
        c.HasFlag(LightChannels.IndicatorLeft),
        c.HasFlag(LightChannels.IndicatorRight),
        c.HasFlag(LightChannels.Tail),
        c.HasFlag(LightChannels.Brake),
        c.HasFlag(LightChannels.Fog),
        false);

    partial void OnStepMsChanged(double value)
    {
        if (IsPlaying && !_loading)
        {
            // Takt live ändern, ohne aus dem Tritt zu kommen: am aktuellen Schritt weiterzählen.
            _playing = Current;
            _offset = TimeSpan.FromMilliseconds(Math.Max(_currentStep, 0) * _playing.StepMs);
            _clock.Restart();
            _currentStep = -1;
        }
    }

    private void Tick()
    {
        if (!IsPlaying)
        {
            return;
        }

        var elapsed = _clock.Elapsed + _offset;
        if (_playing.IsFinished(elapsed))
        {
            Stop();
            Message = $"„{_playing.Name}“ fertig ({_playing.Duration.TotalSeconds:0.0} s).";
            return;
        }

        var step = _playing.StepAt(elapsed);
        if (step == _currentStep)
        {
            return;
        }

        SetCurrent(step);
        Lights = ToCarLights(step < Steps.Count ? Steps[step].Value : _playing.Steps[step]);
    }

    private void SetCurrent(int step)
    {
        if (_currentStep >= 0 && _currentStep < Steps.Count)
        {
            Steps[_currentStep].IsCurrent = false;
        }

        _currentStep = step;
        if (step >= 0 && step < Steps.Count)
        {
            Steps[step].IsCurrent = true;
        }
    }

    private LightStepViewModel CreateStep(int index, LightChannels value)
    {
        var cells = Channels.Select(ch => new LightCellViewModel(ch, Colors[ch.Channel], OnCellChanged) { IsOn = value.HasFlag(ch.Channel) }).ToList();
        return new LightStepViewModel(index, cells);
    }

    private void OnCellChanged(LightCellViewModel cell)
    {
        if (_loading || IsPlaying)
        {
            return;
        }

        // Beim Bearbeiten zeigt das Modell sofort den bearbeiteten Schritt.
        var step = Steps.FirstOrDefault(s => s.Cells.Contains(cell));
        if (step is not null)
        {
            SetCurrent(step.Index);
            Lights = ToCarLights(step.Value);
        }
    }

    private void RefreshSaved()
    {
        SavedShows.Clear();
        try
        {
            foreach (var file in Directory.GetFiles(Folder, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                SavedShows.Add(Path.GetFileNameWithoutExtension(file));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = ex.Message;
        }
    }

    private static string FileNameFor(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string([.. name.Select(c => invalid.Contains(c) ? '_' : c)]).Trim();
        return (clean.Length == 0 ? "lichtspiel" : clean) + ".json";
    }

    private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));
}
