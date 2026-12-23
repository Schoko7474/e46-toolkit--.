using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TrackCore.App.Rendering;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;

namespace TrackCore.App.Views;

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

    /// <summary>LED-Schalter in den Auszug von NCS Expert übernehmen und als FSW_PSW.MAN speichern.</summary>
    private async void OnNcsTrace(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not CodingViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage || !vm.ReadyForNcsTrace())
        {
            return;
        }

        var type = new FilePickerFileType("Auszug von NCS Expert (*.TRC, *.MAN)") { Patterns = ["*.TRC", "*.trc", "*.MAN", "*.man"] };
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "FSW_PSW.TRC des LSZ wählen",
            SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(@"C:\NCSEXPER\WORK"),
            FileTypeFilter = [type, FilePickerFileTypes.All],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        try
        {
            // NCS Expert schreibt ANSI; Latin-1 gibt jedes Byte unverändert zurück.
            if (vm.ApplyToNcsTrace(await File.ReadAllTextAsync(path, Encoding.Latin1)) is not { } text)
            {
                return;
            }

            var target = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Geänderten Auszug speichern",
                SuggestedFileName = "FSW_PSW.MAN",
                DefaultExtension = "MAN",
                SuggestedStartLocation = await files[0].GetParentAsync(),
                FileTypeChoices = [type],
            });
            if (target?.TryGetLocalPath() is not { } targetPath)
            {
                vm.NcsMessage = "Nicht gespeichert.";
                return;
            }

            await File.WriteAllTextAsync(targetPath, text, Encoding.Latin1);
            vm.NcsMessage += $" Gespeichert: {targetPath}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            vm.NcsMessage = "Datei lesen oder schreiben fehlgeschlagen: " + ex.Message;
        }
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
