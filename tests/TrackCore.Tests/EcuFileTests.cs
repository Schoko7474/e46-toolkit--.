using System.Buffers.Binary;
using TrackCore.Core.Vehicles;
using TrackCore.Tuning;
using TrackCore.Tuning.EcuFiles;

namespace TrackCore.Tests;

/// <summary>Kennfeld-Werkstatt: echte .bin-Dateien prüfen, vergleichen und Prüfsummen korrigieren (hier mit nachgebauten Dateien).</summary>
public sealed class EcuFileTests
{
    private static readonly VehicleSpec Car = VehicleCatalog.Get("e46-320cd");

    private const string Csv = """
        # Eigene Adressliste
        name;art;adresse;zeilen;spalten;typ;faktor;offset;einheit
        Ladedruck-Soll;ladedruck;0x4103C;12;16;u16be;1;0;hPa
        Raildruck-Soll;raildruck;0x42038;10;16;u16be;0,1;0;bar
        Mengenbegrenzer;begrenzer;0x4301E;1;14;u16be;0,01;0;mg/Hub
        """;

    [Fact]
    public void Kennung_nennt_Nummern_und_Steuergeraetefamilie()
    {
        var info = EcuFileInspector.Inspect(SyntheticEcuFile.Build());
        Assert.Equal(0x80000, info.Size);
        Assert.Equal(["0281011414"], info.HardwareNumbers);
        Assert.Equal(["1037372345"], info.SoftwareNumbers);
        Assert.Equal("EDC16", info.Family);
        Assert.False(info.LooksEncrypted);
        Assert.Equal(64, info.Sha256.Length);
    }

    [Fact]
    public void Verschluesselte_leere_und_Simulator_Dateien_werden_erkannt()
    {
        var random = new byte[0x40000];
        new Random(1).NextBytes(random);
        Assert.True(EcuFileInspector.Inspect(random).LooksEncrypted);
        Assert.True(EcuFileInspector.Inspect(Enumerable.Repeat((byte)0xFF, 0x40000).ToArray()).IsMostlyEmpty);
        Assert.True(EcuFileInspector.Inspect(SimBin.Build(TunePresets.Stock)).IsSimulatorFile);
    }

    [Fact]
    public void Vergleich_fasst_Aenderungen_zusammen_und_zaehlt_die_Bytes()
    {
        byte[] a = new byte[1000], b = new byte[1000];
        b[100] = b[101] = b[104] = 1; // Lücke kleiner als 8 Byte: ein Bereich
        b[500] = 1;
        b[999] = 1;
        Assert.Equal([new DiffRegion(100, 5, 3), new DiffRegion(500, 1, 1), new DiffRegion(999, 1, 1)], ByteDiff.Compare(a, b));
        Assert.Empty(ByteDiff.Compare(a, a));
        Assert.Throws<ArgumentException>(() => ByteDiff.Compare(a, new byte[999]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Geaenderte_Kennfelder_werden_ohne_Definition_als_solche_erkannt(bool bigEndian)
    {
        var original = SyntheticEcuFile.Build(bigEndian);
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.BoostData, 16 * 12, 1.05, bigEndian);
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.LimiterData, 14, 1.10, bigEndian);
        SyntheticEcuFile.Write16(own, 0x20000, 0x1234); // mitten im Programmcode

        var report = EcuWorkshop.Compare(original, own, null, Car);
        Assert.Equal(3, report.Areas.Count);
        var code = report.Areas[0];
        Assert.Equal((0x20000, AreaKind.Unknown), (code.Start, code.Kind));
        var boost = report.Areas[1];
        Assert.Equal(AreaKind.GuessedMap, boost.Kind);
        Assert.Equal(SyntheticEcuFile.BoostData, boost.Start);
        Assert.Contains("16 × 12", boost.Title, StringComparison.Ordinal);
        Assert.InRange(boost.MinPercent!.Value, 4.8, 5.1);
        Assert.InRange(boost.MaxPercent!.Value, 4.9, 5.2);
        var limiter = report.Areas[2];
        Assert.Contains("14 Punkte", limiter.Title, StringComparison.Ordinal);
        Assert.InRange(limiter.MaxPercent!.Value, 9.9, 10.1);
    }

    [Fact]
    public void Ohne_Definition_behauptet_der_Motorschutz_nichts()
    {
        var original = SyntheticEcuFile.Build();
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.BoostData, 16 * 12, 1.6);
        var report = EcuWorkshop.Compare(original, own, null, Car);
        Assert.Equal(["Ladedruck", "Raildruck", "Begrenzer", "Abgastemperatur (Modell)"], report.Guard.Select(g => g.Subject));
        Assert.All(report.Guard, g => Assert.Equal(GuardStatus.NotCheckable, g.Status));
    }

