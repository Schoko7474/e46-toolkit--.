using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using TrackCore.App.Controls;
using TrackCore.App.ViewModels;

namespace TrackCore.App.Views;

public sealed partial class ActuatorView : UserControl
{
    public ActuatorView() => InitializeComponent();

    /// <summary>Aus einem Prüfplan geöffnet: gleich zur gemeinten Prüfung oder Adaption springen.</summary>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Dispatcher.UIThread.Post(
            () =>
            {
                var page = DataContext as ActuatorViewModel;
                if (page?.Tests.FirstOrDefault(t => t.IsHighlighted) is { } test)
                {
                    ActuatorTests.Reveal(test);
                }
                else if (page?.Adaptations.FirstOrDefault(a => a.IsHighlighted) is { } adaptation)
                {
                    AdaptationList.Reveal(adaptation);
                }
            },
            DispatcherPriority.Background);
    }
}
