using System.Collections.Concurrent;
using System.Net;
using TrackCore.Core.Faults;
using TrackCore.Core.Profiles;
using TrackCore.Core.Transport;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics;
using TrackCore.Diagnostics.Detection;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;
using TrackCore.Protocols.Can;
using TrackCore.Protocols.Gateway;
using TrackCore.Protocols.Kwp;
using TrackCore.Protocols.Link;
using TrackCore.Simulator;

namespace TrackCore.Tests;

/// <summary>1-Klick-Erkennung: Leitung, Fahrgestellnummer, Steuergeräte und Fahrzeug.</summary>
public sealed class DetectionTests
{
    private static readonly TimeSpan BitTime = TimeSpan.FromMilliseconds(4);
    private static readonly byte[] ReadServices = [0x01, 0x09, 0x10, 0x18, 0x19, 0x1A, 0x21, 0x22, 0x3E, 0x81, 0x82];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<DetectionResult?> DetectAsync(IReadOnlyList<DetectionRoute> routes, VehicleSpec? current = null, KnownVehicles? known = null) =>
        new VehicleDetector(known ?? new KnownVehicles()).DetectAsync(routes, current ?? VehicleCatalog.Default, null, Ct);

    /// <summary>E90 335i am D-CAN: KWP2000 mit Motor, CAS, Kombi und Karosserie-Elektronik.</summary>
    private static EcuResponder E90(string vin, ConcurrentBag<byte[]>? log = null) => (address, r) =>
    {
        log?.Add(r);
        return (address, r) switch
        {
            (0x12, [0x1A, 0x80]) => Ecus.Ascii("7561382 MSD80", 0x5A, 0x80),
            (0x12, [0x01, ..]) => Ecus.Obd(r),
            (0x12, [0x18, 0x02, 0xFF, 0xFF]) => [0x58, 0x01, 0x30, 0xFF, 0x24],
            (0x40, [0x1A, 0x90]) => Ecus.Ascii(vin, 0x5A, 0x90),
            (0x12 or 0x40 or 0x60 or 0x00, _) => Ecus.Reject(r),
            _ => null,
        };
    };

    [Fact]
    public async Task Bmw_am_Dcan_wird_erkannt_und_nach_Bestaetigung_gemerkt()
    {
        const string vin = "WBAWB71030P123456";
        var log = new ConcurrentBag<byte[]>();
        var route = new DetectionRoute(LiveLink.BmwDcan, "COM5", () => new DcanCable(E90(vin, log)));
        var known = new KnownVehicles();
        var result = await DetectAsync([route], known: known);
        Assert.NotNull(result);
        Assert.Equal(vin, result.Vin);
        Assert.False(result.Capabilities.ModernBmw);
        Assert.Equal((byte)0x12, result.Capabilities.ObdAddress);
        Assert.Contains(result.Ecus, e => e.Address == 0x12 && e.Ident.Contains("MSD80", StringComparison.Ordinal));
        Assert.All(result.Match.Generations, g => Assert.Equal(VehicleFamily.E9x, g.Family));

        // Welche Baureihe es ist, steht in einer BMW-FIN nicht: nachfragen statt raten.
        Assert.Equal(DetectionConfidence.Uncertain, result.Match.Confidence);
        Assert.All(log, r => Assert.Contains(r[0], ReadServices));

        // Einmal bestätigt, ist das Fahrzeug beim nächsten Mal sicher; ein baugleiches wird vorgeschlagen.
        var car = VehicleCatalog.Get("e92-335i").WithYear(2008);
        Assert.True(known.Remember(vin, car));
        Assert.False(known.Remember(vin, car));
        result = await DetectAsync([route], known: known);
        Assert.Equal((DetectionConfidence.Certain, "e92-335i", 2008), (result!.Match.Confidence, result.Match.Vehicle.Id, result.Match.Vehicle.Year));
        var twin = await DetectAsync([route with { Open = () => new DcanCable(E90("WBAWB71040P654321")) }], known: known);
        Assert.Equal((DetectionConfidence.Likely, "e92-335i"), (twin!.Match.Confidence, twin.Match.Vehicle.Id));

        // Das Live-Profil liest Messwerte und Fehlerspeicher über dieselbe Leitung.
        var profile = result.ProfileFor(result.Match.Vehicle);
        Assert.Equal(["rpm", "speed", "coolant", "ubatt"], profile.Measurements.Select(m => m.Id));
        await using var bus = new DiagnosticBus(result.Route.Open(), profile, options: new BusOptions { EchoMode = EchoMode.None, Retries = 0 });
        await bus.ConnectAsync(Ct);
        await foreach (var sample in new LiveDataService(bus).RunAsync(profile.Measurements, TimeSpan.Zero, Ct))
        {
            Assert.Equal((800, 90, 14.2), (sample.Values["rpm"], sample.Values["coolant"], Math.Round(sample.Values["ubatt"], 1)));
            break;
        }

        var faults = await new FaultMemoryService(bus, DtcKnowledgeBase.LoadFor(result.Match.Vehicle)).ReadAsync(profile.GetEcu("DDE"), Ct);
        Assert.Equal("30FF", Assert.Single(faults.Entries).Code);
    }

