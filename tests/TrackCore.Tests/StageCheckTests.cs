using System.Collections.Concurrent;
using TrackCore.Core.Faults;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics;
using TrackCore.Simulator;
using TrackCore.Tuning;

namespace TrackCore.Tests;

/// <summary>Stage-Check: erkennt Abweichungen unter Volllast und urteilt nur, wenn genug gemessen wurde.</summary>
public sealed class StageCheckTests
{
    private const double Step = 0.16; // rund 6 Messungen je Sekunde, wie über das Kabel

    private static readonly VehicleSpec Car = VehicleCatalog.Get("e46-320cd");

    /// <summary>Künstliche Fahrt: Werte je Zeitpunkt, null = Messwert fehlt.</summary>
    private sealed class Ride(VehicleSpec? vehicle = null)
    {
        private int _cycle;

        public StageCheck Check { get; } = new(vehicle ?? Car);

        public double Time { get; set; }

        public Dictionary<string, double> Values { get; } = new()
        {
            ["rpm"] = 900, ["pedal"] = 0, ["coolant"] = 88, ["patm"] = 1000, ["boost_set"] = 1015, ["boost_act"] = 1010,
            ["rail_set"] = 300, ["rail_act"] = 300, ["maf_set"] = 350, ["maf_act"] = 345,
        };

        public Ride Pull(double seconds, Action<Dictionary<string, double>, double>? change = null)
        {
            for (var t = 0.0; t < seconds; t += Step)
            {
                var v = Values;
                v["pedal"] = 100;
                v["rpm"] = 2000 + (300 * t);
                v["boost_set"] = 2500;
                v["boost_act"] = Math.Min(2480, 1100 + (1400 * t));
                (v["rail_set"], v["rail_act"]) = (1600, 1590);
                (v["maf_set"], v["maf_act"]) = (900, 890);
                change?.Invoke(v, t);
                Feed();
            }

            return this;
        }

        public Ride Coast(double seconds)
        {
            for (var t = 0.0; t < seconds; t += Step)
            {
                (Values["pedal"], Values["rpm"], Values["boost_set"], Values["boost_act"]) = (0, 1500, 1015, 1200);
                Feed();
            }

            return this;
        }

        public void Feed()
        {
            Time += Step;
            Check.Feed(new LiveSample(default, 1000 + Time, ++_cycle, new Dictionary<string, double>(Values), new Dictionary<string, string>(), TimeSpan.FromSeconds(Step)));
        }
    }

    [Fact]
    public void Saubere_Fahrt_bekommt_ein_sauberes_Urteil()
    {
        var ride = new Ride().Coast(3).Pull(6).Coast(4).Pull(6).Coast(1);
        Assert.True(ride.Check.HasEnoughData);
        var result = ride.Check.Finish([]);
        Assert.Equal((StageVerdict.Clean, "Stage läuft sauber"), (result.Verdict, result.Headline));
        Assert.Empty(result.Events);
        Assert.Equal(2, result.Pulls);
        Assert.InRange(result.FullLoadSeconds, 11, 12.1);
        Assert.Equal(88, result.MaxCoolant);
        Assert.All(result.Channels, c => Assert.Equal(StageState.Ok, c.State));
        Assert.Equal(-20, result.Channels.Single(c => c.Topic == StageTopic.Boost).MeanDeviation, 1);
    }

    [Fact]
    public void Nicht_gehaltener_Ladedruck_wird_sofort_und_einmal_gemeldet()
    {
        var ride = new Ride().Coast(1);
        double? reported = null;
        ride.Pull(8, (v, t) =>
        {
            if (t >= 4)
            {
                v["boost_act"] = 2150;
                reported ??= ride.Check.IsActive(StageTopic.Boost) ? t : null;
            }
        });
        Assert.InRange(reported!.Value, 5, 5.6); // eine Sekunde nach dem Einbruch
        var result = ride.Coast(1).Check.Finish([]);
        Assert.Equal((StageVerdict.Deviation, "Abweichung bei Ladedruck erkannt"), (result.Verdict, result.Headline));
        var entry = Assert.Single(result.Events);
        Assert.Contains("350 hPa unter Soll", entry.Text, StringComparison.Ordinal);
        Assert.InRange(entry.Duration, 3.5, 4.1);
        Assert.Equal(StageState.Deviation, result.Channels.Single(c => c.Topic == StageTopic.Boost).State);
        Assert.Equal(StageState.Ok, result.Channels.Single(c => c.Topic == StageTopic.Rail).State);
    }

