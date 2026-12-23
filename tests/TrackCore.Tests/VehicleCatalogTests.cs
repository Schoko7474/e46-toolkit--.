using TrackCore.Core.Coding;
using TrackCore.Core.Faults;
using TrackCore.Core.Profiles;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics;
using TrackCore.Simulator;
using TrackCore.Tuning;

namespace TrackCore.Tests;

/// <summary>Katalogdaten, Rechte und Simulatordaten aller Fahrzeuge.</summary>
public sealed class VehicleCatalogTests
{
    [Theory]
    [InlineData("BMW", "e81", "e82", "e87", "e88", "f20", "f21", "e36", "e46", "e90", "e91", "e92", "e93", "f30", "f31", "f34", "g20", "g21", "f32", "f33", "f36", "g22", "e39", "e60", "e61", "f10", "f11", "g30", "e63", "e64", "f06", "f12", "f13", "e83", "f25", "e53", "e70", "f15")]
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
    public void Tuning_ist_fuer_alle_BMW_E_und_F_Baureihen_und_die_Referenzfahrzeuge_offen()
    {
        foreach (var vehicle in VehicleCatalog.All)
        {
            var open = (vehicle.Generation.IsBmw && vehicle.GenerationId[0] is ('e' or 'f')) || VehicleCatalog.Reference.Contains(vehicle);
            Assert.Equal(open, vehicle.TuningUnlocked);
            Assert.All(vehicle.Years, y => Assert.Equal(open, vehicle.WithYear(y).TuningUnlocked));
        }

        Assert.All(["g20", "g22", "g30", "scirocco3", "a6c6"], id => Assert.All(VehicleCatalog.All.Where(v => v.GenerationId == id), v => Assert.False(v.TuningUnlocked)));
        Assert.Equal(9, VehicleCatalog.Reference.Count);
        Assert.Equal("Für dieses Fahrzeugprofil sind nur Diagnose, Codierung & Service hinterlegt", VehicleSpec.TuningLockedNote);
    }

    [Fact]
    public void Jedes_abgeleitete_Fahrzeug_hat_eine_eigene_Software_Kennung()
    {
        var derived = VehicleCatalog.All.Except(VehicleCatalog.Reference).ToList();
        Assert.Equal(derived.Count, derived.Select(v => v.SimSoftwareIdent).Distinct().Count());
        Assert.All(derived, v =>
        {
            Assert.Matches("^1037S[0-9A-Z]{5}$", v.SimSoftwareIdent);
            Assert.DoesNotContain(VehicleCatalog.Reference, r => r.SimSoftwareIdent == v.SimSoftwareIdent);
            Assert.Equal(v, SimBin.VehicleFor(v.SimSoftwareIdent));
        });

        // Die Kennung hängt nur an der Fahrzeug-Id: Gespeicherte Dateien passen auch nach einem Update noch.
        Assert.Equal(VehicleCatalog.Get("e60-530d").SimSoftwareIdent, SimulatedVehicle.IdentFor(VehicleCatalog.Get("e60-530d"))["DDE"]["Bosch-Software-Nr."]);
    }

    [Theory]
    [InlineData("e46-320d-136-ps", "EDC15")]
    [InlineData("e46-320cd", "EDC16")]
    [InlineData("e60-530d-235-ps", "EDC16")]
    [InlineData("e90-320d", "EDC17")]
    [InlineData("f10-520d", "EDC17")]
    [InlineData("f30-335i", "MEVD17")]
    [InlineData("e90-320i", "ME9")]
    [InlineData("e90-335i", "MSD80")]
    [InlineData("e82-135i", "MSD80")]
    public void Motorsteuergeraet_gehoert_zur_passenden_Familie(string id, string family) =>
        Assert.Equal(family, VehicleCatalog.Get(id).Engine.EcuFamily);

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
}
