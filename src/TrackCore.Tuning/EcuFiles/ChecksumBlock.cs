using System.Buffers.Binary;

namespace TrackCore.Tuning.EcuFiles;

/// <summary>Rechenverfahren, die der Detektor kennt: allgemein übliche Summen und die Blocksumme der Bosch-EDC16.</summary>
public enum ChecksumMethod
{
    Sum8,
    Sum16LittleEndian,
    Sum16BigEndian,
    Sum32LittleEndian,
    Sum32BigEndian,

    /// <summary>CRC-32 (IEEE) wie ZIP: Startwert und Schluss-Invertierung FFFFFFFF.</summary>
    Crc32,

    /// <summary>CRC-32 mit Startwert FFFFFFFF ohne Schluss-Invertierung.</summary>
    Crc32WithoutFinal,

    /// <summary>CRC-32 mit Startwert 0 ohne Schluss-Invertierung.</summary>
    Crc32FromZero,

    /// <summary>
    /// Blocksumme der Bosch-EDC16: Das letzte 32-Bit-Wort des Bereichs gleicht die Summe aller Wörter auf einen
    /// festen Zielwert aus. Der Wert liegt also im Bereich selbst.
    /// </summary>
    BoschBlockSum,
}

/// <summary>Eine am Original nachgewiesene Prüfsumme: Bereich, Verfahren und Ablageort des Werts.</summary>
/// <param name="Start">Erstes Byte des Bereichs.</param>
/// <param name="End">Erstes Byte hinter dem Bereich.</param>
/// <param name="ValueOffset">Adresse des 32-Bit-Werts.</param>
/// <param name="BigEndian">Byte-Reihenfolge von Tabelle und Wert.</param>
/// <param name="HasComplement">Direkt hinter dem Wert steht sein Kehrwert (~Wert).</param>
/// <param name="TableOffset">Adresse des Tabelleneintrags mit Start und Ende (−1: Wert steht am Blockende).</param>
public sealed record ChecksumBlock(int Start, int End, ChecksumMethod Method, int ValueOffset, bool BigEndian, bool HasComplement, int TableOffset)
{
    /// <summary>Kennung hinter jedem Bosch-Block; aus denselben beiden Wörtern ergibt sich der Zielwert der Summe.</summary>
    internal const uint BoschMarkFirst = 0xFADECAFE;
    internal const uint BoschMarkSecond = 0xCAFEAFFE;

    public string RangeText => $"0x{Start:X5}–0x{End - 1:X5}";

    public string MethodText => Method switch
    {
        ChecksumMethod.Sum8 => "Summe über 8 Bit",
        ChecksumMethod.Sum16LittleEndian or ChecksumMethod.Sum16BigEndian => "Summe über 16 Bit",
        ChecksumMethod.Sum32LittleEndian or ChecksumMethod.Sum32BigEndian => "Summe über 32 Bit",
        ChecksumMethod.BoschBlockSum => "Bosch-Blocksumme",
        _ => "CRC-32",
    } + (HasComplement ? " mit Kehrwert" : string.Empty);

    /// <summary>Rechnet den Wert neu aus.</summary>
    public uint Compute(ReadOnlySpan<byte> file)
    {
        var data = file[Start..End];
        uint sum = 0;
        switch (Method)
        {
            case ChecksumMethod.Sum8:
                foreach (var b in data)
                {
                    sum += b;
                }

                return sum;
            case ChecksumMethod.Sum16LittleEndian or ChecksumMethod.Sum16BigEndian:
                for (var i = 0; i + 1 < data.Length; i += 2)
                {
                    sum += Method == ChecksumMethod.Sum16BigEndian ? BinaryPrimitives.ReadUInt16BigEndian(data[i..]) : BinaryPrimitives.ReadUInt16LittleEndian(data[i..]);
                }

                return sum;
            case ChecksumMethod.Sum32LittleEndian or ChecksumMethod.Sum32BigEndian:
                for (var i = 0; i + 3 < data.Length; i += 4)
                {
                    sum += Read(data, i, Method == ChecksumMethod.Sum32BigEndian);
                }

                return sum;
            case ChecksumMethod.BoschBlockSum:
                for (var i = Start; i + 3 < End; i += 4)
                {
                    sum += i == ValueOffset ? 0 : Read(file, i, BigEndian);
                }

                return unchecked(BoschMarkSecond - BoschMarkFirst - sum);
            case ChecksumMethod.Crc32:
                return Crc32Ieee.Compute(data);
            case ChecksumMethod.Crc32WithoutFinal:
                return ~Crc32Ieee.Compute(data);
            default:
                return Crc32Ieee.Update(0, data);
        }
    }

    public bool IsValid(ReadOnlySpan<byte> file)
    {
        var value = Read(file, ValueOffset, BigEndian);
        return value == Compute(file) && (!HasComplement || Read(file, ValueOffset + 4, BigEndian) == ~value);
    }

    /// <summary>Schreibt Wert und Kehrwert neu. Liefert false, wenn sich nichts geändert hat.</summary>
    internal bool Update(Span<byte> file)
    {
        if (IsValid(file))
        {
            return false;
        }

        var value = Compute(file);
        Write(file, ValueOffset, value, BigEndian);
        if (HasComplement)
        {
            Write(file, ValueOffset + 4, ~value, BigEndian);
        }

        return true;
    }

    /// <summary>Gehört die Adresse zum abgelegten Wert (oder Kehrwert)?</summary>
    internal bool IsValueAt(int address) => address >= ValueOffset && address < ValueOffset + (HasComplement ? 8 : 4);

    internal static uint Read(ReadOnlySpan<byte> data, int at, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(data[at..]) : BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);

    private static void Write(Span<byte> data, int at, uint value, bool bigEndian)
    {
        if (bigEndian)
        {
            BinaryPrimitives.WriteUInt32BigEndian(data[at..], value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data[at..], value);
        }
    }
}
