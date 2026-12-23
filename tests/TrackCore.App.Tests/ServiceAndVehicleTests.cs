using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using TrackCore.App.Controls;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics;
using TrackCore.Simulator;

namespace TrackCore.App.Tests;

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
        var oil = service.ServiceItems.Single(i => i.Item == TrackCore.Core.Service.ServiceItem.EngineOil);
        service.ResetServiceCommand.Execute(oil);
        Assert.True(service.HasPendingConfirmation);
        Assert.True(view.FindControl<Border>("ConfirmBanner")!.IsVisible);
        service.CancelConfirmCommand.Execute(null);
        Assert.False(service.HasPendingConfirmation);
        Assert.Equal(oil.Percent, service.ServiceItems.Single(i => i.Item == TrackCore.Core.Service.ServiceItem.EngineOil).Percent);

        service.ResetServiceCommand.Execute(oil);
        await service.ConfirmCommand.ExecuteAsync(null);
        Assert.False(service.MessageIsError, service.Message);
        Assert.Equal(100, service.ServiceItems.Single(i => i.Item == TrackCore.Core.Service.ServiceItem.EngineOil).Percent);
        Ui.Pump();
        Ui.Screenshot(window, "14_service_check.png");

        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaTheory]
    [InlineData("scirocco3", "VAG")]
    [InlineData("g22", "Bimmer")]
    public async Task Gesperrtes_Fahrzeug_bietet_Diagnose_Codierung_und_Service_aber_kein_Tuning(string generation, string lights)
    {
        var vehicle = VehicleCatalog.All.First(v => v.GenerationId == generation);
        Assert.False(vehicle.TuningUnlocked);
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.SwitchVehicleAsync(vehicle);
        Ui.Pump();
        var page = Assert.Single(vm.Pages.OfType<TuningLockedViewModel>());
        Assert.DoesNotContain(vm.Pages, p => p is DynoViewModel or PerformanceViewModel);
        window.Navigate(page);
        Ui.Pump();
        var view = Ui.FindView<TuningLockedView>(window);
        Assert.Equal("Für dieses Fahrzeugprofil sind nur Diagnose, Codierung & Service hinterlegt", view.FindControl<TextBlock>("LockedNote")!.Text);
        Assert.Equal(4, page.Unlocked.Count);
        Ui.Screenshot(window, $"27_tuning_gesperrt_{generation}.png");

        // Alles andere läuft mit dem virtuellen Fahrzeug: Verbinden, Fehlerspeicher, Codierung, Service.
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        Assert.True(vm.State.IsSimulation);
        Assert.Contains(lights, vm.Coding.LightShow.Title, StringComparison.Ordinal);
        foreach (var other in vm.Pages.Where(p => p != page))
        {
            window.Navigate(other);
            Ui.Pump();
        }

        await vm.Coding.ReadCommand.ExecuteAsync(null);
        var names = vm.Coding.EcuNames.Split([", ", " und "], StringSplitOptions.None);
        Assert.Equal(names.Distinct(), names);
        window.Navigate(vm.Coding);
        Ui.Pump();
        Ui.Screenshot(window, $"28_codierung_{generation}.png");
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public async Task Zweiter_Codiervorgang_waehrend_des_ersten_stoert_nicht()
    {
        var (_, vm) = Ui.OpenMainWindow(Fast);
        await vm.Connection.ConnectCommand.ExecuteAsync(null);

        // Wie das automatische Lesen beim Öffnen der Seite und ein gleichzeitiges „Codierung lesen“.
        var first = vm.Coding.ReadCommand.ExecuteAsync(null);
        Assert.True(vm.Coding.IsBusy);
        await vm.Coding.ReadCommand.ExecuteAsync(null);
        await first;
        Assert.False(vm.Coding.IsBusy);
        Assert.False(vm.Coding.MessageIsError, vm.Coding.Message);
        Assert.StartsWith("Codierdaten von", vm.Coding.Message, StringComparison.Ordinal);
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public async Task Fahrzeugwechsel_laedt_Profil_Steuergeraete_und_Kennlinien_neu()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        Assert.Equal(VehicleCatalog.Default, vm.State.Vehicle);
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        window.Navigate(vm.Dyno);
        Ui.Pump();
        var oldDyno = vm.Dyno;

        // Auswahl in der Kopfzeile, Stufe für Stufe: BMW → 2012 → 3er → E91 318d.
        var e91 = VehicleCatalog.Get("e91-318d");
        window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("VehicleSelector")!.IsChecked = true;
        Ui.Pump();
        Assert.True(vm.IsPickerOpen);
        var popup = window.FindControl<Avalonia.Controls.Primitives.Popup>("VehiclePopup")!;
        Assert.True(popup.IsOpen);
        var boxes = popup.Child!.GetVisualDescendants().OfType<ComboBox>().ToDictionary(b => b.Name!);
        Assert.Equal(["Audi", "BMW", "Seat", "Škoda", "VW"], boxes["BrandBox"].Items.Cast<string>().Order(StringComparer.InvariantCulture));
        Assert.Equal(["BrandBox", "YearBox", "SeriesBox", "ModelBox"], boxes.Values.OrderBy(Grid.GetRow).Select(b => b.Name));
        Assert.Equal(VehicleSelection.YearsOf("BMW"), boxes["YearBox"].Items.Cast<int>());

        // 2012 gibt es keinen E46 mehr: Die Auswahl springt auf einen 3er dieses Jahres.
        boxes["YearBox"].SelectedItem = e91.YearTo;
        Ui.Pump();
        Assert.DoesNotContain(boxes["ModelBox"].Items.Cast<VehicleSpec>(), m => m.GenerationId == "e46");
        Assert.Equal("3er", ((VehicleSeries)boxes["SeriesBox"].SelectedItem!).Name);
        boxes["SeriesBox"].SelectedItem = boxes["SeriesBox"].Items.Cast<VehicleSeries>().Single(s => s.Name == "5er");
        Ui.Pump();
        Assert.All(boxes["ModelBox"].Items.Cast<VehicleSpec>(), m => Assert.Contains(m.GenerationId, (string[])["f10", "f11"]));
        Assert.NotNull(boxes["ModelBox"].SelectedItem);
        boxes["SeriesBox"].SelectedItem = boxes["SeriesBox"].Items.Cast<VehicleSeries>().Single(s => s.Name == "3er");
        Ui.Pump();
        boxes["ModelBox"].SelectedItem = e91;
        Ui.Pump();
        Assert.Equal((e91.Id, e91.YearTo), (vm.Picker.Selection!.Id, vm.Picker.Selection.Year));
        Assert.True(vm.Picker.TuningUnlocked);
        Ui.Screenshot(window, "24_fahrzeugauswahl.png");
        popup.Child!.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PickerApply").Command!.Execute(null);

        // Der Simulator startet mit dem neuen Fahrzeug neu.
        await Ui.WaitUntilAsync(() => vm.State.Vehicle.Id == e91.Id && vm.State.IsSimulation, TimeSpan.FromSeconds(10), "Fahrzeugwechsel");
        Assert.False(vm.IsPickerOpen);
        Assert.Equal(e91.YearTo, vm.State.Vehicle.Year);
        e91 = vm.State.Vehicle;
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

    [AvaloniaTheory]
    [InlineData("e46-330d", "m57tu_", 6000, "Fehler: Raildruck")]
    [InlineData("e90-335i", "n54_", 7500, "Fehler: Zündspule")]
    [InlineData("golf4-19tdi-arl", "arl_", 6000, "Fehler: PD-Element")]
    [InlineData("golf5-20tdi-bkd", "bkd_", 6000, "Fehler: PD-Element")]
    [InlineData("golf6-gti-cczb", "cczb_", 7500, "Fehler: Zündspule")]
    public async Task Neue_Fahrzeuge_passen_alle_Seiten_an(string id, string mapPrefix, double tachMax, string trigger)
    {
        var vehicle = VehicleCatalog.Get(id);
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.SwitchVehicleAsync(vehicle);
        Ui.Pump();

        // Tacho: Skalen, Gänge und Messwerte des Fahrzeugs.
        window.Navigate(vm.Dashboard);
        Ui.Pump();
        Assert.Equal(tachMax, vm.Dashboard.Gauges[0].Maximum);
        Assert.Equal(vehicle.Drivetrain.GearRatios.Count, vm.Dashboard.GearOptions.Count);
        Assert.All(vm.Dashboard.Gauges, g => Assert.NotNull(g.Definition));
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        vm.Dashboard.StartEngineCommand.Execute(null);
        vm.Dashboard.Pedal = 60;
        await Ui.WaitUntilAsync(() => vm.Dashboard.Gauges.All(g => g.Value is not null), TimeSpan.FromSeconds(10), "Tachowerte");
        Ui.Pump();
        Ui.Screenshot(window, $"20_{id}_tacho.png");
        vm.Dashboard.Pedal = 0;

        // Kombi in den Farben und Skalen des Fahrzeugs, VAG-Begriffe in der Codierung.
        window.Navigate(vm.Coding);
        vm.Coding.PreviewCluster = true;
        Ui.Pump();
        Assert.Equal(tachMax, vm.Coding.ClusterStyle.TachMaxRpm);
        Assert.Equal(!vehicle.Engine.IsPetrol, vm.Coding.ClusterStyle.HasGlowLamp);
        var names = vm.Coding.Ecus.SelectMany(e => e.Parameters).Select(p => p.Parameter.Name).ToList();
        Assert.Equal(vehicle.IsVag && vehicle.GenerationId != "golf4", names.Contains("Coming Home")); // Golf 4: noch keine Lichtinszenierung
        Assert.Equal(!vehicle.IsVag, names.Any(n => n.Contains("Angel Eyes", StringComparison.Ordinal)));
        Assert.Equal(vehicle.GenerationId is "golf5" or "golf6", names.Any(n => n.StartsWith("Zeigertest", StringComparison.Ordinal)));
        Ui.Screenshot(window, $"21_{id}_kombi.png");

        // Fehlerspeicher: Auslöser passen zum Motor, Code landet im Steuergerät.
        var item = vm.Faults.FaultTriggers.Single(t => t.Label == trigger);
        await vm.Faults.TriggerFaultCommand.ExecuteAsync(item);
        await vm.Faults.ReadAllCommand.ExecuteAsync(null);
        var entry = vm.Faults.Groups.SelectMany(g => g.Entries).First(e => e.Entry.Code == item.Code);
        Assert.NotNull(entry.Entry.Knowledge);

        // Prüfstand: vier Test-Maps, Serienmessung ohne Schaden, Diagramme bis zur Höchstdrehzahl.
        window.Navigate(vm.Dyno);
        Ui.Pump();
        vm.Dyno.AnimateRun = false;
        Assert.Equal(4, vm.Dyno.TestMapItems.Count);
        Assert.All(vm.Dyno.TestMapItems, m => Assert.StartsWith(mapPrefix, m.FileName, StringComparison.Ordinal));
        Assert.StartsWith(mapPrefix, vm.Dyno.SuggestedFileName, StringComparison.Ordinal);
        await vm.Dyno.RunCommand.ExecuteAsync(null);
        Assert.False(vm.Dyno.Result!.HasDamage, vm.Dyno.Result.Summary);
        Assert.InRange(vm.Dyno.Result.Points[^1].Rpm, Math.Min(TrackCore.Tuning.DynoRunner.EndRpm(vehicle), vehicle.StockTune.RevLimitRpm) - 250, TrackCore.Tuning.DynoRunner.EndRpm(vehicle));
        Ui.Pump();
        Ui.Screenshot(window, $"22_{id}_pruefstand.png");

        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaTheory]
    [InlineData("e46-320cd", 4)]
    [InlineData("e46-330d", 6)]
    [InlineData("golf4-19tdi-arl", 4)]
    public async Task Injektor_Abgleich_zeigt_Balken_und_warnt_bei_Verschleiss(string id, int cylinders)
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.SwitchVehicleAsync(VehicleCatalog.Get(id));
        Ui.Pump();
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        window.Navigate(vm.Service);
        Ui.Pump();
        var service = vm.Service;
        Assert.Equal(cylinders, service.CylinderOptions.Count);

        await service.SimWarmIdleCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => service.InjectorsOk, TimeSpan.FromSeconds(15), "Alle Zylinder unauffällig");
        Assert.Equal(cylinders, service.CorrectionBars.Count(b => b.Value is not null));

        service.SelectedCylinder = cylinders;
        await service.SimWearInjectorCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => service.InjectorsWorn, TimeSpan.FromSeconds(20), "Warnung Verschleiß");
        await Ui.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Contains($"Zylinder {cylinders}", service.Injectors!.Headline, StringComparison.Ordinal);
        Assert.Equal(CylinderVerdict.Worn, service.CorrectionBars[^1].Verdict);
        Assert.Equal(service.HasSwitchTime ? 4 : 0, service.SwitchTimeBars.Count);
        Ui.Pump();
        Ui.Screenshot(window, $"16_injektoren_{id}.png");

        await service.SimResetInjectorsCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => !service.InjectorsWorn, TimeSpan.FromSeconds(20), "Warnung verschwindet");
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
