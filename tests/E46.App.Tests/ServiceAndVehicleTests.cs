using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using E46.App.Controls;
using E46.App.ViewModels;
using E46.App.Views;
using E46.Core.Vehicles;
using E46.Diagnostics;
using E46.Simulator;

namespace E46.App.Tests;

/// <summary>Neuer Tab „Service &amp; Check“ und der Fahrzeugwechsel (E46 320cd / E91 318d / F06 640d).</summary>
public sealed class ServiceAndVehicleTests
{
    private static readonly SimulatorOptions Fast = new() { SimulateWireTiming = false };

    [AvaloniaFact]
    public async Task Gebrauchtwagen_Check_entlarvt_zurueckgedrehten_Tacho()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        window.Navigate(vm.Service);
        Ui.Pump();
        var view = Ui.FindView<ServiceView>(window);
        var service = vm.Service;
        Assert.Contains("SIA", service.ServiceSystemText, StringComparison.Ordinal);
        Assert.False(service.HasDpf);
        Assert.False(service.HasIbs);

        // Ohne Verbindung startet der Abgleich den Simulator selbst.
        await service.RunCheckCommand.ExecuteAsync(null);
        Assert.True(vm.State.IsSimulation);
        Assert.Equal(CheckVerdict.Ok, service.OdometerVerdict);
        Assert.Equal(CheckVerdict.Ok, service.VinVerdict);
        Assert.Equal(5, service.OdometerRows.Count);
        Assert.Contains(service.OdometerRows, r => r.Label == "EGS" && !r.HasValue);

        service.SelectedScenario = service.Scenarios.Single(s => s.Scenario == ManipulationScenario.ClusterRolledBack);
        await service.ApplyScenarioCommand.ExecuteAsync(null);
        Assert.Equal(CheckVerdict.Alarm, service.OdometerVerdict);
        Assert.True(service.OdometerAlarm);
        Assert.Contains(service.OdometerRows, r => r.Label == "KOMBI" && r.IsDeviating);
        Assert.True(service.MessageIsError);

        // Wartungsanzeige: Zurücksetzen erst nach Bestätigung.
        await service.ReadServiceCommand.ExecuteAsync(null);
        Assert.Equal(3, service.ServiceItems.Count);
        var oil = service.ServiceItems.Single(i => i.Item == E46.Core.Service.ServiceItem.EngineOil);
        service.ResetServiceCommand.Execute(oil);
        Assert.True(service.HasPendingConfirmation);
        Assert.True(view.FindControl<Border>("ConfirmBanner")!.IsVisible);
        service.CancelConfirmCommand.Execute(null);
        Assert.False(service.HasPendingConfirmation);
        Assert.Equal(oil.Percent, service.ServiceItems.Single(i => i.Item == E46.Core.Service.ServiceItem.EngineOil).Percent);

        service.ResetServiceCommand.Execute(oil);
        await service.ConfirmCommand.ExecuteAsync(null);
        Assert.False(service.MessageIsError, service.Message);
        Assert.Equal(100, service.ServiceItems.Single(i => i.Item == E46.Core.Service.ServiceItem.EngineOil).Percent);
        Ui.Pump();
        Ui.Screenshot(window, "14_service_check.png");

        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public async Task Fahrzeugwechsel_laedt_Profil_Steuergeraete_und_Kennlinien_neu()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        Assert.Equal(VehicleCatalog.Default, vm.SelectedVehicle);
        var selector = window.FindControl<ComboBox>("VehicleSelector")!;
        Assert.Equal(3, selector.ItemCount);
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        window.Navigate(vm.Dyno);
        Ui.Pump();
        var oldDyno = vm.Dyno;

        // Auswahl in der Kopfzeile: E91 318d. Der Simulator startet mit dem neuen Fahrzeug neu.
        var e91 = VehicleCatalog.Get("e91-318d");
        selector.SelectedItem = e91;
        await Ui.WaitUntilAsync(() => vm.State.Vehicle == e91 && vm.State.IsSimulation, TimeSpan.FromSeconds(10), "Fahrzeugwechsel");
        Assert.NotSame(oldDyno, vm.Dyno);
        Assert.Same(vm.Dyno, vm.SelectedPage); // die Seite bleibt dieselbe
        Assert.Equal("e91-n47", vm.State.Profile.Id);
        Assert.Contains("318d", vm.State.Simulator!.Name, StringComparison.Ordinal);
        Assert.Equal(e91, vm.State.Simulator.Engine.Vehicle);
        Assert.Same(e91, vm.Dyno.Vehicle);
        Assert.All(vm.Dyno.TestMapItems, m => Assert.StartsWith("n47_", m.FileName, StringComparison.Ordinal));
        Assert.Contains(vm.State.Profile.Measurements, m => m.Id == "dpf_soot");
        Assert.Same(ClusterStyle.E9xDiesel, vm.Coding.ClusterStyle);
        Assert.Contains("CBS", vm.Service.ServiceSystemText, StringComparison.Ordinal);
        Ui.Pump();

