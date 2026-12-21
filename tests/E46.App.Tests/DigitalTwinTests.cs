using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using E46.App.Services;
using E46.App.ViewModels;
using E46.App.Views;
using E46.Core.Coding;
using E46.Core.Tuning;
using E46.Simulator;
using E46.Tuning;

namespace E46.App.Tests;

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
        vm.SelectedPage = vm.Faults;
        Ui.Pump();
        var faults = vm.Faults;
        faults.SimFaults.Single(f => f.Info.Fault == SimFault.EgrStuckOpen).IsActive = true;
        faults.SimFaults.Single(f => f.Info.Fault == SimFault.LowBeamLeft).IsActive = true;
        await Ui.WaitAsync(TimeSpan.FromSeconds(3.5));

        await faults.ReadAllCommand.ExecuteAsync(null);
        var entries = faults.Groups.SelectMany(g => g.Entries).ToList();
        var egr = entries.Single(e => e.Code == "P0402");
        Assert.NotEmpty(egr.Causes);
        Assert.NotEmpty(egr.Steps);
        Assert.NotEmpty(egr.BeforeClear);
        Assert.Contains(entries, e => e.EcuId == "LSZ" && e.Code == "21");
        faults.SelectEntry(egr);
        Ui.Pump();
        Ui.Screenshot(window, "07_fehlerspeicher_reparaturhilfe.png");

        // Löschen ohne Bestätigung geht nicht; mit Bestätigung, aber Defekt noch drin: Fehler kommt sofort wieder.
        var dde = faults.Groups.Single(g => g.Id == "DDE");
        faults.RequestClear(dde);
        Assert.False(faults.ConfirmClearCommand.CanExecute(null));
        faults.ConfirmRepaired = true;
        faults.ConfirmNoted = true;
        await faults.ConfirmClearCommand.ExecuteAsync(null);
        Assert.Null(faults.ErrorMessage);
        Assert.True(faults.ClearResultIsBad);
        Assert.Contains("P0402", faults.ClearResult);

        // Repariert: jetzt bleibt der Speicher leer.
        faults.RepairAll();
        await Ui.WaitAsync(TimeSpan.FromSeconds(0.5));
        faults.RequestClear(dde);
        faults.ConfirmRepaired = true;
        faults.ConfirmNoted = true;
        await faults.ConfirmClearCommand.ExecuteAsync(null);
        Assert.False(faults.ClearResultIsBad, faults.ClearResult);
        Assert.DoesNotContain(dde.Entries, e => e.Code == "P0402");
        Assert.NotEmpty(Directory.GetFiles(AppFolders.Get("Berichte")));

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
        Assert.Contains(coding.Events, e => e.Text.Contains("Verriegeln beim Anfahren", StringComparison.Ordinal));
        Ui.Screenshot(window, "08_codierung_fahrzeug.png");

        // Anhalten, aufschließen, abschließen: Blinkerquittierung.
        coding.HaltCommand.Execute(null);
        await Ui.WaitUntilAsync(() => coding.Snapshot is { SpeedKmh: < 1 }, TimeSpan.FromSeconds(25), "Stillstand");
        coding.UnlockCarCommand.Execute(null);
        coding.LockCarCommand.Execute(null);
        await Ui.WaitUntilAsync(() => coding.Snapshot is { IndicatorLeft: true, IndicatorRight: true }, TimeSpan.FromSeconds(2), "Blinkerquittierung");
        Assert.Contains(coding.Events, e => e.Text.Contains("Blinkerquittierung 1×", StringComparison.Ordinal));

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
    public async Task Pruefstand_sperrt_zu_aggressiven_Datenstand_und_laesst_Stage1_durch()
    {
        var (window, vm) = Ui.OpenMainWindow();
        var dyno = vm.Dyno;
        vm.SelectedPage = dyno;
        Ui.Pump();
        var view = Ui.FindView<DynoView>(window);
        Assert.Equal("NOCH NICHT GEMESSEN", dyno.ApprovalText);

        dyno.SelectedPreset = dyno.Presets[2];
        await dyno.RunCommand.ExecuteAsync(null);
        Assert.True(dyno.HasDamage);
        Assert.True(dyno.IsBlocked);
        foreach (var part in new[] { "Turbolader", "Injektoren", "Kolben" })
        {
            Assert.Contains(dyno.DamageItems, d => d.IsDamage && d.Headline.StartsWith(part, StringComparison.Ordinal));
        }

        Assert.True(vm.State.Approvals.IsBlocked(dyno.CurrentSha));
        Assert.Equal(14, view.PlottedPoints);
        view.ShowCrosshair(3010);
        Assert.StartsWith("3000 1/min: Datenstand", view.ReadoutOf(0));
        Assert.Contains("Serie", view.ReadoutOf(0));
        Ui.Screenshot(window, "09_pruefstand_schaden.png");
        view.FindControl<Avalonia.Controls.Primitives.UniformGrid>("ChartHost")!.BringIntoView();
        Ui.Screenshot(window, "09b_pruefstand_kurven.png");

        dyno.SelectedPreset = dyno.Presets[1];
        Assert.False(dyno.IsBlocked);
        await dyno.RunCommand.ExecuteAsync(null);
        Assert.False(dyno.HasDamage);
        Assert.True(dyno.IsPassed);
        Assert.StartsWith("gegenüber Serie +", dyno.ResultDelta);
        Ui.Screenshot(window, "10_pruefstand_stage1.png");

        // Verändert, ohne Checksummen anzupassen: erst korrigieren, dann messen.
        var bytes = SimBin.Build(TunePresets.Stage1);
        bytes[SimBin.BoostOffset + 13] ^= 0x10;
        dyno.LoadFile("manipuliert.bin", bytes);
        Assert.True(dyno.UsesFile);
        Assert.True(dyno.ChecksumsWrong);
        Assert.False(dyno.RunCommand.CanExecute(null));
        dyno.CorrectChecksumsCommand.Execute(null);
        Assert.False(dyno.ChecksumsWrong);
        Assert.True(dyno.RunCommand.CanExecute(null));
        Assert.Equal("manipuliert_cs.bin", dyno.SuggestedFileName);
        Assert.Contains(dyno.DiffLines, l => l.Contains("Ladedruck-Soll", StringComparison.Ordinal));
        Assert.True(SimBin.Analyze(dyno.GetExportBytes()!).ChecksumsOk);
        Ui.Screenshot(window, "11_pruefstand_datei.png");

        // Echtes EDC16-Abbild (1 MiB): wird erkannt und abgelehnt.
        dyno.LoadFile("echt_edc16.bin", new byte[0x100000]);
        Assert.False(dyno.RunCommand.CanExecute(null));
        Assert.Contains(dyno.Findings, f => f.IsError && f.Text.Contains("EDC16", StringComparison.Ordinal));
        dyno.UseSlidersCommand.Execute(null);
        Assert.True(dyno.RunCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Pruefstand_live_mit_Fahrpedal_loest_Alarm_aus_und_sperrt()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        var dyno = vm.Dyno;
        vm.SelectedPage = dyno;
        Ui.Pump();
        dyno.SelectedPreset = dyno.Presets[2];
        dyno.ApplyLiveCommand.Execute(null);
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
