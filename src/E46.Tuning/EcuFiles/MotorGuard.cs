using System.Globalization;
using E46.Core.Vehicles;

namespace E46.Tuning.EcuFiles;

public enum GuardStatus
{
    Ok,
    Exceeded,

    /// <summary>Ohne Kennfeld-Definition ist keine Aussage möglich – das ist ausdrücklich kein „in Ordnung“.</summary>
    NotCheckable,
}

/// <summary>Eine Zeile des Motorschutz-Checks.</summary>
public sealed record GuardRow(string Subject, GuardStatus Status, string Text);

/// <summary>
/// Motorschutz-Check für echte Datenstände. Maßstab ist das eigene Original: Der höchste Serienwert ist die
/// Auslegung des Herstellers, dazu kommt eine feste Reserve. Der Check bewertet nur und sperrt nichts.
/// </summary>
public static class MotorGuard
{
    private const double RailReserve = 1.05;
    private const double LimiterReserve = 1.20;
    private const double AtmosphereBar = 1.013;
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static IReadOnlyList<GuardRow> Check(byte[] original, byte[] own, MapDefinitionSet? definitions, VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var engine = vehicle.Engine;
        var maps = (definitions?.Maps ?? []).Where(m => m.FitsInto(original.Length) && m.FitsInto(own.Length)).ToList();
        var rows = new List<GuardRow>();
        if (engine.Turbocharged)
        {
            rows.Add(Worst("Ladedruck", maps, MapRole.Boost, m => Boost(m, original, own, engine.IsPetrol ? 1.3 : 1.2)));
        }

        if (engine.Injection is InjectionSystem.CommonRail or InjectionSystem.GasolineDirect)
        {
            rows.Add(Worst("Raildruck", maps, MapRole.Rail, m => Rail(m, original, own)));
        }

        rows.Add(Worst("Begrenzer", maps, MapRole.Limiter, m => Limiter(m, original, own)));
        return rows;
    }

    /// <summary>Schlechtestes Ergebnis über alle Kennfelder einer Art.</summary>
    private static GuardRow Worst(string subject, List<MapDefinition> maps, MapRole role, Func<MapDefinition, (GuardStatus Status, string Text)> check)
    {
        var results = maps.Where(m => m.Role == role).Select(m => (Map: m, Result: check(m))).ToList();
        if (results.Count == 0)
        {
            return new GuardRow(subject, GuardStatus.NotCheckable, "Kein passendes Kennfeld in der Definition – ohne Adressen (XDF oder CSV) nicht prüfbar.");
        }

        var exceeded = results.Where(r => r.Result.Status == GuardStatus.Exceeded).ToList();
        if (exceeded.Count > 0)
        {
            return new GuardRow(subject, GuardStatus.Exceeded, string.Join(Environment.NewLine, exceeded.Select(r => $"{r.Map.Name}: {r.Result.Text}")));
        }

        // Ein nicht lesbares Kennfeld verdirbt das „in Ordnung“ der übrigen: Es könnte genau das veränderte sein.
        var open = results.Where(r => r.Result.Status == GuardStatus.NotCheckable).ToList();
        return open.Count > 0
            ? new GuardRow(subject, GuardStatus.NotCheckable, string.Join(Environment.NewLine, open.Select(r => $"{r.Map.Name}: {r.Result.Text}")))
            : new GuardRow(subject, GuardStatus.Ok, string.Join(Environment.NewLine, results.Select(r => $"{r.Map.Name}: {r.Result.Text}")));
    }

