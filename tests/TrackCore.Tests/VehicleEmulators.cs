using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using TrackCore.Core.Transport;
using TrackCore.Protocols.Can;
using TrackCore.Protocols.Kwp;

namespace TrackCore.Tests;

/// <summary>Antwort eines nachgebildeten Steuergeräts auf eine Diagnosebotschaft (null = schweigt).</summary>
internal delegate byte[]? EcuResponder(byte address, byte[] request);

/// <summary>
/// Nachgebildete Steuergeräte für die Gegenseite der Transporte. Sie sprechen dieselben Protokolle, sind aber
/// unabhängig vom Programmcode geschrieben (nur die Botschaftsinhalte sind gemeinsam).
/// </summary>
internal static class Ecus
{
    public static byte[] Ascii(string text, params byte[] prefix) => [.. prefix, .. Encoding.ASCII.GetBytes(text)];

    public static byte[] Reject(byte[] request, byte code = 0x31) => [0x7F, request[0], code];

    public static bool Is(this byte[] request, params byte[] expected) => request.AsSpan().SequenceEqual(expected);

    /// <summary>OBD-Dienst 01 mit Drehzahl, Geschwindigkeit, Kühlmittel und Bordspannung.</summary>
    public static byte[]? Obd(byte[] request) => request switch
    {
        [0x01, 0x00] => [0x41, 0x00, 0x08, 0x18, 0x00, 0x01],
        [0x01, 0x20] => [0x41, 0x20, 0x00, 0x00, 0x00, 0x01],
        [0x01, 0x40] => [0x41, 0x40, 0x40, 0x00, 0x00, 0x00],
        [0x01, 0x05] => [0x41, 0x05, 130],
        [0x01, 0x0C] => [0x41, 0x0C, 0x0C, 0x80],
        [0x01, 0x0D] => [0x41, 0x0D, 0],
        [0x01, 0x42] => [0x41, 0x42, 0x37, 0x78],
        _ => null,
    };
}

/// <summary>K+DCAN-Kabel in Stellung D-CAN: KWP-Telegramme mit 115200 Baud, kein Echo.</summary>
internal sealed class DcanCable(EcuResponder ecus) : IKLineTransport
{
    private readonly ByteQueue _rx = new();

    public List<byte[]> Requests { get; } = [];

    public string Name => "COM5";

    public bool IsSimulated => false;

    public bool IsOpen { get; private set; }

    public LineSettings? CurrentSettings { get; private set; }

    public Task OpenAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        IsOpen = true;
        return ConfigureAsync(settings, cancellationToken);
    }

    public Task ConfigureAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        CurrentSettings = settings;
        return Task.CompletedTask;
    }

    public Task CloseAsync()
    {
        IsOpen = false;
        return Task.CompletedTask;
    }

    public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        if (CurrentSettings?.BaudRate != 115200)
        {
            return Task.CompletedTask; // Falsche Leitung: Das Kabel sendet nichts auf CAN.
        }

        var message = KwpFrame.Decode(data.Span);
        Requests.Add(message.Data);
        if (ecus(message.Target!.Value, message.Data) is { } reply)
        {
            _rx.Enqueue(KwpFrame.EncodeLong(0xF1, message.Target.Value, reply));
        }

        return Task.CompletedTask;
    }

    public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken) => _rx.ReadAsync(buffer, timeout, cancellationToken);

    public Task SendWakeupAsync(TimeSpan low, TimeSpan high, CancellationToken cancellationToken) => Task.CompletedTask;

    public void DiscardInput() => _rx.Clear();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>
/// SLCAN-Adapter mit Steuergeräten am CAN: UDS über ISO-TP (VAG und BMW) und KWP2000 über TP2.0.
/// </summary>
internal sealed class SlcanAdapter : IKLineTransport
{
    private readonly ByteQueue _rx = new();
    private readonly StringBuilder _command = new();
    private readonly Dictionary<uint, List<byte>> _incoming = [];
    private readonly Dictionary<uint, int> _expected = [];
    private readonly Dictionary<uint, Queue<CanFrame>> _pending = [];
    private bool _onBus;

    /// <summary>UDS/OBD: Anfragekennung → Antwort. Schlüssel (Tx, Rx).</summary>
    public Dictionary<uint, (uint Rx, Func<byte[], byte[]?> Respond)> IsoTp { get; } = [];

