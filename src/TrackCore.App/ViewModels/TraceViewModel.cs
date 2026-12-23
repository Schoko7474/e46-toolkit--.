using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Core.Tracing;

namespace TrackCore.App.ViewModels;

/// <summary>Telegramm-Mitschnitt: alle gesendeten und empfangenen Bytes mit Zeitstempel.</summary>
public sealed partial class TraceViewModel : PageViewModel
{
    private const int MaxVisible = 3000;

    private readonly AppState _state;
    private readonly ConcurrentQueue<TraceEntry> _pending = new();
    private readonly DispatcherTimer _flushTimer;

    public TraceViewModel(AppState state)
        : base("Telegramme", "Icon.List")
    {
        _state = state;
        _state.Trace.EntryAdded += e => _pending.Enqueue(e);
        _flushTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => Flush());
        _flushTimer.Start();
    }

    public ObservableCollection<TraceEntry> Entries { get; } = [];

    public override void Shutdown() => _flushTimer.Stop();

    [ObservableProperty]
    public partial bool IsPaused { get; set; }

    [ObservableProperty]
    public partial string Filter { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    [ObservableProperty]
    public partial int TotalCount { get; set; }

    [RelayCommand]
    public void Clear()
    {
        _state.Trace.Clear();
        _pending.Clear();
        Entries.Clear();
        TotalCount = 0;
        StatusMessage = null;
    }

    [RelayCommand]
    public async Task ExportAsync()
    {
        try
        {
            StatusMessage = $"Gespeichert: {await TraceExport.SaveAllAsync(_state)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Speichern fehlgeschlagen: {ex.Message}";
        }
    }

    public void Flush()
    {
        if (IsPaused)
        {
            return;
        }

        var added = false;
        while (_pending.TryDequeue(out var entry))
        {
            TotalCount++;
            if (Matches(entry))
            {
                Entries.Add(entry);
                added = true;
            }
        }

        if (added)
        {
            while (Entries.Count > MaxVisible)
            {
                Entries.RemoveAt(0);
            }
        }
    }

    partial void OnFilterChanged(string value)
    {
        Entries.Clear();
        foreach (var entry in _state.Trace.Snapshot().Where(Matches).TakeLast(MaxVisible))
        {
            Entries.Add(entry);
        }
    }

    private bool Matches(TraceEntry entry) =>
        string.IsNullOrWhiteSpace(Filter) ||
        entry.Channel.Contains(Filter, StringComparison.OrdinalIgnoreCase) ||
        entry.HexData.Contains(Filter, StringComparison.OrdinalIgnoreCase) ||
        (entry.Note?.Contains(Filter, StringComparison.OrdinalIgnoreCase) ?? false);
}
