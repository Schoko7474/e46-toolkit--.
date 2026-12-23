using System.Buffers.Binary;
using System.Numerics;

namespace TrackCore.Tuning.EcuFiles;

/// <summary>
/// Findet Prüfsummen, indem sie am unveränderten Original nachgerechnet werden: Steht irgendwo ein Eintrag aus
/// Startadresse, Endadresse und Wert, und ergibt genau dieser Bereich genau diesen Wert, ist das Verfahren für
/// diese Datei bewiesen. Es wird nichts vermutet: Ohne Treffer gibt es keine Korrektur.
/// </summary>
public static class ChecksumDetector
{
    /// <summary>Kürzere Bereiche ergeben zu leicht zufällig passende Summen.</summary>
    private const int MinimumRange = 0x100;

    /// <summary>Summen ohne Kehrwert zählen erst ab dieser Länge oder wenn mehrere Einträge zusammenpassen.</summary>
    private const int LongRange = 0x10000;

    private const int SmallestSegment = 0x1000;

    public static IReadOnlyList<ChecksumBlock> Detect(byte[] original)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.Length < SmallestSegment || original.Length % 4 != 0)
        {
            return [];
        }

        var sums = new Prefixes(original);
        var found = new List<ChecksumBlock>();
        var weak = new List<ChecksumBlock>();
        FindTables(original, sums, found, weak);
        FindSegmentEnds(original, sums, found);
        found.AddRange(BoschBlocks(original).Where(b => b.IsValid(original)));

        // Einzelne Summen ohne Kehrwert gelten nur, wenn eine zweite mit gleichem Aufbau in derselben Tabelle steht.
        found.AddRange(weak.Where(w => weak.Any(o => o != w && o.Method == w.Method && o.BigEndian == w.BigEndian && (o.Start, o.End) != (w.Start, w.End) && Math.Abs(o.TableOffset - w.TableOffset) is 12 or 16)));
        return
        [
            .. found
                .GroupBy(b => b.ValueOffset)
                .Select(g => g.OrderByDescending(b => b.HasComplement).ThenByDescending(b => b.Method >= ChecksumMethod.Crc32).ThenByDescending(b => b.End - b.Start).First())
                .OrderBy(b => b.Start)
                .ThenBy(b => b.ValueOffset),
        ];
    }

    /// <summary>
    /// Bosch-Blöcke, deren Summe schon im geladenen Original nicht stimmt. Ein vollständig und unverändert
    /// ausgelesenes Steuergerät hat keine: Entweder wurde die Datei schon einmal bearbeitet, oder im Auszug fehlen
    /// Teile (<see cref="HasGap"/>). Blöcke, die ganz fehlen (nur FF oder 00), zählen nicht.
    /// </summary>
    public static IReadOnlyList<ChecksumBlock> FindStale(byte[] original)
    {
        ArgumentNullException.ThrowIfNull(original);
        return [.. BoschBlocks(original).Where(b => !b.IsValid(original) && !IsBlank(original.AsSpan(b.Start, b.End - b.Start)))];
    }

    /// <summary>
    /// Blockverwaltung der Bosch-EDC16: Vor der Kennung FADECAFE CAFEAFFE stehen Start und Ende des Blocks. Eine
    /// zweite Summe reicht vom Kopf dieser Verwaltung bis zu der Adresse hinter der Kennung. Beide werden im letzten
    /// Wort ihres Bereichs ausgeglichen; ob sie gelten, entscheidet erst das Nachrechnen.
    /// </summary>
    private static IEnumerable<ChecksumBlock> BoschBlocks(byte[] data)
    {
        var mask = BitOperations.RoundUpToPowerOf2((uint)data.Length) - 1;
        for (var at = 16; at + 16 <= data.Length; at += 4)
        {
            if (ChecksumBlock.Read(data, at, true) != ChecksumBlock.BoschMarkFirst || ChecksumBlock.Read(data, at + 4, true) != ChecksumBlock.BoschMarkSecond)
            {
                continue;
            }

            foreach (var (start, end, table) in new[]
                     {
                         ((long)(ChecksumBlock.Read(data, at - 8, true) & mask), (ChecksumBlock.Read(data, at - 4, true) & mask) + 1L, at - 8),
                         (at - 16L, (ChecksumBlock.Read(data, at + 12, true) & mask) + 8L, at + 8),
                     })
            {
                // Die Adressen selbst dürfen nicht im ausgeglichenen Wort liegen, sonst hebt sich die Korrektur auf.
                if (start % 4 == 0 && end % 4 == 0 && end - start >= 0x20 && end <= data.Length && (end - 4 >= table + 8 || end <= table))
                {
                    yield return new ChecksumBlock((int)start, (int)end, ChecksumMethod.BoschBlockSum, (int)end - 4, true, false, table);
                }
            }
        }
    }

    /// <summary>Besteht ein langes Stück des Blocks nur aus FF? Dann hat das Lesegerät diesen Teil nicht mitgeliefert.</summary>
    public static bool HasGap(byte[] original, ChecksumBlock block)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(block);
        const int gap = 0x8000;
        for (int at = block.Start, run = 0; at < block.End; at++)
        {
            run = original[at] == 0xFF ? run + 1 : 0;
            if (run >= gap)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBlank(ReadOnlySpan<byte> block) => !block.ContainsAnyExcept((byte)0xFF) || !block.ContainsAnyExcept((byte)0x00);

    /// <summary>Einträge [Start][Ende][Wert] oder [Start][Ende][Wert][~Wert], je 32 Bit.</summary>
    private static void FindTables(byte[] data, Prefixes sums, List<ChecksumBlock> found, List<ChecksumBlock> weak)
    {
        // Adressen stehen oft mit der Basis des Steuergeräts in der Datei; die ist ein Vielfaches der Dateigröße.
        var mask = BitOperations.RoundUpToPowerOf2((uint)data.Length) - 1;
        for (var at = 0; at + 12 <= data.Length; at += 4)
        {
            foreach (var bigEndian in (ReadOnlySpan<bool>)[true, false])
            {
                var first = ChecksumBlock.Read(data, at, bigEndian);
                var last = ChecksumBlock.Read(data, at + 4, bigEndian);
                if ((first & ~mask) != (last & ~mask) || (first & 1) != 0 || last <= first || last - first < MinimumRange - 4)
                {
                    continue;
                }

                var value = ChecksumBlock.Read(data, at + 8, bigEndian);
                if (value is 0 or uint.MaxValue)
                {
                    continue;
                }

                var complement = at + 16 <= data.Length && ChecksumBlock.Read(data, at + 12, bigEndian) == ~value;
                var start = (int)(first & mask);
                var end = (int)(last & mask);

                // Das Ende steht je nach Verfahren für das letzte Byte, das letzte Wort oder die Adresse dahinter.
                foreach (var stop in (last & 1) != 0 ? (ReadOnlySpan<int>)[end + 1] : [end, end + 2, end + 4])
                {
                    if (stop > data.Length || sums.Match(start, stop, value) is not { } method)
                    {
                        continue;
                    }

                    var block = new ChecksumBlock(start, stop, method, at + 8, bigEndian, complement, at);
                    (complement || method >= ChecksumMethod.Crc32 || stop - start >= LongRange ? found : weak).Add(block);
                    break;
                }
            }
        }
    }

    /// <summary>CRC-32 in den letzten vier Bytes eines Speicherblocks (Blockgröße Zweierpotenz ab 4 KiB).</summary>
    private static void FindSegmentEnds(byte[] data, Prefixes sums, List<ChecksumBlock> found)
    {
        for (var size = SmallestSegment; size <= data.Length && size > 0; size *= 2)
        {
            for (var start = 0; start + size <= data.Length; start += size)
            {
                var end = start + size - 4;
                foreach (var bigEndian in (ReadOnlySpan<bool>)[true, false])
                {
                    var value = ChecksumBlock.Read(data, end, bigEndian);
                    if (value is not (0 or uint.MaxValue) && sums.Match(start, end, value) is { } method && method >= ChecksumMethod.Crc32)
                    {
                        found.Add(new ChecksumBlock(start, end, method, end, bigEndian, false, -1));
                    }
                }
            }
        }
    }

    /// <summary>
    /// Laufende Summen über die ganze Datei: Damit kostet die Prüfung eines beliebigen Bereichs nur wenige
    /// Rechenschritte statt eines Durchlaufs, und jede Adresse der Datei lässt sich als Tabelleneintrag testen.
    /// </summary>
    private sealed class Prefixes
    {
        private readonly uint[] _sum8;
        private readonly uint[] _sum16Le;
        private readonly uint[] _sum16Be;
        private readonly uint[] _sum32Le;
        private readonly uint[] _sum32Be;
        private readonly uint[] _crc;

        // _advance[k] schiebt ein CRC-Register um 2^k Nullbytes weiter (lineare Abbildung, Spalte je Bit).
        private readonly uint[][] _advance = new uint[25][];

        public Prefixes(byte[] data)
        {
            var words = data.Length / 2;
            var longs = data.Length / 4;
            _sum8 = new uint[words + 1];
            _sum16Le = new uint[words + 1];
            _sum16Be = new uint[words + 1];
            _sum32Le = new uint[longs + 1];
            _sum32Be = new uint[longs + 1];
            _crc = new uint[words + 1];
            for (var i = 0; i < words; i++)
            {
                var cell = data.AsSpan(i * 2, 2);
                _sum8[i + 1] = _sum8[i] + cell[0] + cell[1];
                _sum16Le[i + 1] = _sum16Le[i] + BinaryPrimitives.ReadUInt16LittleEndian(cell);
                _sum16Be[i + 1] = _sum16Be[i] + BinaryPrimitives.ReadUInt16BigEndian(cell);
                _crc[i + 1] = Crc32Ieee.Update(_crc[i], cell);
            }

            for (var i = 0; i < longs; i++)
            {
                _sum32Le[i + 1] = _sum32Le[i] + BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i * 4));
                _sum32Be[i + 1] = _sum32Be[i] + BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(i * 4));
            }

            _advance[0] = new uint[32];
            Span<byte> zero = [0];
            for (var bit = 0; bit < 32; bit++)
            {
                _advance[0][bit] = Crc32Ieee.Update(1u << bit, zero);
            }

            for (var k = 1; k < _advance.Length; k++)
            {
                _advance[k] = new uint[32];
                for (var bit = 0; bit < 32; bit++)
                {
                    _advance[k][bit] = Apply(_advance[k - 1], _advance[k - 1][bit]);
                }
            }
        }

        public ChecksumMethod? Match(int start, int end, uint value)
        {
            int a = start / 2, b = end / 2;
            if (_sum16Be[b] - _sum16Be[a] == value)
            {
                return ChecksumMethod.Sum16BigEndian;
            }

            if (_sum16Le[b] - _sum16Le[a] == value)
            {
                return ChecksumMethod.Sum16LittleEndian;
            }

            if (_sum8[b] - _sum8[a] == value)
            {
                return ChecksumMethod.Sum8;
            }

            if (start % 4 == 0 && end % 4 == 0)
            {
                if (_sum32Be[end / 4] - _sum32Be[start / 4] == value)
                {
                    return ChecksumMethod.Sum32BigEndian;
                }

                if (_sum32Le[end / 4] - _sum32Le[start / 4] == value)
                {
                    return ChecksumMethod.Sum32LittleEndian;
                }
            }

            // Register nach dem Bereich = (Startwert ⊕ Register davor), um die Länge weitergeschoben, ⊕ Register am Ende.
            var plain = Advance(_crc[a], end - start) ^ _crc[b];
            if (plain == value)
            {
                return ChecksumMethod.Crc32FromZero;
            }

            var seeded = plain ^ Advance(uint.MaxValue, end - start);
            return seeded == value ? ChecksumMethod.Crc32WithoutFinal : ~seeded == value ? ChecksumMethod.Crc32 : null;
        }

        private uint Advance(uint register, int bytes)
        {
            for (var k = 0; bytes != 0; k++, bytes >>= 1)
            {
                if ((bytes & 1) != 0)
                {
                    register = Apply(_advance[k], register);
                }
            }

            return register;
        }

        private static uint Apply(uint[] matrix, uint vector)
        {
            uint result = 0;
            while (vector != 0)
            {
                result ^= matrix[BitOperations.TrailingZeroCount(vector)];
                vector &= vector - 1;
            }

            return result;
        }
    }
}

