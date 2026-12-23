using System.Diagnostics;
using TrackCore.Core.Transport;

namespace TrackCore.Protocols.Can;

/// <summary>
/// VW-Transportprotokoll TP2.0: Kanal je Steuergerät aushandeln (Kennung 0x200), Zeiten vereinbaren,
/// Daten mit Sequenznummer und Quittung übertragen. Darüber läuft KWP2000 (Golf 5/6, Passat B6, Scirocco, A3 8P …).
/// </summary>
public sealed class Tp20Channel(ICanBus bus, byte logicalAddress)
{
    private const uint SetupId = 0x200;
    private const uint TesterRxId = 0x300;
    private const long KeepAliveMs = 800;
    private static readonly TimeSpan SetupTimeout = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan AckTimeout = TimeSpan.FromMilliseconds(500);

    private uint _txId;
    private int _blockSize = 15;
    private int _txSequence;
    private int _rxSequence;
    private long _lastTraffic;

    public bool IsOpen { get; private set; }

    /// <summary>Baut den Kanal auf. False = Steuergerät antwortet nicht oder lehnt ab.</summary>
    public async Task<bool> OpenAsync(CancellationToken cancellationToken)
    {
        IsOpen = false;
        bus.DiscardInput();
        await bus.SendAsync(new CanFrame(SetupId, [logicalAddress, 0xC0, 0x00, 0x10, (byte)(TesterRxId & 0xFF), (byte)(TesterRxId >> 8), 0x01]), cancellationToken).ConfigureAwait(false);
        var reply = await NextAsync(SetupId + logicalAddress, SetupTimeout, cancellationToken).ConfigureAwait(false);
        if (reply is not { Length: >= 7 } || reply[1] != 0xD0)
        {
            return false;
        }

        _txId = (uint)(reply[4] | ((reply[5] & 0x07) << 8));
        await bus.SendAsync(new CanFrame(_txId, [0xA0, 0x0F, 0x8A, 0xFF, 0x32, 0xFF]), cancellationToken).ConfigureAwait(false);
        var parameters = await NextAsync(TesterRxId, SetupTimeout, cancellationToken).ConfigureAwait(false);
        if (parameters is not { Length: >= 2 } || parameters[0] != 0xA1)
        {
            return false;
        }

        _blockSize = Math.Clamp((int)parameters[1], 1, 15);
        _txSequence = 0;
        _rxSequence = 0;
        IsOpen = true;
        Touch();
        return true;
    }

    public async Task SendAsync(byte[] message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        byte[] data = [(byte)(message.Length >> 8), (byte)message.Length, .. message];
        var inBlock = 0;
        for (var offset = 0; offset < data.Length; offset += 7)
        {
            var last = offset + 7 >= data.Length;
            inBlock++;
            var waitForAck = last || inBlock >= _blockSize;
            var opcode = last ? 0x10 : waitForAck ? 0x00 : 0x20;
            await bus.SendAsync(new CanFrame(_txId, [(byte)(opcode | (_txSequence & 0x0F)), .. data[offset..Math.Min(data.Length, offset + 7)]]), cancellationToken).ConfigureAwait(false);
            _txSequence++;
            if (waitForAck)
            {
                await WaitAckAsync(cancellationToken).ConfigureAwait(false);
                inBlock = 0;
            }
        }

        Touch();
    }

    public async Task<byte[]?> ReceiveAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var data = new List<byte>();
        while (true)
        {
            var frame = await NextAsync(TesterRxId, data.Count == 0 ? timeout : AckTimeout, cancellationToken).ConfigureAwait(false);
            if (frame is null)
            {
                return data.Count == 0 ? null : throw new EcuTimeoutException("TP2.0: Antwort unvollständig.", [.. data]);
            }

            Touch();
            var opcode = frame[0] >> 4;
            if (opcode > 3)
            {
                await HandleControlAsync(frame, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if ((frame[0] & 0x0F) != (_rxSequence & 0x0F))
            {
                throw new FrameFormatException("TP2.0: Datenpaket fehlt.");
            }

            _rxSequence++;
            data.AddRange(frame[1..]);
            if (opcode is 0 or 1)
            {
                await bus.SendAsync(new CanFrame(_txId, [(byte)(0xB0 | (_rxSequence & 0x0F))]), cancellationToken).ConfigureAwait(false);
            }

            if (opcode is 1 or 3)
            {
                var length = data.Count < 2 ? -1 : ((data[0] & 0x7F) << 8) | data[1];
                return length <= 0 || data.Count < 2 + length
                    ? throw new FrameFormatException("TP2.0: Länge passt nicht zu den Daten.")
                    : [.. data.Skip(2).Take(length)];
            }
        }
    }

    /// <summary>Hält den Kanal offen (Steuergeräte schließen ihn nach gut einer Sekunde Ruhe).</summary>
    public async Task KeepAliveAsync(CancellationToken cancellationToken)
    {
        if (!IsOpen || Stopwatch.GetElapsedTime(_lastTraffic).TotalMilliseconds < KeepAliveMs)
        {
            return;
        }

        await bus.SendAsync(new CanFrame(_txId, [0xA3]), cancellationToken).ConfigureAwait(false);
        var reply = await NextAsync(TesterRxId, SetupTimeout, cancellationToken).ConfigureAwait(false);
        IsOpen = reply is { Length: > 0 } && reply[0] == 0xA1;
        Touch();
    }

    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        if (IsOpen)
        {
            IsOpen = false;
            await bus.SendAsync(new CanFrame(_txId, [0xA8]), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task WaitAckAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var frame = await NextAsync(TesterRxId, AckTimeout, cancellationToken).ConfigureAwait(false);
            if (frame is null)
            {
                IsOpen = false;
                throw new EcuTimeoutException("TP2.0: keine Quittung vom Steuergerät.", []);
            }

            switch (frame[0] >> 4)
            {
                case 0xB when (frame[0] & 0x0F) == (_txSequence & 0x0F):
                    return;
                case 0x9:
                    // Steuergerät noch nicht bereit: weiter warten.
                    continue;
                default:
                    await HandleControlAsync(frame, cancellationToken).ConfigureAwait(false);
                    continue;
            }
        }
    }

    private async Task HandleControlAsync(byte[] frame, CancellationToken cancellationToken)
    {
        switch (frame[0])
        {
            case 0xA3:
                await bus.SendAsync(new CanFrame(_txId, [0xA1, 0x0F, 0x8A, 0xFF, 0x32, 0xFF]), cancellationToken).ConfigureAwait(false);
                break;
            case 0xA8:
                IsOpen = false;
                throw new EcuTimeoutException("TP2.0: Steuergerät hat den Kanal geschlossen.", []);
        }
    }

    private async Task<byte[]?> NextAsync(uint id, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (true)
        {
            var left = Math.Max(0, deadline - Environment.TickCount64);
            var frame = await bus.ReceiveAsync(TimeSpan.FromMilliseconds(left), cancellationToken).ConfigureAwait(false);
            if (frame is null || (frame.Id == id && frame.Data.Length > 0))
            {
                return frame?.Data;
            }

            if (left == 0)
            {
                return null;
            }
        }
    }

    private void Touch() => _lastTraffic = Stopwatch.GetTimestamp();
}
