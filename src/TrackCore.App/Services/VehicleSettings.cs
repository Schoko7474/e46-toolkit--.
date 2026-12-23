using System.Text.Json;
using System.Text.Json.Nodes;
using TrackCore.Core.Vehicles;

namespace TrackCore.App.Services;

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
                // JsonNode statt JsonElement: Ein falscher Feldtyp (z. B. "year": null) zählt als „nicht vorhanden“,
                // statt den Programmstart mit einer InvalidOperationException abzubrechen.
                var saved = JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject;
                if (saved?["id"] is JsonValue id && id.TryGetValue(out string? text) && VehicleCatalog.Find(text) is { } vehicle)
                {
                    return saved["year"] is JsonValue year && year.TryGetValue(out int value) ? vehicle.WithYear(value) : vehicle;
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
