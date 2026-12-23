using TrackCore.Core.Transport;
using TrackCore.Protocols.Kwp;

namespace TrackCore.Protocols.Gateway;

/// <summary>
/// Leitungen, die keine K-Line sind (CAN-Adapter, Ethernet, KWP1281), hinter derselben Schnittstelle:
/// Der Diagnose-Bus schickt wie immer KWP-Telegramme, das Gateway übersetzt sie auf seine Leitung und
/// liefert die Antworten als KWP-Telegramme zurück. Policy, Nur-Lesen-Schutz und Mitschnitt bleiben dadurch
/// für alle Leitungen dieselben.
/// </summary>
public abstract class GatewayTransport : IKLineTransport
{
    private readonly Queue<byte> _rx = new();
    private byte _tester = 0xF1;
    private byte _target;

    public abstract string Name { get; }

    public virtual bool IsSimulated => false;

    public bool IsOpen { get; private set; }

    public LineSettings? CurrentSettings { get; private set; }

    public async Task OpenAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        if (!IsOpen)
        {
            await OpenCoreAsync(cancellationToken).ConfigureAwait(false);
            IsOpen = true;
        }

        CurrentSettings = settings;
    }

    public Task ConfigureAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        CurrentSettings = settings;
        return Task.CompletedTask;
    }

    public async Task CloseAsync()
    {
        if (IsOpen)
        {
            IsOpen = false;
            await CloseCoreAsync().ConfigureAwait(false);
        }

        CurrentSettings = null;
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        var message = KwpFrame.Decode(data.Span);
        _target = message.Target ?? 0;
        _tester = message.Source ?? 0xF1;
        await SendCoreAsync(_target, message.Data, cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (_rx.Count == 0)
        {
            var response = await ReceiveCoreAsync(_target, timeout, cancellationToken).ConfigureAwait(false);
            if (response is null)
            {
                return 0;
            }

            foreach (var b in KwpFrame.EncodeLong(_tester, _target, response))
            {
                _rx.Enqueue(b);
            }
        }

        var n = 0;
        while (n < buffer.Length && _rx.TryDequeue(out var value))
        {
            buffer.Span[n++] = value;
        }

        return n;
    }

    /// <summary>Reizung gibt es hier nicht: Das Gateway baut seine Verbindung selbst auf.</summary>
    public Task SendWakeupAsync(TimeSpan low, TimeSpan high, CancellationToken cancellationToken) => Task.CompletedTask;

    public void DiscardInput()
    {
        _rx.Clear();
        DiscardCore();
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
        await DisposeCoreAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    /// <summary>Leitung für Fahrzeuge ohne K-Line-Sitzung: keine Reizung, kein StartCommunication.</summary>
    public static LineSettings Line(string id, int responseTimeoutMs = 1000) => new()
    {
        Id = id,
        BaudRate = 115200,
        Sessionless = true,
        ResponseTimeoutMs = responseTimeoutMs,
        InterByteTimeoutMs = 100,
        MinRequestGapMs = 5,
    };

    protected abstract Task OpenCoreAsync(CancellationToken cancellationToken);

    protected abstract Task CloseCoreAsync();

    protected abstract Task SendCoreAsync(byte target, byte[] data, CancellationToken cancellationToken);

    /// <summary>Nächste Antwort des Steuergeräts (Dienst zuerst) oder null bei Zeitüberschreitung.</summary>
    protected abstract Task<byte[]?> ReceiveCoreAsync(byte target, TimeSpan timeout, CancellationToken cancellationToken);

    protected virtual void DiscardCore()
    {
    }

    protected virtual ValueTask DisposeCoreAsync() => ValueTask.CompletedTask;
}
