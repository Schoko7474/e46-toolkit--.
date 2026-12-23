using System.Buffers.Binary;
using TrackCore.Core.Vehicles;
using TrackCore.Tuning;
using TrackCore.Tuning.EcuFiles;

namespace TrackCore.Tests;

/// <summary>Stufen auf dem eigenen Original, Motorschutz-Sperre und Bosch-Blocksummen – am nachgebauten Serienstand.</summary>
public sealed class StageBuilderTests
{
    private static readonly VehicleSpec Car = VehicleCatalog.Get("e46-320cd");

    [Fact]
    public void Bosch_Blocksummen_werden_nachgewiesen_und_nach_Aenderungen_neu_gerechnet()
    {
        var original = SyntheticM47File.Build();
        var blocks = ChecksumDetector.Detect(original);
        Assert.Equal(4, blocks.Count);
        Assert.All(blocks, b => Assert.Equal(ChecksumMethod.BoschBlockSum, b.Method));
        Assert.Contains(blocks, b => (b.Start, b.End) == (SyntheticM47File.DataStart, SyntheticM47File.DataEnd));
        Assert.Empty(ChecksumDetector.FindStale(original));

        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticM47File.BoostData, 256, 1.05);
        Assert.Equal(2, blocks.Count(b => !b.IsValid(own)));
        var result = ChecksumCorrector.Correct(original, own, blocks);
        Assert.True(result.Success, result.Message);
        Assert.Empty(result.Uncovered);

        // Unabhängig nachgerechnet: Summe aller 32-Bit-Wörter des Blocks + FADECAFE = CAFEAFFE.
        uint sum = 0xFADECAFE;
        for (var i = SyntheticM47File.DataStart; i < SyntheticM47File.DataEnd; i += 4)
        {
            sum += BinaryPrimitives.ReadUInt32BigEndian(result.Data.AsSpan(i));
        }

        Assert.Equal(0xCAFEAFFE, sum);