    [Fact]
    public async Task Bmw_F_Serie_ueber_Enet()
    {
        const string vin = "WBA3N9100EK123456";
        await using var car = new EnetCar((address, r) => (address, r) switch
        {
            (0x10, [0x22, 0xF1, 0x90]) => Ecus.Ascii(vin, 0x62, 0xF1, 0x90),
            (0x12, [0x19, 0x02, 0x0D]) => [0x59, 0x02, 0xFF, 0x24, 0x44, 0x00, 0x2F, 0x11, 0x20, 0x01, 0x08],
            (0x12, [0x01, ..]) => Ecus.Obd(r),
            (0x10 or 0x12 or 0x40, _) => Ecus.Reject(r),
            _ => null,
        }, vin);
        var port = car.Port;
        var result = await DetectAsync([new DetectionRoute(LiveLink.BmwEnet, "ENET", () => new EnetTransport(IPAddress.Loopback, port))], VehicleCatalog.All.First(v => v.GenerationId == "f32"));
        Assert.NotNull(result);
        Assert.Equal((vin, true), (result.Vin, result.Capabilities.ModernBmw));
        Assert.Equal("f32", result.Match.Vehicle.GenerationId); // passt zum eingestellten Fahrzeug, bleibt
        Assert.All(result.Match.Generations, g => Assert.Contains(LiveLink.BmwEnet, g.Links));

        var profile = result.ProfileFor(result.Match.Vehicle);
        await using var bus = new DiagnosticBus(result.Route.Open(), profile, options: new BusOptions { EchoMode = EchoMode.None, Retries = 0 });
        await bus.ConnectAsync(Ct);
        var faults = await new FaultMemoryService(bus, DtcKnowledgeBase.LoadFor(result.Match.Vehicle)).ReadAsync(profile.GetEcu("DDE"), Ct);
        Assert.Equal([("244400", DtcState.Present), ("112001", DtcState.Stored)], faults.Entries.Select(e => (e.Code, e.State)));
    }

    [Fact]
    public async Task Golf_7_ueber_Uds_mit_Modelljahr_und_Motor()
    {
        var adapter = new SlcanAdapter();
        adapter.IsoTp[0x7E0] = (0x7E8, r => r switch
        {
            [0x22, 0xF1, 0x90] => Ecus.Ascii("WVWZZZAUZEW123456", 0x62, 0xF1, 0x90),
            [0x22, 0xF1, 0x87] => Ecus.Ascii("5G0906259L ", 0x62, 0xF1, 0x87),
            [0x22, 0xF1, 0x97] => Ecus.Ascii("2.0l R4 TFSI ", 0x62, 0xF1, 0x97),
            [0x19, 0x02, 0x0D] => [0x59, 0x02, 0xFF, 0x02, 0x99, 0x00, 0x28],
            _ => Ecus.Reject(r),
        });
        adapter.IsoTp[0x7DF] = (0x7E8, Ecus.Obd);
        var result = await DetectAsync([new DetectionRoute(LiveLink.VagUds, "COM7", () => new CanGatewayTransport(new SlcanBus(adapter), CanDialect.VagUds))]);
        Assert.NotNull(result);
        var vehicle = result.Match.Vehicle;
        Assert.Equal(("golf7", 2014), (vehicle.GenerationId, vehicle.Year));
        Assert.True(vehicle.Engine is { IsPetrol: true, DisplacementCc: > 1950 and < 2050 }, vehicle.Name);
        Assert.Equal(DetectionConfidence.Likely, result.Match.Confidence);
        Assert.Equal(CanGatewayTransport.ObdFunctionalAddress, result.Capabilities.ObdAddress);

        var profile = result.ProfileFor(vehicle);
        await using var bus = new DiagnosticBus(result.Route.Open(), profile, options: new BusOptions { EchoMode = EchoMode.None, Retries = 0 });
        await bus.ConnectAsync(Ct);
        var fault = Assert.Single((await new FaultMemoryService(bus, DtcKnowledgeBase.LoadFor(result.Match.Vehicle)).ReadAsync(profile.GetEcu("DDE"), Ct)).Entries);
        Assert.Equal(("P0299", DtcState.Stored), (fault.Code, fault.State));
        Assert.NotNull(DtcKnowledgeBase.LoadFor(vehicle).Find("DDE", "P0299"));
    }

