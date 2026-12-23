using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Simulator;

namespace TrackCore.App.Tests;

public sealed class MainWindowTests
{
    [AvaloniaFact]
    public void Startet_offline_auf_der_Verbindungsseite()
    {
        var (window, vm) = Ui.OpenMainWindow();

        Assert.Same(vm.Connection, vm.SelectedPage);
        Assert.Equal("TrackCore – Diagnose · Codierung · Prüfstand & Kennfeld-Werkstatt", window.Title);
        Assert.DoesNotContain("E46", window.Title, StringComparison.Ordinal);
        Assert.Equal("TRACKCORE", window.FindControl<TextBlock>("BrandName")!.Text);
        Assert.Equal("Diagnose · Codierung · Prüfstand & Kennfeld-Werkstatt", window.FindControl<TextBlock>("BrandTagline")!.Text);
        Assert.NotNull(window.FindControl<Image>("BrandLogo")?.Source);
        Assert.Equal("Nicht verbunden", vm.ModeText);
        Assert.Equal("Nur-Lesen-Schutz an", vm.PolicyText);
        Assert.Equal(
            ["Verbindung", "Diagnose & Fehlerspeicher", "Live-Daten", "Tacho & Fahrpedal", "Stellglieder & Adaptionen", "Log-Viewer", "Codierung & Fahrzeug", "Service & Check", "Prüfstand", "Performance-Timer", "Kennfeld-Werkstatt", "Live Stage-Check", "Telegramme"],
            vm.Pages.Select(p => p.Title));
        Assert.DoesNotContain(vm.Pages, p => p.HasPhaseTag); // keine Platzhalter mehr
        Ui.FindView<ConnectionView>(window);
        Assert.False(vm.LiveData.StartCommand.CanExecute(null));
        Ui.Screenshot(window, "01_start.png");
    }

    [AvaloniaFact]
    public void Jede_Seite_hat_eine_Ansicht()
    {
        var (window, vm) = Ui.OpenMainWindow();
        foreach (var page in vm.Pages)
        {
            vm.SelectedPage = page;
            Ui.Pump();
            var content = window.GetPageHost();
            Assert.NotNull(content.Presenter?.Child);
            Assert.IsNotType<TextBlock>(content.Presenter!.Child);
        }
    }

    [AvaloniaFact]
    public async Task Simulator_verbinden_und_alle_Steuergeraete_finden()
    {
        var (window, vm) = Ui.OpenMainWindow();
        var connection = vm.Connection;

        await connection.ConnectCommand.ExecuteAsync(null);
        Assert.Null(connection.ErrorMessage);
        Assert.Equal("Simulation", vm.ModeText);
        Assert.True(connection.ScanCommand.CanExecute(null));

        await connection.ScanCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => connection.Results.Count == 9, TimeSpan.FromSeconds(10), "9 Scan-Ergebnisse");

        Assert.All(connection.Results, r => Assert.True(r.Reachable, r.Name));
        var dde = connection.Results.Single(r => r.Id == "DDE");
        Assert.Contains(dde.Ident, i => i.Value == "0281010565");
        Assert.Equal("9 von 9 Steuergeräten antworten.", connection.StatusMessage);
        await Ui.WaitAsync(TimeSpan.FromSeconds(1.2)); // Statusleiste aktualisiert sich einmal pro Sekunde
        Assert.Contains("9 Anfragen", vm.StatusText);
        Ui.Screenshot(window, "02_verbindung_simulator.png");

