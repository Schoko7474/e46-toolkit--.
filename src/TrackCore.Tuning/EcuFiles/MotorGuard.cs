using System.Globalization;
using TrackCore.Core.Vehicles;

namespace TrackCore.Tuning.EcuFiles;

public enum GuardStatus
{
    Ok,
    Exceeded,

    /// <summary>Ohne Kennfeld-Definition ist keine Aussage möglich – das ist ausdrücklich kein „in Ordnung“.</summary>
    NotCheckable,

    /// <summary>Innerhalb der Grenze, aber nur mit passender Hardware (z. B. verstärkter Kupplung).</summary>
    Caution,
}

/// <summary>Eine Zeile des Motorschutz-Checks.</summary>
/// <param name="Suspected">Mindestens eine der geprüften Adressen ist nur vermutet: Das Ergebnis gilt unter Vorbehalt.</param>
public sealed record GuardRow(string Subject, GuardStatus Status, string Text, bool Suspected = false)
{
    /// <summary>Ergebnis des Prüfstandsmodells (nur in der Zeile zur Abgastemperatur).</summary>
    public ThermalEstimate? Estimate { get; init; }
}

/// <summary>
/// Motorschutz-Check für echte Datenstände. Maßstab ist das eigene Original: Der höchste Serienwert ist die
/// Auslegung des Herstellers, dazu kommt eine feste Reserve. Beim M47TU gelten zusätzlich die festen Grenzen aus
/// <see cref="DamageLimits"/> und eine Schätzung der Abgastemperatur. Was daraus für den Export folgt, entscheidet
/// <see cref="FlashLock"/>.
/// </summary>
public static class MotorGuard
{
    /// <summary>Zeilen, ohne die ein Datenstand für den M47TU nicht beurteilt werden kann.</summary>
    internal const string BoostSubject = "Ladedruck";
    internal const string RailSubject = "Raildruck";
    internal const string LimiterSubject = "Begrenzer";
    internal const string ExhaustSubject = "Abgastemperatur (Modell)";
    internal const string WishSubject = "Fahrerwunsch";

    internal const double RailReserve = 1.05;

    /// <summary>Bis hierher bleibt das Drehmoment in dem Bereich, den Serienkupplung und ZMS im Modell noch halten.</summary>
    private const double LimiterReserve = 1.22;

    /// <summary>Bis hierher mit verstärkter Kupplung, darüber überschritten.</summary>
    private const double LimiterMaximum = 1.33;

    /// <summary>Ab diesem Abstand zur Temperaturgrenze [°C] gibt es einen Hinweis.</summary>
    private const double ExhaustMargin = 25;
    private const double AtmosphereBar = 1.013;
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static IReadOnlyList<GuardRow> Check(byte[] original, byte[] own, MapDefinitionSet? definitions, VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var engine = vehicle.Engine;
        var maps = (definitions?.Maps ?? []).Where(m => m.FitsInto(original.Length) && m.FitsInto(own.Length)).ToList();
        var rows = new List<GuardRow>();
        bool Changed(MapDefinition map) => !Same(map, original, own);
        var limits = ThermalModel.Knows(vehicle) ? DamageLimits.For(vehicle) : null;
        if (engine.Turbocharged)
        {
            var row = Worst(BoostSubject, maps, definitions, MapRole.Boost, Changed, m => Boost(m, original, own, engine.IsPetrol ? 1.3 : 1.2, limits?.BoostRelBar));

            // Eine angehobene Obergrenze zählt mit, ersetzt aber nicht den fehlenden Sollwert.
            if (row.Status != GuardStatus.NotCheckable && maps.Any(m => m.Role == MapRole.BoostCap && Changed(m)))
            {
                var cap = Worst(BoostSubject, maps, definitions, MapRole.BoostCap, Changed, m => Boost(m, original, own, 1.2, limits?.BoostRelBar));
                row = cap.Status == GuardStatus.Ok ? row
                    : row.Status == GuardStatus.Ok ? cap
                    : row with { Text = row.Text + Environment.NewLine + cap.Text, Suspected = row.Suspected || cap.Suspected };
            }

            rows.Add(row);
        }

        if (engine.Injection is InjectionSystem.CommonRail or InjectionSystem.GasolineDirect)
        {
            rows.Add(Worst(RailSubject, maps, definitions, MapRole.Rail, Changed, m => Rail(m, original, own, limits?.RailBar)));
        }

        rows.Add(Worst(LimiterSubject, maps, definitions, MapRole.Limiter, Changed, m => Limiter(m, original, own)));

        // Den Fahrerwunsch kappt der Begrenzer; geprüft wird er nur, wenn die Definition ihn nennt.
        if (maps.Any(m => m.Role == MapRole.DriverWish) || definitions?.Misses.Any(m => m.Pattern.Role == MapRole.DriverWish) == true)
        {
            rows.Add(Worst(WishSubject, maps, definitions, MapRole.DriverWish, Changed, m => Limiter(m, original, own)));
        }

        if (limits is not null)
        {
            rows.Add(Exhaust(original, own, maps, limits));
        }

        return rows;
    }

