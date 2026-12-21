using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using E46.App.Rendering;
using E46.App.Services;
using E46.App.ViewModels;

namespace E46.App.Views;

public sealed partial class CodingView : UserControl
{
    public CodingView() => InitializeComponent();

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