    [Theory]
    [InlineData(1.05, 1.02, 1.10, GuardStatus.Ok, GuardStatus.Ok, GuardStatus.Ok)]
    [InlineData(1.30, 1.00, 1.00, GuardStatus.Exceeded, GuardStatus.Ok, GuardStatus.Ok)]
    [InlineData(1.00, 1.12, 1.00, GuardStatus.Ok, GuardStatus.Exceeded, GuardStatus.Ok)]
    [InlineData(1.00, 1.00, 1.40, GuardStatus.Ok, GuardStatus.Ok, GuardStatus.Exceeded)]
    public void Motorschutz_misst_an_den_Serienwerten_des_Originals(double boost, double rail, double limiter, GuardStatus b, GuardStatus r, GuardStatus l)
    {
        var original = SyntheticEcuFile.Build();
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.BoostData, 16 * 12, boost);
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.RailData, 16 * 10, rail);
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.LimiterData, 14, limiter);
        var definitions = MapDefinitionReader.Read(Csv, "adressen.csv");
        Assert.Equal(3, definitions.Maps.Count);

        var report = EcuWorkshop.Compare(original, own, definitions, Car);
        Assert.Equal([b, r, l], report.Guard.Take(3).Select(g => g.Status));
        if (boost > 1.2)
        {
            Assert.Contains("2,40 → 3,12 bar", report.Guard[0].Text, StringComparison.Ordinal);
            Assert.Equal("Ladedruck-Soll", report.Areas[0].Title);
            Assert.Equal(AreaKind.DefinedMap, report.Areas[0].Kind);
        }
    }

    [Fact]
    public void Ausgehebelter_Begrenzer_faellt_auf()
    {
        var original = SyntheticEcuFile.Build();
        var own = (byte[])original.Clone();
        own.AsSpan(SyntheticEcuFile.LimiterData, 28).Fill(0xFF);
        var row = EcuWorkshop.Compare(original, own, MapDefinitionReader.Read(Csv, "a.csv"), Car).Guard.Single(g => g.Subject == "Begrenzer");
        Assert.Equal(GuardStatus.Exceeded, row.Status);
        Assert.Contains("aufgehoben", row.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, 0u)]
    [InlineData(false, 0u)]
    [InlineData(false, 0x80000000u)] // Adressen mit Basis, wie sie im Steuergerät stehen
    [InlineData(true, 0x00400000u)]
    public void Pruefsummen_werden_am_Original_nachgewiesen_und_in_der_eigenen_Datei_korrigiert(bool bigEndian, uint baseAddress)
    {
        var original = SyntheticEcuFile.Build(bigEndian, baseAddress: baseAddress);
        var blocks = ChecksumDetector.Detect(original);
        Assert.Equal([(0, 0x40000), (0x40000, 0x50000)], blocks.Select(b => (b.Start, b.End)));
        Assert.All(blocks, b => Assert.True(b.HasComplement && b.IsValid(original)));

        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.BoostData, 16 * 12, 1.05, bigEndian);
        Assert.Equal([true, false], blocks.Select(b => b.IsValid(own)));

        var before = (byte[])own.Clone();
        var result = ChecksumCorrector.Correct(original, own);
        Assert.True(result.Success, result.Message);
        Assert.Equal(before, own); // die geladene Datei bleibt unangetastet
        Assert.All(blocks, b => Assert.True(b.IsValid(result.Data!)));
        Assert.Empty(result.Uncovered);

        // Geändert wurden nur Summe und Kehrwert des betroffenen Eintrags.
        Assert.All(ByteDiff.Compare(own, result.Data!), r => Assert.InRange(r.Start, SyntheticEcuFile.TableAt + 24, SyntheticEcuFile.TableAt + 31));

        // Unabhängig nachgerechnet:
        uint sum = 0;
        for (var i = 0x40000; i < 0x50000; i += 2)
        {
            sum += (uint)SyntheticEcuFile.Read16(result.Data!, i, bigEndian);
        }

        var stored = result.Data.AsSpan(SyntheticEcuFile.TableAt + 24);
        Assert.Equal(sum, bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(stored) : BinaryPrimitives.ReadUInt32LittleEndian(stored));
    }

    [Fact]
    public void Crc32_am_Blockende_wird_erkannt_und_korrigiert()
    {
        var original = SyntheticEcuFile.Build(checksums: false);
        SyntheticEcuFile.Write32(original, 0x4FFFC, Crc32Ieee.Compute(original.AsSpan(0x40000, 0xFFFC)), false);
        var block = Assert.Single(ChecksumDetector.Detect(original));
        Assert.Equal((0x40000, 0x4FFFC, 0x4FFFC), (block.Start, block.End, block.ValueOffset));

        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.RailData, 160, 1.02);
        var result = ChecksumCorrector.Correct(original, own);
        Assert.True(result.Success);
        Assert.Equal(Crc32Ieee.Compute(result.Data.AsSpan(0x40000, 0xFFFC)), BinaryPrimitives.ReadUInt32LittleEndian(result.Data.AsSpan(0x4FFFC)));
    }

    [Fact]
    public void Ohne_nachweisbares_Verfahren_bleibt_die_Datei_unveraendert()
    {
        var original = SyntheticEcuFile.Build(checksums: false);
        Assert.Empty(ChecksumDetector.Detect(original));
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.BoostData, 192, 1.05);
        var result = ChecksumCorrector.Correct(original, own);
        Assert.False(result.Success);
        Assert.Null(result.Data);
        Assert.Contains("kein Prüfsummenverfahren", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Zufallsdaten_und_Tabellen_ergeben_keine_Scheintreffer()
    {
        for (var seed = 0; seed < 4; seed++)
        {
            var data = new byte[0x100000];
            var random = new Random(seed);
            random.NextBytes(data);
            // Bereich mit kleinen Zahlen und Adressen, wie er in echten Dateien vorkommt.
            for (var i = 0x20000; i < 0x60000; i += 4)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(i), (uint)random.Next(0, random.Next(2) == 0 ? 0x4000 : 0x100000));
            }

            Assert.Empty(ChecksumDetector.Detect(data));
        }
    }

    [Fact]
    public void Aenderungen_ausserhalb_der_Pruefsummenbereiche_werden_gemeldet()
    {
        var original = SyntheticEcuFile.Build();
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.BoostData, 192, 1.05);
        own[0x60000] ^= 0x55;
        var result = ChecksumCorrector.Correct(original, own);
        Assert.True(result.Success);
        Assert.Equal(0x60000, Assert.Single(result.Uncovered).Start);
    }

    [Fact]
    public void Veraenderte_Pruefsummentabelle_wird_nicht_neu_berechnet()
    {
        var original = SyntheticEcuFile.Build();
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Write32(own, SyntheticEcuFile.TableAt + 20, 0x4EFFF, true);
        var result = ChecksumCorrector.Correct(original, own);
        Assert.False(result.Success);
        Assert.Contains("Prüfsummentabelle", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Befunde_nennen_ein_falsches_Steuergeraet()
    {
        var original = SyntheticEcuFile.Build();
        static string Texts(EcuReport r) => string.Join("\n", r.Findings.Select(f => f.Text));

        // Andere Größe: nicht vergleichbar.
        var shorter = EcuWorkshop.Compare(original, original[..0x40000], null, Car);
        Assert.False(shorter.IsComparable);
        Assert.Contains(shorter.Findings, f => f.Level == BinFindingLevel.Error);

        // Andere Hardware-Nummer.
        var other = EcuWorkshop.Compare(original, SyntheticEcuFile.Build(ident: "0281012113"), null, Car);
        Assert.True(other.IsComparable);
        Assert.Contains("0281012113", Texts(other), StringComparison.Ordinal);

        // Passt nicht zum gewählten Fahrzeug.
        var wrongCar = EcuWorkshop.Compare(original, original, null, VehicleCatalog.Get("f30-335i"));
        Assert.Contains("MEVD17", Texts(wrongCar), StringComparison.Ordinal);

        // Gelesene Kennung des verbundenen Fahrzeugs.
        Assert.Contains("1037999999", Texts(EcuWorkshop.Compare(original, original, null, Car, ["DDE 0281011414 1037999999"])), StringComparison.Ordinal);
        Assert.DoesNotContain(EcuWorkshop.Compare(original, original, null, Car, ["DDE 0281011414 1037372345"]).Findings, f => f.Level != BinFindingLevel.Info);

        // Signierte Steuergeräte: Hinweis, dass Prüfsummen allein nicht reichen.
        var signed = SyntheticEcuFile.Build(family: "EDC17_CP45");
        Assert.Contains("Signatur", Texts(EcuWorkshop.Compare(signed, signed, null, VehicleCatalog.Get("f06-640d"))), StringComparison.Ordinal);
    }

    [Fact]
    public void Xdf_Definition_liefert_Kennfelder_mit_Umrechnung()
    {
        const string xdf = """
            <!-- Beispiel -->
            <XDFFORMAT version="1.60">
              <XDFHEADER>
                <BASEOFFSET offset="4096" subtract="0" />
                <DEFAULTS datasizeinbits="16" sigdigits="2" outputtype="1" signed="0" lsbfirst="0" float="0" />
              </XDFHEADER>
              <XDFTABLE uniqueid="0x1" flags="0x0">
                <title>Boost pressure setpoint</title>
                <XDFAXIS id="x"><indexcount>16</indexcount></XDFAXIS>
                <XDFAXIS id="y"><indexcount>12</indexcount></XDFAXIS>
                <XDFAXIS id="z">
                  <EMBEDDEDDATA mmedaddress="0x4003C" mmedelementsizebits="16" mmedrowcount="12" mmedcolcount="16" mmedmajorstridebits="0" mmedminorstridebits="0" />
                  <units>mbar</units>
                  <MATH equation="(X*2)/2+0"><VAR id="X" /></MATH>
                </XDFAXIS>
              </XDFTABLE>
              <XDFCONSTANT uniqueid="0x2">
                <title>Torque limiter</title>
                <EMBEDDEDDATA mmedtypeflags="0x02" mmedaddress="0x4201E" mmedelementsizebits="8" />
                <units>Nm</units>
                <MATH equation="X*2-40"><VAR id="X" /></MATH>
              </XDFCONSTANT>
            </XDFFORMAT>
            """;
        var set = MapDefinitionReader.Read(xdf, "test.xdf");
        Assert.Equal(2, set.Maps.Count);
        var boost = set.Maps[0];
        Assert.Equal((SyntheticEcuFile.BoostData, 12, 16, MapRole.Boost, true), (boost.Address, boost.Rows, boost.Columns, boost.Role, boost.BigEndian));
        Assert.Equal(2400, boost.Read(SyntheticEcuFile.Build())!.Max(), 0);
        Assert.Equal((MapRole.Limiter, CellType.U8, 1), (set.Maps[1].Role, set.Maps[1].Type, set.Maps[1].Cells));
        Assert.Equal(160, set.Maps[1].Convert!(100), 6);
    }

    [Theory]
    [InlineData("X", 5, 5)]
    [InlineData("0.01*X-40", 1000, -30)]
    [InlineData("(X + 2) * (3 - 1) / 4", 6, 4)]
    [InlineData("-x*2", 3, -6)]
    [InlineData("1.5e-2*X", 100, 1.5)]
    public void Umrechnungsformeln(string text, double x, double expected) =>
        Assert.Equal(expected, Equation.Parse(text)!(x), 9);

    [Theory]
    [InlineData("")]
    [InlineData("X*Y")]
    [InlineData("sin(X)")]
    [InlineData("(X")]
    [InlineData("X 2")]
    public void Unlesbare_Formeln_werden_abgelehnt_statt_geraten(string text) => Assert.Null(Equation.Parse(text));

    [Fact]
    public void Tief_verschachtelte_Formeln_beenden_die_App_nicht()
    {
        Assert.Null(Equation.Parse(new string('(', 100_000) + "X" + new string(')', 100_000)));
        Assert.Null(Equation.Parse(new string('-', 100_000) + "X"));
        Assert.Equal(7, Equation.Parse(new string('(', 200) + "X" + new string(')', 200))!(7));
    }

    [Fact]
    public void Fehlerhafte_Definitionen_geben_eine_lesbare_Meldung()
    {
        Assert.Throws<FormatException>(() => MapDefinitionReader.Read("irgendwas", "x.csv"));
        Assert.Throws<FormatException>(() => MapDefinitionReader.Read("<XDFFORMAT><nichtzu>", "x.xdf"));
        Assert.Throws<FormatException>(() => MapDefinitionReader.Read("<!DOCTYPE a [<!ENTITY b \"c\">]><XDFFORMAT>&b;</XDFFORMAT>", "x.xdf"));

        // Kennfelder hinter dem Dateiende werden gemeldet und nicht gelesen.
        var set = MapDefinitionReader.Read(Csv.Replace("0x4103C", "0x9103C", StringComparison.Ordinal), "x.csv");
        var file = SyntheticEcuFile.Build();
        var report = EcuWorkshop.Compare(file, file, set, Car);
        Assert.Contains(report.Findings, f => f.Level == BinFindingLevel.Warning && f.Text.Contains("außerhalb", StringComparison.Ordinal));
        Assert.Equal(GuardStatus.NotCheckable, report.Guard[0].Status);
    }

    [Fact]
    public void Saugmotor_ohne_Hochdruck_bekommt_nur_passende_Pruefpunkte()
    {
        var file = SyntheticEcuFile.Build(family: "MS43");
        Assert.Equal(["Begrenzer"], EcuWorkshop.Compare(file, file, null, VehicleCatalog.Get("e46-330i")).Guard.Select(g => g.Subject));
    }
}
