using System.Diagnostics;
using TrackCore.Core.Tracing;
using TrackCore.Core.Transport;
using TrackCore.Protocols.Ds2;
using TrackCore.Protocols.Kwp;

namespace TrackCore.Protocols.Link;

/// <summary>Wie mit dem K-Line-Echo umgegangen wird.</summary>
public enum EchoMode
{
    /// <summary>Beim ersten Telegramm erkennen, ob das Kabel ein Echo liefert.</summary>
    Auto,

    /// <summary>Kabel liefert immer ein Echo (typisch für K+DCAN im K-Line-Modus).</summary>
    Expect,

    /// <summary>Kabel liefert kein Echo.</summary>
    None,
}

/// <summary>
/// Telegramm-Ebene über einem <see cref="IKLineTransport"/>: senden (inkl. Echo-Prüfung)
/// und vollständige DS2- bzw. KWP-Telegramme anhand ihres Längenfelds empfangen.
/// </summary>
public sealed class KLineLink
{
    private readonly IKLineTransport _transport;
    private readonly ITraceSink _trace;
    private readonly Queue<byte> _pushback = new();
    private readonly byte[] _one = new byte[1];

    public KLineLink(IKLineTransport transport, ITraceSink trace, EchoMode echoMode)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _trace = trace ?? NullTraceSink.Instance;
        EchoMode = echoMode;
    }

    public IKLineTransport Transport => _transport;

    public EchoMode EchoMode { get; }

    /// <summary>Im Auto-Modus: Ergebnis der Echo-Erkennung (null = noch unbekannt).</summary>
    public bool? EchoDetected { get; private set; }

    /// <summary>Verwirft Empfangspuffer und zurückgestellte Bytes.</summary>
    public void DiscardInput()
    {
        _pushback.Clear();
        _transport.DiscardInput();
    }

    public async Task SendAsync(byte[] frame, string channel, LineSettings line, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(line);
        DiscardInput();
        _trace.Write(TraceKind.Tx, channel, frame);
        await _transport.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await ConsumeEchoAsync(frame, channel, line, cancellationToken).ConfigureAwait(false);
    }

    public async Task<byte[]> ReadDs2FrameAsync(string channel, LineSettings line, TimeSpan firstByteTimeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(line);
        var interByte = TimeSpan.FromMilliseconds(line.InterByteTimeoutMs);
        var header = await ReadExactAsync(2, firstByteTimeout, interByte, [], cancellationToken).ConfigureAwait(false);
        var total = Ds2Frame.TotalLength(header);
        if (total < Ds2Frame.Overhead)
        {
            _trace.Write(TraceKind.Error, channel, header, "ungültige DS2-Länge");
            throw new FrameFormatException($"Ungültiges DS2-Längenbyte {total}.");
        }

        var rest = await ReadExactAsync(total - 2, interByte, interByte, header, cancellationToken).ConfigureAwait(false);
        var frame = Concat(header, rest);
        _trace.Write(TraceKind.Rx, channel, frame);
        return frame;
    }

    public async Task<byte[]> ReadKwpFrameAsync(string channel, LineSettings line, TimeSpan firstByteTimeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Framing == KwpFraming.BmwStar)
        {
            return await ReadKwpStarFrameAsync(channel, line, firstByteTimeout, cancellationToken).ConfigureAwait(false);
        }

        var interByte = TimeSpan.FromMilliseconds(line.InterByteTimeoutMs);
        var format = await ReadExactAsync(1, firstByteTimeout, interByte, [], cancellationToken).ConfigureAwait(false);
        var headerRest = KwpFrame.HeaderBytesAfterFormat(format[0]);
        var header = headerRest == 0
            ? format
            : Concat(format, await ReadExactAsync(headerRest, interByte, interByte, format, cancellationToken).ConfigureAwait(false));
        if (KwpFrame.HasExtendedLength(header))
        {
            header = Concat(header, await ReadExactAsync(KwpFrame.ExtendedLengthBytes, interByte, interByte, header, cancellationToken).ConfigureAwait(false));
        }

        var total = KwpFrame.TotalLength(header);
        var rest = await ReadExactAsync(total - header.Length, interByte, interByte, header, cancellationToken).ConfigureAwait(false);
        var frame = Concat(header, rest);
        _trace.Write(TraceKind.Rx, channel, frame);
        return frame;
    }

    private async Task<byte[]> ReadKwpStarFrameAsync(string channel, LineSettings line, TimeSpan firstByteTimeout, CancellationToken cancellationToken)
    {
        var interByte = TimeSpan.FromMilliseconds(line.InterByteTimeoutMs);
        var header = await ReadExactAsync(KwpFrame.StarHeaderLength, firstByteTimeout, interByte, [], cancellationToken).ConfigureAwait(false);
        if (header[0] != KwpFrame.StarFormat || header[3] == 0)
        {
            _trace.Write(TraceKind.Error, channel, header, "kein KWP2000*-Telegramm");
            throw new FrameFormatException($"Kein KWP2000*-Telegramm: Formatbyte 0x{header[0]:X2}, Länge {header[3]}.");
        }

        var frame = Concat(header, await ReadExactAsync(header[3] + 1, interByte, interByte, header, cancellationToken).ConfigureAwait(false));
        _trace.Write(TraceKind.Rx, channel, frame);
        return frame;
    }

    private async Task ConsumeEchoAsync(byte[] frame, string channel, LineSettings line, CancellationToken cancellationToken)
    {
        var effective = EchoMode switch
        {
            EchoMode.Auto when EchoDetected == true => EchoMode.Expect,
            EchoMode.Auto when EchoDetected == false => EchoMode.None,
            _ => EchoMode,
        };

        if (effective == EchoMode.None)
        {
            return;
        }

        // Das Echo läuft praktisch zeitgleich mit dem Senden ein.
        var budget = TimeSpan.FromMilliseconds((frame.Length * line.ByteTimeMs * 1.5) + 150);
        var deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        var received = new List<byte>(frame.Length);

        for (var i = 0; i < frame.Length; i++)
        {
            var remaining = Remaining(deadline);
            var value = await ReadByteAsync(remaining, cancellationToken).ConfigureAwait(false);
            if (value < 0)
            {
                if (effective == EchoMode.Auto && i == 0)
                {
                    // Gar nichts empfangen: Kabel ohne Echo ODER Leitung tot (Kabel ab, Zündung aus).
                    // Nicht festlegen – erst ein empfangenes Byte entscheidet.
                    return;
                }

                _trace.Write(TraceKind.Echo, channel, received.ToArray(), "Echo unvollständig");
                throw new EchoMismatchException(frame, [.. received]);
            }

            received.Add((byte)value);
            if (value != frame[i])
            {
                if (effective == EchoMode.Auto)
                {
                    // Kein Echo: das Gelesene ist bereits der Anfang der Antwort.
                    EchoDetected = false;
                    foreach (var b in received)
                    {
                        _pushback.Enqueue(b);
                    }

                    _trace.Info(channel, "Kein K-Line-Echo erkannt – Kabel ohne Echo.");
                    return;
                }

                _trace.Write(TraceKind.Echo, channel, received.ToArray(), "Echo weicht ab");
                throw new EchoMismatchException(frame, [.. received]);
            }
        }

        if (effective == EchoMode.Auto)
        {
            EchoDetected = true;
            _trace.Info(channel, "K-Line-Echo erkannt.");
        }
    }

    private async Task<byte[]> ReadExactAsync(
        int count,
        TimeSpan firstTimeout,
        TimeSpan interByteTimeout,
        byte[] alreadyReceived,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[count];
        for (var i = 0; i < count; i++)
        {
            var timeout = i == 0 ? firstTimeout : interByteTimeout;
            var value = await ReadByteAsync(timeout, cancellationToken).ConfigureAwait(false);
            if (value < 0)
            {
                var partial = Concat(alreadyReceived, buffer.AsSpan(0, i).ToArray());
                var what = partial.Length == 0 ? "Keine Antwort" : $"Antwort unvollständig nach {partial.Length} Byte";
                throw new EcuTimeoutException($"{what} (Timeout {timeout.TotalMilliseconds:0} ms).", partial);
            }

            buffer[i] = (byte)value;
        }

        return buffer;
    }

    private async Task<int> ReadByteAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (_pushback.Count > 0)
        {
            return _pushback.Dequeue();
        }

        if (timeout <= TimeSpan.Zero)
        {
            timeout = TimeSpan.FromMilliseconds(1);
        }

        var n = await _transport.ReadAsync(_one, timeout, cancellationToken).ConfigureAwait(false);
        return n == 0 ? -1 : _one[0];
    }

    private static TimeSpan Remaining(long deadline)
    {
        var ticks = deadline - Stopwatch.GetTimestamp();
        return ticks <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds((double)ticks / Stopwatch.Frequency);
    }

    private static byte[] Concat(byte[] a, byte[] b)
    {
        var result = new byte[a.Length + b.Length];
        a.CopyTo(result, 0);
        b.CopyTo(result, a.Length);
        return result;
    }
}
