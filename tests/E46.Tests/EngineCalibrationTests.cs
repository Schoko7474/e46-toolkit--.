using System.Collections.Concurrent;
using E46.Core.Vehicles;
using E46.Tuning;

namespace E46.Tests;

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
}
