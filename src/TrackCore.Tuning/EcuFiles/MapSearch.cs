using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using TrackCore.Core.Vehicles;

namespace TrackCore.Tuning.EcuFiles;

/// <summary>Wertebereich einschließlich beider Grenzen.</summary>
public readonly record struct ValueRange(double From, double To)
{
    public bool Contains(double value) => value >= From && value <= To;
}

/// <summary>Beschreibung eines Kennfelds ohne Adresse: So sieht es im Datenstand aus.</summary>
/// <param name="Rows">Anzahl der Stützstellen der einen Achse (1 = Kennlinie).</param>
/// <param name="Columns">Anzahl der Stützstellen der anderen Achse.</param>
/// <param name="Peak">Hier liegt der größte Wert (umgerechnet).</param>
/// <param name="Lowest">Hier liegt der kleinste Wert (umgerechnet).</param>
/// <param name="RpmEnd">Letzte Stützstelle der Drehzahlachse.</param>
/// <param name="SecondEnd">Letzte Stützstelle der anderen Achse als Rohwert (null bei Kennlinien).</param>
public sealed record MapPattern(
    string Name,
    MapRole Role,
    ValueRange Rows,
    ValueRange Columns,
    CellType Type,
    bool BigEndian,
    double Factor,
    double Offset,
    string Unit,
    ValueRange Peak,
    ValueRange Lowest,
    ValueRange RpmEnd,
    ValueRange? SecondEnd);

/// <summary>Ein Muster, zu dem es keinen brauchbaren Treffer gab.</summary>
public sealed record PatternMiss(MapPattern Pattern, string Reason);

/// <summary>
/// Sucht Kennfelder am Aufbau im ganzen Datenstand: Anzahl der Stützstellen, steigende Drehzahlachse, zweite
/// Achse, glatter Verlauf und Werte im erwarteten Bereich. Treffer sind Vermutungen und bleiben als solche
/// gekennzeichnet; wird nichts Passendes gefunden, steht das im Ergebnis. Geraten wird nicht.
/// </summary>
public static class MapSearch
{
    internal const int MaxAxis = 32;

    /// <summary>Mehr Treffer bedeuten, dass das Muster diesen Datenstand nicht eindeutig beschreibt.</summary>
    private const int MaxHits = 12;

    /// <summary>Drehzahlachsen beginnen bei 0 oder knapp unter Leerlauf.</summary>
    private const int MaxRpmStart = 1500;

    /// <summary>Kennfelder einer Funktion liegen im Datenstand dicht beieinander; so weit reicht eine Gruppe.</summary>
    private const int GroupBytes = 0x1000;

    /// <summary>
    /// Erst ab so vielen Treffern in einer Gruppe gilt der Zweck als erkannt. Einzelne Kennfelder mit ähnlichen Zahlen
    /// gehören in echten Datenständen oft zu ganz anderen Funktionen (nachgesehen an sechs Dateien des M47TU);
    /// Sollwerte und Begrenzer kommen dagegen in mehreren Ausführungen hintereinander vor.
    /// </summary>
    private static int MinimumGroup(MapRole role) => role switch
    {
        MapRole.Limiter => 3,
        MapRole.Boost or MapRole.Rail or MapRole.DriverWish => 2,
        _ => 1,
    };

    /// <summary>Ersetzt die Muster der Definition durch die im Original gefundenen Kennfelder.</summary>
    public static MapDefinitionSet Resolve(MapDefinitionSet definitions, byte[] original)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(original);
        List<MapDefinition> maps = [.. definitions.Maps.Select(m => WithRole(original, m))];
        if (definitions.Patterns.Count == 0)
        {
            return definitions with { Maps = maps };
        }

        var misses = new List<PatternMiss>();
        foreach (var pattern in definitions.Patterns)
        {
            var hits = Find(original, pattern);
            if (MinimumGroup(pattern.Role) > 1 && hits.Count > 0)
            {
                var group = Group(hits, pattern.Role);
                maps.AddRange(hits.Except(group).Select(h => h with { Name = OpenPurposeName, Role = MapRole.Other }));
                if (group.Count == 0)
                {
                    misses.Add(new PatternMiss(pattern, $"nur einzelne Stellen mit diesem Aufbau gefunden ({string.Join(", ", hits.Take(3).Select(h => $"0x{h.Address:X5}"))}), deren Zweck nicht sicher ist"));
                    continue;
                }

                hits = group;
            }

            if (hits.Count is 0 or > MaxHits)
            {
                misses.Add(new PatternMiss(pattern, hits.Count == 0
                    ? "im Original nichts mit diesem Aufbau gefunden"
                    : $"{hits.Count} mögliche Stellen, also nicht eindeutig"));
                continue;
            }

            maps.AddRange(hits.Select((h, i) => hits.Count == 1 ? h : h with { Name = $"{h.Name} {i + 1}" }));
        }

