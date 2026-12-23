using TrackCore.Core;
using TrackCore.Core.Tracing;
using TrackCore.Diagnostics;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;
using TrackCore.Protocols.Kwp;
using TrackCore.Protocols.Link;
using TrackCore.Simulator;

namespace TrackCore.Tests;

/// <summary>
/// Der komplette eigene Stack (Bus → DS2/KWP → K-Line-Link) gegen den Simulator,
/// der auf Byte-Ebene wie das echte Kabel arbeitet.
/// </summary>
public sealed class SimulatorIntegrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Scan_FindsAllFourEcusWithIdentification()
    {
        var (bus, _, _) = await TestVehicle.ConnectAsync();
        await using var _ = bus;

        var results = await EcuScanner.ScanAsync(bus, null, Ct);

        Assert.All(results, r => Assert.True(r.Reachable, r.Error));
        Assert.Equal("0281010565", results.Single(r => r.Ecu.Id == "DDE").Value("Bosch-Hardware-Nr."));
        Assert.Equal("6900053", results.Single(r => r.Ecu.Id == "KOMBI").Value("BMW-Teilenummer"));
        Assert.True(bus.Link.EchoDetected);
    }

    [Fact]
    public async Task Dde_IgnoresRequestsWithoutWakeup()
    {
        var profile = TestVehicle.FastProfile();
        var sim = SimulatedVehicle.Create(profile, TestVehicle.FastSimulator());
        await sim.OpenAsync(profile.Lines["kwp"], Ct);

        await sim.WriteAsync(KwpFrame.Encode(0x12, 0xF1, [KwpCodes.StartCommunication]), Ct);
        var buffer = new byte[64];
        var echo = await sim.ReadAsync(buffer, TimeSpan.FromMilliseconds(50), Ct);
        var response = await sim.ReadAsync(buffer, TimeSpan.FromMilliseconds(150), Ct);

        Assert.Equal(5, echo); // nur das Echo des Kabels
        Assert.Equal(0, response); // keine Antwort ohne Fast-Init
    }

    [Fact]
    public async Task Dde_WrongBaudRate_GetsNoAnswer()
    {
        var profile = TestVehicle.FastProfile();
        var sim = SimulatedVehicle.Create(profile, TestVehicle.FastSimulator());
        await sim.OpenAsync(profile.Lines["ds2"], Ct); // 9600 8E1 statt 10400 8N1
        await sim.SendWakeupAsync(TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), Ct);

        await sim.WriteAsync(KwpFrame.Encode(0x12, 0xF1, [KwpCodes.StartCommunication]), Ct);
        var buffer = new byte[64];
        await sim.ReadAsync(buffer, TimeSpan.FromMilliseconds(50), Ct); // Echo
        Assert.Equal(0, await sim.ReadAsync(buffer, TimeSpan.FromMilliseconds(150), Ct));
    }

    [Fact]
    public async Task LiveData_Idle_ValuesArePlausible()
    {
        var (bus, _, _) = await TestVehicle.ConnectAsync();
        await using var _ = bus;
        var selection = bus.Profile.Measurements.ToList();

        LiveSample? sample = null;
        await foreach (var s in new LiveDataService(bus).RunAsync(selection, TimeSpan.Zero, Ct))
        {
            sample = s;
            if (s.Cycle == 3)
            {
                break;
            }
        }

        Assert.NotNull(sample);
        Assert.Empty(sample.Errors);
        Assert.InRange(sample.Values["rpm"], 700, 900);
        Assert.InRange(sample.Values["boost_act"], 980, 1100);
        Assert.InRange(sample.Values["rail_act"], 200, 450);
        Assert.InRange(sample.Values["maf_act"], 300, 450);
        Assert.InRange(sample.Values["coolant"], 10, 20); // Kaltstart bei 15 °C
        Assert.InRange(sample.Values["ubatt"], 13.5, 14.5);
        Assert.Equal(15, sample.Values["outside_temp"]);
    }

    [Fact]
    public void EngineModel_DynoPull_BuildsBoostAndRailPressure()
    {
        var engine = new EngineModel(new SimulatorOptions { InitialScenario = EngineScenario.DynoPull, Seed = 3 }, new FrozenTime());

        engine.Advance(TimeSpan.FromSeconds(12)); // mitten im Volllastzug
        var pull = engine.Snapshot();

        Assert.InRange(pull["rpm"], 2500, 4400);
        Assert.InRange(pull["injq"], 45, 62); // Drehmomentbegrenzer Serie max. ~61 mg
        Assert.InRange(pull["boost_act"], 2200, 2550);
        Assert.InRange(pull["rail_act"], 1200, 1600);
        Assert.True(pull["maf_act"] > 900);

        engine.Advance(TimeSpan.FromSeconds(3)); // Schubphase
        var overrun = engine.Snapshot();
        Assert.True(overrun["injq"] < 0.5, "Schubabschaltung: keine Einspritzung");
    }

    [Fact]
    public void EngineModel_IgnitionOn_EngineStopped()
    {
        var engine = new EngineModel(new SimulatorOptions { InitialScenario = EngineScenario.IgnitionOn }, new FrozenTime());
        engine.Advance(TimeSpan.FromSeconds(2));
        var values = engine.Snapshot();
        Assert.Equal(0, values["rpm"]);
        Assert.InRange(values["ubatt"], 12.2, 12.6);
        Assert.InRange(values["boost_act"], 1000, 1030);
    }

    [Fact]
    public async Task CorruptedResponses_AreRetriedAndCounted()
    {
        var (bus, sim, _) = await TestVehicle.ConnectAsync(options: new BusOptions { KeepAlive = false, Retries = 5 });
        await using var _ = bus;
        sim.Faults.CorruptResponsePercent = 25;
        var selection = bus.Profile.Measurements.Where(m => m.EcuId == "DDE").ToList();

        var cycles = 0;
        await foreach (var sample in new LiveDataService(bus).RunAsync(selection, TimeSpan.Zero, Ct))
        {
            Assert.Empty(sample.Errors);
            if (++cycles == 8)
            {
                break;
            }
        }

        Assert.True(bus.Statistics.ChecksumErrors > 0);
        Assert.True(bus.Statistics.Retries > 0);
        Assert.True(sim.Statistics.Corrupted > 0);
    }

    [Fact]
    public async Task ResponsePending_IsHandled()
    {
        var (bus, sim, _) = await TestVehicle.ConnectAsync();
        await using var _ = bus;
        sim.Faults.ResponsePendingCount = 3;

        var result = await EcuScanner.IdentifyAsync(bus, bus.Profile.GetEcu("DDE"), Ct);

        Assert.True(result.Reachable, result.Error);
    }

    [Fact]
    public async Task CableDisconnected_ReportsUnreachableWithoutCrashing()
    {
        var (bus, sim, _) = await TestVehicle.ConnectAsync(options: new BusOptions { KeepAlive = false, Retries = 0, EchoMode = EchoMode.Expect });
        await using var _ = bus;
        sim.Faults.CableDisconnected = true;

        var results = await EcuScanner.ScanAsync(bus, null, Ct, retries: 0);

        Assert.All(results, r => Assert.False(r.Reachable));
        Assert.All(results, r => Assert.False(string.IsNullOrEmpty(r.Error)));
    }

    [Fact]
    public async Task CableWithoutEcho_WorksInAutoMode()
    {
        var (bus, sim, _) = await TestVehicle.ConnectAsync();
        await using var _ = bus;
        sim.Faults.EchoEnabled = false;

        var results = await EcuScanner.ScanAsync(bus, null, Ct);

        Assert.All(results, r => Assert.True(r.Reachable, r.Error));
        Assert.False(bus.Link.EchoDetected);
    }

    [Fact]
    public async Task SessionTimeout_IsRecoveredWithNewFastInit()
    {
        var profile = TestVehicle.FastProfile(sessionTimeoutMs: 800);
        var (bus, _, trace) = await TestVehicle.ConnectAsync(profile);
        await using var _ = bus;
        var dde = profile.GetEcu("DDE");

        Assert.True((await EcuScanner.IdentifyAsync(bus, dde, Ct)).Reachable);
        await Task.Delay(1000, Ct); // länger als P3max: Steuergerät verwirft die Sitzung
        Assert.True((await EcuScanner.IdentifyAsync(bus, dde, Ct)).Reachable);

        Assert.Equal(2, trace.Snapshot().Count(e => e.Kind == TraceKind.Wakeup));
    }

    [Fact]
    public async Task KeepAlive_HoldsSessionWithTesterPresent()
    {
        var profile = TestVehicle.FastProfile(sessionTimeoutMs: 3000, keepAliveMs: 300);
        var (bus, _, trace) = await TestVehicle.ConnectAsync(profile, options: new BusOptions { KeepAlive = true });
        await using var _ = bus;
        var dde = profile.GetEcu("DDE");

        Assert.True((await EcuScanner.IdentifyAsync(bus, dde, Ct)).Reachable);
        await Task.Delay(3600, Ct); // länger als die Sitzung ohne TesterPresent hält
        Assert.True((await EcuScanner.IdentifyAsync(bus, dde, Ct)).Reachable);

        var entries = trace.Snapshot();
        Assert.Equal(1, entries.Count(e => e.Kind == TraceKind.Wakeup));
        Assert.Contains(entries, e => e.Kind == TraceKind.Tx && e.HexData == "81 12 F1 3E C2");
    }

    [Fact]
    public async Task Probe_DetectsKwpAndFindsDefinedBlocks()
    {
        var (bus, _, _) = await TestVehicle.ConnectAsync(options: new BusOptions { KeepAlive = false, Retries = 0 });
        await using var _ = bus;
        var dde = bus.Profile.GetEcu("DDE");

        var detect = await ProbeService.DetectProtocolAsync(bus, dde, Ct);
        Assert.True(detect[0].Positive);
        Assert.False(detect[1].Positive); // kein DS2-Steuergerät unter 0x12

        var lids = await ProbeService.ScanLocalIdentifiersAsync(bus, dde, 0x00, 0x05, null, Ct);
        Assert.Equal(["21 05"], lids.Where(e => e.Positive).Select(e => e.Request));
        Assert.All(lids.Where(e => !e.Positive), e => Assert.Contains("0x31", e.Status, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Probe_WriteRequest_IsBlockedAndNotSent()
    {
        var (bus, _, trace) = await TestVehicle.ConnectAsync();
        await using var _ = bus;

        var entry = await ProbeService.TryRequestAsync(bus, bus.Profile.GetEcu("DDE"), Hex.Parse("3B 01 FF"), Ct);

        Assert.False(entry.Positive);
        Assert.Contains("blockiert", entry.Status, StringComparison.Ordinal);
        Assert.DoesNotContain(trace.Snapshot(), e => e.Kind == TraceKind.Tx);
    }

    [Fact]
    public async Task ProgrammingSession_IsRejectedByPolicy()
    {
        var (bus, _, _) = await TestVehicle.ConnectAsync();
        await using var _ = bus;

        await Assert.ThrowsAsync<RequestBlockedException>(() =>
            bus.RequestAsync(bus.Profile.GetEcu("DDE"), new byte[] { KwpCodes.StartDiagnosticSession, KwpCodes.ProgrammingSession }, Ct));
    }

    [Fact]
    public async Task CsvRecorder_WritesGermanExcelFormat()
    {
        var (bus, _, _) = await TestVehicle.ConnectAsync();
        await using var _ = bus;
        var selection = new[] { bus.Profile.GetMeasurement("rpm"), bus.Profile.GetMeasurement("ubatt") };
        var path = Path.Combine(Path.GetTempPath(), $"e46-test-{Guid.NewGuid():N}.csv");
        try
        {
            using (var recorder = new CsvRecorder(path, selection))
            {
                await foreach (var sample in new LiveDataService(bus).RunAsync(selection, TimeSpan.Zero, Ct))
                {
                    recorder.Write(sample);
                    if (sample.Cycle == 2)
                    {
                        break;
                    }
                }
            }

            var lines = await File.ReadAllLinesAsync(path, Ct);
            Assert.Equal(3, lines.Length);
            Assert.Equal("Zeit [s];Uhrzeit;Motordrehzahl [1/min];Batteriespannung [V]", lines[0]);
            Assert.Matches(@"^\d+,\d{3};\d\d:\d\d:\d\d\.\d{3};\d+,\d;\d+,\d$", lines[1]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LiveData_StopsCleanlyOnCancellation()
    {
        var (bus, _, _) = await TestVehicle.ConnectAsync();
        await using var _ = bus;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromSeconds(20)); // Notbremse, falls der Abbruch nicht greift

        // Abbruch mitten im Lauf (nach dem zweiten Messwertsatz) – unabhängig davon, wie schnell
        // der Rechner ist: Die Schleife muss danach ohne Ausnahme und ohne weiteren Satz enden.
        var count = 0;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var cancelledAt = TimeSpan.Zero;
        await foreach (var _2 in new LiveDataService(bus).RunAsync(bus.Profile.Measurements, TimeSpan.FromMilliseconds(20), cts.Token))
        {
            count++;
            if (count == 2)
            {
                cancelledAt = stopwatch.Elapsed;
                await cts.CancelAsync();
            }
        }

        Assert.Equal(2, count);
        Assert.True(stopwatch.Elapsed - cancelledAt < TimeSpan.FromSeconds(3), $"Ende {(stopwatch.Elapsed - cancelledAt).TotalMilliseconds:0} ms nach dem Abbruch");
    }

    /// <summary>Stehende Uhr: das Modell bewegt sich nur über Advance().</summary>
    private sealed class FrozenTime : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }
}