    [Fact]
    public async Task Golf_5_Tdi_ueber_Tp20_ist_eindeutig_dank_Messwertbloecken()
    {
        var adapter = new SlcanAdapter();
        adapter.Tp20[0x01] = r => r switch
        {
            [0x10, 0x89] => [0x50, 0x89],
            [0x1A, 0x9B] => Ecus.Ascii("03G906016B  R4 2,0L EDC PDE", 0x5A, 0x9B),
            [0x1A, 0x90] => Ecus.Ascii("WVWZZZ1KZ6W123456", 0x5A, 0x90),
            _ => Ecus.Reject(r),
        };
        var result = await DetectAsync(
        [
            new DetectionRoute(LiveLink.VagUds, "COM7", () => new CanGatewayTransport(new SlcanBus(new SlcanAdapter()), CanDialect.VagUds)),
            new DetectionRoute(LiveLink.VagTp20, "COM7", () => new CanGatewayTransport(new SlcanBus(adapter), CanDialect.VagTp20)),
        ]);
        Assert.NotNull(result);
        Assert.Equal(LiveLink.VagTp20, result.Route.Link);
        var vehicle = result.Match.Vehicle;
        Assert.Equal(("golf5", 2006, true), (vehicle.GenerationId, vehicle.Year, vehicle.Engine.IsUnitInjector));
        var profile = result.ProfileFor(vehicle);
        Assert.Contains(profile.Measurements, m => m.Id == "boost_act");
        Assert.DoesNotContain(profile.Measurements, m => m.SimulatorOnly);
    }

    [Fact]
    public async Task Golf_4_ueber_Kwp1281_mit_Fin_aus_dem_Kombi()
    {
        var route = new DetectionRoute(LiveLink.VagKwp1281, "COM5", () => new Kwp1281Transport(
            new Kwp1281Ecu(BitTime) { Address = 0x17, Identification = ["1J0920806B  ", "KOMBI+WEGFAH", "WVWZZZ1JZ3W1", "23456       "] }, bitTime: BitTime));
        var result = await DetectAsync([route]);
        Assert.NotNull(result);
        Assert.Equal("WVWZZZ1JZ3W123456", result.Vin);
        Assert.Equal(("golf4", 2003), (result.Match.Vehicle.GenerationId, result.Match.Vehicle.Year));
        Assert.Equal(DetectionConfidence.Uncertain, result.Match.Confidence); // Motor hat nicht geantwortet
    }