    [Fact]
    public void Ueberladung_und_Raildruckeinbruch_werden_erkannt()
    {
        var result = new Ride().Pull(6, (v, t) =>
        {
            if (t is >= 3 and < 4)
            {
                v["boost_act"] = 2760;
            }

            if (t >= 5)
            {
                v["rail_act"] = 1300;
            }
        }).Check.Finish([]);
        Assert.Equal("Abweichung bei Ladedruck und Raildruck erkannt", result.Headline);
        Assert.Equal(["Überladung: 260 hPa über Soll", "Raildruck bricht ein: 300 bar unter Soll"], result.Events.Select(e => e.Text));
    }

    [Fact]
    public void Benziner_mit_Direkteinspritzung_hat_eigene_Raildruckgrenzen()
    {
        var petrol = VehicleCatalog.Get("e90-335i");
        var result = new Ride(petrol).Pull(8, (v, t) =>
        {
            v["rpm"] = 3500 + (300 * t);
            (v["boost_set"], v["boost_act"]) = (1700, 1690);
            (v["rail_set"], v["rail_act"]) = (200, t > 4 ? 160 : 198);
        }).Check.Finish([]);
        Assert.Equal("Abweichung bei Raildruck erkannt", result.Headline);
        Assert.Contains("40 bar unter Soll", Assert.Single(result.Events).Text, StringComparison.Ordinal);
        Assert.Contains("25 bar", StageReport.Create(result, petrol, "Test", default, null, "–", "0"), StringComparison.Ordinal);
    }

    [Fact]
    public void Aufbau_kurze_Spitzen_und_Teillast_sind_keine_Abweichung()
    {
        // Der Lader braucht beim Gasgeben und nach dem Schalten Zeit, einzelne Ausreißer sind Messrauschen.
        var ride = new Ride();
        for (var i = 0; i < 3; i++)
        {
            ride.Pull(5, (v, t) =>
            {
                if (t is > 3 and < 3.3)
                {
                    (v["boost_act"], v["rail_act"]) = (2100, 1200);
                }
            }).Coast(0.6);
        }

        // Teillast: Der Istwert hinkt beim Gaswegnehmen hinterher.
        for (var i = 0; i < 40; i++)
        {
            (ride.Values["pedal"], ride.Values["rpm"], ride.Values["boost_set"], ride.Values["boost_act"]) = (40, 2500, 1700, 1300);
            ride.Feed();
        }

        var result = ride.Check.Finish([]);
        Assert.Empty(result.Events);
        Assert.Equal(StageVerdict.Clean, result.Verdict);
    }

    [Fact]
    public void Vollgas_ohne_Ladedruckanforderung_ist_ein_Notlauf()
    {
        var result = new Ride().Pull(6, (v, _) => (v["boost_set"], v["boost_act"]) = (1400, 1390)).Check.Finish([]);
        Assert.Equal(StageVerdict.LimpMode, result.Verdict);
        Assert.StartsWith("Notlauf", result.Headline, StringComparison.Ordinal);
        Assert.All(result.Channels, c => Assert.Equal(StageState.Limited, c.State)); // im Notlauf ist nichts „in Ordnung“
        Assert.Contains(result.Events, e => e.Topic == StageTopic.LimpMode && e.Text.Contains("1400 hPa", StringComparison.Ordinal));
    }

