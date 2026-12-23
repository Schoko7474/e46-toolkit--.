using System.Text.Json;
using TrackCore.Core.Vehicles;

namespace TrackCore.Diagnostics.Detection;

/// <summary>
/// Vom Benutzer bestätigte Fahrzeuge: Fahrgestellnummer → Modell und Baujahr. Bleibt nur auf diesem Rechner.
/// Bei BMW wird zusätzlich der Typschlüssel (Stelle 4–7) gemerkt, damit ein baugleiches Fahrzeug vorgeschlagen wird.
/// </summary>
public sealed class KnownVehicles(string? path = null)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly Dictionary<string, Entry> _entries = Read(path);

    public sealed record Entry(string Id, int Year);

    public int Count => _entries.Count;

    public VehicleSpec? Find(string? vin) =>
        vin is not null && _entries.TryGetValue(vin, out var entry) ? VehicleCatalog.Find(entry.Id)?.WithYear(entry.Year) : null;

    /// <summary>Fahrzeug mit demselben BMW-Typschlüssel.</summary>
    public VehicleSpec? FindByTypeKey(string? typeKey)
    {
        if (typeKey is null)
        {
            return null;
        }

        var match = _entries.FirstOrDefault(e => VinDecoder.Decode(e.Key)?.TypeKey == typeKey);
        return match.Value is { } entry ? VehicleCatalog.Find(entry.Id)?.WithYear(entry.Year) : null;
    }

    /// <summary>Merkt sich ein bestätigtes Fahrzeug. Gibt false zurück, wenn sich nichts geändert hat.</summary>
    public bool Remember(string vin, VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var entry = new Entry(vehicle.Id, vehicle.Year);
        if (!VinDecoder.IsPlausible(vin) || (_entries.TryGetValue(vin, out var old) && old == entry))
        {
            return false;
        }

        _entries[vin] = entry;
        if (path is not null)
        {
            File.WriteAllText(path, JsonSerializer.Serialize(_entries, Options));
        }

        return true;
    }

    private static Dictionary<string, Entry> Read(string? path)
    {
        try
        {
            if (path is not null && File.Exists(path) &&
                JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path)) is { } entries)
            {
                return new(entries.Where(e => e.Value is { Id.Length: > 0 }), StringComparer.Ordinal);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Unlesbare Datei: ohne gemerkte Fahrzeuge weitermachen, beim nächsten Merken wird sie neu geschrieben.
        }

        return new(StringComparer.Ordinal);
    }
}
