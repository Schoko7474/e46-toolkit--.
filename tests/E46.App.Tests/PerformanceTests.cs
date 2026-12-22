using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using E46.App.Controls;
using E46.App.ViewModels;
using E46.App.Views;
using E46.Core.Vehicles;
using E46.Simulator;
using E46.Tuning;

namespace E46.App.Tests;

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
