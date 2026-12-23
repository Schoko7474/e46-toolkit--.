using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using TrackCore.App.Rendering;

namespace TrackCore.App.Services;

/// <summary>
/// Welches 3D-Modell die App zeigt: das eingebaute E46 Coupé oder ein importiertes .glb/.obj.
/// Importierte Dateien werden nach <c>Dokumente\TrackCore\3D-Modelle</c> kopiert; die Wahl
/// (Datei, Drehung) steht in <c>Einstellungen\3d-modell.json</c> und überlebt Updates.
/// </summary>
public sealed partial class CarModelLibrary : ObservableObject
{
    private const string SettingsFile = "3d-modell.json";
    private static readonly System.Globalization.CultureInfo German = System.Globalization.CultureInfo.GetCultureInfo("de-DE");

    public CarModelLibrary()
    {
        Current = E46CoupeModel.Instance;
        Description = DescribeBuiltIn();
    }

    [ObservableProperty]
    public partial Model3D Current { get; private set; }

    [ObservableProperty]
    public partial string Description { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>Dateiname im Modellordner (null = eingebautes Modell).</summary>
    public string? FileName { get; private set; }

    public int RotateX { get; private set; }

    public int RotateY { get; private set; }

    public bool IsBuiltIn => FileName is null;

    public static string Folder => AppFolders.Get(AppFolders.Models);

    private static string SettingsPath => Path.Combine(AppFolders.Get(AppFolders.Settings), SettingsFile);

    /// <summary>Gespeicherte Wahl laden (beim Start; Fehler → eingebautes Modell).</summary>
    public async Task LoadSavedAsync()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return;
            }

            var saved = JsonSerializer.Deserialize<Saved>(await File.ReadAllTextAsync(SettingsPath));
            if (saved?.File is { Length: > 0 } file)
            {
                await LoadAsync(file, saved.RotateX, saved.RotateY, persist: false);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Error = "Einstellung für das 3D-Modell konnte nicht gelesen werden – eingebautes Modell aktiv.";
            AppLog.Error("3D-Modell-Einstellung", ex);
        }
    }

    /// <summary>Datei importieren: in den Modellordner kopieren und anzeigen.</summary>
    public async Task<bool> ImportAsync(string sourcePath)
    {
        ArgumentNullException.ThrowIfNull(sourcePath);
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (!ModelImporter.Extensions.Contains(extension))
        {
            Error = "Nur .glb, .gltf und .obj können importiert werden.";
            return false;
        }

        try
        {
            Directory.CreateDirectory(Folder);
            var name = Path.GetFileName(sourcePath);
            var target = Path.Combine(Folder, name);
            if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(sourcePath, target, overwrite: true);

                // Begleitdateien (OBJ: .mtl und Texturen; glTF: .bin) mitnehmen.
                var sourceFolder = Path.GetDirectoryName(sourcePath) ?? ".";
                if (extension is ".obj" or ".gltf")
                {
                    foreach (var companion in Directory.EnumerateFiles(sourceFolder)
                                 .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".mtl" or ".bin" or ".png" or ".jpg" or ".jpeg"))
                    {
                        File.Copy(companion, Path.Combine(Folder, Path.GetFileName(companion)), overwrite: true);
                    }
                }
            }

            return await LoadAsync(name, 0, 0, persist: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"Kopieren fehlgeschlagen: {ex.Message}";
            return false;
        }
    }

    /// <summary>Zurück zum eingebauten E46 Coupé.</summary>
    public void UseBuiltIn()
    {
        FileName = null;
        RotateX = 0;
        RotateY = 0;
        Current = E46CoupeModel.Instance;
        Description = DescribeBuiltIn();
        Error = null;
        Save();
    }

    /// <summary>Importiertes Modell um 90° drehen (Hochachse bzw. Fahrtrichtung korrigieren).</summary>
    public Task<bool> RotateAsync(int dx, int dy) =>
        FileName is { } file ? LoadAsync(file, (RotateX + dx) & 3, (RotateY + dy) & 3, persist: true) : Task.FromResult(false);

    private async Task<bool> LoadAsync(string file, int rotateX, int rotateY, bool persist)
    {
        IsLoading = true;
        Error = null;
        try
        {
            var path = Path.Combine(Folder, file);
            var model = await Task.Run(() => ModelImporter.Load(path, rotateX, rotateY));
            FileName = file;
            RotateX = rotateX;
            RotateY = rotateY;
            Current = model;
            Description = string.Create(German, $"{file}: {model.TriangleCount:N0} Dreiecke")
                + (model.Note is { } note ? $" · {note}" : string.Empty);
            if (persist)
            {
                Save();
            }

            AppLog.Info($"3D-Modell geladen: {file} ({model.TriangleCount} Dreiecke)");
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or FormatException or UnauthorizedAccessException
                                       or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            Error = $"„{file}“ konnte nicht geladen werden: {ex.Message}";
            AppLog.Error($"3D-Modell {file}", ex);
            return false;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new Saved(FileName, RotateX, RotateY), new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("3D-Modell-Einstellung speichern", ex);
        }
    }

    private static string DescribeBuiltIn() =>
        string.Create(German, $"Eingebautes E46 Coupé (Topasblau): {E46CoupeModel.Instance.TriangleCount:N0} Dreiecke · Standlichtringe, Abblendlicht, Blinker, Rück- und Bremslicht leuchten · Räder drehen");

    private sealed record Saved(string? File, int RotateX, int RotateY);
}
