using System.Globalization;
using TrackCore.Core.Vehicles;

namespace TrackCore.Diagnostics;

/// <summary>Bewertung eines Zylinders.</summary>
public enum CylinderVerdict
{
    /// <summary>Noch nicht bewertbar (Motor steht, kalt oder keine Werte).</summary>
    Unknown,
    Ok,

    /// <summary>Auffällig: beobachten, Gegenprobe machen.</summary>
    Observe,

    /// <summary>Über dem Richtwert: Injektor bzw. PD-Element wahrscheinlich verschlissen.</summary>
    Worn,
}

/// <summary>Werte eines Zylinders (null = nicht verfügbar) und ihre Bewertung.</summary>
public sealed record CylinderBalance(int Cylinder, double? Correction, double? Smoothness, double? SwitchTime, CylinderVerdict Verdict);

/// <summary>
/// Richtwerte für den Zylinderabgleich im warmen Leerlauf. Das sind gängige Werkstatt-Faustwerte,
/// keine Herstellervorgaben für ein bestimmtes Steuergerät.
/// </summary>
/// <param name="Observe">Ab dieser Mengenkorrektur auffällig (Betrag).</param>
/// <param name="Worn">Ab dieser Mengenkorrektur verschlissen (Betrag).</param>
/// <param name="Unit">Einheit der Mengenkorrektur.</param>
/// <param name="Smoothness">Laufruhe: ab dieser Abweichung auffällig [1/min].</param>
/// <param name="SwitchTime">Pumpe-Düse: ab dieser Schaltzeitabweichung verschlissen [µs].</param>
public sealed record InjectorBalanceLimits(double Observe, double Worn, string Unit, double Smoothness, double SwitchTime)
{
    /// <summary>Kühlmitteltemperatur, ab der die Werte aussagekräftig sind [°C].</summary>
    public double MinCoolantC { get; init; } = 70;

    public static InjectorBalanceLimits For(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var engine = vehicle.Engine;
        return engine.IsPetrol ? new(8, 12, engine.InjectorCorrectionUnit, 15, 0)
            : vehicle.IsVag ? new(1.9, 2.8, engine.InjectorCorrectionUnit, 12, 100)
            : new(2.0, 3.0, engine.InjectorCorrectionUnit, 12, 0);
    }
}

/// <summary>Ergebnis der Auswertung über alle Zylinder.</summary>
public sealed record InjectorBalanceReport(
    IReadOnlyList<CylinderBalance> Cylinders,
    bool Valid,
    CylinderVerdict Overall,
    string Headline,
    string Detail,
    IReadOnlyList<string> Hints);

