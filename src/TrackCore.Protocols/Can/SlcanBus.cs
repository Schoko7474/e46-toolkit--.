using System.Globalization;
using System.Text;
using TrackCore.Core.Transport;

namespace TrackCore.Protocols.Can;

/// <summary>
/// CAN über einen seriellen Adapter mit SLCAN-Befehlssatz (Lawicel-ASCII: CANable, USBtin, CANUSB …).
/// Ein K+DCAN-Kabel kann das nicht: Es übersetzt auf CAN nur das BMW-Protokoll.
/// </summary>
public sealed class SlcanBus(IKLineTransport serial) : ICanBus
{
    private const int MaxLine = 64;
    private readonly byte[] _one = new byte[1];
    private readonly StringBuilder _line = new();

    /// <summary>Einstellungen des virtuellen COM-Ports (USB-Adapter ignorieren die Baudrate).</summary>
    public static LineSettings SerialLine { get; } = new() { Id = "slcan", BaudRate = 115200 };

    public string Name => $"{serial.Name} · SLCAN";

    public bool IsOpen { get; private set; }

    public async Task OpenAsync(int bitrate, CancellationToken cancellationToken)
    {
        var speed = bitrate switch
        {
            100_000 => '3',
            125_000 => '4',
            250_000 => '5',
            500_000 => '6',
            1_000_000 => '8',
            _ => throw new ArgumentOutOfRangeException(nameof(bitrate), bitrate, "Bitrate kennt SLCAN nicht."),
        };
        await serial.OpenAsync(SerialLine, cancellationToken).ConfigureAwait(false);
        await CommandAsync("C", cancellationToken).ConfigureAwait(false);
        await CommandAsync($"S{speed}", cancellationToken).ConfigureAwait(false);
        await CommandAsync("O", cancellationToken).ConfigureAwait(false);
        serial.DiscardInput();
        _line.Clear();
        IsOpen = true;
    }

    public Task SendAsync(CanFrame frame, CancellationToken cancellationToken) => CommandAsync(Encode(frame), cancellationToken);

    public async Task<CanFrame?> ReceiveAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (true)
        {
            var left = deadline - Environment.TickCount64;
            if (await serial.ReadAsync(_one, TimeSpan.FromMilliseconds(Math.Max(1, left)), cancellationToken).ConfigureAwait(false) == 0)
            {
                if (left <= 0)
                {
                    return null;
                }

                continue;
            }

            var c = (char)_one[0];
            if (c is '\r' or '\a')
            {
                var text = _line.ToString();
                _line.Clear();
                if (TryDecode(text, out var frame))
                {
                    return frame;
                }
            }
            else if (_line.Length < MaxLine)
            {
                _line.Append(c);
            }

            if (left <= 0)
            {
                return null;
            }
        }
    }

    public void DiscardInput()
    {
        _line.Clear();
        serial.DiscardInput();
    }

    public async Task CloseAsync()
    {
        if (IsOpen)
        {
            IsOpen = false;
            await CommandAsync("C", CancellationToken.None).ConfigureAwait(false);
        }

        await serial.CloseAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
        await serial.DisposeAsync().ConfigureAwait(false);
    }

    public static string Encode(CanFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame.Id > 0x7FF || frame.Data.Length > 8)
        {
            throw new ArgumentException("Nur 11-Bit-Kennungen mit höchstens 8 Datenbytes.", nameof(frame));
        }

        return string.Create(CultureInfo.InvariantCulture, $"t{frame.Id:X3}{frame.Data.Length}{Convert.ToHexString(frame.Data)}");
    }

    public static bool TryDecode(string text, out CanFrame? frame)
    {
        ArgumentNullException.ThrowIfNull(text);
        frame = null;
        if (text.Length < 5 || text[0] != 't' || text[4] is < '0' or > '8')
        {
            return false;
        }

        var length = text[4] - '0';
        if (text.Length < 5 + (2 * length) || !uint.TryParse(text.AsSpan(1, 3), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id))
        {
            return false;
        }

        var hex = text.AsSpan(5, 2 * length);
        foreach (var c in hex)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        frame = new CanFrame(id, Convert.FromHexString(hex));
        return true;
    }

    private Task CommandAsync(string command, CancellationToken cancellationToken) =>
        serial.WriteAsync(Encoding.ASCII.GetBytes(command + "\r"), cancellationToken);
}
