using TrackCore.Core.Transport;

namespace TrackCore.Protocols.Can;

/// <summary>
/// ISO-TP (ISO 15765-2): zerlegt Diagnosebotschaften in CAN-Rahmen. Mit <paramref name="address"/> in der
/// erweiterten Adressierung, die BMW auf D-CAN nutzt (erstes Datenbyte = Ziel, Kennung 0x6F1 / 0x600 + Steuergerät).
/// </summary>
public sealed class IsoTpChannel(ICanBus bus, uint txId, uint rxId, byte? address = null, byte padding = 0x55)
{
    private const int TesterAddress = 0xF1;
    private static readonly TimeSpan FlowTimeout = TimeSpan.FromMilliseconds(1000);

    private int Head => address is null ? 0 : 1;

    private int Room => 8 - Head;

    public async Task SendAsync(byte[] data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length is 0 or > 4095)
        {
            throw new ArgumentOutOfRangeException(nameof(data), "ISO-TP überträgt 1 bis 4095 Byte.");
        }

        if (data.Length < Room)
        {
            await SendFrameAsync([(byte)data.Length, .. data], cancellationToken).ConfigureAwait(false);
            return;
        }

        var sent = Room - 2;
        await SendFrameAsync([(byte)(0x10 | (data.Length >> 8)), (byte)data.Length, .. data[..sent]], cancellationToken).ConfigureAwait(false);
        var sequence = 1;
        while (sent < data.Length)
        {
            var (block, gap) = await WaitFlowControlAsync(cancellationToken).ConfigureAwait(false);
            for (var i = 0; sent < data.Length && (block == 0 || i < block); i++)
            {
                var n = Math.Min(Room - 1, data.Length - sent);
                await SendFrameAsync([(byte)(0x20 | (sequence++ & 0x0F)), .. data[sent..(sent + n)]], cancellationToken).ConfigureAwait(false);
                sent += n;
                if (gap > TimeSpan.Zero)
                {
                    await Task.Delay(gap, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>Vollständige Botschaft oder null, wenn keine Antwort beginnt.</summary>
    public async Task<byte[]?> ReceiveAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var first = await NextAsync(timeout, cancellationToken).ConfigureAwait(false);
        while (first is not null && (first[0] >> 4) is not (0 or 1))
        {
            // Verspätete Folge- oder Flussrahmen einer alten Antwort überspringen.
            first = await NextAsync(timeout, cancellationToken).ConfigureAwait(false);
        }

        if (first is null)
        {
            return null;
        }

        if (first[0] >> 4 == 0)
        {
            var length = first[0] & 0x0F;
            return length == 0 || first.Length < 1 + length
                ? throw new FrameFormatException($"ISO-TP-Einzelrahmen mit Länge {length} ist ungültig.")
                : first[1..(1 + length)];
        }

        if (first.Length < 3)
        {
            throw new FrameFormatException("ISO-TP-Startrahmen zu kurz.");
        }

        var total = ((first[0] & 0x0F) << 8) | first[1];
        var data = new List<byte>(total);
        data.AddRange(first[2..]);
        await SendFrameAsync([0x30, 0x00, 0x00], cancellationToken).ConfigureAwait(false);
        var expected = 1;
        while (data.Count < total)
        {
            var next = await NextAsync(FlowTimeout, cancellationToken).ConfigureAwait(false)
                       ?? throw new EcuTimeoutException($"ISO-TP: Antwort endet nach {data.Count} von {total} Byte.", [.. data]);
            if (next[0] >> 4 != 2)
            {
                continue;
            }

            if ((next[0] & 0x0F) != (expected++ & 0x0F))
            {
                throw new FrameFormatException("ISO-TP: Folgerahmen fehlt.");
            }

            data.AddRange(next[1..]);
        }

        return [.. data.Take(total)];
    }

    private async Task<(int Block, TimeSpan Gap)> WaitFlowControlAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var flow = await NextAsync(FlowTimeout, cancellationToken).ConfigureAwait(false)
                       ?? throw new EcuTimeoutException("ISO-TP: Steuergerät gibt die Übertragung nicht frei.", []);
            if (flow[0] >> 4 != 3 || flow.Length < 3)
            {
                continue;
            }

            switch (flow[0] & 0x0F)
            {
                case 0:
                    return (flow[1], TimeSpan.FromMilliseconds(flow[2] <= 0x7F ? flow[2] : 1));
                case 1:
                    continue;
                default:
                    throw new FrameFormatException("ISO-TP: Steuergerät bricht die Übertragung ab.");
            }
        }
    }

    private async Task<byte[]?> NextAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (true)
        {
            var left = Math.Max(0, deadline - Environment.TickCount64);
            var frame = await bus.ReceiveAsync(TimeSpan.FromMilliseconds(left), cancellationToken).ConfigureAwait(false);
            if (frame is null)
            {
                return null;
            }

            if (frame.Id == rxId && frame.Data.Length > Head && (address is null || frame.Data[0] == TesterAddress))
            {
                return frame.Data[Head..];
            }

            if (left == 0)
            {
                return null;
            }
        }
    }

    private Task SendFrameAsync(byte[] payload, CancellationToken cancellationToken)
    {
        var data = new byte[8];
        Array.Fill(data, padding);
        if (address is { } a)
        {
            data[0] = a;
        }

        payload.CopyTo(data, Head);
        return bus.SendAsync(new CanFrame(txId, data), cancellationToken);
    }
}
