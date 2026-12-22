using System.Text;
using E46.Core.Vehicles;
using E46.Tuning.EcuFiles;

namespace E46.Tests;

/// <summary>
/// EDC16C1-Vorlage und Flash-Export an nachgebauten Datenständen. Echte Datenstände liegen dem Projekt nicht vor;
/// die Tests belegen das Suchverfahren, nicht die Trefferquote an einer bestimmten Software.
/// </summary>
public sealed class MapSearchTests
{
    private const int BoostAt = 0x51000;
    private const int RailAt = 0x52000;
    private const int WishAt = 0x53000;
    private const int CurveAt = 0x54000;
    private const int AltitudeAt = 0x55000;

    private static readonly VehicleSpec Car = VehicleCatalog.Get("e46-320cd");
    private static readonly double[] Rpm = [.. Enumerable.Range(0, 16).Select(i => 750.0 + (i * 290))];
    private static readonly double[] Quantity = [.. Enumerable.Range(0, 12).Select(i => 300.0 + (i * 480))];

    [Fact]
    public void Vorlage_findet_alle_Kennfelder_am_Aufbau_und_nennt_sie_vermutet()
    {
        var file = Build();
        var found = MapSearch.Resolve(EcuTemplates.Edc16C1(), file);
        Assert.Empty(found.Patterns);
        Assert.Empty(found.Misses);
        Assert.Equal(
            [
                (MapRole.Boost, BoostAt + 4 + (2 * 28)),
                (MapRole.Rail, RailAt + 4 + (2 * 28)),
                (MapRole.DriverWish, WishAt + 4 + (2 * 26)),
                (MapRole.Limiter, CurveAt + 2 + (2 * 14)),
                (MapRole.Limiter, AltitudeAt + 4 + (2 * 19)),
            ],
            found.Maps.Select(m => (m.Role, m.Address)));
        Assert.All(found.Maps, m => Assert.True(m.Suspected));
    }

    [Fact]
    public void Aehnliche_Tabellen_sind_keine_Treffer()
    {
        // Gleicher Bau, aber falsche Größe, fallend mit der Last, fallende Achse oder reines Rauschen.
        var data = Noise();
        Map(data, 0x51000, Rpm, Quantity, (x, y) => 400 + (20 * x) + (15 * y));
        Map(data, 0x52000, Rpm, Quantity, (x, y) => 2300 - (100 * y));
        Map(data, 0x53000, [.. Rpm.Reverse()], Quantity, (x, y) => 1000 + (110 * y));
        var random = new Random(5);
        Map(data, 0x54000, Rpm, Quantity, (_, _) => 1000 + random.Next(1300));
        var found = MapSearch.Resolve(EcuTemplates.Edc16C1(), data);
        Assert.Empty(found.Maps);
        Assert.Equal(5, found.Misses.Count);
    }

    [Fact]
    public void Zufallsdaten_ergeben_keine_Scheintreffer()
    {
        for (var seed = 0; seed < 4; seed++)
        {
            var data = new byte[0x100000];
            new Random(seed).NextBytes(data);
            Assert.Empty(MapSearch.Resolve(EcuTemplates.Edc16C1(), data).Maps);
        }
    }

