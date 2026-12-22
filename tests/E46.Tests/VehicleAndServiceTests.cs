using E46.Core.Profiles;
using E46.Core.Service;
using E46.Core.Tuning;
using E46.Core.Vehicles;
using E46.Diagnostics;
using E46.Protocols;
using E46.Protocols.Bus;
using E46.Simulator;
using E46.Tuning;

namespace E46.Tests;

/// <summary>Fahrzeugprofile (E46 320cd, E91 318d, F06 640d) und die Werkstattfunktionen „Service &amp; Check“.</summary>
public sealed class VehicleAndServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> VehicleIds => [.. VehicleCatalog.All.Select(v => v.Id)];

    [Fact]
    public void Katalog_enthaelt_alle_Fahrzeuge()
    {
        Assert.Equal(
            ["e46-320cd", "e46-330d", "e91-318d", "e90-335i", "f06-640d", "golf4-19tdi-arl", "golf5-20tdi-bkd", "golf6-gti-cczb"],
            VehicleCatalog.All.Select(v => v.Id));
        var e46 = VehicleCatalog.Get("e46-320cd");
        Assert.Equal(("M47TU", 150, 330, 2004), (e46.Engine.Code, e46.Engine.PowerPs, e46.Engine.TorqueNm, e46.Year));
        var e91 = VehicleCatalog.Get("e91-318d");
        Assert.Equal(("N47", 143, 300, 2007), (e91.Engine.Code, e91.Engine.PowerPs, e91.Engine.TorqueNm, e91.Year));
        var f06 = VehicleCatalog.Get("f06-640d");
        Assert.Equal(("N57Z", 313, 630, 2013), (f06.Engine.Code, f06.Engine.PowerPs, f06.Engine.TorqueNm, f06.Year));
        Assert.Same(e46, VehicleCatalog.Default);
        Assert.Null(VehicleCatalog.Find("gibt-es-nicht"));

        Assert.False(e46.Engine.HasDpf);
        Assert.True(e91.Engine.HasDpf && f06.Engine.HasDpf);
        Assert.False(e46.Battery.HasIbs);
        Assert.True(e91.Battery.HasIbs && f06.Battery.HasIbs);
        Assert.False(e46.HasCbs);
        Assert.True(f06.Drivetrain.Automatic);
        Assert.Equal(8, f06.Drivetrain.GearRatios.Count);

        // Echtes Fahrzeug: nur die E46 über K-Line (lesend); alle anderen brauchen CAN, ENET oder KWP1281.
        Assert.Equal(["e46-320cd", "e46-330d"], VehicleCatalog.All.Where(v => v.RealVehicleSupported).Select(v => v.Id));
        Assert.All(VehicleCatalog.All.Where(v => !v.RealVehicleSupported), v => Assert.False(string.IsNullOrWhiteSpace(v.RealVehicleNote)));

        // Kennungen, Fahrgestellnummern und Profile sind eindeutig.
        Assert.Equal(VehicleCatalog.All.Count, VehicleCatalog.All.Select(v => v.SimSoftwareIdent).Distinct().Count());
        Assert.Equal(VehicleCatalog.All.Count, VehicleCatalog.All.Select(v => v.SimulatorVin).Distinct().Count());
        Assert.Equal(VehicleCatalog.All.Count, VehicleCatalog.All.Select(v => v.ProfileResource).Distinct().Count());
        Assert.All(VehicleCatalog.All, v => Assert.Equal(17, v.SimulatorVin.Length));
    }

    [Theory]
    [InlineData("e46-330d", "M57TU", 204, 410, 2004, 6, FuelKind.Diesel, InjectionSystem.CommonRail, DiagnosticLine.KLine, true)]
    [InlineData("e90-335i", "N54", 306, 400, 2007, 6, FuelKind.Petrol, InjectionSystem.GasolineDirect, DiagnosticLine.Can, false)]
    [InlineData("golf4-19tdi-arl", "ARL", 150, 320, 2003, 4, FuelKind.Diesel, InjectionSystem.UnitInjector, DiagnosticLine.KLine, true)]
    [InlineData("golf5-20tdi-bkd", "BKD", 140, 320, 2006, 4, FuelKind.Diesel, InjectionSystem.UnitInjector, DiagnosticLine.Can, false)]
    [InlineData("golf6-gti-cczb", "CCZB", 211, 280, 2010, 4, FuelKind.Petrol, InjectionSystem.GasolineDirect, DiagnosticLine.Can, false)]
    public void Neue_Fahrzeuge_haben_die_richtigen_Eckdaten(
        string id, string code, int ps, int nm, int year, int cylinders, FuelKind fuel, InjectionSystem injection, DiagnosticLine line, bool bridged)
    {
        var v = VehicleCatalog.Get(id);
        Assert.Equal((code, ps, nm, year, cylinders), (v.Engine.Code, v.Engine.PowerPs, v.Engine.TorqueNm, v.Year, v.Engine.Cylinders));
        Assert.Equal((fuel, injection), (v.Engine.Fuel, v.Engine.Injection));
        Assert.Equal((line, bridged), (v.Connection.Line, v.Connection.BridgePins7And8));
        Assert.Equal(fuel == FuelKind.Petrol, v.StockTune.Axis.Contains(7000));
    }

    [Theory]
    [MemberData(nameof(VehicleIds))]
    public void Reparaturhilfe_deckt_alle_Defekte_des_Fahrzeugs_ab(string id)
    {
        var vehicle = VehicleCatalog.Get(id);
        var ids = ProfileLoader.Load(vehicle).Measurements.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var knowledge = E46.Core.Faults.DtcKnowledgeBase.LoadFor(vehicle, ids);
        foreach (var fault in SimFaultCatalog.For(vehicle))
        {
            Assert.NotNull(knowledge.Find(fault.EcuId, fault.Code));
        }

        if (vehicle.Engine.EcuKind != "DDE")
        {
            Assert.DoesNotContain(knowledge.Entries, e => e.Meaning.Contains("DDE", StringComparison.Ordinal));
        }
    }

    [Theory]
    [MemberData(nameof(VehicleIds))]
    public void Jeder_Defekt_wird_von_der_Eigendiagnose_erkannt(string id)
    {
        var vehicle = VehicleCatalog.Get(id);
        foreach (var fault in SimFaultCatalog.For(vehicle).Where(f => f.EcuId == "DDE"))
        {
            var engine = new EngineModel(
                new SimulatorOptions { Vehicle = vehicle, InitialScenario = EngineScenario.Idle, InitialCoolant = 88 },
                new EngineModelTests.FrozenTime())
            {
                Load = LoadMode.Dyno,
                BrakeMode = DynoBrakeMode.Hold,
                BrakeRpm = vehicle.Engine.IsPetrol ? 3500 : 2500,
            };
            engine.SetFault(fault.Fault, true);
            engine.Scenario = EngineScenario.Manual;
            engine.ManualPedal = 100;
            engine.Advance(TimeSpan.FromSeconds(20));
            Assert.True(
                engine.Dtc.Entries.Any(e => E46.Core.Faults.DtcCodec.ToSae((ushort)e.Code) == fault.Code),
                $"{fault.Fault} ({fault.Code}) nicht erkannt; gespeichert: {string.Join(", ", engine.Dtc.Entries.Select(e => E46.Core.Faults.DtcCodec.ToSae((ushort)e.Code)))}");
        }
    }

    [Theory]
    [MemberData(nameof(VehicleIds))]
    public void Ohne_Defekt_bleibt_der_Fehlerspeicher_leer(string id)
    {
        var vehicle = VehicleCatalog.Get(id);
        var engine = new EngineModel(
            new SimulatorOptions { Vehicle = vehicle, InitialScenario = EngineScenario.Idle, InitialCoolant = 88 },
            new EngineModelTests.FrozenTime());
        engine.Advance(TimeSpan.FromSeconds(10));
        engine.Scenario = EngineScenario.DynoPull;
        engine.Advance(TimeSpan.FromSeconds(40));
        engine.Scenario = EngineScenario.Sprint;
        engine.Advance(TimeSpan.FromSeconds(30));
        engine.TargetSpeedKmh = 50;
        engine.Scenario = EngineScenario.Drive;
        engine.Advance(TimeSpan.FromSeconds(30));
        Assert.Empty(engine.Dtc.Entries);
    }

    [Theory]
    [MemberData(nameof(VehicleIds))]
    public void Profil_ist_vollstaendig_und_konsistent(string id)
    {
        var vehicle = VehicleCatalog.Get(id);
        var profile = ProfileLoader.Load(vehicle);

        Assert.Contains(profile.Ecus, e => e.Id == "DDE" && e.Protocol == EcuProtocol.Kwp2000);
        foreach (var m in profile.Measurements)
        {
            Assert.NotNull(profile.GetBlock(m));
        }

        // Für den Gebrauchtwagen-Check: Kombi, Lichtmodul, Zugang (EWS/CAS) und DDE speichern Kilometer und FIN.
        foreach (var role in new[] { "KOMBI", "LSZ", "EWS", "DDE" })
        {
            var ecu = profile.GetEcu(role);
            Assert.NotNull(ecu.Vin);
        }

        Assert.NotNull(profile.GetEcu("KOMBI").Odometer);
        Assert.NotNull(profile.GetEcu("DDE").Odometer);
        Assert.Equal(vehicle.Engine.HasDpf, profile.Measurements.Any(m => m.Id == "dpf_soot"));
        Assert.Equal(vehicle.Drivetrain.Automatic, profile.Ecus.Any(e => e.Id == "EGS"));
    }

    [Theory]
    [MemberData(nameof(VehicleIds))]
    public void Serienleistung_auf_dem_Pruefstand_passt_zu_den_Werksangaben(string id)
    {
        var vehicle = VehicleCatalog.Get(id);
        var result = DynoRunner.Run(vehicle.StockTune, vehicle: vehicle);

        Assert.InRange(result.PeakPower.PowerPs, vehicle.Engine.PowerPs * 0.96, vehicle.Engine.PowerPs * 1.04);
        Assert.InRange(result.PeakTorque.TorqueNm, vehicle.Engine.TorqueNm * 0.96, vehicle.Engine.TorqueNm * 1.05);
        Assert.Empty(result.Events);
        Assert.False(result.LimpMode);
    }

    [Theory]
    [MemberData(nameof(VehicleIds))]
    public void Test_Maps_steigern_die_Leistung_und_Overbred_zerstoert_Bauteile(string id)
    {
        var vehicle = VehicleCatalog.Get(id);
        var presets = TunePresets.For(vehicle);
        Assert.Equal(4, presets.Count);

        var stock = DynoRunner.Run(presets[0], vehicle: vehicle);
        var stage1 = DynoRunner.Run(presets[1], vehicle: vehicle);
        var overbred = DynoRunner.Run(presets[3], vehicle: vehicle);

        Assert.True(stage1.PeakPower.PowerPs > stock.PeakPower.PowerPs * 1.08, $"Stage 1: {stage1.Summary}");
        Assert.False(stage1.HasDamage, stage1.Summary);
        Assert.True(overbred.HasDamage, overbred.Summary);
    }

    [Theory]
    [MemberData(nameof(VehicleIds))]
    public void Getriebe_und_Uebersetzung_kommen_aus_dem_Fahrzeug(string id)
    {
        var vehicle = VehicleCatalog.Get(id);
        var engine = new EngineModel(new SimulatorOptions { Vehicle = vehicle }, new EngineModelTests.FrozenTime());

        Assert.Same(vehicle, engine.Vehicle);
        Assert.Equal(vehicle.Drivetrain.GearRatios, engine.GearRatios);
        Assert.Equal(vehicle.Drivetrain.DynoGear, engine.DynoGear);
        var speed = EngineModel.SpeedKmhAt(vehicle, 3000, vehicle.Drivetrain.GearRatios.Count);
        Assert.InRange(speed, 90, 260);
        Assert.Equal(vehicle.SimulatorOdometerKm, engine.OdometerKm, 0);
    }

    [Fact]
    public void Gebrauchte_Steuergeraete_der_anderen_Motoren_werden_erkannt()
    {
        var n47 = VehicleCatalog.Get("e91-318d");
        var bin = SimBin.Build(n47.StockTune, "Serie", SimBin.SoftwareIdentFor("N47"));
        var asN47 = SimBin.Analyze(bin, SimBin.SoftwareIdentFor("N47"));
        var asM47 = SimBin.Analyze(bin, SimBin.SoftwareIdentFor("M47TU"));
        Assert.False(asN47.HasErrors, string.Join(" ", asN47.Findings.Select(f => f.Text)));
        Assert.True(asN47.CanTest);
        Assert.True(asM47.HasErrors);
    }

    // ---------------- Partikelfilter ----------------

    [Fact]
    public void Dpf_Zwangsregeneration_braucht_warmen_Motor_und_baut_Russ_ab()
    {
        var vehicle = VehicleCatalog.Get("e91-318d");
        var engine = new EngineModel(new SimulatorOptions { Vehicle = vehicle, InitialScenario = EngineScenario.Idle, InitialCoolant = 20 }, new EngineModelTests.FrozenTime());
        engine.SetDpfSoot(26);
        engine.Advance(TimeSpan.FromSeconds(2));

        var cold = engine.RequestDpfRegeneration();
        Assert.False(cold.Accepted);
        Assert.Contains(cold.Blockers, b => b.Contains("Kühlmittel", StringComparison.Ordinal));

        engine.WarmUp();
        Assert.Empty(engine.DpfRegenerationBlockers());
        Assert.True(engine.RequestDpfRegeneration().Accepted);
        var before = engine.Dpf!.SootGrams;

        engine.Advance(TimeSpan.FromSeconds(90));
        var dpf = engine.Dpf!;
        Assert.Equal(DpfRegenerationState.Active, dpf.State);
        Assert.True(dpf.TemperatureC > 560, $"Temperatur vor DPF {dpf.TemperatureC:0} °C");
        Assert.True(engine.Get("rpm") > vehicle.Engine.IdleRpm + 200, "Leerlauf während der Regeneration angehoben");

        engine.Advance(TimeSpan.FromMinutes(20));
        dpf = engine.Dpf!;
        Assert.True(dpf.SootGrams < before / 2, $"Ruß {before:0.0} → {dpf.SootGrams:0.0} g");
        Assert.Equal(DpfRegenerationState.Off, dpf.State);
        Assert.True(dpf.Regenerations >= 1);
    }

    [Fact]
    public void E46_hat_keinen_Partikelfilter()
    {
        var engine = new EngineModel(new SimulatorOptions(), new EngineModelTests.FrozenTime());
        Assert.Null(engine.Dpf);
        Assert.False(engine.RequestDpfRegeneration().Accepted);
    }

    [Fact]
    public async Task Dpf_Werte_und_Anforderung_ueber_den_Bus()
    {
        var vehicle = VehicleCatalog.Get("f06-640d");
        var (bus, sim, _) = await TestVehicle.ConnectAsync(TestVehicle.FastProfile(vehicle: vehicle), TestVehicle.FastSimulator(vehicle: vehicle));
        await using var _ = bus;
        var client = new VehicleServiceClient(bus, vehicle);

        // Kalt: die DDE lehnt ab.
        sim.Engine.SetDpfSoot(25);
        await Assert.ThrowsAsync<NegativeResponseException>(() => client.RequestDpfRegenerationAsync(Ct));

        sim.Engine.WarmUp();
        await client.RequestDpfRegenerationAsync(Ct);
        Assert.Equal(DpfRegenerationState.Requested, sim.Engine.Dpf!.State);

        var selection = bus.Profile.Measurements.Where(m => m.Id.StartsWith("dpf_", StringComparison.Ordinal)).ToList();
        Assert.Equal(6, selection.Count);
        LiveSample? sample = null;
        await foreach (var s in new LiveDataService(bus).RunAsync(selection, TimeSpan.Zero, Ct))
        {
            sample = s;
            break;
        }

        Assert.InRange(sample!.Values["dpf_soot"], 24, 26);
        Assert.InRange(sample.Values["dpf_regen"], 1, 2);
        Assert.True(sample.Values["dpf_dp"] > 0);
    }

    // ---------------- Gebrauchtwagen-Check ----------------

    [Theory]
    [MemberData(nameof(VehicleIds))]
    public async Task Originalzustand_ist_stimmig(string id)
    {
        var vehicle = VehicleCatalog.Get(id);
        var (bus, _, _) = await TestVehicle.ConnectAsync(TestVehicle.FastProfile(vehicle: vehicle), TestVehicle.FastSimulator(vehicle: vehicle));
        await using var _ = bus;
        var client = new VehicleServiceClient(bus, vehicle);

        var odometers = await client.ReadOdometersAsync(Ct);
        var vins = await client.ReadVinsAsync(Ct);
        var odo = VehicleServiceClient.EvaluateOdometers(odometers);
        var vin = VehicleServiceClient.EvaluateVins(vins, vehicle.SimulatorVin);

        Assert.Equal(CheckVerdict.Ok, odo.Verdict);
        Assert.Equal(CheckVerdict.Ok, vin.Verdict);
        Assert.True(odometers.Count(v => v.Km is not null) >= (vehicle.Family == VehicleFamily.E46 ? 3 : 4), string.Join(", ", odometers.Select(v => $"{v.EcuLabel}={v.Km}")));
        Assert.All(odometers.Where(v => v.Km is not null), v => Assert.InRange(v.Km!.Value, vehicle.SimulatorOdometerKm - 20, vehicle.SimulatorOdometerKm + 1));
        Assert.All(vins.Where(v => v.Vin is not null), v => Assert.EndsWith(vehicle.ShortVin, v.Vin!, StringComparison.Ordinal));

        var egs = odometers.Single(v => v.EcuLabel.StartsWith("EGS", StringComparison.Ordinal) || v.EcuName.Contains("Getriebe", StringComparison.Ordinal));
        Assert.Equal(vehicle.Drivetrain.Automatic, egs.Km is not null);
    }

    [Theory]
    [InlineData(ManipulationScenario.ClusterRolledBack, CheckVerdict.Alarm, CheckVerdict.Ok)]
    [InlineData(ManipulationScenario.ClusterAndLightModuleRolledBack, CheckVerdict.Alarm, CheckVerdict.Ok)]
    [InlineData(ManipulationScenario.EngineEcuSwapped, CheckVerdict.Alarm, CheckVerdict.Alarm)]
    [InlineData(ManipulationScenario.ClusterSwapped, CheckVerdict.Alarm, CheckVerdict.Alarm)]
    public async Task Manipulation_wird_entlarvt(ManipulationScenario scenario, CheckVerdict odometerVerdict, CheckVerdict vinVerdict)
    {
        var (bus, sim, _) = await TestVehicle.ConnectAsync();
        await using var _ = bus;
        sim.Service.ApplyScenario(scenario);
        var client = new VehicleServiceClient(bus, sim.Engine.Vehicle);

        var odo = VehicleServiceClient.EvaluateOdometers(await client.ReadOdometersAsync(Ct));
        var vin = VehicleServiceClient.EvaluateVins(await client.ReadVinsAsync(Ct));

        Assert.Equal(odometerVerdict, odo.Verdict);
        Assert.Equal(vinVerdict, vin.Verdict);
        if (scenario == ManipulationScenario.ClusterRolledBack)
        {
            Assert.Contains(odo.Findings, f => f.Contains("zurückgedrehten Tachos", StringComparison.Ordinal));
        }

        if (scenario == ManipulationScenario.EngineEcuSwapped)
        {
            Assert.Contains(odo.Findings, f => f.Contains("gebrauchtes Steuergerät", StringComparison.Ordinal));
            Assert.Contains(vin.Findings, f => f.StartsWith("DDE", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Kilometer_Auswertung_toleriert_das_Speicherraster()
    {
        StoredValue V(string label, double km) => new(label, label, km, null, null);
        var ok = VehicleServiceClient.EvaluateOdometers([V("KOMBI", 187_452), V("LSZ", 187_448), V("EWS", 187_448), V("DDE", 187_440)]);
        Assert.Equal(CheckVerdict.Ok, ok.Verdict);

        var hint = VehicleServiceClient.EvaluateOdometers([V("KOMBI", 187_000), V("DDE", 187_500)]);
        Assert.Equal(CheckVerdict.Hint, hint.Verdict);

        var partial = VehicleServiceClient.EvaluateOdometers([V("KOMBI", 187_000)]);
        Assert.Equal(CheckVerdict.Hint, partial.Verdict);
    }

    [Fact]
    public void Fin_Auswertung_nutzt_die_Vorgabe_vom_Typenschild()
    {
        StoredValue V(string label, string vin) => new(label, label, null, vin, null);
        var values = new[] { V("DDE", "WBABW51060JZ46320"), V("KOMBI", "JZ46320"), V("EWS", "JZ46320") };
        Assert.Equal(CheckVerdict.Ok, VehicleServiceClient.EvaluateVins(values).Verdict);
        var wrong = VehicleServiceClient.EvaluateVins(values, "WBABW51060JZ99999");
        Assert.Equal(CheckVerdict.Alarm, wrong.Verdict);
        Assert.Contains(wrong.Findings, f => f.Contains("vorgegebene FIN", StringComparison.Ordinal));
    }

    // ---------------- Wartungsanzeige und Batterie ----------------

    [Fact]
    public async Task Cbs_Oelservice_zuruecksetzen()
    {
        var vehicle = VehicleCatalog.Get("e91-318d");
        var (bus, _, _) = await TestVehicle.ConnectAsync(TestVehicle.FastProfile(vehicle: vehicle), TestVehicle.FastSimulator(vehicle: vehicle));
        await using var _ = bus;
        var client = new VehicleServiceClient(bus, vehicle);

        var before = await client.ReadServiceAsync(Ct);
        Assert.Equal(5, before.Count);
        Assert.True(before.Single(s => s.Item == ServiceItem.EngineOil).RemainingPercent < 20);

        var oil = await client.ResetServiceAsync(ServiceItem.EngineOil, Ct);
        Assert.Equal(100, oil.RemainingPercent);
        Assert.InRange(oil.RemainingKm!.Value, 29_950, 30_000);
        Assert.False(oil.Due);
    }

    [Fact]
    public async Task Sia_des_E46_kennt_keine_Bremsbelag_Intervalle()
    {
        var (bus, _, _) = await TestVehicle.ConnectAsync();
        await using var _ = bus;
        var client = new VehicleServiceClient(bus, VehicleCatalog.Default);
        var items = await client.ReadServiceAsync(Ct);
        Assert.Equal([ServiceItem.EngineOil, ServiceItem.VehicleCheck, ServiceItem.BrakeFluid], items.Select(i => i.Item));
        await Assert.ThrowsAnyAsync<Exception>(() => client.ResetServiceAsync(ServiceItem.BrakePadsFront, Ct));
    }

    [Fact]
    public async Task Batteriewechsel_registrieren_beim_F06()
    {
        var vehicle = VehicleCatalog.Get("f06-640d");
        var (bus, _, _) = await TestVehicle.ConnectAsync(TestVehicle.FastProfile(vehicle: vehicle), TestVehicle.FastSimulator(vehicle: vehicle));
        await using var _ = bus;
        var client = new VehicleServiceClient(bus, vehicle);

        var old = await client.ReadBatteryAsync(Ct);
        Assert.Equal(90, old.CapacityAh);
        Assert.True(old.DaysSinceRegistration > 300);

        var fresh = await client.RegisterBatteryAsync(105, BatteryType.Agm, Ct);
        Assert.Equal(105, fresh.CapacityAh);
        Assert.Equal(BatteryType.Agm, fresh.Type);
        Assert.Equal(0, fresh.DaysSinceRegistration);
        Assert.Equal(100, fresh.StateOfHealthPercent);

        // Unbekannte Kapazität lehnt das Energiemanagement ab.
        await Assert.ThrowsAnyAsync<ArgumentException>(() => client.RegisterBatteryAsync(44, BatteryType.Agm, Ct));
    }

    [Fact]
    public async Task E46_ohne_IBS_registriert_keine_Batterie()
    {
        var (bus, _, _) = await TestVehicle.ConnectAsync();
        await using var _ = bus;
        var client = new VehicleServiceClient(bus, VehicleCatalog.Default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.RegisterBatteryAsync(90, BatteryType.LeadAcid, Ct));
    }

    [Fact]
    public void Servicefunktionen_sind_am_echten_Fahrzeug_gesperrt()
    {
        Assert.True(RequestPolicy.SimulatedService.SimulatorOnly);
        Assert.True(RequestPolicy.SimulatedService.IsAllowed(EcuProtocol.Ds2, ServiceTelegrams.ResetServiceRequest(ServiceItem.EngineOil), out _));
        Assert.False(RequestPolicy.ReadOnly.IsAllowed(EcuProtocol.Ds2, ServiceTelegrams.ResetServiceRequest(ServiceItem.EngineOil), out _));
        Assert.False(RequestPolicy.ReadOnly.IsAllowed(EcuProtocol.Kwp2000, ServiceTelegrams.DpfRegenerationRequest(), out _));
        Assert.True(RequestPolicy.ReadOnly.IsAllowed(EcuProtocol.Kwp2000, ServiceTelegrams.ReadBatteryRequest(), out _));
    }

    [Fact]
    public void Servicetelegramme_kodieren_und_dekodieren_verlustfrei()
    {
        ServiceItemStatus[] items =
        [
            new(ServiceItem.EngineOil, 12, 3_600, 4),
            new(ServiceItem.BrakeFluid, 0, null, -2),
            new(ServiceItem.BrakePadsRear, 55, 38_500, null),
        ];
        var decoded = ServiceTelegrams.DecodeServiceStatus(ServiceTelegrams.EncodeServiceStatus(items));
        Assert.Equal(items, decoded);
        Assert.True(decoded[1].Due);

        var battery = new BatteryRegistration(80, BatteryType.Agm, 214_380, 12, 88, 97);
        Assert.Equal(battery, ServiceTelegrams.DecodeBattery(ServiceTelegrams.EncodeBattery(battery)));
    }
}
