using TrackCore.Core.Tuning;
using TrackCore.Tuning;

namespace TrackCore.Tests;

public sealed class TuningTests
{
    [Fact]
    public void Dyno_Stock_IsAbout150Ps_WithoutDamage()
    {
        var result = DynoRunner.Run(TunePresets.Stock);
        Assert.InRange(result.PeakPower.PowerPs, 142, 160);
        Assert.InRange(result.PeakTorque.TorqueNm, 315, 350);
        Assert.False(result.HasDamage, string.Join(" | ", result.Events.Select(e => e.Detail)));
        Assert.Empty(result.DtcCodes);
    }

    [Fact]
    public void Dyno_ClaudeStage1_About185Ps400Nm_HealthyWithoutWarnings()
    {
        var stock = DynoRunner.Run(TunePresets.Stock);
        var stage1 = DynoRunner.Run(TunePresets.ClaudeStage1);
        Assert.InRange(stage1.PeakPower.PowerPs, 180, 192);
        Assert.InRange(stage1.PeakTorque.TorqueNm, 390, 410);
        Assert.True(stage1.PeakPower.PowerPs > stock.PeakPower.PowerPs + 30, stage1.Summary);
        Assert.Empty(stage1.Events);
        Assert.True(stage1.Points.Max(p => p.EgtC) < 800, $"AGT {stage1.Points.Max(p => p.EgtC):0}");
        Assert.True(stage1.Points.Max(p => p.BoostRelBar) <= 1.71);
        Assert.Empty(stage1.DtcCodes);
    }

    [Fact]
    public void Dyno_Stage2_About205Ps_AtTheLimit_WarningsButNoDamage()
    {
        var stage2 = DynoRunner.Run(TunePresets.Stage2);
        Assert.InRange(stage2.PeakPower.PowerPs, 200, 212);
        Assert.InRange(stage2.PeakTorque.TorqueNm, 425, 445);
        Assert.False(stage2.HasDamage, string.Join(" | ", stage2.Events.Select(e => e.Detail)));
        Assert.Contains(stage2.Events, e => e.Limit.Id == "torque" && e.Limit.Severity == DamageSeverity.Warning);
        Assert.InRange(stage2.Points.Max(p => p.EgtC), 820, 849);
        Assert.InRange(stage2.Points.Max(p => p.BoostRelBar), 1.70, 1.75);
    }

    [Fact]
    public void Dyno_RunsFrom1500To5000_EndsAtTheRevLimiter()
    {
        var stock = DynoRunner.Run(TunePresets.Stock);
        Assert.InRange(stock.Points[0].Rpm, 1470, 1530);
        Assert.InRange(stock.Points[^1].Rpm, 4720, 4780);
        Assert.Equal(14, stock.Points.Count);

        var overbred = DynoRunner.Run(TunePresets.Overbred);
        Assert.InRange(overbred.Points[^1].Rpm, 4970, 5030);
    }

