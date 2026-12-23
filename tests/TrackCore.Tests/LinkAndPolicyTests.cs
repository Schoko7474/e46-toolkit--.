using TrackCore.Core;
using TrackCore.Core.Profiles;
using TrackCore.Core.Tracing;
using TrackCore.Core.Transport;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;
using TrackCore.Protocols.Ds2;
using TrackCore.Protocols.Link;

namespace TrackCore.Tests;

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
    [InlineData("2C 10 00 0C")] // Messwerte lesen, eine bis zehn Kennungen
    [InlineData("2C 10 00 0C 00 8A 00 0B 00 C3 00 C2 00 88 00 50 00 55 00 05 00 66")]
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
    [InlineData("2C")] // 2C nur als reine Messwertabfrage
    [InlineData("2C 10")]
    [InlineData("2C 10 00")]
    [InlineData("2C 10 00 0C 00")]
    [InlineData("2C 01 00 0C")] // Kennung im Steuergerät anlegen
    [InlineData("2C F0 01 00 0C 02")]
    [InlineData("2C F0 04")] // angelegte Kennung löschen
    [InlineData("2C 10 00 01 00 02 00 03 00 04 00 05 00 06 00 07 00 08 00 09 00 0A 00 0B")] // elf Kennungen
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

    [Fact]
    public async Task Trennen_waehrend_laufender_Abfragen_meldet_Nicht_verbunden()
    {
        // Fahrzeugwechsel, während eine Seite noch liest: Jede wartende Abfrage endet mit einem Diagnosefehler,
        // den die Oberfläche anzeigt – nie mit einem Fehlertyp, der die App beendet.
        var (bus, _, _) = await TestVehicle.ConnectAsync();
        var ecu = bus.Profile.GetEcu("DDE");
        var requests = Enumerable.Range(0, 10).Select(_ => bus.RequestAsync(ecu, Hex.Parse("1A 80"), Ct)).ToList();
        var disconnect = bus.DisposeAsync();
        requests.AddRange(Enumerable.Range(0, 10).Select(_ => bus.RequestAsync(ecu, Hex.Parse("1A 80"), Ct)));
        await disconnect;
        foreach (var request in requests)
        {
            // Vor dem Trennen eingereihte Abfragen dürfen noch gelingen.
            if (await Record.ExceptionAsync(() => request) is { } ex)
            {
                Assert.IsAssignableFrom<DiagnosticException>(ex);
            }
        }

        await Assert.ThrowsAsync<NotConnectedException>(() => bus.RequestAsync(ecu, Hex.Parse("1A 80"), Ct));
    }
}
