using TrackCore.Core;
using TrackCore.Core.Faults;
using TrackCore.Core.Profiles;
using TrackCore.Core.Service;
using TrackCore.Core.Tracing;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;
using TrackCore.Protocols.Gateway;
using TrackCore.Protocols.Kwp;
using TrackCore.Simulator;

namespace TrackCore.Tests;

/// <summary>Werkstatt-Module: Komplett-Fahrzeugscan, Stellglieder, Lernwerte, Prüfplan und Aufzeichnungen.</summary>
public sealed class WorkshopTests
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DtcKnowledgeBase KnowledgeOf(VehicleSpec vehicle) => DtcKnowledgeBase.LoadFor(vehicle);

    private static VehicleSpec Dde6 => VehicleCatalog.All.First(v => v.Generation.Id[0] == 'e' && v.Engine.EcuName.Contains("DDE 6", StringComparison.Ordinal));

    [Fact]
    public void Jedes_Fahrzeugprofil_hat_Bremse_und_Airbag_mit_eigener_Adresse()
    {
        foreach (var vehicle in VehicleCatalog.All)
        {
            var plan = VehicleScanService.Plan(vehicle, ProfileLoader.Load(vehicle));
            foreach (var id in new[] { "DDE", "EGS", "DSC", "SRS", "GM5", "LSZ", "KOMBI", "IHKA", "PDC" })
            {
                Assert.Single(plan, e => e.Id == id);
            }

            // Der Simulator unterscheidet die Steuergeräte einer Leitung nur an der Adresse.
            Assert.Equal(plan.Count, plan.Select(e => (e.LineId, e.Address)).Distinct().Count());
            Assert.All(plan, e => Assert.False(e.Verified));
        }
    }

    [Fact]
    public async Task Komplettscan_zeigt_Ampel_loescht_alles_und_ist_danach_gruen()
    {
        var (bus, sim, _) = await TestVehicle.ConnectAsync();
        await using var _bus = bus;
        sim.Body.TriggerFault(SimFault.WheelSpeedFrontLeft);
        sim.Body.TriggerFault(SimFault.BeltTensionerDriver);
        sim.Body.TriggerFault(SimFault.MafDrift);
        sim.Engine.SetFault(SimFault.MafDrift, false);
        var service = new VehicleScanService(bus, KnowledgeOf(VehicleCatalog.Default));
        var plan = VehicleScanService.Plan(VehicleCatalog.Default, bus.Profile);

        var scan = await service.RunAsync(plan, null, Ct);
        ModuleScan Module(string id) => scan.Modules.Single(m => m.Ecu.Id == id);
        Assert.Equal(plan.Select(e => e.Id), scan.Modules.Select(m => m.Ecu.Id));
        Assert.Equal(ModuleState.Faults, Module("DSC").State);
        Assert.Equal("Raddrehzahlfühler vorne links – Leitungsunterbrechung", Module("DSC").Entries.Single().Title);
        Assert.Equal(ModuleState.Faults, Module("SRS").State);
        Assert.Equal(ModuleState.Ok, Module("GM5").State);
        Assert.Equal(ModuleState.Absent, Module("EGS").State);
        Assert.NotEmpty(Module("DDE").Entries);

        sim.Engine.SetFault(SimFault.WheelSpeedFrontLeft, false);
        sim.Engine.SetFault(SimFault.BeltTensionerDriver, false);
        Assert.Equal(ModuleState.Stored, (await service.ScanModuleAsync(Module("DSC").Ecu, Ct)).State);

        var cleared = await service.ClearAsync(scan.Modules, Ct);
        Assert.Equal(["DDE", "DSC", "SRS"], cleared.Select(c => c.Ecu.Id));
        Assert.All(cleared, c => Assert.Null(c.Error));
        var control = await service.RunAsync(plan, null, Ct);
        Assert.Empty(control.Modules.SelectMany(m => m.Entries));
        Assert.All(control.Modules.Where(m => m.Ecu.Id != "EGS"), m => Assert.Equal(ModuleState.Ok, m.State));
    }

    [Fact]
    public async Task Unlesbarer_Fehlerspeicher_gilt_nie_als_fehlerfrei()
    {
        // Kennung kommt, der Fehlerspeicher bleibt stumm.
        var cable = new ScriptedTransport { Simulated = false, Responder = tx => tx is [0x60, 0x04, 0x00, _] ? Ds2(0x60, [0xA0, .. "6907187"u8]) : null };
        await using var bus = new DiagnosticBus(cable, TestVehicle.FastProfile(), new TraceBuffer(), new BusOptions { KeepAlive = false });
        await bus.ConnectAsync(Ct);
        var result = await new VehicleScanService(bus, KnowledgeOf(VehicleCatalog.Default)).ScanModuleAsync(bus.Profile.GetEcu("PDC"), Ct);
        Assert.Equal(ModuleState.Unreadable, result.State);
        Assert.NotNull(result.Note);
    }

    [Fact]
    public async Task Bremse_wird_am_E46_auch_unter_der_zweiten_Adresse_gesucht()
    {
        // DSC MK60: antwortet nicht auf DS2 0x56, sondern über KWP2000* unter 0x29.
        var cable = new ScriptedTransport
        {
            Simulated = false,
            Responder = tx => tx switch
            {
                [0xB8, 0x29, 0xF1, _, 0x1A, 0x80, _] => KwpFrame.EncodeStar(0xF1, 0x29, [0x5A, 0x80, .. "6765454"u8]),
                [0xB8, 0x29, 0xF1, _, 0x18, ..] => KwpFrame.EncodeStar(0xF1, 0x29, [0x58, 0x00]),
                _ => null,
            },
        };
        await using var bus = new DiagnosticBus(cable, TestVehicle.FastProfile(), new TraceBuffer(), new BusOptions { KeepAlive = false });
        await bus.ConnectAsync(Ct);
        var result = await new VehicleScanService(bus, KnowledgeOf(VehicleCatalog.Default)).ScanModuleAsync(bus.Profile.GetEcu("DSC"), Ct);
        Assert.Equal(ModuleState.Ok, result.State);
        Assert.Equal(0x29, result.Ecu.Address);
    }

    [Fact]
    public async Task Alle_Stellgliedpruefungen_laufen_im_Simulator_und_geben_das_Bauteil_zurueck()
    {
        foreach (var vehicle in VehicleCatalog.Reference)
        {
            var (bus, sim, _) = await TestVehicle.ConnectAsync(TestVehicle.FastProfile(vehicle: vehicle), TestVehicle.FastSimulator(vehicle: vehicle));
            await using var _bus = bus;
            var service = new ActuatorService(bus, vehicle);
            foreach (var test in WorkshopCatalog.TestsFor(vehicle))
            {
                SetEngine(sim.Engine, test.Engine != EngineCondition.Off);
                var run = await service.RunAsync(test, test.Levels[0], Ct, Step);
                Assert.Null(run.ReturnError);
                Assert.False(run.Stopped);
                Assert.True(test.Lid == 0 || sim.Engine.ActuatorValue(test.Lid) == 0, $"{vehicle.Id} {test.Id}");
            }
        }
    }

    [Fact]
    public async Task Stellgliedpruefung_verweigert_falschen_Motorzustand_und_laesst_sich_abbrechen()
    {
        var (bus, sim, _) = await TestVehicle.ConnectAsync();
        await using var _bus = bus;
        var service = new ActuatorService(bus, VehicleCatalog.Default);
        var pump = WorkshopCatalog.FindTest(VehicleCatalog.Default, WorkshopCatalog.FuelPump)!;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunAsync(pump, pump.Levels[0], Ct, Step));
        Assert.Contains("Motor läuft", error.Message, StringComparison.Ordinal);

        SetEngine(sim.Engine, running: false);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var running = service.RunAsync(pump, pump.Levels[0], stop.Token);
        for (var i = 0; i < 100 && sim.Engine.ActuatorValue(pump.Lid) == 0; i++)
        {
            await Task.Delay(20, Ct);
        }

        Assert.Equal(1, sim.Engine.ActuatorValue(pump.Lid));
        await stop.CancelAsync();
        Assert.True((await running).Stopped);
        Assert.Equal(0, sim.Engine.ActuatorValue(pump.Lid));
    }

    [Fact]
    public void Zylinderabschaltung_zeigt_den_schwachen_Zylinder()
    {
        var time = new ManualTime();
        var engine = new EngineModel(TestVehicle.FastSimulator(), time);
        engine.SetFault(SimFault.InjectorCylinder3, true);
        double Drop(int cylinder)
        {
            Assert.True(engine.TryCutCylinder(0));
            time.Advance(TimeSpan.FromSeconds(8));
            var before = engine.Get("rpm");
            Assert.True(engine.TryCutCylinder(cylinder));
            time.Advance(TimeSpan.FromSeconds(4));
            return before - engine.Get("rpm");
        }

        time.Advance(TimeSpan.FromSeconds(30));
        var good = Drop(1);
        var weak = Drop(3);
        Assert.True(good > 60, $"Abfall Zylinder 1: {good:0}");
        Assert.True(weak < good * 0.7, $"Zylinder 3: {weak:0}, Zylinder 1: {good:0}");
        Assert.False(engine.TryCutCylinder(9));
    }

    [Fact]
    public async Task Lernwert_ist_nach_dem_Zuruecksetzen_null_und_kommt_bei_bestehendem_Defekt_wieder()
    {
        foreach (var vehicle in VehicleCatalog.Reference)
        {
            var (bus, sim, _) = await TestVehicle.ConnectAsync(TestVehicle.FastProfile(vehicle: vehicle), TestVehicle.FastSimulator(vehicle: vehicle));
            await using var _bus = bus;
            var service = new ActuatorService(bus, vehicle);
            foreach (var adaptation in WorkshopCatalog.AdaptationsFor(vehicle))
            {
                var result = await service.ResetAsync(adaptation, Ct);
                Assert.NotEqual(0, result.Before);
                Assert.Equal(0, result.After);
            }

            var boost = WorkshopCatalog.FindAdaptation(vehicle, WorkshopCatalog.AdaptBoost)!;
            sim.Engine.SetFault(SimFault.VntVacuumLeak, true);
            Assert.True((await service.ResetAsync(boost, Ct)).After > 15);
        }
    }

    [Theory]
    [InlineData("30 C6 07 1B 58", true)]  // 7000 = oberer Rand
    [InlineData("30 C6 07 1B 59", false)] // darüber
    [InlineData("30 C6 07 07 D0", true)]
    [InlineData("30 C6 07 07 CF", false)]
    [InlineData("30 C3 07 01", true)]
    [InlineData("30 C3 07 02", false)]
    [InlineData("30 C6 00", true)]
    [InlineData("30 C1 07 0F A0", false)] // andere Kennung
    [InlineData("30 F6 07 01", false)]    // Lernwerte brauchen ihre eigene Freigabe
    [InlineData("2F 60 B6 03 0F A0", true)]
    [InlineData("2F 60 B6 00", true)]
    [InlineData("2F 60 FF 03 0F A0", false)]
    [InlineData("10 03", true)]
    [InlineData("10 02", false)]
    [InlineData("31 01", false)]
    [InlineData("3B 01", false)]
    public void Freigabe_fuer_Stellglieder_laesst_nur_dokumentierte_Telegramme_durch(string request, bool allowed)
    {
        Assert.Equal(allowed, RequestPolicy.ActuatorControl.IsAllowed(EcuProtocol.Kwp2000, Hex.Parse(request), out _));
        Assert.False(RequestPolicy.ActuatorControl.IsAllowed(EcuProtocol.Ds2, [0x0E, 0x30, 0x01], out _));
        if (request[0] != '1')
        {
            Assert.False(RequestPolicy.SafeRead.IsAllowed(EcuProtocol.Kwp2000, Hex.Parse(request), out _));
        }
    }

    [Fact]
    public void Jedes_Telegramm_aus_dem_Katalog_passt_zur_Freigabe()
    {
        foreach (var vehicle in VehicleCatalog.All)
        {
            foreach (var test in WorkshopCatalog.TestsFor(vehicle))
            {
                var (wire, reason) = WorkshopCatalog.LiveWire(test, vehicle);
                if (wire == ActuatorWire.None)
                {
                    Assert.False(string.IsNullOrWhiteSpace(reason));
                    continue;
                }

                var values = test.Levels.SelectMany(l => l.Values);
                byte[][] requests = [WorkshopCatalog.ProbeRequest(test, wire), WorkshopCatalog.StopRequest(test, wire), .. values.Select(v => WorkshopCatalog.StartRequest(test, v, wire))];
                Assert.All(requests, r => Assert.True(RequestPolicy.ActuatorControl.IsAllowed(EcuProtocol.Kwp2000, r, out var why), $"{vehicle.Id} {test.Id}: {why}"));
            }
        }
    }

    [Fact]
    public void Am_echten_Fahrzeug_ist_nur_Dokumentiertes_frei()
    {
        ActuatorWire Wire(VehicleSpec v, string id) => WorkshopCatalog.LiveWire(WorkshopCatalog.FindTest(v, id)!, v).Wire;
        Assert.Equal(ActuatorWire.Kwp, Wire(VehicleCatalog.E46Coupe320cd, WorkshopCatalog.Boost));
        Assert.Equal(ActuatorWire.Kwp, Wire(VehicleCatalog.E91Touring318d, WorkshopCatalog.Egr));
        Assert.Equal(ActuatorWire.None, Wire(VehicleCatalog.E90Sedan335i, WorkshopCatalog.Fan));
        Assert.Equal(ActuatorWire.None, Wire(VehicleCatalog.Golf4TdiArl, WorkshopCatalog.Boost));
        Assert.All(VehicleCatalog.All, v => Assert.Equal(ActuatorWire.None, Wire(v, WorkshopCatalog.InjectorCut)));

        var free = VehicleCatalog.All.SelectMany(v => WorkshopCatalog.AdaptationsFor(v).Where(a => WorkshopCatalog.LiveReset(a, v).Request is not null).Select(a => (v, a))).ToList();
        Assert.NotEmpty(free);
        Assert.All(free, x =>
        {
            Assert.Equal(WorkshopCatalog.AdaptMaf, x.a.Id);
            Assert.Contains("DDE 6", x.v.Engine.EcuName, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Am_echten_Fahrzeug_wird_erst_gelesen_dann_gesteuert_und_immer_zurueckgegeben()
    {
        var sent = new List<string>();
        var length = 2;
        byte[]? Reply(byte address, byte[] r)
        {
            if (address != 0x12)
            {
                return null;
            }

            if (r[0] != 0x01)
            {
                sent.Add(Hex.Format(r));
            }

            return r switch
            {
                [0x01, 0x0C] => [0x41, 0x0C, 0x0C, 0x80], // 800 1/min
                [0x01, 0x0D] => [0x41, 0x0D, 0x00],
                [0x30, 0xC6, 0x01] => [0x70, 0xC6, 0x01, .. new byte[length]],
                [0x30, 0xC6, 0x07, ..] => [0x70, .. r[1..]],
                [0x30, 0xC6, 0x00] => [0x70, 0xC6, 0x00],
                [0x30, 0xF6, 0x07, 0x01] => [0x70, 0xF6, 0x07, 0x01],
                _ => [0x7F, r[0], 0x11],
            };
        }

        var vehicle = Dde6;
        var profile = LiveProfiles.Create(vehicle, LiveLink.BmwDcan, new LiveCapabilities(EngineIsKwp: true, ObdAddress: 0x12, ObdPids: new HashSet<byte> { 0x0C, 0x0D }));
        await using var bus = new DiagnosticBus(new DcanCable(Reply), profile, new TraceBuffer(), new BusOptions { KeepAlive = false }) { SafeRead = false };
        await bus.ConnectAsync(Ct);
        var service = new ActuatorService(bus, vehicle);
        var boost = WorkshopCatalog.FindTest(vehicle, WorkshopCatalog.Boost)!;
        Assert.Null((await service.RunAsync(boost, boost.Levels[0], Ct, TimeSpan.FromMilliseconds(1))).ReturnError); // auch auf einem langsamen Rechner mehrere Stellwerte
        var controls = sent.Where(s => s.StartsWith("30", StringComparison.Ordinal)).ToList();
        Assert.Equal("30 C6 01", controls[0]);
        Assert.Equal("30 C6 07 07 D0", controls[1]);
        Assert.Equal("30 C6 07 1B 58", controls[2]);
        Assert.Equal("30 C6 00", controls[^1]);

        // Passt die Länge nicht, wird nichts bewegt.
        length = 1;
        sent.Clear();
        await Assert.ThrowsAsync<UnexpectedResponseException>(() => service.RunAsync(boost, boost.Levels[0], Ct, Step));
        Assert.Equal(["30 C6 01"], sent.Where(s => s.StartsWith("30", StringComparison.Ordinal)));

        // Nur-Lesen-Schutz: kein einziges Ansteuer-Telegramm auf der Leitung.
        length = 2;
        sent.Clear();
        bus.SafeRead = true;
        await Assert.ThrowsAsync<RequestBlockedException>(() => service.RunAsync(boost, boost.Levels[0], Ct, Step));
        Assert.DoesNotContain(sent, s => s.StartsWith("30", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Vag_Stellglieddiagnose_schaltet_ueber_KWP1281_von_Bauteil_zu_Bauteil()
    {
        var bitTime = TimeSpan.FromMilliseconds(2);
        var ecu = new Kwp1281Ecu(bitTime) { Address = 0x01, Identification = ["038906019HJ "] };
        ecu.Groups[0x01] = [0x01, 0, 0, 0x03, 0, 0, 0x15, 0, 0, 0x05, 10, 180];
        ecu.Actuators.Enqueue(1265);
        ecu.Actuators.Enqueue(1262);
        var profile = LiveProfiles.Create(VehicleCatalog.Golf4TdiArl, LiveLink.VagKwp1281, new LiveCapabilities());
        await using var bus = new DiagnosticBus(new Kwp1281Transport(ecu, bitTime: bitTime), profile, new TraceBuffer(), new BusOptions { KeepAlive = false }) { SafeRead = false };
        await bus.ConnectAsync(Ct);
        var service = new ActuatorService(bus, VehicleCatalog.Golf4TdiArl);
        Assert.Equal(1265, await service.NextVagActuatorAsync(first: true, Ct));
        Assert.Equal("Magnetventil für Ladedruckbegrenzung (N75)", WorkshopCatalog.VagActuatorName((await service.NextVagActuatorAsync(first: false, Ct))!.Value));
        Assert.Null(await service.NextVagActuatorAsync(first: false, Ct));
        await service.StopVagActuatorsAsync();
        Assert.True((await EcuScanner.IdentifyAsync(bus, bus.Profile.GetEcu("DDE"), Ct)).Reachable);
        Assert.Equal(2, ecu.Sessions);
    }

    [Fact]
    public void Pruefplan_fuehrt_vom_Ansehen_ueber_Stellglied_und_Log_zum_Loeschen()
    {
        var plan = GuidedDiagnosis.Build(KnowledgeOf(VehicleCatalog.Default).Find("DDE", "P0299")!, VehicleCatalog.Default);
        var kinds = plan.Select(s => s.Kind).ToList();
        Assert.Contains(plan.TakeWhile(s => s.Kind != GuideStepKind.Actuator), s => s.Title == "Unterdruckschläuche prüfen");
        Assert.Equal(WorkshopCatalog.Boost, plan.Single(s => s.Kind == GuideStepKind.Actuator).TargetId);
        Assert.Contains("boost_set", plan.Single(s => s.Kind == GuideStepKind.Log).Signals);
        Assert.True(kinds.IndexOf(GuideStepKind.Actuator) < kinds.IndexOf(GuideStepKind.Log));
        Assert.Equal([GuideStepKind.Log, GuideStepKind.Adaptation, GuideStepKind.Clear], kinds[^3..]);

        // Jeder bekannte Fehler und auch ein unbekannter Code bekommt einen Plan, an jedem Fahrzeug.
        foreach (var vehicle in VehicleCatalog.Reference)
        {
            Assert.All([.. KnowledgeOf(vehicle).Entries, DtcKnowledgeBase.Unknown("DDE", "P9999")], k => Assert.Equal(GuideStepKind.Clear, GuidedDiagnosis.Build(k, vehicle)[^1].Kind));
        }
    }

    [Fact]
    public async Task Aufzeichnung_kommt_in_beiden_Formaten_unveraendert_zurueck()
    {
        var profile = ProfileLoader.LoadDefault();
        MeasurementDefinition[] columns = [profile.GetMeasurement("rpm"), profile.GetMeasurement("boost_act")];
        foreach (var format in new[] { CsvFormat.GermanExcel, CsvFormat.International })
        {
            var path = Path.Combine(Path.GetTempPath(), $"trackcore-test-{Guid.NewGuid():N}.csv");
            try
            {
                using (var recorder = new CsvRecorder(path, columns, format))
                {
                    recorder.Write(Sample(0, new() { ["rpm"] = 800, ["boost_act"] = 1012.4 }));
                    recorder.Write(Sample(0.5, new() { ["rpm"] = 2500 }));
                    recorder.Write(Sample(1.25, new() { ["rpm"] = 4000, ["boost_act"] = 2280 }));
                }

                await File.AppendAllTextAsync(path, "1,", Ct); // abgebrochene letzte Zeile
                var file = RecordingFile.Load(path);
                Assert.Equal([0, 0.5, 1.25], file.Seconds);
                Assert.Equal([columns[0].Label, columns[1].Label], file.Series.Select(s => s.Label));
                Assert.Equal("hPa", file.Series[1].Unit);
                Assert.True(double.IsNaN(file.Series[1].Values[1]));
                Assert.Equal((800, 4000), (file.Series[0].Min, file.Series[0].Max));
                Assert.Equal(2, file.NearestRow(9));
                Assert.Equal(1, file.NearestRow(0.8));
            }
            finally
            {
                File.Delete(path);
            }
        }

        Assert.Throws<FormatException>(() => RecordingFile.Parse("x.csv", new StringReader("Artikel;Preis\n1;2")));
        Assert.Throws<FormatException>(() => RecordingFile.Parse("x.csv", new StringReader("Zeit [s];Drehzahl [1/min]\n")));
    }

    /// <summary>Motor an oder aus, und warten, bis er wirklich läuft bzw. steht.</summary>
    private static void SetEngine(EngineModel engine, bool running)
    {
        engine.Scenario = running ? EngineScenario.Idle : EngineScenario.IgnitionOn;
        engine.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(running, engine.Get("rpm") > 400);
    }

    private static LiveSample Sample(double seconds, Dictionary<string, double> values) =>
        new(DateTimeOffset.Now, seconds, 0, values, new Dictionary<string, string>(), TimeSpan.Zero);

    private static byte[] Ds2(byte address, byte[] data) => TrackCore.Protocols.Ds2.Ds2Frame.Encode(address, data);
}
