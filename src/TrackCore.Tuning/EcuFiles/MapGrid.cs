namespace TrackCore.Tuning.EcuFiles;

/// <summary>
/// Kennfeld mit seinen Achsen. Bosch legt sie direkt vor die Werte: Anzahl der Stützstellen, erste Achse, zweite
/// Achse. Gelesen werden nur Kennfelder, bei denen Kopf, Drehzahlachse und Ablage der Werte eindeutig sind.
/// </summary>
internal sealed class MapGrid
{
    private readonly bool _rpmFirst;
    private readonly bool _secondIsFast;

    private MapGrid(MapDefinition map, int headerAt, double[] rpm, double[] load, bool rpmFirst, bool secondIsFast)
    {
        (Map, HeaderAt, Rpm, Load) = (map, headerAt, rpm, load);
        (_rpmFirst, _secondIsFast) = (rpmFirst, secondIsFast);
    }

    public MapDefinition Map { get; }

    /// <summary>Beginn von Kopf und Achsen; sie enden an der Adresse des ersten Werts.</summary>
    public int HeaderAt { get; }

    /// <summary>Drehzahlen der Stützstellen.</summary>
    public double[] Rpm { get; }

    /// <summary>Zweite Achse als Rohwert: Menge, Pedal oder Luftdruck (leer bei Kennlinien).</summary>
    public double[] Load { get; }

    public int LoadCount => Math.Max(1, Load.Length);

    /// <summary>Position der Zelle in der Reihenfolge der Datei.</summary>
    public int Index(int rpm, int load)
    {
        if (Load.Length == 0)
        {
            return rpm;
        }

        var (first, second) = _rpmFirst ? (rpm, load) : (load, rpm);
        var (firstCount, secondCount) = _rpmFirst ? (Rpm.Length, Load.Length) : (Load.Length, Rpm.Length);
        return _secondIsFast ? (first * secondCount) + second : (second * firstCount) + first;
    }

    /// <summary>Wert bei einer Drehzahl, zwischen den Stützstellen linear, außerhalb konstant (so rechnet das Steuergerät).</summary>
    public double At(double[] values, double rpm, int load)
    {
        if (rpm <= Rpm[0])
        {
            return values[Index(0, load)];
        }

        for (var i = 1; i < Rpm.Length; i++)
        {
            if (rpm <= Rpm[i])
            {
                var t = (rpm - Rpm[i - 1]) / (Rpm[i] - Rpm[i - 1]);
                return (values[Index(i - 1, load)] * (1 - t)) + (values[Index(i, load)] * t);
            }
        }

        return values[Index(Rpm.Length - 1, load)];
    }

    /// <summary>Stehen Kopf und Achsen in der anderen Datei unverändert?</summary>
    public bool HasSameAxes(byte[] original, byte[] other) =>
        original.AsSpan(HeaderAt, Map.Address - HeaderAt).SequenceEqual(other.AsSpan(HeaderAt, Map.Address - HeaderAt));

    /// <summary>Alle Kennfelder, deren Aufbau eindeutig lesbar ist; die übrigen fehlen im Ergebnis.</summary>
    public static IReadOnlyList<MapGrid> Read(byte[] file, IEnumerable<MapDefinition> maps)
    {
        var headers = maps.Select(m => Header(file, m)).OfType<HeaderInfo>().ToList();

        // Ob die zweite Achse am schnellsten läuft, zeigt nur ein nicht quadratisches Kennfeld: Falsch gelesen springen
        // die Werte. Quadratische richten sich nach den übrigen; ohne Vergleich gilt die Ablage der Bosch-EDC16.
        var votes = headers.Where(h => h.First != h.Second && h.Second > 0).Select(h => (Header: h, Order: Order(file, h))).ToList();
        var known = votes.Where(v => v.Order is not null).Select(v => v.Order!.Value).Distinct().ToList();
        bool? common = known.Count switch { 0 => true, 1 => known[0], _ => null };
        var result = new List<MapGrid>();
        foreach (var header in headers)
        {
            var order = header.Second == 0 ? true : header.First == header.Second ? common : votes.First(v => v.Header == header).Order;
            if (order is { } secondIsFast)
            {
                var first = Axis(file, header.At + (header.Second == 0 ? 2 : 4), header.First, header.Map.BigEndian);
                var second = Axis(file, header.At + 4 + (2 * header.First), header.Second, header.Map.BigEndian);
                result.Add(new MapGrid(header.Map, header.At, header.RpmFirst ? first : second, header.RpmFirst ? second : first, header.RpmFirst, secondIsFast));
            }
        }

        return result;
    }

    private static HeaderInfo? Header(byte[] file, MapDefinition map)
    {
        if (map.CellSize != 2 || !map.FitsInto(file.Length))
        {
            return null;
        }

        if (map.Rows == 1 || map.Columns == 1)
        {
            var count = map.Cells;
            var at = map.Address - 2 - (2 * count);
            return count >= 2 && at >= 0 && MapSearch.Cell(file, at, map.BigEndian) == count && IsRpm(file, at + 2, count, map.BigEndian) ? new HeaderInfo(map, at, count, 0, true) : null;
        }

        var start = map.Address - 4 - (2 * (map.Rows + map.Columns));
        if (start < 0)
        {
            return null;
        }

        var (first, second) = (MapSearch.Cell(file, start, map.BigEndian), MapSearch.Cell(file, start + 2, map.BigEndian));
        if ((first, second) != (map.Rows, map.Columns) && (first, second) != (map.Columns, map.Rows))
        {
            return null;
        }

        var secondAt = start + 4 + (2 * first);
        if (!MapSearch.Rising(file, start + 4, first, map.BigEndian) || !MapSearch.Rising(file, secondAt, second, map.BigEndian))
        {
            return null;
        }

        // Eine Mengenachse kann ähnliche Zahlen tragen wie eine Drehzahlachse. Dann gilt: Drehzahl steht vorn.
        return IsRpm(file, start + 4, first, map.BigEndian) ? new HeaderInfo(map, start, first, second, true)
            : IsRpm(file, secondAt, second, map.BigEndian) ? new HeaderInfo(map, start, first, second, false)
            : null;
    }

    private static bool IsRpm(byte[] file, int at, int count, bool bigEndian) =>
        MapSearch.Cell(file, at, bigEndian) <= 1500 && MapSearch.Cell(file, at + (2 * (count - 1)), bigEndian) is >= 3800 and <= 6500 && MapSearch.Rising(file, at, count, bigEndian);

    /// <summary>true: zweite Achse läuft am schnellsten, false: erste, null: nicht zu unterscheiden.</summary>
    private static bool? Order(byte[] file, HeaderInfo header)
    {
        var cells = header.Map.ReadRaw(file)!;
        var secondFast = MapSearch.Roughness(cells, header.Second, header.First);
        var firstFast = MapSearch.Roughness(cells, header.First, header.Second);
        return secondFast < 0.8 * firstFast ? true : firstFast < 0.8 * secondFast ? false : null;
    }

    private static double[] Axis(byte[] file, int at, int count, bool bigEndian) =>
        [.. Enumerable.Range(0, count).Select(i => (double)MapSearch.Cell(file, at + (2 * i), bigEndian))];

    /// <param name="Second">Stützstellen der zweiten Achse (0 bei Kennlinien).</param>
    private sealed record HeaderInfo(MapDefinition Map, int At, int First, int Second, bool RpmFirst);
}