        // Neu geschrieben sind nur die letzten Wörter der beiden Bereiche.
        Assert.All(ByteDiff.Compare(own, result.Data!), r => Assert.Contains(blocks, b => r.Start >= b.ValueOffset && r.End <= b.ValueOffset + 4));
    }

    [Fact]
    public void Bearbeitetes_oder_unvollstaendiges_Original_wird_gemeldet()
    {
        var edited = SyntheticM47File.Build();
        edited[SyntheticM47File.BoostData + 1] ^= 1;
        Assert.Contains(EcuWorkshop.Compare(edited, edited, null, Car).Findings, f => f.Level == BinFindingLevel.Warning && f.Text.Contains("schon einmal bearbeitet", StringComparison.Ordinal));

        var gap = SyntheticM47File.Build();
        gap.AsSpan(0x24000, 0xA000).Fill(0xFF);
        Assert.Contains(EcuWorkshop.Compare(gap, gap, null, Car).Findings, f => f.Level == BinFindingLevel.Warning && f.Text.Contains("fehlen Teile", StringComparison.Ordinal));
    }

    [Fact]
    public void Stage_1_veraendert_nur_erkannte_Kennfelder_und_haelt_die_Grenzen_ein()
    {
        var original = SyntheticM47File.Build();
        var before = (byte[])original.Clone();
        var result = StageBuilder.Build(original, EcuTemplates.Edc16C1(), Car, StageProfiles.Stage1);
        Assert.True(result.Success, string.Join("\n", result.Problems));
        Assert.Equal(before, original);
        var own = result.Data!;

        // Kennung, Programm und die nur ähnlich aussehenden Stellen bleiben Byte für Byte gleich.
        Assert.True(original.AsSpan(0, SyntheticM47File.DataStart).SequenceEqual(own.AsSpan(0, SyntheticM47File.DataStart)));
        Assert.True(original.AsSpan(SyntheticM47File.DecoyMapData, 200).SequenceEqual(own.AsSpan(SyntheticM47File.DecoyMapData, 200)));
        Assert.True(original.AsSpan(SyntheticM47File.DecoyCurveData, 24).SequenceEqual(own.AsSpan(SyntheticM47File.DecoyCurveData, 24)));
        Assert.True(original.AsSpan(SyntheticM47File.CapData, 200).SequenceEqual(own.AsSpan(SyntheticM47File.CapData, 200)));
        Assert.True(original.AsSpan(SyntheticM47File.RailData, 512).SequenceEqual(own.AsSpan(SyntheticM47File.RailData, 512))); // Raildruck bleibt Serie

        // Ladedruck: Spitze höchstens 2710 hPa, Teillast bis zur halben Menge unverändert, nirgends abgesenkt.
        var (boostBefore, boostAfter) = (Cells(original, SyntheticM47File.BoostData, 256), Cells(own, SyntheticM47File.BoostData, 256));
        Assert.InRange(boostAfter.Max(), 2600, 2710);
        Assert.All(boostBefore.Zip(boostAfter), p => Assert.True(p.Second >= p.First));
        for (var rpm = 0; rpm < 16; rpm++)
        {
            Assert.Equal(boostBefore[(rpm * 16)..((rpm * 16) + 8)], boostAfter[(rpm * 16)..((rpm * 16) + 8)]);
        }

        // Begrenzer: Nur die beiden, die das Serienmoment bestimmen, steigen; die Abregelung bei 5020 1/min bleibt.
        for (var i = 0; i < 6; i++)
        {
            var at = SyntheticM47File.LimiterData + (i * SyntheticM47File.LimiterStep);
            var (a, b) = (Cells(original, at, 20), Cells(own, at, 20));
            Assert.Equal(i is not (1 or 3), a.SequenceEqual(b));
            Assert.Equal(0, b[^1]);
            Assert.InRange(b.Max() / a.Max(), 1, 1.2101);
        }

        // Negative Werte (Schub) bleiben stehen.
        Assert.Equal(Signed(original, SyntheticM47File.WishData), Signed(own, SyntheticM47File.WishData));
        Assert.True(Cells(own, SyntheticM47File.WishData, 135)[(5 * 9) + 8] > Cells(original, SyntheticM47File.WishData, 135)[(5 * 9) + 8]);
        Assert.Contains(result.Steps, s => s.Contains("Raildruck: bleibt Serie", StringComparison.Ordinal));

        // Der Vergleich lässt den Export zu; die exportierte Datei trägt richtige Prüfsummen und dieselbe Softwarenummer.
        var report = EcuWorkshop.Compare(original, own, EcuTemplates.Edc16C1(), Car);
        Assert.All(report.Guard, g => Assert.Equal(GuardStatus.Ok, g.Status));
        Assert.InRange(report.Guard[^1].Estimate!.EgtAfter, 760, 825);
        Assert.InRange(report.Guard[^1].Estimate!.PowerPs, 178, 192);
        Assert.InRange(report.Guard[^1].Estimate!.TorqueNm, 385, 415);
        var verdict = FlashLock.Judge(report, Car);
        Assert.False(verdict.IsLocked);
        Assert.Contains("nicht bestätigt", Assert.Single(verdict.Cautions), StringComparison.Ordinal);
        var package = FlashExport.Create(report, original, own, Car, "original.bin", "TrackCore Stage 1", DateTimeOffset.UnixEpoch, "0.9.0");
        Assert.True(package.ChecksumsDone);
        var again = EcuWorkshop.Compare(original, package.Data, EcuTemplates.Edc16C1(), Car);
        Assert.True(again.ChecksumsOk);
        Assert.Equal(again.Original.SoftwareNumbers, again.Own.SoftwareNumbers);
        Assert.Equal(original[SyntheticM47File.IdentAt..(SyntheticM47File.IdentAt + SyntheticM47File.IdentLength)], package.Data[SyntheticM47File.IdentAt..(SyntheticM47File.IdentAt + SyntheticM47File.IdentLength)]);
    }

    [Fact]
    public void Stage_2_hebt_den_Raildruck_und_verlangt_eine_Bestaetigung_zur_Kupplung()
    {
        var original = SyntheticM47File.Build();
        var result = StageBuilder.Build(original, EcuTemplates.Edc16C1(), Car, StageProfiles.Stage2);
        Assert.True(result.Success, string.Join("\n", result.Problems));
        Assert.InRange(Cells(result.Data!, SyntheticM47File.RailData, 256).Max(), 16500, 16700);
        Assert.InRange(Cells(result.Data!, SyntheticM47File.BoostData, 256).Max(), 2690, 2750);
        var report = EcuWorkshop.Compare(original, result.Data!, EcuTemplates.Edc16C1(), Car);
        var verdict = FlashLock.Judge(report, Car);
        Assert.False(verdict.IsLocked);
        Assert.True(verdict.NeedsConfirmation);
        Assert.Contains(verdict.Cautions, c => c.Contains("verstärkte Kupplung", StringComparison.Ordinal));
        Assert.InRange(report.Guard[^1].Estimate!.EgtAfter, 800, 850);
    }

    [Fact]
    public void Eine_Stufe_kommt_nie_auf_ein_schon_veraendertes_Original()
    {
        var original = SyntheticM47File.Build();
        var once = StageBuilder.Build(original, EcuTemplates.Edc16C1(), Car, StageProfiles.Stage1).Data!;
        var twice = StageBuilder.Build(once, EcuTemplates.Edc16C1(), Car, StageProfiles.Stage1);
        Assert.False(twice.Success);
        Assert.Contains(twice.Problems, p => p.Contains("nicht mehr Serie", StringComparison.Ordinal));

        // Auch von Hand angehobene Einzelwerte fallen auf, und der Export dagegen ist gesperrt.
        foreach (var file in new[] { SyntheticM47File.Build(boostPeak: 2600), SyntheticM47File.Build(railPeak: 1680), SyntheticM47File.Build(torquePeak: 440) })
        {
            Assert.False(StageBuilder.Build(file, EcuTemplates.Edc16C1(), Car, StageProfiles.Stage1).Success);
            var own = (byte[])file.Clone();
            SyntheticEcuFile.Scale(own, SyntheticM47File.BoostData, 256, 1.01);
            Assert.Contains(FlashLock.Judge(EcuWorkshop.Compare(file, own, EcuTemplates.Edc16C1(), Car), Car).Locks, l => l.Contains("nicht mehr Serie", StringComparison.Ordinal));
            Assert.False(FlashLock.Judge(EcuWorkshop.Compare(file, file, EcuTemplates.Edc16C1(), Car), Car).IsLocked); // unverändert zurückschreiben geht immer
        }
    }

    [Fact]
    public void Ohne_sicher_erkannte_Kennfelder_entsteht_keine_Datei()
    {
        var empty = StageBuilder.Build(SyntheticM47File.Build(maps: false), EcuTemplates.Edc16C1(), Car, StageProfiles.Stage1);
        Assert.Null(empty.Data);
        Assert.Contains(empty.Problems, p => p.StartsWith("Ladedruck-Sollwert nicht sicher erkannt", StringComparison.Ordinal));

        // Eine Adressliste, die auf eine falsche Stelle zeigt, wird nicht geglaubt.
        var file = SyntheticM47File.Build();
        var found = MapSearch.Resolve(EcuTemplates.Edc16C1(), file).Maps;
        var csv = EcuTemplates.ToCsv(found, "Test").Replace("vermutet", "bestaetigt", StringComparison.Ordinal);
        Assert.True(StageBuilder.Build(file, MapDefinitionReader.Read(csv, "gut.csv"), Car, StageProfiles.Stage1).Success);
        foreach (var map in found.Where(m => m.Role == MapRole.Rail))
        {
            csv = csv.Replace($"0x{map.Address:X5}", $"0x{map.Address + 0x20:X5}", StringComparison.Ordinal);
        }

        // Stage 1 lässt den Raildruck stehen und nimmt sonst die richtigen Kennfelder. Stage 2 müsste den Raildruck anheben;
        // der falsche Eintrag überlappt ihn und lässt sich nicht beurteilen, also entsteht keine Datei.
        var wrong = MapDefinitionReader.Read(csv, "falsch.csv");
        Assert.Equal(StageBuilder.Build(file, EcuTemplates.Edc16C1(), Car, StageProfiles.Stage1).Data, StageBuilder.Build(file, wrong, Car, StageProfiles.Stage1).Data);
        var refused = StageBuilder.Build(file, wrong, Car, StageProfiles.Stage2);
        Assert.Null(refused.Data);
        Assert.Contains("EDC16C1-Vorlage", refused.Problems[^1], StringComparison.Ordinal);

        // Andere Motoren und Simulator-Dateien.
        Assert.False(StageBuilder.Build(file, EcuTemplates.Edc16C1(), VehicleCatalog.Get("e60-530d"), StageProfiles.Stage1).Success);
        Assert.False(StageProfiles.Fits(VehicleCatalog.Get("e60-530d")));
        var simulator = TestMaps.For(Car)[0].BuildBin();
        Assert.False(StageBuilder.Build(simulator, EcuTemplates.Edc16C1(), Car, StageProfiles.Stage1).Success);
    }

    [Fact]
    public void Das_Motorschaden_Profil_gibt_es_nur_im_Simulator_und_bleibt_gesperrt()
    {
        Assert.Equal(["TrackCore Stage 1", "Stage 2 Sport"], StageProfiles.All.Select(p => p.Name));
        Assert.DoesNotContain(StageProfiles.All, p => ReferenceEquals(p.Tune, TunePresets.Overbred));

        // Selbst als „Stufe“ übergeben hält es die Grenzen nicht ein, und es entsteht keine Datei.
        var original = SyntheticM47File.Build();
        var forced = StageProfiles.Stage2 with { Tune = TunePresets.Overbred, TorqueFactor = 1.7, BoostMaxHpa = 3100, RailMaxBar = 1850 };
        var result = StageBuilder.Build(original, EcuTemplates.Edc16C1(), Car, forced);
        Assert.Null(result.Data);
        Assert.Contains(result.Problems, p => p.StartsWith("Abgastemperatur", StringComparison.Ordinal));

        // Die .bin aus dem Prüfstand passt in kein Steuergerät und wird abgewiesen, gegen das Original wie gegen sich selbst.
        foreach (var bin in TestMaps.For(Car).Select(m => m.BuildBin()))
        {
            Assert.True(FlashLock.Judge(EcuWorkshop.Compare(original, bin, EcuTemplates.Edc16C1(), Car), Car).IsLocked);
            Assert.True(FlashLock.Judge(EcuWorkshop.Compare(bin, bin, EcuTemplates.Edc16C1(), Car), Car).IsLocked);
        }
    }

    [Theory]
    [InlineData(SyntheticM47File.BoostData, 256, 1.25, "Ladedruck über der Grenze")]
    [InlineData(SyntheticM47File.CapData, 100, 1.15, "Ladedruck über der Grenze")]
    [InlineData(SyntheticM47File.RailData, 256, 1.08, "Raildruck über der Grenze")]
    [InlineData(SyntheticM47File.LimiterData + SyntheticM47File.LimiterStep, 20, 1.40, "Begrenzer über der Grenze")]
    [InlineData(SyntheticM47File.LimiterData + SyntheticM47File.LimiterStep, 20, 1.40, "Abgastemperatur (Modell) über der Grenze")]
    [InlineData(SyntheticM47File.LimiterData + SyntheticM47File.LimiterStep, 20, 1.32, "Abgastemperatur (Modell) über der Grenze")]
    public void Externe_Datei_ueber_den_Schutzgrenzen_ist_gesperrt(int address, int cells, double factor, string reason)
    {
        var original = SyntheticM47File.Build();
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, address, cells, factor);
        var report = EcuWorkshop.Compare(original, own, EcuTemplates.Edc16C1(), Car);
        var verdict = FlashLock.Judge(report, Car);
        Assert.True(verdict.IsLocked);
        Assert.Contains(verdict.Locks, l => l.StartsWith(reason, StringComparison.Ordinal));
        var error = Assert.Throws<InvalidOperationException>(() => FlashExport.Create(report, original, own, Car, "a.bin", "b.bin", DateTimeOffset.UnixEpoch, "0.9.0"));
        Assert.Contains("Motorschutz-Sperre", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Eine_lueckenhafte_Adressliste_umgeht_die_Sperre_nicht()
    {
        // Die Liste nennt nur eine von drei Ausführungen des Ladedrucks, überhöht ist eine andere.
        var original = SyntheticM47File.Build();
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticM47File.BoostData + SyntheticM47File.BoostStep, 256, 1.25);
        var csv = $"{MapDefinitionReader.CsvHeader}\nLadedruck;ladedruck;0x{SyntheticM47File.BoostData:X};16;16;u16be;1;0;hPa\n" +
            $"Rail;raildruck;0x{SyntheticM47File.RailData:X};16;16;u16be;0,1;0;bar\nBegrenzer;begrenzer;0x{SyntheticM47File.LimiterData + SyntheticM47File.LimiterStep:X};1;20;u16be;0,1;0;Nm";
        var report = EcuWorkshop.Compare(original, own, MapDefinitionReader.Read(csv, "eigene.csv"), Car);
        Assert.Contains(report.Findings, f => f.Text.Contains("stehen nicht oder anders in deiner Definition", StringComparison.Ordinal));
        Assert.Contains(FlashLock.Judge(report, Car).Locks, l => l.StartsWith("Ladedruck über der Grenze", StringComparison.Ordinal));
    }

    [Fact]
    public void Nicht_beurteilbare_Dateien_sind_beim_M47TU_gesperrt_sonst_nur_bestaetigungspflichtig()
    {
        var original = SyntheticM47File.Build();
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticM47File.BoostData, 256, 1.05);

        // Ohne Definition weiß niemand, was sich geändert hat.
        Assert.Contains(FlashLock.Judge(EcuWorkshop.Compare(original, own, null, Car), Car).Locks, l => l.StartsWith("Ladedruck nicht prüfbar", StringComparison.Ordinal));
        var other = VehicleCatalog.Get("e60-530d");
        Assert.True(FlashLock.Judge(EcuWorkshop.Compare(original, own, null, other), other).NeedsConfirmation);

        // Verschobene Achse: Dieselben Werte gelten an anderen Betriebspunkten.
        var moved = (byte[])original.Clone();
        SyntheticEcuFile.Write16(moved, SyntheticM47File.BoostData - 2, 7600);
        Assert.Contains(FlashLock.Judge(EcuWorkshop.Compare(original, moved, EcuTemplates.Edc16C1(), Car), Car).Locks, l => l.Contains("Achsen verändert", StringComparison.Ordinal));

        // Änderung an unbekannter Stelle: nicht gesperrt, aber zu bestätigen.
        var unknown = (byte[])original.Clone();
        unknown[SyntheticM47File.DecoyMapData + 11] ^= 3;
        var verdict = FlashLock.Judge(EcuWorkshop.Compare(original, unknown, EcuTemplates.Edc16C1(), Car), Car);
        Assert.False(verdict.IsLocked);
        Assert.Contains(verdict.Cautions, c => c.Contains("keinem geprüften Kennfeld", StringComparison.Ordinal));
    }

    [Fact]
    public void Andere_Softwarenummer_und_fremdes_Steuergeraet_sperren()
    {
        var original = SyntheticM47File.Build();
        var software = SyntheticM47File.Build(software: "1037399002");
        Assert.Contains(FlashLock.Judge(EcuWorkshop.Compare(original, software, EcuTemplates.Edc16C1(), Car), Car).Locks, l => l.Contains("Andere Software", StringComparison.Ordinal));
        Assert.Contains(FlashLock.Judge(EcuWorkshop.Compare(original, original, EcuTemplates.Edc16C1(), Car, ["DDE 0281011414 1037372999"]), Car).Locks, l => l.Contains("gehört nicht zu diesem Steuergerät", StringComparison.Ordinal));
        Assert.False(FlashLock.Judge(EcuWorkshop.Compare(original, original, EcuTemplates.Edc16C1(), Car, ["DDE 0281011414 1037399001"]), Car).IsLocked);
    }

    private static double[] Cells(byte[] data, int at, int count) => [.. Enumerable.Range(0, count).Select(i => (double)SyntheticEcuFile.Read16(data, at + (2 * i)))];

    /// <summary>Alle negativen Werte des Fahrerwunschs mit ihrer Position.</summary>
    private static IEnumerable<(int Index, short Value)> Signed(byte[] data, int at) =>
        Enumerable.Range(0, 135).Select(i => (i, BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(at + (2 * i))))).Where(v => v.Item2 < 0);
}