    /// <summary>
    /// E46 320cd, dessen DDE nur auf KWP2000* antwortet. Kennungen und Faktoren stehen hier unabhängig vom Profil,
    /// so wie in der Diagnosebeschreibung.
    /// </summary>
    private static ScriptedTransport StarCar(ConcurrentBag<byte[]> log)
    {
        var raw = new Dictionary<int, double>
        {
            [0x000C] = 3000 / 0.25, [0x008A] = 2300 / 0.125002, [0x000B] = 2280 / 10.002401, [0x00C3] = 1500 / 0.030518, [0x00C2] = 1490 / 0.030518,
            [0x0088] = (800 + 1599.971484) / 0.048829, [0x0050] = (790 + 1599.971484) / 0.048829, [0x0055] = (52 + 99.998993) / 0.003052,
            [0x0005] = (88 + 41.084307) / 1.00024, [0x0066] = 100 / 0.003052, [0x006E] = 1000 / 0.125002, [0x000D] = 90 / 0.999001,
            [0x000F] = (35 + 41.084307) / 1.00024, [0x005B] = (40 + 50.13844) / 0.016787,
        };
        var car = new ScriptedTransport { Simulated = false };
        car.Responder = frame =>
        {
            if (car.CurrentSettings is not { BaudRate: 9600, Parity: SerialParity.Even })
            {
                return null;
            }

            if (frame[0] == 0x80 && frame.Length == 4)
            {
                return Ds2(0x80, [0xA0, .. "6906993"u8]);
            }

            if (frame[0] != 0xB8 || frame[1] != 0x12)
            {
                return null;
            }

            var request = frame[4..^1];
            log.Add(request);
            byte[]? data = request switch
            {
                [0x1A, 0x80] => Ecus.Ascii("7794623028101141410373723450000", 0x5A, 0x80),
                [0x1A, 0x90] => Ecus.Ascii("WBABW51060JZ46320", 0x5A, 0x90),
                [0x18, 0x02, 0xFF, 0xFF] => [0x58, 0x01, 0x3F, 0x00, 0x24],
                [0x2C, 0x10, ..] => [0x6C, 0x10, .. request[2..].Chunk(2).SelectMany(id => Word(raw[(id[0] << 8) | id[1]]))],
                _ => Ecus.Reject(request),
            };
            byte[] answer = [0xB8, 0xF1, 0x12, (byte)data.Length, .. data];
            return [.. answer, answer.Aggregate((a, b) => (byte)(a ^ b))];
        };
        return car;

        static byte[] Word(double value) => [(byte)((int)Math.Round(value) >> 8), (byte)(int)Math.Round(value)];

        static byte[] Ds2(byte address, byte[] data)
        {
            byte[] frame = [address, (byte)(data.Length + 3), .. data];
            return [.. frame, frame.Aggregate((a, b) => (byte)(a ^ b))];
        }
    }

    [Fact]
    public async Task E46_320cd_mit_Kwp2000Stern_liefert_die_dokumentierten_Messwerte()
    {
        var vehicle = VehicleCatalog.Get("e46-320cd");
        var log = new ConcurrentBag<byte[]>();
        var result = await DetectAsync([new DetectionRoute(LiveLink.BmwKLine, "COM5", () => StarCar(log), EchoMode.Auto)], vehicle);
        Assert.NotNull(result);
        Assert.Equal((false, true), (result.Capabilities.EngineIsKwp, result.Capabilities.EngineIsKwpStar));
        Assert.Equal("WBABW51060JZ46320", result.Vin);
        Assert.Contains(result.Ecus, e => e.Address == 0x12 && e.Ident.Contains("7794623", StringComparison.Ordinal));
        Assert.Contains(result.Ecus, e => e.Address == 0x80);
        Assert.Equal(vehicle.Id, result.Match.Vehicle.Id);

        var profile = result.ProfileFor(vehicle);
        var transport = StarCar(log);
        await using var bus = new DiagnosticBus(transport, profile, options: new BusOptions { EchoMode = EchoMode.Auto, Retries = 0, SafeRead = true });
        await bus.ConnectAsync(Ct);
        var expected = new Dictionary<string, double>
        {
            ["rpm"] = 3000, ["boost_set"] = 2300, ["boost_act"] = 2280, ["rail_set"] = 1500, ["rail_act"] = 1490, ["maf_set"] = 800, ["maf_act"] = 790,
            ["injq"] = 52, ["coolant"] = 88, ["pedal"] = 100, ["patm"] = 1000, ["speed_dde"] = 90, ["iat"] = 35, ["fuel_temp"] = 40,
        };
        await foreach (var sample in new LiveDataService(bus).RunAsync([.. expected.Keys.Append("ubatt").Select(profile.GetMeasurement)], TimeSpan.Zero, Ct))
        {
            Assert.All(expected, e => Assert.InRange(sample.Values[e.Key], e.Value - 5.1, e.Value + 5.1));
            Assert.Equal("nur im Simulator", sample.Errors["ubatt"]);
            break;
        }

        // Fehlercodes sind auf diesem Weg BMW-Nummern, keine P-Codes.
        var faults = await new FaultMemoryService(bus, DtcKnowledgeBase.LoadFor(vehicle)).ReadAsync(profile.GetEcu("DDE"), Ct);
        Assert.Equal("3F00", Assert.Single(faults.Entries).Code);
        Assert.Equal(0, transport.Wakeups);
        Assert.All(log, r => Assert.Contains(r[0], ReadServices.Append((byte)0x2C)));
    }

