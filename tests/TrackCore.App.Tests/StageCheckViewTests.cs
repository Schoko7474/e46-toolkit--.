using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics;
using TrackCore.Simulator;
using TrackCore.Tuning;

namespace TrackCore.App.Tests;

/// <summary>Seite „Live Stage-Check“: Testfahrt, sofortige Warnung, Auswertung, Log.</summary>
public sealed class StageCheckViewTests
{
    private const double Step = 0.16;
    private static readonly SimulatorOptions Fast = new() { SimulateWireTiming = false };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Spult die Simulator-Fahrt vor; die Messungen kommen im Takt des echten Kabels.</summary>
    private static void Drive(MainWindowViewModel vm, Func<bool> until)
    {
        var page = vm.StageCheck;
        var engine = vm.State.Simulator!.Engine;
        var start = page.Points.Count * Step;
        for (var t = Step; t < 90 && page.IsRunning && !until(); t += Step)
        {
            engine.Advance(TimeSpan.FromSeconds(Step));
            page.OnSample(new LiveSample(DateTimeOffset.Now, start + t, 0, engine.Snapshot(), new Dictionary<string, string>(), TimeSpan.FromSeconds(Step)));
            page.DriveDemo();
        }
    }

    private static Task DoneAsync(StageCheckViewModel page) => Ui.WaitUntilAsync(() => page.IsDone, TimeSpan.FromSeconds(15), "Auswertung fertig");

    [AvaloniaFact]
    public async Task Saubere_Stage_bekommt_ein_klares_Urteil_mit_Log_und_Bericht()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        window.Navigate(vm.Workshop);
        vm.Workshop.OpenStageCheckCommand.Execute(null);
        Ui.Pump();
        Assert.Same(vm.StageCheck, vm.SelectedPage);
        var page = vm.StageCheck;
        var view = Ui.FindView<StageCheckView>(window);

        // Ohne Verbindung: verbinden oder im Simulator ausprobieren, die Testfahrt am Fahrzeug ist nicht wählbar.
        Assert.True(view.FindControl<Button>("ConnectButton")!.IsVisible);
        Assert.True(view.FindControl<Button>("DemoButton")!.IsVisible);
        Assert.False(view.FindControl<Button>("StartButton")!.IsVisible);
        Assert.False(page.HasCoverageNote, page.CoverageNote);

        await vm.State.EnsureSimulatorAsync(Ct);
        var stage = TestMaps.For(vm.State.Vehicle)[1];
        vm.State.Simulator!.Engine.Tune = stage.Tune;
        page.ManualFeed = true;
        await page.StartDemoCommand.ExecuteAsync(null);
        Assert.True(page.IsRunning, page.StatusText);
        Drive(vm, () => page.Points.Count > 60);
        await Task.Delay(200, Ct); // das Diagramm zeichnet während der Fahrt höchstens alle 150 ms
        Drive(vm, () => page.Points.Count > 62);
        Ui.Pump();
        Assert.Equal("Volllast", page.StatusText);
        Assert.False(page.IsAlarm);
        Assert.NotEqual("–", page.PairTiles[0].ActualText);
        Assert.True(view.ChartPoints.Boost > 40);
        Assert.Equal((false, true), (view.FindControl<Expander>("ResultBox")!.IsVisible, view.FindControl<Border>("StatusBox")!.IsVisible));
        Ui.Screenshot(window, "32_stage_check_fahrt.png");

        Drive(vm, () => false);
        await DoneAsync(page);
        Assert.Equal("Stage läuft sauber", view.FindControl<TextBlock>("VerdictText")!.Text);
        Assert.True(page.IsClean);
        Assert.All(page.Rows, r => Assert.True(r.IsOk, r.Text));
        Assert.Contains("Kein neuer Eintrag", page.FaultNote, StringComparison.Ordinal);
        Assert.Equal(0, view.BoostAlarms);
        Assert.Same(stage.Tune, vm.State.Simulator.Engine.Tune); // der eingesetzte Datenstand bleibt

