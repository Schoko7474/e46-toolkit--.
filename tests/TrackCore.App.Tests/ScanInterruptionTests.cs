using Avalonia.Headless.XUnit;
using TrackCore.App.ViewModels;
using TrackCore.Core.Faults;
using TrackCore.Diagnostics;
using TrackCore.Simulator;

namespace TrackCore.App.Tests;

/// <summary>Diagnose &amp; Fehlerspeicher, wenn etwas dazwischenkommt: Zündung aus, Kabel ab, Abbruch, Seitenwechsel.</summary>
public sealed class ScanInterruptionTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    private static async Task<(MainWindowViewModel Vm, VehicleScanViewModel Scan, VirtualKLineBus Sim)> OpenAsync()
    {
        var (_, vm) = Ui.OpenMainWindow(new SimulatorOptions { SimulateWireTiming = false });
        vm.SelectedPage = vm.Scan;
        await vm.State.EnsureSimulatorAsync();
        return (vm, vm.Scan, vm.State.Simulator!);
    }

    /// <summary>Ein fertiger Scan. Spart die Wartezeit: Jedes stumme Steuergerät kostet sonst rund zwei Sekunden.</summary>
    private static void AddScan(MainWindowViewModel vm, ModuleState state, params FaultEntry[] dsc) =>
        vm.State.Job.AddScan(new VehicleScan(DateTimeOffset.Now, TimeSpan.Zero,
            [.. VehicleScanService.Plan(vm.State.Vehicle, vm.State.Profile).Select(e => new ModuleScan(e, state, [], e.Id == "DSC" ? dsc : [], null))]));

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Ohne_Antwort_nach_dem_Loeschen_gibt_es_keine_Entwarnung(bool all)
    {
        var (vm, scan, sim) = await OpenAsync();
        sim.Engine.SetFault(SimFault.WheelSpeedFrontLeft, true); // der Defekt bleibt eingebaut
        await scan.ScanCommand.ExecuteAsync(null);
        if (all)
        {
            scan.ClearAll();
        }
        else
        {
            scan.ClearModule(scan.Modules.Single(m => m.EcuId == "DSC"));
        }

        var run = scan.ConfirmCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => vm.State.Job.Work.Count > 0, Wait, "Fehlerspeicher gelöscht");
        sim.Faults.CableDisconnected = true;
        await run;

        Assert.DoesNotContain("ohne diese Fehler", scan.Message, StringComparison.Ordinal);
        Assert.Contains("Kontrolle nicht möglich: DSC.", scan.Message, StringComparison.Ordinal);
        Assert.True(scan.MessageIsError);
        Assert.DoesNotContain("keine Fehler gespeichert.", scan.Summary, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Bericht_gibt_ohne_Antwort_keine_Entwarnung()
    {
        var (vm, scan, sim) = await OpenAsync();
        string? path = null;
        scan.PdfPrint = (html, _) => Task.FromResult<string?>(path = html);
        async Task<string> ReportAsync()
        {
            await scan.CreateReportCommand.ExecuteAsync(null);
            return await File.ReadAllTextAsync(path!, TestContext.Current.CancellationToken);
        }

        AddScan(vm, ModuleState.Absent); // Zündung aus
        var unread = await ReportAsync();
        Assert.Contains("0 von 10 Steuergeräten erreichbar", unread, StringComparison.Ordinal);
        Assert.Contains("Nicht geprüft, kein Steuergerät hat geantwortet.", unread, StringComparison.Ordinal);
        Assert.DoesNotContain("Keine Fehler gefunden", unread, StringComparison.Ordinal);

        sim.Body.TriggerFault(SimFault.WheelSpeedFrontLeft);
        await scan.ScanCommand.ExecuteAsync(null);
        scan.ClearModule(scan.Modules.Single(m => m.EcuId == "DSC"));
        var run = scan.ConfirmCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => vm.State.Job.Work.Count > 0, Wait, "Fehlerspeicher gelöscht");
        sim.Faults.CableDisconnected = true;
        await run;
        sim.Faults.CableDisconnected = false;
        Assert.Contains("0 noch gespeichert, 1 nicht mehr geprüft", await ReportAsync(), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Antwortet_ein_Steuergeraet_beim_Loeschen_nicht_steht_der_wahre_Grund_da()
    {
        var (vm, scan, sim) = await OpenAsync();
        sim.Body.TriggerFault(SimFault.MafDrift);
        sim.Body.TriggerFault(SimFault.WheelSpeedFrontLeft);
        await scan.ScanCommand.ExecuteAsync(null);
        scan.ClearAll();
        sim.Faults.DropResponsePercent = 100; // Zündung kurz aus: Das Kabel ist da, aber niemand antwortet.
        var run = scan.ConfirmCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => vm.State.Job.Work.Count == 2, Wait, "Löschen bei beiden Steuergeräten versucht");
        sim.Faults.DropResponsePercent = 0;
        await run;

        Assert.Contains("DDE 5.0, DSC nicht gelöscht: Keine Antwort", scan.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("abgelehnt", scan.Message, StringComparison.Ordinal);
        Assert.True(scan.MessageIsError);
        Assert.Equal(2, scan.Faults.Count);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Was_vor_der_Unterbrechung_geloescht_wurde_steht_in_Meldung_und_Protokoll(bool pullCable)
    {
        var (vm, scan, sim) = await OpenAsync();
        foreach (var fault in new[] { SimFault.MafDrift, SimFault.WheelSpeedFrontLeft })
        {
            sim.Body.TriggerFault(fault);
            sim.Engine.SetFault(fault, false); // repariert, der Eintrag bleibt
        }

        await scan.ScanCommand.ExecuteAsync(null);
        Assert.Equal(2, scan.Faults.Count);
        sim.Faults.ExtraLatencyMs = 600;
        var bus = vm.State.Bus!;
        var answers = bus.Statistics.Responses;
        scan.ClearAll();
        var run = scan.ConfirmCommand.ExecuteAsync(null);
        if (pullCable)
        {
            await Ui.WaitUntilAsync(() => bus.Statistics.Responses > answers, Wait, "DDE bestätigt, DSC ist dran");
            await sim.CloseAsync();
        }
        else
        {
            await Ui.WaitUntilAsync(() => sim.Engine.Dtc.Entries.Count == 0, Wait, "DDE gelöscht, Antwort noch unterwegs");
            scan.Stop();
        }

        await run;
        Assert.Contains(vm.State.Job.Work, w => w.Title == "Fehlerspeicher DDE 5.0 gelöscht");
        Assert.Contains("Schon gelöscht: DDE 5.0", scan.Message, StringComparison.Ordinal);
        Assert.Contains("Stand vor dem Löschen: ", scan.Message, StringComparison.Ordinal);
        Assert.True(scan.MessageIsError);
    }

    [AvaloniaFact]
    public async Task Abbruch_vor_dem_ersten_Steuergeraet_loescht_nichts()
    {
        var (vm, scan, sim) = await OpenAsync();
        sim.Body.TriggerFault(SimFault.WheelSpeedFrontLeft);
        await scan.ScanCommand.ExecuteAsync(null);
        scan.ClearAll();
        scan.PropertyChanged += (_, _) =>
        {
            if (scan.Message == "Fehlerspeicher werden gelöscht …")
            {
                scan.Stop();
            }
        };
        await scan.ConfirmCommand.ExecuteAsync(null);

        Assert.Single(sim.Body.FaultMemory("DSC").Entries);
        Assert.Empty(vm.State.Job.Work);
        Assert.StartsWith("Abgebrochen", scan.Message, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Fehler_aus_dem_StageCheck_bleibt_nach_dem_Seitenwechsel_stehen()
    {
        // Beim Komplett-Scan war die Zündung aus, danach liest „Zum Fehlerspeicher“ nur das Motorsteuergerät.
        var (vm, scan, sim) = await OpenAsync();
        sim.Body.TriggerFault(SimFault.MafDrift);
        AddScan(vm, ModuleState.Absent);
        vm.SelectedPage = vm.StageCheck;
        vm.StageCheck.OpenFaultsCommand.Execute(null);
        await Ui.WaitUntilAsync(() => !scan.IsBusy && scan.Faults.Count > 0, Wait, "Motorsteuergerät gelesen");

        vm.SelectedPage = vm.Actuators;
        Ui.Pump();
        vm.SelectedPage = scan;
        Ui.Pump();
        Assert.Single(scan.Faults);
        Assert.StartsWith("1 von 10", scan.Summary, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Derselbe_Code_mit_zwei_Zustaenden_ergibt_zwei_richtige_Karten()
    {
        // So melden es manche Audi- und VW-Steuergeräte: einmal gespeichert, einmal vorhanden.
        var (vm, scan, _) = await OpenAsync();
        var ecu = vm.State.Profile.GetEcu("DSC");
        FaultEntry Entry(DtcState state, int count) => new(ecu, 0x21, "21", state, false, count, null, DtcKnowledgeBase.Unknown("DSC", "21"), false);
        AddScan(vm, ModuleState.Faults, Entry(DtcState.Stored, 1), Entry(DtcState.Present, 7));
        vm.SelectedPage = vm.LogViewer;
        vm.SelectedPage = scan;
        Ui.Pump();

        Assert.Equal([(DtcState.Present, 7), (DtcState.Stored, 1)], scan.Faults.Select(f => (f.Entry.State, f.Entry.Count)));
        Assert.Equal(DtcState.Present, Assert.Single(vm.State.Job.Found).State); // so steht er im Bericht
    }

    [AvaloniaFact]
    public async Task Neuer_Scan_schliesst_eine_offene_Loeschfrage()
    {
        var (_, scan, sim) = await OpenAsync();
        sim.Body.TriggerFault(SimFault.MafDrift);
        await scan.ScanCommand.ExecuteAsync(null);
        scan.ClearAll();
        Assert.True(scan.HasPendingConfirmation);

        var run = scan.ScanCommand.ExecuteAsync(null);
        Assert.False(scan.HasPendingConfirmation);
        await run;
        Assert.False(scan.HasPendingConfirmation);
    }

    [AvaloniaFact]
    public async Task Laufender_Scan_bleibt_beim_Seitenwechsel_zu_sehen()
    {
        var (vm, scan, sim) = await OpenAsync();
        sim.Body.TriggerFault(SimFault.MafDrift);
        await scan.ScanCommand.ExecuteAsync(null);
        sim.Engine.SetFault(SimFault.MafDrift, false);
        sim.Engine.Dtc.Clear();
        sim.Faults.ExtraLatencyMs = 250;
        var run = scan.ScanCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => scan.Modules.Count(m => m.IsOk) >= 2, Wait, "zwei Steuergeräte fertig");

        vm.SelectedPage = vm.LogViewer;
        Ui.Pump();
        vm.SelectedPage = scan;
        Ui.Pump();
        Assert.StartsWith("Scan läuft: ", scan.Summary, StringComparison.Ordinal);
        Assert.Empty(scan.Faults); // der behobene Fehler aus dem Scan davor

        sim.Faults.ExtraLatencyMs = 0;
        await run;
        Ui.Pump();
        Assert.StartsWith("9 von 10", scan.Summary, StringComparison.Ordinal);
    }
}
