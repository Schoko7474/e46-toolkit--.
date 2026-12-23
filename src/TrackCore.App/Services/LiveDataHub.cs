using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Threading;
using TrackCore.Core.Profiles;
using TrackCore.Diagnostics;

namespace TrackCore.App.Services;

/// <summary>
/// Eine gemeinsame Live-Datenabfrage für alle Seiten (Tacho, Live-Daten, Fehlerspeicher, Prüfstand).
/// Jede Seite meldet an, welche Messwerte sie braucht; der Hub fragt die Vereinigung mit einer
/// einzigen Schleife ab, damit sich die Seiten nicht gegenseitig den Bus wegnehmen.
/// Callbacks laufen immer auf dem UI-Thread.
/// </summary>
public sealed class LiveDataHub
{
    private readonly AppState _state;
    private readonly List<Subscription> _subscriptions = [];
    private readonly SemaphoreSlim _reconcile = new(1, 1);
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    // Beim Anlegen (UI-Thread) festgehalten; die Abfrageschleife läuft auf einem Pool-Thread.
    private readonly Dispatcher _ui = Dispatcher.UIThread;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private HashSet<string> _running = new(StringComparer.Ordinal);
    private TimeSpan _runningInterval;
    private int _cycle;

    public LiveDataHub(AppState state)
    {
        _state = state;
        _state.PropertyChanged += OnStateChanged;
        _state.Disconnecting += StopLoopAsync;
    }

    /// <summary>Letzte Werte je Messwert (auch von anderen Seiten angefordert).</summary>
    public IReadOnlyDictionary<string, double> Latest => _latest;

    public bool IsRunning => _loopTask is { IsCompleted: false };

    /// <summary>Für Tests: Anzahl der Neustarts der Abfrageschleife.</summary>
    internal int Restarts { get; private set; }

    private readonly Dictionary<string, double> _latest = new(StringComparer.Ordinal);

    /// <summary>Messwerte anfordern. Dispose beendet die Anforderung.</summary>
    public IDisposable Subscribe(IEnumerable<string> measurementIds, Action<LiveSample> onSample, TimeSpan? interval = null)
    {
        ArgumentNullException.ThrowIfNull(measurementIds);
        ArgumentNullException.ThrowIfNull(onSample);
        var subscription = new Subscription(this, [.. measurementIds.Distinct(StringComparer.Ordinal)], onSample, interval ?? TimeSpan.FromMilliseconds(100));
        _subscriptions.Add(subscription);
        _ = ReconcileAsync();
        return subscription;
    }

    /// <summary>Wartet, bis die Abfrage zum aktuellen Stand der Anforderungen passt (für Tests).</summary>
    internal Task SettleAsync() => ReconcileAsync();

    private void Unsubscribe(Subscription subscription)
    {
        if (_subscriptions.Remove(subscription))
        {
            _ = ReconcileAsync();
        }
    }

    private async Task ReconcileAsync()
    {
        await _reconcile.WaitAsync();
        try
        {
            var bus = _state.Bus;
            var wanted = new HashSet<string>(_subscriptions.SelectMany(s => s.Ids), StringComparer.Ordinal);
            var interval = _subscriptions.Count == 0 ? TimeSpan.Zero : _subscriptions.Min(s => s.Interval);
            if (bus is not null && IsRunning && wanted.SetEquals(_running) && interval == _runningInterval)
            {
                return;
            }

            await StopLoopCoreAsync();
            if (bus is null || wanted.Count == 0)
            {
                return;
            }

            var selection = wanted
                .Select(id => _state.Profile.Measurements.FirstOrDefault(m => m.Id == id))
                .OfType<MeasurementDefinition>()
                .ToList();
            if (selection.Count == 0)
            {
                return;
            }

            _running = wanted;
            _runningInterval = interval;
            Restarts++;
            var cts = new CancellationTokenSource();
            _loopCts = cts;
            var service = new LiveDataService(bus);
            _loopTask = Task.Run(async () =>
            {
                try
                {
                    await foreach (var sample in service.RunAsync(selection, interval, cts.Token))
                    {
                        // Durchgehende Zeitachse und Zyklen über Neustarts hinweg.
                        var stamped = sample with
                        {
                            Seconds = _clock.Elapsed.TotalSeconds,
                            Cycle = Interlocked.Increment(ref _cycle),
                        };
                        _ui.Post(() => Dispatch(stamped));
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
                {
                    // Verbindung wurde getrennt – die Seiten bekommen das über AppState.Mode mit.
                }
            });
        }
        finally
        {
            _reconcile.Release();
        }
    }

    private async Task StopLoopAsync()
    {
        await _reconcile.WaitAsync();
        try
        {
            await StopLoopCoreAsync();
        }
        finally
        {
            _reconcile.Release();
        }
    }

    private async Task StopLoopCoreAsync()
    {
        if (_loopCts is null)
        {
            return;
        }

        await _loopCts.CancelAsync();
        if (_loopTask is not null)
        {
            await _loopTask;
        }

        _loopCts.Dispose();
        _loopCts = null;
        _loopTask = null;
        _running = new HashSet<string>(StringComparer.Ordinal);
    }

    private void Dispatch(LiveSample sample)
    {
        foreach (var (id, value) in sample.Values)
        {
            _latest[id] = value;
        }

        foreach (var subscription in _subscriptions.ToList())
        {
            subscription.OnSample(sample);
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Mode))
        {
            _latest.Clear();
            _ = ReconcileAsync();
        }
    }

    private sealed class Subscription(LiveDataHub hub, IReadOnlyList<string> ids, Action<LiveSample> onSample, TimeSpan interval) : IDisposable
    {
        private bool _disposed;

        public IReadOnlyList<string> Ids { get; } = ids;

        public TimeSpan Interval { get; } = interval;

        public void OnSample(LiveSample sample)
        {
            if (!_disposed)
            {
                onSample(sample);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            hub.Unsubscribe(this);
        }
    }
}
