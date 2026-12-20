using E46.Core;
using E46.Core.Profiles;
using E46.Core.Tracing;
using E46.Core.Transport;
using E46.Protocols;
using E46.Protocols.Bus;
using E46.Protocols.Ds2;
using E46.Protocols.Link;

namespace E46.Tests;

public sealed class LinkAndPolicyTests
{
    private static readonly LineSettings Ds2Line = new()
    {
        Id = "ds2",
        BaudRate = 9600,
        Parity = SerialParity.Even,
        ResponseTimeoutMs = 150,
        InterByteTimeoutMs = 30,
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Link_AutoEcho_DetectsEcho()
    {
        var transport = new ScriptedTransport { Echo = true, Responder = _ => Hex.Parse("80 05 A0 01 24") };
        var link = new KLineLink(transport, NullTraceSink.Instance, EchoMode.Auto);
        var client = new Ds2Client(link, NullTraceSink.Instance);

        var response = await client.RequestAsync(0x80, new byte[] { 0x00 }, Ds2Line, "KOMBI", Ct);

        Assert.True(link.EchoDetected);
        Assert.True(response.IsOk);
        Assert.Equal([0x01], response.Payload);
    }

    [Fact]
    public async Task Link_AutoEcho_WithoutEcho_ReusesResponseBytes()
    {
        // Ohne Echo beginnt die Antwort mit demselben Adressbyte (0x80) wie die Anfrage –
        // die Erkennung muss die gelesenen Bytes als Antwort zurückstellen.
        var transport = new ScriptedTransport { Echo = false, Responder = _ => Hex.Parse("80 05 A0 01 24") };
        var link = new KLineLink(transport, NullTraceSink.Instance, EchoMode.Auto);
        var client = new Ds2Client(link, NullTraceSink.Instance);

        var response = await client.RequestAsync(0x80, new byte[] { 0x00 }, Ds2Line, "KOMBI", Ct);

        Assert.False(link.EchoDetected);
        Assert.Equal([0x01], response.Payload);
    }

    [Fact]
    public async Task Link_ExpectEcho_MismatchIsReported()
    {
        var transport = new ScriptedTransport { Echo = true, EchoFilter = b => [.. b[..^1], (byte)(b[^1] ^ 0xFF)] };
        var link = new KLineLink(transport, NullTraceSink.Instance, EchoMode.Expect);
        var client = new Ds2Client(link, NullTraceSink.Instance);

        await Assert.ThrowsAsync<EchoMismatchException>(() => client.RequestAsync(0x80, new byte[] { 0x00 }, Ds2Line, "KOMBI", Ct));
    }

    [Fact]
    public async Task Link_IncompleteResponse_TimesOutWithPartialData()
    {
        var transport = new ScriptedTransport { Echo = true, Responder = _ => Hex.Parse("80 08 A0") };
        var link = new KLineLink(transport, NullTraceSink.Instance, EchoMode.Expect);
        var client = new Ds2Client(link, NullTraceSink.Instance);

        var ex = await Assert.ThrowsAsync<EcuTimeoutException>(() => client.RequestAsync(0x80, new byte[] { 0x00 }, Ds2Line, "KOMBI", Ct));
        Assert.Equal("80 08 A0", Hex.Format(ex.PartialData));
    }

    [Theory]
    [InlineData("81")]
    [InlineData("82")]
    [InlineData("3E")]
    [InlineData("10 81")]
    [InlineData("1A 80")]
    [InlineData("21 01")]
    [InlineData("22 10 01")]
    [InlineData("18 00 FF 00")]
    public void ReadOnlyPolicy_AllowsReadingServices(string request)
    {
        Assert.True(RequestPolicy.ReadOnly.IsAllowed(EcuProtocol.Kwp2000, Hex.Parse(request), out _));
    }

    [Theory]
    [InlineData("10 85")] // Programmiersitzung
    [InlineData("10")] // Sitzung ohne Angabe
    [InlineData("11 01")] // ECU-Reset
    [InlineData("14 FF 00")] // Fehlerspeicher löschen (erst Phase 2)
    [InlineData("27 01")] // Security Access
    [InlineData("2E 10 01 00")] // Schreiben
    [InlineData("30 01 07")] // Stellglied ansteuern
    [InlineData("31 01")] // Routine starten
    [InlineData("34 00 00 00 00")] // Download anfordern
    [InlineData("36 01 02")] // Daten übertragen
    [InlineData("3B 01 00")] // Schreiben (Local Identifier)
    [InlineData("3D 00 00 00 01 00")] // Speicher schreiben
    public void ReadOnlyPolicy_BlocksEverythingElse(string request)
    {
        Assert.False(RequestPolicy.ReadOnly.IsAllowed(EcuProtocol.Kwp2000, Hex.Parse(request), out var reason));
        Assert.NotEmpty(reason);
    }

    [Theory]
    [InlineData("05")]
    [InlineData("09 00")]
    [InlineData("0C 01")]
    public void ReadOnlyPolicy_BlocksDs2Writes(string request)
    {
        Assert.False(RequestPolicy.ReadOnly.IsAllowed(EcuProtocol.Ds2, Hex.Parse(request), out _));
    }

    [Fact]
    public async Task Bus_BlockedRequest_NeverReachesTheWire()
    {
        var profile = TestVehicle.FastProfile();
        var transport = new ScriptedTransport();
        var trace = new TraceBuffer();
        await using var bus = new DiagnosticBus(transport, profile, trace, new BusOptions { KeepAlive = false });
        await bus.ConnectAsync(Ct);

        await Assert.ThrowsAsync<RequestBlockedException>(() =>
            bus.RequestAsync(profile.GetEcu("DDE"), Hex.Parse("34 00 00 00 00"), Ct));
        await Assert.ThrowsAsync<RequestBlockedException>(() =>
            bus.RequestAsync(profile.GetEcu("GM5"), Hex.Parse("09 00 01"), Ct));

        Assert.Empty(transport.Writes);
        Assert.Equal(0, transport.Wakeups);
        Assert.DoesNotContain(trace.Snapshot(), e => e.Kind == TraceKind.Tx);
        Assert.Equal(2, bus.Statistics.Blocked);
    }
}