    /// <summary>BMW D-CAN: Steuergeräteadresse → Antwort.</summary>
    public Dictionary<byte, Func<byte[], byte[]?>> Bmw { get; } = [];

    /// <summary>TP2.0: logische Adresse → Antwort.</summary>
    public Dictionary<byte, Func<byte[], byte[]?>> Tp20 { get; } = [];

    public List<string> Commands { get; } = [];

    /// <summary>Trennt die Verbindung (0xA8), sobald so viele Botschaften beantwortet sind.</summary>
    public int? DisconnectAfter { get; set; }

    public string Name => "COM7";

    public bool IsSimulated => false;

    public bool IsOpen { get; private set; }

    public LineSettings? CurrentSettings { get; private set; }

    public Task OpenAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        IsOpen = true;
        CurrentSettings = settings;
        return Task.CompletedTask;
    }

    public Task ConfigureAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        CurrentSettings = settings;
        return Task.CompletedTask;
    }

    public Task CloseAsync()
    {
        IsOpen = false;
        return Task.CompletedTask;
    }

    public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        foreach (var c in Encoding.ASCII.GetString(data.Span))
        {
            if (c != '\r')
            {
                _command.Append(c);
                continue;
            }

            var command = _command.ToString();
            _command.Clear();
            Commands.Add(command);
            Handle(command);
        }

        return Task.CompletedTask;
    }

    public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken) => _rx.ReadAsync(buffer, timeout, cancellationToken);

    public Task SendWakeupAsync(TimeSpan low, TimeSpan high, CancellationToken cancellationToken) => Task.CompletedTask;

    public void DiscardInput() => _rx.Clear();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private void Handle(string command)
    {
        switch (command)
        {
            case "O":
                _onBus = Commands.Contains("S6");
                _rx.Enqueue("\r"u8);
                return;
            case "C":
                _onBus = false;
                _rx.Enqueue("\r"u8);
                return;
        }

        if (command.StartsWith('S'))
        {
            _rx.Enqueue("\r"u8);
            return;
        }

        _rx.Enqueue("z\r"u8);
        if (!_onBus || !command.StartsWith('t'))
        {
            return;
        }

        var id = Convert.ToUInt32(command[1..4], 16);
        var bytes = Convert.FromHexString(command[5..(5 + (2 * (command[4] - '0')))]);
        if (id == 0x200)
        {
            Tp20Setup(bytes);
        }
        else if (_tp20 is { } channel && id == channel.Tx)
        {
            Tp20Data(bytes, channel);
        }
        else if (id == 0x6F1 && Bmw.TryGetValue(bytes[0], out var bmw))
        {
            IsoTpFrame(id | ((uint)bytes[0] << 16), 0x600u + bytes[0], bytes[1..], 0xF1, bmw);
        }
        else if (IsoTp.TryGetValue(id, out var ecu))
        {
            IsoTpFrame(id, ecu.Rx, bytes, null, ecu.Respond);
        }
    }

    private void Send(uint id, params byte[] data) => _rx.Enqueue(Encoding.ASCII.GetBytes($"t{id:X3}{data.Length}{Convert.ToHexString(data)}\r"));

    // ---- ISO-TP ----

    private void IsoTpFrame(uint key, uint rx, byte[] data, byte? extended, Func<byte[], byte[]?> respond)
    {
        byte[] head = extended is { } e ? [e] : [];
        switch (data[0] >> 4)
        {
            case 0:
                Reply(data[1..(1 + (data[0] & 0x0F))]);
                break;
            case 1:
                _expected[key] = ((data[0] & 0x0F) << 8) | data[1];
                _incoming[key] = [.. data[2..]];
                Send(rx, [.. head, 0x30, 0x02, 0x00]);
                break;
            case 2:
                var list = _incoming[key];
                list.AddRange(data[1..]);
                if (list.Count >= _expected[key])
                {
                    Reply([.. list.Take(_expected[key])]);
                }
                else if ((data[0] & 0x0F) % 2 == 0)
                {
                    Send(rx, [.. head, 0x30, 0x02, 0x00]);
                }

                break;
            case 3:
                while (_pending[key].TryDequeue(out var frame))
                {
                    Send(frame.Id, frame.Data);
                }

                break;
        }

        void Reply(byte[] request)
        {
            if (respond(request) is not { } reply)
            {
                return;
            }

            var room = 8 - head.Length;
            if (reply.Length < room)
            {
                Send(rx, [.. head, (byte)reply.Length, .. reply]);
                return;
            }

            Send(rx, [.. head, (byte)(0x10 | (reply.Length >> 8)), (byte)reply.Length, .. reply[..(room - 2)]]);
            var queue = _pending[key] = new Queue<CanFrame>();
            var sequence = 1;
            for (var i = room - 2; i < reply.Length; i += room - 1)
            {
                queue.Enqueue(new CanFrame(rx, [.. head, (byte)(0x20 | (sequence++ & 0x0F)), .. reply[i..Math.Min(reply.Length, i + room - 1)]]));
            }
        }
    }

    // ---- TP2.0 ----

    private sealed record Channel(uint Tx, uint Rx, Func<byte[], byte[]?> Respond)
    {
        public int RxSequence { get; set; }

        public int TxSequence { get; set; }

        public List<byte> Data { get; } = [];

        public int Answered { get; set; }
    }

    private Channel? _tp20;

    private void Tp20Setup(byte[] data)
    {
        if (!Tp20.TryGetValue(data[0], out var respond))
        {
            return;
        }

        var rx = (uint)(data[4] | (data[5] << 8));
        _tp20 = new Channel(0x740, rx, respond);
        Send(0x200u + data[0], 0x00, 0xD0, 0x00, 0x03, 0x40, 0x07, 0x01);
    }

    private void Tp20Data(byte[] data, Channel channel)
    {
        switch (data[0])
        {
            case 0xA0 or 0xA3:
                Send(channel.Rx, 0xA1, 0x0F, 0x8A, 0xFF, 0x32, 0xFF);
                return;
            case 0xA8:
                _tp20 = null;
                return;
        }

        var opcode = data[0] >> 4;
        if (opcode is 0x9 or 0xB)
        {
            return;
        }

        channel.RxSequence++;
        channel.Data.AddRange(data[1..]);
        if (opcode is 0 or 1)
        {
            Send(channel.Rx, (byte)(0xB0 | (channel.RxSequence & 0x0F)));
        }

        if (opcode is not (1 or 3))
        {
            return;
        }

        var length = (channel.Data[0] << 8) | channel.Data[1];
        byte[] request = [.. channel.Data.Skip(2).Take(length)];
        channel.Data.Clear();
        if (channel.Answered == DisconnectAfter)
        {
            Send(channel.Rx, 0xA8);
            _tp20 = null;
            DisconnectAfter = null;
            return;
        }

        channel.Answered++;
        if (channel.Respond(request) is not { } reply)
        {
            return;
        }

        byte[] message = [(byte)(reply.Length >> 8), (byte)reply.Length, .. reply];
        for (var i = 0; i < message.Length; i += 7)
        {
            var last = i + 7 >= message.Length;
            Send(channel.Rx, [(byte)((last ? 0x10 : 0x20) | (channel.TxSequence++ & 0x0F)), .. message[i..Math.Min(message.Length, i + 7)]]);
        }
    }
}

