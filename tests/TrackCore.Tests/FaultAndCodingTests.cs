using TrackCore.Core;
using TrackCore.Core.Coding;
using TrackCore.Core.Faults;
using TrackCore.Core.Profiles;
using TrackCore.Diagnostics;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;
using TrackCore.Simulator;

namespace TrackCore.Tests;

public sealed class FaultAndCodingTests
{
    private static readonly DtcKnowledgeBase Knowledge = DtcKnowledgeBase.LoadDefault();

    [Fact]
    public void KnowledgeBase_CoversEverySimulatedFault_AndUsesKnownMeasurements()
    {
        var profile = ProfileLoader.LoadDefault();
        var ids = profile.Measurements.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var kb = DtcKnowledgeBase.LoadDefault(ids);
        foreach (var fault in SimFaultCatalog.All)
        {
            var entry = kb.Find(fault.EcuId, fault.Code);
            Assert.NotNull(entry);
            Assert.NotEmpty(entry!.Causes);
            Assert.NotEmpty(entry.Steps);
            Assert.NotEmpty(entry.BeforeClear);
        }
    }

    [Fact]
    public void KnowledgeBase_RejectsUnknownMeasurement()
    {
        using var stream = new MemoryStream("""
            { "schemaVersion": 1, "entries": [ { "ecu": "DDE", "code": "P0001", "title": "t", "meaning": "m",
              "causes": [ { "part": "x", "likelihood": "Hoch" } ],
              "steps": [ { "title": "s", "how": "h", "liveData": [ "gibtsnicht" ] } ], "beforeClear": [ "b" ] } ] }
            """u8.ToArray());
        var ex = Assert.Throws<FormatException>(() => DtcKnowledgeBase.Load(stream, new HashSet<string> { "rpm" }));
        Assert.Contains("gibtsnicht", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadFaults_VacuumLeak_ReturnsP0299_WithEnvironmentAndRepairHelp()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bus, sim, _) = await TestVehicle.ConnectAsync();
        await using var _bus = bus;
        LoadOnDyno(sim, SimFault.VntVacuumLeak);

        var service = new FaultMemoryService(bus, Knowledge);
        var result = await service.ReadAsync(bus.Profile.GetEcu("DDE"), ct);
        Assert.True(result.Ok, result.Error);
        var entry = Assert.Single(result.Entries);
        Assert.Equal("P0299", entry.Code);
        Assert.Equal(DtcState.Present, entry.State);
        Assert.True(entry.WarningLamp);
        Assert.True(entry.HasKnowledge);
        Assert.Contains("Unterdruck", entry.Knowledge.Causes[0].Part, StringComparison.Ordinal);
        Assert.NotNull(entry.Environment);
        Assert.InRange(entry.Environment!.Rpm, 2000, 3000);
        Assert.InRange(entry.Environment.OdometerKm, 180_000, 200_000);
    }