/// <summary>
/// Wertet Mengenkorrektur, Laufruhe und (Pumpe-Düse) Schaltzeitabweichung je Zylinder aus: Der Leerlaufregler
/// gleicht schwache Zylinder mit Mehrmenge aus. Große Korrekturen weisen auf verschlissene Injektoren hin.
/// </summary>
public static class InjectorBalance
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static string CorrectionId(int cylinder) => $"inj_corr_{cylinder}";

    public static string SmoothnessId(int cylinder) => $"smooth_{cylinder}";

    public static string SwitchTimeId(int cylinder) => $"pd_dev_{cylinder}";

    /// <summary>Alle Messwerte, die für die Auswertung gebraucht werden.</summary>
    public static IReadOnlyList<string> SignalsFor(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var cylinders = Enumerable.Range(1, vehicle.Engine.Cylinders).ToList();
        return
        [
            "rpm", "coolant",
            .. cylinders.Select(CorrectionId),
            .. cylinders.Select(SmoothnessId),
            .. vehicle.Engine.IsUnitInjector ? cylinders.Select(SwitchTimeId) : [],
        ];
    }

    /// <param name="vehicle">Fahrzeug (Zylinderzahl, Einspritzsystem, Richtwerte).</param>
    /// <param name="values">Aktuelle Messwerte nach Id.</param>
    /// <param name="trusted">false: Messblock am echten Fahrzeug unbestätigt – Werte zeigen, aber nicht bewerten.</param>
    public static InjectorBalanceReport Evaluate(VehicleSpec vehicle, IReadOnlyDictionary<string, double> values, bool trusted = true)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(values);
        var limits = InjectorBalanceLimits.For(vehicle);
        var rpm = Value(values, "rpm");
        var coolant = Value(values, "coolant");
        var blocker = Blocker(vehicle, limits, rpm, coolant, trusted);

        var cylinders = Enumerable.Range(1, vehicle.Engine.Cylinders)
            .Select(n =>
            {
                var correction = Value(values, CorrectionId(n));
                var smoothness = Value(values, SmoothnessId(n));
                var switchTime = vehicle.Engine.IsUnitInjector ? Value(values, SwitchTimeId(n)) : null;
                var verdict = blocker is not null || correction is null ? CylinderVerdict.Unknown : Judge(limits, correction.Value, smoothness, switchTime);
                return new CylinderBalance(n, correction, smoothness, switchTime, verdict);
            })
            .ToList();

        if (cylinders.All(c => c.Correction is null))
        {
            return new(cylinders, false, CylinderVerdict.Unknown, "Noch keine Werte", "Motor starten und im Leerlauf laufen lassen.", []);
        }

        if (blocker is { } reason)
        {
            return new(cylinders, false, CylinderVerdict.Unknown, reason.Headline, reason.Detail, []);
        }

        var worn = cylinders.Where(c => c.Verdict == CylinderVerdict.Worn).ToList();
        var observe = cylinders.Where(c => c.Verdict == CylinderVerdict.Observe).ToList();
        var part = PartName(vehicle);
        if (worn.Count > 0)
        {
            return new(
                cylinders,
                true,
                CylinderVerdict.Worn,
                $"{part} {Names(worn)} wahrscheinlich verschlissen",
                string.Join(" ", worn.Select(c => Explain(vehicle, limits, c))),
                Hints(vehicle));
        }

        return observe.Count > 0
            ? new(cylinders, true, CylinderVerdict.Observe, $"{Names(observe)} auffällig – beobachten", string.Join(" ", observe.Select(c => Explain(vehicle, limits, c))), Hints(vehicle))
            : new(cylinders, true, CylinderVerdict.Ok, "Alle Zylinder laufen gleichmäßig", string.Create(German, $"Alle Korrekturen liegen unter ±{limits.Observe:0.#} {limits.Unit}."), []);
    }

    private static CylinderVerdict Judge(InjectorBalanceLimits limits, double correction, double? smoothness, double? switchTime)
    {
        var amount = Math.Abs(correction);
        if (amount >= limits.Worn || (limits.SwitchTime > 0 && switchTime is { } us && Math.Abs(us) >= limits.SwitchTime))
        {
            return CylinderVerdict.Worn;
        }

        return amount >= limits.Observe || (smoothness is { } s && Math.Abs(s) >= limits.Smoothness) ? CylinderVerdict.Observe : CylinderVerdict.Ok;
    }

    private static (string Headline, string Detail)? Blocker(VehicleSpec vehicle, InjectorBalanceLimits limits, double? rpm, double? coolant, bool trusted)
    {
        if (!trusted)
        {
            return ("Werte unbestätigt – keine Bewertung", "Die Position dieser Werte im Steuergerät ist an deinem Fahrzeug noch nicht geprüft. Vergleiche sie zuerst mit einem anderen Tester.");
        }

        if (rpm is null or < 400)
        {
            return ("Motor läuft nicht", "Motor starten und im Leerlauf laufen lassen: Der Abgleich arbeitet nur im Leerlauf.");
        }

        if (rpm > vehicle.Engine.IdleRpm + 450)
        {
            return ("Drehzahl zu hoch", "Fuß vom Gas: Der Abgleich arbeitet nur im Leerlauf.");
        }

        return coolant is null || coolant < limits.MinCoolantC
            ? ("Motor noch zu kalt", string.Create(German, $"Werte erst ab {limits.MinCoolantC:0} °C Kühlmittel bewerten{(coolant is { } c ? $" (jetzt {c:0} °C)" : string.Empty)}. Kalt streuen die Zylinder stärker."))
            : null;
    }

    private static string Explain(VehicleSpec vehicle, InjectorBalanceLimits limits, CylinderBalance c)
    {
        var correction = c.Correction ?? 0;
        if (Math.Abs(correction) < limits.Observe)
        {
            return c.SwitchTime is { } us && Math.Abs(us) >= limits.SwitchTime
                ? string.Create(German, $"Zylinder {c.Cylinder}: Schaltzeitabweichung {us:+0;-0} µs, Magnetventil des PD-Elements schaltet ungleichmäßig.")
                : string.Create(German, $"Zylinder {c.Cylinder}: Laufruhe {c.Smoothness ?? 0:+0.0;-0.0} 1/min, die Mengenkorrektur ist unauffällig – {(vehicle.Engine.IsPetrol ? "Zündspule, Zündkerze" : "Glühkerze")} und Kompression prüfen.");
        }

        var number = correction.ToString(vehicle.Engine.IsPetrol ? "+0;-0" : "+0.0;-0.0", German);
        return correction > 0
            ? $"Zylinder {c.Cylinder}: {number} {limits.Unit} – der Zylinder leistet zu wenig, der Regler gibt Menge dazu."
            : $"Zylinder {c.Cylinder}: {number} {limits.Unit} – der Zylinder bekommt zu viel Kraftstoff, der Regler nimmt Menge weg.";
    }

    private static List<string> Hints(VehicleSpec vehicle) => vehicle.Engine switch
    {
        { IsPetrol: true } =>
        [
            "Zündspule und Zündkerze des Zylinders mit einem anderen tauschen: Wandert der Wert mit, liegt es nicht am Injektor.",
            "Kompression messen, bevor ein Hochdruckinjektor ersetzt wird.",
        ],
        { IsUnitInjector: true } =>
        [
            "Kompression messen: Ein schwacher Zylinder zeigt dieselbe Mehrmenge wie ein verschlissenes PD-Element.",
            "Nocken und Rollenkipphebel auf Einlaufspuren ansehen, Dichtringe des PD-Elements prüfen.",
            "Stecker und Kabelbaum im Zylinderkopf prüfen, wenn vor allem die Schaltzeit abweicht.",
        ],
        _ =>
        [
            "Rücklaufmenge aller Injektoren vergleichen (Leak-off-Test): Der auffällige Injektor läuft deutlich mehr zurück.",
            "Injektor mit einem anderen Zylinder tauschen: Wandert der Wert mit, ist es der Injektor – sonst Kompression messen.",
        ],
    };

    private static string PartName(VehicleSpec vehicle) => vehicle.Engine.IsUnitInjector ? "PD-Element" : "Injektor";

    private static string Names(IReadOnlyList<CylinderBalance> cylinders) =>
        cylinders.Count == 1
            ? $"Zylinder {cylinders[0].Cylinder}"
            : $"Zylinder {string.Join(", ", cylinders.Take(cylinders.Count - 1).Select(c => c.Cylinder))} und {cylinders[^1].Cylinder}";

    private static double? Value(IReadOnlyDictionary<string, double> values, string id) => values.TryGetValue(id, out var v) ? v : null;
}