        // Die neue Prüfstandsseite zeigt die 3D-Szene (erstes Bild nach dem Wechsel).
        var scene = Ui.FindView<DynoView>(window).FindControl<CarViewport>("DynoScene")!;
        scene.RenderNow(0.5);
        Assert.True(scene.FramesRendered > 0);
        Ui.Pump();
        Ui.Screenshot(window, "15_fahrzeug_e91.png");

        // Scan findet die Steuergeräte des E91 (Rollen-IDs, Kurznamen JBE/FRM2/CAS3).
        window.Navigate(vm.Connection);
        Ui.Pump();
        await vm.Connection.ScanCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => vm.Connection.Results.Count == vm.State.Profile.Ecus.Count, TimeSpan.FromSeconds(10), "Scan E91");
        Assert.All(vm.Connection.Results, r => Assert.True(r.Reachable, r.Name));

        // DPF-Regeneration: kalt abgelehnt (mit Vorbedingungen), betriebswarm angenommen.
        window.Navigate(vm.Service);
        Ui.Pump();
        var service = vm.Service;
        Assert.True(service.HasDpf);
        await service.SimStartEngineCommand.ExecuteAsync(null);
        await service.SimLoadSootCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => service.DpfSoot != "–" && service.Preconditions.Count == 5, TimeSpan.FromSeconds(5), "DPF-Werte");
        if (vm.State.Simulator.Engine.CoolantTemperature <= EngineModel.DpfMinCoolant)
        {
            service.RequestRegenerationCommand.Execute(null);
            await service.ConfirmCommand.ExecuteAsync(null);
            Assert.True(service.MessageIsError);
            Assert.Contains("Kühlmittel", service.Message, StringComparison.Ordinal);
        }

        await service.SimWarmUpCommand.ExecuteAsync(null);
        service.RequestRegenerationCommand.Execute(null);
        await service.ConfirmCommand.ExecuteAsync(null);
        Assert.False(service.MessageIsError, service.Message);
        await Ui.WaitUntilAsync(() => service.DpfRegenerating, TimeSpan.FromSeconds(5), "Regeneration angezeigt");

        // Batterie registrieren (IBS beim E91).
        Assert.True(service.HasIbs);
        service.SelectedCapacity = 90;
        service.SelectedBatteryType = service.BatteryTypes.Single(t => t.Type == BatteryType.Agm);
        service.RegisterBatteryCommand.Execute(null);
        await service.ConfirmCommand.ExecuteAsync(null);
        Assert.False(service.MessageIsError, service.Message);
        Assert.StartsWith("Registriert: 90 Ah AGM", service.BatteryStatus, StringComparison.Ordinal);
        Ui.Pump();
        Ui.Screenshot(window, "14b_service_dpf_e91.png");

        // F06 640d: Automatik, Biturbo, eigenes Kombi.
        await vm.SwitchVehicleAsync(VehicleCatalog.Get("f06-640d"));
        Assert.Equal("f06-n57", vm.State.Profile.Id);
        Assert.Contains(vm.State.Profile.Ecus, e => e.Id == "EGS");
        Assert.Same(ClusterStyle.F0xDiesel, vm.Coding.ClusterStyle);
        Assert.Equal(6, vm.State.Simulator!.Engine.DynoGear);

        await vm.SwitchVehicleAsync(VehicleCatalog.Default);
        Assert.Equal("e46-m47tu", vm.State.Profile.Id);
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public async Task Servicefunktionen_schreiben_nicht_ohne_Bestaetigung()
    {
        var (_, vm) = Ui.OpenMainWindow(Fast);
        await vm.SwitchVehicleAsync(VehicleCatalog.Get("f06-640d"));
        var service = vm.Service;
        await service.ReadBatteryCommand.ExecuteAsync(null);
        var before = service.BatteryStatus;
        service.RegisterBatteryCommand.Execute(null);
        Assert.True(service.HasPendingConfirmation);
        Assert.Equal(before, service.BatteryStatus);
        service.CancelConfirmCommand.Execute(null);
        await service.ReadBatteryCommand.ExecuteAsync(null);
        Assert.Equal(before, service.BatteryStatus);
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }
}