        return definitions with { Maps = maps, Patterns = [], Misses = misses };
    }

    /// <summary>Name für Stellen, die nur zum Aufbau passen, aber keiner Gruppe angehören.</summary>
    internal const string OpenPurposeName = "Kennfeld, Zweck offen";

    /// <summary>
    /// Größte Gruppe benachbarter Treffer (leer: keine groß genug, oder zwei gleich große). Sollwert-Kennfelder einer
    /// Gruppe haben außerdem dieselbe Größe. Eingabe nach Adresse sortiert.
    /// </summary>
    private static List<MapDefinition> Group(IReadOnlyList<MapDefinition> hits, MapRole role)
    {
        List<MapDefinition> best = [];
        var tie = false;
        foreach (var candidates in hits.GroupBy(h => role == MapRole.Limiter ? (0, 0) : (h.Rows, h.Columns)).Select(g => g.ToList()))
        {
            for (var i = 0; i < candidates.Count; i++)
            {
                var group = candidates.Skip(i).TakeWhile(h => h.End - candidates[i].Address <= GroupBytes).ToList();
                if (group.Count > best.Count)
                {
                    (best, tie) = (group, false);
                }
                else if (group.Count == best.Count && !group.Any(best.Contains))
                {
                    tie = true;
                }
            }
        }

        return best.Count >= MinimumGroup(role) && !tie ? best : [];
    }

    /// <summary>
    /// Bei Kennfeldern aus einer eigenen Definition zählt der Aufbau mehr als die Bezeichnung: Eine „Max Boost Limit“
    /// genannte Obergrenze ist kein Sollwert. Vermutete Einträge behalten ihre Zuordnung, und wessen Zweck offen ist,
    /// der bleibt offen: Ähnliche Zahlen allein belegen ihn nicht.
    /// </summary>
    private static MapDefinition WithRole(byte[] original, MapDefinition map) =>
        !map.Suspected && map.Role != MapRole.Other && Setpoints.Value.FirstOrDefault(p => Matches(original, map, p)) is { } pattern ? map with { Role = pattern.Role } : map;

    private static readonly Lazy<IReadOnlyList<MapPattern>> Setpoints = new(() => [.. EcuTemplates.Edc16C1().Patterns.Where(p => p.Role != MapRole.Limiter)]);

    /// <summary>
    /// Ergänzt beim EDC16C1 des M47TU eine eigene Definition um Kennfelder, die die Vorlage im Original erkennt und die
    /// dort fehlen oder anders eingetragen sind. Sonst bliebe ein überhöhtes Kennfeld ungeprüft, nur weil die geladene
    /// Liste es nicht kennt oder zu einer anderen Software gehört.
    /// </summary>
    /// <param name="resolved">Definition mit schon gesuchten Adressen.</param>
    internal static (MapDefinitionSet Set, IReadOnlyList<MapDefinition> Added) Complete(MapDefinitionSet resolved, byte[] original, VehicleSpec vehicle)
    {
        if (!EcuTemplates.IsMadeFor(vehicle) || resolved.Source == EcuTemplates.Edc16C1Name)
        {
            return (resolved, []);
        }

        // Ein Eintrag der eigenen Liste genügt, wenn er an derselben Stelle steht und zum Muster passt; der Zahlentyp darf abweichen.
        var template = EcuTemplates.Edc16C1();
        var added = Resolve(template, original).Maps
            .Where(f => f.Role != MapRole.Other && !resolved.Maps.Any(m => m.Address == f.Address && template.Patterns.Any(p => p.Role == m.Role && m.Role == f.Role && Matches(original, m, p))))
            .ToList();
        return added.Count == 0 ? (resolved, added) : (resolved with { Maps = [.. resolved.Maps, .. added] }, added);
    }

    /// <summary>
    /// Kennfelder, deren Zweck als gesichert gilt: Aufbau und Werte passen zum Muster ihrer Art. Eine nur vermutete
    /// Adresse muss außerdem die Suche im Original selbst wieder ergeben.
    /// </summary>
    internal static IReadOnlyList<MapDefinition> Recognised(MapDefinitionSet resolved, byte[] original)
    {
        var template = EcuTemplates.Edc16C1();
        var found = resolved.Maps.Any(m => m.Suspected) ? Resolve(template, original).Maps : [];
        return [.. resolved.Maps.Where(m => template.Patterns.Any(p => p.Role == m.Role && Matches(original, m, p)) &&
                                            (!m.Suspected || found.Any(f => f.Role == m.Role && f.Address == m.Address)))
            .DistinctBy(m => m.Address)];
    }

    /// <summary>Hat dieses Kennfeld an seiner Adresse wirklich den Aufbau, den das Muster beschreibt?</summary>
    internal static bool Matches(byte[] data, MapDefinition map, MapPattern pattern)
    {
        if (map.Type != pattern.Type || map.BigEndian != pattern.BigEndian || !map.FitsInto(data.Length))
        {
            return false;
        }

        var at = map.Address - (pattern.SecondEnd is null ? 2 + (2 * map.Cells) : 4 + (2 * (map.Rows + map.Columns)));
        var hit = at < 0 ? null : pattern.SecondEnd is null ? Curve(data, at, pattern) : Map(data, at, pattern);
        return hit is not null && hit.Address == map.Address && hit.End == map.End;
    }

    /// <summary>Alle Stellen, die zum Muster passen, nach Adresse.</summary>
    internal static IReadOnlyList<MapDefinition> Find(byte[] data, MapPattern pattern)
    {
        var hits = new List<MapDefinition>();
        var at = 0;
        while (at + 4 < data.Length)
        {
            var hit = pattern.SecondEnd is null ? Curve(data, at, pattern) : Map(data, at, pattern);
            if (hit is null)
            {
                at += 2;
                continue;
            }

            hits.Add(hit);
            at = (hit.End + 1) & ~1;
        }

        return hits;
    }

    private static MapDefinition? Curve(byte[] data, int at, MapPattern pattern)
    {
        var count = Cell(data, at, pattern.BigEndian);
        if (count < 2 || !pattern.Columns.Contains(count))
        {
            return null;
        }

        var values = at + 2 + (2 * count);
        if (values + (2 * count) > data.Length || !IsRpmAxis(data, at + 2, count, pattern) ||
            IsMapHeader(data, at, pattern.BigEndian) || IsMapHeader(data, at - 2, pattern.BigEndian))
        {
            return null;
        }

        var cells = Read(data, values, count, pattern);
        var (low, high) = (cells.Min(), cells.Max());

        // Ein Begrenzer steigt an und fällt zur Höchstdrehzahl hin ab; eine nur steigende Reihe ist eine Achse.
        if (!pattern.Peak.Contains(high) || !pattern.Lowest.Contains(low) || cells[^1] > 0.95 * high)
        {
            return null;
        }

        var travel = cells.Zip(cells.Skip(1)).Sum(p => Math.Abs(p.Second - p.First));
        return travel <= 2.5 * (high - low) ? Create(pattern, values, 1, count) : null;
    }

    private static MapDefinition? Map(byte[] data, int at, MapPattern pattern)
    {
        var first = Cell(data, at, pattern.BigEndian);
        var second = Cell(data, at + 2, pattern.BigEndian);
        var fits = (pattern.Columns.Contains(first) && pattern.Rows.Contains(second)) || (pattern.Rows.Contains(first) && pattern.Columns.Contains(second));
        if (first < 2 || second < 2 || !fits)
        {
            return null;
        }

        var secondAxis = at + 4 + (2 * first);
        var values = secondAxis + (2 * second);
        if (values + (2 * first * second) > data.Length)
        {
            return null;
        }

        // Welche Achse zuerst steht, ist je nach Kennfeld verschieden.
        bool rpmFirst;
        if (IsRpmAxis(data, at + 4, first, pattern) && IsSecondAxis(data, secondAxis, second, pattern))
        {
            rpmFirst = true;
        }
        else if (IsRpmAxis(data, secondAxis, second, pattern) && IsSecondAxis(data, at + 4, first, pattern))
        {
            rpmFirst = false;
        }
        else
        {
            return null;
        }

        var cells = Read(data, values, first * second, pattern);
        var (low, high) = (cells.Min(), cells.Max());
        if (!pattern.Peak.Contains(high) || !pattern.Lowest.Contains(low))
        {
            return null;
        }

        // Ebenso offen ist, ob die Werte zeilen- oder spaltenweise abgelegt sind: Die glattere Lesart zählt.
        var byRows = Roughness(cells, first, second);
        var byColumns = Roughness(cells, second, first);
        var range = high - low;
        if (Math.Min(byRows, byColumns) >= 0.22 * range)
        {
            return null;
        }

        if (pattern.Role is MapRole.Boost or MapRole.Rail or MapRole.DriverWish or MapRole.BoostCap)
        {
            // Mit der Last (Menge, Drehmoment, Pedal) müssen diese Sollwerte steigen, die Obergrenze mit dem Luftdruck.
            // Quadratische Kennfelder lesen sich in beiden Richtungen gleich glatt; dort gilt die Bosch-Ablage (zweite Achse zuerst).
            var fastIsFirst = byRows < byColumns;
            var rise = Rise(cells, first, second, fastIsFirst, alongFirst: !rpmFirst);
            if (rise < 0.1 * range)
            {
                return null;
            }
        }

        return Create(pattern, values, second, first);
    }

    private static MapDefinition Create(MapPattern pattern, int address, int rows, int columns) =>
        new(pattern.Name, pattern.Role, address, rows, columns, pattern.Type, pattern.BigEndian, pattern.Unit, x => (x * pattern.Factor) + pattern.Offset, Suspected: true);

    private static bool IsRpmAxis(byte[] data, int at, int count, MapPattern pattern) =>
        Cell(data, at, pattern.BigEndian) <= MaxRpmStart &&
        pattern.RpmEnd.Contains(Cell(data, at + (2 * (count - 1)), pattern.BigEndian)) &&
        Rising(data, at, count, pattern.BigEndian);

    private static bool IsSecondAxis(byte[] data, int at, int count, MapPattern pattern)
    {
        var end = Cell(data, at + (2 * (count - 1)), pattern.BigEndian);
        return pattern.SecondEnd!.Value.Contains(end) && Cell(data, at, pattern.BigEndian) < 0.9 * end && Rising(data, at, count, pattern.BigEndian);
    }

    /// <summary>
    /// Beginnt hier ein Kennfeld mit zwei Achsen? Dessen Kopf und erste Achse sehen, um ein Wort versetzt gelesen,
    /// wie eine Kennlinie aus.
    /// </summary>
    private static bool IsMapHeader(byte[] data, int at, bool bigEndian)
    {
        if (at < 0 || at + 4 > data.Length)
        {
            return false;
        }

        var (first, second) = (Cell(data, at, bigEndian), Cell(data, at + 2, bigEndian));
        return first is >= 2 and <= MaxAxis && second is >= 2 and <= MaxAxis && at + 4 + (2 * (first + second)) <= data.Length &&
               Rising(data, at + 4, first, bigEndian) && Rising(data, at + 4 + (2 * first), second, bigEndian);
    }

    internal static bool Rising(byte[] data, int at, int count, bool bigEndian)
    {
        for (var i = 1; i < count; i++)
        {
            if (Cell(data, at + (2 * i), bigEndian) <= Cell(data, at + (2 * (i - 1)), bigEndian))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Mittlerer Sprung zwischen Nachbarwerten, wenn <paramref name="fast"/> Werte je Zeile stehen.</summary>
    internal static double Roughness(double[] cells, int fast, int slow)
    {
        double sum = 0;
        var count = 0;
        for (var s = 0; s < slow; s++)
        {
            for (var f = 0; f < fast; f++)
            {
                var here = cells[(s * fast) + f];
                if (f > 0)
                {
                    sum += Math.Abs(here - cells[(s * fast) + f - 1]);
                    count++;
                }

                if (s > 0)
                {
                    sum += Math.Abs(here - cells[((s - 1) * fast) + f]);
                    count++;
                }
            }
        }

        return sum / count;
    }

    /// <summary>Mittelwert im oberen minus Mittelwert im unteren Drittel entlang einer Achse.</summary>
    private static double Rise(double[] cells, int first, int second, bool fastIsFirst, bool alongFirst)
    {
        var length = alongFirst ? first : second;
        var other = alongFirst ? second : first;
        var third = Math.Max(1, length / 3);
        double At(int i, int k)
        {
            var (a, b) = alongFirst ? (i, k) : (k, i);
            return fastIsFirst ? cells[(b * first) + a] : cells[(a * second) + b];
        }

        double Mean(int from, int to) => Enumerable.Range(from, to - from).SelectMany(i => Enumerable.Range(0, other).Select(k => At(i, k))).Average();
        return Mean(length - third, length) - Mean(0, third);
    }

    private static double[] Read(byte[] data, int at, int count, MapPattern pattern)
    {
        var cells = new double[count];
        for (var i = 0; i < count; i++)
        {
            var raw = Cell(data, at + (2 * i), pattern.BigEndian);
            cells[i] = ((pattern.Type == CellType.S16 ? (short)raw : raw) * pattern.Factor) + pattern.Offset;
        }

        return cells;
    }

    internal static int Cell(byte[] data, int at, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at)) : BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
}

