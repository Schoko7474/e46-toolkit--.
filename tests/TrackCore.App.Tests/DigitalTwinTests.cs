using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using TrackCore.App.Controls;
using TrackCore.App.Rendering;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Core.Coding;
using TrackCore.Core.Tuning;
using TrackCore.Simulator;
using TrackCore.Tuning;

namespace TrackCore.App.Tests;

/// <summary>Tacho, Fehlerspeicher, Codierung am virtuellen Fahrzeug und Prüfstand – über die echte Oberfläche.</summary>
public sealed class DigitalTwinTests
{
    private static readonly SimulatorOptions Fast = new() { SimulateWireTiming = false };

    [AvaloniaFact]
    public async Task Tacho_Fahrpedal_dreht_den_Motor_hoch_und_Pruefstand_belastet_ihn()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        vm.SelectedPage = vm.Dashboard;
        Ui.Pump();
        Ui.FindView<DashboardView>(window);
        var dash = vm.Dashboard;
        Assert.Equal(9, dash.Gauges.Count);
        var rpm = dash.Gauges.Single(g => g.Measurement.Id == "rpm");
        var boost = dash.Gauges.Single(g => g.Measurement.Id == "boost_act");
        var egt = dash.Gauges.Single(g => g.Measurement.Id == "egt");
        await Ui.WaitUntilAsync(() => rpm.Value is > 600, TimeSpan.FromSeconds(5), "Leerlauf im Tacho");

        // Freies Hochdrehen (ausgekuppelt).
        dash.Pedal = 100;
        await Ui.WaitUntilAsync(() => rpm.Value is > 3500, TimeSpan.FromSeconds(8), "Hochdrehen");
        Assert.NotNull(boost.Setpoint);
        dash.Pedal = 0;
        await Ui.WaitUntilAsync(() => rpm.Value is < 1200, TimeSpan.FromSeconds(8), "zurück in den Leerlauf");

        // Volllast auf dem Prüfstand: Bremse hält 3000 1/min.
        dash.SelectedLoad = dash.LoadOptions.Single(o => o.Value == LoadMode.Dyno);
        dash.SelectedBrake = dash.BrakeOptions.Single(o => o.Value == DynoBrakeMode.Hold);
        dash.BrakeRpm = 3000;
        dash.Pedal = 100;
        await Ui.WaitUntilAsync(() => egt.Value is > 500 && boost.Value is > 2000, TimeSpan.FromSeconds(12), "Volllast");
        Assert.InRange(rpm.Value!.Value, 2800, 3200);
        Ui.Screenshot(window, "06_tacho_volllast.png");

        dash.Pedal = 0;
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public async Task Fehlerspeicher_zeigt_Reparaturhilfe_und_loescht_erst_nach_Bestaetigung()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        var scan = vm.Scan;
        vm.SelectedPage = scan;
        Ui.Pump();
        scan.Simulator.SimFaults.Single(f => f.Info.Fault == SimFault.EgrStuckOpen).IsActive = true;
        scan.Simulator.SimFaults.Single(f => f.Info.Fault == SimFault.LowBeamLeft).IsActive = true;
        await Ui.WaitAsync(TimeSpan.FromSeconds(3.5));

        await scan.ScanCommand.ExecuteAsync(null);
        var egr = scan.Faults.Single(f => f.Code == "P0402");
        Assert.NotEmpty(egr.Causes);
        Assert.True(egr.Steps.Count > 1);
        Assert.False(string.IsNullOrWhiteSpace(egr.Steps[^1].How)); // Hinweise vor dem Löschen
        Assert.Contains(scan.Faults, f => f.EcuId == "LSZ" && f.Code == "21");

        // Ein Klick auf die Kachel klappt die Fehler des Steuergeräts auf und springt hin.
        Ui.Pump();
        var dde = scan.Modules.Single(m => m.EcuId == "DDE");
        Ui.Click(window, Ui.FindView<VehicleScanView>(window).FindControl<ItemsControl>("ModuleTiles")!.ContainerFromItem(dde)!);
        Assert.True(egr.IsExpanded);
        Ui.Screenshot(window, "07_fehlerspeicher_reparaturhilfe.png");