/// <summary>BMW F-Serie am Netzwerkkabel: HSFZ-Rahmen über TCP und Kennungsantwort über UDP (nur 127.0.0.1).</summary>
internal sealed class EnetCar : IAsyncDisposable
{
    private readonly EcuResponder _ecus;
    private readonly TcpListener _tcp = new(IPAddress.Loopback, 0);
    private readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _server;
    private readonly Task _announcer;

    public EnetCar(EcuResponder ecus, string vin)
    {
        _ecus = ecus;
        _tcp.Start();
        _server = Task.Run(ServeAsync);
        _announcer = Task.Run(() => AnnounceAsync(vin));
    }

    public int Port => ((IPEndPoint)_tcp.LocalEndpoint).Port;

    public IPEndPoint DiscoveryEndpoint => (IPEndPoint)_udp.Client.LocalEndPoint!;

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _tcp.Stop();
        _udp.Dispose();
        await Task.WhenAll(_server, _announcer);
        _stop.Dispose();
    }

    private async Task AnnounceAsync(string vin)
    {
        try
        {
            while (true)
            {
                var request = await _udp.ReceiveAsync(_stop.Token);
                if (request.Buffer.AsSpan().SequenceEqual(new byte[] { 0, 0, 0, 0, 0, 0x11 }))
                {
                    var text = Encoding.ASCII.GetBytes($"DIAGADR10BMWMAC001122334455BMWVIN{vin}");
                    await _udp.SendAsync(new byte[] { 0, 0, 0, (byte)text.Length, 0, 0x11 }.Concat(text).ToArray(), request.RemoteEndPoint, _stop.Token);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // Test beendet.
        }
    }

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                using var client = await _tcp.AcceptTcpClientAsync(_stop.Token);
                var stream = client.GetStream();
                try
                {
                    while (true)
                    {
                        var header = new byte[6];
                        await stream.ReadExactlyAsync(header, _stop.Token);
                        var body = new byte[BinaryPrimitives.ReadInt32BigEndian(header)];
                        await stream.ReadExactlyAsync(body, _stop.Token);

                        // Quittung (Art 2) mit der gespiegelten Anfrage, danach die Antwort mit getauschten Adressen.
                        await stream.WriteAsync(Frame(2, body), _stop.Token);
                        var reply = _ecus(body[1], body[2..]);
                        await stream.WriteAsync(reply is null ? Frame(0x42, []) : Frame(1, [body[1], body[0], .. reply]), _stop.Token);
                    }
                }
                catch (Exception ex) when (ex is IOException)
                {
                    // Tester hat getrennt: auf die nächste Verbindung warten.
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or InvalidOperationException)
        {
            // Test beendet.
        }
    }

    private static byte[] Frame(short type, byte[] body)
    {
        var frame = new byte[6 + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, body.Length);
        BinaryPrimitives.WriteInt16BigEndian(frame.AsSpan(4), type);
        body.CopyTo(frame, 6);
        return frame;
    }
}

