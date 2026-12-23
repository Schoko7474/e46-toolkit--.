using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace TrackCore.App.Controls;

public static class Cards
{
    /// <summary>Öffnet die Karte dieses Eintrags samt den Bereichen, in denen die Liste steckt, und springt zu ihr.</summary>
    public static void Reveal(this ItemsControl list, object item)
    {
        foreach (var section in list.GetLogicalAncestors().OfType<Expander>())
        {
            section.SetCurrentValue(Expander.IsExpandedProperty, true);
            section.UpdateLayout(); // In einem zugeklappten Bereich entstehen die Karten erst mit dem Layout.
        }

        if (list.ContainerFromItem(item)?.GetVisualDescendants().OfType<Expander>().FirstOrDefault() is { } card)
        {
            card.SetCurrentValue(Expander.IsExpandedProperty, true);
            Dispatcher.UIThread.Post(card.BringIntoView, DispatcherPriority.Background); // erst nach dem Layout stimmt die Position
        }
    }
}
