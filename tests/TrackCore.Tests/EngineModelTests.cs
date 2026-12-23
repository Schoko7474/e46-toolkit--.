using TrackCore.Core.Faults;
using TrackCore.Core.Tuning;
using TrackCore.Simulator;

namespace TrackCore.Tests;

public sealed class EngineModelTests
{
    [Theory]
    [InlineData(2000, 315, 345)] // Serie: ~330 Nm
    [InlineData(2500, 315, 345)]
    [InlineData(4000, 250, 275)] // ~150 PS bei 4000 1/min
    public void Stock_FullLoadTorque_MatchesM47TU(int rpm, double minNm, double maxNm)
    {
        var engine = HoldOnDyno(rpm, TuneMap.Stock);
        var values = engine.Snapshot();
        Assert.InRange(values["torque"], minNm, maxNm);
    }

    [Fact]
    public void Stock_PeakPower_IsAbout150Ps()
    {
        var engine = HoldOnDyno(4000, TuneMap.Stock);
        Assert.InRange(engine.Get("power"), 142, 158);
        Assert.InRange(engine.Get("egt"), 600, 760);
        Assert.InRange(engine.Get("lambda"), 1.2, 1.6);
        Assert.InRange(engine.Get("rail_act"), 1550, 1650);
    }

    [Fact]
    public void Idle_IsStableAndWarmsUp()
    {
        var engine = new EngineModel(new SimulatorOptions { InitialScenario = EngineScenario.Idle }, new FrozenTime());
        engine.Advance(TimeSpan.FromSeconds(20));
        var v = engine.Snapshot();
        Assert.InRange(v["rpm"], 760, 840);
        Assert.InRange(v["injq"], 2, 8);
        Assert.InRange(v["maf_act"], 300, 450);
        Assert.InRange(v["egt"], 120, 280);
        Assert.Equal(0, v["gear"]);
        Assert.Equal(0, v["speed"], 1);
        Assert.True(v["coolant"] > 15);
    }

    [Fact]
    public void FreeRev_HitsRevLimiter_WithoutLoad()
    {
        var engine = new EngineModel(new SimulatorOptions { InitialScenario = EngineScenario.Manual }, new FrozenTime())
        {
            ManualPedal = 100,
        };
        engine.Advance(TimeSpan.FromSeconds(3));
        Assert.InRange(engine.Get("rpm"), 4500, 4950);
        Assert.Equal(0, engine.Get("speed"), 1);
    }

    [Fact]
    public void Drive_AcceleratesToTargetSpeed_AndShifts()
    {
        var engine = new EngineModel(new SimulatorOptions { InitialScenario = EngineScenario.Idle }, new FrozenTime());
        engine.TargetSpeedKmh = 25;
        engine.Scenario = EngineScenario.Drive;
        engine.Advance(TimeSpan.FromSeconds(15));
        var v = engine.Snapshot();
        Assert.InRange(v["speed"], 20, 30);
        Assert.InRange(v["gear"], 1, 3);
        Assert.InRange(v["rpm"], 900, 2600);
    }

    [Fact]
    public void Road_ThirdGearFullLoad_GainsSpeed()
    {
        var engine = new EngineModel(new SimulatorOptions { InitialScenario = EngineScenario.Idle }, new FrozenTime());
        engine.Load = LoadMode.Road;
        engine.Gear = 1;
        engine.ManualPedal = 60;
        engine.Scenario = EngineScenario.Manual;
        engine.Advance(TimeSpan.FromSeconds(3));
        engine.Gear = 2;
        engine.Advance(TimeSpan.FromSeconds(3));
        var speed = engine.Get("speed");
        Assert.InRange(speed, 25, 90);
        var rpm = engine.Get("rpm");
        var drive = engine.Vehicle.Drivetrain;
        var expected = speed / 3.6 / drive.WheelRadius * drive.GearRatios[1] * drive.FinalDrive * 60 / (2 * Math.PI);
        Assert.InRange(rpm, expected - 60, expected + 60); // Kupplung geschlossen: Drehzahl folgt der Geschwindigkeit
    }

