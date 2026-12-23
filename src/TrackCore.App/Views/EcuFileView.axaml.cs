using System.Text;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;

namespace TrackCore.App.Views;

/// <summary>Kennfeld-Werkstatt: Dateidialoge; alles andere steht im ViewModel.</summary>
public sealed partial class EcuFileView : UserControl
{
    private static readonly FilePickerFileType BinFiles = new("Datenstand (*.bin)") { Patterns = ["*.bin", "*.ori", "*.mod"] };
    private static readonly FilePickerFileType Definitions = new("Kennfeld-Definition (*.xdf, *.csv)") { Patterns = ["*.xdf", "*.csv"] };

    /// <summary>Überschrift von Schritt 2: Stufen gibt es nur für das EDC16C1.</summary>
    public static FuncValueConverter<bool, string> StepTwoTitle { get; } = new(stages => stages ? "2. Tuning-Stufe" : "2. Eigene Datei");

    public EcuFileView() => InitializeComponent();

    private async void OnLoadOriginal(object? sender, RoutedEventArgs e) =>
        await LoadAsync("Original laden", BinFiles, (vm, name, data, path) => vm.LoadOriginalAsync(name, data, path));

    private async void OnLoadOwn(object? sender, RoutedEventArgs e) =>
        await LoadAsync("Eigene Datei laden", BinFiles, (vm, name, data, _) => vm.LoadOwnAsync(name, data));

    private async void OnLoadDefinition(object? sender, RoutedEventArgs e) =>
        await LoadAsync("Kennfeld-Definition laden", Definitions, (vm, name, data, _) => vm.LoadDefinitionAsync(name, Encoding.UTF8.GetString(data)));

    private async Task LoadAsync(string title, FilePickerFileType type, Func<EcuFileViewModel, string, byte[], string?, Task> load)
    {
        if (DataContext is not EcuFileViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(AppFolders.Get(AppFolders.Maps)),
                FileTypeFilter = [type, FilePickerFileTypes.All],
            });
            if (files.Count == 0)
            {
                return;
            }

            await using var stream = await files[0].OpenReadAsync();
            if (stream.CanSeek && stream.Length > EcuFileViewModel.MaxFileBytes)
            {
                vm.ReportError($"„{files[0].Name}“ ist größer als 16 MiB – das ist kein Abbild eines Motorsteuergeräts.");
                return;
            }

            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            await load(vm, files[0].Name, buffer.ToArray(), files[0].TryGetLocalPath());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            vm.ReportError($"Datei konnte nicht gelesen werden: {ex.Message}");
        }
    }

    private async void OnCorrect(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not EcuFileViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage || vm.BuildCorrected() is not { } data)
        {
            return;
        }

        try
        {
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Korrigierte Datei speichern",
                SuggestedFileName = vm.SuggestedFileName,
                DefaultExtension = "bin",
                SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(AppFolders.Get(AppFolders.Maps)),
                FileTypeChoices = [BinFiles],
            });
            if (file is null)
            {
                return;
            }

            if (vm.IsOriginal(file.TryGetLocalPath()))
            {
                vm.ReportError("Das ist die Originaldatei. Bitte einen anderen Namen wählen – das Original wird nie überschrieben.");
                return;
            }

            await using (var stream = await file.OpenWriteAsync())
            {
                stream.SetLength(0);
                await stream.WriteAsync(data);
            }

            await vm.ReportSavedAsync(file.Name, data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            vm.ReportError($"Datei konnte nicht gespeichert werden: {ex.Message}");
        }
    }
}
