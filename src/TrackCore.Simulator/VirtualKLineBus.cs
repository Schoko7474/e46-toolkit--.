using TrackCore.Core.Profiles;
using TrackCore.Core.Transport;
using TrackCore.Protocols;
using TrackCore.Protocols.Ds2;
using TrackCore.Protocols.Kwp;

namespace TrackCore.Simulator;

/// <summary>Zähler des Simulators (für Anzeige und Tests).</summary>
public sealed record SimulatorStatistics(long FramesReceived, long Responses, long Dropped, long Corrupted, long Ignored);

/// <summary>
/// Virtuelle K-Line mit simulierten Steuergeräten. Verhält sich auf Byte-Ebene wie das echte
/// Kabel: Echo, Baudrate/Parität müssen zum Steuergerät passen, KWP braucht eine Reizung,
/// Antworten kommen mit Verzögerung und können gezielt gestört werden.
/// </summary>
public sealed class VirtualKLineBus : IKLineTransport
{
    private readonly ByteQueue _rx = new();
    private readonly List<byte> _txBuffer = [];
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _responder = new(1, 1);
    private readonly Random _random;
    private readonly SimulatorOptions _options;
    private readonly TimeProvider _time;
    private LineSettings? _line;
    private bool _open;
    private long _framesReceived;
    private long _responses;
    private long _dropped;
    private long _corrupted;
    private long _ignored;

    public VirtualKLineBus(IReadOnlyList<VirtualEcu> ecus, EngineModel engine, BodyModel body, SimulatorOptions options, TimeProvider? time = null)
    {
        Ecus = ecus ?? throw new ArgumentNullException(nameof(ecus));
        Engine = engine ?? throw new ArgumentNullException(nameof(engine));
        Body = body ?? throw new ArgumentNullException(nameof(body));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _time = time ?? TimeProvider.System;
        _random = new Random(options.Seed + 1);
    }

    public string Name => $"Simulator (virtueller {Engine.Vehicle.ShortName})";

    public bool IsSimulated => true;

    public bool IsOpen => _open;

    public LineSettings? CurrentSettings => _line;

    public IReadOnlyList<VirtualEcu> Ecus { get; }

    public EngineModel Engine { get; }

    /// <summary>Karosserie: Zündung, ZV, Licht, Blinker, Kombi, Codierdaten.</summary>
    public BodyModel Body { get; }

    /// <summary>Werkstattdaten: Kilometerstände/FIN je Steuergerät, Wartungsanzeige, Batterie.</summary>
    public ServiceModel Service { get; init; } = null!;

    public SimulatorFaults Faults { get; } = new();

    public SimulatorStatistics Statistics => new(
        Interlocked.Read(ref _framesReceived),
        Interlocked.Read(ref _responses),
        Interlocked.Read(ref _dropped),
        Interlocked.Read(ref _corrupted),
        Interlocked.Read(ref _ignored));

