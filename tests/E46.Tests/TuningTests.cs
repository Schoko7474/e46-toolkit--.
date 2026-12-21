using E46.Core.Tuning;
using E46.Tuning;

namespace E46.Tests;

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
    public void Dyno_Stage1_GainsPower_StaysBelowLimits()
    {
        var stock = DynoRunner.Run(TunePresets.Stock);
        var stage1 = DynoRunner.Run(TunePresets.Stage1);
        Assert.True(stage1.PeakPower.PowerPs > stock.PeakPower.PowerPs + 15, stage1.Summary);
        Assert.False(stage1.HasDamage, string.Join(" | ", stage1.Events.Select(e => e.Detail)));
        Assert.True(stage1.Points.Max(p => p.EgtC) < 850);
        Assert.True(stage1.Points.Max(p => p.BoostRelBar) < 1.75);
        Assert.Empty(stage1.DtcCodes);
    }

    [Fact]
    public void Dyno_TooAggressive_BreaksTurboInjectorsAndPistons()
    {
        var result = DynoRunner.Run(TunePresets.TooAggressive);
        var ids = result.Events.Where(e => e.Limit.Severity == DamageSeverity.Damage).Select(e => e.Limit.Id).ToHashSet();
        Assert.Contains("turbo", ids);
        Assert.Contains("rail", ids);
        Assert.Contains("egt", ids);
        Assert.True(result.HasDamage);
    }

    [Fact]
    public void SimBin_RoundTrip_KeepsTune_AndChecksumsMatch()
    {
        var data = SimBin.Build(TunePresets.Stage1);
        var analysis = SimBin.Analyze(data);
        Assert.True(analysis.IsSimulatorBin);
        Assert.True(analysis.ChecksumsOk);
        Assert.False(analysis.HasErrors, string.Join(" | ", analysis.Findings.Select(f => f.Text)));
        Assert.NotNull(analysis.Tune);
        Assert.Equal(TunePresets.Stage1.TorqueLimiter.Values, analysis.Tune!.TorqueLimiter.Values, (a, b) => Math.Abs(a - b) < 0.01);
        Assert.Equal(TunePresets.Stage1.BoostTarget.Values, analysis.Tune.BoostTarget.Values, (a, b) => Math.Abs(a - b) <= 0.5);
        Assert.Equal(TunePresets.Stage1.SmokeLambdaMin, analysis.Tune.SmokeLambdaMin, 3);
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
            var bad = DynoRunner.Run(TunePresets.TooAggressive);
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
