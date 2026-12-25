using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Simulator;

namespace TrackCore.App.Tests;

/// <summary>Meldungen und Rückfragen: Beim Ein- und Ausblenden bleibt auf der Seite alles an seiner Stelle.</summary>
public sealed class MessageTests
{
    private const string Text = "Testmeldung: Sie darf nichts verschieben.";
    private static readonly SimulatorOptions Fast = new() { SimulateWireTiming = false };

    [AvaloniaFact]
    public async Task Service_Klicks_verschieben_keinen_Knopf()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.State.EnsureSimulatorAsync();
        Open(window, vm.Service);
        await Ui.WaitUntilAsync(() => vm.Service.ServiceItems.Count > 0 && !vm.Service.IsBusy, TimeSpan.FromSeconds(10), "Wartungsanzeige beim Öffnen");
        var view = Ui.FindView<ServiceView>(window);
        view.GetVisualDescendants().OfType<Expander>().Single(c => c.Header is "Injektoren und Laufruhe").IsExpanded = false; // Live-Texte brechen mal um
        Ui.Pump();
        var before = Positions(window);
        Assert.Contains(view.FindControl<Button>("ApplyScenarioButton")!, before.Keys);

        Ui.Click(window, view.FindControl<Button>("ReadServiceButton")!);
        await Ui.WaitUntilAsync(() => vm.Service.HasMessage && !vm.Service.IsBusy, TimeSpan.FromSeconds(10), "Meldung nach dem Lesen");
        AssertUnmoved(window, before, "Meldung „Wartungsanzeige gelesen.“");

        Ui.Click(window, Buttons(view, "Zurücksetzen").First());
        Assert.True(vm.Service.HasPendingConfirmation);
        AssertUnmoved(window, before, "Rückfrage");

        Ui.Click(window, Buttons(view, "Abbrechen").Single());
        Assert.False(vm.Service.HasPendingConfirmation);
        AssertUnmoved(window, before, "abgebrochene Rückfrage");

