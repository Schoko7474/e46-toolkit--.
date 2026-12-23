using System.Buffers.Binary;
using System.Globalization;
using TrackCore.Core.Tuning;
using TrackCore.Core.Vehicles;

namespace TrackCore.Tuning.EcuFiles;

/// <summary>Ergebnis einer angewendeten Stufe.</summary>
/// <param name="Data">Neue Datei (null: abgelehnt, siehe <paramref name="Problems"/>).</param>
/// <param name="Steps">Was geändert wurde und was bewusst Serie bleibt.</param>
public sealed record StageResult(StageProfile Profile, byte[]? Data, IReadOnlyList<string> Steps, IReadOnlyList<string> Problems)
{
    public bool Success => Data is not null;
}

/// <summary>
/// Wendet eine Stufe auf das eigene, ausgelesene Original an. Verändert werden nur Werte in sicher erkannten
/// Kennfeldern; Programm, Kennungen, Wegfahrsperren-Daten und alle übrigen Kennfelder bleiben Byte für Byte gleich.
/// Fehlt eines der nötigen Kennfelder oder ist das Original schon verändert, entsteht keine Datei.
/// </summary>
public static class StageBuilder
{
    // Unterhalb dieser Lastanteile bleibt der Datenstand Serie, darüber blendet die Stufe ein.
    private const double LoadFrom = 0.5;
    private const double LoadFull = 0.8;

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private static readonly (MapRole Role, string Name)[] Required =
    [
        (MapRole.Boost, "Ladedruck-Sollwert"),
        (MapRole.Rail, "Raildruck-Sollwert"),
        (MapRole.Limiter, "Drehmomentbegrenzer"),
        (MapRole.DriverWish, "Fahrerwunsch"),
    ];

    /// <param name="definitions">Vorlage oder eigene Adressliste; Muster werden im Original gesucht.</param>
    public static StageResult Build(byte[] original, MapDefinitionSet definitions, VehicleSpec vehicle, StageProfile profile)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(profile);
        StageResult Refuse(params IEnumerable<string> problems) => new(profile, null, [], [.. problems]);

        if (!StageProfiles.Fits(vehicle))
        {
            return Refuse($"Die Stufen sind nur für den M47TU mit EDC16C1 abgestimmt, nicht für {vehicle.Name}.");
        }

        var info = EcuFileInspector.Inspect(original);
        if (info.IsSimulatorFile || info.IsMostlyEmpty || info.LooksEncrypted || (info.Family is { } family && !EcuFamilies.Same(family, "EDC16")))
        {
            return Refuse($"Das Original ist kein lesbares Abbild eines EDC16 ({info.IdentText}).");
        }

        var set = MapSearch.Complete(MapSearch.Resolve(definitions, original), original, vehicle).Set;
        var grids = MapGrid.Read(original, MapSearch.Recognised(set, original));
        var missing = Required.Where(r => grids.All(g => g.Map.Role != r.Role)).Select(r => $"{r.Name} nicht sicher erkannt.{Reason(set, r.Role)}").ToList();
        if (missing.Count > 0)
        {
            return Refuse([.. missing, "Ohne diese Kennfelder entsteht keine Datei. Eine geprüfte Adressliste (CSV oder XDF) zu deiner Softwarenummer hilft weiter."]);
        }

        if (OriginalCheck.FindTuning(original, set, vehicle) is { Count: > 0 } tuning)
        {
            return Refuse([.. tuning, "Dieses Original ist nicht mehr Serie. Eine Stufe darauf würde die vorhandene Anhebung noch einmal erhöhen."]);
        }

        var data = (byte[])original.Clone();
        var steps = new List<string>();
        var touched = new List<MapGrid>();
        var stock = vehicle.StockTune;
        var before = FullLoad.Read(grids, original);
        var peak = before.PeakLimiter();

        double Raise(RpmCurve stage, RpmCurve serial, double rpm) => stage.At(rpm) / serial.At(rpm);
        double Torque(double rpm)
        {
            // Unterhalb von 1750 und oberhalb von 4250 1/min läuft die Anhebung aus: Dort fehlt Luft oder beginnt die Abregelung.
            var ramp = Math.Clamp((rpm - 1000) / 750, 0, 1) * Math.Clamp((4750 - rpm) / 500, 0, 1);
            var serial = before.Limiter(rpm);
            return Math.Max(serial, Math.Min(serial * (1 + ((Raise(profile.Tune.TorqueLimiter, stock.TorqueLimiter, rpm) - 1) * ramp)), peak * profile.TorqueFactor));
        }

        // Ein Begrenzer, der den Zielwert nur an seiner steilen Kante unterschreitet, ist die Drehzahl-Abregelung: nicht anfassen.
        bool HoldsBack(MapGrid grid)
        {
            var values = grid.Map.Read(original)!;
            return Enumerable.Range(0, grid.Rpm.Length).Count(i => grid.Rpm[i] is >= 1750 and <= 4250 && values[grid.Index(i, 0)] < Torque(grid.Rpm[i])) >= 3;
        }