    private static (GuardStatus, string) Boost(MapDefinition map, byte[] original, byte[] own, double reserve)
    {
        if (Bar(map, original) is not { } before || Bar(map, own) is not { } after)
        {
            return NotReadable(map);
        }

        // Sollwerte stehen bei Motorsteuergeräten absolut in der Datei, außer der Name sagt etwas anderes.
        var relative = map.Name.Contains("relativ", StringComparison.OrdinalIgnoreCase) || map.Name.Contains("überdruck", StringComparison.OrdinalIgnoreCase);
        var ambient = relative ? 0 : AtmosphereBar;
        if (before <= ambient)
        {
            return (GuardStatus.NotCheckable, $"Der Serienwert {Format(before, "0.00")} bar liegt nicht über dem Luftdruck – Einheit oder Adresse der Definition prüfen.");
        }

        var limit = ambient + ((before - ambient) * reserve) + 0.05;
        return Rate(after <= limit, $"{Format(before, "0.00")} → {Format(after, "0.00")} bar {(relative ? "relativ" : "absolut")} (Grenze {Format(limit, "0.00")} bar)", map, original, own);
    }

    private static (GuardStatus, string) Rail(MapDefinition map, byte[] original, byte[] own)
    {
        if (Bar(map, original) is not { } before || Bar(map, own) is not { } after)
        {
            return NotReadable(map);
        }

        if (before <= 0)
        {
            return (GuardStatus.NotCheckable, "Der Serienwert ist 0 – Einheit oder Adresse der Definition prüfen.");
        }

        var limit = before * RailReserve;
        return Rate(after <= limit, $"{Format(before, "0")} → {Format(after, "0")} bar (Grenze {Format(limit, "0")} bar)", map, original, own);
    }

    private static (GuardStatus, string) Limiter(MapDefinition map, byte[] original, byte[] own)
    {
        if (map.Read(original) is not { } before || map.Read(own) is not { } after)
        {
            return NotReadable(map);
        }

        var raw = map.ReadRaw(own)!;
        if (map.RawMaximum is { } maximum && raw.Any(v => v >= maximum) && !map.ReadRaw(original)!.Any(v => v >= maximum))
        {
            return (GuardStatus.Exceeded, "Begrenzer auf den Höchstwert gesetzt und damit praktisch aufgehoben.");
        }

        if (before.Max() <= 0)
        {
            return (GuardStatus.NotCheckable, "Der Serienwert ist 0 – Einheit oder Adresse der Definition prüfen.");
        }

        var limit = before.Max() * LimiterReserve;
        return Rate(after.Max() <= limit, $"{Format(before.Max(), "0.#")} → {Format(after.Max(), "0.#")} {map.Unit} (Grenze {Format(limit, "0.#")} {map.Unit})", map, original, own);
    }

    private static (GuardStatus, string) Rate(bool ok, string text, MapDefinition map, byte[] original, byte[] own)
    {
        // Der Höchstwert allein verrät keine Anhebung im unteren Drehzahlbereich.
        var before = map.Read(original)!;
        var after = map.Read(own)!;
        var raise = before.Zip(after).Where(p => p.First > 0).Select(p => ((p.Second / p.First) - 1) * 100).DefaultIfEmpty(0).Max();
        return (ok ? GuardStatus.Ok : GuardStatus.Exceeded, raise > 0.05 ? $"{text}, größte Anhebung einer Zelle {Format(raise, "0.0")} %" : text);
    }

    private static (GuardStatus, string) NotReadable(MapDefinition map) =>
        (GuardStatus.NotCheckable, map.Convert is null ? "Umrechnungsformel der Definition nicht lesbar." : $"Einheit „{map.Unit}“ unbekannt (erwartet: hPa, mbar, bar, kPa, MPa oder psi).");

    /// <summary>Höchstwert in bar (null: Einheit oder Umrechnung unbekannt).</summary>
    private static double? Bar(MapDefinition map, byte[] file)
    {
        double? factor = map.Unit.Trim().ToLowerInvariant() switch
        {
            "hpa" or "mbar" => 0.001,
            "bar" => 1,
            "kpa" => 0.01,
            "mpa" => 10,
            "psi" => 0.0689476,
            _ => null,
        };
        return factor is { } f && map.Read(file) is { } values ? values.Max() * f : null;
    }

    private static string Format(double value, string format) => value.ToString(format, German);
}