        Ui.Click(window, Buttons(view, "Zurücksetzen").First());
        Ui.Click(window, view.FindControl<Button>("ConfirmButton")!);
        await Ui.WaitUntilAsync(() => vm.Service.Message?.Contains("zurückgesetzt", StringComparison.Ordinal) == true && !vm.Service.IsBusy, TimeSpan.FromSeconds(10), "Zurücksetzen");
        AssertUnmoved(window, before, "bestätigte Rückfrage");
    }

    [AvaloniaFact]
    public async Task Stellglieder_Rueckfrage_am_Seitenende_verschiebt_keinen_Knopf()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.State.EnsureSimulatorAsync();
        Open(window, vm.Actuators);
        var view = Ui.FindView<ActuatorView>(window);
        Scroll(window, toEnd: true);
        var before = Positions(window);

        Ui.Click(window, Buttons(view, "Zurücksetzen …").Last(b => IsHit(window, b)));
        Assert.True(vm.Actuators.HasPendingConfirmation);
        AssertUnmoved(window, before, "Rückfrage");

        Ui.Click(window, Buttons(view, "Abbrechen").Single());
        Assert.False(vm.Actuators.HasPendingConfirmation);
        Assert.True(vm.Actuators.HasMessage);
        AssertUnmoved(window, before, "Meldung nach dem Abbrechen");
    }

    [AvaloniaTheory]
    [InlineData(1440, 920)]
    [InlineData(1000, 600)] // kleinstes Fenster
    public async Task Keine_Meldung_verschiebt_den_Seiteninhalt(double width, double height)
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        (window.Width, window.Height) = (width, height);
        await vm.State.EnsureSimulatorAsync();
        await File.WriteAllTextAsync(Path.Combine(AppFolders.Get(AppFolders.Logs), "stagecheck_sim_20261223_120000.csv"), WorkshopPagesTests.SampleDrive(), TestContext.Current.CancellationToken);
        Open(window, vm.LogViewer);
        await Ui.WaitUntilAsync(() => vm.LogViewer.HasRecording, TimeSpan.FromSeconds(5), "Aufzeichnung");
        Open(window, vm.Coding);
        Ui.FindView<CodingView>(window).ResizePreview(-1000); // sonst füllt die Vorschau das kleinste Fenster allein
        (PageViewModel Page, object Model, string Property, object Value)[] messages =
        [
            (vm.Connection, vm.Connection, nameof(ConnectionViewModel.IsBusy), true),
            (vm.Connection, vm.Connection, nameof(ConnectionViewModel.StatusMessage), Text),
            (vm.Connection, vm.Connection, nameof(ConnectionViewModel.ErrorMessage), Text),
            (vm.Connection, vm.Connection, nameof(ConnectionViewModel.TraceMessage), Text),
            (vm.Connection, vm.Connection, nameof(ConnectionViewModel.ConfirmSafeReadOff), true),
            (vm.Scan, vm.Scan, nameof(VehicleScanViewModel.Message), Text),
            (vm.Scan, vm.Scan, nameof(VehicleScanViewModel.ConfirmText), Text),
            (vm.Scan, vm.Scan.Simulator, nameof(FaultSimulatorViewModel.FaultMessage), Text),
            (vm.LiveData, vm.LiveData, nameof(LiveDataViewModel.ErrorMessage), Text),
            (vm.LiveData, vm.LiveData, nameof(LiveDataViewModel.RecordingText), Text),
            (vm.Actuators, vm.Actuators, nameof(ActuatorViewModel.Message), Text),
            (vm.Actuators, vm.Actuators, nameof(ActuatorViewModel.ConfirmText), Text),
            (vm.LogViewer, vm.LogViewer, nameof(LogViewerViewModel.Message), Text),
            (vm.Coding, vm.Coding, nameof(CodingViewModel.Message), string.Join(' ', Enumerable.Repeat(Text, 6))),
            (vm.Coding, vm.Coding, nameof(CodingViewModel.NcsMessage), Text),
            (vm.Coding, vm.Coding.LightShow, nameof(LightShowViewModel.Message), Text),
            (vm.Service, vm.Service, nameof(ServiceViewModel.Message), Text),
            (vm.Service, vm.Service, nameof(ServiceViewModel.ConfirmText), Text),
            (vm.Dyno, vm.Dyno, nameof(DynoViewModel.Message), Text),
            (vm.Performance, vm.Performance, nameof(PerformanceViewModel.Message), Text),
            (vm.Workshop, vm.Workshop, nameof(EcuFileViewModel.IsBusy), true),
            (vm.Workshop, vm.Workshop, nameof(EcuFileViewModel.Message), Text),
            (vm.Trace, vm.Trace, nameof(TraceViewModel.StatusMessage), Text),
            (vm.Service, vm, nameof(MainWindowViewModel.Notice), Text),
        ];
        var problems = new List<string>();
        foreach (var (page, model, property, value) in messages)
        {
            Open(window, page);
            foreach (var atEnd in new[] { false, true })
            {
                // Auch ein Live-Wert, der gerade umbricht, verschiebt etwas. Die Meldung täte es bei jedem Versuch.
                var found = new List<string>();
                for (var attempt = 0; attempt < 3 && (attempt == 0 || found.Count > 0); attempt++)
                {
                    found = Problems(window, model, property, value, atEnd);
                }

                problems.AddRange(found.Select(f => $"{page.Title}, {property}, {(atEnd ? "Seitenende" : "Seitenanfang")}: {f}"));
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [AvaloniaFact]
    public async Task Fehler_der_Live_Daten_ist_auch_mit_allen_Messwerten_im_kleinsten_Fenster_zu_sehen()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        await vm.State.EnsureSimulatorAsync();
        Open(window, vm.LiveData);
        vm.LiveData.SelectAllCommand.Execute(null);
        vm.LiveData.ErrorMessage = Text;
        Draw();
        Assert.True(IsShown(window, Text));
    }

    /// <summary>Sonst läge nach dem Scan „Alle Fehler löschen …“ dort, wo eben noch „Abbrechen“ stand.</summary>
    [AvaloniaTheory]
    [InlineData(1440, 920)]
    [InlineData(1000, 600)]
    public async Task Scan_und_Bericht_verschieben_keinen_Knopf(double width, double height)
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        (window.Width, window.Height) = (width, height);
        await vm.State.EnsureSimulatorAsync();
        vm.Scan.PdfPrint = (path, _) => Task.FromResult<string?>(path);
        Open(window, vm.Scan);
        var before = Positions(window);
        var stop = Ui.FindView<VehicleScanView>(window).FindControl<Button>("StopScanButton")!;
        Assert.False(stop.IsEffectivelyEnabled);

        var scan = vm.Scan.ScanCommand.ExecuteAsync(null);
        AssertUnmoved(window, before, "Scan läuft");
        Assert.True(stop.IsEffectivelyEnabled);
        await scan;
        AssertUnmoved(window, before, "Scan fertig");
        Assert.False(stop.IsEffectivelyEnabled);

        await vm.Scan.CreateReportCommand.ExecuteAsync(null);
        Assert.True(vm.Scan.HasReport);
        AssertUnmoved(window, before, "Bericht erstellt");

        Set(vm.Scan, nameof(VehicleScanViewModel.Summary), "Scan läuft: 10 von 12 Steuergeräten abgefragt, 12 Fehler gespeichert, 2 Fehlerspeicher nicht lesbar.");
        AssertUnmoved(window, before, "längste Zusammenfassung");
    }

    [AvaloniaFact]
    public async Task Scan_raeumt_den_Hinweis_des_Fehlersimulators_weg()
    {
        var (_, vm) = Ui.OpenMainWindow(Fast);
        await vm.State.EnsureSimulatorAsync();
        await vm.Scan.Simulator.TriggerFaultCommand.ExecuteAsync(vm.Scan.Simulator.FaultTriggers[0]);
        Assert.True(vm.Scan.Simulator.HasFaultMessage); // „Jetzt „Komplett-Fahrzeugscan starten“ …“

        await vm.Scan.ScanCommand.ExecuteAsync(null);
        Assert.False(vm.Scan.Simulator.HasFaultMessage);
    }

    [AvaloniaFact]
    public async Task Naechste_Meldung_der_Codierung_ersetzt_den_NCS_Hinweis()
    {
        var (_, vm) = Ui.OpenMainWindow(Fast);
        await vm.State.EnsureSimulatorAsync();
        Assert.False(vm.Coding.ReadyForNcsTrace());
        Assert.NotNull(vm.Coding.NcsMessage);

        await vm.Coding.ReadCommand.ExecuteAsync(null);
        Assert.Null(vm.Coding.NcsMessage);
    }

    [AvaloniaFact]
    public async Task Nach_dem_Zurueckscrollen_gehoert_der_Platz_wieder_der_Seite()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.State.EnsureSimulatorAsync();
        Open(window, vm.Service);
        await Ui.WaitUntilAsync(() => !vm.Service.IsBusy, TimeSpan.FromSeconds(10), "Wartungsanzeige beim Öffnen");
        vm.Service.Message = null;
        Ui.Pump();
        var page = Ui.FindView<ServiceView>(window).GetVisualDescendants().OfType<ScrollViewer>().First();
        var free = page.Bounds.Height;

        vm.Service.Message = Text;
        Ui.Pump();
        Scroll(window, toEnd: true);
        vm.Service.Message = null;
        Ui.Pump();
        Assert.InRange(page.Bounds.Height, 100, free - 20); // am Seitenende noch freigehalten

        Scroll(window, toEnd: false);
        Assert.Equal(free, page.Bounds.Height);
    }

    /// <summary>Erscheint die Rückfrage unter dem Mauszeiger, trifft der zweite Klick eines Doppelklicks ihren Knopf.</summary>
    [AvaloniaFact]
    public async Task Zweiter_Klick_eines_Doppelklicks_bestaetigt_keine_Rueckfrage()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.State.EnsureSimulatorAsync();
        Open(window, vm.Service);
        await Ui.WaitUntilAsync(() => !vm.Service.IsBusy, TimeSpan.FromSeconds(10), "Wartungsanzeige beim Öffnen");
        vm.Service.ConfirmText = Text;
        Draw();
        var confirm = Ui.FindView<ServiceView>(window).FindControl<Button>("ConfirmButton")!;
        var spot = confirm.TranslatePoint(new Point(confirm.Bounds.Width / 2, confirm.Bounds.Height / 2), window)!.Value;
        Assert.False(Press(clickCount: 2));
        Assert.True(Press(clickCount: 1));

        // Klickzahl vorgegeben statt zweimal geklickt: Unter Last vergeht dazwischen mehr Zeit, als ein Doppelklick dauern darf.
        bool Press(int clickCount)
        {
            confirm.RaiseEvent(new PointerPressedEventArgs(
                confirm, new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true), window, spot, 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, clickCount));
            return confirm.IsPressed;
        }
    }

    [AvaloniaFact]
    public async Task Screenreader_findet_Meldung_und_Rueckfrage()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.State.EnsureSimulatorAsync();
        Open(window, vm.Service);
        await Ui.WaitUntilAsync(() => !vm.Service.IsBusy, TimeSpan.FromSeconds(10), "Wartungsanzeige beim Öffnen");

        vm.Service.Message = "Meldung";
        vm.Service.ConfirmText = "Rückfrage";
        vm.Notice = "Hinweis";
        Ui.Pump();
        foreach (var text in new[] { "Meldung", "Rückfrage", "Hinweis" })
        {
            var peer = Assert.Single(Peers(window), p => p.GetName() == text);
            Assert.True(peer.IsControlElement());
            Assert.Equal(AutomationLiveSetting.Polite, peer.GetLiveSetting()); // neue Texte liest der Screenreader von selbst vor
        }

        vm.Service.Message = null;
        Ui.Pump();
        Assert.DoesNotContain(Peers(window), p => p.GetName() == "Meldung");
    }

    /// <summary>Blendet eine Meldung ein und wieder aus und sammelt, was dabei verrutscht oder verdeckt wird.</summary>
    private static List<string> Problems(Window window, object model, string property, object value, bool atEnd)
    {
        var problems = new List<string>();
        var hidden = Get(model, property);
        Scroll(window, atEnd);
        var before = Positions(window);
        var lowest = before.Keys.Where(c => window.GetPageHost().IsVisualAncestorOf(c) && IsHit(window, c)).MaxBy(c => before[c].Y + c.Bounds.Height)!;

        Set(model, property, value);
        Draw();
        problems.AddRange(Moved(window, before).Select(m => $"eingeblendet: {m}"));
        if (value is string text && !IsShown(window, text))
        {
            problems.Add("Meldung nicht zu sehen");
        }

        // Mit der Meldung im Bild lässt sich auch das unterste Bedienelement noch erreichen.
        lowest.BringIntoView();
        Draw();
        if (!IsHit(window, lowest))
        {
            problems.Add($"verdeckt {Describe(lowest)}");
        }

        Scroll(window, atEnd);
        before = Positions(window);
        Set(model, property, hidden);
        Draw();
        problems.AddRange(Moved(window, before).Select(m => $"ausgeblendet: {m}"));
        return problems;
    }

    private static void Open(Window window, PageViewModel page)
    {
        window.Navigate(page);
        Ui.Pump();
    }

    private static object? Get(object model, string property) => model.GetType().GetProperty(property)!.GetValue(model);

    /// <summary>Setzt auch Eigenschaften, die sonst nur das ViewModel selbst ändert.</summary>
    private static void Set(object model, string property, object? value) =>
        model.GetType().GetProperty(property)!.DeclaringType!.GetProperty(property)!.SetValue(model, value);

    private static IEnumerable<Button> Buttons(Visual view, string text) =>
        view.GetVisualDescendants().OfType<Button>().Where(b => b is { IsEffectivelyVisible: true, Content: string content } && content == text);

    private static void Scroll(Window window, bool toEnd)
    {
        foreach (var scroll in window.GetPageHost().GetVisualDescendants().OfType<ScrollViewer>().ToList())
        {
            scroll.Offset = new Vector(0, toEnd ? Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height) : 0);
        }

        Draw();
    }

    /// <summary>Zweimal zeichnen: Was unter der Maus liegt, sucht Avalonia im zuletzt gezeichneten Bild.</summary>
    private static void Draw()
    {
        Ui.Pump();
        Ui.Pump();
    }

    /// <summary>Lage aller sichtbaren Bedienelemente im Fenster.</summary>
    private static Dictionary<Control, Point> Positions(Window window) =>
        window.GetVisualDescendants().OfType<Control>()
            .Where(c => c.Focusable && c.IsEffectivelyVisible)
            .ToDictionary(c => c, c => c.TranslatePoint(default, window)!.Value);

    private static List<string> Moved(Window window, Dictionary<Control, Point> before) =>
        [.. from now in Positions(window)
            let shift = before.TryGetValue(now.Key, out var old) ? now.Value - old : default
            where Math.Abs(shift.X) > 0.5 || Math.Abs(shift.Y) > 0.5
            group now.Key by shift into same
            select $"{same.Count()} Bedienelemente um {same.Key.X:0.#}/{same.Key.Y:0.#} verschoben, z. B. {Describe(same.First())}"];

    private static void AssertUnmoved(Window window, Dictionary<Control, Point> before, string what)
    {
        Ui.Pump();
        var moved = Moved(window, before);
        Assert.True(moved.Count == 0, $"{what}: {string.Join("; ", moved)}");
    }

    private static string Describe(Control control) =>
        $"{control.GetType().Name} „{control.Name ?? (control as ContentControl)?.Content as string}“";

    /// <summary>Trifft ein Klick in die Mitte dieses Element?</summary>
    private static bool IsHit(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        return window.InputHitTest(centre) is Visual hit && (hit == control || control.IsVisualAncestorOf(hit));
    }

    /// <summary>Steht der Text ganz im Fenster und liegt nichts darüber?</summary>
    private static bool IsShown(Window window, string text) =>
        window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text && t.IsEffectivelyVisible
            && new Rect(window.ClientSize).Contains(new Rect(t.Bounds.Size).TransformToAABB(t.TransformToVisual(window)!.Value))
            && window.InputHitTest(t.TranslatePoint(new Point(3, t.Bounds.Height / 2), window)!.Value) is Visual hit
            && (hit == t || hit.IsVisualAncestorOf(t)));

    private static IEnumerable<AutomationPeer> Peers(Control root)
    {
        var open = new Stack<AutomationPeer>([ControlAutomationPeer.CreatePeerForElement(root)]);
        while (open.TryPop(out var peer))
        {
            yield return peer;
            foreach (var child in peer.GetChildren())
            {
                open.Push(child);
            }
        }
    }
}
