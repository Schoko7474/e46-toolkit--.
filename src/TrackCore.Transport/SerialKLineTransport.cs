using System.IO.Ports;
using TrackCore.Core.Transport;

namespace TrackCore.Transport;

/// <summary>Zusätzliche Einstellungen für das K+DCAN-Kabel.</summary>
public sealed record SerialOptions
{
    /// <summary>DTR-Leitung setzen. Manche Kabel schalten damit zwischen K-Line und D-CAN um.</summary>
    public bool Dtr { get; init; }

    /// <summary>RTS-Leitung setzen.</summary>
    public bool Rts { get; init; }
}

/// <summary>
/// K-Line über ein FTDI-basiertes K+DCAN-Kabel (virtueller COM-Port).
/// Ein Hintergrund-Thread liest fortlaufend in eine Warteschlange – damit sind Timeouts
/// unabhängig von den Eigenheiten von SerialPort unter Windows.
/// </summary>
public sealed class SerialKLineTransport : IKLineTransport
{
    private readonly ByteQueue _rx = new();
    private readonly SerialOptions _options;
    private SerialPort? _port;
    private Thread? _reader;
    private volatile bool _running;

    public SerialKLineTransport(string portName, SerialOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(portName);
        PortName = portName;
        _options = options ?? new SerialOptions();
    }

    public string PortName { get; }

    public string Name => $"{PortName} (K+DCAN, K-Line)";

    public bool IsSimulated => false;

    public bool IsOpen => _port?.IsOpen == true;

    public LineSettings? CurrentSettings { get; private set; }

    /// <summary>Letzter Lesefehler des Hintergrund-Threads (z. B. Kabel abgezogen).</summary>
    public string? LastError { get; private set; }

    public Task OpenAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (IsOpen)
        {
            return ConfigureAsync(settings, cancellationToken);
        }

        var port = new SerialPort(PortName)
        {
            Handshake = Handshake.None,
            ReadTimeout = 20,
            WriteTimeout = 2000,
            ReadBufferSize = 8192,
            WriteBufferSize = 2048,
        };
        Apply(port, settings);
        port.Open();
        port.DtrEnable = _options.Dtr;
        port.RtsEnable = _options.Rts;
        port.DiscardInBuffer();
        port.DiscardOutBuffer();

        _port = port;
        CurrentSettings = settings;
        _running = true;
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = $"K-Line {PortName}" };
        _reader.Start();
        return Task.CompletedTask;
    }

    public Task ConfigureAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var port = _port ?? throw new InvalidOperationException("Port ist nicht geöffnet.");
        Apply(port, settings);
        CurrentSettings = settings;
        DiscardInput();
        return Task.CompletedTask;
    }

    public async Task CloseAsync()
    {
        _running = false;
        var port = _port;
        _port = null;
        if (port is not null)
        {
            try
            {
                port.Close();
            }
            catch (IOException)
            {
                // Kabel bereits abgezogen.
            }

            port.Dispose();
        }

        if (_reader is { } reader)
        {
            await Task.Run(() => reader.Join(TimeSpan.FromSeconds(1))).ConfigureAwait(false);
        }

        _reader = null;
        CurrentSettings = null;
        _rx.Clear();
    }

    public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        var port = _port ?? throw new InvalidOperationException("Port ist nicht geöffnet.");
        var bytes = data.ToArray();
        return Task.Run(() => port.Write(bytes, 0, bytes.Length), cancellationToken);
    }

    public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken) =>
        _rx.ReadAsync(buffer, timeout, cancellationToken);

    public Task SendWakeupAsync(TimeSpan low, TimeSpan high, CancellationToken cancellationToken)
    {
        var port = _port ?? throw new InvalidOperationException("Port ist nicht geöffnet.");
        return Task.Run(
            () =>
            {
                port.BreakState = true;
                PreciseDelay.Wait(low);
                port.BreakState = false;
                PreciseDelay.Wait(high);

                // Das Break erzeugt über das Echo meist ein 0x00 mit Rahmenfehler: verwerfen.
                port.DiscardInBuffer();
                _rx.Clear();
            },
            cancellationToken);
    }

    public void DiscardInput()
    {
        try
        {
            _port?.DiscardInBuffer();
        }
        catch (InvalidOperationException)
        {
        }

        _rx.Clear();
    }

    public async ValueTask DisposeAsync() => await CloseAsync().ConfigureAwait(false);

    private static void Apply(SerialPort port, LineSettings settings)
    {
        port.BaudRate = settings.BaudRate;
        port.DataBits = settings.DataBits;
        port.Parity = settings.Parity switch
        {
            SerialParity.Even => Parity.Even,
            SerialParity.Odd => Parity.Odd,
            _ => Parity.None,
        };
        port.StopBits = settings.StopBits == 2 ? StopBits.Two : StopBits.One;
    }

    private void ReadLoop()
    {
        var buffer = new byte[512];
        while (_running)
        {
            var port = _port;
            if (port is null)
            {
                break;
            }

            try
            {
                var n = port.Read(buffer, 0, buffer.Length);
                if (n > 0)
                {
                    _rx.Enqueue(buffer.AsSpan(0, n));
                }
            }
            catch (TimeoutException)
            {
                // normal: nichts empfangen
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException)
            {
                if (_running)
                {
                    LastError = ex.Message;
                    Thread.Sleep(50);
                }
            }
        }
    }
}