        // Ohne Bestätigung wird nichts gelöscht; mit Bestätigung, aber Defekt noch drin, ist der Fehler sofort wieder da.
        scan.ClearModuleCommand.Execute(dde);
        Assert.True(scan.HasPendingConfirmation);
        scan.CancelConfirmCommand.Execute(null);
        Assert.Contains(vm.State.Simulator!.Engine.Dtc.Entries, e => e.Code == 0x0402);
        scan.ClearModuleCommand.Execute(dde);
        await scan.ConfirmCommand.ExecuteAsync(null);
        Assert.True(scan.MessageIsError);
        Assert.Contains("Sofort wieder da: DDE 5.0 P0402", scan.Message);
        var saved = Assert.Single(Directory.GetFiles(AppFolders.Get(AppFolders.Reports), "fehlerspeicher_*.txt"));
        Assert.Contains("P0402", await File.ReadAllTextAsync(saved, TestContext.Current.CancellationToken));

        // Repariert: jetzt bleibt der Speicher leer, der andere Fehler steht weiter da.
        scan.Simulator.RepairAll();
        await Ui.WaitAsync(TimeSpan.FromSeconds(0.5));
        scan.ClearModuleCommand.Execute(dde);
        await scan.ConfirmCommand.ExecuteAsync(null);
        Assert.False(scan.MessageIsError, scan.Message);
        Assert.True(dde.IsOk);
        Assert.Equal(["21"], scan.Faults.Select(f => f.Code));

        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public async Task Codierung_wirkt_sofort_am_virtuellen_Fahrzeug()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        var coding = vm.Coding;
        vm.SelectedPage = coding;
        Ui.Pump();
        Ui.FindView<CodingView>(window);
        await Ui.WaitUntilAsync(() => coding.HasImage && !coding.IsBusy, TimeSpan.FromSeconds(5), "Codierung gelesen");

        CodingParameterViewModel Param(string id) => coding.Ecus.SelectMany(e => e.Parameters).Single(p => p.Parameter.Id == id);
        Assert.False(Param(CodingCatalog.Ids.UsDaytimeLights).IsCoded);
        Assert.True(Param(CodingCatalog.Ids.ColdMonitoring).IsCoded);
        foreach (var id in new[] { CodingCatalog.Ids.UsDaytimeLights, CodingCatalog.Ids.AutoLock, CodingCatalog.Ids.FlashOnLock, CodingCatalog.Ids.DigitalSpeed })
        {
            Param(id).Desired = true;
        }

        Assert.Equal(4, coding.ChangeCount);
        Assert.Equal("4 Änderungen schreiben", coding.WriteText);
        await coding.WriteCommand.ExecuteAsync(null);
        Assert.False(coding.MessageIsError, coding.Message);
        Assert.Equal(0, coding.ChangeCount);
        var body = vm.State.Simulator!.Body;
        Assert.True(body.IsCoded(CodingCatalog.Ids.UsDaytimeLights));
        Assert.Equal(3, Directory.GetFiles(coding.BackupFolder, "codierung_*.json").Length);

        // US-Tagfahrlicht: Motor starten, Lichtschalter auf 0 → Abblendlicht an.
        coding.StartEngineCommand.Execute(null);
        await Ui.WaitUntilAsync(() => coding.Snapshot is { DaytimeLights: true, LowBeamLeft: true, LowBeamRight: true }, TimeSpan.FromSeconds(3), "Tagfahrlicht");

        // Verriegeln beim Anfahren.
        coding.DriveOffCommand.Execute(null);
        await Ui.WaitUntilAsync(() => coding.Snapshot is { Locked: true }, TimeSpan.FromSeconds(20), "Verriegeln beim Anfahren");
        Assert.True(coding.Snapshot!.SpeedKmh > BodyModel.AutoLockSpeedKmh);
        Assert.EndsWith("km/h", coding.Snapshot.ClusterText);

        // Ereignisse kommen getrennt vom Zustandsbild über den Dispatcher: darauf warten, nicht sofort prüfen.
        await Ui.WaitUntilAsync(() => coding.Events.Any(e => e.Text.Contains("Verriegeln beim Anfahren", StringComparison.Ordinal)), TimeSpan.FromSeconds(3), "Ereignis Verriegeln beim Anfahren");
        Ui.Screenshot(window, "08_codierung_fahrzeug.png");

        // Anhalten, aufschließen, abschließen: Blinkerquittierung.
        coding.HaltCommand.Execute(null);
        await Ui.WaitUntilAsync(() => coding.Snapshot is { SpeedKmh: < 1 }, TimeSpan.FromSeconds(25), "Stillstand");

