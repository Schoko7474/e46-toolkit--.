using System.Globalization;

namespace TrackCore.Core.Vehicles;

/// <summary>Diagnoseweg zum echten Fahrzeug.</summary>
public enum LiveLink
{
    /// <summary>BMW DS2 und KWP2000 auf der K-Line (E36, E39, E46), K+DCAN-Kabel mit gebrückten Pins 7 und 8.</summary>
    BmwKLine,

    /// <summary>BMW D-CAN über K+DCAN-Kabel (nicht gebrückt).</summary>
    BmwDcan,

    /// <summary>BMW F-/G-Serie über das ENET-Kabel (Ethernet).</summary>
    BmwEnet,

    /// <summary>VAG KWP1281 auf der K-Line mit 5-Baud-Reizung.</summary>
    VagKwp1281,

    /// <summary>VAG KWP2000 über TP2.0, braucht einen CAN-Adapter (SLCAN).</summary>
    VagTp20,

    /// <summary>VAG UDS über CAN, braucht einen CAN-Adapter (SLCAN).</summary>
    VagUds,
}

/// <summary>Eine Generation im Katalog (z. B. E90). <see cref="Series"/> fasst Generationen zur Baureihe zusammen (3er).</summary>
public sealed record VehicleGeneration(
    string Id,
    string Brand,
    string Series,
    string Name,
    string ShortName,
    int YearFrom,
    int YearTo,
    VehicleFamily Family,
    IReadOnlyList<LiveLink> Links,
    string LightModule,
    string AccessModule,
    IReadOnlyList<string> VinCodes,
    double MassKg,
    string CableNote)
{
    public string YearRange => $"{YearFrom}–{YearTo}";

    public bool IsBmw => Brand == "BMW";

    /// <summary>BMW E- oder F-Baureihe: Prüfstand, Test-Maps und Kennfeld-Werkstatt sind freigeschaltet.</summary>
    public bool IsBmwEOrF => IsBmw && Id[0] is ('e' or 'f');

    public override string ToString() => $"{Name} ({YearRange})";
}

/// <summary>Alle Baureihen in Anzeigereihenfolge (Daten: <c>Data/generations.txt</c>).</summary>
public static class VehicleGenerations
{
    public static IReadOnlyList<VehicleGeneration> All { get; } = [.. DataTable.Read("generations.txt").Select(Parse)];

    private static readonly Dictionary<string, VehicleGeneration> ById = All.ToDictionary(g => g.Id, StringComparer.Ordinal);

    public static IReadOnlyList<string> Brands { get; } = [.. All.Select(g => g.Brand).Distinct()];

    public static VehicleGeneration Get(string id) =>
        ById.TryGetValue(id, out var generation) ? generation : throw new KeyNotFoundException($"Baureihe '{id}' ist nicht bekannt.");

    public static IReadOnlyList<VehicleGeneration> OfBrand(string brand) => [.. All.Where(g => g.Brand == brand)];

    public static string Describe(LiveLink link) => link switch
    {
        LiveLink.BmwKLine => "K-Line (DS2, KWP2000)",
        LiveLink.BmwDcan => "D-CAN",
        LiveLink.BmwEnet => "ENET (Ethernet)",
        LiveLink.VagKwp1281 => "K-Line (KWP1281)",
        LiveLink.VagTp20 => "CAN TP2.0",
        LiveLink.VagUds => "CAN UDS",
        _ => link.ToString(),
    };

    private static VehicleGeneration Parse(string[] f) => new(
        f[0], f[1], f[2], f[3], f[13],
        int.Parse(f[4], CultureInfo.InvariantCulture),
        int.Parse(f[5], CultureInfo.InvariantCulture),
        Enum.Parse<VehicleFamily>(f[6]),
        [.. f[7].Split(',').Select(ParseLink)],
        f[8], f[9],
        f[10].Split(',', StringSplitOptions.RemoveEmptyEntries),
        double.Parse(f[11], CultureInfo.InvariantCulture),
        f[12]);

    private static LiveLink ParseLink(string text) => text switch
    {
        "DS2" => LiveLink.BmwKLine,
        "DCAN" => LiveLink.BmwDcan,
        "ENET" => LiveLink.BmwEnet,
        "KWP1281" => LiveLink.VagKwp1281,
        "TP20" => LiveLink.VagTp20,
        "UDS" => LiveLink.VagUds,
        _ => throw new FormatException($"Unbekannte Diagnoseleitung '{text}'."),
    };
}

/// <summary>Liest die eingebetteten Tabellen (Spalten mit „|“, Zeilen mit „#“ sind Kommentare).</summary>
internal static class DataTable
{
    public static IEnumerable<string[]> Read(string name)
    {
        using var stream = typeof(DataTable).Assembly.GetManifestResourceStream($"TrackCore.Core.Vehicles.{name}")
                           ?? throw new InvalidOperationException($"Tabelle {name} fehlt.");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0 && line[0] != '#')
            {
                yield return line.Split('|');
            }
        }
    }
}
