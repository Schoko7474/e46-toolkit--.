using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using E46.App.Rendering;
using E46.App.Services;
using E46.App.ViewModels;

namespace E46.App.Views;

public sealed partial class CodingView : UserControl
{
    private const double PreviewStep = 90;
    private const double PreviewMin = 200;

    public CodingView() => InitializeComponent();

    private void OnPreviewSmaller(object? sender, RoutedEventArgs e) => ResizePreview(-PreviewStep);

    private void OnPreviewLarger(object? sender, RoutedEventArgs e) => ResizePreview(PreviewStep);

    /// <summary>Vorschau in Schritten vergrößern/verkleinern (zusätzlich zum Ziehen am Splitter).</summary>
    internal double PreviewHeight => LeftGrid.RowDefinitions[0].ActualHeight;

    internal void ResizePreview(double delta)
    {
        var row = LeftGrid.RowDefinitions[0];
        var current = row.ActualHeight > 0 ? row.ActualHeight : row.Height.Value;
        var max = Math.Max(PreviewMin, LeftGrid.Bounds.Height - 130);
        row.Height = new GridLength(Math.Clamp(current + delta, PreviewMin, max));
    }

    private async void OnImportModel(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not CodingViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "3D-Modell importieren",
            AllowMultiple = false,
            SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(AppFolders.Get(AppFolders.Models)),
            FileTypeFilter =
            [
                new FilePickerFileType("3D-Modell (*.glb, *.gltf, *.obj)") { Patterns = [.. ModelImporter.Extensions.Select(x => "*" + x)] },
                FilePickerFileTypes.All,
            ],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        await vm.ImportModelAsync(path);
    }
}
