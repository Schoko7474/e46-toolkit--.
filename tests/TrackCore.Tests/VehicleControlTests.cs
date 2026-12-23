using TrackCore.Core.Faults;
using TrackCore.Simulator;

namespace TrackCore.Tests;

/// <summary>Bedienung des virtuellen Fahrzeugs: nichts blockiert, das Auto steht, solange niemand fährt.</summary>
public sealed class VehicleControlTests
{
    [Fact]
    public void MotorAus_WaehrendDerFahrt_GehtSofortAus_UndRolltAus()
    {
        var (time, engine, body) = Create();
        body.DriveOff(30);
        Step(time, body, 15);
        Assert.True(body.Snapshot().SpeedKmh > 25, $"{body.Snapshot().SpeedKmh} km/h");

        body.StopEngine();

        Assert.False(engine.IsRunning);
        Assert.False(body.Snapshot().EngineRunning);
        Assert.DoesNotContain(body.Events, e => e.Text.Contains("abgelehnt", StringComparison.Ordinal));
        Assert.Contains(body.Events, e => e.Text.Contains("rollt aus", StringComparison.Ordinal));
        Step(time, body, 1);
        Assert.True(body.Snapshot().Rpm < 100, $"Drehzahl {body.Snapshot().Rpm}");
        Step(time, body, 10);
        Assert.Equal(0, body.Snapshot().SpeedKmh, 1);
    }

    [Fact]
    public void ZuendungAus_WaehrendDerFahrt_WirdNichtAbgelehnt()
    {
        var (time, engine, body) = Create();
        body.DriveOff(30);
        Step(time, body, 15);

        Assert.True(body.IgnitionOff());
        Assert.False(engine.IsRunning);
        Assert.False(body.Snapshot().Ignition);
        Step(time, body, 12);
        Assert.Equal(0, body.Snapshot().SpeedKmh, 1);
    }

    [Fact]
    public void Abschliessen_WaehrendDerFahrt_UeberZvTaster()
    {
        var (time, _, body) = Create();
        body.DriveOff(30);
        Step(time, body, 15);

        Assert.True(body.Lock());

        var s = body.Snapshot();
        Assert.True(s.Locked);
        Assert.True(s.Ignition);
        Assert.True(s.EngineRunning);
    }

    [Fact]
    public void Fahrzeug_steht_ohne_Fahrbefehl()
    {
        var (time, engine, body) = Create();
        Step(time, body, 20);
        Assert.Equal(0, body.Snapshot().SpeedKmh, 1);

        // Handbetrieb auf dem Prüfstand, aber ohne Gas: Rollen stehen, Motor im Leerlauf.
        engine.Scenario = EngineScenario.Manual;
        engine.Load = LoadMode.Dyno;
        engine.BrakeMode = DynoBrakeMode.Hold;
        engine.BrakeRpm = 3000;
        engine.ManualPedal = 0;
        Step(time, body, 10);
        Assert.Equal(0, body.Snapshot().SpeedKmh, 1);
        Assert.InRange(body.Snapshot().Rpm, 650, 1000);

        // Gas geben: Rollen drehen, Fahrzeug "fährt" auf dem Prüfstand.
        engine.ManualPedal = 60;
        Step(time, body, 5);
        Assert.True(body.Snapshot().SpeedKmh > 60, $"{body.Snapshot().SpeedKmh} km/h");
        Assert.True(body.Snapshot().OnDyno);

        // Gas weg: Rollen laufen aus.
        engine.ManualPedal = 0;
        Step(time, body, 40);
        Assert.Equal(0, body.Snapshot().SpeedKmh, 1);

        // Handbetrieb auf der Straße ohne Gas: kein Kriechen.
        engine.Load = LoadMode.Road;
        Step(time, body, 10);
        Assert.Equal(0, body.Snapshot().SpeedKmh, 1);
    }

