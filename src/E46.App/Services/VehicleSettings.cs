using System.Text.Json;
using E46.Core.Vehicles;

namespace E46.App.Services;

/// <summary>Merkt sich das zuletzt gewählte Fahrzeug (Einstellungen/fahrzeug.json).</summary>
public static class VehicleSettings
{
    private static string FilePath => Path.Combine(AppFolders.Get(AppFolders.Settings), "fahrzeug.json");

    public static VehicleSpec Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
                if (doc.RootElement.TryGetProperty("id", out var id) && VehicleCatalog.Find(id.GetString()) is { } vehicle)
                {
                    return doc.RootElement.TryGetProperty("year", out var year) && year.TryGetInt32(out var value) ? vehicle.WithYear(value) : vehicle;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Error("Fahrzeugwahl lesen", ex);
        }

        return VehicleCatalog.Default;
    }

    public static void Save(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new { id = vehicle.Id, year = vehicle.Year, name = vehicle.Name }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Fahrzeugwahl speichern", ex);
        }
    }
}
