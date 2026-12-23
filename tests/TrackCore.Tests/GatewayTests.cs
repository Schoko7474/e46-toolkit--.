using System.Net;
using System.Text;
using TrackCore.Core.Faults;
using TrackCore.Core.Profiles;
using TrackCore.Core.Transport;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;
using TrackCore.Protocols.Can;
using TrackCore.Protocols.Gateway;
using TrackCore.Protocols.Kwp;
using TrackCore.Protocols.Link;

namespace TrackCore.Tests;

/// <summary>D-CAN, ENET, TP2.0, UDS und KWP1281 gegen nachgebildete Steuergeräte.</summary>
public sealed class GatewayTests
{
    private const string Vin = "WVWZZZ1KZ6W123456";
    private static readonly TimeSpan BitTime = TimeSpan.FromMilliseconds(4);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<DiagnosticBus> ConnectAsync(IKLineTransport transport, LiveLink link, LiveCapabilities? capabilities = null, VehicleSpec? vehicle = null, bool safeRead = true, int retries = 0)
    {
        var profile = vehicle is null ? LiveProfiles.Probe(link, capabilities ?? new()) : LiveProfiles.Create(vehicle, link, capabilities ?? new());
        var bus = new DiagnosticBus(transport, profile, options: new BusOptions { EchoMode = EchoMode.None, SafeRead = safeRead, Retries = retries });
        await bus.ConnectAsync(Ct);
        return bus;
    }

    [Fact]
    public void Slcan_Rahmen_hin_und_zurueck()
    {
        var frame = new CanFrame(0x7E0, [0x02, 0x10, 0x03]);
        Assert.Equal("t7E03021003", SlcanBus.Encode(frame));
        Assert.True(SlcanBus.TryDecode("t7E83067F10AABB", out var decoded));
        Assert.Equal((0x7E8u, "067F10"), (decoded!.Id, Convert.ToHexString(decoded.Data)));
        Assert.False(SlcanBus.TryDecode("z", out _));
        Assert.False(SlcanBus.TryDecode("t7E8", out _));
        Assert.False(SlcanBus.TryDecode("t7E8302ZZ03", out _));
        Assert.Throws<ArgumentException>(() => SlcanBus.Encode(new CanFrame(0x800, [])));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(1500)]
    public void Kwp_Telegramme_aller_Laengen(int length)
    {
        byte[] data = [.. Enumerable.Range(0, length).Select(i => (byte)i)];
        var frame = KwpFrame.EncodeLong(0xF1, 0x12, data);
        Assert.Equal(frame.Length, KwpFrame.TotalLength(frame));
        var message = KwpFrame.Decode(frame);
        Assert.Equal((0xF1, 0x12), (message.Target!.Value, message.Source!.Value));
        Assert.Equal(data, message.Data);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(200)]
    [InlineData(400)]
    public async Task IsoTp_ueber_den_Adapter_mit_Mehrfachrahmen(int answerLength)
    {
        var adapter = new SlcanAdapter();
        byte[]? seen = null;
        byte[] answer = [0x62, 0xF1, 0x90, .. Enumerable.Range(0, answerLength).Select(i => (byte)(i * 7))];
        adapter.IsoTp[0x7E0] = (0x7E8, request =>
        {
            seen = request;
            return answer;
        });
        await using var bus = await ConnectAsync(new CanGatewayTransport(new SlcanBus(adapter), CanDialect.VagUds), LiveLink.VagUds);
        var ecu = bus.Profile.GetEcu(LiveProfiles.EngineId);
        var reply = await bus.RequestAsync(ecu, new byte[] { 0x22, 0xF1, 0x90 }, Ct);
        Assert.Equal(answer[1..], reply.Data);
        Assert.Equal(new byte[] { 0x22, 0xF1, 0x90 }, seen);
        Assert.Equal(["C", "S6", "O"], adapter.Commands.Take(3));

        // Auch lange Anfragen kommen vollständig an (Startrahmen, Flusssteuerung mit Blockgröße 2).
        byte[] request = [0x22, .. Enumerable.Range(0, 40).Select(i => (byte)i)];
        await bus.RequestAsync(ecu, request, Ct);
        Assert.Equal(request, seen);
    }