/// <summary>KWP1281-Steuergerät an der K-Line: 5-Baud-Reizung, Byte-Quittungen, Blockzähler.</summary>
internal sealed class Kwp1281Ecu : IKLineTransport
{
    private readonly ByteQueue _toTester = new();
    private readonly ByteQueue _toEcu = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<bool> _bits = [];
    private readonly TimeSpan _bitTime;
    private Task _session = Task.CompletedTask;
    private byte _counter;

    public Kwp1281Ecu(TimeSpan bitTime) => _bitTime = bitTime;

    public required byte Address { get; init; }

    /// <summary>Kennungsblöcke nach der Reizung.</summary>
    public required IReadOnlyList<string> Identification { get; init; }

    /// <summary>Fehlerblock; leer = das Steuergerät lehnt die Anfrage ab.</summary>
    public byte[] Faults { get; set; } = [0xFF, 0xFF, 0x88];

    /// <summary>Einmalige Pause vor der nächsten Antwort: eine Störung auf der Leitung.</summary>
    public TimeSpan Hiccup { get; set; }

    /// <summary>Messwertgruppen: Nummer → vier Tripel (Formel, a, b).</summary>
    public Dictionary<byte, byte[]> Groups { get; } = [];

    /// <summary>Bauteilnummern der Stellglieddiagnose, eine je Anfrage; danach nur noch Quittung.</summary>
    public Queue<int> Actuators { get; } = [];

    /// <summary>Baudrate, mit der das Steuergerät antwortet.</summary>
    public int BaudRate { get; init; } = 10400;

    public int Sessions { get; private set; }

    public int KeepAlives { get; private set; }

    public string Name => "COM5";

    public bool IsSimulated => false;

    public bool IsOpen { get; private set; }

    public LineSettings? CurrentSettings { get; private set; }

