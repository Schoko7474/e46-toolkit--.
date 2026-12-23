using System.Globalization;
using TrackCore.Core.Vehicles;

namespace TrackCore.Tuning.EcuFiles;

/// <summary>
/// Prüft, ob das „Original“ überhaupt Serie ist. Alle Reserven des Motorschutz-Checks beziehen sich auf Serienwerte;
/// auf einer schon angehobenen Datei wären sie wertlos, und eine Stufe käme obendrauf.
/// </summary>
internal static class OriginalCheck
{
    // Serie laut Auslegung des M47TU: 2400–2450 hPa absolut, 1600 bar Raildruck, rund 370 Nm inneres Moment (330 Nm an der Kurbelwelle).
    private const double MaxBoostBar = 2.50;
    private const double MaxRailBar = 1625;
    private const double MaxTorqueNm = 420;

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Hinweise auf eine frühere Leistungssteigerung (leer: keine, oder der Motor ist nicht bekannt).</summary>
    /// <param name="resolved">Definition mit schon gesuchten Adressen.</param>
    public static IReadOnlyList<string> FindTuning(byte[] original, MapDefinitionSet resolved, VehicleSpec vehicle)
    {
        if (!ThermalModel.Knows(vehicle))
        {
            return [];
        }

        // Bauteilgrenzen dürfen über den Sollwerten liegen; gemessen wird nur an sicher erkannten Sollwerten.
        var maps = MapSearch.Recognised(resolved, original);
        var result = new List<string>();
        var boost = Highest(original, maps, MapRole.Boost);
        if (boost > MaxBoostBar)
        {
            result.Add(string.Create(German, $"Ladedruck-Sollwert {boost:0.00} bar absolut (Serie höchstens {MaxBoostBar:0.00} bar)"));
        }

        var rail = Highest(original, maps, MapRole.Rail);
        if (rail > MaxRailBar)
        {
            result.Add(string.Create(German, $"Raildruck-Sollwert {rail:0} bar (Serie 1600 bar)"));
        }

        var load = FullLoad.Read(MapGrid.Read(original, maps.Where(m => m.Role == MapRole.Limiter && m.Unit.Equals("Nm", StringComparison.OrdinalIgnoreCase))), original);
        if (load.Has(MapRole.Limiter) && load.PeakLimiter() is > MaxTorqueNm and var torque)
        {
            result.Add(string.Create(German, $"Drehmomentbegrenzer lassen {torque:0} Nm zu (Serie rund 370 Nm inneres Moment)"));
        }

        return result;
    }

    private static double Highest(byte[] original, IReadOnlyList<MapDefinition> maps, MapRole role) =>
        maps.Where(m => m.Role == role && m.FitsInto(original.Length)).Select(m => MotorGuard.Bar(m, original) ?? 0).DefaultIfEmpty(0).Max();
}
