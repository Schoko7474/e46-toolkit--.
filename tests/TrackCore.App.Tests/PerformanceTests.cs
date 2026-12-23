using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using TrackCore.App.Controls;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Core.Vehicles;
using TrackCore.Simulator;
using TrackCore.Tuning;

namespace TrackCore.App.Tests;

/// <summary>Seite „Performance-Timer“: Lauf, Zeiten, Vergleich, Abbruch.</summary>
public sealed class PerformanceTests
{
    private static readonly SimulatorOptions Fast = new() { SimulateWireTiming = false };

    /// <summary>Simulationszeit in kleinen Schritten vorspulen, bis der Lauf vorbei ist.</summary>
    private static void Drive(MainWindowViewModel vm, double untilKmh = double.MaxValue, double maxSeconds = 100)
    {
        var engine = vm.State.Simulator!.Engine;
        for (var t = 0.0; t < maxSeconds && vm.Performance.IsBusy && vm.Performance.SpeedKmh < untilKmh; t += 0.05)
        {
            engine.Advance(TimeSpan.FromSeconds(0.05));
            vm.Performance.Step();
        }
    }

    [AvaloniaFact]
    public async Task Hardware_Setup_gilt_fuer_Pruefstand_und_Timer_und_zaehlt_nicht_fuer_die_Freigabe()
    {
        var (window, vm) = Ui.OpenMainWindow(new SimulatorOptions { SimulateWireTiming = false });
        await vm.SwitchVehicleAsync(VehicleCatalog.Get("e91-318d"));
        Ui.Pump();
        window.Navigate(vm.Dyno);
        Ui.Pump();
        var dyno = vm.Dyno;
        dyno.AnimateRun = false;
        Assert.True(dyno.Hardware is { HasDownpipe: true, HasEgr: true, HasSwirlFlaps: true, HasSpeedLimiter: false, IsModified: false });
        dyno.Hardware.Downpipe = true;
        dyno.Hardware.EgrClosed = true;
        await dyno.RunCommand.ExecuteAsync(null);
        Assert.True(dyno.Result!.PeakPower.PowerPs > 0);
        Assert.False(dyno.IsPassed);
        Assert.False(dyno.IsBlocked);
        Assert.Null(vm.State.Approvals.Get(dyno.CurrentSha));
        Assert.Contains("Downpipe, AGR verschlossen", dyno.HardwareNote, StringComparison.Ordinal);
        Assert.Contains("km/h", dyno.TopSpeedText, StringComparison.Ordinal);
        window.Height = 1500;
        Ui.Pump();
        Ui.Screenshot(window, "25_hardware_setup.png");

        // Dasselbe Setup im Performance-Timer, mit der unveränderten Serie als Bezug.
        window.Navigate(vm.Performance);
        Ui.Pump();
        var performance = vm.Performance;
        await performance.ComparisonReady;
        Assert.True(performance.Hardware.Downpipe);
        Assert.Equal("Serie ohne Umbau", performance.Comparison[0].Name);
        Assert.Contains("Downpipe", performance.ComparisonNote, StringComparison.Ordinal);
        Assert.NotEqual(performance.Comparison[0].ZeroTo100, performance.Comparison[1].ZeroTo100);
        Ui.Pump();
        Ui.Screenshot(window, "26_timer_hardware.png");

        // Der laufende Simulator übernimmt das Setup, „Zurück auf Serie“ hebt es überall auf.
        Assert.True(await vm.State.EnsureSimulatorAsync(TestContext.Current.CancellationToken));
        Assert.True(vm.State.Simulator!.Engine.Hardware.Downpipe);
        performance.Hardware.ResetCommand.Execute(null);
        Assert.True(vm.State.Simulator.Engine.Hardware.IsStock);
        await performance.ComparisonReady;
        Assert.Equal(performance.MapItems.Count, performance.Comparison.Count);

        // Ohne Umbauten zählt die Messung wieder für die Freigabe.
        window.Navigate(vm.Dyno);
        Ui.Pump();
        await dyno.RunCommand.ExecuteAsync(null);
        Assert.True(dyno.IsPassed);
        Assert.False(dyno.HasHardwareNote);
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public async Task Lauf_misst_die_Zeiten_und_stellt_den_Datenstand_wieder_her()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        window.Navigate(vm.Performance);
        Ui.Pump();
        var view = Ui.FindView<PerformanceView>(window);
        var perf = vm.Performance;
        await perf.ComparisonReady;
        Ui.Pump();

        // Vergleich ist sofort da, die Motorschaden-Map wird nicht angeboten.
        Assert.Equal(3, perf.MapItems.Count);
        Assert.DoesNotContain(perf.MapItems, m => m.IsDamaging);
        Assert.Equal(3, perf.Comparison.Count);
        Assert.True(view.CurvePoints > 100);
        Assert.Equal(0, view.StockPoints); // Serie gewählt: keine doppelte Kurve

        perf.SelectMapCommand.Execute(perf.MapItems[1]);
        Assert.True(view.StockPoints > 100);
        view.ShowCrosshair(8);
        Assert.Contains("Serie", view.Readout, StringComparison.Ordinal);

        // Start startet den Simulator selbst; während des Laufs fährt der gewählte Datenstand.
        await perf.StartRunCommand.ExecuteAsync(null);
        Assert.True(vm.State.IsSimulation);
        var engine = vm.State.Simulator!.Engine;
        Assert.True(perf.IsBusy);
        Assert.False(perf.StartRunCommand.CanExecute(null));
        Assert.Same(perf.MapItems[1].Map.Tune, engine.Tune);
        perf.SelectMapCommand.Execute(perf.MapItems[2]);
        Assert.Same(perf.MapItems[1], perf.SelectedMap); // Auswahl ist während des Laufs gesperrt

        Drive(vm, untilKmh: 140);
        Assert.Equal(PerformancePhase.Running, perf.Phase);
        var tile = perf.Tiles.Single(t => t.Id == PerformanceTimer.ZeroTo100.Id);
        Assert.True(tile.IsDone);
        Assert.True(tile.IsFaster, tile.DifferenceText);
        Assert.False(perf.Tiles.Single(t => t.Id == PerformanceTimer.Rolling100To200.Id).IsDone);
        view.FindControl<CarViewport>("PerformanceScene")!.RenderNow(0.5);
        Ui.Pump();
        Ui.Screenshot(window, "17_performance_lauf.png");

        Drive(vm);
        Assert.Equal(PerformancePhase.Braking, perf.Phase);
        Assert.Same(vm.State.Vehicle.StockTune, engine.Tune);
        Assert.All(perf.Tiles, t => Assert.True(t.IsDone, t.Label));

        // Der gefahrene Lauf stimmt mit der Berechnung desselben Datenstands überein.
        var computed = PerformanceRunner.Run(vm.State.Vehicle, perf.MapItems[1].Map.Tune, cancellationToken: TestContext.Current.CancellationToken).Evaluate(false);
        Assert.Equal(computed["0-100"]!.Value, perf.LastResult!["0-100"]!.Value, 0.25);
        Assert.Equal(computed["100-200"]!.Value, perf.LastResult["100-200"]!.Value, 0.6);
        Assert.Single(perf.Runs);
        Assert.True(perf.CurveIsDriven);

        // Rollout wirkt nachträglich auf den gefahrenen Lauf.
        var before = perf.LastResult["0-100"]!.Value;
        perf.UseRollout = true;
        Assert.True(perf.LastResult!["0-100"] < before);
        perf.UseRollout = false;

        // Ausrollen bis zum Stand.
        for (var t = 0.0; t < 60 && perf.Phase == PerformancePhase.Braking; t += 0.25)
        {
            engine.Advance(TimeSpan.FromSeconds(0.25));
            perf.Step();
        }

        Assert.Equal(PerformancePhase.Idle, perf.Phase);
        window.Height = 1240;
        Ui.Pump();
        Ui.Screenshot(window, "18_performance_ergebnis.png");
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public async Task Abbruch_Seitenwechsel_und_Trennen_beenden_den_Lauf_sauber()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        window.Navigate(vm.Performance);
        Ui.Pump();
        var perf = vm.Performance;
        perf.SelectMapCommand.Execute(perf.MapItems[2]);
        perf.TargetIs100 = true;

        await perf.StartRunCommand.ExecuteAsync(null);
        var engine = vm.State.Simulator!.Engine;
        Drive(vm, untilKmh: 60);
        perf.StopRunCommand.Execute(null);
        Assert.False(perf.IsBusy);
        Assert.Same(vm.State.Vehicle.StockTune, engine.Tune);
        Assert.Contains("abgebrochen", Assert.Single(perf.Runs).Detail, StringComparison.Ordinal);

        // Neuer Start mitten im Bremsen stellt das Fahrzeug wieder auf; Seitenwechsel beendet den Lauf.
        await perf.StartRunCommand.ExecuteAsync(null);
        Assert.True(perf.SpeedKmh < 1);
        Drive(vm, untilKmh: 40);
        window.Navigate(vm.Dashboard);
        Ui.Pump();
        Assert.Equal(PerformancePhase.Idle, perf.Phase);
        Assert.Same(vm.State.Vehicle.StockTune, engine.Tune);
        Assert.NotEqual(EngineScenario.Sprint, engine.Scenario);

        // Trennen während des Laufs.
        window.Navigate(vm.Performance);
        await perf.StartRunCommand.ExecuteAsync(null);
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
        Assert.Equal(PerformancePhase.Idle, perf.Phase);
        Assert.Contains("getrennt", perf.Message, StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData("e90-335i")]
    [InlineData("golf4-19tdi-arl")]
    public async Task Timer_laeuft_mit_den_neuen_Fahrzeugen(string id)
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.SwitchVehicleAsync(VehicleCatalog.Get(id));
        Ui.Pump();
        window.Navigate(vm.Performance);
        Ui.Pump();
        await vm.Performance.ComparisonReady;
        vm.Performance.TargetIs100 = true;
        await vm.Performance.StartRunCommand.ExecuteAsync(null);
        Drive(vm);
        Assert.InRange(vm.Performance.LastResult!["0-100"]!.Value, 5.4, 10.8);
        Assert.Equal(PerformancePhase.Braking, vm.Performance.Phase);
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }
}
