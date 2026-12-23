using TrackCore.Core.Tuning;
using TrackCore.Core.Vehicles;
using TrackCore.Simulator;
using TrackCore.Tuning;

namespace TrackCore.Tests;

/// <summary>Hardware-Setup des virtuellen Prüfstands: wirkt nur im Motormodell, Serie bleibt Serie.</summary>
public sealed class RaceHardwareTests
{
    private static readonly RaceHardware Full = new() { Downpipe = true, EgrClosed = true, SwirlFlapsRemoved = true, SpeedLimiterRemoved = true };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Unlocked => [.. VehicleCatalog.Reference.Select(v => v.Id)];

    [Theory]
    [MemberData(nameof(Unlocked))]
    public void Downpipe_senkt_Gegendruck_und_Abgastemperatur_und_bringt_etwas_Leistung(string id)
    {
        var vehicle = VehicleCatalog.Get(id);
        var stock = DynoRunner.Run(vehicle.StockTune, vehicle: vehicle);
        var open = DynoRunner.Run(vehicle.StockTune, vehicle: vehicle, hardware: new RaceHardware { Downpipe = true });
        Assert.True(stock.Hardware.IsStock);
        Assert.False(open.Hardware.IsStock);
        Assert.True(open.Points.Max(p => p.BackpressureHpa) < stock.Points.Max(p => p.BackpressureHpa) * 0.5);
        Assert.True(open.Points.Max(p => p.EgtC) < stock.Points.Max(p => p.EgtC) - 5);
        Assert.InRange(open.PeakPower.PowerPs / stock.PeakPower.PowerPs, 1.01, 1.10);
        Assert.False(open.HasDamage, open.Summary);
        Assert.Empty(open.DtcCodes);

        // Mit Partikelfilter ist mehr zu holen als ohne.
        Assert.Equal(vehicle.Engine.HasDpf, stock.Points.Max(p => p.BackpressureHpa) > 400);
    }

    [Theory]
    [InlineData("e46-320cd")]
    [InlineData("e91-318d")]
    [InlineData("f06-640d")]
    public void Volles_Setup_beschleunigt_schneller_und_spricht_frueher_an(string id)
    {
        var vehicle = VehicleCatalog.Get(id);
        var stock = PerformanceRunner.Run(vehicle, vehicle.StockTune, cancellationToken: Ct).Evaluate(false);
        var race = PerformanceRunner.Run(vehicle, vehicle.StockTune, hardware: Full, cancellationToken: Ct).Evaluate(false);
        Assert.InRange(stock["0-100"]!.Value - race["0-100"]!.Value, 0.1, 1.2);
        Assert.True(race["100-200"] < stock["100-200"]);
    }

    [Fact]
    public void Drallklappen_kosten_unten_Drehmoment_und_bringen_oben_Leistung()
    {
        var vehicle = VehicleCatalog.Get("e46-330d");
        var stock = DynoRunner.Run(vehicle.StockTune, vehicle: vehicle);
        var removed = DynoRunner.Run(vehicle.StockTune, vehicle: vehicle, hardware: new RaceHardware { SwirlFlapsRemoved = true });
        Assert.True(removed.Points[0].TorqueNm < stock.Points[0].TorqueNm);
        Assert.True(removed.PeakPower.PowerPs > stock.PeakPower.PowerPs);
    }

    [Fact]
    public void Verschlossenes_AGR_wirkt_nur_bei_Teillast()
    {
        var vehicle = VehicleCatalog.Default;
        var closed = new RaceHardware { EgrClosed = true };
        Assert.Equal(
            DynoRunner.Run(vehicle.StockTune, vehicle: vehicle).PeakPower.PowerPs,
            DynoRunner.Run(vehicle.StockTune, vehicle: vehicle, hardware: closed).PeakPower.PowerPs,
            1);

        EngineModel Idle(RaceHardware hardware)
        {
            var engine = new EngineModel(new SimulatorOptions { InitialCoolant = 88 }, new ManualTime()) { Hardware = hardware };
            engine.Advance(TimeSpan.FromSeconds(10));
            return engine;
        }

        Assert.True(Idle(closed).Get(EngineModel.AirMassActual) > Idle(RaceHardware.Stock).Get(EngineModel.AirMassActual) * 1.2);
    }

