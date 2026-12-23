using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Simulator;

namespace TrackCore.App.Tests;

/// <summary>Seitenwechsel und Dauerbetrieb: Keine Seite darf nach einiger Zeit „hängen“.</summary>
public sealed class StabilityTests
{
    private static readonly SimulatorOptions Fast = new() { SimulateWireTiming = false };

    /// <summary>
    /// Fehlerbild aus 0.2.0: Nach dem ersten Verlassen des Tachos schrieben die (versteckten)
    /// Auswahllisten der Rundinstrumente null zurück. Danach warf das Aktivieren der Seite eine
    /// NullReferenceException und der Tab ließ sich nicht mehr anklicken.
    /// </summary>
    [AvaloniaFact]
    public async Task Tacho_bleibt_nach_vielen_Seitenwechseln_erreichbar()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        var others = new PageViewModel[] { vm.Coding, vm.LiveData, vm.Dyno, vm.Faults, vm.Service, vm.Trace, vm.Connection };

        for (var round = 0; round < 6; round++)
        {
            // Wie ein Mausklick in der Navigation: über die Auswahl der Liste, nicht direkt am ViewModel.
            window.Navigate(vm.Dashboard);
            Ui.Pump();
            Assert.Same(vm.Dashboard, vm.SelectedPage);
            Assert.True(vm.Dashboard.IsActive);
            Assert.Same(vm.Dashboard, window.GetPageHost().Content);
            Ui.FindView<DashboardView>(window);
            Assert.All(vm.Dashboard.Gauges, g =>
            {
                Assert.NotNull(g.Measurement);
                Assert.NotNull(g.SetpointOption);
            });
            await Ui.WaitUntilAsync(() => vm.Dashboard.Gauges[0].Value is > 0, TimeSpan.FromSeconds(5), $"Drehzahl im Tacho (Runde {round})");

            window.Navigate(others[round % others.Length]);
            Ui.Pump();
            await Ui.WaitAsync(TimeSpan.FromMilliseconds(150));
            Assert.False(vm.Dashboard.IsActive);
        }

        // Bearbeiten-Modus erzeugt die Einstell-Elemente erst bei Bedarf und behält die Auswahl.
        window.Navigate(vm.Dashboard);
        Ui.Pump();
        vm.Dashboard.ToggleEditingCommand.Execute(null);
        Ui.Pump();
        Assert.All(vm.Dashboard.Gauges, g => Assert.Same(g, g.Editor));
        var rpm = vm.Dashboard.Gauges[0].Measurement;
        window.Navigate(vm.Coding);
        Ui.Pump();
        window.Navigate(vm.Dashboard);
        Ui.Pump();
        Assert.Same(rpm, vm.Dashboard.Gauges[0].Measurement);
        vm.Dashboard.ToggleEditingCommand.Execute(null);
        Assert.All(vm.Dashboard.Gauges, g => Assert.Null(g.Editor));

        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public void Null_aus_der_Oberflaeche_ueberschreibt_die_Anzeige_nicht()
    {
        var (_, vm) = Ui.OpenMainWindow(Fast);
        var gauge = vm.Dashboard.Gauges[0];
        var before = gauge.Measurement;
        gauge.Measurement = null!;
        gauge.SetpointOption = null!;
        Assert.Same(before, gauge.Measurement);
        Assert.NotNull(gauge.SetpointOption);
        Assert.NotEmpty(gauge.RequiredIds);
    }
}
