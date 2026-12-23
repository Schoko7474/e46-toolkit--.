using TrackCore.Core.Vehicles;

namespace TrackCore.Tuning.EcuFiles;

/// <summary>Urteil über den Export einer Datei fürs echte Fahrzeug.</summary>
/// <param name="Locks">Gründe für die Sperre (leer: nicht gesperrt).</param>
/// <param name="Cautions">Punkte, die der Benutzer vor dem Export bestätigen muss.</param>
public sealed record FlashVerdict(IReadOnlyList<string> Locks, IReadOnlyList<string> Cautions)
{
    public bool IsLocked => Locks.Count > 0;

    public bool NeedsConfirmation => !IsLocked && Cautions.Count > 0;
}

/// <summary>
/// Motorschutz-Sperre: entscheidet, ob eine Datei als Flash-Datei gespeichert werden darf. Die Sperre lässt sich in
/// der App nicht übergehen. Beim M47TU gilt auch „nicht prüfbar“ als Sperre, denn was sich nicht beurteilen lässt,
/// könnte genau die gefährliche Änderung sein. Das unveränderte Original bleibt immer erlaubt.
/// </summary>
public static class FlashLock
{
    public static FlashVerdict Judge(EcuReport report, VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(vehicle);
        var locks = report.Findings.Where(f => f.Level == BinFindingLevel.Error).Select(f => f.Text).ToList();
        if (!report.IsComparable)
        {
            return new FlashVerdict(locks.Count > 0 ? locks : ["Original und eigene Datei passen nicht zusammen."], []);
        }

        if (report.ChangedBytes == 0)
        {
            return new FlashVerdict(locks, []);
        }

        var strict = ThermalModel.Knows(vehicle);
        var cautions = report.Findings.Where(f => f.Level == BinFindingLevel.Warning).Select(f => f.Text).ToList();
        if (report.OriginalTuning.Count > 0)
        {
            locks.Add($"Das geladene Original ist nicht mehr Serie: {string.Join("; ", report.OriginalTuning)}. Die Motorschutz-Grenzen lassen sich daran nicht messen.");
        }

        foreach (var row in report.Guard)
        {
            var text = $"{row.Subject}: {row.Text}";
            switch (row.Status)
            {
                case GuardStatus.Exceeded:
                    locks.Add($"{row.Subject} über der Grenze. {row.Text}");
                    break;
                case GuardStatus.NotCheckable when strict && row.Subject != MotorGuard.WishSubject:
                    locks.Add($"{row.Subject} nicht prüfbar. {row.Text}");
                    break;
                case GuardStatus.NotCheckable or GuardStatus.Caution:
                    cautions.Add(text);
                    break;
            }
        }

        if (report.Guard.Any(g => g.Suspected))
        {
            cautions.Add("Die Kennfeld-Adressen sind am Aufbau erkannt, nicht bestätigt. Das Ergebnis des Motorschutz-Checks gilt nur, wenn sie stimmen.");
        }

        var open = report.Areas.Where(a => a.Kind != AreaKind.Checksum && !a.IsJudged).ToList();
        if (open.Count > 0)
        {
            cautions.Add($"{open.Count} geänderte Bereiche gehören zu keinem geprüften Kennfeld (erster: {open[0].AddressText}). Ihre Wirkung auf den Motor kann TrackCore nicht beurteilen.");
        }

        return new FlashVerdict(locks, cautions);
    }
}
