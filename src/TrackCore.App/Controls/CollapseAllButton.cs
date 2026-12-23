using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace TrackCore.App.Controls;

/// <summary>Knopf „Alle zuklappen / Alle aufklappen“ für alle Karten (<c>Expander.card</c>) der Seite, auf der er steht.</summary>
public sealed class CollapseAllButton : Button
{
    private UserControl? _page;
    private bool _collapses = true;

    public CollapseAllButton() => ShowText();

    protected override Type StyleKeyOverride => typeof(Button);

    private IEnumerable<Expander> Cards => _page?.GetVisualDescendants().OfType<Expander>().Where(e => e.Classes.Contains("card")) ?? [];

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _page = this.FindAncestorOfType<UserControl>();
        _page?.AddHandler(Expander.ExpandedEvent, OnCardChanged);
        _page?.AddHandler(Expander.CollapsedEvent, OnCardChanged);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _page?.RemoveHandler(Expander.ExpandedEvent, OnCardChanged);
        _page?.RemoveHandler(Expander.CollapsedEvent, OnCardChanged);
        _page = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnClick()
    {
        // Zweimal: Die Karten in einem Bereich können erst mit dem Layout entstehen, wenn er aufgeht.
        for (var level = 0; level < 2; level++)
        {
            foreach (var card in Cards.ToList())
            {
                card.SetCurrentValue(Expander.IsExpandedProperty, !_collapses);
            }

            _page?.UpdateLayout();
        }

        Update();
        base.OnClick();
    }

    private void OnCardChanged(object? sender, RoutedEventArgs e) => Update();

    private void Update()
    {
        _collapses = Cards.Any(c => c is { IsExpanded: true, IsEffectivelyVisible: true });
        ShowText();
    }

    private void ShowText() => Content = _collapses ? "Alle zuklappen" : "Alle aufklappen";
}
