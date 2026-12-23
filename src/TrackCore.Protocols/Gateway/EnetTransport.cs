using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace TrackCore.Protocols.Gateway;

/// <summary>Fahrzeug, das sich im Netzwerk gemeldet hat.</summary>
public sealed record EnetVehicle(IPAddress Address, string? Vin);

/// <summary>
/// BMW F- und G-Serie über das ENET-Kabel (Ethernet am OBD-Stecker): Diagnosebotschaften in HSFZ-Rahmen
/// über TCP, Port 6801. Rahmen: Länge (4 Byte), Art (2 Byte), Quelle, Ziel, Daten.
/// </summary>
public sealed partial class EnetTransport(IPAddress address, int port = EnetTransport.DiagnosticPort) : GatewayTransport
{
    public const int DiagnosticPort = 6801;
    public const int DiscoveryPort = 6811;
    private const byte Tester = 0xF4;
    private const int TypeData = 0x0001;
    private const int TypeAcknowledge = 0x0002;
    private const int MaxPayload = 0x10000;

    private TcpClient? _client;
    private NetworkStream? _stream;

    public override string Name => $"ENET {address}";

    /// <summary>Sucht Fahrzeuge an allen Netzwerkanschlüssen (UDP-Rundruf). Sendet nur die Kennungsabfrage.</summary>
    public static async Task<IReadOnlyList<EnetVehicle>> DiscoverAsync(TimeSpan timeout, CancellationToken cancellationToken, IPEndPoint? endpoint = null)
    {
        var found = new Dictionary<IPAddress, EnetVehicle>();
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true };
        byte[] request = [0, 0, 0, 0, 0, 0x11];
        foreach (var target in endpoint is null ? BroadcastTargets() : [endpoint])
        {
            try
            {
                await udp.SendAsync(request, target, cancellationToken).ConfigureAwait(false);
            }
            catch (SocketException)
            {
                // Anschluss ohne Verbindung: nächster.
            }
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            while (true)
            {
                var reply = await udp.ReceiveAsync(limit.Token).ConfigureAwait(false);
                if (ParseIdentification(reply.Buffer, out var vin))
                {
                    found[reply.RemoteEndPoint.Address] = new EnetVehicle(reply.RemoteEndPoint.Address, vin);
                    if (endpoint is not null)
                    {
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Suchzeit abgelaufen.
        }
        catch (SocketException)
        {
            // Rundruf wurde abgewiesen (z. B. kein Netzwerk).
        }

        return [.. found.Values];
    }

    /// <summary>Antwort auf die Kennungsabfrage: „DIAGADR10BMWMAC…BMWVIN…“.</summary>
    public static bool ParseIdentification(ReadOnlySpan<byte> datagram, out string? vin)
    {
        vin = null;
        if (datagram.Length < 6 || datagram[5] != 0x11)
        {
            return false;
        }

        var text = Encoding.ASCII.GetString(datagram[6..]);
        if (!text.Contains("DIAGADR", StringComparison.Ordinal))
        {
            return false;
        }

        var match = VinPattern().Match(text);
        vin = match.Success ? match.Groups[1].Value : null;
        return true;
    }

    protected override async Task OpenCoreAsync(CancellationToken cancellationToken)
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(3));
            await client.ConnectAsync(address, port, limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            client.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            throw new IOException($"Kein Fahrzeug unter {address}:{port} erreichbar.", ex);
        }

        _client = client;
        _stream = client.GetStream();
    }

    protected override Task CloseCoreAsync()
    {
        _client?.Dispose();
        _client = null;
        _stream = null;
        return Task.CompletedTask;
    }

    protected override async Task SendCoreAsync(byte target, byte[] data, CancellationToken cancellationToken)
    {
        var frame = new byte[8 + data.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, data.Length + 2);
        BinaryPrimitives.WriteInt16BigEndian(frame.AsSpan(4), TypeData);
        frame[6] = Tester;
        frame[7] = target;
        data.CopyTo(frame, 8);
        await Stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
    }

    protected override async Task<byte[]?> ReceiveCoreAsync(byte target, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            while (true)
            {
                var header = new byte[6];
                await Stream.ReadExactlyAsync(header, limit.Token).ConfigureAwait(false);
                var length = BinaryPrimitives.ReadInt32BigEndian(header);
                var type = BinaryPrimitives.ReadInt16BigEndian(header.AsSpan(4));
                if (length is < 0 or > MaxPayload)
                {
                    throw new FrameFormatException($"ENET: ungültige Länge {length}.");
                }

                // Kopf ist gelesen: Rest gehört dazu und wird ohne das kurze Zeitlimit abgeholt.
                var payload = new byte[length];
                await Stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
                if (type == TypeData && length > 2 && payload[0] == target)
                {
                    return payload[2..];
                }

                if (type >= 0x40)
                {
                    // Gateway kennt das Ziel nicht oder lehnt ab: für den Bus wie „keine Antwort“.
                    return null;
                }

                _ = type == TypeAcknowledge;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (IOException ex)
        {
            throw new EcuTimeoutException($"ENET-Verbindung unterbrochen: {ex.Message}", []);
        }
    }

    private NetworkStream Stream => _stream ?? throw new InvalidOperationException("ENET ist nicht verbunden.");

    private static IEnumerable<IPEndPoint> BroadcastTargets()
    {
        yield return new IPEndPoint(IPAddress.Broadcast, DiscoveryPort);
        foreach (var info in NetworkInterface.GetAllNetworkInterfaces()
                     .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                     .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                     .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork))
        {
            var ip = info.Address.GetAddressBytes();
            var mask = info.IPv4Mask.GetAddressBytes();
            yield return new IPEndPoint(new IPAddress([.. ip.Zip(mask, (a, m) => (byte)(a | ~m))]), DiscoveryPort);
        }
    }

    [GeneratedRegex("BMWVIN([A-HJ-NPR-Z0-9]{17})")]
    private static partial Regex VinPattern();
}
