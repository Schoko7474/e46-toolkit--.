using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace TrackCore.App.Controls;

/// <summary>
/// Platz für Meldungen und Rückfragen am unteren Rand. Er nimmt dem Inhalt darüber nur unten Höhe weg, deshalb bleibt
/// dort beim Ein- und Ausblenden alles an seiner Stelle.
/// </summary>
public sealed class MessageArea : StackPanel
{
    public static readonly StyledProperty<ScrollViewer?> ScrollProperty =
        AvaloniaProperty.Register<MessageArea, ScrollViewer?>(nameof(Scroll));

    public MessageArea() => AddHandler(PointerPressedEvent, OnPreviewPointerPressed, RoutingStrategies.Tunnel);

    /// <summary>Der Bildlauf direkt darüber.</summary>
    public ScrollViewer? Scroll
    {
        get => GetValue(ScrollProperty);
        set => SetValue(ScrollProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ScrollProperty)
        {
            change.GetOldValue<ScrollViewer?>()?.ScrollChanged -= OnScrollChanged;
            change.GetNewValue<ScrollViewer?>()?.ScrollChanged += OnScrollChanged;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        if (Scroll is not { Offset.Y: > 0 } scroll)
        {
            return size;
        }

        // Ganz unten auf der Seite bleibt der Platz einer verschwundenen Meldung leer, bis man zurückscrollt. Sonst rutschte die Seite nach.
        var needed = scroll.Offset.Y + scroll.Viewport.Height + Bounds.Height - scroll.Extent.Height;
        return size.WithHeight(Math.Max(size.Height, needed));
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e) => InvalidateMeasure();

    /// <summary>Erscheint eine Rückfrage unter dem Mauszeiger, darf der zweite Klick eines Doppelklicks sie nicht bestätigen.</summary>
    private static void OnPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.ClickCount > 1 && (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            e.Handled = true;
        }
    }
}