    [Fact]
    public async Task ClearFaults_IsBlockedWithoutElevation_AndWorksWithIt()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bus, sim, _) = await TestVehicle.ConnectAsync();
        await using var _bus = bus;
        LoadOnDyno(sim, SimFault.ChargePipeLeak);
        var dde = bus.Profile.GetEcu("DDE");
        Assert.NotEmpty(sim.Engine.Dtc.Entries);

        // Direkt im Grundmodus: blockiert, ohne dass etwas gesendet wird.
        var before = sim.Statistics.FramesReceived;
        await Assert.ThrowsAsync<RequestBlockedException>(() => bus.RequestAsync(dde, Hex.Parse("14 FF 00"), ct));
        Assert.Equal(before, sim.Statistics.FramesReceived);
        Assert.NotEmpty(sim.Engine.Dtc.Entries);

        // Reparieren, dann über den Dienst (mit Freigabe) löschen: Notlauf ist weg.
        sim.Engine.SetFault(SimFault.ChargePipeLeak, false);
        var service = new FaultMemoryService(bus, Knowledge);
        await service.ClearAsync(dde, ct);
        Assert.Empty(sim.Engine.Dtc.Entries);
        Assert.False(sim.Engine.LimpMode);
        Assert.Empty((await service.ReadAsync(dde, ct)).Entries);
    }

    [Fact]
    public async Task Ds2_LampFault_IsReadAndCleared()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bus, sim, _) = await TestVehicle.ConnectAsync();
        await using var _bus = bus;
        sim.Engine.SetFault(SimFault.LowBeamLeft, true);
        sim.Body.SetLightSwitch(LightSwitchPosition.LowBeam);
        var lsz = bus.Profile.GetEcu("LSZ");
        var service = new FaultMemoryService(bus, Knowledge);

        var result = await service.ReadAsync(lsz, ct);
        var entry = Assert.Single(result.Entries);
        Assert.Equal("21", entry.Code);
        Assert.Equal(DtcState.Present, entry.State);
        Assert.Contains("Abblendlicht", entry.Title, StringComparison.Ordinal);
        Assert.True(sim.Body.Snapshot().LampWarning);
        Assert.False(sim.Body.Snapshot().LowBeamLeft);

        sim.Engine.SetFault(SimFault.LowBeamLeft, false);
        await service.ClearAsync(lsz, ct);
        Assert.Empty((await service.ReadAsync(lsz, ct)).Entries);
        Assert.True(sim.Body.Snapshot().LowBeamLeft);
    }

    [Fact]
    public void Parse_RejectsTruncatedResponse() =>
        Assert.Throws<UnexpectedResponseException>(() => FaultMemoryService.Parse(DtcFormat.Sae2Status, [0x02, 0x02, 0x99, 0x60]));

    [Fact]
    public async Task Coding_UsDaytimeLights_WithBackupVerifyAndRestore()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bus, sim, _) = await TestVehicle.ConnectAsync();
        await using var _bus = bus;
        var folder = Path.Combine(Path.GetTempPath(), $"e46_coding_{Guid.NewGuid():N}");
        try
        {
            var service = new CodingService(bus, folder);
            var lsz = bus.Profile.GetEcu("LSZ");
            Assert.False(sim.Body.Snapshot().DaytimeLights);

            var result = await service.WriteAsync(lsz, new Dictionary<string, bool> { [CodingCatalog.Ids.UsDaytimeLights] = true }, ct);
            Assert.Single(result.Changes);
            Assert.True(File.Exists(result.Backup.FilePath));
            Assert.True(result.After.Get(CodingCatalog.Get(CodingCatalog.Ids.UsDaytimeLights)));

            // Nur das eine Bit hat sich geändert, alle anderen Codierungen sind erhalten.
            var diff = result.Before.Data.Zip(result.After.Data).Count(p => p.First != p.Second);
            Assert.Equal(1, diff);

            var body = sim.Body.Snapshot();
            Assert.True(body.DaytimeLights);
            Assert.True(body.LowBeamLeft && body.LowBeamRight);

            // Wiederherstellen aus dem Backup.
            var backup = CodingService.LoadBackup(Assert.Single(service.ListBackups("LSZ")));
            await service.RestoreAsync(lsz, backup, ct);
            Assert.False(sim.Body.Snapshot().DaytimeLights);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Coding_IsBlockedOnRealCable_NothingIsSent()
    {
        var ct = TestContext.Current.CancellationToken;
        var transport = new ScriptedTransport { Simulated = false, Responder = _ => null };
        var profile = TestVehicle.FastProfile();
        await using var bus = new DiagnosticBus(transport, profile, null, new BusOptions { KeepAlive = false });
        await bus.ConnectAsync(ct);
        var service = new CodingService(bus, Path.GetTempPath());
        var ex = await Assert.ThrowsAsync<RequestBlockedException>(() => service.ReadAsync(profile.GetEcu("GM5"), ct));
        Assert.Contains("nur im Simulator", ex.Message, StringComparison.Ordinal);
        Assert.Empty(transport.Writes);
    }

    [Fact]
    public async Task SafeRead_IsOnByDefault_AndBlocksClearingOnRealCable()
    {
        var ct = TestContext.Current.CancellationToken;
        var transport = new ScriptedTransport { Simulated = false, Responder = _ => null };
        var profile = TestVehicle.FastProfile();
        await using var bus = new DiagnosticBus(transport, profile, null, new BusOptions { KeepAlive = false, Retries = 0 });
        await bus.ConnectAsync(ct);
        Assert.True(bus.SafeRead);
        var gm5 = profile.GetEcu("GM5");
        byte[] clear = [0x05];
        var ex = await Assert.ThrowsAsync<RequestBlockedException>(() => bus.RequestAsync(gm5, clear, ct, elevation: RequestPolicy.FaultClear));
        Assert.Contains("Nur-Lesen-Schutz", ex.Message, StringComparison.Ordinal);
        Assert.Empty(transport.Writes);

        // Lesen geht auf die Leitung, Löschen erst nach dem Ausschalten.
        await Assert.ThrowsAsync<EcuTimeoutException>(() => bus.RequestAsync(gm5, new byte[] { 0x04 }, ct));
        var afterRead = transport.Writes.Count;
        Assert.NotEqual(0, afterRead);
        bus.SafeRead = false;
        await Assert.ThrowsAsync<EcuTimeoutException>(() => bus.RequestAsync(gm5, clear, ct, elevation: RequestPolicy.FaultClear));
        Assert.True(transport.Writes.Count > afterRead);
    }

    [Fact]
    public async Task LiveData_SimulatorOnlyValues_AreNeverRequestedFromRealCar()
    {
        var ct = TestContext.Current.CancellationToken;
        var transport = new ScriptedTransport { Simulated = false, Responder = _ => null };
        var profile = TestVehicle.FastProfile();
        await using var bus = new DiagnosticBus(transport, profile, null, new BusOptions { KeepAlive = false });
        await bus.ConnectAsync(ct);
        var egt = profile.GetMeasurement("egt");
        Assert.True(egt.SimulatorOnly);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await foreach (var sample in new LiveDataService(bus).RunAsync([egt], TimeSpan.Zero, cts.Token))
        {
            Assert.Equal("nur im Simulator", sample.Errors["egt"]);
            break;
        }

        Assert.Empty(transport.Writes);
    }

    [Fact]
    public void Body_AutoLock_OnlyWhenCoded_AndQuittierungFlashes()
    {
        var time = new ManualTime();
        var engine = new EngineModel(new SimulatorOptions { InitialScenario = EngineScenario.Idle, InitialCoolant = 80 }, time);
        var body = new BodyModel(engine, time);

        // Nicht codiert: Fahren über 15 km/h verriegelt nicht.
        body.DriveOff(30);
        Step(time, body, 15);
        Assert.True(body.Snapshot().SpeedKmh > 20);
        Assert.False(body.Snapshot().Locked);
        body.Halt();
        Step(time, body, 12);

        Code(body, "GM5", CodingCatalog.Ids.AutoLock, true);
        Code(body, "GM5", CodingCatalog.Ids.FlashOnLock, true);
        Code(body, "GM5", CodingCatalog.Ids.FlashOnUnlock, true);
        body.DriveOff(30);
        Step(time, body, 15);
        Assert.True(body.Snapshot().Locked);
        Assert.Contains(body.Events, e => e.Text.Contains("Verriegeln beim Anfahren", StringComparison.Ordinal));

        body.Halt();
        Step(time, body, 12);
        body.Unlock();
        Assert.True(body.Snapshot().IndicatorLeft); // 1. Quittierungsblinken
        Assert.Equal(2, CountFlashes(time, body));

        Assert.True(body.Lock());
        Assert.False(body.Snapshot().Ignition);
        Assert.Equal(1, CountFlashes(time, body));
    }

    [Fact]
    public void Body_ComfortIndicator_FlashesThreeTimes()
    {
        var time = new ManualTime();
        var engine = new EngineModel(new SimulatorOptions(), time);
        var body = new BodyModel(engine, time);
        body.TapIndicator(IndicatorSide.Left);
        Assert.Equal(1, CountFlashes(time, body, left: true));
        Code(body, "LSZ", CodingCatalog.Ids.ComfortIndicator, true);
        body.TapIndicator(IndicatorSide.Left);
        Assert.Equal(3, CountFlashes(time, body, left: true));
        Assert.False(body.Snapshot().IndicatorRight);
    }

    private static void LoadOnDyno(VirtualKLineBus sim, SimFault fault)
    {
        sim.Engine.SetFault(fault, true);
        sim.Engine.Load = LoadMode.Dyno;
        sim.Engine.BrakeMode = DynoBrakeMode.Hold;
        sim.Engine.BrakeRpm = 2500;
        sim.Engine.ManualPedal = 100;
        sim.Engine.Scenario = EngineScenario.Manual;
        sim.Engine.Advance(TimeSpan.FromSeconds(8));
    }

    private static void Code(BodyModel body, string ecu, string id, bool value)
    {
        var image = new CodingImage(ecu, body.ReadCoding(ecu, 0, CodingCatalog.ImageLength)).With(CodingCatalog.Get(id), value);
        body.WriteCoding(ecu, 0, image.Data);
    }

    private static void Step(ManualTime time, BodyModel body, double seconds)
    {
        for (var t = 0.0; t < seconds; t += 0.1)
        {
            time.Advance(TimeSpan.FromSeconds(0.1));
            _ = body.Snapshot();
        }
    }

    private static int CountFlashes(ManualTime time, BodyModel body, bool left = true)
    {
        var flashes = 0;
        var wasLit = false;
        for (var t = 0.0; t < 3; t += 0.05)
        {
            var s = body.Snapshot();
            var lit = left ? s.IndicatorLeft : s.IndicatorRight;
            if (lit && !wasLit)
            {
                flashes++;
            }

            wasLit = lit;
            time.Advance(TimeSpan.FromSeconds(0.05));
        }

        return flashes;
    }
}