    [Fact]
    public void Vmax_ist_ab_Werk_begrenzt_und_erst_ohne_Begrenzung_hoeher()
    {
        var vehicle = VehicleCatalog.Get("e92-335i");
        var stock = TopSpeed.From(vehicle, DynoRunner.Run(vehicle.StockTune, vehicle: vehicle));
        Assert.Equal((250, true), (stock.Kmh, stock.Limited));
        var open = TopSpeed.From(vehicle, DynoRunner.Run(vehicle.StockTune, vehicle: vehicle, hardware: new RaceHardware { SpeedLimiterRemoved = true }));
        Assert.False(open.Limited);
        Assert.InRange(open.Kmh, 265, 300);

        // Auf der simulierten Straße regelt das Motorsteuergerät tatsächlich ab.
        double Reached(RaceHardware hardware) => PerformanceRunner.Run(vehicle, vehicle.StockTune, targetKmh: 262, maxSeconds: 75, hardware: hardware, cancellationToken: Ct).Samples[^1].SpeedKmh;
        Assert.InRange(Reached(RaceHardware.Stock), 247, 251);
        Assert.True(Reached(new RaceHardware { SpeedLimiterRemoved = true }) > 255);

        // Der E46 320cd läuft aus eigener Kraft nur gut 220 km/h.
        var small = TopSpeed.From(VehicleCatalog.Default, DynoRunner.Run(TuneMap.Stock));
        Assert.False(small.Limited);
        Assert.InRange(small.Kmh, 212, 230);
    }

    [Fact]
    public void Gesperrte_Fahrzeuge_und_nicht_vorhandene_Bauteile_bleiben_Serie()
    {
        Assert.All(VehicleCatalog.All.Where(v => !v.TuningUnlocked), v => Assert.True(Full.For(v).IsStock));
        Assert.False(Full.For(VehicleCatalog.Get("e46-320cd").WithYear(2005)).IsStock); // jedes Baujahr
        Assert.Equal(new RaceHardware { Downpipe = true, EgrClosed = true, SwirlFlapsRemoved = true }, Full.For(VehicleCatalog.Get("e90-330d")));
        Assert.Equal(new RaceHardware { Downpipe = true }, Full.For(VehicleCatalog.Golf6Gti));
        Assert.Equal(new RaceHardware { Downpipe = true, EgrClosed = true }, Full.For(VehicleCatalog.Golf5TdiBkd));

        var locked = new EngineModel(new SimulatorOptions { Vehicle = VehicleCatalog.All.First(v => !v.TuningUnlocked) }, new ManualTime()) { Hardware = Full };
        Assert.True(locked.Hardware.IsStock);
    }

    [Fact]
    public void Ohne_Partikelfilter_im_Setup_gibt_es_keine_Regeneration_und_keinen_Differenzdruck()
    {
        var engine = new EngineModel(new SimulatorOptions { Vehicle = VehicleCatalog.Get("e91-318d"), InitialCoolant = 90 }, new ManualTime()) { Hardware = Full };
        engine.Advance(TimeSpan.FromSeconds(5));
        Assert.InRange(engine.Get(EngineModel.DpfPressure), -1, 1);
        Assert.Contains("Partikelfilter", Assert.Single(engine.RequestDpfRegeneration().Blockers), StringComparison.Ordinal);
        engine.Hardware = RaceHardware.Stock;
        engine.Advance(TimeSpan.FromSeconds(5));
        Assert.True(engine.RequestDpfRegeneration().Accepted);
    }
}
