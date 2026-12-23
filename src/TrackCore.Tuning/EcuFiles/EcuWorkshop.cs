using System.Globalization;
using System.Text.RegularExpressions;
using TrackCore.Core.Vehicles;

namespace TrackCore.Tuning.EcuFiles;

public enum AreaKind
{
    /// <summary>Kennfeld aus der Definition (eigene Liste oder mitgelieferte Vorlage).</summary>
    DefinedMap,

    /// <summary>Struktur, die wie ein Kennfeld aussieht.</summary>
    GuessedMap,

    /// <summary>Wert einer nachgewiesenen Prüfsumme.</summary>
    Checksum,

    Unknown,
}

/// <summary>Ein geänderter Bereich, soweit möglich einem Kennfeld zugeordnet.</summary>
/// <param name="MinPercent">Kleinste und größte Änderung der Werte in Prozent (null: keine Werte bekannt).</param>
public sealed record ChangedArea(int Start, int Length, int ChangedBytes, AreaKind Kind, string Title, string Detail, double? MinPercent = null, double? MaxPercent = null)
{
    public string AddressText => $"0x{Start:X5}–0x{Start + Length - 1:X5}";

    /// <summary>Beurteilt der Motorschutz-Check dieses Kennfeld?</summary>
    public bool IsJudged { get; init; }
}

/// <summary>Eine Prüfsumme und ob sie in der eigenen Datei stimmt.</summary>
public sealed record ChecksumState(ChecksumBlock Block, bool IsValid);

/// <summary>Vollständiger Vergleich von Original und eigener Datei.</summary>
public sealed record EcuReport(
    EcuFileInfo Original,
    EcuFileInfo Own,
    bool IsComparable,
    IReadOnlyList<BinFinding> Findings,
    IReadOnlyList<ChangedArea> Areas,
    IReadOnlyList<GuardRow> Guard,
    IReadOnlyList<ChecksumState> Checksums)
{
    /// <summary>Benutzte Definition; Muster der Vorlage sind hier schon durch die gefundenen Kennfelder ersetzt.</summary>
    public MapDefinitionSet? Definitions { get; init; }

    /// <summary>Hinweise, dass schon das geladene Original angehoben ist (leer: keine).</summary>
    public IReadOnlyList<string> OriginalTuning { get; init; } = [];

    public int ChangedBytes => Areas.Sum(a => a.ChangedBytes);

    public bool ChecksumsOk => Checksums.Count > 0 && Checksums.All(c => c.IsValid);
}

