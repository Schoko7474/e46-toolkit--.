using TrackCore.Core;
using TrackCore.Core.Tracing;
using TrackCore.Core.Transport;
using TrackCore.Protocols.Link;

namespace TrackCore.Protocols.Ds2;

/// <summary>DS2-Antwort: Statusbyte und Nutzdaten.</summary>
public sealed record Ds2Response(byte Status, byte[] Payload)
{
    public bool IsOk => Status == Ds2Status.Ok;
}

/// <summary>Sendet DS2-Anfragen und wartet auf die passende Antwort.</summary>
public sealed class Ds2Client(KLineLink link, ITraceSink trace)
{
    private const int MaxForeignFrames = 8;

    public async Task<Ds2Response> RequestAsync(
        byte address,
        ReadOnlyMemory<byte> data,
        LineSettings line,
        string channel,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(line);
        var frame = Ds2Frame.Encode(address, data.Span);
        await link.SendAsync(frame, channel, line, cancellationToken).ConfigureAwait(false);

        var timeout = TimeSpan.FromMilliseconds(line.ResponseTimeoutMs);
        for (var foreign = 0; foreign <= MaxForeignFrames; foreign++)
        {
            var raw = await link.ReadDs2FrameAsync(channel, line, timeout, cancellationToken).ConfigureAwait(false);
            var message = Ds2Frame.Decode(raw);
            if (message.Address != address)
            {
                trace.Warning(channel, $"Antwort von fremder Adresse {Hex.Byte(message.Address)} ignoriert.");
                continue;
            }

            if (message.Data.Length == 0)
            {
                throw new FrameFormatException("DS2-Antwort ohne Statusbyte.");
            }

            return new Ds2Response(message.Data[0], message.Data[1..]);
        }

        throw new UnexpectedResponseException("Zu viele fremde DS2-Telegramme auf der Leitung.");
    }
}