    [Fact]
    public async Task E46_Diesel_an_der_KLine_behaelt_das_volle_Profil()
    {
        var vehicle = VehicleCatalog.Get("e46-330d");
        var result = await DetectAsync(
        [
            new DetectionRoute(LiveLink.BmwDcan, "COM5", () => new DcanCable((_, _) => null)),
            new DetectionRoute(LiveLink.BmwKLine, "COM5", () => SimulatedVehicle.Create(TestVehicle.FastProfile(vehicle: vehicle), TestVehicle.FastSimulator(vehicle: vehicle)), EchoMode.Auto),
        ], vehicle);
        Assert.NotNull(result);
        Assert.Equal(LiveLink.BmwKLine, result.Route.Link);
        Assert.True(result.Capabilities.EngineIsKwp);
        Assert.Equal(vehicle.SimulatorVin, result.Vin);
        Assert.Same(vehicle, result.Match.Vehicle);
        Assert.Null(result.ProfileFor(vehicle).Link); // K-Line-Profil des E46 mit allen Messwerten

        // War vorher ein ganz anderes Auto eingestellt, bleibt die Auswahl auf E46-Diesel begrenzt.
        result = await DetectAsync([result.Route], VehicleCatalog.Golf6Gti);
        Assert.Equal(("e46", false), (result!.Match.Vehicle.GenerationId, result.Match.Vehicle.Engine.IsPetrol));
    }

