using Avalonia.Headless.XUnit;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Core.Service;
using TrackCore.Diagnostics;
using TrackCore.Simulator;

namespace TrackCore.App.Tests;

/// <summary>Werkstatt-Seiten am Simulator: Scan, Prüfplan, Stellglieder, Log-Viewer und Diagnosebericht.</summary>
public sealed class WorkshopPagesTests
{
    private static readonly SimulatorOptions Fast = new() { SimulateWireTiming = false };

    [AvaloniaFact]
    public async Task Fahrzeugscan_zeigt_Ampel_loescht_alles_und_schreibt_den_Bericht()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        var scan = vm.Scan;
        vm.SelectedPage = scan;
        await vm.State.EnsureSimulatorAsync();
        vm.State.Simulator!.Engine.SetFault(SimFault.WheelSpeedFrontLeft, true);
        vm.State.Simulator.Engine.SetFault(SimFault.BeltTensionerDriver, true);

        await scan.ScanCommand.ExecuteAsync(null);
        Ui.Pump();
        Assert.False(scan.MessageIsError, scan.Message);
        Assert.Equal(100, scan.Progress);
        Assert.True(scan.HasFaults);
        Assert.True(scan.Modules.Single(m => m.EcuId == "DSC").HasEntries);
        Assert.True(scan.Modules.Single(m => m.EcuId == "KOMBI").IsOk);
        scan.SelectModule(scan.Modules.Single(m => m.EcuId == "DSC"));
        Ui.Screenshot(window, "50_fahrzeugscan.png");

        // Der Defekt am Raddrehzahlsensor bleibt eingebaut, der Gurtstraffer ist repariert.
        vm.State.Simulator.Engine.SetFault(SimFault.BeltTensionerDriver, false);
        scan.ClearAll();
        Assert.True(scan.HasPendingConfirmation);
        await scan.ConfirmCommand.ExecuteAsync(null);
        Ui.Pump();
        Assert.Contains("Sofort wieder da: DSC 21", scan.Message);
        Assert.True(scan.Modules.Single(m => m.EcuId == "SRS").IsOk);

