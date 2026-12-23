namespace TrackCore.Tuning.EcuFiles;

/// <summary>Zusammenhängender geänderter Bereich zweier gleich großer Dateien.</summary>
/// <param name="Start">Erste geänderte Adresse.</param>
/// <param name="Length">Länge bis zum letzten geänderten Byte (kleine Lücken zählen mit).</param>
/// <param name="ChangedBytes">Anzahl wirklich geänderter Bytes.</param>
public sealed record DiffRegion(int Start, int Length, int ChangedBytes)
{
    /// <summary>Erste Adresse hinter dem Bereich.</summary>
    public int End => Start + Length;
}

public static class ByteDiff
{
    /// <summary>Lücken bis zu dieser Länge trennen zwei Änderungen nicht (Zellen, in denen nur ein Byte gleich blieb).</summary>
    public const int DefaultGap = 8;

    public static IReadOnlyList<DiffRegion> Compare(ReadOnlySpan<byte> original, ReadOnlySpan<byte> own, int gap = DefaultGap)
    {
        if (original.Length != own.Length)
        {
            throw new ArgumentException("Nur gleich große Dateien lassen sich Byte für Byte vergleichen.", nameof(own));
        }

        var result = new List<DiffRegion>();
        int start = -1, last = -1, changed = 0;
        for (var i = 0; i < original.Length; i++)
        {
            if (original[i] == own[i])
            {
                // Gleiche Strecken in großen Schritten überspringen.
                var same = original[i..].CommonPrefixLength(own[i..]);
                i += same - 1;
                continue;
            }

            if (start >= 0 && i - last > gap)
            {
                result.Add(new DiffRegion(start, last - start + 1, changed));
                start = -1;
            }

            if (start < 0)
            {
                start = i;
                changed = 0;
            }

            last = i;
            changed++;
        }

        if (start >= 0)
        {
            result.Add(new DiffRegion(start, last - start + 1, changed));
        }

        return result;
    }
}