    [Theory]
    [InlineData(1.05, GuardStatus.Ok)]
    [InlineData(1.35, GuardStatus.Exceeded)]
    public void Motorschutz_ist_mit_der_Vorlage_sofort_nutzbar(double boost, GuardStatus expected)
    {
        var original = Build();
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, BoostAt + 4 + (2 * 28), 192, boost);
        var report = EcuWorkshop.Compare(original, own, EcuTemplates.Edc16C1(), Car);
        Assert.Equal(["Ladedruck", "Raildruck", "Begrenzer", "Fahrerwunsch"], report.Guard.Select(g => g.Subject));
        Assert.Equal([expected, GuardStatus.Ok, GuardStatus.Ok, GuardStatus.Ok], report.Guard.Select(g => g.Status));
        Assert.All(report.Guard, g => Assert.True(g.Suspected));
        Assert.Contains("vermutet, 0x5103C", report.Guard[0].Text, StringComparison.Ordinal);
        Assert.Equal("Ladedruck-Sollwert (vermutet)", Assert.Single(report.Areas).Title);
    }

    [Fact]
    public void Mehrere_Kennfelder_einer_Art_zaehlen_alle_und_das_schlechteste_entscheidet()
    {
        var original = Build();
        Map(original, 0x58000, Rpm, Quantity, Boost);
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, 0x58000 + 4 + (2 * 28), 192, 1.4);
        var row = EcuWorkshop.Compare(original, own, EcuTemplates.Edc16C1(), Car).Guard[0];
        Assert.Equal(GuardStatus.Exceeded, row.Status);
        Assert.Contains("Ladedruck-Sollwert 2 (vermutet, 0x5803C)", row.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Nichts_gefunden_ist_kein_in_Ordnung()
    {
        var file = Noise();
        var report = EcuWorkshop.Compare(file, file, EcuTemplates.Edc16C1(), Car);
        Assert.Equal(4, report.Guard.Count);
        Assert.All(report.Guard, g => Assert.Equal(GuardStatus.NotCheckable, g.Status));
        Assert.Contains("nichts mit diesem Aufbau gefunden", report.Guard[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Gespeicherte_Adressliste_laedt_mit_denselben_Werten_und_bleibt_vermutet()
    {
        var file = Build();
        var found = MapSearch.Resolve(EcuTemplates.Edc16C1(), file).Maps;
        var csv = EcuTemplates.ToCsv(found, "erste Zeile\nzweite Zeile");
        var again = MapDefinitionReader.Read(csv, "liste.csv");
        Assert.Empty(again.Patterns);
        Assert.Equal(found.Select(m => (m.Name, m.Role, m.Address, m.Rows, m.Columns, m.Type, m.Unit)), again.Maps.Select(m => (m.Name, m.Role, m.Address, m.Rows, m.Columns, m.Type, m.Unit)));
        Assert.All(again.Maps.Zip(found), p => Assert.Equal(p.Second.Read(file)!, p.First.Read(file)!));
        Assert.All(again.Maps, m => Assert.True(m.Suspected));

        // Erst der Benutzer macht aus der Vermutung eine Bestätigung.
        Assert.All(MapDefinitionReader.Read(csv.Replace("vermutet", "bestaetigt", StringComparison.Ordinal), "liste.csv").Maps, m => Assert.False(m.Suspected));
    }

    [Theory]
    [InlineData("Ladedruck;ladedruck;suche;8..20;8..20;u16be;1;0;hPa")]
    [InlineData("Ladedruck;ladedruck;suche;20..8;8..20;u16be;1;0;hPa;vermutet;1700..2900;700..1500;3800..6500;1..2")]
    [InlineData("Ladedruck;ladedruck;suche;8..99;8..20;u16be;1;0;hPa;vermutet;1700..2900;700..1500;3800..6500;1..2")]
    [InlineData("Ladedruck;ladedruck;suche;8..20;8..20;u16be;1;0;hPa;vermutet;1700..2900;700..1500;3800..6500;")]
    public void Unvollstaendige_Sucheintraege_werden_abgelehnt(string line) =>
        Assert.Throws<FormatException>(() => MapDefinitionReader.Read($"{MapDefinitionReader.CsvHeader};{MapDefinitionReader.CsvExtraHeader}\n{line}", "a.csv"));

    [Fact]
    public void Vorlage_wird_nur_bei_passenden_Steuergeraeten_angeboten()
    {
        Assert.True(EcuTemplates.IsMadeFor(Car));
        Assert.True(EcuTemplates.Fits(VehicleCatalog.Get("e60-530d")));
        Assert.False(EcuTemplates.IsMadeFor(VehicleCatalog.Get("e60-530d")));
        Assert.False(EcuTemplates.Fits(VehicleCatalog.Get("f30-335i")));
        Assert.False(EcuTemplates.Fits(VehicleCatalog.Get("e46-330i")));
    }

    [Fact]
    public void Export_rechnet_die_Pruefsummen_und_beschreibt_die_Datei_im_Bericht()
    {
        var original = SyntheticEcuFile.Build();
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.BoostData, 192, 1.6);
        var before = (byte[])own.Clone();
        var report = EcuWorkshop.Compare(original, own, EcuTemplates.Edc16C1(), Car);
        var package = FlashExport.Create(report, original, own, Car, "original.bin", "Stage 1 für Übung.bin", new DateTimeOffset(2026, 12, 22, 14, 5, 0, TimeSpan.Zero), "0.8.0");
        Assert.True(package.ChecksumsDone);
        Assert.EndsWith("_SW1037372345_Stage-1-fuer-Uebung_2026-12-22_1405", package.BaseName, StringComparison.Ordinal);
        Assert.All(package.BaseName, c => Assert.True(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'));
        Assert.True(EcuWorkshop.Compare(original, package.Data, null, Car).ChecksumsOk);
        Assert.Equal(before, own);
        Assert.Contains(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(package.Data)), package.Report, StringComparison.Ordinal);
        Assert.Contains("GRENZE ÜBERSCHRITTEN (Adresse vermutet)", package.Report, StringComparison.Ordinal);
        Assert.Contains("Ladedruck über der Grenze", Assert.Single(FlashExport.Concerns(report)), StringComparison.Ordinal);
    }

    [Fact]
    public void Ohne_nachgewiesene_Pruefsummen_steht_das_im_Namen_und_im_Bericht()
    {
        var original = SyntheticEcuFile.Build(checksums: false);
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.BoostData, 192, 1.05);
        var package = FlashExport.Create(EcuWorkshop.Compare(original, own, null, Car), original, own, Car, "a.bin", "b.bin", DateTimeOffset.UnixEpoch, "0.8.0");
        Assert.False(package.ChecksumsDone);
        Assert.EndsWith(FlashExport.OpenChecksumMark, package.BaseName, StringComparison.Ordinal);
        Assert.Equal(own, package.Data);
        Assert.Contains("Prüfsummen-Korrektur einschalten", package.Report, StringComparison.Ordinal);
        Assert.Contains("NICHT PRÜFBAR", package.Report, StringComparison.Ordinal);
    }

    private static double Boost(int x, int y) => 1000 + (1250 * Math.Min(1, (x + 1) / 6.0) * y / 11);

    /// <summary>Nachgebauter Kennfeldteil: je ein Kennfeld der Vorlage, Achsen in beiden Reihenfolgen, dazu Zufallsbytes als Programm.</summary>
    private static byte[] Build()
    {
        var data = Noise();
        Map(data, BoostAt, Rpm, Quantity, Boost);
        Map(data, RailAt, Rpm, Quantity, (x, y) => 3000 + (13000 * (0.4 + (0.6 * x / 15)) * (y + 3) / 14));

        // Fahrerwunsch: Pedal zuerst, dann Drehzahl; bei hoher Drehzahl ohne Gas negativ (Schubmoment).
        double[] pedal = [.. Enumerable.Range(0, 10).Select(i => i * 10000.0 / 9)];
        Map(data, WishAt, pedal, Rpm, (x, y) => (short)Math.Round((3900.0 * x / 9) - (25 * y)));

        Word(data, CurveAt, 14);
        for (var i = 0; i < 14; i++)
        {
            Word(data, CurveAt + 2 + (2 * i), 700 + (330 * i));
            Word(data, CurveAt + 30 + (2 * i), 1500 + (2600 * Math.Sin((i + 1.0) / 15 * Math.PI)));
        }

        double[] ambient = [600, 700, 800, 900, 1013];
        double[] rpm = [.. Enumerable.Range(0, 14).Select(i => 700.0 + (330 * i))];
        Map(data, AltitudeAt, rpm, ambient, (x, y) => (1500 + (2600 * Math.Sin((x + 1.0) / 15 * Math.PI))) * (0.7 + (0.06 * y)));
        return data;
    }

    private static byte[] Noise()
    {
        var data = new byte[0x80000];
        new Random(99).NextBytes(data);
        data.AsSpan(0x50000, 0x10000).Fill(0xFF);
        Encoding.ASCII.GetBytes("0281011414  1037372345  EDC16C1").CopyTo(data, 0x50100);
        return data;
    }

    private static void Map(byte[] data, int at, double[] x, double[] y, Func<int, int, double> value)
    {
        Word(data, at, x.Length);
        Word(data, at + 2, y.Length);
        for (var i = 0; i < x.Length; i++)
        {
            Word(data, at + 4 + (2 * i), x[i]);
        }

        for (var i = 0; i < y.Length; i++)
        {
            Word(data, at + 4 + (2 * (x.Length + i)), y[i]);
            for (var k = 0; k < x.Length; k++)
            {
                Word(data, at + 4 + (2 * (x.Length + y.Length + (i * x.Length) + k)), value(k, i));
            }
        }
    }

    private static void Word(byte[] data, int at, double value)
    {
        var v = unchecked((ushort)(int)Math.Round(value));
        (data[at], data[at + 1]) = ((byte)(v >> 8), (byte)v);
    }
}
