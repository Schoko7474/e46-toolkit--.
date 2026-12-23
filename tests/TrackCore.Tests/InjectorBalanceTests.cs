using TrackCore.Core.Profiles;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics;
using TrackCore.Simulator;

namespace TrackCore.Tests;

/// <summary>Zylinderabgleich: Motormodell, VAG-Messwertformeln und Bewertung mit Warnung.</summary>
public class InjectorBalanceTests
{
    public static TheoryData<string> VehicleIds => [.. VehicleCatalog.Reference.Select(v => v.Id)];

    private static EngineModel WarmIdle(VehicleSpec vehicle)
    {
        var engine = new EngineModel(new SimulatorOptions { Vehicle = vehicle }, new EngineModelTests.FrozenTime()) { Scenario = EngineScenario.Idle };
        engine.WarmUp();
        engine.Advance(TimeSpan.FromSeconds(20));
        return engine;
    }

    private static Dictionary<string, double> Values(EngineModel engine, VehicleSpec vehicle) =>
        InjectorBalance.SignalsFor(vehicle).ToDictionary(id => id, engine.Get);

    [Theory]
    [MemberData(nameof(VehicleIds))]
    public void Gesunder_Motor_ist_unauffaellig_und_Verschleiss_wird_dem_richtigen_Zylinder_zugeordnet(string id)
    {
        var vehicle = VehicleCatalog.Get(id);
        var engine = WarmIdle(vehicle);

        var healthy = InjectorBalance.Evaluate(vehicle, Values(engine, vehicle));
        Assert.Equal(vehicle.Engine.Cylinders, healthy.Cylinders.Count);
        Assert.True(healthy.Valid, healthy.Headline);
        Assert.Equal(CylinderVerdict.Ok, healthy.Overall);
        Assert.Empty(healthy.Hints);

        foreach (var cylinder in new[] { 1, vehicle.Engine.Cylinders })
        {
            engine.ResetInjectorWear();
            engine.SetInjectorWear(cylinder, vehicle.Engine.IsPetrol ? 21 : 5.6);
            engine.Advance(TimeSpan.FromSeconds(20));
            var worn = InjectorBalance.Evaluate(vehicle, Values(engine, vehicle));
            Assert.Equal(CylinderVerdict.Worn, worn.Overall);
            Assert.Equal([cylinder], worn.Cylinders.Where(c => c.Verdict == CylinderVerdict.Worn).Select(c => c.Cylinder));
            Assert.Contains($"Zylinder {cylinder}", worn.Headline, StringComparison.Ordinal);
            Assert.NotEmpty(worn.Hints);
        }

        engine.ResetInjectorWear();
        engine.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(CylinderVerdict.Ok, InjectorBalance.Evaluate(vehicle, Values(engine, vehicle)).Overall);
    }

    [Theory]
    [MemberData(nameof(VehicleIds))]
    public void Alle_Werte_kommen_ueber_das_Fahrzeugprofil(string id)
    {
        var vehicle = VehicleCatalog.Get(id);
        var profile = ProfileLoader.Load(vehicle);
        Assert.All(InjectorBalance.SignalsFor(vehicle), signal => Assert.Contains(profile.Measurements, m => m.Id == signal));
        Assert.Equal(vehicle.Engine.IsUnitInjector, profile.Measurements.Any(m => m.Id == "pd_dev_1"));
    }

    [Fact]
    public void Bewertung_wartet_auf_warmen_Leerlauf()
    {
        var vehicle = VehicleCatalog.Default;
        var values = new Dictionary<string, double> { ["rpm"] = 780, ["coolant"] = 88, ["inj_corr_1"] = 4.2, ["inj_corr_2"] = -1.4, ["inj_corr_3"] = -1.4, ["inj_corr_4"] = -1.4 };
        Assert.Equal(CylinderVerdict.Worn, InjectorBalance.Evaluate(vehicle, values).Overall);

        Assert.False(InjectorBalance.Evaluate(vehicle, new Dictionary<string, double>(values) { ["coolant"] = 20 }).Valid);
        Assert.False(InjectorBalance.Evaluate(vehicle, new Dictionary<string, double>(values) { ["rpm"] = 2500 }).Valid);
        Assert.False(InjectorBalance.Evaluate(vehicle, new Dictionary<string, double>(values) { ["rpm"] = 0 }).Valid);

        // Unbestätigter Messblock am echten Fahrzeug: Werte zeigen, aber keinen Verschleiß behaupten.
        var untrusted = InjectorBalance.Evaluate(vehicle, values, trusted: false);
        Assert.Equal(CylinderVerdict.Unknown, untrusted.Overall);
        Assert.Equal(4.2, untrusted.Cylinders[0].Correction);
        Assert.All(untrusted.Cylinders, c => Assert.Equal(CylinderVerdict.Unknown, c.Verdict));

        Assert.Equal(CylinderVerdict.Observe, InjectorBalance.Evaluate(vehicle, new Dictionary<string, double>(values) { ["inj_corr_1"] = 2.4 }).Overall);
        Assert.False(InjectorBalance.Evaluate(vehicle, new Dictionary<string, double>()).Valid);
    }

    [Theory]
    [InlineData(1, 200, 100, 4000)] // Drehzahl
    [InlineData(5, 10, 190, 90)] // °C
    [InlineData(6, 100, 140, 14)] // V
    [InlineData(18, 200, 250, 2000)] // mbar
    [InlineData(51, 255, 131, 3)] // Mengenabweichung mg/Hub
    [InlineData(54, 1, 4, 260)] // Zähler
    public void Vag_Formeln_rechnen_wie_dokumentiert(int formula, int a, int b, double expected) =>
        Assert.Equal(expected, VagFormula.Decode((byte)formula, (byte)a, (byte)b), 6);

    [Theory]
    [InlineData(1, 903, 5)]
    [InlineData(5, -12, 0.2)]
    [InlineData(18, 2143, 5)]
    [InlineData(51, -2.8, 0.05)]
    [InlineData(27, 7.4, 0.05)]
    [InlineData(33, 63, 0.5)]
    public void Vag_Formeln_lassen_sich_hin_und_zurueck_rechnen(int formula, double value, double tolerance)
    {
        var (a, b) = VagFormula.Encode(formula, value);
        Assert.InRange(VagFormula.Decode((byte)formula, a, b), value - tolerance, value + tolerance);
    }

    [Fact]
    public void Unbekannte_Vag_Formel_wird_abgelehnt()
    {
        Assert.False(VagFormula.IsKnown(200));
        Assert.Throws<NotSupportedException>(() => VagFormula.Decode(200, 1, 1));
        Assert.Throws<NotSupportedException>(() => VagFormula.Encode(200, 1));
    }
}
