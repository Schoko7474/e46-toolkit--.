using System.Collections.Concurrent;
using E46.Core.Coding;
using E46.Core.Faults;
using E46.Core.Profiles;
using E46.Core.Vehicles;
using E46.Diagnostics;
using E46.Simulator;
using E46.Tuning;

namespace E46.Tests;

/// <summary>Fahrzeugauswahl Marke → Baureihe → Modell → Baujahr, Rechte und Simulatordaten aller Fahrzeuge.</summary>
public sealed class VehicleCatalogTests
{
    [Theory]
    [InlineData("BMW", "e36", "e46", "e90", "e91", "e92", "f30", "f31", "g20", "g21", "f32", "f33", "f36", "g22", "e39", "e60", "e61", "f10", "f11", "f06", "g30")]
    [InlineData("VW", "golf4", "bora", "golf5", "golf6", "golf7", "scirocco3", "cc", "corrado", "passatb6", "passatb7", "passatb8", "polo6r", "polo6c")]
    [InlineData("Audi", "a38l", "a38p", "a38v", "a4b6", "a4b7", "a4b8", "a4b9", "a58t", "a5f5", "a6c6", "a6c7")]
    [InlineData("Seat", "leon1m", "leon1p", "leon5f")]
    [InlineData("Škoda", "octavia1z", "octavia5e")]
    public void Marken_haben_die_gewuenschten_Baureihen_mit_Modellen_und_Baujahren(string brand, params string[] generations)
    {
        Assert.Equal(generations.Order(), VehicleGenerations.OfBrand(brand).Select(g => g.Id).Order());
        foreach (var generation in VehicleGenerations.OfBrand(brand))
        {
            var models = VehicleCatalog.All.Where(v => v.GenerationId == generation.Id).ToList();
            Assert.NotEmpty(models);
            Assert.All(models, m =>
            {
                Assert.InRange(m.YearFrom, generation.YearFrom, generation.YearTo);
                Assert.InRange(m.YearTo, m.YearFrom, generation.YearTo);
                Assert.InRange(m.Year, m.YearFrom, m.YearTo);
                Assert.Equal(m.YearTo - m.YearFrom + 1, m.Years.Count);
                Assert.Equal(m.YearFrom, m.WithYear(1900).Year);
                Assert.Contains($"({m.YearTo})", m.WithYear(m.YearTo).Name, StringComparison.Ordinal);
            });

            // Jedes Baujahr der Baureihe ist wählbar.
            Assert.Equal(Enumerable.Range(generation.YearFrom, generation.YearTo - generation.YearFrom + 1), models.SelectMany(m => m.Years).Distinct().Order());
        }
    }

    [Fact]
    public void Baujahre_des_E46_reichen_von_1998_bis_2006()
    {
        var e46 = VehicleGenerations.Get("e46");
        Assert.Equal((1998, 2006), (e46.YearFrom, e46.YearTo));
    }

    [Fact]
    public void Tuning_ist_nur_fuer_die_freigegebenen_Fahrzeuge_offen()
    {
        string[] unlocked = ["e46-320cd", "e46-330d", "e90-335i", "e91-318d", "e92-335i", "f06-640d", "golf4-19tdi-arl", "golf5-20tdi-bkd", "golf6-gti-cczb"];
        Assert.Equal(unlocked, VehicleCatalog.All.Where(v => v.TuningUnlocked).Select(v => v.Id).Order(StringComparer.Ordinal));

        // Vom 320cd ist genau das Baujahr 2004 freigegeben.
        var cd = VehicleCatalog.Get("e46-320cd");
        Assert.All(cd.Years, y => Assert.Equal(y == 2004, cd.WithYear(y).TuningUnlocked));
        Assert.Equal("Für dieses Fahrzeugprofil sind nur Diagnose, Codierung & Service hinterlegt", VehicleSpec.TuningLockedNote);
    }

    [Fact]
    public void Alle_Fahrzeuge_haben_Profil_Reparaturhilfe_Codierung_und_gesunde_Injektoren()
    {
        foreach (var vehicle in VehicleCatalog.All)
        {
            var profile = ProfileLoader.Load(vehicle);
            Assert.NotEmpty(DtcKnowledgeBase.LoadFor(vehicle, profile.Measurements.Select(m => m.Id).ToHashSet()).Entries);
            Assert.True(CodingCatalog.For(vehicle).Count() >= 10, vehicle.Id);
            Assert.All(CodingCatalog.For(vehicle), p => Assert.Contains(profile.Ecus, e => e.Id == p.EcuId));
            Assert.True(VinDecoder.IsPlausible(vehicle.SimulatorVin), $"{vehicle.Id}: {vehicle.SimulatorVin}");
            var vin = VinDecoder.Decode(vehicle.SimulatorVin)!;
            Assert.Equal(vehicle.Generation.Brand, vin.Brand);
            Assert.True(!vehicle.IsVag || vin.Generations.Contains(vehicle.Generation), $"{vehicle.Id}: {vehicle.SimulatorVin}");
        }
    }

    [Theory]
    [InlineData("golf6-gti-cczb", true, true, true)]
    [InlineData("golf4-19tdi-arl", false, false, false)]
    [InlineData("e46-320cd", false, false, false)]
    [InlineData("f06-640d", false, false, true)]
    public void Codierfunktionen_richten_sich_nach_der_Baureihe(string id, bool needleSweep, bool tearWipe, bool startStop)
    {
        var ids = CodingCatalog.For(VehicleCatalog.Get(id)).Select(p => p.Id).ToHashSet();
        Assert.Equal(needleSweep, ids.Contains(CodingCatalog.Ids.NeedleSweep));
        Assert.Equal(tearWipe, ids.Contains(CodingCatalog.Ids.TearWipe));
        Assert.Equal(tearWipe, ids.Contains(CodingCatalog.Ids.RainClosing));
        Assert.Equal(startStop, ids.Contains(CodingCatalog.Ids.StartStopMemory));
        Assert.Contains(CodingCatalog.Ids.ComfortIndicator, ids);
    }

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