        string? printed = null;
        scan.PdfPrint = (path, _) => Task.FromResult<string?>(printed = path);
        await scan.CreateReportCommand.ExecuteAsync(null);
        Assert.False(scan.MessageIsError, scan.Message);
        var html = await File.ReadAllTextAsync(printed!, TestContext.Current.CancellationToken);
        Assert.StartsWith(AppFolders.Get(AppFolders.Reports), printed);
        Assert.Contains("Simulation:", html);
        Assert.Contains("<svg", html);
        Assert.Contains("gelöscht</span>", html);
        Assert.Contains("gespeichert</span>", html);
        Assert.Contains("Kilometerstand", html);
        Assert.Contains("Gebrauchtwagen-Check", html);
        File.Copy(printed!, Path.Combine(Ui.ScreenshotDir, "diagnosebericht.html"), overwrite: true);
    }

    [AvaloniaFact]
    public async Task Gefuehrte_Fehlersuche_springt_zur_Pruefung_und_steht_im_Bericht()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.State.EnsureSimulatorAsync();
        vm.State.Simulator!.Engine.SetFault(SimFault.WheelSpeedFrontLeft, true);
        vm.SelectedPage = vm.Scan;
        await vm.Scan.ScanCommand.ExecuteAsync(null);
        var entry = vm.Scan.Modules.Single(m => m.EcuId == "DSC").Entries[0];

        vm.Scan.OpenGuide(entry);
        Ui.Pump();
        var guide = vm.Guide;
        Assert.Same(guide, vm.SelectedPage);
        Assert.Equal(("DSC", entry.Code, true), (guide.SelectedTopic!.EcuId, guide.SelectedTopic.Code, guide.SelectedTopic.IsFound));

        // Ladedruckregelung: Prüfen → VTG ansteuern → Log → Adaption → Löschen, jeder Schritt führt auf seine Seite.
        guide.SelectedTopic = guide.Topics.First(t => t.Knowledge.ActuatorId == WorkshopCatalog.Boost && t.Knowledge.AdaptationId == WorkshopCatalog.AdaptBoost);
        guide.Steps[0].IsOk = true;
        guide.Steps[0].Note = "Schläuche dicht <ok>";
        Assert.StartsWith("1 von", guide.ProgressText);
        await Ui.WaitUntilAsync(() => guide.Steps.SelectMany(s => s.Live).Any(c => c.ValueText != "–"), TimeSpan.FromSeconds(5), "Live-Werte im Prüfplan");
        Ui.Screenshot(window, "51_gefuehrte_fehlersuche.png");
        var record = Assert.Single(vm.State.Job.Guides);
        Assert.Equal((true, "Schläuche dicht <ok>"), (record.Steps[0].Ok, record.Steps[0].Note));

        var topic = guide.SelectedTopic;
        guide.RunStep(guide.Steps.First(s => s.ActionText == "Stellglied-Test öffnen"));
        Assert.Same(vm.Actuators, vm.SelectedPage);
        Assert.Equal(WorkshopCatalog.Boost, vm.Actuators.Tests.Single(t => t.IsHighlighted).Test.Id);
        vm.SelectedPage = guide;
        Assert.Equal(topic, guide.SelectedTopic);
        Assert.True(guide.Steps[0].IsOk);
        guide.RunStep(guide.Steps.First(s => s.ActionText == "Adaption öffnen"));
        Assert.Equal(WorkshopCatalog.AdaptBoost, vm.Actuators.Adaptations.Single(t => t.IsHighlighted).Adaptation.Id);
        vm.SelectedPage = guide;
        guide.RunStep(guide.Steps.First(s => s.ActionText == "Log-Viewer öffnen"));
        Assert.Same(vm.LogViewer, vm.SelectedPage);
        vm.SelectedPage = guide;
        guide.RunStep(guide.Steps.Last());
        Assert.Same(vm.Scan, vm.SelectedPage);
    }

    [AvaloniaFact]
    public async Task Stellglieder_Zylindervergleich_und_Adaption_am_Simulator()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        var page = vm.Actuators;
        page.Step = TimeSpan.FromMilliseconds(50);
        vm.SelectedPage = page;
        await vm.State.EnsureSimulatorAsync();

        await page.StopEngineCommand.ExecuteAsync(null);
        var fan = page.Tests.Single(t => t.Test.Id == WorkshopCatalog.Fan);
        Assert.Equal(2, fan.Levels.Count);
        await page.RunTestAsync(fan.Levels[0]);
        Assert.False(page.MessageIsError, page.Message);
        Assert.Contains("Beobachtung", fan.Result);
        page.RateOk(fan);
        Assert.True(vm.State.Job.Work[^1].Ok);

        // Zylindervergleich braucht den laufenden Motor.
        var cut = page.Tests.Single(t => t.Test.Id == WorkshopCatalog.InjectorCut);
        await page.RunTestAsync(cut.Levels[0]);
        Assert.True(page.MessageIsError);
        await page.StartEngineCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => vm.State.Simulator!.Engine.Get("rpm") > 700, TimeSpan.FromSeconds(15), "Leerlauf");
        await page.RunTestAsync(cut.Levels[0]);
        Assert.False(page.MessageIsError, page.Message);
        Assert.Single(cut.Cylinders);

        await page.StopEngineCommand.ExecuteAsync(null);
        var maf = page.Adaptations.Single(a => a.Adaptation.Id == WorkshopCatalog.AdaptMaf);
        page.ResetAdaptation(maf);
        Assert.True(page.HasPendingConfirmation);
        await page.ConfirmCommand.ExecuteAsync(null);
        Assert.Contains("Lernwert vorher", maf.Result);
        Ui.Screenshot(window, "52_stellglieder.png");

        // Beim Trennen wird ein laufender Test beendet, bevor die Verbindung weg ist.
        page.Step = null;
        var running = page.RunTestAsync(fan.Levels[0]);
        Assert.True(fan.IsRunning);
        await vm.State.DisconnectAsync();
        await running;
        Assert.False(page.IsBusy);
    }

    [AvaloniaFact]
    public async Task LogViewer_legt_Kurven_uebereinander_zoomt_und_liest_ab()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        var path = Path.Combine(AppFolders.Get(AppFolders.Logs), "stagecheck_sim_20261223_120000.csv");
        await File.WriteAllTextAsync(path, SampleDrive(), TestContext.Current.CancellationToken);
        vm.SelectedPage = vm.LogViewer;
        var log = vm.LogViewer;
        await Ui.WaitUntilAsync(() => log.HasRecording, TimeSpan.FromSeconds(5), "Aufzeichnung");
        var view = Ui.FindView<LogViewerView>(window);

        Assert.Equal(6, view.Curves);
        Assert.Contains("%", log.AxisLabel);
        var set = log.Series.Single(s => s.Name == "Ladedruck Soll");
        var actual = log.Series.Single(s => s.Name == "Ladedruck Ist");

        // Soll und Ist teilen sich einen Maßstab: gleicher Wert, gleiche Höhe.
        var (_, setY) = log.Curve(set);
        var (_, actualY) = log.Curve(actual);
        Assert.Equal((set.Series.Values[^1] - actual.Series.Values[^1]) / (setY[^1] - actualY[^1]), (set.Series.Values[0] - actual.Series.Values[0]) / (setY[0] - actualY[0]), 3);

        var slot = actual.Slot;
        view.Zoom(2, 5);
        log.Series.Single(s => s.Name == "Motordrehzahl" || s.Name == "Drehzahl").IsVisible = false;
        Assert.Equal(5, view.Curves);
        Assert.Equal(slot, actual.Slot);
        Assert.Equal((2, 5), (Math.Round(view.VisibleRange.Start), Math.Round(view.VisibleRange.End)));
        view.ShowCursor(3);
        Assert.Contains("hPa", actual.CursorText);
        log.ShowAll();
        Assert.Equal(10, Math.Round(view.VisibleRange.End));
        view.ShowCursor(4);
        Ui.Screenshot(window, "53_log_viewer.png");

        // Nur Ladedruck: eine Einheit, also echte Werte an der Achse.
        foreach (var row in log.Series.Where(s => s != set && s != actual).ToList())
        {
            row.IsVisible = false;
        }

        Assert.Equal("[hPa]", log.AxisLabel);
        Assert.Equal(actual.Series.Values[0], log.Curve(actual).Ys[0]);

        await log.OpenAsync(Path.Combine(AppFolders.Get(AppFolders.Logs), "fehlt.csv"));
        Assert.True(log.HasMessage);
        Assert.True(log.HasRecording);
    }

    [AvaloniaFact]
    public async Task Bericht_wird_mit_dem_vorhandenen_Browser_als_PDF_gedruckt()
    {
        var chromium = "/opt/pw-browsers/chromium";
        var browser = PdfPrinter.FindBrowser() ?? (File.Exists(chromium) ? chromium : null);
        Assert.SkipWhen(browser is null, "Kein Browser vorhanden.");
        var html = Path.Combine(Path.GetTempPath(), $"bericht ä {Guid.NewGuid():N}.html");
        await File.WriteAllTextAsync(html, "<!DOCTYPE html><meta charset=utf-8><h1>Prüfung</h1>", TestContext.Current.CancellationToken);
        var pdf = await PdfPrinter.PrintAsync(html, TestContext.Current.CancellationToken, browser, OperatingSystem.IsWindows() ? [] : ["--no-sandbox"]);
        Assert.NotNull(pdf);
        var head = (await File.ReadAllBytesAsync(pdf, TestContext.Current.CancellationToken))[..5];
        Assert.Equal("%PDF-"u8.ToArray(), head);
    }

    private static string SampleDrive()
    {
        var text = new System.Text.StringBuilder("Zeit [s];Drehzahl [1/min];Ladedruck Soll [hPa];Ladedruck Ist [hPa];Raildruck Soll [bar];Raildruck Ist [bar];Einspritzmenge [mg/Hub]\n");
        for (var i = 0; i <= 200; i++)
        {
            var t = i / 20.0;
            var load = 1 / (1 + Math.Exp(-(t - 3) * 2));
            text.Append(System.Globalization.CultureInfo.GetCultureInfo("de-DE"),
                $"{t:0.00};{900 + (320 * t):0};{1000 + (1200 * load):0};{1000 + (1100 * load * (0.9 + (0.02 * Math.Sin(t * 5)))):0};{400 + (1100 * load):0};{395 + (1090 * load):0};{8 + (44 * load):0.0}\n");
        }

        return text.ToString();
    }
}