    public Task OpenAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        IsOpen = true;
        CurrentSettings = settings;
        return Task.CompletedTask;
    }

    public Task ConfigureAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        CurrentSettings = settings;
        return Task.CompletedTask;
    }

    public async Task CloseAsync()
    {
        IsOpen = false;
        await _stop.CancelAsync();
        await _session;
    }

    public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        _toTester.Enqueue(data.Span); // Echo der Eindrahtleitung
        _toEcu.Enqueue(data.Span);
        return Task.CompletedTask;
    }

    public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken) => _toTester.ReadAsync(buffer, timeout, cancellationToken);

    /// <summary>Nimmt die Low-/High-Phasen auf und baut daraus die 10 Bit der Reizung zusammen.</summary>
    public async Task SendWakeupAsync(TimeSpan low, TimeSpan high, CancellationToken cancellationToken)
    {
        _bits.AddRange(Enumerable.Repeat(false, (int)Math.Round(low / _bitTime)));
        _bits.AddRange(Enumerable.Repeat(true, (int)Math.Round(high / _bitTime)));
        if (_bits.Count < 10)
        {
            return;
        }

        var address = Enumerable.Range(0, 7).Sum(i => _bits[1 + i] ? 1 << i : 0);
        var valid = _bits.Count == 10 && !_bits[0] && _bits[9] && _bits.Skip(1).Take(8).Count(b => b) % 2 == 1;
        _bits.Clear();
        await _session;
        _toTester.Clear(); // wie SerialKLineTransport: Die Reizung verwirft, was noch im Empfang liegt.
        if (valid && address == Address && CurrentSettings?.BaudRate == BaudRate)
        {
            _toEcu.Clear();
            Sessions++;
            _session = Task.Run(() => RunAsync(_stop.Token), CancellationToken.None);
        }
    }

    public void DiscardInput() => _toTester.Clear();

    public ValueTask DisposeAsync()
    {
        _stop.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task RunAsync(CancellationToken token)
    {
        try
        {
            _counter = 0;
            _toTester.Enqueue([0x55, 0x01, 0x8A]);
            Assert.Equal(0x75, await ReadAsync(token)); // Komplement des zweiten Keybytes
            foreach (var text in Identification)
            {
                await SendBlockAsync(0xF6, Encoding.ASCII.GetBytes(text), token);
                Assert.Equal(0x09, (await ReceiveBlockAsync(token)).Title);
            }

            await SendBlockAsync(0x09, [], token);
            while (true)
            {
                var (title, data) = await ReceiveBlockAsync(token);
                var pause = Hiccup;
                Hiccup = TimeSpan.Zero;
                await Task.Delay(pause, token);
                switch (title)
                {
                    case 0x06:
                        return;
                    case 0x07:
                        await SendBlockAsync(Faults.Length > 0 ? (byte)0xFC : (byte)0x0A, Faults, token);
                        break;
                    case 0x05:
                        Faults = [0xFF, 0xFF, 0x88];
                        await SendBlockAsync(0x09, [], token);
                        break;
                    case 0x04 when Actuators.TryDequeue(out var part):
                        await SendBlockAsync(0xF5, [(byte)(part >> 8), (byte)part], token);
                        break;
                    case 0x29 when Groups.TryGetValue(data[0], out var group):
                        await SendBlockAsync(0xE7, group, token);
                        break;
                    case 0x29:
                        await SendBlockAsync(0x0A, [], token);
                        break;
                    default:
                        KeepAlives++;
                        await SendBlockAsync(0x09, [], token);
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            // Sitzung abgelaufen oder Test beendet.
        }
    }

    private async Task<byte> ReadAsync(CancellationToken token)
    {
        var one = new byte[1];
        return await _toEcu.ReadAsync(one, TimeSpan.FromSeconds(1), token) == 1 ? one[0] : throw new TimeoutException();
    }

    private async Task SendBlockAsync(byte title, byte[] data, CancellationToken token)
    {
        byte[] block = [(byte)(data.Length + 3), ++_counter, title, .. data, 0x03];
        for (var i = 0; i < block.Length; i++)
        {
            _toTester.Enqueue([block[i]]);
            if (i < block.Length - 1)
            {
                Assert.Equal((byte)~block[i], await ReadAsync(token));
            }
        }
    }

    private async Task<(byte Title, byte[] Data)> ReceiveBlockAsync(CancellationToken token)
    {
        var length = await ReadAsync(token);
        _toTester.Enqueue([(byte)~length]);
        var block = new byte[length];
        for (var i = 0; i < length; i++)
        {
            block[i] = await ReadAsync(token);
            if (i < length - 1)
            {
                _toTester.Enqueue([(byte)~block[i]]);
            }
        }

        Assert.Equal((byte)(_counter + 1), block[0]);
        _counter = block[0];
        Assert.Equal(0x03, block[^1]);
        return (block[1], block[2..^1]);
    }
}
