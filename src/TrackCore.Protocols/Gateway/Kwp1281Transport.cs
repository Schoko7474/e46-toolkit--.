using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using TrackCore.Core.Tracing;
using TrackCore.Core.Transport;
using TrackCore.Protocols.Kwp;

namespace TrackCore.Protocols.Gateway;

/// <summary>
/// KWP1281 über die K-Line (Golf 4, Bora, Corrado, Leon 1M, A3 8L, A4 B6 …): 5-Baud-Reizung mit der
/// Steuergeräteadresse, danach Blöcke, bei denen jedes Byte einzeln quittiert wird. Nach oben spricht der
/// Transport KWP2000: Identifikation (1A), Messwertblöcke (21), Fehlerspeicher (18, 14) und Stellglieddiagnose (30).
/// </summary>
public sealed partial class Kwp1281Transport(IKLineTransport line, ITraceSink? trace = null, TimeSpan? bitTime = null) : GatewayTransport
{
    private const byte BlockEnd = 0x03;
    private const byte TitleActuatorTest = 0x04;
    private const byte TitleClearFaults = 0x05;
    private const byte TitleEnd = 0x06;
    private const byte TitleReadFaults = 0x07;
    private const byte TitleAcknowledge = 0x09;
    private const byte TitleGroupRead = 0x29;
    private const byte TitleGroupData = 0xE7;
    private const byte TitleActuatorResponse = 0xF5;
    private const byte TitleAscii = 0xF6;
    private const byte TitleFaults = 0xFC;
    private const int MaxIdentBlocks = 16;
    private static readonly int[] BaudRates = [10400, 9600];
    private static readonly TimeSpan SyncTimeout = TimeSpan.FromMilliseconds(1200);
    private static readonly TimeSpan ByteTimeout = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan IdleBeforeKeepAlive = TimeSpan.FromMilliseconds(180);

    private readonly ITraceSink _trace = trace ?? NullTraceSink.Instance;
    private readonly TimeSpan _bitTime = bitTime ?? TimeSpan.FromMilliseconds(200);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly byte[] _one = new byte[1];
    private CancellationTokenSource? _lifetime;
    private Task? _keepAlive;
    private byte? _connected;
    private byte _counter;
    private byte[]? _response;
    private long _lastBlock;
    private int _baud = BaudRates[0];

    public override string Name => $"{line.Name} · KWP1281";

    /// <summary>Kennung des verbundenen Steuergeräts (Teilenummer, Bezeichnung, beim Kombi oft die FIN).</summary>
    public string Identification { get; private set; } = string.Empty;

    protected override async Task OpenCoreAsync(CancellationToken cancellationToken)
    {
        await line.OpenAsync(Settings(_baud), cancellationToken).ConfigureAwait(false);
        _lifetime = new CancellationTokenSource();
        _keepAlive = Task.Run(() => KeepAliveLoopAsync(_lifetime.Token), CancellationToken.None);
    }

    protected override async Task CloseCoreAsync()
    {
        if (_lifetime is { } lifetime)
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            await (_keepAlive ?? Task.CompletedTask).ConfigureAwait(false);
            lifetime.Dispose();
            _lifetime = null;
        }