    [Fact]
    public void VacuumLeak_SetsUnderboostDtc_AndLimpMode_UntilClearedAfterRepair()
    {
        var engine = HoldOnDyno(2500, TuneMap.Stock, configure: e => e.SetFault(SimFault.VntVacuumLeak, true), seconds: 6);
        var p0299 = DtcCodec.FromSae("P0299");
        Assert.Contains(engine.Dtc.Entries, e => e.Code == p0299);
        Assert.True(engine.LimpMode);
        Assert.True(engine.Get("torque") < 230, "Notlauf reduziert das Drehmoment");

        // Löschen, ohne zu reparieren: Fehler kommt unter Last zurück.
        engine.Dtc.Clear();
        engine.Advance(TimeSpan.FromSeconds(4));
        Assert.True(engine.LimpMode);

        // Reparieren und löschen: wieder volle Leistung.
        engine.SetFault(SimFault.VntVacuumLeak, false);
        engine.Dtc.Clear();
        engine.Advance(TimeSpan.FromSeconds(6));
        Assert.False(engine.LimpMode);
        Assert.Empty(engine.Dtc.Entries);
        Assert.InRange(engine.Get("torque"), 300, 345);
    }

    [Theory]
    [InlineData(SimFault.VntSticking, "P0234")]
    [InlineData(SimFault.ChargePipeLeak, "P0299")]
    [InlineData(SimFault.MafDrift, "P0101")]
    [InlineData(SimFault.EgrStuckOpen, "P0402")]
    [InlineData(SimFault.FuelFilterClogged, "P0087")]
    [InlineData(SimFault.RailRegulator, "P0088")]
    [InlineData(SimFault.InjectorCylinder3, "P0269")]
    [InlineData(SimFault.GlowPlugCylinder2, "P0672")]
    [InlineData(SimFault.GlowControlUnit, "P0670")]
    [InlineData(SimFault.SwirlFlapActuator, "P2008")]
    [InlineData(SimFault.ThermostatStuckOpen, "P0128")]
    [InlineData(SimFault.AlternatorWeak, "P0562")]
    public void EachDdeFault_IsDetected(SimFault fault, string code)
    {
        // Erst Volllast (Lade-/Raildruck-Überwachung), dann Leerlauf (Langzeit-Überwachungen).
        var engine = HoldOnDyno(2500, TuneMap.Stock, configure: e => e.SetFault(fault, true), seconds: 8);
        engine.Scenario = EngineScenario.Idle;
        engine.Load = LoadMode.Neutral;
        engine.Advance(TimeSpan.FromSeconds(20));
        Assert.Contains(engine.Dtc.Entries, e => DtcCodec.ToSae(e.Code) == code);
        Assert.Equal(code, SimFaultCatalog.Get(fault).Code);
    }

    [Fact]
    public void HealthyEngine_HasNoDtcs_AfterPullsAndIdle()
    {
        var engine = new EngineModel(new SimulatorOptions { InitialScenario = EngineScenario.DynoPull }, new FrozenTime());
        engine.Advance(TimeSpan.FromSeconds(45));
        engine.Scenario = EngineScenario.FreeRev;
        engine.Advance(TimeSpan.FromSeconds(20));
        Assert.Empty(engine.Dtc.Entries);
        Assert.False(engine.LimpMode);
    }

    internal static EngineModel HoldOnDyno(double rpm, TuneMap tune, Action<EngineModel>? configure = null, double seconds = 8)
    {
        var engine = new EngineModel(new SimulatorOptions { InitialScenario = EngineScenario.Idle, InitialCoolant = 85 }, new FrozenTime())
        {
            Tune = tune,
            Load = LoadMode.Dyno,
            BrakeMode = DynoBrakeMode.Hold,
            BrakeRpm = rpm,
        };
        configure?.Invoke(engine);
        engine.Scenario = EngineScenario.Manual;
        engine.ManualPedal = 100;
        engine.Advance(TimeSpan.FromSeconds(seconds));
        return engine;
    }

    internal sealed class FrozenTime : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }
}
