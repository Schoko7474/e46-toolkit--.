using System.Diagnostics;

namespace TrackCore.Core.Transport;

/// <summary>
/// Thread-sichere Byte-Warteschlange mit asynchronem Lesen und Timeout.
/// Wird vom seriellen Transport (Empfangs-Thread) und vom Simulator genutzt.
/// </summary>
public sealed class ByteQueue
{
    private readonly Queue<byte> _queue = new();
    private readonly Lock _gate = new();
    private TaskCompletionSource _signal = NewSignal();

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _queue.Count;
            }
        }
    }

    public void Enqueue(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return;
        }

        TaskCompletionSource toRelease;
        lock (_gate)
        {
            foreach (var b in data)
            {
                _queue.Enqueue(b);
            }

            toRelease = _signal;
            _signal = NewSignal();
        }

        toRelease.TrySetResult();
    }

    public void Clear()
    {
        lock (_gate)
        {
            _queue.Clear();
        }
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (buffer.IsEmpty)
        {
            return 0;
        }

        var deadline = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            Task wait;
            lock (_gate)
            {
                if (_queue.Count > 0)
                {
                    var count = Math.Min(buffer.Length, _queue.Count);
                    var span = buffer.Span;
                    for (var i = 0; i < count; i++)
                    {
                        span[i] = _queue.Dequeue();
                    }

                    return count;
                }

                wait = _signal.Task;
            }

            var remainingTicks = deadline - Stopwatch.GetTimestamp();
            if (remainingTicks <= 0)
            {
                return 0;
            }

            var remaining = TimeSpan.FromSeconds((double)remainingTicks / Stopwatch.Frequency);
            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var delay = Task.Delay(remaining, delayCts.Token);
            var finished = await Task.WhenAny(wait, delay).ConfigureAwait(false);
            if (finished == wait)
            {
                await delayCts.CancelAsync().ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