        foreach (var grid in grids)
        {
            var highest = grid.Map.Read(original)!.Max();
            Func<double, double, double, double>? target = grid.Map.Role switch
            {
                // Nur Begrenzer unterhalb des Zielwerts steigen; höher liegende (Getriebe, Bauteile) bleiben, wie sie sind.
                MapRole.Limiter when HoldsBack(grid) => (_, rpm, _) => Torque(rpm),
                MapRole.DriverWish => (value, rpm, load) => Math.Min(value * (1 + ((profile.TorqueFactor - 1) * Math.Clamp((load - LoadFrom) / (1 - LoadFrom), 0, 1))), Torque(rpm)),
                MapRole.Boost => (value, rpm, load) => Math.Min(
                    value * (1 + ((Raise(profile.Tune.BoostTarget, stock.BoostTarget, rpm) - 1) * Blend(load))),
                    Math.Min(profile.BoostMaxHpa, MotorGuard.BoostLimit(highest / 1000, 1.2, DamageLimits.For(vehicle).BoostRelBar) * 1000)),
                MapRole.Rail when profile.RailMaxBar is { } maximum => (value, rpm, load) => Math.Min(
                    value * Math.Min(MotorGuard.RailReserve, 1 + ((Raise(profile.Tune.RailTarget, stock.RailTarget, rpm) - 1) * Blend(load))),
                    Math.Min(maximum, highest * MotorGuard.RailReserve)),
                _ => null,
            };
            if (target is not null && Apply(data, grid, target) is { } step)
            {
                steps.Add(step);
                touched.Add(grid);
            }
        }

        if (touched.Count == 0)
        {
            return Refuse("Kein Kennfeld liegt unter den Werten dieser Stufe; es gibt nichts anzuheben.");
        }

        // Selbstkontrolle: Jedes geänderte Byte muss in einem der angehobenen Kennfelder liegen.
        if (ByteDiff.Compare(original, data).Any(d => !touched.Any(g => d.Start >= g.Map.Address && d.End <= g.Map.End)))
        {
            return Refuse("Selbstkontrolle fehlgeschlagen: Änderung außerhalb der Kennfelder. Es wurde keine Datei erzeugt.");
        }

        var blocked = MotorGuard.Check(original, data, set, vehicle).Where(r => r.Status is GuardStatus.Exceeded or GuardStatus.NotCheckable).ToList();
        if (blocked.Count > 0)
        {
            string[] hint = definitions.Source == EcuTemplates.Edc16C1Name ? [] : ["Vielleicht passt eine Adresse deiner Definition nicht. Versuche es mit der mitgelieferten EDC16C1-Vorlage."];
            return Refuse(["Die Stufe hält die Motorschutz-Grenzen an diesem Original nicht ein:", .. blocked.Select(r => $"{r.Subject}: {r.Text}"), .. hint]);
        }

        if (profile.RailMaxBar is null)
        {
            steps.Add("Raildruck: bleibt Serie.");
        }

        foreach (var cap in set.Maps.Where(m => m.Role == MapRole.BoostCap))
        {
            steps.Add(string.Create(German, $"{cap.Name} (0x{cap.Address:X5}): bleibt Serie und kappt den Ladedruck bei höchstens {cap.Read(original)!.Max():0} hPa."));
        }

        steps.Add("Rauchbegrenzer, Bauteilschutz und alle übrigen Kennfelder: unverändert. Sie können die Stufe am Fahrzeug unter die Zielwerte begrenzen.");
        return new StageResult(profile, data, steps, []);
    }

    private static string Reason(MapDefinitionSet set, MapRole role) =>
        set.Misses.FirstOrDefault(m => m.Pattern.Role == role) is { } miss ? $" Die Vorlage hat {miss.Reason}." : string.Empty;

    private static double Blend(double load) => Math.Clamp((load - LoadFrom) / (LoadFull - LoadFrom), 0, 1);

    /// <summary>Hebt Zellen auf den Zielwert an, senkt nie ab und lässt Null und negative Werte (Schub, Abregelung) stehen.</summary>
    private static string? Apply(byte[] data, MapGrid grid, Func<double, double, double, double> target)
    {
        var map = grid.Map;
        var raw = map.ReadRaw(data)!;
        var values = map.Read(data)!;
        var (changed, high, percent) = (0, values.Max(), 0.0);
        for (var r = 0; r < grid.Rpm.Length; r++)
        {
            for (var l = 0; l < grid.LoadCount; l++)
            {
                var i = grid.Index(r, l);
                if (raw[i] <= 0 || values[i] <= 0)
                {
                    continue;
                }

                var share = grid.Load.Length == 0 ? 1 : grid.Load[l] / grid.Load[^1];

                // Abgerundet, damit kein Zielwert durch Rundung überschritten wird. Alle Muster rechnen ohne Offset.
                var cell = (int)Math.Min(Math.Floor(raw[i] * target(values[i], grid.Rpm[r], share) / values[i]), map.Type == CellType.S16 ? short.MaxValue : ushort.MaxValue - 1);
                if (cell <= raw[i])
                {
                    continue;
                }

                var at = data.AsSpan(map.Address + (2 * i));
                if (map.BigEndian)
                {
                    BinaryPrimitives.WriteUInt16BigEndian(at, (ushort)cell);
                }
                else
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(at, (ushort)cell);
                }

                changed++;
                percent = Math.Max(percent, ((cell / raw[i]) - 1) * 100);
            }
        }

        return changed == 0
            ? null
            : string.Create(German, $"{map.Name} (0x{map.Address:X5}): {changed} von {map.Cells} Werten angehoben, höchstens {percent:0.0} %, Spitze {high:0} → {map.Read(data)!.Max():0} {map.Unit}.");
    }
}