        await connection.DisconnectCommand.ExecuteAsync(null);
        Assert.Equal("Nicht verbunden", vm.ModeText);
    }

    [AvaloniaFact]
    public async Task Tacho_steht_nur_mit_laufender_Simulation_im_Menue()
    {
        var (window, vm) = Ui.OpenMainWindow();
        var menu = vm.NavGroups[0].Pages;
        Assert.Equal([vm.Connection, vm.Scan, vm.LiveData], menu);

        // Die Codierung startet den Simulator selbst: Der Tacho kommt dazu, die angeklickte Seite bleibt offen.
        window.Navigate(vm.Coding);
        Assert.Same(vm.Coding, vm.SelectedPage);
        await Ui.WaitUntilAsync(() => vm.State.IsSimulation, TimeSpan.FromSeconds(10), "Simulator läuft");
        Assert.Same(vm.Coding, vm.SelectedPage);
        Assert.Equal([vm.Connection, vm.Scan, vm.LiveData, vm.Dashboard], menu);

        window.Navigate(vm.Dashboard);
        Assert.Same(vm.Dashboard, vm.SelectedPage);
        await vm.State.DisconnectAsync();
        Ui.Pump();
        Assert.Same(vm.Connection, vm.SelectedPage);
        Assert.DoesNotContain(vm.Dashboard, menu);
        var selected = window.GetVisualDescendants().OfType<ListBox>().Where(l => l.Classes.Contains("nav")).Select(l => l.SelectedItem);
        Assert.Equal([vm.Connection], selected.Where(p => p is not null));
    }

    [AvaloniaFact]
    public async Task Pruefstandslauf_zeigt_Kacheln_Diagramme_und_schreibt_CSV()
    {
        var (window, vm) = Ui.OpenMainWindow();
        var connection = vm.Connection;
        connection.SelectedScenario = connection.Scenarios.Single(s => s.Scenario == EngineScenario.DynoPull);
        await connection.ConnectCommand.ExecuteAsync(null);
        await connection.ScanCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => connection.Results.Count == 9, TimeSpan.FromSeconds(10), "Scan");

        var live = vm.LiveData;
        vm.SelectedPage = live;
        Ui.Pump();
        var view = Ui.FindView<LiveDataView>(window);
        Assert.Equal(6, view.ChartCount);

        live.IsRecording = true;
        await live.StartCommand.ExecuteAsync(null);
        Assert.True(live.IsRunning);

        // Ein kompletter Zug: Teillast, Volllast bis ~4400 1/min, Schubabschaltung.
        await Ui.WaitAsync(TimeSpan.FromSeconds(17));

        var rpm = live.Measurements.Single(m => m.Id == "rpm");
        var boost = live.Measurements.Single(m => m.Id == "boost_act");
        Assert.NotEqual("–", rpm.ValueText);
        Assert.True(rpm.Maximum > 3500, $"Drehzahl max {rpm.Maximum}");
        Assert.True(boost.Maximum > 2000, $"Ladedruck max {boost.Maximum}");
        Assert.All(live.SelectedMeasurements, m => Assert.False(m.HasError, m.ErrorText));
        Assert.True(view.FirstChartPoints > 20, $"Punkte im ersten Diagramm: {view.FirstChartPoints}");
        Ui.Screenshot(window, "03_live_daten_pruefstand.png");

        // Seitenwechsel behält die Diagrammdaten.
        vm.SelectedPage = vm.Trace;
        Ui.Pump();
        vm.SelectedPage = live;
        Ui.Pump();
        Assert.True(view.FirstChartPoints > 20);

        await live.StopCommand.ExecuteAsync(null);
        Assert.False(live.IsRunning);
        Assert.StartsWith("Gespeichert:", live.RecordingText);

        var csv = Directory.GetFiles(AppFolders.Get("Aufzeichnungen"), "live_sim_*.csv").Single();
        var lines = await File.ReadAllLinesAsync(csv, Encoding.UTF8, TestContext.Current.CancellationToken);
        Assert.StartsWith("Zeit [s];Uhrzeit;", lines[0]);
        Assert.True(lines.Length > 20, $"CSV-Zeilen: {lines.Length}");

        vm.SelectedPage = vm.Trace;
        await Ui.WaitUntilAsync(() => vm.Trace.Entries.Count > 50, TimeSpan.FromSeconds(5), "Trace-Einträge");
        Assert.Contains(vm.Trace.Entries, e => e.HexData == "81 12 F1 81 05");
        Ui.Screenshot(window, "04_telegramme.png");

        vm.SelectedPage = vm.Pages.Single(p => p is EcuFileViewModel);
        Ui.Pump();
        Ui.Screenshot(window, "05_kennfeld_werkstatt_leer.png");

        await connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public async Task Trennen_waehrend_der_Messung_stoppt_sauber()
    {
        var (_, vm) = Ui.OpenMainWindow(new SimulatorOptions { SimulateWireTiming = false });
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        vm.LiveData.SelectedInterval = vm.LiveData.Intervals.Single(i => i.Milliseconds == 250);
        await vm.LiveData.StartCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => vm.LiveData.Measurements.Single(m => m.Id == "rpm").ValueText != "–", TimeSpan.FromSeconds(5), "erste Messung");

        await vm.Connection.DisconnectCommand.ExecuteAsync(null);

        Assert.False(vm.LiveData.IsRunning);
        Assert.Equal("Nicht verbunden", vm.ModeText);
        Assert.True(vm.LiveData.ShowNotConnectedHint);
        Assert.False(vm.LiveData.StartCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Auswahl_aendern_baut_Diagramme_neu()
    {
        var (window, vm) = Ui.OpenMainWindow(new SimulatorOptions { SimulateWireTiming = false });
        vm.SelectedPage = vm.LiveData;
        Ui.Pump();
        var view = Ui.FindView<LiveDataView>(window);
        Assert.Equal(6, view.ChartCount);

        vm.LiveData.SelectNoneCommand.Execute(null);
        await Ui.WaitAsync(TimeSpan.FromMilliseconds(100));
        Assert.Equal(0, view.ChartCount);

        vm.LiveData.Measurements.Single(m => m.Id == "boost_act").IsSelected = true;
        await Ui.WaitAsync(TimeSpan.FromMilliseconds(100));
        Assert.Equal(1, view.ChartCount);

        vm.LiveData.SelectAllCommand.Execute(null);
        await Ui.WaitAsync(TimeSpan.FromMilliseconds(100));
        Assert.Equal(13, view.ChartCount); // 9 Fahrzeug (mit Mengenkorrektur und Laufruhe) + 4 Simulator (Abgas, Moment, Leistung, Rauch)

        // Ohne Verbindung startet keine Messung.
        await vm.LiveData.StartCommand.ExecuteAsync(null);
        Assert.False(vm.LiveData.IsRunning);
    }

    [AvaloniaFact]
    public async Task Kabel_ohne_Antwort_meldet_Fehler_statt_zu_haengen()
    {
        var (_, vm) = Ui.OpenMainWindow(new SimulatorOptions { SimulateWireTiming = false });
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        vm.Connection.CableDisconnected = true;

        await vm.Connection.ScanCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => !vm.Connection.IsBusy, TimeSpan.FromSeconds(45), "Scan-Ende");

        Assert.Equal(9, vm.Connection.Results.Count);
        Assert.All(vm.Connection.Results, r => Assert.False(r.Reachable));
        Assert.Equal("0 von 9 Steuergeräten antworten.", vm.Connection.StatusMessage);
        Assert.True(vm.State.Bus!.Statistics.Timeouts > 0);
    }
}

internal static class WindowExtensions
{
    /// <summary>Klickt eine Seite in der (gruppierten) Navigation an – über die Auswahl der Liste, wie mit der Maus.</summary>
    public static void Navigate(this Window window, PageViewModel page)
    {
        var list = window.GetVisualDescendants().OfType<ListBox>()
            .Where(l => l.Classes.Contains("nav"))
            .Single(l => l.ItemsSource is IEnumerable<PageViewModel> pages && pages.Contains(page));
        list.SelectedItem = page;
    }

    /// <summary>Der ContentControl, der die aktuelle Seite anzeigt (nicht die Navigationseinträge).</summary>
    public static ContentControl GetPageHost(this Window window) =>
        window.GetVisualDescendants().OfType<ContentControl>()
            .First(c => c is not ListBoxItem && c.Content is PageViewModel);
}
