using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Threading;
using TrackCore.App.ViewModels;

namespace TrackCore.App.Views;

public sealed partial class TraceView : UserControl
{
    private TraceViewModel? _viewModel;

    public TraceView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.Entries.CollectionChanged -= OnEntriesChanged;
        }

        _viewModel = DataContext as TraceViewModel;
        if (_viewModel is not null)
        {
            _viewModel.Entries.CollectionChanged += OnEntriesChanged;
        }
    }

    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Automatisch mitscrollen, solange nicht pausiert.
        if (e.Action == NotifyCollectionChangedAction.Add && _viewModel is { IsPaused: false, Entries.Count: > 0 } vm)
        {
            Dispatcher.UIThread.Post(() => EntryList.ScrollIntoView(vm.Entries.Count - 1), DispatcherPriority.Background);
        }
    }
}
