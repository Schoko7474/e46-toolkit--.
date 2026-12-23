using System.Buffers.Binary;

namespace TrackCore.Tuning.EcuFiles;

/// <summary>Struktur in der Datei, die wie ein Kennfeld oder eine Kennlinie aussieht. Der Zweck bleibt unbekannt.</summary>
public sealed record GuessedMap(int Address, int Columns, int Rows, bool BigEndian)
{
    /// <summary>Adresse des ersten Werts hinter Kopf und Achsen.</summary>
    public int DataAddress => Address + (Rows > 1 ? 4 + (2 * (Columns + Rows)) : 2 + (2 * Columns));

    public int Cells => Columns * Rows;

    public int End => DataAddress + (2 * Cells);

    public string Title => Rows > 1 ? $"vermutlich Kennfeld {Columns} × {Rows}" : $"vermutlich Kennlinie, {Columns} Punkte";
}

/// <summary>
/// Sucht rund um geänderte Bytes nach dem bei Bosch üblichen Aufbau: Anzahl der Stützstellen, steigende Achsen,
/// danach die Werte (16 Bit). Das benennt Änderungen, ersetzt aber keine Definition: Was das Kennfeld steuert,
/// steht nicht in der Datei.
/// </summary>
public static class MapFinder
{
    private const int MaxAxis = 32;

    public static IReadOnlyList<GuessedMap> FindChanged(byte[] original, IReadOnlyList<DiffRegion> changes)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(changes);
        var candidates = new List<GuessedMap>();
        var seen = new HashSet<int>();
        foreach (var region in changes)
        {
            // Der Kopf liegt höchstens ein volles 32×32-Kennfeld vor der Änderung.
            var first = Math.Max(0, region.Start - (4 + (4 * MaxAxis) + (2 * MaxAxis * MaxAxis))) & ~1;
            for (var at = first; at < region.End; at += 2)
            {
                if (!seen.Add(at))
                {
                    continue;
                }

                foreach (var bigEndian in (ReadOnlySpan<bool>)[true, false])
                {
                    if (Match(original, at, bigEndian) is { } map)
                    {
                        candidates.Add(map);
                    }
                }
            }
        }

        // Große Strukturen zuerst; was in einer schon erkannten liegt, entfällt.
        var result = new List<GuessedMap>();
        foreach (var map in candidates.OrderByDescending(m => m.Rows > 1).ThenByDescending(m => m.Cells).ThenBy(m => m.Address))
        {
            if (changes.Any(c => c.Start < map.End && c.End > map.Address) && !result.Any(r => r.Address < map.End && r.End > map.Address))
            {
                result.Add(map);
            }
        }

        return result;
    }

    private static GuessedMap? Match(byte[] data, int at, bool bigEndian)
    {
        if (at + 4 > data.Length)
        {
            return null;
        }

        var columns = Cell(data, at, bigEndian);
        if (columns is < 4 or > MaxAxis)
        {
            return null;
        }

        var rows = Cell(data, at + 2, bigEndian);
        if (rows is >= 4 and <= MaxAxis)
        {
            var map = new GuessedMap(at, columns, rows, bigEndian);
            if (map.End <= data.Length && Rising(data, at + 4, columns, bigEndian) && Rising(data, at + 4 + (2 * columns), rows, bigEndian) && IsSmooth(data, map))
            {
                return map;
            }
        }

        // Kennlinien tragen weniger Merkmale, deshalb erst ab sechs Stützstellen.
        var curve = new GuessedMap(at, columns, 1, bigEndian);
        return columns >= 6 && curve.End <= data.Length && Rising(data, at + 2, columns, bigEndian) && IsSmooth(data, curve) ? curve : null;
    }

    /// <summary>Streng steigende Achse (mit Vorzeichen, z. B. Temperaturen ab −40 °C).</summary>
    private static bool Rising(byte[] data, int at, int count, bool bigEndian)
    {
        for (var i = 1; i < count; i++)
        {
            if ((short)Cell(data, at + (i * 2), bigEndian) <= (short)Cell(data, at + ((i - 1) * 2), bigEndian))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Kennfelder verlaufen glatt: Nachbarwerte unterscheiden sich im Mittel deutlich weniger als Zufallswerte.</summary>
    private static bool IsSmooth(byte[] data, GuessedMap map)
    {
        var values = Values(data, map);
        double low = values.Min(), range = values.Max() - low;
        if (range <= 0)
        {
            return false;
        }

        double sum = 0;
        var count = 0;
        for (var row = 0; row < map.Rows; row++)
        {
            for (var column = 0; column < map.Columns; column++)
            {
                var here = values[(row * map.Columns) + column];
                if (column > 0)
                {
                    sum += Math.Abs(here - values[(row * map.Columns) + column - 1]);
                    count++;
                }

                if (row > 0)
                {
                    sum += Math.Abs(here - values[((row - 1) * map.Columns) + column]);
                    count++;
                }
            }
        }

        return sum / count < 0.22 * range;
    }

    /// <summary>Werte eines Kennfelds; Zahlen mit Vorzeichen werden am Sprung zwischen kleinen und sehr großen Werten erkannt.</summary>
    internal static double[] Values(byte[] data, GuessedMap map)
    {
        var raw = new int[map.Cells];
        for (var i = 0; i < raw.Length; i++)
        {
            raw[i] = Cell(data, map.DataAddress + (i * 2), map.BigEndian);
        }

        var signed = raw.Any(v => v >= 0xC000) && raw.Any(v => v < 0x4000);
        return [.. raw.Select(v => signed ? (double)(short)v : v)];
    }

    private static int Cell(byte[] data, int at, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at)) : BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
}
