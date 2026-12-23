using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using TrackCore.App.Controls;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Core.Service;
using TrackCore.Simulator;

namespace TrackCore.App.Tests;

/// <summary>Zuklappbare Karten: Überschrift, Knopf „Alle zuklappen“, Seitenwechsel und automatische Sprünge.</summary>
public sealed class CardTests
{
    private static readonly SimulatorOptions Fast = new() { SimulateWireTiming = false };

    private static void Open(Window window, PageViewModel page)
    {
        window.Navigate(page);
        Ui.Pump();
    }

    [AvaloniaFact]
    public async Task Karte_klappt_per_Klick_auf_die_Ueberschrift_und_bleibt_beim_Seitenwechsel_zu()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.State.EnsureSimulatorAsync();
        Open(window, vm.Service);
        await Ui.WaitUntilAsync(() => vm.Service.ServiceItems.Count > 0 && !vm.Service.IsBusy, TimeSpan.FromSeconds(10), "Wartungsanzeige beim Öffnen");
        var view = Ui.FindView<ServiceView>(window);
        var heading = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Service-Intervalle");
        var card = heading.FindAncestorOfType<Expander>()!;
        Assert.True(card.IsExpanded);

        // Der Knopf in der Überschrift arbeitet, ohne die Karte zuzuklappen.
        var read = view.FindControl<Button>("ReadServiceButton")!;
        var clicked = false;
        read.Click += (_, _) => clicked = true;
        Ui.Click(window, read);
        Assert.True(clicked);
        Assert.True(card.IsExpanded);
        await Ui.WaitUntilAsync(() => vm.Service.HasMessage, TimeSpan.FromSeconds(10), "Meldung nach dem Lesen"); // sie schiebt die Seite nach unten

        var height = card.Bounds.Height;
        Ui.Click(window, heading);
        Assert.False(card.IsExpanded);
        Assert.InRange(card.Bounds.Height, 40, height / 2);

        Open(window, vm.Trace);
        Open(window, vm.Service);
        Assert.Same(view, Ui.FindView<ServiceView>(window));
        Assert.False(card.IsExpanded);
        Ui.Click(window, heading);
        Assert.True(card.IsExpanded);
    }

    [AvaloniaFact]
    public async Task Alle_zuklappen_wirkt_auf_jeder_Seite_mit_Karten()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.State.EnsureSimulatorAsync();
        await vm.Connection.ScanCommand.ExecuteAsync(null);
        var without = new List<string>();
        foreach (var page in vm.NavGroups.SelectMany(g => g.Pages).ToList())
        {
            Open(window, page);
            var view = window.GetPageHost().GetVisualDescendants().OfType<UserControl>().First();
            List<Expander> Cards() => [.. view.GetVisualDescendants().OfType<Expander>().Where(e => e.Classes.Contains("card") && e.IsEffectivelyVisible)];
            if (view.GetVisualDescendants().OfType<CollapseAllButton>().SingleOrDefault() is not { } button)
            {
                without.Add(page.Title);
                Assert.Empty(Cards());
                continue;
            }

            // Oben rechts auf der Seite, auch im kleinen Fenster.
            var corner = button.TranslatePoint(new Point(button.Bounds.Width, 0), view)!.Value;
            Assert.InRange(corner.X, view.Bounds.Width - 40, view.Bounds.Width);
            Assert.InRange(corner.Y, 0, 40);

            Assert.Equal("Alle zuklappen", button.Content);
            Assert.Contains(Cards(), c => c.IsExpanded);
            Ui.Click(window, button);
            Assert.NotEmpty(Cards());
            Assert.All(Cards(), c => Assert.False(c.IsExpanded, $"{page.Title}: {c.Header}"));
            Assert.Equal("Alle aufklappen", button.Content);
            if (page is CodingViewModel)
            {
                Ui.Screenshot(window, "54_alles_zugeklappt.png");
            }

            // Bleibt so, auch wenn man zwischendurch auf einer anderen Seite war.
            Open(window, vm.Trace);
            Open(window, page);
            Assert.All(Cards(), c => Assert.False(c.IsExpanded, $"{page.Title}: {c.Header}"));
            Ui.Click(window, button);
            Assert.All(Cards(), c => Assert.True(c.IsExpanded, $"{page.Title}: {c.Header}"));
            Assert.Equal("Alle zuklappen", button.Content);
        }

        Assert.Equal(["Telegramme"], without);
    }

    [AvaloniaFact]
    public async Task Zugeklappte_Karten_oeffnen_sich_fuer_Suche_und_Sprung()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.State.EnsureSimulatorAsync();

        // Funktionssuche in der Codierung
        Open(window, vm.Coding);
        Assert.All(vm.Coding.Ecus, e => Assert.True(e.IsExpanded));
        Ui.Click(window, window.GetVisualDescendants().OfType<CollapseAllButton>().Single());
        Assert.All(vm.Coding.Ecus, e => Assert.False(e.IsExpanded));
        vm.Coding.Filter = "Heimleuchten";
        Assert.Contains(vm.Coding.Ecus, e => e.IsVisible);
        Assert.All(vm.Coding.Ecus, e => Assert.Equal(e.IsVisible, e.IsExpanded));

        // Kachel eines Steuergeräts: springt zu seinem Fehler
        Open(window, vm.Actuators);
        Ui.Click(window, window.GetVisualDescendants().OfType<CollapseAllButton>().Single());
        Open(window, vm.Scan);
        vm.State.Simulator!.Engine.SetFault(SimFault.WheelSpeedFrontLeft, true);
        vm.State.Simulator.Engine.SetFault(SimFault.VntVacuumLeak, true);
        await vm.Scan.ScanCommand.ExecuteAsync(null);
        Ui.Pump();
        var scan = Ui.FindView<VehicleScanView>(window);
        var section = scan.FindControl<Expander>("FaultSection")!;
        section.IsExpanded = false;
        Ui.Pump();
        var tiles = scan.FindControl<ItemsControl>("ModuleTiles")!;
        Ui.Click(window, tiles.ContainerFromItem(vm.Scan.Modules.Single(m => m.EcuId == "DSC"))!);
        AssertShown(window, scan.FindControl<ItemsControl>("FaultList")!.ContainerFromItem(vm.Scan.Faults.Single(f => f.EcuId == "DSC"))!);

        // Sprung aus dem Prüfplan zu einer Adaption, deren Bereich zugeklappt ist
        vm.State.RequestNavigation<ActuatorViewModel>(vm.Actuators.Adaptations.Single(a => a.Adaptation.Id == WorkshopCatalog.AdaptBoost).Adaptation);
        Ui.Pump();
        Assert.Same(vm.Actuators, vm.SelectedPage);
        var cards = Ui.FindView<ActuatorView>(window).GetVisualDescendants().OfType<Expander>().Where(c => c.Classes.Contains("card")).ToList();
        AssertShown(window, cards.Single(c => c.Classes.Contains("target")));
        Assert.Equal(2, cards.Count(c => c.IsExpanded)); // nur das Ziel und sein Bereich
    }

    /// <summary>Aufgeklappt und mit der Überschrift im sichtbaren Teil der Seite.</summary>
    private static void AssertShown(Window window, Control row)
    {
        Ui.Pump();
        var card = row.GetSelfAndVisualDescendants().OfType<Expander>().First();
        Assert.True(card.IsExpanded);
        Assert.True(card.IsEffectivelyVisible);
        Assert.InRange(card.TranslatePoint(default, window)!.Value.Y, 150, window.Height - 100);
    }
}