        // Das Aufleuchten dauert nur Sekundenbruchteile: jedes Zustandsbild prüfen, nicht nur alle 50 ms eines.
        var flashed = false;
        coding.PropertyChanged += (_, e) => flashed |= e.PropertyName == nameof(coding.Snapshot) && coding.Snapshot is { IndicatorLeft: true, IndicatorRight: true };
        coding.UnlockCarCommand.Execute(null);
        coding.LockCarCommand.Execute(null);
        await Ui.WaitUntilAsync(() => flashed, TimeSpan.FromSeconds(4), "Blinkerquittierung");
        await Ui.WaitUntilAsync(() => coding.Events.Any(e => e.Text.Contains("Blinkerquittierung 1×", StringComparison.Ordinal)), TimeSpan.FromSeconds(3), "Ereignis Blinkerquittierung");

        // Backup zurück: GM5 wieder im Auslieferungszustand.
        var gm5 = coding.Ecus.Single(e => e.Ecu.Id == "GM5");
        await coding.RestoreCommand.ExecuteAsync(gm5);
        Assert.False(coding.MessageIsError, coding.Message);
        Assert.False(body.IsCoded(CodingCatalog.Ids.AutoLock));
        Assert.True(body.IsCoded(CodingCatalog.Ids.UsDaytimeLights));

        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
        Assert.Null(coding.Snapshot);
    }

    [AvaloniaFact]
    public async Task Fahrzeug_steht_bis_Losfahren_Motor_aus_rollt_aus_und_Fehlerknoepfe_landen_im_Fehlerspeicher()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        var coding = vm.Coding;
        vm.SelectedPage = coding;
        Ui.Pump();
        var view = Ui.FindView<CodingView>(window);

        // Die Seite startet den Simulator selbst – alle Knöpfe sind sofort bedienbar.
        await Ui.WaitUntilAsync(() => coding.Snapshot is not null, TimeSpan.FromSeconds(10), "Simulator läuft");
        var viewport = view.FindControl<CarViewport>("Vehicle3D")!;
        Assert.Equal(CarScene.Showroom, viewport.Scene);
        Assert.Same(E46CoupeModel.Instance, viewport.EffectiveModel);
        var faults = vm.Scan.Simulator;
        Assert.Equal(["Fehler auslösen: LMM", "Fehler: Ladedruck", "Fehler: Glühkerze"], faults.FaultTriggers.Take(3).Select(f => f.Label));
        Assert.Equal("Zufälligen M47TU-Fehler erzeugen", faults.RandomFaultTrigger.Label);
        Assert.Equal("LSZ 21", faults.FaultTriggers[^1].Code);

        // Der Codier-Tab zeigt nur noch Fahrzeug und Codierung – „Fehler einbauen“ wohnt unter „Diagnose & Fehlerspeicher“.
        Assert.Null(view.FindControl<Control>("FaultTriggerList"));
        Assert.True(viewport.IsVisible);

        // Motor läuft, Auto steht: 0 km/h, kein Rollen ohne Losfahren.
        coding.StartEngineCommand.Execute(null);
        await Ui.WaitUntilAsync(() => coding.Snapshot is { EngineRunning: true }, TimeSpan.FromSeconds(5), "Motor läuft");
        await Ui.WaitAsync(TimeSpan.FromSeconds(1.5));
        Assert.Equal(0, coding.Snapshot!.SpeedKmh);
        Assert.Equal(30, ClusterPreview.ConsumptionReading(coding.Snapshot));

        // Losfahren → Straße, Räder drehen; Motor aus während der Fahrt → rollt auf 0 aus.
        coding.DriveOffCommand.Execute(null);
        Assert.True(coding.SceneRoad);
        Ui.Pump();
        Assert.Equal(CarScene.Road, viewport.Scene);
        await Ui.WaitUntilAsync(() => coding.Snapshot is { SpeedKmh: > 20 }, TimeSpan.FromSeconds(20), "Losfahren");
        viewport.RenderNow(0.5);
        Assert.True(viewport.FramesRendered > 0);
        Ui.Screenshot(window, "08a_fahrzeug_3d_strasse.png");
        var cluster = view.FindControl<ClusterPreview>("Cluster")!;
        Assert.False(cluster.IsVisible);

        // Ein Klick im Vorschaufeld: Kombiinstrument statt 3D-Fahrzeug (gemeinsamer Platz).
        coding.TogglePreviewCommand.Execute(null);
        Ui.Pump();
        Assert.True(cluster.IsVisible);
        Assert.False(viewport.IsVisible);
        Assert.Same(coding.Snapshot, cluster.Snapshot);
        Assert.Same(ClusterStyle.E46Diesel, cluster.Style);
        Ui.Screenshot(window, "08c_kombiinstrument_seite.png");
        Ui.SnapshotControl(cluster, "08c_kombiinstrument.png");

        // Vorschau größer ziehen: Fahren & Bedienen bleibt darunter erreichbar.
        var before = view.PreviewHeight;
        view.ResizePreview(90);
        Ui.Pump();
        Assert.True(view.PreviewHeight > before, $"Vorschau {before} → {view.PreviewHeight}");
        Assert.NotNull(view.FindControl<Button>("DriveOffButton"));
        coding.TogglePreviewCommand.Execute(null);
        Ui.Pump();
        Assert.True(viewport.IsVisible);
        coding.StopEngineCommand.Execute(null);
        await Ui.WaitUntilAsync(() => coding.Snapshot is { EngineRunning: false }, TimeSpan.FromSeconds(3), "Motor aus");
        await Ui.WaitUntilAsync(() => coding.Snapshot is { SpeedKmh: < 0.5 }, TimeSpan.FromSeconds(40), "ausrollen");
        Assert.Equal(0, coding.Snapshot!.Rpm);

        // Fehler-Knöpfe unter „Diagnose & Fehlerspeicher“: Code sofort im DDE-Speicher.
        vm.SelectedPage = vm.Scan;
        Ui.Pump();
        var faultView = Ui.FindView<VehicleScanView>(window);
        Assert.True(faultView.FindControl<Control>("FaultTriggerCard")!.IsVisible);
        await faults.TriggerFaultCommand.ExecuteAsync(faults.FaultTriggers[0]);
        Assert.Equal("P0101", faults.LastTriggeredFault!.Code);
        Assert.Contains("Komplett-Fahrzeugscan starten", faults.FaultMessage, StringComparison.Ordinal);
        await faults.TriggerFaultCommand.ExecuteAsync(faults.FaultTriggers[1]);
        await faults.TriggerFaultCommand.ExecuteAsync(faults.FaultTriggers[2]);
        await faults.TriggerFaultCommand.ExecuteAsync(faults.RandomFaultTrigger);
        Assert.Equal("DDE", faults.LastTriggeredFault!.EcuId);
        Ui.Pump();
        faultView.FindControl<Control>("FaultTriggerCard")!.BringIntoView();
        Ui.Pump();
        Ui.Screenshot(window, "08b_fehler_ausloesen.png");

        await vm.Scan.ScanCommand.ExecuteAsync(null);
        var codes = vm.Scan.Faults.Select(f => f.Code).ToList();
        Assert.Contains("P0101", codes);
        Assert.Contains("P0299", codes);
        Assert.Contains("P0672", codes);

        // Reparieren und löschen.
        faults.RepairAllCommand.Execute(null);
        Assert.Empty(vm.State.Simulator!.Engine.ActiveFaults);
        vm.Scan.ClearAllCommand.Execute(null);
        await vm.Scan.ConfirmCommand.ExecuteAsync(null);
        Assert.False(vm.Scan.MessageIsError, vm.Scan.Message);
        Assert.Empty(vm.Scan.Faults);
        Assert.False(vm.Scan.CanClear);
    }

    [AvaloniaFact]
    public async Task Pruefstand_misst_die_vier_Test_Maps_und_sperrt_das_Motorschaden_File()
    {
        var (window, vm) = Ui.OpenMainWindow();
        var dyno = vm.Dyno;
        dyno.AnimateRun = false;
        vm.SelectedPage = dyno;
        Ui.Pump();
        var view = Ui.FindView<DynoView>(window);
        Assert.Equal("Noch nicht gemessen", dyno.ApprovalText);
        Assert.Equal(
            ["Original-Serie", "Claude Stage 1", "Tuner-Map Aggressiv / Stage 2", "Überzüchtetes Test-File (Motorschaden-Test)"],
            dyno.TestMapItems.Select(m => m.Title));
        Assert.Same(dyno.TestMapItems[1], dyno.SelectedMap);
        Assert.True(dyno.TestMapItems[1].IsSelected);
        Assert.Equal(4, Directory.GetFiles(AppFolders.Get(AppFolders.Maps), "m47tu_*.bin").Length);

        // Gestrichelte Serienkurve steht schon vor der ersten Messung im großen Diagramm.
        await Ui.WaitUntilAsync(() => view.StockPoints > 0, TimeSpan.FromSeconds(10), "Serienkurve");
        Assert.Equal(0, view.PlottedPoints);
        Ui.Screenshot(window, "09a_pruefstand_bereit.png");

        // Motorschaden-Test: Schaden, endgültige Sperre.
        dyno.SelectTestMapCommand.Execute(dyno.TestMapItems[3]);
        Assert.True(dyno.UsesFile);
        Assert.True(dyno.TestMapItems[3].IsSelected);
        Assert.False(dyno.TestMapItems[1].IsSelected);
        await dyno.RunCommand.ExecuteAsync(null);
        Assert.True(dyno.HasDamage);
        Assert.True(dyno.IsBlocked);
        foreach (var part in new[] { "Turbolader", "Injektoren", "Kolben" })
        {
            Assert.Contains(dyno.DamageItems, d => d.IsDamage && d.Headline.StartsWith(part, StringComparison.Ordinal));
        }

        Assert.True(vm.State.Approvals.IsBlocked(dyno.CurrentSha));
        Assert.Equal(dyno.Result!.Points.Count, view.PlottedPoints);
        Assert.InRange(dyno.Result.Points[0].Rpm, 1450, 1550);
        Assert.InRange(dyno.Result.Points[^1].Rpm, 4500, 5000);
        view.ShowCrosshair(3010);
        Assert.Matches(@"^(29|30)\d\d 1/min: Datenstand \d+ PS / \d+ Nm", view.ReadoutOf(0));
        Assert.Contains("Serie", view.ReadoutOf(0));
        Ui.Screenshot(window, "09_pruefstand_schaden.png");
        view.FindControl<Avalonia.Controls.Primitives.UniformGrid>("ChartHost")!.BringIntoView();
        Ui.Screenshot(window, "09b_pruefstand_kurven.png");

        // Stage 2: an der Grenze – besteht mit Warnungen.
        dyno.SelectTestMapCommand.Execute(dyno.TestMapItems[2]);
        Assert.False(dyno.IsBlocked);
        await dyno.RunCommand.ExecuteAsync(null);
        Assert.False(dyno.HasDamage);
        Assert.True(dyno.IsPassed);
        Assert.InRange(dyno.Result!.PeakPower.PowerPs, 195, 220);

        // Claude Stage 1: motorsicher, rund 185 PS / 400 Nm.
        dyno.SelectTestMapCommand.Execute(dyno.TestMapItems[1]);
        await dyno.RunCommand.ExecuteAsync(null);
        Assert.False(dyno.HasDamage);
        Assert.True(dyno.IsPassed);
        Assert.InRange(dyno.Result!.PeakPower.PowerPs, 178, 192);
        Assert.InRange(dyno.Result.PeakTorque.TorqueNm, 385, 410);
        Assert.StartsWith("gegenüber Serie +", dyno.ResultDelta);
        view.FindControl<Avalonia.Controls.Expander>("PowerCard")!.BringIntoView();
        Ui.Screenshot(window, "10_pruefstand_stage1.png");

        // Verändert, ohne Checksummen anzupassen: erst korrigieren, dann messen.
        var bytes = TestMaps.ClaudeStage1.BuildBin();
        bytes[SimBin.BoostOffset + 13] ^= 0x10;
        dyno.LoadFile("manipuliert.bin", bytes);
        Assert.True(dyno.UsesFile);
        Assert.Null(dyno.SelectedMap);
        Assert.True(dyno.ChecksumsWrong);
        Assert.False(dyno.RunCommand.CanExecute(null));
        dyno.CorrectChecksumsCommand.Execute(null);
        Assert.False(dyno.ChecksumsWrong);
        Assert.True(dyno.RunCommand.CanExecute(null));
        Assert.Equal("manipuliert_cs.bin", dyno.SuggestedFileName);
        Assert.Contains(dyno.DiffLines, l => l.Contains("Ladedruck-Soll", StringComparison.Ordinal));
        Assert.True(SimBin.Analyze(dyno.GetExportBytes()!).ChecksumsOk);
        Ui.Screenshot(window, "11_pruefstand_datei.png");

        // Unveränderte Test-Map als Datei geladen: wird wiedererkannt.
        dyno.LoadFile("kopie.bin", TestMaps.Stage2.BuildBin());
        Assert.Same(dyno.TestMapItems[2], dyno.SelectedMap);

        // Echtes EDC16-Abbild (1 MiB): wird erkannt und abgelehnt.
        dyno.LoadFile("echt_edc16.bin", new byte[0x100000]);
        Assert.False(dyno.RunCommand.CanExecute(null));
        Assert.Contains(dyno.Findings, f => f.IsError && f.Text.Contains("EDC16", StringComparison.Ordinal));
        dyno.UseSlidersCommand.Execute(null);
        Assert.True(dyno.RunCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Pruefstand_zeichnet_die_Kurve_waehrend_der_Messung_und_Rad_dreht_auf_der_Rolle()
    {
        var (window, vm) = Ui.OpenMainWindow();
        var dyno = vm.Dyno;
        vm.SelectedPage = dyno;
        Ui.Pump();
        var view = Ui.FindView<DynoView>(window);
        var scene = view.FindControl<CarViewport>("DynoScene")!;
        Assert.Equal(CarScene.Dyno, scene.Scene);
        Assert.Equal(0, dyno.SceneSpeedKmh);

        await dyno.RunCommand.ExecuteAsync(null);
        Assert.True(dyno.IsAnimating);
        Assert.True(dyno.IsMeasuring);
        Assert.False(dyno.HasDamage);
        var total = dyno.Result!.Points.Count;
        await Ui.WaitUntilAsync(() => dyno.RevealCount >= total / 2, TimeSpan.FromSeconds(10), "halbe Messung");
        Assert.InRange(view.PlottedPoints, 2, total - 1);
        Assert.True(dyno.SceneSpeedKmh > 40, $"{dyno.SceneSpeedKmh} km/h auf der Rolle");
        Assert.StartsWith("Messung läuft", dyno.ResultSummary, StringComparison.Ordinal);
        var angle = scene.WheelAngle;
        scene.Advance(0.5);
        Assert.NotEqual(angle, scene.WheelAngle);
        scene.RenderNow(0.5);
        Ui.Screenshot(window, "09c_pruefstand_messung_laeuft.png");

        await Ui.WaitUntilAsync(() => !dyno.IsAnimating, TimeSpan.FromSeconds(10), "Messung fertig");
        Assert.Equal(total, view.PlottedPoints);
        Assert.True(dyno.IsPassed);
        Assert.Equal(0, dyno.SceneSpeedKmh);

        // Straßen-Ansicht umschalten.
        dyno.SceneOnRoad = true;
        Ui.Pump();
        Assert.Equal(CarScene.Road, scene.Scene);
    }

    [AvaloniaFact]
    public async Task Pruefstand_live_mit_Fahrpedal_loest_Alarm_aus_und_sperrt()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        var dyno = vm.Dyno;
        vm.SelectedPage = dyno;
        Ui.Pump();
        dyno.SelectTestMapCommand.Execute(dyno.TestMapItems[3]);
        await dyno.ApplyLiveCommand.ExecuteAsync(null);
        Assert.True(dyno.LiveActive);
        Assert.Equal(dyno.CurrentTune!.Name, vm.State.Simulator!.Engine.Tune.Name);

        dyno.LiveBrakeRpm = 3000;
        dyno.LivePedal = 100;
        await Ui.WaitUntilAsync(() => dyno.LiveHasDamage, TimeSpan.FromSeconds(20), "Live-Schaden");
        Assert.Contains(dyno.LiveDamage, d => d.IsDamage);
        Assert.True(dyno.IsBlocked);
        Assert.True(vm.State.Approvals.IsBlocked(dyno.CurrentSha));
        Assert.Contains(dyno.Tiles, t => t.IsDanger);
        Ui.Screenshot(window, "12_pruefstand_live_alarm.png");

        dyno.RestoreStockLiveCommand.Execute(null);
        Assert.Same(TuneMap.Stock, vm.State.Simulator.Engine.Tune);
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }
}
