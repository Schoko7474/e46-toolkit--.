using TrackCore.Core.Coding;
using TrackCore.Core.Lighting;
using TrackCore.Core.Profiles;
using TrackCore.Core.Vehicles;
using TrackCore.Simulator;

namespace TrackCore.Tests;

/// <summary>Erweiterte Codierliste (GM5, LSZ, Kombi, IHKA, PDC) und Lichtspiel-Format.</summary>
public sealed class CodingFeatureTests
{
    [Fact]
    public void Katalog_IstVollstaendig_UndEindeutig()
    {
        var all = CodingCatalog.All;
        Assert.True(all.Count >= 40, $"{all.Count} Parameter");
        Assert.Equal(all.Count, all.Select(p => p.Id).Distinct().Count());
        Assert.Equal(all.Count, all.Select(p => (p.EcuId, p.Offset, p.Mask)).Distinct().Count());
        Assert.All(all, p =>
        {
            Assert.InRange(p.Offset, 0, CodingCatalog.ImageLength - 1);
            Assert.NotEqual(0, p.Mask);
            Assert.False(string.IsNullOrWhiteSpace(p.Category));
            Assert.False(string.IsNullOrWhiteSpace(p.HowToTest));
        });

        var ecus = ProfileLoader.LoadDefault().Ecus.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(["GM5", "IHKA", "KOMBI", "LSZ", "PDC"], all.Select(p => p.EcuId).Distinct().Order(StringComparer.Ordinal));
        Assert.All(all, p => Assert.Contains(p.EcuId, ecus));

        // Die typischen Funktionen aus gängigen Codier-Apps sind dabei.
        foreach (var id in new[]
        {
            CodingCatalog.Ids.UsDaytimeLights, CodingCatalog.Ids.HomeLights, CodingCatalog.Ids.ComfortOpen,
            CodingCatalog.Ids.ComfortClose, CodingCatalog.Ids.MirrorFold, CodingCatalog.Ids.FlashOnLock,
            CodingCatalog.Ids.BeepOnLock, CodingCatalog.Ids.AutoLock, CodingCatalog.Ids.DigitalSpeed,
            CodingCatalog.Ids.ComfortIndicator, CodingCatalog.Ids.SeatHeatingMemory, CodingCatalog.Ids.PdcAuto,
        })
        {
            Assert.NotNull(CodingCatalog.Get(id));
        }
    }

    [Fact]
    public void Heimleuchten_LassenAbblendlichtNachDemAbschliessenAn()
    {
        var (time, _, body) = Create();
        Assert.True(body.Lock());
        Assert.False(body.Snapshot().LowBeamLeft);

        Unlock(body, time);
        Code(body, CodingCatalog.Ids.HomeLights, true);
        Assert.True(body.Lock());
        var s = body.Snapshot();
        Assert.True(s.HomeLights);
        Assert.True(s.LowBeamLeft && s.LowBeamRight);
        Assert.Contains(body.Events, e => e.Text.StartsWith("Heimleuchten:", StringComparison.Ordinal));

        Step(time, body, 31);
        Assert.False(body.Snapshot().HomeLights);
        Assert.False(body.Snapshot().LowBeamLeft);
        Assert.Contains(body.Events, e => e.Text == "Heimleuchten aus.");
    }

    [Fact]
    public void Begruessungslicht_BeimEntriegeln()
    {
        var (time, _, body) = Create();
        Code(body, CodingCatalog.Ids.WelcomeLights, true);
        Assert.True(body.Lock());
        Step(time, body, 1);
        body.Unlock();

        var s = body.Snapshot();
        Assert.True(s.ParkingLights);
        Assert.True(s.FogLights);
        Step(time, body, 21);
        Assert.False(body.Snapshot().FogLights);
        Assert.False(body.Snapshot().ParkingLights);
    }

    [Fact]
    public void Tagfahrlicht_Varianten()
    {
        var (_, _, body) = Create();
        Assert.False(body.Snapshot().ParkingLights);

        Code(body, CodingCatalog.Ids.ParkingDaytimeLights, true);
        var s = body.Snapshot();
        Assert.True(s.ParkingLights);
        Assert.False(s.LowBeamLeft);

        Code(body, CodingCatalog.Ids.UsDaytimeLights, true);
        Code(body, CodingCatalog.Ids.TailWithDaytimeLights, true);
        s = body.Snapshot();
        Assert.True(s.DaytimeLights);
        Assert.True(s.LowBeamLeft && s.LowBeamRight);
        Assert.True(s.TailLights);

        // Ohne die Codierung bleibt das Heck bei Tagfahrlicht dunkel.
        Code(body, CodingCatalog.Ids.ParkingDaytimeLights, false);
        Code(body, CodingCatalog.Ids.TailWithDaytimeLights, false);
        Assert.False(body.Snapshot().TailLights);

        // Licht eingeschaltet: normales Abblendlicht mit Schlusslicht, kein Tagfahrlicht mehr.
        body.SetLightSwitch(LightSwitchPosition.LowBeam);
        s = body.Snapshot();
        Assert.False(s.DaytimeLights);
        Assert.True(s.TailLights && s.PlateLight);
        Assert.True(s.LowBeamLeft);
    }