        await EndSessionAsync(CancellationToken.None).ConfigureAwait(false);
        await line.CloseAsync().ConfigureAwait(false);
    }

    protected override async ValueTask DisposeCoreAsync()
    {
        _lock.Dispose();
        await line.DisposeAsync().ConfigureAwait(false);
    }

    protected override async Task SendCoreAsync(byte target, byte[] data, CancellationToken cancellationToken)
    {
        _response = null;
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_connected != target)
            {
                await EndSessionAsync(cancellationToken).ConfigureAwait(false);
                await ConnectAsync(target, cancellationToken).ConfigureAwait(false);
            }

            _response = await ExecuteAsync(data, cancellationToken).ConfigureAwait(false);
        }
        catch (DiagnosticException)
        {
            _connected = null;
            throw;
        }
        finally
        {
            _lock.Release();
        }
    }

    protected override Task<byte[]?> ReceiveCoreAsync(byte target, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var response = _response;
        _response = null;
        return Task.FromResult(response);
    }

    private async Task<byte[]> ExecuteAsync(byte[] request, CancellationToken cancellationToken)
    {
        var service = request[0];
        var positive = (byte)(service + KwpCodes.PositiveResponseOffset);
        switch (service)
        {
            case KwpCodes.ReadEcuIdentification when request.Length > 1:
            {
                var vin = VinPattern().Match(Identification.Replace(" ", string.Empty, StringComparison.Ordinal));
                if (request[1] == 0x90 && !vin.Success)
                {
                    return [KwpCodes.NegativeResponse, service, KwpCodes.NrcRequestOutOfRange];
                }

                return [positive, request[1], .. Encoding.ASCII.GetBytes(request[1] == 0x90 ? vin.Value : Identification)];
            }

            case KwpCodes.ReadDtcByStatus:
            {
                await SendBlockAsync(TitleReadFaults, [], cancellationToken).ConfigureAwait(false);
                var faults = new List<byte>();
                var block = await ReceiveBlockAsync(cancellationToken).ConfigureAwait(false);
                if (block.Title is not (TitleFaults or TitleAcknowledge))
                {
                    // Abgelehnt heißt nicht fehlerfrei.
                    return [KwpCodes.NegativeResponse, service, KwpCodes.NrcServiceNotSupported];
                }

                while (block.Title == TitleFaults)
                {
                    faults.AddRange(block.Data);
                    await SendBlockAsync(TitleAcknowledge, [], cancellationToken).ConfigureAwait(false);
                    block = await ReceiveBlockAsync(cancellationToken).ConfigureAwait(false);
                }

                // „FF FF 88“ heißt: kein Fehler gespeichert.
                var entries = faults.Chunk(3).Where(e => e.Length == 3 && !(e[0] == 0xFF && e[1] == 0xFF)).ToList();
                return [positive, (byte)entries.Count, .. entries.SelectMany(e => e)];
            }

            case KwpCodes.ClearDiagnosticInformation:
            {
                await SendBlockAsync(TitleClearFaults, [], cancellationToken).ConfigureAwait(false);
                var block = await ReceiveBlockAsync(cancellationToken).ConfigureAwait(false);
                return block.Title is TitleAcknowledge or TitleFaults ? [positive] : [KwpCodes.NegativeResponse, service, KwpCodes.NrcConditionsNotCorrect];
            }

            case KwpCodes.ReadDataByLocalIdentifier when request.Length > 1:
            {
                await SendBlockAsync(TitleGroupRead, [request[1]], cancellationToken).ConfigureAwait(false);
                var block = await ReceiveBlockAsync(cancellationToken).ConfigureAwait(false);
                return block.Title == TitleGroupData
                    ? [positive, request[1], .. block.Data]
                    : [KwpCodes.NegativeResponse, service, KwpCodes.NrcRequestOutOfRange];
            }

            // Stellglieddiagnose: Jede Anfrage schaltet zum nächsten Bauteil. Ohne Daten = Ende der Reihe.
            case KwpCodes.InputOutputControlByLocalIdentifier when request is [_, 0x00]:
            {
                await SendBlockAsync(TitleActuatorTest, [0x00], cancellationToken).ConfigureAwait(false);
                var block = await ReceiveBlockAsync(cancellationToken).ConfigureAwait(false);
                return block.Title == TitleActuatorResponse ? [positive, 0x00, .. block.Data] : [positive, 0x00];
            }

            // Sitzung beenden: gibt auch das zuletzt angesteuerte Stellglied frei.
            case KwpCodes.StopCommunication:
                await EndSessionAsync(cancellationToken).ConfigureAwait(false);
                return [positive];

            default:
                return [KwpCodes.NegativeResponse, service, KwpCodes.NrcServiceNotSupported];
        }
    }

    private async Task ConnectAsync(byte target, CancellationToken cancellationToken)
    {
        foreach (var baud in BaudRates.OrderBy(b => b == _baud ? 0 : 1).ToArray())
        {
            await line.ConfigureAsync(Settings(baud), cancellationToken).ConfigureAwait(false);
            _trace.Write(TraceKind.Wakeup, "KWP1281", ReadOnlySpan<byte>.Empty, $"5-Baud-Reizung Adresse {target:X2}, {baud} Baud");
            foreach (var (low, high) in WakeupPattern(target))
            {
                await line.SendWakeupAsync(_bitTime * low, _bitTime * high, cancellationToken).ConfigureAwait(false);
            }

            if (await ReadByteAsync(SyncTimeout, cancellationToken).ConfigureAwait(false) is not 0x55)
            {
                await Task.Delay(_bitTime, cancellationToken).ConfigureAwait(false);
                line.DiscardInput();
                continue;
            }

            var key1 = await RequireByteAsync(cancellationToken).ConfigureAwait(false);
            var key2 = await RequireByteAsync(cancellationToken).ConfigureAwait(false);
            if ((key1 & 0x7F) != 0x01 || (key2 & 0x7F) != 0x0A)
            {
                throw new UnexpectedResponseException($"Steuergerät {target:X2} spricht kein KWP1281 (Keybytes {key1:X2} {key2:X2}).");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(30), cancellationToken).ConfigureAwait(false);
            await WriteByteAsync((byte)~key2, cancellationToken).ConfigureAwait(false);
            _baud = baud;
            var text = new StringBuilder();
            for (var i = 0; i < MaxIdentBlocks; i++)
            {
                var block = await ReceiveBlockAsync(cancellationToken).ConfigureAwait(false);
                if (block.Title != TitleAscii)
                {
                    break;
                }

                text.Append(Encoding.ASCII.GetString([.. block.Data.Select(b => (byte)(b & 0x7F))]));
                await SendBlockAsync(TitleAcknowledge, [], cancellationToken).ConfigureAwait(false);
            }

            Identification = text.ToString().Replace('\0', ' ').Trim();
            _connected = target;
            return;
        }

        throw new EcuTimeoutException($"Steuergerät {target:X2} antwortet nicht auf die 5-Baud-Reizung.", []);
    }

    private async Task EndSessionAsync(CancellationToken cancellationToken)
    {
        if (_connected is null)
        {
            return;
        }

        _connected = null;
        try
        {
            await SendBlockAsync(TitleEnd, [], cancellationToken).ConfigureAwait(false);
        }
        catch (DiagnosticException)
        {
            // Die Sitzung läuft im Steuergerät ohnehin ab.
        }

        await Task.Delay(_bitTime * 2, cancellationToken).ConfigureAwait(false);
    }

    private async Task KeepAliveLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(60, cancellationToken).ConfigureAwait(false);
                if (_connected is null || Stopwatch.GetElapsedTime(_lastBlock) < IdleBeforeKeepAlive || !await _lock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                try
                {
                    if (_connected is not null)
                    {
                        await SendBlockAsync(TitleAcknowledge, [], cancellationToken).ConfigureAwait(false);
                        await ReceiveBlockAsync(cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (DiagnosticException ex)
                {
                    _connected = null;
                    _trace.Warning("KWP1281", $"Sitzung verloren, wird neu aufgebaut: {ex.Message}");
                }
                finally
                {
                    _lock.Release();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Verbindung wird getrennt.
        }
    }

    private async Task SendBlockAsync(byte title, byte[] data, CancellationToken cancellationToken)
    {
        byte[] block = [(byte)(data.Length + 3), ++_counter, title, .. data, BlockEnd];
        _trace.Write(TraceKind.Tx, "KWP1281", block);
        for (var i = 0; i < block.Length; i++)
        {
            await WriteByteAsync(block[i], cancellationToken).ConfigureAwait(false);
            if (i < block.Length - 1 && await RequireByteAsync(cancellationToken).ConfigureAwait(false) != (byte)~block[i])
            {
                throw new FrameFormatException("KWP1281: Quittung passt nicht zum gesendeten Byte.");
            }
        }

        _lastBlock = Stopwatch.GetTimestamp();
    }

    private async Task<(byte Title, byte[] Data)> ReceiveBlockAsync(CancellationToken cancellationToken)
    {
        var length = await RequireByteAsync(cancellationToken).ConfigureAwait(false);
        if (length < 3)
        {
            throw new FrameFormatException($"KWP1281: ungültige Blocklänge {length}.");
        }

        await WriteByteAsync((byte)~length, cancellationToken).ConfigureAwait(false);
        var block = new byte[length + 1];
        block[0] = length;
        for (var i = 1; i <= length; i++)
        {
            block[i] = await RequireByteAsync(cancellationToken).ConfigureAwait(false);
            if (i < length)
            {
                await WriteByteAsync((byte)~block[i], cancellationToken).ConfigureAwait(false);
            }
        }

        _trace.Write(TraceKind.Rx, "KWP1281", block);
        if (block[^1] != BlockEnd)
        {
            throw new FrameFormatException("KWP1281: Blockende fehlt.");
        }

        _counter = block[1];
        _lastBlock = Stopwatch.GetTimestamp();
        return (block[2], block[3..^1]);
    }

    /// <summary>Sendet ein Byte und nimmt das Echo der Eindrahtleitung vom Empfang.</summary>
    private async Task WriteByteAsync(byte value, CancellationToken cancellationToken)
    {
        await line.WriteAsync(new[] { value }, cancellationToken).ConfigureAwait(false);
        if (await ReadByteAsync(ByteTimeout, cancellationToken).ConfigureAwait(false) != value)
        {
            throw new FrameFormatException("KWP1281: kein Echo auf der K-Line (Kabel oder Schalterstellung prüfen).");
        }
    }

    private async Task<byte> RequireByteAsync(CancellationToken cancellationToken) =>
        await ReadByteAsync(ByteTimeout, cancellationToken).ConfigureAwait(false) is { } value
            ? value
            : throw new EcuTimeoutException("KWP1281: Steuergerät antwortet nicht mehr.", []);

    private async Task<byte?> ReadByteAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        await line.ReadAsync(_one, timeout, cancellationToken).ConfigureAwait(false) == 0 ? null : _one[0];

    /// <summary>Adresse als Low/High-Folge in Bitzeiten: Startbit, 7 Datenbits (LSB zuerst), ungerade Parität, Stoppbit.</summary>
    public static IReadOnlyList<(int Low, int High)> WakeupPattern(byte address)
    {
        var bits = new List<bool> { false };
        var ones = 0;
        for (var i = 0; i < 7; i++)
        {
            var bit = (address >> i & 1) == 1;
            ones += bit ? 1 : 0;
            bits.Add(bit);
        }

        bits.Add(ones % 2 == 0);
        bits.Add(true);
        var pattern = new List<(int, int)>();
        var index = 0;
        while (index < bits.Count)
        {
            var low = bits.Skip(index).TakeWhile(b => !b).Count();
            var high = bits.Skip(index + low).TakeWhile(b => b).Count();
            pattern.Add((low, high));
            index += low + high;
        }

        return pattern;
    }

    private static LineSettings Settings(int baud) => new() { Id = "kwp1281", BaudRate = baud };

    [GeneratedRegex("[A-HJ-NPR-Z]{2}[A-HJ-NPR-Z0-9]ZZZ[A-HJ-NPR-Z0-9]{11}")]
    private static partial Regex VinPattern();
}