    [Fact]
    public async Task Uds_Steuergeraete_ohne_Antwort_und_Antwort_folgt()
    {
        var adapter = new SlcanAdapter();
        adapter.IsoTp[0x7E0] = (0x7E8, r => Ecus.Reject(r, 0x33));
        await using var bus = await ConnectAsync(new CanGatewayTransport(new SlcanBus(adapter), CanDialect.VagUds), LiveLink.VagUds);
        var rejected = await Assert.ThrowsAsync<NegativeResponseException>(() => bus.RequestAsync(bus.Profile.GetEcu("DDE"), new byte[] { 0x22, 0xF1, 0x90 }, Ct));
        Assert.Equal(0x33, rejected.ResponseCode);
        await Assert.ThrowsAsync<EcuTimeoutException>(() => bus.RequestAsync(bus.Profile.GetEcu("KOMBI"), new byte[] { 0x22, 0xF1, 0x90 }, Ct));
    }

    [Fact]
    public async Task Tp20_Kanal_mit_langen_Antworten_und_Neuaufbau_nach_Trennung()
    {
        var adapter = new SlcanAdapter();
        var ident = "03G906016B  R4 2,0L EDC G000SG  9526";
        byte[]? Engine(byte[] r) => r switch
        {
            [0x10, 0x89] => [0x50, 0x89],
            [0x1A, 0x9B] => Ecus.Ascii(ident, 0x5A, 0x9B),
            [0x1A, 0x90] => Ecus.Ascii(Vin, 0x5A, 0x90),
            [0x21, _] => [0x61, r[1], .. Enumerable.Range(0, 200).Select(i => (byte)i)],
            _ => Ecus.Reject(r),
        };
        adapter.Tp20[0x01] = Engine;
        adapter.Tp20[0x07] = r => r is [0x1A, 0x9B] ? Ecus.Ascii("1K0920863A  KOMBIINSTRUMENT", 0x5A, 0x9B) : r is [0x10, 0x89] ? [0x50, 0x89] : Ecus.Reject(r);
        await using var bus = await ConnectAsync(new CanGatewayTransport(new SlcanBus(adapter), CanDialect.VagTp20), LiveLink.VagTp20);
        var engine = bus.Profile.GetEcu("DDE");
        var scan = await EcuScanner.IdentifyAsync(bus, engine, Ct);
        Assert.Equal(ident.Replace("  ", " ", StringComparison.Ordinal), scan.Ident.Single().Value);
        Assert.Equal(201, (await bus.RequestAsync(engine, new byte[] { 0x21, 0x01 }, Ct)).Data.Length);

        // Anderes Steuergerät: alter Kanal wird geschlossen, neuer aufgebaut.
        var kombi = await EcuScanner.IdentifyAsync(bus, bus.Profile.GetEcu("KOMBI"), Ct);
        Assert.Contains("KOMBIINSTRUMENT", kombi.Ident.Single().Value, StringComparison.Ordinal);

        // Das Steuergerät schließt den Kanal: Die Anfrage scheitert, die nächste baut ihn neu auf.
        await bus.RequestAsync(engine, new byte[] { 0x1A, 0x90 }, Ct);
        adapter.DisconnectAfter = 2;
        await Assert.ThrowsAnyAsync<DiagnosticException>(() => bus.RequestAsync(engine, new byte[] { 0x1A, 0x90 }, Ct));
        Assert.Equal(Vin, Encoding.ASCII.GetString((await bus.RequestAsync(engine, new byte[] { 0x1A, 0x90 }, Ct)).Data[1..]));

        // Nicht verbautes Steuergerät.
        Assert.False((await EcuScanner.IdentifyAsync(bus, bus.Profile.GetEcu("EGS"), Ct)).Reachable);
    }