/// <summary>Mitgelieferte Kennfeld-Vorlagen.</summary>
public static class EcuTemplates
{
    /// <summary>Anzeigename der Vorlage für das Bosch EDC16C1 (E46 320d/320cd M47TU).</summary>
    public const string Edc16C1Name = "EDC16C1-Vorlage";

    /// <summary>Dateiname, unter dem die Liste im Maps-Ordner liegt.</summary>
    public const string Edc16C1FileName = "EDC16C1_E46-320cd-150PS_Adressliste.csv";

    private const string Edc16C1Resource = "TrackCore.Tuning.EDC16C1-Vorlage.csv";

    /// <summary>Inhalt der Vorlage, so wie sie auch als Beispiel-Adressliste gespeichert wird.</summary>
    public static string Edc16C1Text { get; } = ReadResource();

    /// <summary>Lässt sich die Vorlage bei diesem Motor sinnvoll anbieten? Sie beschreibt Common-Rail-Diesel mit EDC16.</summary>
    public static bool Fits(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var engine = vehicle.Engine;
        return engine.EcuFamily == "EDC16" && engine.Injection == InjectionSystem.CommonRail;
    }

    /// <summary>Für diese Steuergeräte ist die Vorlage gemacht; dort ist sie von Anfang an ausgewählt.</summary>
    public static bool IsMadeFor(VehicleSpec vehicle) =>
        Fits(vehicle) && vehicle.Engine.EcuName.Contains("EDC16C1", StringComparison.OrdinalIgnoreCase) && vehicle.Engine.Cylinders == 4;

