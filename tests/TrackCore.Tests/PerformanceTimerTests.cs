using TrackCore.Core.Vehicles;
using TrackCore.Simulator;
using TrackCore.Tuning;

namespace TrackCore.Tests;

/// <summary>Performance-Timer: Zeitmessung mit bekannten Verläufen und Läufe aller Fahrzeuge.</summary>
public class PerformanceTimerTests
{
    public static TheoryData<string> VehicleIds => [.. VehicleCatalog.Reference.Select(v => v.Id)];

    /// <summary>Gleichmäßig beschleunigtes Fahrzeug mit unregelmäßigem Messtakt.</summary>
    private static PerformanceTimer Constant(double accelerationMs2, double seconds, double firstStep = 0.1)
    {
        var timer = new PerformanceTimer();
        for (var t = 0.0; t < 3; t += 0.1)
        {
            timer.Feed(t, 0); // Stand
        }

        var time = 0.0;
        var i = 0;
        while (time < seconds)
        {
            time += firstStep * (1 + (0.5 * (i++ % 3)));
            timer.Feed(3 + time, accelerationMs2 * time * 3.6);
        }

        return timer;
    }

    [Fact]
    public void Konstante_Beschleunigung_ergibt_die_berechneten_Zeiten()
    {
        const double a = 4.0;
        var result = Constant(a, 20, 0.02).Evaluate();
        const double startOffset = PerformanceTimer.StartKmh / 3.6 / a;
        Assert.Equal((100 / 3.6 / a) - startOffset, result["0-100"]!.Value, 0.03);
        Assert.Equal(40 / 3.6 / a, result["80-120"]!.Value, 0.001);
        Assert.Equal(100 / 3.6 / a, result["100-200"]!.Value, 0.001);
        Assert.Equal(Math.Sqrt(2 * PerformanceTimer.QuarterMileM / a), result.QuarterMileSeconds!.Value, 0.05);
        Assert.Equal(Math.Sqrt(2 * PerformanceTimer.QuarterMileM * a) * 3.6, result.QuarterMileKmh!.Value, 0.8);
    }

    [Fact]
    public void Rollout_verkuerzt_nur_die_Zeiten_aus_dem_Stand()
    {
        var timer = Constant(4.0, 20, 0.02);
        var plain = timer.Evaluate();
        var rollout = timer.Evaluate(rollout: true);
        Assert.Equal(Math.Sqrt(2 * PerformanceTimer.RolloutM / 4.0), plain["0-100"]!.Value - rollout["0-100"]!.Value, 0.05);
        Assert.Equal(plain["80-120"]!.Value, rollout["80-120"]!.Value, 6);
        Assert.Equal(plain["100-200"]!.Value, rollout["100-200"]!.Value, 6);
    }

    [Fact]
    public void Nicht_erreichte_Marken_bleiben_leer_und_ein_Einbruch_startet_die_Rollmessung_neu()
    {
        var timer = new PerformanceTimer();
        Assert.False(timer.Started);
        Assert.Null(timer.Evaluate()["0-100"]);
        (double T, double V)[] points = [(0, 0), (1, 40), (2, 90), (3, 70), (4, 90), (5, 110), (5, 300), (4.5, 300), (6, 130)];
        foreach (var (t, v) in points)
        {
            timer.Feed(t, v); // (5, 300) und (4.5, 300) haben keinen neuen Zeitstempel und zählen nicht
        }

        var result = timer.Evaluate();
        Assert.Equal(2.0, result["80-120"]!.Value, 6); // 80 bei 3,5 s (nach dem Einbruch), 120 bei 5,5 s
        Assert.Null(result["100-200"]);
        Assert.Null(result["0-200"]);
        Assert.Null(result.QuarterMileSeconds);
        timer.Reset();
        Assert.False(timer.Started);
        Assert.Empty(timer.Samples);
    }

    [Theory]
    [MemberData(nameof(VehicleIds))]
    public void Alle_Fahrzeuge_schaffen_den_Lauf_und_Stage_1_ist_schneller(string id)
    {
        var vehicle = VehicleCatalog.Get(id);
        var maps = TestMaps.For(vehicle);
        var stock = PerformanceRunner.Run(vehicle, maps[0].Tune, cancellationToken: TestContext.Current.CancellationToken);
        var stage1 = PerformanceRunner.Run(vehicle, maps[1].Tune, cancellationToken: TestContext.Current.CancellationToken);
        var (a, b) = (stock.Evaluate(false), stage1.Evaluate(false));

        Assert.Empty(stock.DtcCodes);
        Assert.Empty(stage1.DtcCodes);
        Assert.InRange(a["0-100"]!.Value, 5.4, 10.8);
        Assert.InRange(a["80-120"]!.Value, 3.0, 7.5);
        Assert.NotNull(a["100-200"]);
        Assert.InRange(a.QuarterMileSeconds!.Value, 13.5, 18);
        Assert.True(b["0-100"] <= a["0-100"] + 0.02, $"0–100: {a["0-100"]:0.00} s Serie, {b["0-100"]:0.00} s Stage 1");
        Assert.True(b["80-120"] < a["80-120"], $"80–120: {a["80-120"]:0.00} s Serie, {b["80-120"]:0.00} s Stage 1");
        Assert.True(b["100-200"] < a["100-200"] * 0.95, $"100–200: {a["100-200"]:0.0} s Serie, {b["100-200"]:0.0} s Stage 1");
    }

    [Fact]
    public void Startaufstellung_stellt_das_Fahrzeug_sofort_hin()
    {
        var engine = new EngineModel(new SimulatorOptions { InitialScenario = EngineScenario.Idle }, new EngineModelTests.FrozenTime()) { TargetSpeedKmh = 80 };
        engine.Scenario = EngineScenario.Drive;
        engine.Advance(TimeSpan.FromSeconds(15));
        Assert.True(engine.Motion().SpeedKmh > 40);
        engine.PlaceAtStandstill();
        Assert.Equal(0, engine.Motion().SpeedKmh);
        engine.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(0, engine.Motion().SpeedKmh);
        Assert.Equal(EngineScenario.Idle, engine.Scenario);
    }
}
