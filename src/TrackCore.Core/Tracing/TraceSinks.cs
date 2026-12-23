namespace TrackCore.Core.Tracing;

/// <summary>Empfänger für Trace-Einträge.</summary>
public interface ITraceSink
{
    void Write(TraceEntry entry);
}

public static class TraceSinkExtensions
{
    public static void Write(this ITraceSink sink, TraceKind kind, string channel, ReadOnlySpan<byte> data, string? note = null)
    {
        ArgumentNullException.ThrowIfNull(sink);
        sink.Write(new TraceEntry(DateTimeOffset.Now, kind, channel, data.ToArray(), note));
    }

    public static void Info(this ITraceSink sink, string channel, string note) =>
        sink.Write(TraceKind.Info, channel, ReadOnlySpan<byte>.Empty, note);

    public static void Warning(this ITraceSink sink, string channel, string note) =>
        sink.Write(TraceKind.Warning, channel, ReadOnlySpan<byte>.Empty, note);

    public static void Error(this ITraceSink sink, string channel, string note) =>
        sink.Write(TraceKind.Error, channel, ReadOnlySpan<byte>.Empty, note);
}

/// <summary>Verwirft alles.</summary>
public sealed class NullTraceSink : ITraceSink
{
    public static NullTraceSink Instance { get; } = new();

    public void Write(TraceEntry entry)
    {
    }
}

/// <summary>Ringpuffer der letzten N Einträge, z. B. für die Trace-Ansicht.</summary>
public sealed class TraceBuffer : ITraceSink
{
    private readonly Lock _gate = new();
    private readonly Queue<TraceEntry> _entries;

    public TraceBuffer(int capacity = 10_000)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
        _entries = new Queue<TraceEntry>(capacity);
    }

    public int Capacity { get; }

    /// <summary>Wird auf dem schreibenden Thread ausgelöst.</summary>
    public event Action<TraceEntry>? EntryAdded;

    public event Action? Cleared;

    public void Write(TraceEntry entry)
    {
        lock (_gate)
        {
            if (_entries.Count >= Capacity)
            {
                _entries.Dequeue();
            }

            _entries.Enqueue(entry);
        }

        EntryAdded?.Invoke(entry);
    }

    public IReadOnlyList<TraceEntry> Snapshot()
    {
        lock (_gate)
        {
            return [.. _entries];
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
        }

        Cleared?.Invoke();
    }
}

/// <summary>Verteilt Einträge an mehrere Empfänger.</summary>
public sealed class CompositeTraceSink(params ITraceSink[] sinks) : ITraceSink
{
    public void Write(TraceEntry entry)
    {
        foreach (var sink in sinks)
        {
            sink.Write(entry);
        }
    }
}

/// <summary>Schreibt den Mitschnitt zeilenweise in eine Textdatei.</summary>
public sealed class FileTraceSink : ITraceSink, IDisposable
{
    private readonly Lock _gate = new();
    private readonly StreamWriter _writer;

    public FileTraceSink(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _writer = new StreamWriter(path, append: true) { AutoFlush = true };
        FilePath = path;
    }

    public string FilePath { get; }

    public void Write(TraceEntry entry)
    {
        lock (_gate)
        {
            _writer.WriteLine(entry.ToString());
        }
    }

    public void Dispose() => _writer.Dispose();
}