    public static MapDefinitionSet Edc16C1() => MapDefinitionReader.Read(Edc16C1Text, Edc16C1Name);

    /// <summary>Adressliste der Kennfelder als CSV; Vermutungen bleiben beim erneuten Laden Vermutungen.</summary>
    public static string ToCsv(IEnumerable<MapDefinition> maps, string comment)
    {
        ArgumentNullException.ThrowIfNull(maps);
        var text = new StringBuilder();
        foreach (var line in comment.Split('\n'))
        {
            text.Append("# ").AppendLine(line.TrimEnd('\r'));
        }

        text.Append(MapDefinitionReader.CsvHeader).Append(';').AppendLine(MapDefinitionReader.CsvExtraHeader);
        foreach (var map in maps.Where(m => m.Convert is not null))
        {
            var offset = map.Convert!(0);
            var factor = map.Convert(1) - offset;
            var kind = map.Role switch
            {
                MapRole.Boost => "ladedruck",
                MapRole.Rail => "raildruck",
                MapRole.Limiter => "begrenzer",
                MapRole.DriverWish => "fahrerwunsch",
                MapRole.BoostCap => "ladedruckgrenze",
                _ => "sonstiges",
            };
            var type = map.Type.ToString().ToLowerInvariant() + (map.CellSize == 1 ? string.Empty : map.BigEndian ? "be" : "le");
            text.AppendLine(string.Create(CultureInfo.GetCultureInfo("de-DE"),
                $"{map.Name.Replace(';', ',')};{kind};0x{map.Address:X5};{map.Rows};{map.Columns};{type};{Math.Round(factor, 9)};{Math.Round(offset, 9)};{map.Unit};{(map.Suspected ? "vermutet" : "bestaetigt")};;;;"));
        }

        return text.ToString();
    }

    private static string ReadResource()
    {
        using var stream = typeof(EcuTemplates).Assembly.GetManifestResourceStream(Edc16C1Resource)
                           ?? throw new InvalidOperationException($"Ressource {Edc16C1Resource} fehlt.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