    public Task OpenAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_gate)
        {
            _line = settings;
            _open = true;
            _txBuffer.Clear();
        }

        _rx.Clear();
        return Task.CompletedTask;
    }

    public Task ConfigureAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_gate)
        {
            EnsureOpen();
            _line = settings;
            _txBuffer.Clear();
        }

        _rx.Clear();
        return Task.CompletedTask;
    }

    public Task CloseAsync()
    {
        lock (_gate)
        {
            _open = false;
            _line = null;
            _txBuffer.Clear();
        }

        _rx.Clear();
        return Task.CompletedTask;
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        LineSettings line;
        lock (_gate)
        {
            EnsureOpen();
            line = _line!;
        }

        if (Faults.CableDisconnected || data.IsEmpty)
        {
            return;
        }

        if (_options.SimulateWireTiming)
        {
            await Task.Delay(WireTime(line, data.Length), cancellationToken).ConfigureAwait(false);
        }

        if (Faults.EchoEnabled)
        {
            _rx.Enqueue(data.Span);
        }

        List<byte[]> frames;
        lock (_gate)
        {
            _txBuffer.AddRange(data.Span);
            frames = ExtractFrames(line);
        }

        foreach (var frame in frames)
        {
            Interlocked.Increment(ref _framesReceived);
            _ = Task.Run(() => DeliverAsync(frame, line), CancellationToken.None);
        }
    }

    public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken) =>
        _rx.ReadAsync(buffer, timeout, cancellationToken);

    public async Task SendWakeupAsync(TimeSpan low, TimeSpan high, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            EnsureOpen();
        }

        await Task.Delay(low + high, cancellationToken).ConfigureAwait(false);
        if (Faults.CableDisconnected)
        {
            return;
        }

        var now = _time.GetTimestamp();
        foreach (var ecu in Ecus)
        {
            ecu.OnWakeup(now);
        }

        lock (_gate)
        {
            _txBuffer.Clear();
        }

        _rx.Clear();
    }

    public void DiscardInput() => _rx.Clear();

    public ValueTask DisposeAsync()
    {
        _responder.Dispose();
        return ValueTask.CompletedTask;
    }

    private static TimeSpan WireTime(LineSettings line, int bytes) => TimeSpan.FromMilliseconds(line.ByteTimeMs * bytes);

    private void EnsureOpen()
    {
        if (!_open)
        {
            throw new InvalidOperationException("Simulator ist nicht verbunden.");
        }
    }

    private EcuProtocol? WireProtocol(LineSettings line)
    {
        foreach (var ecu in Ecus)
        {
            if (ecu.Line.IsSameWire(line))
            {
                return ecu.Definition.Protocol;
            }
        }

        return null;
    }

    private List<byte[]> ExtractFrames(LineSettings line)
    {
        var frames = new List<byte[]>();
        var protocol = WireProtocol(line);
        if (protocol is null)
        {
            // Kein Steuergerät versteht diese Baudrate/Parität.
            _txBuffer.Clear();
            return frames;
        }

        while (_txBuffer.Count > 0)
        {
            int total;
            if (protocol == EcuProtocol.Ds2)
            {
                if (_txBuffer.Count < 2)
                {
                    break;
                }

                total = _txBuffer[1];
                if (total < Ds2Frame.Overhead)
                {
                    _txBuffer.Clear();
                    break;
                }
            }
            else
            {
                var after = KwpFrame.HeaderBytesAfterFormat(_txBuffer[0]);
                if (_txBuffer.Count < 1 + after)
                {
                    break;
                }

                total = KwpFrame.TotalLength(_txBuffer.ToArray());
            }

            if (_txBuffer.Count < total)
            {
                break;
            }

            frames.Add([.. _txBuffer.GetRange(0, total)]);
            _txBuffer.RemoveRange(0, total);
        }

        return frames;
    }

    private async Task DeliverAsync(byte[] frame, LineSettings line)
    {
        await _responder.WaitAsync().ConfigureAwait(false);
        try
        {
            var protocol = WireProtocol(line);
            byte target;
            byte tester = 0xF1;
            byte[] request;
            try
            {
                if (protocol == EcuProtocol.Ds2)
                {
                    var message = Ds2Frame.Decode(frame);
                    target = message.Address;
                    request = message.Data;
                }
                else
                {
                    var message = KwpFrame.Decode(frame);
                    if (message.Target is null || message.Source is null)
                    {
                        Interlocked.Increment(ref _ignored);
                        return;
                    }

                    target = message.Target.Value;
                    tester = message.Source.Value;
                    request = message.Data;
                }
            }
            catch (DiagnosticException)
            {
                Interlocked.Increment(ref _ignored); // fehlerhafte Telegramme ignoriert ein Steuergerät
                return;
            }

            var ecu = Ecus.FirstOrDefault(e => e.Definition.Address == target && e.Line.IsSameWire(line));
            if (ecu is null || request.Length == 0)
            {
                Interlocked.Increment(ref _ignored);
                return;
            }

            var response = ecu.Handle(request, _time.GetTimestamp());
            if (response is null)
            {
                Interlocked.Increment(ref _ignored);
                return;
            }

            if (Roll(Faults.DropResponsePercent))
            {
                Interlocked.Increment(ref _dropped);
                return;
            }

            var latency = ecu.ResponseLatency + TimeSpan.FromMilliseconds(Faults.ExtraLatencyMs);
            if (protocol == EcuProtocol.Kwp2000 && request[0] != KwpCodes.StartCommunication && response[0] != KwpCodes.NegativeResponse)
            {
                for (var i = 0; i < Faults.ResponsePendingCount; i++)
                {
                    await Task.Delay(latency).ConfigureAwait(false);
                    await SendAsync(KwpFrame.Encode(tester, target, [KwpCodes.NegativeResponse, request[0], KwpCodes.NrcResponsePending]), line)
                        .ConfigureAwait(false);
                }
            }

            await Task.Delay(latency).ConfigureAwait(false);
            var bytes = protocol == EcuProtocol.Ds2
                ? Ds2Frame.Encode(target, response)
                : KwpFrame.Encode(tester, target, response);

            if (Roll(Faults.CorruptResponsePercent))
            {
                bytes[^1] ^= 0x5A;
                Interlocked.Increment(ref _corrupted);
            }

            await SendAsync(bytes, line).ConfigureAwait(false);
            Interlocked.Increment(ref _responses);
        }
        finally
        {
            _responder.Release();
        }
    }

    private async Task SendAsync(byte[] bytes, LineSettings line)
    {
        if (_options.SimulateWireTiming)
        {
            await Task.Delay(WireTime(line, bytes.Length)).ConfigureAwait(false);
        }

        lock (_gate)
        {
            // Nur zustellen, wenn die Leitung noch so konfiguriert ist wie bei der Anfrage.
            if (!_open || Faults.CableDisconnected || _line is null || !_line.IsSameWire(line))
            {
                return;
            }
        }

        _rx.Enqueue(bytes);
    }

    private bool Roll(int percent)
    {
        if (percent <= 0)
        {
            return false;
        }

        lock (_gate)
        {
            return _random.Next(100) < percent;
        }
    }
}