    [Fact]
    public void TestMaps_AreFourValidBins_WithExpectedVerdicts()
    {
        Assert.Equal(["serie", "stage1", "stage2", "motorschaden"], TestMaps.All.Select(m => m.Id));
        foreach (var map in TestMaps.All)
        {
            var analysis = SimBin.Analyze(map.BuildBin());
            Assert.True(analysis.CanTest, map.Title);
            Assert.True(analysis.ChecksumsOk, map.Title);
            var result = DynoRunner.Run(analysis.Tune!);
            var verdict = result.HasDamage ? TestMapVerdict.Blocked
                : result.Events.Count > 0 ? TestMapVerdict.PassedWithWarnings
                : TestMapVerdict.Passed;
            Assert.Equal(map.Verdict, verdict);
        }

        var folder = Path.Combine(Path.GetTempPath(), "e46-maps-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = TestMaps.WriteTo(folder);
            Assert.Equal(4, files.Count);
            Assert.All(files, f => Assert.True(File.Exists(f)));
            var before = File.GetLastWriteTimeUtc(files[0]);
            TestMaps.WriteTo(folder); // unverändert: nicht neu schreiben
            Assert.Equal(before, File.GetLastWriteTimeUtc(files[0]));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Dyno_Overbred_BreaksTurboInjectorsAndPistons()
    {
        var result = DynoRunner.Run(TunePresets.Overbred);
        var ids = result.Events.Where(e => e.Limit.Severity == DamageSeverity.Damage).Select(e => e.Limit.Id).ToHashSet();
        Assert.Contains("turbo", ids);
        Assert.Contains("rail", ids);
        Assert.Contains("egt", ids);
        Assert.True(result.HasDamage);
    }

    [Fact]
    public void SimBin_RoundTrip_KeepsTune_AndChecksumsMatch()
    {
        var data = SimBin.Build(TunePresets.ClaudeStage1);
        var analysis = SimBin.Analyze(data);
        Assert.True(analysis.IsSimulatorBin);
        Assert.True(analysis.ChecksumsOk);
        Assert.False(analysis.HasErrors, string.Join(" | ", analysis.Findings.Select(f => f.Text)));
        Assert.NotNull(analysis.Tune);
        Assert.Equal(TunePresets.ClaudeStage1.TorqueLimiter.Values, analysis.Tune!.TorqueLimiter.Values, (a, b) => Math.Abs(a - b) < 0.01);
        Assert.Equal(TunePresets.ClaudeStage1.BoostTarget.Values, analysis.Tune.BoostTarget.Values, (a, b) => Math.Abs(a - b) <= 0.5);
        Assert.Equal(TunePresets.ClaudeStage1.SmokeLambdaMin, analysis.Tune.SmokeLambdaMin, 3);
    }

    [Fact]
    public void SimBin_ModifiedMap_FailsChecksum_UntilCorrected()
    {
        var data = SimBin.Build(TuneMap.Stock);
        data[SimBin.BoostOffset + 9] += 0x40; // Ladedruck bei 2000 1/min angehoben, Checksumme nicht angepasst
        var broken = SimBin.Analyze(data);
        Assert.False(broken.MapChecksumOk);
        Assert.False(broken.TotalChecksumOk);
        Assert.True(broken.HasErrors);

        SimBin.CorrectChecksums(data);
        var fixedAnalysis = SimBin.Analyze(data);
        Assert.True(fixedAnalysis.ChecksumsOk);
        Assert.True(fixedAnalysis.Tune!.BoostTarget.Values[4] > TuneMap.Stock.BoostTarget.Values[4]);
        Assert.Single(SimBin.Diff(SimBin.Build(TuneMap.Stock), data), d => d.Start < SimBin.CodeStart && d.Start >= SimBin.MapStart);
    }

    [Theory]
    [InlineData(0x80000)]
    [InlineData(12345)]
    public void SimBin_RealOrUnknownFiles_AreRejected(int size)
    {
        var analysis = SimBin.Analyze(new byte[size]);
        Assert.False(analysis.IsSimulatorBin);
        Assert.False(analysis.CanTest);
        Assert.True(analysis.HasErrors);
    }

    [Fact]
    public void Crc32_MatchesKnownValue() =>
        Assert.Equal(0xCBF43926u, Crc32Ieee.Compute("123456789"u8));

    [Fact]
    public void ApprovalStore_BlockIsPermanent_AndPersisted()
    {
        var path = Path.Combine(Path.GetTempPath(), $"e46_approval_{Guid.NewGuid():N}.json");
        try
        {
            var store = new ApprovalStore(path);
            var bad = DynoRunner.Run(TunePresets.Overbred);
            var record = store.Record("abc", "zu_aggressiv.bin", bad);
            Assert.Equal(BinApproval.Blocked, record.Status);

            // Späterer Lauf ohne Schaden hebt die Sperre nicht auf.
            var good = DynoRunner.Run(TunePresets.Stock);
            Assert.Equal(BinApproval.Blocked, store.Record("ABC", "zu_aggressiv.bin", good).Status);

            var reloaded = new ApprovalStore(path);
            Assert.True(reloaded.IsBlocked("abc"));
            Assert.Contains("Turbolader", reloaded.Get("abc")!.Reason, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void DamageMonitor_IgnoresShortSpikes()
    {
        var monitor = new DamageMonitor();
        var spike = new Dictionary<string, double> { ["egt"] = 900, ["rpm"] = 3000 };
        var normal = new Dictionary<string, double> { ["egt"] = 700, ["rpm"] = 3000 };
        monitor.Check(spike, 0.0);
        monitor.Check(normal, 0.1);
        monitor.Check(spike, 0.2);
        monitor.Check(normal, 0.3);
        Assert.Empty(monitor.Events);
        monitor.Check(spike, 1.0);
        monitor.Check(spike, 1.4);
        Assert.Single(monitor.Events);
        Assert.Equal("Kolben", monitor.Events[0].Limit.Component);
    }
}