/// <summary>
/// Kennfeld-Werkstatt: vergleicht einen eigenen Datenstand mit dem ausgelesenen Original, benennt die
/// geänderten Kennfelder, prüft Motorschutz-Werte und Prüfsummen. Reine Dateiarbeit – es wird nichts zum
/// Fahrzeug geschickt. Ob die Datei exportiert werden darf, entscheidet <see cref="FlashLock"/>.
/// </summary>
public static partial class EcuWorkshop
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <param name="liveIdents">Kennungen des verbundenen Fahrzeugs (leer: nicht verbunden).</param>
    public static EcuReport Compare(byte[] original, byte[] own, MapDefinitionSet? definitions, VehicleSpec vehicle, IReadOnlyList<string>? liveIdents = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(vehicle);
        var before = EcuFileInspector.Inspect(original);
        var after = EcuFileInspector.Inspect(own);
        var findings = new List<BinFinding>();
        CheckContent(before, "Das Original", findings);
        CheckContent(after, "Die eigene Datei", findings);
        CheckVehicle(before, vehicle, liveIdents ?? [], findings);
        CheckNumbers(before, after, findings);

        if (original.Length != own.Length)
        {
            findings.Add(new BinFinding(BinFindingLevel.Error, $"Unterschiedliche Größe: Original {before.SizeText}, eigene Datei {after.SizeText}. Ein Vergleich ist nur mit einem gleichartigen Abbild möglich (z. B. beide Male der ganze Flash)."));
            return new EcuReport(before, after, false, findings, [], [], []);
        }

        if (definitions?.Maps.Count(m => !m.FitsInto(original.Length)) is > 0 and var outside)
        {
            findings.Add(new BinFinding(BinFindingLevel.Warning, $"{outside} von {definitions.Maps.Count} Kennfeldern der Definition liegen außerhalb der Datei. Die Definition gehört wahrscheinlich zu einer anderen Software."));
        }

        if (definitions?.Skipped > 0)
        {
            findings.Add(new BinFinding(BinFindingLevel.Info, $"{definitions.Skipped} Einträge der Definition benutzen ein nicht unterstütztes Format und wurden ausgelassen."));
        }

        if (definitions is not null)
        {
            (definitions, var added) = MapSearch.Complete(MapSearch.Resolve(definitions, original), original, vehicle);
            if (added.Count > 0)
            {
                findings.Add(new BinFinding(BinFindingLevel.Info, $"{added.Count} Kennfelder stehen nicht oder anders in deiner Definition. TrackCore hat sie am Aufbau erkannt und prüft sie mit (erstes: {added[0].Name}, 0x{added[0].Address:X5})."));
            }
        }

        var blocks = ChecksumDetector.Detect(original);
        var changes = ByteDiff.Compare(original, own);
        var areas = DescribeChanges(original, own, changes, definitions, blocks);
        CheckAmount(original.Length, changes, findings);
        CheckChecksums(own, blocks, changes, findings);
        CheckStale(original, findings);

        var tuning = definitions is null ? [] : OriginalCheck.FindTuning(original, definitions, vehicle);
        if (tuning.Count > 0)
        {
            findings.Add(new BinFinding(BinFindingLevel.Warning, $"Das Original ist nicht mehr Serie: {string.Join("; ", tuning)}."));
        }

        if (EcuFamilies.IsSigned(before.Family ?? vehicle.Engine.EcuFamily))
        {
            findings.Add(new BinFinding(BinFindingLevel.Warning, $"{before.Family ?? vehicle.Engine.EcuFamily}: Diese Steuergeräte prüfen zusätzlich eine Signatur des Herstellers. Richtige Prüfsummen genügen dort nicht; ein geänderter Datenstand wird ohne Weiteres abgelehnt."));
        }

        return new EcuReport(before, after, true, findings, areas, MotorGuard.Check(original, own, definitions, vehicle), [.. blocks.Select(b => new ChecksumState(b, b.IsValid(own)))])
        {
            Definitions = definitions,
            OriginalTuning = tuning,
        };
    }

    private static void CheckContent(EcuFileInfo info, string subject, List<BinFinding> findings)
    {
        if (info.IsSimulatorFile)
        {
            findings.Add(new BinFinding(BinFindingLevel.Error, $"{subject} ist ein Simulator-Datenstand und passt in kein echtes Steuergerät."));
        }
        else if (info.IsMostlyEmpty)
        {
            findings.Add(new BinFinding(BinFindingLevel.Error, $"{subject} ist fast leer (00 oder FF). Wahrscheinlich ist das Auslesen abgebrochen."));
        }
        else if (info.LooksEncrypted)
        {
            findings.Add(new BinFinding(BinFindingLevel.Error, $"{subject} wirkt verschlüsselt oder komprimiert (Container eines Flash-Werkzeugs?). Kennfelder und Prüfsummen sind so nicht lesbar."));
        }
    }

    private static void CheckVehicle(EcuFileInfo original, VehicleSpec vehicle, IReadOnlyList<string> liveIdents, List<BinFinding> findings)
    {
        if (original.Family is { } family && vehicle.Engine.EcuFamily is { } expected && !EcuFamilies.Same(family, expected))
        {
            findings.Add(new BinFinding(BinFindingLevel.Error, $"Das Original stammt von einem {family}, zum {vehicle.ShortName} gehört laut Katalog ein {expected}. Etikett auf dem Steuergerät prüfen."));
        }

        var live = string.Join(' ', liveIdents);
        foreach (var (label, pattern, inFile) in new[] { ("Hardware", HardwareNumber(), original.HardwareNumbers), ("Software", SoftwareNumber(), original.SoftwareNumbers) })
        {
            var read = pattern.Matches(live).Select(m => m.Value).Distinct().ToList();
            if (read.Count == 0 || inFile.Count == 0)
            {
                continue;
            }

            findings.Add(read.Intersect(inFile).Any()
                ? new BinFinding(BinFindingLevel.Info, $"{label}-Nummer des verbundenen Fahrzeugs steht auch im Original ({string.Join(", ", read.Intersect(inFile))}).")
                : new BinFinding(BinFindingLevel.Error, $"Das verbundene Fahrzeug meldet {label}-Nummer {string.Join(", ", read)}, im Original steht {string.Join(", ", inFile)}. Diese Datei gehört nicht zu diesem Steuergerät."));
        }
    }

    private static void CheckNumbers(EcuFileInfo original, EcuFileInfo own, List<BinFinding> findings)
    {
        if (original.HardwareNumbers.Count > 0 && own.HardwareNumbers.Count > 0 && !original.HardwareNumbers.Intersect(own.HardwareNumbers).Any())
        {
            findings.Add(new BinFinding(BinFindingLevel.Error, $"Andere Hardware: Original {string.Join(", ", original.HardwareNumbers)}, eigene Datei {string.Join(", ", own.HardwareNumbers)}. Die Datei gehört zu einem anderen Steuergerät."));
        }

        if (original.SoftwareNumbers.Count > 0 && own.SoftwareNumbers.Count > 0 && !original.SoftwareNumbers.Intersect(own.SoftwareNumbers).Any())
        {
            findings.Add(new BinFinding(BinFindingLevel.Error, $"Andere Software: Original {string.Join(", ", original.SoftwareNumbers)}, eigene Datei {string.Join(", ", own.SoftwareNumbers)}. Kennfelder liegen dann an anderen Adressen, und die Wegfahrsperre passt womöglich nicht."));
        }
    }

    private static void CheckAmount(int size, IReadOnlyList<DiffRegion> changes, List<BinFinding> findings)
    {
        var changed = changes.Sum(c => c.ChangedBytes);
        if (changed == 0)
        {
            findings.Add(new BinFinding(BinFindingLevel.Info, "Beide Dateien sind identisch."));
        }
        else if (changed > size * 0.05)
        {
            findings.Add(new BinFinding(BinFindingLevel.Warning, string.Create(German, $"{100.0 * changed / size:0.0} % aller Bytes sind anders. Das ist mehr als eine Kennfeldanpassung – vermutlich eine andere Software-Version.")));
        }
    }

    private static void CheckChecksums(byte[] own, IReadOnlyList<ChecksumBlock> blocks, IReadOnlyList<DiffRegion> changes, List<BinFinding> findings)
    {
        if (blocks.Count == 0)
        {
            findings.Add(new BinFinding(BinFindingLevel.Warning, "Am Original ließ sich kein Prüfsummenverfahren nachweisen. TrackCore kann die Prüfsummen dieser Datei weder prüfen noch korrigieren."));
            return;
        }

        var wrong = blocks.Count(b => !b.IsValid(own));
        findings.Add(wrong == 0
            ? new BinFinding(BinFindingLevel.Info, $"Prüfsummen: alle {blocks.Count} am Original nachgewiesenen stimmen.")
            : new BinFinding(BinFindingLevel.Info, $"Prüfsummen: {wrong} von {blocks.Count} stimmen in der eigenen Datei nicht mehr. Der Export rechnet sie neu."));
        if (ChecksumCorrector.Uncovered(changes, blocks) is { Count: > 0 } uncovered)
        {
            findings.Add(new BinFinding(BinFindingLevel.Warning, $"{uncovered.Count} geänderte Bereiche (ab 0x{uncovered[0].Start:X5}) liegen außerhalb der nachgewiesenen Prüfsummen. Dafür kann es weitere geben, die TrackCore nicht kennt."));
        }
    }

    private static void CheckStale(byte[] original, List<BinFinding> findings)
    {
        var stale = ChecksumDetector.FindStale(original).ToLookup(b => ChecksumDetector.HasGap(original, b));
        if (stale.Contains(false))
        {
            findings.Add(new BinFinding(BinFindingLevel.Warning, $"Im Original stimmt die Blocksumme {string.Join(", ", stale[false].Select(s => s.RangeText))} nicht. Ein unverändert ausgelesenes Steuergerät hat keinen solchen Fehler: Die Datei wurde wahrscheinlich schon einmal bearbeitet."));
        }

        if (stale.Contains(true))
        {
            findings.Add(new BinFinding(BinFindingLevel.Warning, $"Im Original fehlen Teile von {string.Join(", ", stale[true].Select(s => s.RangeText))} (nur FF). Das Abbild ist unvollständig. Zum Zurückschreiben taugt es nur, wenn dein Flash-Programm genau so ausliest und schreibt."));
        }
    }

    private static List<ChangedArea> DescribeChanges(byte[] original, byte[] own, IReadOnlyList<DiffRegion> changes, MapDefinitionSet? definitions, IReadOnlyList<ChecksumBlock> blocks)
    {
        var areas = new List<ChangedArea>();
        var named = new List<(int Start, int End)>();
        foreach (var map in (definitions?.Maps ?? []).Where(m => m.FitsInto(original.Length)))
        {
            if (Count(original, own, map.Address, map.End) is var changed and > 0)
            {
                var values = map.Convert is null ? (map.ReadRaw(original)!, map.ReadRaw(own)!) : (map.Read(original)!, map.Read(own)!);
                areas.Add(Describe(map.Address, map.End - map.Address, changed, AreaKind.DefinedMap, map.Suspected ? $"{map.Name} (vermutet)" : map.Name, values) with { IsJudged = map.Role != MapRole.Other });
                named.Add((map.Address, map.End));
            }
        }

        var rest = changes.Where(c => !named.Any(n => c.Start >= n.Start && c.End <= n.End)).ToList();
        foreach (var map in MapFinder.FindChanged(original, rest))
        {
            if (!named.Any(n => n.Start < map.End && n.End > map.DataAddress) && Count(original, own, map.DataAddress, map.End) is var changed and > 0)
            {
                areas.Add(Describe(map.DataAddress, map.End - map.DataAddress, changed, AreaKind.GuessedMap, map.Title, (MapFinder.Values(original, map), MapFinder.Values(own, map))));
                named.Add((map.DataAddress, map.End));
            }
        }

        foreach (var change in rest)
        {
            // Was nach Abzug der benannten Kennfelder übrig bleibt, in Stücken.
            foreach (var (start, end) in Subtract(change.Start, change.End, named))
            {
                if (Count(original, own, start, end) is var changed and > 0)
                {
                    var checksum = blocks.FirstOrDefault(b => b.IsValueAt(start) && b.IsValueAt(end - 1));
                    areas.Add(checksum is null
                        ? new ChangedArea(start, end - start, changed, AreaKind.Unknown, "Unbekannter Bereich", $"{changed} Byte geändert")
                        : new ChangedArea(start, end - start, changed, AreaKind.Checksum, "Prüfsumme", $"für {checksum.RangeText}"));
                }
            }
        }

        areas.Sort((a, b) => a.Start.CompareTo(b.Start));
        return areas;
    }

    private static ChangedArea Describe(int start, int length, int changed, AreaKind kind, string title, (double[] Before, double[] After) values)
    {
        var different = values.Before.Zip(values.After).Where(p => p.First != p.Second).ToList();
        var percent = different.Where(p => p.First != 0).Select(p => ((p.Second / p.First) - 1) * 100).ToList();
        var detail = $"{different.Count} von {values.Before.Length} Werten geändert";
        if (percent.Count == 0)
        {
            return new ChangedArea(start, length, changed, kind, title, detail);
        }

        double low = percent.Min(), high = percent.Max();
        var (from, to) = (low.ToString("+0.0;−0.0;0.0", German), high.ToString("+0.0;−0.0;0.0", German));
        detail += from == to ? $", {to} %" : $", {from} bis {to} %";
        return new ChangedArea(start, length, changed, kind, title, detail, low, high);
    }

    private static int Count(byte[] original, byte[] own, int start, int end)
    {
        var count = 0;
        for (var i = start; i < end; i++)
        {
            count += original[i] != own[i] ? 1 : 0;
        }

        return count;
    }

    private static IEnumerable<(int Start, int End)> Subtract(int start, int end, List<(int Start, int End)> named)
    {
        foreach (var (from, to) in named.Where(n => n.Start < end && n.End > start).OrderBy(n => n.Start))
        {
            if (from > start)
            {
                yield return (start, from);
            }

            start = Math.Max(start, to);
        }

        if (start < end)
        {
            yield return (start, end);
        }
    }

    [GeneratedRegex(@"02(?:81|61)[0-9S][0-9]{5}(?![0-9])")]
    private static partial Regex HardwareNumber();

    [GeneratedRegex(@"10(?:37|39|SW)[0-9]{6}(?![0-9])")]
    private static partial Regex SoftwareNumber();
}