/// <summary>Ergebnis der Prüfsummen-Korrektur.</summary>
/// <param name="Data">Korrigierte Kopie (null: nichts geändert, siehe <paramref name="Message"/>).</param>
/// <param name="Uncovered">Änderungen, für die am Original keine Prüfsumme nachgewiesen ist.</param>
public sealed record ChecksumCorrection(bool Success, byte[]? Data, int Corrected, IReadOnlyList<DiffRegion> Uncovered, string Message);

public static class ChecksumCorrector
{
    /// <summary>
    /// Rechnet in einer Kopie der eigenen Datei alle Prüfsummen neu, die am Original nachgewiesen sind. Die Bytes
    /// der eigenen Datei bleiben sonst unverändert; der Inhalt wird weder bewertet noch gesperrt.
    /// </summary>
    public static ChecksumCorrection Correct(byte[] original, byte[] own, IReadOnlyList<ChecksumBlock>? blocks = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(own);
        if (original.Length != own.Length)
        {
            return new ChecksumCorrection(false, null, 0, [], "Original und eigene Datei sind unterschiedlich groß.");
        }

        blocks ??= ChecksumDetector.Detect(original);
        var changes = ByteDiff.Compare(original, own);
        if (blocks.Count == 0)
        {
            return new ChecksumCorrection(false, null, 0, changes, "Am Original ließ sich kein Prüfsummenverfahren nachweisen. Die Datei bleibt unverändert; die Prüfsummen muss das Flash-Werkzeug rechnen.");
        }

        if (blocks.Any(b => b.TableOffset >= 0 && !original.AsSpan(b.TableOffset, 8).SequenceEqual(own.AsSpan(b.TableOffset, 8))))
        {
            return new ChecksumCorrection(false, null, 0, changes, "In der eigenen Datei sind Adressen der Prüfsummentabelle verändert. Damit ist nicht mehr sicher, welcher Bereich gemeint ist.");
        }

        var uncovered = Uncovered(changes, blocks);
        var result = (byte[])own.Clone();
        var corrected = new HashSet<ChecksumBlock>();

        // Ein Bereich kann die Tabelle eines anderen enthalten: wiederholen, bis nichts mehr nachrutscht.
        for (var pass = 0; pass <= blocks.Count; pass++)
        {
            var changed = false;
            foreach (var block in blocks)
            {
                if (block.Update(result))
                {
                    corrected.Add(block);
                    changed = true;
                }
            }

            if (!changed)
            {
                break;
            }
        }

        if (!blocks.All(b => b.IsValid(result)))
        {
            return new ChecksumCorrection(false, null, 0, uncovered, "Die Prüfsummen hängen gegenseitig voneinander ab und lassen sich nicht zusammen erfüllen. Die Datei bleibt unverändert.");
        }

        return corrected.Count == 0
            ? new ChecksumCorrection(true, result, 0, uncovered, "Alle nachgewiesenen Prüfsummen stimmen bereits.")
            : new ChecksumCorrection(true, result, corrected.Count, uncovered, $"{corrected.Count} von {blocks.Count} Prüfsummen neu berechnet und kontrolliert.");
    }

    /// <summary>Änderungen außerhalb aller nachgewiesenen Bereiche (die Prüfsummenwerte selbst zählen nicht).</summary>
    internal static IReadOnlyList<DiffRegion> Uncovered(IReadOnlyList<DiffRegion> changes, IReadOnlyList<ChecksumBlock> blocks) =>
    [
        .. changes.Where(c => !blocks.Any(b => c.Start >= b.Start && c.End <= b.End) &&
                              !blocks.Any(b => b.IsValueAt(c.Start) && b.IsValueAt(c.End - 1))),
    ];
}
