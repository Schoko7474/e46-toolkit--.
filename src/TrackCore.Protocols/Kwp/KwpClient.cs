using TrackCore.Core;
using TrackCore.Core.Tracing;
using TrackCore.Core.Transport;
using TrackCore.Protocols.Link;

namespace TrackCore.Protocols.Kwp;

/// <summary>
/// KWP2000-Client: Fast-Init, StartCommunication und Anfragen mit Behandlung von
/// negativen Antworten und "Response Pending" (NRC 0x78).
/// </summary>
public sealed class KwpClient(KLineLink link, ITraceSink trace)
{
    private const int MaxPending = 60;
    private const int MaxForeignFrames = 8;

    /// <summary>Reizt die Leitung (Fast-Init) und startet die Kommunikation. Gibt die Keybytes zurück.</summary>
    public async Task<byte[]> StartCommunicationAsync(
        byte target,
        byte tester,
        LineSettings line,
        string channel,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(line);
        switch (line.Wakeup)
        {
            case WakeupMode.FastInit:
                // Ruhezeit (W5), dann 25 ms low / 25 ms high.
                await Task.Delay(line.IdleBeforeWakeupMs, cancellationToken).ConfigureAwait(false);
                link.DiscardInput();
                trace.Write(TraceKind.Wakeup, channel, ReadOnlySpan<byte>.Empty, $"Fast-Init {line.WakeupLowMs} ms low / {line.WakeupHighMs} ms high");
                await link.Transport.SendWakeupAsync(
                    TimeSpan.FromMilliseconds(line.WakeupLowMs),
                    TimeSpan.FromMilliseconds(line.WakeupHighMs),
                    cancellationToken).ConfigureAwait(false);
                break;
            case WakeupMode.FiveBaud:
                throw new NotSupportedException("5-Baud-Reizung ist noch nicht implementiert.");
            case WakeupMode.None:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(line), line.Wakeup, null);
        }

        var response = await RequestAsync(target, tester, new[] { KwpCodes.StartCommunication }, line, channel, cancellationToken)
            .ConfigureAwait(false);
        var keyBytes = response.Length >= 3 ? response[1..3] : [];
        trace.Info(channel, $"Kommunikation gestartet, Keybytes [{Hex.Format(keyBytes)}].");
        return keyBytes;
    }

    /// <summary>
    /// Sendet eine Anfrage (erstes Byte = Dienst) und gibt die positive Antwort zurück
    /// (erstes Byte = Dienst + 0x40). Negative Antworten werden als Ausnahme geworfen.
    /// </summary>
    public async Task<byte[]> RequestAsync(
        byte target,
        byte tester,
        ReadOnlyMemory<byte> request,
        LineSettings line,
        string channel,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (request.IsEmpty)
        {
            throw new ArgumentException("Leere Anfrage.", nameof(request));
        }

        var sid = request.Span[0];
        var star = line.Framing == KwpFraming.BmwStar;
        var frame = star ? KwpFrame.EncodeStar(target, tester, request.Span) : KwpFrame.Encode(target, tester, request.Span);
        await link.SendAsync(frame, channel, line, cancellationToken).ConfigureAwait(false);

        var timeout = TimeSpan.FromMilliseconds(line.ResponseTimeoutMs);
        var pending = 0;
        var foreign = 0;
        while (true)
        {
            var raw = await link.ReadKwpFrameAsync(channel, line, timeout, cancellationToken).ConfigureAwait(false);
            var message = star ? KwpFrame.DecodeStar(raw) : KwpFrame.Decode(raw);

            if ((message.Target is { } t && t != tester) || (message.Source is { } s && s != target))
            {
                if (++foreign > MaxForeignFrames)
                {
                    throw new UnexpectedResponseException("Zu viele fremde KWP-Telegramme auf der Leitung.");
                }

                trace.Warning(channel, "Telegramm für andere Adresse ignoriert.");
                continue;
            }

            var data = message.Data;
            if (data[0] == KwpCodes.NegativeResponse && data.Length >= 3 && data[1] == sid)
            {
                if (data[2] == KwpCodes.NrcResponsePending)
                {
                    if (++pending > MaxPending)
                    {
                        throw new EcuTimeoutException("Steuergerät meldet dauerhaft 'Antwort folgt' (0x78).", raw);
                    }

                    timeout = TimeSpan.FromMilliseconds(line.PendingTimeoutMs);
                    continue;
                }

                throw new NegativeResponseException(sid, data[2]);
            }

            if (data[0] == (byte)(sid + KwpCodes.PositiveResponseOffset))
            {
                return data;
            }

            throw new UnexpectedResponseException(
                $"Unerwartete Antwort [{Hex.Format(data)}] auf Dienst {Hex.Byte(sid)}.");
        }
    }
}
