using System.Collections.Concurrent;
using TrackCore.Core.Vehicles;
using TrackCore.Tuning;

namespace TrackCore.Tests;

/// <summary>
/// Rechnet alle Fahrzeuge auf allen Kernen. Läuft allein nach den übrigen Tests, weil diese Last sonst die
/// Tests mit echten Protokollzeiten (Keepalive, Timeouts) verdrängt.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FullLoadCollection
{
    public const string Name = "Volle Rechenlast";
}

[Collection(FullLoadCollection.Name)]
public sealed class EngineCalibrationTests
{
    [Fact]
    public void Jeder_Motor_erreicht_seine_Serienleistung_ohne_Fehler()
    {
        var problems = new ConcurrentBag<string>();
        Parallel.ForEach(VehicleCatalog.All, vehicle =>
        {
            var run = DynoRunner.Run(vehicle.StockTune, vehicle: vehicle);
            // Der E46 M3 dreht höher, als der Rollenprüfstand misst.
            var tolerance = vehicle.StockTune.RevLimitRpm > 7500 ? 0.08 : 0.05;
            if (Math.Abs((run.PeakPower.PowerPs / vehicle.Engine.PowerPs) - 1) > tolerance || Math.Abs((run.PeakTorque.TorqueNm / vehicle.Engine.TorqueNm) - 1) > 0.05)
            {
                problems.Add($"{vehicle.Id}: {run.PeakPower.PowerPs:0} PS / {run.PeakTorque.TorqueNm:0} Nm statt {vehicle.Engine.PowerPs} / {vehicle.Engine.TorqueNm}");
            }

            if (run.HasDamage || run.Events.Count > 0)
            {
                problems.Add($"{vehicle.Id}: {run.Summary}");
            }
        });
        Assert.Empty(problems);
    }

    [Fact]
    public void Errechnete_Test_Maps_halten_was_ihre_Beschreibung_verspricht()
    {
        // Baugleiche Motoren rechnen gleich – einmal je Motor und Antrieb genügt.
        var vehicles = VehicleCatalog.All.Where(v => v.TuningUnlocked && !v.IsReference)
            .GroupBy(v => (v.Engine with { Code = "", Description = "", EcuName = "" }, v.EngineBaseId, v.Drivetrain.Automatic))
            .Select(g => g.First())
            .ToList();
        var problems = new ConcurrentBag<string>();
        Parallel.ForEach(vehicles, vehicle =>
        {
            var maps = TestMaps.For(vehicle);
            var expected = vehicle.Engine.Turbocharged
                ? new[] { TestMapVerdict.Passed, TestMapVerdict.Passed, TestMapVerdict.PassedWithWarnings, TestMapVerdict.Blocked }
                : [TestMapVerdict.Passed, TestMapVerdict.Passed];
            if (!maps.Select(m => m.Verdict).SequenceEqual(expected))
            {
                problems.Add($"{vehicle.Id}: {maps.Count} Test-Maps");
            }

            foreach (var map in maps)
            {
                var file = SimBin.Analyze(map.BuildBin(), vehicle.SimSoftwareIdent);
                var run = DynoRunner.Run(file.Tune!, vehicle: vehicle);
                var verdict = run.HasDamage ? TestMapVerdict.Blocked : run.Events.Count > 0 ? TestMapVerdict.PassedWithWarnings : TestMapVerdict.Passed;
                if (file.HasErrors || verdict != map.Verdict || (verdict != TestMapVerdict.Blocked && run.LimpMode))
                {
                    problems.Add($"{vehicle.Id} {map.Id}: {verdict} statt {map.Verdict} ({string.Join(", ", run.Events.Select(e => e.Detail))})");
                }
            }

            // Stage 1 bringt bei Turbomotoren spürbar mehr, der Sauger bleibt praktisch bei Serie.
            var gain = DynoRunner.Run(maps[1].Tune, vehicle: vehicle).PeakTorque.TorqueNm / vehicle.Engine.TorqueNm;
            if (vehicle.Engine.Turbocharged ? gain is < 1.08 or > 1.18 : gain is < 0.98 or > 1.04)
            {
                problems.Add($"{vehicle.Id}: Stage 1 mit Faktor {gain:0.00}");
            }
        });
        Assert.Empty(problems);
    }

    [Fact]
    public void Gesperrte_Fahrzeuge_haben_keine_Test_Maps() =>
        Assert.All(VehicleCatalog.All.Where(v => !v.TuningUnlocked), v => Assert.Empty(TestMaps.For(v)));
}