    [Fact]
    public void Ohne_genug_Volllast_gibt_es_kein_Urteil()
    {
        Assert.Equal(StageVerdict.NotAssessable, new StageCheck(Car).Finish([]).Verdict);
        var shortRide = new Ride().Coast(20).Pull(3).Check;
        Assert.False(shortRide.HasEnoughData);
        Assert.Equal("Zu wenig Volllast für ein Urteil", shortRide.Finish([]).Headline);

        // Kalter Motor zählt nicht, der Hinweis erscheint nur einmal.
        var cold = new Ride();
        cold.Values["coolant"] = 45;
        var result = cold.Pull(8).Coast(1).Pull(8).Check.Finish([]);
        Assert.Equal((StageVerdict.NotAssessable, 0.0), (result.Verdict, result.FullLoadSeconds));
        Assert.Contains("warm fahren", Assert.Single(result.Events).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Fehlende_Messwerte_zaehlen_nie_als_in_Ordnung()
    {
        var ride = new Ride();
        ride.Check.SetAvailable(new HashSet<string> { "rpm", "pedal", "coolant", "boost_set", "boost_act", "rail_act" });
        var result = ride.Pull(8, (v, _) => v.Remove("rail_set")).Check.Finish([]);
        Assert.Equal((StageVerdict.NotAssessable, "Ladedruck in Ordnung, Raildruck nicht prüfbar"), (result.Verdict, result.Headline));
        Assert.Equal(StageState.NotAvailable, result.Channels.Single(c => c.Topic == StageTopic.Rail).State);

        // Laut Profil vorhanden, das Steuergerät antwortet aber nicht darauf.
        var silent = new Ride().Pull(8, (v, _) => v.Remove("rail_act")).Check.Finish([]);
        Assert.Equal((StageVerdict.NotAssessable, "Ladedruck in Ordnung, Raildruck nicht prüfbar"), (silent.Verdict, silent.Headline));
        var mute = new Ride().Pull(8, (v, _) => v.Clear()).Check.Finish([]);
        Assert.Equal((StageVerdict.NotAssessable, "Keine Messwerte vom Motorsteuergerät"), (mute.Verdict, mute.Headline));

        // Weder Ladedruck noch Raildruck mit Sollwert (z. B. reine OBD-Verbindung).
        var obd = new Ride();
        obd.Check.SetAvailable(new HashSet<string> { "rpm", "pedal", "coolant", "boost_act" });
        Assert.Equal("Kein Urteil möglich", obd.Pull(8, (v, _) => { v.Remove("boost_set"); v.Remove("rail_set"); }).Check.Finish([]).Headline);
    }

    [Fact]
    public void Abweichung_zaehlt_auch_in_einer_zu_kurzen_Fahrt()
    {
        var result = new Ride().Pull(3.5, (v, t) => v["rail_act"] = t > 1 ? 1200 : 1590).Check.Finish(null);
        Assert.Equal("Abweichung bei Raildruck erkannt", result.Headline);
    }

    [Fact]
    public void Luecke_in_der_Messung_unterbricht_die_Bewertung()
    {
        var ride = new Ride().Pull(4);
        ride.Time += 5;
        var result = ride.Pull(1).Check.Finish([]);
        Assert.Equal(1, result.Gaps);
        Assert.InRange(result.FullLoadSeconds, 4.5, 5); // die fünf Sekunden ohne Messwerte zählen nicht
        Assert.Empty(result.Events);
    }

    [Fact]
    public void Ueberhitzung_und_neue_Fehler_stehen_im_Urteil()
    {
        var ride = new Ride().Pull(6);
        ride.Values["coolant"] = 112;
        var result = ride.Coast(3).Check.Finish(["4B90"]);
        Assert.Equal("Motor zu heiß. Neuer Fehlereintrag während der Testfahrt", result.Headline);
        Assert.Contains(result.Events, e => e.Severity == StageSeverity.Stop && e.Text.Contains("112 °C", StringComparison.Ordinal));
        Assert.Contains(result.Events, e => e.Text.EndsWith("4B90", StringComparison.Ordinal));

        var warm = new Ride();
        warm.Values["coolant"] = 107;
        var clean = warm.Pull(7).Check.Finish([]);
        Assert.Equal(StageVerdict.Clean, clean.Verdict);
        Assert.Contains("Hinweise", clean.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Fehlerspeicher_vorher_und_nachher_werden_verglichen()
    {
        var ecu = TrackCore.Core.Profiles.ProfileLoader.LoadDefault().GetEcu("DDE");
        FaultReadResult Read(params (string Code, DtcState State)[] codes) => new(
            ecu,
            [.. codes.Select(c => new FaultEntry(ecu, 0, c.Code, c.State, false, 1, null, DtcKnowledgeBase.Unknown("DDE", c.Code), false))],
            null,
            default);
        var before = Read(("4B90", DtcState.Stored), ("3F00", DtcState.Present));
        Assert.Empty(StageCheck.NewFaults(before, before)!);
        Assert.Empty(StageCheck.NewFaults(before, Read(("3F00", DtcState.Stored)))!);
        Assert.Equal(["4B90", "4A20"], StageCheck.NewFaults(before, Read(("4B90", DtcState.Present), ("4A20", DtcState.Stored), ("3F00", DtcState.Present))));
        Assert.Null(StageCheck.NewFaults(before, new FaultReadResult(ecu, [], "keine Antwort", default)));
        Assert.Null(StageCheck.NewFaults(null, before));
    }

    [Fact]
    public void Bericht_nennt_Urteil_Werte_Vorkommnisse_und_Grenzen()
    {
        var ride = new Ride().Pull(8, (v, t) => v["boost_act"] = t > 4 ? 2100 : v["boost_act"]);
        var result = ride.Check.Finish(null);
        var text = StageReport.Create(result, Car, "K+DCAN an COM5", new DateTimeOffset(2026, 12, 22, 14, 30, 0, TimeSpan.Zero), "stagecheck.csv", "Fehlerspeicher nicht verglichen: keine Antwort", "0.8.0");
        Assert.Contains("Abweichung bei Ladedruck erkannt", text, StringComparison.Ordinal);
        Assert.Contains("400 hPa unter Soll", text, StringComparison.Ordinal);
        Assert.Contains("K+DCAN an COM5", text, StringComparison.Ordinal);
        Assert.Contains("Fehlerspeicher nicht verglichen", text, StringComparison.Ordinal);
        Assert.Contains("150 hPa", text, StringComparison.Ordinal);
        Assert.Contains("stagecheck.csv", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Gesunde_Fahrzeuge_loesen_mit_keiner_TestMap_einen_Fehlalarm_aus()
    {
        var problems = new ConcurrentBag<string>();
        var runs = 0;
        Parallel.ForEach(VehicleCatalog.All.Where(v => v.Engine.Turbocharged), new ParallelOptions { MaxDegreeOfParallelism = 4 }, vehicle =>
        {
            foreach (var map in TestMaps.For(vehicle).Where(m => m.Verdict != TestMapVerdict.Blocked))
            {
                Interlocked.Increment(ref runs);
                var result = Simulate(vehicle, engine => engine.Tune = map.Tune);

                // Ohne Common Rail und Direkteinspritzung bleibt nur der Ladedruck, auch das ergibt ein Urteil. Beim Diesel
                // springt der Sollwert beim Schalten, das zählt nicht als größte Abweichung. (Beim Benziner bleibt er
                // stehen und der Druck fällt wirklich kurz ab.)
                if (result.Verdict != StageVerdict.Clean || result.Events.Any(e => e.Severity != StageSeverity.Hint) ||
                    (!vehicle.Engine.IsPetrol && result.Channels.Any(c => c.Topic != StageTopic.AirMass && Math.Abs(c.WorstDeviation) > 0.15 * c.PeakSet)))
                {
                    problems.Add($"{vehicle.Id}, {map.Title}: {result.Headline} | {string.Join(" | ", result.Events)} | {string.Join(" | ", result.Channels)}");
                }
            }
        });
        Assert.True(runs > 800, $"{runs} Läufe");
        Assert.True(problems.IsEmpty, string.Join(Environment.NewLine, problems.Take(10)));
    }

    [Fact]
    public void Schwankender_Ladedruck_unter_dem_Soll_ist_eine_Abweichung()
    {
        // Pendelt um 250 hPa unter Soll: Das darf nicht dauerhaft als „baut noch auf“ durchgehen.
        var result = new Ride().Pull(9, (v, t) => v["boost_act"] = t < 1.5 ? 1100 + (700 * t) : 2230 + (70 * Math.Sin(t * 4))).Check.Finish([]);
        Assert.Equal("Abweichung bei Ladedruck erkannt", result.Headline);
    }

    [Theory]
    [InlineData(SimFault.VntVacuumLeak, StageTopic.Boost)]
    [InlineData(SimFault.ChargePipeLeak, StageTopic.Boost)]
    [InlineData(SimFault.FuelFilterClogged, StageTopic.Rail)]
    public void Defekt_am_320cd_wird_erkannt(SimFault fault, StageTopic topic)
    {
        var result = Simulate(Car, engine => engine.SetFault(fault, true));
        Assert.True(result.Verdict is StageVerdict.Deviation or StageVerdict.LimpMode, result.Headline);

        // Das Steuergerät nimmt bei einem großen Defekt selbst die Leistung zurück: Dann steht der Notlauf im Urteil.
        Assert.Contains(result.Events, e => (e.Topic == topic || e.Topic == StageTopic.LimpMode) && e.Severity == StageSeverity.Deviation);
    }

    [Fact]
    public void Aufstellen_nach_einem_Volllastlauf_setzt_keinen_Fehler()
    {
        var engine = new EngineModel(new SimulatorOptions { Vehicle = VehicleCatalog.Get("f10-m550d-xdrive"), InitialScenario = EngineScenario.Sprint, InitialCoolant = 88 }, new EngineModelTests.FrozenTime());
        engine.Advance(TimeSpan.FromSeconds(16));
        engine.PlaceAtStandstill();
        engine.Advance(TimeSpan.FromSeconds(10));
        Assert.Empty(engine.Dtc.Entries);
        Assert.False(engine.LimpMode);
    }

    [Fact]
    public void Fehlereintraege_waehrend_der_Fahrt_zaehlen_sofort_und_nur_einmal()
    {
        var check = new StageCheck(VehicleCatalog.Get("e46-320cd"));
        Assert.False(check.ReportFaults([]));
        Assert.True(check.ReportFaults(["P0299"]));
        Assert.False(check.ReportFaults(["P0299"]));
        Assert.Equal(StageSeverity.Deviation, Assert.Single(check.Events).Severity);
        var result = check.Finish(["P0299", "P0401"]);
        Assert.Equal(["Neu im Fehlerspeicher: P0299", "Neu im Fehlerspeicher: P0401"], result.Events.Select(e => e.Text));
        Assert.Equal(StageVerdict.Deviation, result.Verdict);

        // Auch ohne zweites Lesen am Ende bleibt der Eintrag im Urteil.
        var cut = new StageCheck(VehicleCatalog.Get("e46-320cd"));
        cut.ReportFaults(["P0299"]);
        Assert.Equal(StageVerdict.Deviation, cut.Finish().Verdict);
    }

    [Theory]
    [InlineData(StageTopic.Boost, 2400, 2250, true)]
    [InlineData(StageTopic.Boost, 2400, 2150, false)]
    [InlineData(StageTopic.Boost, 2400, 2650, false)]
    [InlineData(StageTopic.Rail, 1600, 1500, true)]
    [InlineData(StageTopic.Rail, 1600, 1400, false)]
    [InlineData(StageTopic.AirMass, 1000, 900, true)]
    [InlineData(StageTopic.AirMass, 1000, 800, false)]
    [InlineData(StageTopic.AirMass, 0, 0, false)]
    public void Gruener_Bereich_entspricht_den_Grenzen_der_Bewertung(StageTopic topic, double set, double actual, bool expected) =>
        Assert.Equal(expected, new StageCheck(VehicleCatalog.Get("e46-320cd")).IsOnTarget(topic, set, actual));

    /// <summary>Zwei Beschleunigungen im Motormodell, abgetastet wie über das Kabel.</summary>
    private static StageResult Simulate(VehicleSpec vehicle, Action<EngineModel> prepare)
    {
        var engine = new EngineModel(new SimulatorOptions { Vehicle = vehicle, InitialScenario = EngineScenario.Idle, InitialCoolant = 88 }, new EngineModelTests.FrozenTime());
        prepare(engine);
        var check = new StageCheck(vehicle);
        var time = 0.0;
        for (var run = 0; run < 2; run++)
        {
            engine.PlaceAtStandstill();
            Drive(2);
            engine.Scenario = EngineScenario.Sprint;
            Drive(16);
        }

        return check.Finish([]);

        void Drive(double seconds)
        {
            for (var t = 0.0; t < seconds; t += Step)
            {
                engine.Advance(TimeSpan.FromSeconds(Step));
                time += Step;
                check.Feed(new LiveSample(default, time, 0, engine.Snapshot(), new Dictionary<string, string>(), TimeSpan.FromSeconds(Step)));
            }
        }
    }
}