    [Fact]
    public async Task Ohne_Antwort_kein_Ergebnis_und_Anschlussfehler_werden_gemeldet()
    {
        Assert.Null(await DetectAsync([new DetectionRoute(LiveLink.BmwDcan, "COM5", () => new DcanCable((_, _) => null))]));
        var error = await Assert.ThrowsAsync<IOException>(() => DetectAsync([new DetectionRoute(LiveLink.BmwDcan, "COM9", () => new BrokenPort())]));
        Assert.Contains("belegt", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Bestaetigte_Fahrzeuge_ueberstehen_den_Neustart_und_defekte_Dateien()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fin_{Guid.NewGuid():N}.json");
        try
        {
            new KnownVehicles(path).Remember("WBAWB71030P123456", VehicleCatalog.Get("e92-335i").WithYear(2009));
            Assert.Equal(2009, new KnownVehicles(path).Find("WBAWB71030P123456")!.Year);
            File.WriteAllText(path, "{ kaputt");
            Assert.Equal(0, new KnownVehicles(path).Count);
            Assert.False(new KnownVehicles(path).Remember("zu kurz", VehicleCatalog.Default));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("038906019HJ 1,9l R4 EDC SG 1423", 1.9, FuelKind.Diesel, false)]
    [InlineData("2.0l R4/4V TFSI", 2.0, FuelKind.Petrol, false)]
    [InlineData("03G906016B R4 2,0L PDE", 2.0, FuelKind.Diesel, true)]
    [InlineData("3.0l V6 TDI", 3.0, FuelKind.Diesel, false)]
    [InlineData("7561382", null, null, false)]
    public void Motordaten_aus_der_Kennung(string text, double? liters, FuelKind? fuel, bool pde) =>
        Assert.Equal((liters, fuel, pde), VehicleMatcher.ReadEngine(text));

    [Theory]
    [InlineData("WVWZZZ1KZ6W123456", "VW", "golf5", 2006)]
    [InlineData("WVWZZZ1KZBW123456", "VW", "golf6", 2011)]
    [InlineData("WVWZZZ13ZBV123456", "VW", "scirocco3", 2011)]
    [InlineData("WVWZZZ1JZVW123456", "VW", "golf4", 1997)]
    [InlineData("WVWZZZ50ZKK123456", "VW", "corrado", 1989)]
    [InlineData("WAUZZZ8T0AA123456", "Audi", "a58t", 2010)]
    [InlineData("VSSZZZ5FZFR123456", "Seat", "leon5f", 2015)]
    [InlineData("TMBZZZ1Z482123456", "Škoda", "octavia1z", 2008)]
    public void Fahrgestellnummer_verraet_Marke_Baureihe_und_Modelljahr(string vin, string brand, string generation, int year)
    {
        var info = VinDecoder.Decode(vin)!;
        Assert.Equal((brand, year), (info.Brand, info.ModelYear));
        Assert.Contains(info.Generations, g => g.Id == generation);
        Assert.All(info.Generations, g => Assert.InRange(year, g.YearFrom, g.YearTo + 1));
    }

    [Fact]
    public void Fehlercodes_je_Protokoll()
    {
        Assert.Equal("P1556", DtcCodec.VagEngineCode(17964));
        Assert.Equal("P0299", DtcCodec.VagEngineCode(0x0299));
        Assert.Equal("01314", FaultMemoryService.FormatCode(DtcFormat.VagBody, 1314));
        Assert.Equal("P0299", FaultMemoryService.FormatCode(DtcFormat.VagUds, 0x029900));
        Assert.Equal("U1123", FaultMemoryService.FormatCode(DtcFormat.VagUds, 0xD12300));
        Assert.Equal("30FF", FaultMemoryService.FormatCode(DtcFormat.BmwHex2, 0x30FF));
        Assert.Equal([(0x244400, (byte)0x2F, 1)], FaultMemoryService.Parse(DtcFormat.BmwUds, [0x02, 0xFF, 0x24, 0x44, 0x00, 0x2F]));
        Assert.Empty(FaultMemoryService.Parse(DtcFormat.VagUds, [0x02, 0xFF]));
        Assert.Throws<UnexpectedResponseException>(() => FaultMemoryService.Parse(DtcFormat.VagUds, [0x02, 0xFF, 0x01, 0x02]));
    }

    [Fact]
    public void Live_Profile_gibt_es_fuer_jede_Baureihe_und_Leitung_nur_lesend()
    {
        var pids = LiveProfiles.KnownPids.ToHashSet();
        foreach (var vehicle in VehicleCatalog.All)
        {
            foreach (var link in vehicle.Generation.Links)
            {
                var obd = link is LiveLink.BmwKLine or LiveLink.VagKwp1281 ? null : (byte?)0x33;
                var profile = LiveProfiles.Create(vehicle, link, new LiveCapabilities(ModernBmw: vehicle.Family == VehicleFamily.F0x, ObdAddress: obd, ObdPids: obd is null ? null : pids));
                Assert.Equal(link, profile.Link);
                Assert.Equal(profile.Ecus.Count, profile.Ecus.Select(e => e.Id).Distinct().Count());
                Assert.All(profile.Ecus, e => Assert.True(profile.Lines.ContainsKey(e.LineId)));
                Assert.All(profile.Measurements, m =>
                {
                    var block = profile.GetBlock(m);
                    Assert.True(RequestPolicy.SafeRead.IsAllowed(profile.GetEcu(m.EcuId).Protocol, block.Request, out var reason), reason);
                    Assert.False(m.SimulatorOnly);
                });
                foreach (var ecu in profile.Ecus)
                {
                    foreach (var request in new[] { ecu.Ident.Request, ecu.Vin?.Request, ecu.Faults?.ReadRequest })
                    {
                        Assert.True(request is null || RequestPolicy.SafeRead.IsAllowed(ecu.Protocol, request, out _), $"{vehicle.Id} {ecu.Id}");
                    }
                }
            }
        }
    }

    private sealed class BrokenPort : IKLineTransport
    {
        public string Name => "COM9";

        public bool IsSimulated => false;

        public bool IsOpen => false;

        public LineSettings? CurrentSettings => null;

        public Task OpenAsync(LineSettings settings, CancellationToken cancellationToken) => throw new UnauthorizedAccessException("COM9 ist belegt.");

        public Task ConfigureAsync(LineSettings settings, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task CloseAsync() => Task.CompletedTask;

        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task SendWakeupAsync(TimeSpan low, TimeSpan high, CancellationToken cancellationToken) => Task.CompletedTask;

        public void DiscardInput()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