    [Fact]
    public async Task Bmw_Dcan_ueber_CAN_Adapter_nutzt_erweiterte_Adressierung()
    {
        var adapter = new SlcanAdapter();
        adapter.Bmw[0x12] = r => r is [0x1A, 0x90] ? Ecus.Ascii("WBAVB71000PA12345", 0x5A, 0x90) : Ecus.Reject(r);
        await using var bus = await ConnectAsync(new CanGatewayTransport(new SlcanBus(adapter), CanDialect.BmwDcan), LiveLink.BmwDcan);
        var reply = await bus.RequestAsync(bus.Profile.GetEcu("DDE"), new byte[] { 0x1A, 0x90 }, Ct);
        Assert.Equal("WBAVB71000PA12345", Encoding.ASCII.GetString(reply.Data[1..]));
        Assert.Contains(adapter.Commands, c => c.StartsWith("t6F1812021A90", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Bmw_Dcan_ueber_das_KDcan_Kabel_ohne_Reizung_und_TesterPresent()
    {
        var cable = new DcanCable((address, r) => address == 0x12 && r is [0x1A, 0x80] ? Ecus.Ascii(new string('7', 90), 0x5A, 0x80) : null);
        await using var bus = await ConnectAsync(cable, LiveLink.BmwDcan);
        var scan = await EcuScanner.IdentifyAsync(bus, bus.Profile.GetEcu("DDE"), Ct);
        Assert.True(scan.Reachable, scan.Error);
        Assert.Equal(new string('7', 90), scan.Ident.Single().Value);
        Assert.Equal(115200, cable.CurrentSettings!.BaudRate);
        Assert.Single(cable.Requests); // keine StartCommunication, kein TesterPresent
    }

    [Fact]
    public async Task Enet_findet_das_Fahrzeug_und_liest_ueber_Hsfz()
    {
        const string vin = "WBA3N9100EK123456";
        await using var car = new EnetCar((address, r) => (address, r) switch
        {
            (0x10, [0x22, 0xF1, 0x90]) => Ecus.Ascii(vin, 0x62, 0xF1, 0x90),
            (0x12, [0x22, 0xF1, 0x90]) => [0x62, 0xF1, 0x90, .. new byte[600]],
            _ => null,
        }, vin);
        var found = Assert.Single(await EnetTransport.DiscoverAsync(TimeSpan.FromSeconds(3), Ct, car.DiscoveryEndpoint));
        Assert.Equal((IPAddress.Loopback, vin), (found.Address, found.Vin));

        await using var bus = await ConnectAsync(new EnetTransport(IPAddress.Loopback, car.Port), LiveLink.BmwEnet, new LiveCapabilities(ModernBmw: true));
        var zgw = await bus.RequestAsync(bus.Profile.GetEcu("ZGW"), new byte[] { 0x22, 0xF1, 0x90 }, Ct);
        Assert.Equal(vin, Encoding.ASCII.GetString(zgw.Data[2..]));
        Assert.Equal(602, (await bus.RequestAsync(bus.Profile.GetEcu("DDE"), new byte[] { 0x22, 0xF1, 0x90 }, Ct)).Data.Length);
        await Assert.ThrowsAsync<EcuTimeoutException>(() => bus.RequestAsync(bus.Profile.GetEcu("KOMBI"), new byte[] { 0x22, 0xF1, 0x90 }, Ct));
    }

    [Fact]
    public async Task Enet_ohne_Gegenstelle_meldet_das_verstaendlich()
    {
        var port = 0;
        await using (var car = new EnetCar((_, _) => null, "WBA3N9100EK123456"))
        {
            port = car.Port;
        }

        var error = await Assert.ThrowsAsync<IOException>(() => ConnectAsync(new EnetTransport(IPAddress.Loopback, port), LiveLink.BmwEnet));
        Assert.Contains("Kein Fahrzeug", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Reizung_mit_5_Baud_hat_Startbit_ungerade_Paritaet_und_Stoppbit()
    {
        // Adresse 01: Start 0, Daten 1000000, Parität 0 (eine Eins ist schon ungerade), Stopp 1.
        Assert.Equal([(1, 1), (7, 1)], Kwp1281Transport.WakeupPattern(0x01));

        // Adresse 17: 0 1110100 1 1 (vier Einsen, Parität 1).
        Assert.Equal([(1, 3), (1, 1), (2, 2)], Kwp1281Transport.WakeupPattern(0x17));
    }

    [Theory]
    [InlineData(10400)]
    [InlineData(9600)]
    public async Task Kwp1281_Kennung_Messwerte_Fehlerspeicher_und_Loeschen(int baud)
    {
        var ecu = new Kwp1281Ecu(BitTime)
        {
            Address = 0x01,
            Identification = ["038906019HJ ", "1,9l R4 EDC ", "SG 1423     "],
            Faults = [0x46, 0x2C, 0xA3, 0x40, 0xCC, 0x23],
            BaudRate = baud,
        };
        ecu.Groups[0x01] = [0x01, 200, 21, 0x03, 50, 100, 0x15, 40, 100, 0x05, 10, 180];
        await using var transport = new Kwp1281Transport(ecu, bitTime: BitTime);
        await using var bus = await ConnectAsync(transport, LiveLink.VagKwp1281, vehicle: VehicleCatalog.Golf4TdiArl, safeRead: false);
        var engine = bus.Profile.GetEcu("DDE");
        var scan = await EcuScanner.IdentifyAsync(bus, engine, Ct);
        Assert.Equal("038906019HJ 1,9l R4 EDC SG 1423", scan.Ident.Single().Value);

        var service = new FaultMemoryService(bus, DtcKnowledgeBase.LoadFor(VehicleCatalog.Golf4TdiArl));
        var faults = await service.ReadAsync(engine, Ct);
        Assert.Null(faults.Error);
        Assert.Equal(["P1556", "P0204"], faults.Entries.Select(e => e.Code));
        Assert.Equal([0x462C, 0x40CC], faults.Entries.Select(e => e.RawCode));

        var rpm = bus.Profile.Measurements.Single(m => m.Id == "rpm");
        var block = bus.Profile.GetBlock(rpm);
        var reply = await bus.RequestAsync(engine, block.Request, Ct);
        Assert.Equal(200 * 21 * 0.2, ValueCodec.Decode(reply.PayloadAfterEcho(block.EchoLength), rpm), 1);

        // Ruhe auf der Leitung: Die Sitzung bleibt über Quittungsblöcke offen.
        await Task.Delay(400, Ct);
        Assert.True(ecu.KeepAlives >= 1);
        Assert.Equal(1, ecu.Sessions);
        await service.ClearAsync(engine, Ct);
        faults = await service.ReadAsync(engine, Ct);
        Assert.Null(faults.Error);
        Assert.Empty(faults.Entries);

        // Lehnt das Steuergerät ab, ist das ein Lesefehler und kein „fehlerfrei“.
        ecu.Faults = [];
        Assert.NotNull((await service.ReadAsync(engine, Ct)).Error);
        Assert.False((await EcuScanner.IdentifyAsync(bus, bus.Profile.GetEcu("KOMBI"), Ct)).Reachable);
    }

    /// <summary>Antwortet das Steuergerät einmal zu spät, baut die Wiederholung die Sitzung neu auf, ohne sich an der verspäteten Antwort zu verschlucken.</summary>
    [Fact]
    public async Task Kwp1281_faengt_sich_nach_einer_Stoerung()
    {
        var ecu = new Kwp1281Ecu(BitTime) { Address = 0x01, Identification = ["038906019HJ "], Faults = [0x46, 0x2C, 0xA3] };
        await using var transport = new Kwp1281Transport(ecu, bitTime: BitTime);
        await using var bus = await ConnectAsync(transport, LiveLink.VagKwp1281, vehicle: VehicleCatalog.Golf4TdiArl, retries: 2);
        var engine = bus.Profile.GetEcu("DDE");
        await EcuScanner.IdentifyAsync(bus, engine, Ct);

        ecu.Hiccup = TimeSpan.FromMilliseconds(400);
        var faults = await new FaultMemoryService(bus, DtcKnowledgeBase.LoadFor(VehicleCatalog.Golf4TdiArl)).ReadAsync(engine, Ct);
        Assert.Null(faults.Error);
        Assert.Equal("P1556", faults.Entries.Single().Code);
        Assert.True(ecu.Sessions >= 2);
    }

    [Fact]
    public async Task Nur_Lesen_Schutz_gilt_auf_allen_Leitungen()
    {
        var adapter = new SlcanAdapter();
        adapter.IsoTp[0x7E0] = (0x7E8, r => [(byte)(r[0] + 0x40)]);
        await using var bus = await ConnectAsync(new CanGatewayTransport(new SlcanBus(adapter), CanDialect.VagUds), LiveLink.VagUds);
        var ecu = bus.Profile.GetEcu("DDE");
        byte[][] forbidden =
        [
            [0x14, 0xFF, 0xFF, 0xFF], [0x2E, 0xF1, 0x90, 0x00], [0x31, 0x01, 0xFF, 0x00], [0x34, 0x00], [0x27, 0x01], [0x10, 0x02], [0x10, 0x03], [0x11, 0x01],
            [0x3B, 0x01], [0x3D, 0x01], [0x30, 0x01],
        ];
        foreach (var request in forbidden)
        {
            foreach (var elevation in new[] { null, RequestPolicy.FaultClear, RequestPolicy.SimulatedCoding, RequestPolicy.SimulatedService })
            {
                await Assert.ThrowsAsync<RequestBlockedException>(() => bus.RequestAsync(ecu, request, Ct, elevation: elevation));
            }
        }

        Assert.DoesNotContain(adapter.Commands, c => c.StartsWith('t'));

        // Schutz aus: Fehlerspeicher löschen nur mit Freigabe, Schreiben bleibt am echten Fahrzeug gesperrt.
        bus.SafeRead = false;
        await Assert.ThrowsAsync<RequestBlockedException>(() => bus.RequestAsync(ecu, forbidden[0], Ct));
        await bus.RequestAsync(ecu, forbidden[0], Ct, elevation: RequestPolicy.FaultClear);
        await Assert.ThrowsAsync<RequestBlockedException>(() => bus.RequestAsync(ecu, forbidden[2], Ct, elevation: RequestPolicy.SimulatedService));
        await Assert.ThrowsAsync<RequestBlockedException>(() => bus.RequestAsync(ecu, forbidden[1], Ct, elevation: RequestPolicy.SimulatedCoding));
    }
}