    /// <summary>Höchster Ladedruck-Sollwert [bar absolut], der für dieses Kennfeld noch zulässig ist.</summary>
    internal static double BoostLimit(double stockBar, double reserve, double? absoluteRelBar) =>
        Math.Min(AtmosphereBar + ((stockBar - AtmosphereBar) * reserve) + 0.05, absoluteRelBar + AtmosphereBar ?? double.MaxValue);

    /// <summary>
    /// Schätzt die Abgastemperatur aus dem Verhältnis von Begrenzer, Ladedruck und Raildruck zum Original. Ohne
    /// lesbare Achsen gibt es keine Aussage.
    /// </summary>
    private static GuardRow Exhaust(byte[] original, byte[] own, List<MapDefinition> maps, DamageLimits limits)
    {
        // Vergleichbar sind nur Begrenzer in Nm; ein Tastverhältnis oder eine Menge hat eine andere Bedeutung.
        var relevant = maps.Where(m => m.Role is MapRole.Boost or MapRole.Rail || (m.Role is MapRole.Limiter or MapRole.DriverWish && m.Unit.Equals("Nm", StringComparison.OrdinalIgnoreCase))).ToList();
        var grids = MapGrid.Read(original, relevant);
        var before = FullLoad.Read(grids, original);
        var after = FullLoad.Read(grids, own);
        GuardRow Open(string text) => new(ExhaustSubject, GuardStatus.NotCheckable, text, relevant.Any(m => m.Suspected));
        if (!before.Has(MapRole.Boost) || !before.Has(MapRole.Limiter))
        {
            return Open("Dafür braucht es Ladedruck-Sollwert und Drehmomentbegrenzer (Nm) mit lesbaren Achsen.");
        }

        if (grids.FirstOrDefault(g => !g.HasSameAxes(original, own)) is { } moved)
        {
            return Open($"{Label(moved.Map)}: Achsen verändert. Die Werte gelten damit an anderen Betriebspunkten als im Original.");
        }

        if (relevant.FirstOrDefault(m => !Same(m, original, own) && grids.All(g => g.Map != m)) is { } unread)
        {
            return Open($"{Label(unread)}: geändert, aber die Achsen sind nicht eindeutig lesbar.");
        }

        var estimate = ThermalModel.Estimate(before, after);
        var status = estimate.EgtAfter > limits.EgtC ? GuardStatus.Exceeded : estimate.EgtAfter > limits.EgtC - ExhaustMargin ? GuardStatus.Caution : GuardStatus.Ok;
        return new GuardRow(ExhaustSubject, status,
            $"{Format(estimate.EgtBefore, "0")} → {Format(estimate.EgtAfter, "0")} °C bei Volllast (Grenze {Format(limits.EgtC, "0")} °C). Prüfstandsmodell mit diesen Werten: {Format(estimate.PowerPs, "0")} PS, {Format(estimate.TorqueNm, "0")} Nm.",
            relevant.Any(m => m.Suspected))
        {
            Estimate = estimate,
        };
    }

    private static bool Same(MapDefinition map, byte[] original, byte[] own) =>
        original.AsSpan(map.Address, map.End - map.Address).SequenceEqual(own.AsSpan(map.Address, map.End - map.Address));

    /// <summary>Schlechtestes Ergebnis über alle Kennfelder einer Art.</summary>
    private static GuardRow Worst(string subject, List<MapDefinition> maps, MapDefinitionSet? definitions, MapRole role, Func<MapDefinition, bool> isChanged, Func<MapDefinition, (GuardStatus Status, string Text)> check)
    {
        var results = maps.Where(m => m.Role == role).Select(m => (Map: m, Changed: isChanged(m), Result: check(m))).ToList();
        if (results.Count == 0)
        {
            var misses = (definitions?.Misses ?? []).Where(m => m.Pattern.Role == role).Select(m => m.Reason).Distinct().ToList();
            return new GuardRow(subject, GuardStatus.NotCheckable, misses.Count == 0
                ? "Kein passendes Kennfeld in der Definition – ohne Adressen (XDF oder CSV) nicht prüfbar."
                : $"Die Vorlage hat {string.Join("; ", misses)}. Nicht prüfbar, bis eine Definition (XDF oder CSV) zu dieser Softwarenummer geladen ist.");
        }

        var suspected = results.Any(r => r.Map.Suspected);
        var status = GuardStatus.Ok;
        var shown = results;
        if (results.Any(r => r.Result.Status == GuardStatus.Exceeded))
        {
            (status, shown) = (GuardStatus.Exceeded, results.Where(r => r.Result.Status == GuardStatus.Exceeded).ToList());
        }
        else if (results.Any(r => r.Result.Status == GuardStatus.NotCheckable))
        {
            // Ein nicht lesbares Kennfeld verdirbt das „in Ordnung“ der übrigen: Es könnte genau das veränderte sein.
            (status, shown) = (GuardStatus.NotCheckable, results.Where(r => r.Result.Status == GuardStatus.NotCheckable).ToList());
        }
        else if (results.Any(r => r.Result.Status == GuardStatus.Caution))
        {
            (status, shown) = (GuardStatus.Caution, results.Where(r => r.Result.Status == GuardStatus.Caution).ToList());
        }
        else if (results.Count > 1)
        {
            // Unveränderte Kennfelder einzeln aufzuzählen verdeckt die geänderten.
            shown = [.. results.Where(r => r.Changed)];
            shown = shown.Count > 0 ? shown : [results[0]];
        }

        var lines = shown.Select(r => $"{Label(r.Map)}: {r.Result.Text}").ToList();
        if (status == GuardStatus.Ok && results.Count > shown.Count)
        {
            lines.Add($"Weitere {results.Count - shown.Count} ohne Änderung.");
        }

        return new GuardRow(subject, status, string.Join(Environment.NewLine, lines), suspected);
    }

