using TrackCore.Core.Vehicles;

namespace TrackCore.Tests;

/// <summary>Auswahl Marke → Baujahr → Baureihe → Modell/Motor: Jede Stufe zeigt nur, was es damals gab.</summary>
public sealed class VehicleSelectionTests
{
    [Fact]
    public void Baujahre_sind_genau_die_Jahre_in_denen_die_Marke_gebaut_wurde()
    {
        var years = VehicleSelection.YearsOf("BMW");
        Assert.Equal(years.Order(), years);
        Assert.Equal(years.Distinct(), years);
        Assert.All(Enumerable.Range(1998, 23), y => Assert.Contains(y, years));
        Assert.All(VehicleGenerations.Brands, b => Assert.All(VehicleSelection.YearsOf(b), y => Assert.NotEmpty(VehicleSelection.SeriesOf(b, y))));
    }

    [Theory]
    [InlineData(2012, "F30,F10,F06,E92,F20,F12,F13", "E46,E39,E60,E90,G20,F32")]
    [InlineData(2004, "E46,E60,E39,E63,E87,X5 E53,X3 E83", "E90,F30,F10,E36,F06")]
    [InlineData(1998, "E36,E46,E39", "E60,E90,X5 E53")]
    [InlineData(2020, "G20,F34,F32,G30", "F30,F31,E90,F20")]
    public void Baujahr_blendet_alles_aus_was_damals_nicht_gebaut_wurde(int year, string shown, string hidden)
    {
        var codes = VehicleSelection.SeriesOf("BMW", year).SelectMany(s => s.Generations).Select(g => g.ShortName).ToList();
        Assert.All(shown.Split(','), c => Assert.Contains(c, codes));
        Assert.All(hidden.Split(','), c => Assert.DoesNotContain(c, codes));
    }

    [Fact]
    public void Baureihen_sind_saubere_Gruppen()
    {
        static string[] Names(string brand) => [.. VehicleSelection.YearsOf(brand).SelectMany(y => VehicleSelection.SeriesOf(brand, y)).Select(s => s.Name).Distinct().Order(StringComparer.Ordinal)];
        Assert.Equal(["1er", "3er", "4er", "5er", "6er", "X-Modelle"], Names("BMW"));
        Assert.Equal(["Bora", "CC", "Corrado", "Golf", "Passat", "Polo", "Scirocco"], Names("VW"));
        Assert.Equal(["A3 / S3", "A4", "A5", "A6"], Names("Audi"));

        // Reihenfolge wie im Prospekt, mit den Codes des Jahres.
        Assert.Equal(["1er", "3er", "5er", "6er", "X-Modelle"], VehicleSelection.SeriesOf("BMW", 2012).Select(s => s.Name));
        var three = VehicleSelection.SeriesOf("BMW", 2012).Single(s => s.Name == "3er");
        Assert.Equal("E91 · E92 · E93 · F30 · F31", three.Codes);
        Assert.Equal("Golf 5 · Golf 6", VehicleSelection.SeriesOf("VW", 2008).Single(s => s.Name == "Golf").Codes);
    }

    [Fact]
    public void Modelle_zeigen_alle_Motoren_der_Baureihe_im_Baujahr()
    {
        foreach (var brand in VehicleGenerations.Brands)
        {
            foreach (var year in VehicleSelection.YearsOf(brand))
            {
                var models = VehicleSelection.SeriesOf(brand, year).SelectMany(s => VehicleSelection.ModelsOf(brand, year, s.Name)).ToList();
                Assert.Equal(
                    VehicleCatalog.All.Where(v => v.Generation.Brand == brand && v.YearFrom <= year && year <= v.YearTo).Select(v => v.Id).Order(StringComparer.Ordinal),
                    models.Select(v => v.Id).Order(StringComparer.Ordinal));
            }
        }

        // Der 5er von 2004: E60 mit den Motoren vor dem Facelift, kein N47 und kein F10.
        var five = VehicleSelection.ModelsOf("BMW", 2004, "5er");
        Assert.Contains(five, m => m.ShortName == "E60 530d" && m.Engine.PowerPs == 218);
        Assert.DoesNotContain(five, m => m.Engine.Code.StartsWith("N47", StringComparison.Ordinal) || m.GenerationId == "f10");
        Assert.Contains("M57D30TÜ · 3,0 l · 218 PS / 500 Nm", five.Select(m => m.Engine.Summary));
    }

    [Theory]
    [InlineData("e90-320d", 2006, "e90-320d-163-ps")] // gleiches Modell mit dem Motor des Jahres
    [InlineData("f30-320d", 2017, "f30-320d-190-ps")]
    [InlineData("e90-320d", 2009, "e90-320d")]        // noch gebaut: bleibt
    [InlineData("e46-330d", 2010, "e90-330d")]        // Nachfolger mit gleichem Namen
    public void Beim_Jahreswechsel_bleibt_das_Modell_so_aehnlich_wie_moeglich(string id, int year, string expected)
    {
        var before = VehicleCatalog.Get(id);
        var models = VehicleSelection.ModelsOf("BMW", year, before.Generation.Series);
        Assert.Equal(expected, VehicleSelection.Closest(models, before)?.Id);
    }

    [Fact]
    public void Alle_genannten_BMW_Baureihen_sind_im_Katalog()
    {
        string[] wanted =
        [
            "e81", "e82", "e87", "e88", "f20", "f21", "e36", "e46", "e90", "e91", "e92", "e93", "f30", "f31", "f34", "g20", "g21",
            "f32", "f33", "f36", "g22", "e39", "e60", "e61", "f10", "f11", "g30", "e63", "e64", "f06", "f12", "f13", "e83", "f25", "e53", "e70", "f15",
        ];
        Assert.Equal(wanted.Order(), VehicleGenerations.OfBrand("BMW").Select(g => g.Id).Order());
        Assert.All(wanted, id => Assert.Contains(VehicleCatalog.All, v => v.GenerationId == id));
    }
}