    [Fact]
    public void Anhalten_wirkt_auch_aus_dem_Handbetrieb()
    {
        var (time, engine, body) = Create();
        engine.Scenario = EngineScenario.Manual;
        engine.Load = LoadMode.Road;
        engine.Gear = 2;
        engine.ManualPedal = 40;
        Step(time, body, 8);
        Assert.True(body.Snapshot().SpeedKmh > 10, $"{body.Snapshot().SpeedKmh} km/h");

        body.Halt();
        Step(time, body, 20);

        Assert.Equal(0, body.Snapshot().SpeedKmh, 1);
        Assert.True(engine.IsRunning);
    }

    [Theory]
    [InlineData(SimFault.MafDrift, "P0101", true)]
    [InlineData(SimFault.VntVacuumLeak, "P0299", true)]
    [InlineData(SimFault.GlowPlugCylinder2, "P0672", false)]
    public void Fehler_ausloesen_schreibt_sofort_in_die_DDE(SimFault fault, string code, bool lamp)
    {
        var (time, engine, body) = Create();
        var raw = DtcCodec.FromSae(code);

        var info = body.TriggerFault(fault);

        Assert.Equal(code, info.Code);
        var entry = Assert.Single(engine.Dtc.Entries, e => e.Code == raw);
        Assert.True(entry.Present);
        Assert.Equal(lamp, entry.WarningLamp);
        Assert.Contains(body.Events, e => e.Text.Contains(code, StringComparison.Ordinal));

        // Im Leerlauf bleibt der Fehler vorhanden (unabhängig vom Betriebspunkt).
        Step(time, body, 10);
        Assert.True(engine.Dtc.Entries.Single(e => e.Code == raw).Present);
        Assert.Equal(lamp, body.Snapshot().EngineWarning);

        // Löschen ohne Reparatur: Fehler kommt sofort wieder.
        engine.Dtc.Clear();
        Step(time, body, 0.5);
        Assert.Contains(engine.Dtc.Entries, e => e.Code == raw && e.Present);

        // Reparieren, löschen: bleibt leer.
        engine.SetFault(fault, false);
        Step(time, body, 0.5);
        engine.Dtc.Clear();
        Step(time, body, 10);
        Assert.DoesNotContain(engine.Dtc.Entries, e => e.Code == raw);
    }

    [Fact]
    public void Fehler_ausloesen_Lampe_links_schreibt_in_das_LSZ()
    {
        var (_, _, body) = Create();

        var info = body.TriggerFault(SimFault.LowBeamLeft);

        Assert.Equal("LSZ", info.EcuId);
        Assert.Contains(body.FaultMemory("LSZ").Entries, e => e.Code == 0x21 && e.Present);
    }

    [Fact]
    public void Blinker_ohne_Zuendung_meldet_sich_statt_still_zu_ignorieren()
    {
        var (_, _, body) = Create();
        body.IgnitionOff();

        body.TapIndicator(IndicatorSide.Left);

        Assert.Contains(body.Events, e => e.Text.Contains("Zündung", StringComparison.Ordinal) && e.Source == "LSZ");
    }

    [Fact]
    public void Verbrauch_und_Raeder_werden_fuer_Kombi_und_3D_geliefert()
    {
        var (time, _, body) = Create();
        var idle = body.Snapshot();
        Assert.InRange(idle.FuelRateLph, 0.2, 1.5);
        Assert.Null(idle.FuelPer100Km);

        body.DriveOff(50);
        Step(time, body, 10);
        var a = body.Snapshot().WheelAngle;
        Step(time, body, 0.1);
        var moving = body.Snapshot();
        Assert.NotEqual(a, moving.WheelAngle);
        Assert.NotNull(moving.FuelPer100Km);
        Assert.InRange(moving.FuelPer100Km!.Value, 1, 40);
    }

    private static (ManualTime Time, EngineModel Engine, BodyModel Body) Create()
    {
        var time = new ManualTime();
        var engine = new EngineModel(new SimulatorOptions { InitialScenario = EngineScenario.Idle, InitialCoolant = 80 }, time);
        return (time, engine, new BodyModel(engine, time));
    }

    private static void Step(ManualTime time, BodyModel body, double seconds)
    {
        for (var t = 0.0; t < seconds; t += 0.1)
        {
            time.Advance(TimeSpan.FromSeconds(0.1));
            _ = body.Snapshot();
        }
    }
}