    [Fact]
    public void Komfortblinker_FuenfMal()
    {
        var (time, _, body) = Create();
        Code(body, CodingCatalog.Ids.ComfortIndicator, true);
        Code(body, CodingCatalog.Ids.ComfortIndicatorFive, true);
        body.TapIndicator(IndicatorSide.Right);
        Assert.Equal(5, CountFlashes(time, body, left: false, seconds: 5));
    }

    [Fact]
    public void Wiederverriegeln_NachZweiMinuten_AbWerk()
    {
        var (time, _, body) = Create();
        Assert.True(CodingCatalog.Get(CodingCatalog.Ids.Relock).FactoryDefault);
        Assert.True(body.Lock());
        body.Unlock();
        Step(time, body, 60);
        Assert.False(body.Snapshot().Locked);
        Step(time, body, 61);
        Assert.True(body.Snapshot().Locked);
        Assert.Contains(body.Events, e => e.Text.StartsWith("Automatisch wiederverriegelt", StringComparison.Ordinal));

        // Abcodiert: bleibt offen. Zündung ein bricht den Timer ebenfalls ab.
        Code(body, CodingCatalog.Ids.Relock, false);
        body.Unlock();
        Step(time, body, 125);
        Assert.False(body.Snapshot().Locked);
    }

    [Fact]
    public void Selektiv_Entriegeln_ErstFahrertuer_DannAlle()
    {
        var (time, _, body) = Create();
        Code(body, CodingCatalog.Ids.SelectiveUnlock, true);
        Assert.True(body.Lock());
        body.Unlock();
        Assert.Contains(body.Events, e => e.Text.Contains("nur Fahrertür", StringComparison.Ordinal));
        Step(time, body, 2);
        body.Unlock();
        Assert.Contains(body.Events, e => e.Text.StartsWith("Alle Türen", StringComparison.Ordinal));
    }

    [Fact]
    public void Kombi_Anzeigen_NachCodierung()
    {
        var (time, _, body) = Create();
        Assert.Null(body.Snapshot().ClusterText);

        Code(body, CodingCatalog.Ids.OilTemperatureDisplay, true);
        Assert.StartsWith("Öl ", body.Snapshot().ClusterText, StringComparison.Ordinal);

        Code(body, CodingCatalog.Ids.DigitalSpeed, true);
        Assert.Equal("0 km/h", body.Snapshot().ClusterText);

        Code(body, CodingCatalog.Ids.WelcomeText, true);
        Assert.True(body.IgnitionOff());
        body.IgnitionOn();
        Assert.Equal("Gute Fahrt", body.Snapshot().ClusterText);
        Step(time, body, 3.5);
        Assert.Equal("0 km/h", body.Snapshot().ClusterText);
    }

    [Fact]
    public void Zeigertest_laeuft_bei_Zuendung_ein_einmal_durch()
    {
        var (time, _, body) = Create();
        Code(body, CodingCatalog.Ids.NeedleSweep, true);
        Code(body, CodingCatalog.Ids.StartStopMemory, true);
        Assert.True(body.IgnitionOff());
        body.IgnitionOn();
        var positions = new List<double>();
        while (body.Snapshot().NeedleSweep is { } position)
        {
            positions.Add(position);
            time.Advance(TimeSpan.FromSeconds(0.1));
        }

        Assert.InRange(positions.Max(), 0.95, 1);
        Assert.InRange(positions[^1], 0, 0.15);
        Assert.Equal(positions.Take(9), positions.Take(9).Order());
        Assert.Contains(body.Events, e => e.Text.StartsWith("Start-Stopp-Automatik", StringComparison.Ordinal));
        Code(body, CodingCatalog.Ids.NeedleSweep, false);
        Assert.True(body.IgnitionOff());
        body.IgnitionOn();
        Assert.Null(body.Snapshot().NeedleSweep);
    }