        // Log und Bericht liegen nebeneinander in Dokumente\TrackCore\Logs.
        var folder = AppFolders.Get(AppFolders.Logs);
        Assert.Equal(folder, Path.GetDirectoryName(page.ReportPath));
        Assert.Equal(Path.GetFileNameWithoutExtension(page.LogPath), Path.GetFileNameWithoutExtension(page.ReportPath));
        var report = await File.ReadAllTextAsync(page.ReportPath!, Ct);
        Assert.Contains("Stage läuft sauber", report, StringComparison.Ordinal);
        Assert.Contains(stage.Tune.Name, report, StringComparison.Ordinal);
        var log = await File.ReadAllLinesAsync(page.LogPath!, Ct);
        Assert.Contains("Ladedruck Soll [hPa];Ladedruck Ist [hPa];Raildruck Soll [bar]", log[0], StringComparison.Ordinal);
        Assert.Equal(page.Points.Count + 1, log.Length);

        view.ShowCrosshair(8);
        Assert.Contains("Ladedruck Soll", view.Readout, StringComparison.Ordinal);
        window.Height = 1300;
        Ui.Pump();
        Ui.Screenshot(window, "33_stage_check_ergebnis.png");
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
        Assert.True(page.IsDone); // das Ergebnis bleibt nach dem Trennen stehen
    }

    [AvaloniaFact]
    public async Task Defekter_Lader_warnt_sofort_und_steht_im_Urteil()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        window.Navigate(vm.StageCheck);
        Ui.Pump();
        var page = vm.StageCheck;
        var view = Ui.FindView<StageCheckView>(window);
        await vm.State.EnsureSimulatorAsync(Ct);
        vm.State.Simulator!.Engine.SetFault(SimFault.VntVacuumLeak, true);
        page.ManualFeed = true;
        await page.StartDemoCommand.ExecuteAsync(null);
        Drive(vm, () => page.IsAlarm);
        Assert.Equal("Vom Gas gehen", page.StatusText);
        Assert.True(page.HasEvents);
        Drive(vm, () => false);
        await DoneAsync(page);
        Ui.Pump();
        Assert.True(page.IsDeviation, page.Headline);
        Assert.DoesNotContain(page.Rows, r => r.IsOk && r.Name != "Kühlmittel");
        Assert.True(view.BoostAlarms > 0);
        Assert.Contains("P0299", page.FaultNote, StringComparison.Ordinal);
        Assert.Contains(page.Result!.Events, e => e.Topic == StageTopic.Faults);
        Assert.True(view.FindControl<Expander>("EventBox")!.IsVisible);
        Assert.Contains("P0299", await File.ReadAllTextAsync(page.ReportPath!, Ct), StringComparison.Ordinal);
        window.Height = 1300;
        Ui.Pump();
        Ui.Screenshot(window, "34_stage_check_abweichung.png");

        // Zweite Fahrt beginnt leer: Der alte Fehlercode ist nicht mehr neu.
        await page.StartDemoCommand.ExecuteAsync(null);
        Assert.True(page.IsRunning);
        Assert.Empty(page.Points);
        Assert.False(page.HasEvents);
        await page.StopCommand.ExecuteAsync(null);
        Assert.Equal(StageVerdict.NotAssessable, page.Result!.Verdict);
        Assert.False(page.IsClean);
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public async Task Neuer_Fehlereintrag_schlaegt_noch_waehrend_der_Fahrt_Alarm()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        window.Navigate(vm.StageCheck);
        Ui.Pump();
        var page = vm.StageCheck;
        await vm.State.EnsureSimulatorAsync(Ct);
        page.ManualFeed = true;
        await page.StartDemoCommand.ExecuteAsync(null);
        await page.PollFaultsAsync(0);
        Assert.False(page.IsAlarm);
        Assert.False(page.HasNewFaults);
        var before = page.FaultStatus;

        // Unter Volllast wird nicht gelesen, nach dem Ende der Beschleunigung von selbst.
        vm.State.Simulator!.Engine.SetFault(SimFault.VntVacuumLeak, true);
        Drive(vm, () => page.StatusText == "Volllast");
        await Task.Delay(100, Ct);
        Ui.Pump();
        Assert.Equal(before, page.FaultStatus);
        for (var i = 0; i < 600 && page.IsRunning && !page.HasNewFaults; i++)
        {
            var count = page.Points.Count;
            Drive(vm, () => page.Points.Count > count);
            await Task.Delay(5, Ct);
            Ui.Pump();
        }

        Assert.True(page.IsRunning);
        Assert.True(page.IsAlarm);
        Assert.Equal("Vom Gas gehen", page.StatusText);
        Assert.Contains("P0299", page.StatusDetail, StringComparison.Ordinal);
        Assert.Contains(page.StageEvents, e => e.Topic == StageTopic.Faults);
        Ui.Screenshot(window, "35_stage_check_fehlereintrag.png");

        // Weiter Gas zu geben löscht die Warnung nicht, und am Ende steht der Eintrag nur einmal im Bericht.
        await page.StopCommand.ExecuteAsync(null);
        Assert.True(page.IsDeviation);
        Assert.Single(page.Result!.Events, e => e.Topic == StageTopic.Faults && e.Text.Contains("P0299", StringComparison.Ordinal));
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public async Task Trennen_waehrend_der_Fahrt_wertet_das_Gemessene_aus()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        window.Navigate(vm.StageCheck);
        Ui.Pump();
        var page = vm.StageCheck;
        await page.StartDemoCommand.ExecuteAsync(null); // startet den Simulator selbst, Messwerte über die gemeinsame Abfrage
        await Ui.WaitUntilAsync(() => page.Points.Count > 5, TimeSpan.FromSeconds(15), "Messwerte kommen an");

        // Ein Seitenwechsel beendet die Aufzeichnung nicht.
        window.Navigate(vm.LiveData);
        var before = page.Points.Count;
        await Ui.WaitUntilAsync(() => page.Points.Count > before + 3, TimeSpan.FromSeconds(15), "Aufzeichnung läuft weiter");
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
        Assert.True(page.IsDone);
        Assert.Equal(StageVerdict.NotAssessable, page.Result!.Verdict);
        Assert.Contains("nicht verglichen", page.FaultNote, StringComparison.Ordinal);
        Assert.True(File.Exists(page.ReportPath));
        Assert.True(page.ShowConnect);
        Assert.False(vm.State.Hub.IsRunning);

        // Fahrzeug ohne Tuning-Freigabe: keine Seite Stage-Check, der Wechsel mitten auf der Seite ist harmlos.
        window.Navigate(vm.StageCheck);
        await vm.SwitchVehicleAsync(VehicleCatalog.All.First(v => !v.TuningUnlocked));
        Ui.Pump();
        Assert.IsType<TuningLockedViewModel>(vm.SelectedPage);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Sauger_zeigt_nur_die_Groessen_die_es_gibt(bool directInjection)
    {
        var vehicle = VehicleCatalog.All.First(v => v.TuningUnlocked && !v.Engine.Turbocharged && (v.Engine.Injection == InjectionSystem.GasolineDirect) == directInjection);
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.SwitchVehicleAsync(vehicle);
        Ui.Pump();
        window.Navigate(vm.StageCheck);
        Ui.Pump();
        var page = vm.StageCheck;
        var view = Ui.FindView<StageCheckView>(window);
        Assert.False(page.HasBoost);
        Assert.False(view.FindControl<ContentControl>("BoostHost")!.IsVisible);
        Assert.Equal(directInjection, page.HasRail);
        page.ManualFeed = true;
        await page.StartDemoCommand.ExecuteAsync(null);
        Drive(vm, () => false);
        await DoneAsync(page);
        Assert.DoesNotContain(page.Result!.Events, e => e.Severity != StageSeverity.Hint);

        // Mit Direkteinspritzung gibt es einen Raildruck zu prüfen, ohne sie bleibt das Urteil ausdrücklich offen.
        Assert.Equal(directInjection ? StageVerdict.Clean : StageVerdict.NotAssessable, page.Result.Verdict);
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }
}
