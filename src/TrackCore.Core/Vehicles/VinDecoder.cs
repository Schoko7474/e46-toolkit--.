namespace TrackCore.Core.Vehicles;

/// <summary>Was die Fahrgestellnummer allein verrät.</summary>
/// <param name="Vin">FIN in Großbuchstaben.</param>
/// <param name="Brand">Marke (null = Hersteller nicht im Katalog).</param>
/// <param name="Generations">Baureihen, die zur FIN passen (VAG aus Stelle 7–8; BMW leer).</param>
/// <param name="ModelYear">Modelljahr (nur VAG, Stelle 10). Es beginnt etwa im Sommer des Vorjahres.</param>
/// <param name="TypeKey">BMW-Typschlüssel (Stelle 4–7).</param>
public sealed record VinInfo(string Vin, string? Brand, IReadOnlyList<VehicleGeneration> Generations, int? ModelYear, string? TypeKey);

/// <summary>
/// Zerlegt Fahrgestellnummern. VW-Konzern: Baureihe und Modelljahr stehen in der FIN. BMW: In europäischen
/// FINs steht kein Baujahr, und der Typschlüssel ist ohne Herstellerdatenbank nicht auflösbar. Dafür nutzt
/// die Erkennung zusätzlich Protokoll, Steuergeräte und bereits bestätigte Fahrzeuge.
/// </summary>
public static class VinDecoder
{
    private const string YearCodes = "ABCDEFGHJKLMNPRSTVWXY123456789";
    private const int FirstYear = 1980;

    public static bool IsPlausible(string? vin) =>
        vin is { Length: 17 } && vin.All(c => char.IsAsciiDigit(c) || (char.IsAsciiLetterUpper(c) && c is not ('I' or 'O' or 'Q')));

    public static VinInfo? Decode(string? vin)
    {
        vin = vin?.Trim().ToUpperInvariant();
        if (!IsPlausible(vin))
        {
            return null;
        }

        var maker = vin![..3];
        if (maker is "WBA" or "WBS" or "WBY" or "WBX" or "WB1" or "4US" or "5UX" or "3MW")
        {
            return new VinInfo(vin, "BMW", [], null, vin[3..7]);
        }

        string[] brands = maker switch
        {
            "WVW" or "WV1" or "WV2" or "WVG" or "3VW" or "1VW" or "9BW" or "AAV" => ["VW"],
            "WAU" or "WUA" or "WA1" or "TRU" => ["Audi"],
            "VSS" => ["Seat"],
            "TMB" => ["Škoda"],
            _ => [],
        };
        if (brands.Length == 0)
        {
            return new VinInfo(vin, null, [], null, null);
        }

        var code = vin[6..8];
        var generations = VehicleGenerations.OfBrand(brands[0]).Where(g => g.VinCodes.Contains(code)).ToList();

        // Der Buchstabe wiederholt sich alle 30 Jahre: das Jahr nehmen, in dem es die Baureihe gab.
        // Das Modelljahr läuft dem Kalenderjahr bis zu einem Jahr voraus.
        var year = ModelYear(vin[9]);
        foreach (var candidate in new[] { year, year - YearCodes.Length })
        {
            var fitting = generations.Where(g => candidate >= g.YearFrom && candidate <= g.YearTo + 1).ToList();
            if (fitting.Count > 0)
            {
                return new VinInfo(vin, brands[0], fitting, candidate, null);
            }
        }

        return new VinInfo(vin, brands[0], generations, year, null);
    }

    /// <summary>Modelljahr aus Stelle 10 (30-Jahre-Zyklus, jüngstes mögliches Jahr).</summary>
    public static int? ModelYear(char code)
    {
        var index = YearCodes.IndexOf(code, StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        var year = FirstYear + index;
        return year + YearCodes.Length <= DateTime.Now.Year + 1 ? year + YearCodes.Length : year;
    }

    public static char YearCode(int year) => YearCodes[(year - FirstYear) % YearCodes.Length];
}