    /// <summary>Bei vermuteten Kennfeldern gehört die Adresse dazu, damit man sie nachschlagen kann.</summary>
    private static string Label(MapDefinition map) => map.Suspected ? $"{map.Name} (vermutet, 0x{map.Address:X5})" : map.Name;

    private static (GuardStatus, string) Boost(MapDefinition map, byte[] original, byte[] own, double reserve, double? absoluteRelBar)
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

        var limit = relative ? Math.Min((before * reserve) + 0.05, absoluteRelBar ?? double.MaxValue) : BoostLimit(before, reserve, absoluteRelBar);
        return Rate(after <= limit, $"{Format(before, "0.00")} → {Format(after, "0.00")} bar {(relative ? "relativ" : "absolut")} (Grenze {Format(limit, "0.00")} bar)", map, original, own);
    }

    private static (GuardStatus, string) Rail(MapDefinition map, byte[] original, byte[] own, double? absoluteBar)
    {
        if (Bar(map, original) is not { } before || Bar(map, own) is not { } after)
        {
            return NotReadable(map);
        }

        if (before <= 0)
        {
            return (GuardStatus.NotCheckable, "Der Serienwert ist 0 – Einheit oder Adresse der Definition prüfen.");
        }

        var limit = Math.Min(before * RailReserve, absoluteBar ?? double.MaxValue);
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
            return (GuardStatus.Exceeded, "auf den Höchstwert gesetzt und damit praktisch aufgehoben.");
        }

        if (before.Max() <= 0)
        {
            return (GuardStatus.NotCheckable, "Der Serienwert ist 0 – Einheit oder Adresse der Definition prüfen.");
        }

        var limit = before.Max() * LimiterMaximum;
        var (status, text) = Rate(after.Max() <= limit, $"{Format(before.Max(), "0.#")} → {Format(after.Max(), "0.#")} {map.Unit} (Grenze {Format(limit, "0.#")} {map.Unit})", map, original, own);
        return status == GuardStatus.Ok && after.Max() > before.Max() * LimiterReserve
            ? (GuardStatus.Caution, text + ". So viel Drehmoment verlangt eine verstärkte Kupplung und ein intaktes Zweimassenschwungrad")
            : (status, text);
    }

    private static (GuardStatus, string) Rate(bool ok, string text, MapDefinition map, byte[] original, byte[] own)
    {
        // Ein unverändertes Kennfeld ist auch dann in Ordnung, wenn der Serienwert selbst über der Grenze liegt.
        ok |= Same(map, original, own);

        // Der Höchstwert allein verrät keine Anhebung im unteren Drehzahlbereich.
        var before = map.Read(original)!;
        var after = map.Read(own)!;
        var raise = before.Zip(after).Where(p => p.First > 0).Select(p => ((p.Second / p.First) - 1) * 100).DefaultIfEmpty(0).Max();
        return (ok ? GuardStatus.Ok : GuardStatus.Exceeded, raise > 0.05 ? $"{text}, größte Anhebung einer Zelle {Format(raise, "0.0")} %" : text);
    }

    private static (GuardStatus, string) NotReadable(MapDefinition map) =>
        (GuardStatus.NotCheckable, map.Convert is null ? "Umrechnungsformel der Definition nicht lesbar." : $"Einheit „{map.Unit}“ unbekannt (erwartet: hPa, mbar, bar, kPa, MPa oder psi).");

    /// <summary>Höchstwert in bar (null: Einheit oder Umrechnung unbekannt).</summary>
    internal static double? Bar(MapDefinition map, byte[] file)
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