    [Fact]
    public void Ihka_Memory_BeimZuendungEin()
    {
        var time = new ManualTime();
        var engine = new EngineModel(new SimulatorOptions { InitialScenario = EngineScenario.Idle, InitialCoolant = 80 }, time);
        var body = new BodyModel(engine, time, ["GM5", "LSZ", "KOMBI", "IHKA", "PDC"]);
        Assert.True(body.HasCoding("IHKA"));
        Assert.True(body.HasCoding("PDC"));

        Code(body, CodingCatalog.Ids.SeatHeatingMemory, true);
        Code(body, CodingCatalog.Ids.RecirculationMemory, true);
        Assert.True(body.IgnitionOff());
        body.IgnitionOn();
        var memory = Assert.Single(body.Events, e => e.Source == "IHKA" && e.Text.StartsWith("Memory:", StringComparison.Ordinal));
        Assert.Contains("Sitzheizung", memory.Text, StringComparison.Ordinal);
        Assert.Contains("Umluft", memory.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Lichtspiel_JsonRundreise()
    {
        foreach (var preset in LightShowPresets.All)
        {
            var copy = LightShow.FromJson(preset.ToJson());
            Assert.Equal(preset.Name, copy.Name);
            Assert.Equal(preset.StepMs, copy.StepMs);
            Assert.Equal(preset.Loop, copy.Loop);
            Assert.Equal(preset.Steps, copy.Steps);
        }

        // Lesbar: Leuchten stehen als Namen in der Datei.
        Assert.Contains("AngelEyes", LightShowPresets.All[0].ToJson(), StringComparison.Ordinal);
    }

    [Fact]
    public void Lichtspiel_Vorlagen_SindGueltig()
    {
        Assert.True(LightShowPresets.All.Count >= 5);
        Assert.Equal(LightShowPresets.All.Count, LightShowPresets.All.Select(p => p.Name).Distinct().Count());
        Assert.All(LightShowPresets.All, p =>
        {
            Assert.Same(p, p.Validated());
            Assert.Contains(p.Steps, s => s != LightChannels.None);
        });

        // Alle Leuchten kommen in den Vorlagen vor.
        var used = LightShowPresets.All.SelectMany(p => p.Steps).Aggregate(LightChannels.None, (a, s) => a | s);
        Assert.All(LightShow.Channels, c => Assert.True(used.HasFlag(c.Channel), c.Name));

        // VAG: eigene Vorlagen und keine Standlichtringe.
        var golf = VehicleCatalog.Golf6Gti;
        Assert.Contains(LightShowPresets.For(golf), p => p.Name == "Coming Home");
        Assert.DoesNotContain(LightShowPresets.For(golf), p => p.Name.Contains("Angel", StringComparison.Ordinal));
        Assert.DoesNotContain(LightShow.ChannelsFor(golf), c => c.Name.Contains("Angel", StringComparison.Ordinal));
        Assert.All(LightShowPresets.Vag, p => Assert.Same(p, p.Validated()));
    }

    [Fact]
    public void Lichtspiel_Takt_UndWiederholung()
    {
        var show = new LightShow { StepMs = 100, Loop = true, Steps = [.. Enumerable.Repeat(LightChannels.Tail, 8)] };
        Assert.Equal(TimeSpan.FromMilliseconds(800), show.Duration);
        Assert.Equal(0, show.StepAt(TimeSpan.FromMilliseconds(99)));
        Assert.Equal(1, show.StepAt(TimeSpan.FromMilliseconds(100)));
        Assert.Equal(2, show.StepAt(TimeSpan.FromMilliseconds(1050)));
        Assert.False(show.IsFinished(TimeSpan.FromSeconds(10)));

        var once = show with { Loop = false };
        Assert.Equal(7, once.StepAt(TimeSpan.FromSeconds(5)));
        Assert.True(once.IsFinished(TimeSpan.FromMilliseconds(800)));
        Assert.False(once.IsFinished(TimeSpan.FromMilliseconds(799)));
    }

    [Fact]
    public void Lichtspiel_UngueltigeDateien_WerdenAbgelehnt()
    {
        Assert.Throws<FormatException>(() => new LightShow { Steps = [LightChannels.Tail] }.Validated());
        Assert.Throws<FormatException>(() => new LightShow { StepMs = 10 }.Validated());
        Assert.Throws<FormatException>(() => new LightShow { Steps = [.. Enumerable.Repeat((LightChannels)(1 << 20), 4)] }.Validated());
        Assert.Throws<FormatException>(() => LightShow.FromJson("""{"format":2,"name":"x","stepMs":200,"loop":true,"steps":["","","",""]}"""));
        Assert.Throws<FormatException>(() => LightShow.FromJson("""{"format":1,"name":"x","stepMs":200,"loop":true,"steps":["Laser","","",""]}"""));
    }

    [Theory]
    [InlineData("RFS")]
    [InlineData("BL")]
    [InlineData("SL")]
    [InlineData("KZL")]
    public void LedNachruestung_FlackertBisKaltUndWarmueberwachungAusSind(string lamp)
    {
        var (time, _, body) = Create();
        bool Lit(BodySnapshot s) => lamp switch
        {
            "RFS" => s.ReverseLight,
            "BL" => s.BrakeLights,
            "SL" => s.TailLights,
            _ => s.PlateLight,
        };

        // Glühlampen sind zu träge für die Prüfimpulse.
        Assert.False(Flickers(time, body, Lit));
        body.SetLedRetrofit(true);
        Assert.True(Flickers(time, body, Lit), "Kaltüberwachung");
        Code(body, CodingCatalog.MonitoringId(warm: false, lamp), false);
        Assert.False(Flickers(time, body, Lit));
        if (lamp == "BL")
        {
            return; // leuchtet nur beim Bremsen, die Warmüberwachung läuft über denselben Weg
        }

        body.SetLightSwitch(LightSwitchPosition.Parking);
        body.SetReverseGear(true);
        Assert.True(Flickers(time, body, Lit), "Warmüberwachung");
        Code(body, CodingCatalog.MonitoringId(warm: true, lamp), false);
        Assert.False(Flickers(time, body, Lit));
        Assert.True(Lit(body.Snapshot()));
    }

    [Fact]
    public void NcsAuszug_AendertNurDieGewaehltenEintraege()
    {
        const string trace = "KALTUEBERWACHUNG_SL_LI\r\n\taktiv\r\nKALTUEBERWACHUNG_SL_RE\r\n\tnicht_aktiv\r\nWARMUEBERWACHUNG_BL\r\n\taktiv\r\n"
            + "KALTUEBERWACHUNG_AL\r\n\taktiv\r\nTAGFAHRLICHT\r\n\taktiv\r\nBLINKZYKLEN\r\n\twert_01\r\n";
        CodingParameter Get(bool warm, string lamp) => CodingCatalog.Get(CodingCatalog.MonitoringId(warm, lamp));
        var result = NcsTrace.SwitchOff(trace, [Get(false, "SL"), Get(true, "BL"), Get(false, "RFS")]);

        Assert.Equal(trace.Replace("SL_LI\r\n\taktiv", "SL_LI\r\n\tnicht_aktiv", StringComparison.Ordinal)
            .Replace("_BL\r\n\taktiv", "_BL\r\n\tnicht_aktiv", StringComparison.Ordinal), result.Text);
        Assert.Equal(["KALTUEBERWACHUNG_SL_LI", "WARMUEBERWACHUNG_BL"], result.Changed);
        Assert.Equal("KALTUEBERWACHUNG_RFS", Assert.Single(result.Missing).Id);
        Assert.Equal(["KALTUEBERWACHUNG_AL"], result.StillActive);
    }

    private static (ManualTime Time, EngineModel Engine, BodyModel Body) Create()
    {
        var time = new ManualTime();
        var engine = new EngineModel(new SimulatorOptions { InitialScenario = EngineScenario.Idle, InitialCoolant = 80 }, time);
        return (time, engine, new BodyModel(engine, time));
    }

    private static void Unlock(BodyModel body, ManualTime time)
    {
        body.Unlock();
        Step(time, body, 1);
    }

    private static void Code(BodyModel body, string id, bool value)
    {
        var parameter = CodingCatalog.Get(id);
        var image = new CodingImage(parameter.EcuId, body.ReadCoding(parameter.EcuId, 0, CodingCatalog.ImageLength)).With(parameter, value);
        body.WriteCoding(parameter.EcuId, 0, image.Data);
    }

    private static void Step(ManualTime time, BodyModel body, double seconds)
    {
        for (var t = 0.0; t < seconds; t += 0.1)
        {
            time.Advance(TimeSpan.FromSeconds(0.1));
            _ = body.Snapshot();
        }
    }

    private static bool Flickers(ManualTime time, BodyModel body, Func<BodySnapshot, bool> lit)
    {
        var seen = new HashSet<bool>();
        for (var i = 0; i < 40; i++)
        {
            time.Advance(TimeSpan.FromSeconds(0.05));
            seen.Add(lit(body.Snapshot()));
        }

        return seen.Count == 2;
    }

    private static int CountFlashes(ManualTime time, BodyModel body, bool left, double seconds)
    {
        var flashes = 0;
        var wasLit = false;
        for (var t = 0.0; t < seconds; t += 0.05)
        {
            var s = body.Snapshot();
            var lit = left ? s.IndicatorLeft : s.IndicatorRight;
            if (lit && !wasLit)
            {
                flashes++;
            }

            wasLit = lit;
            time.Advance(TimeSpan.FromSeconds(0.05));
        }

        return flashes;
    }
}
