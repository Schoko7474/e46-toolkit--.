using System.Buffers.Binary;

namespace TrackCore.Core.Profiles;

/// <summary>
/// Wandelt Rohbytes in physikalische Werte um und zurück.
/// Der Simulator nutzt <see cref="Encode"/>, der Tester <see cref="Decode"/> –
/// beide mit derselben Definition aus dem Profil.
/// </summary>
public static class ValueCodec
{
    public static int SizeOf(RawType type) => type switch
    {
        RawType.U8 or RawType.S8 => 1,
        RawType.U16BE or RawType.U16LE or RawType.S16BE or RawType.S16LE => 2,
        RawType.U32BE or RawType.U32LE => 4,
        RawType.Vag => VagFormula.Size,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static (long Min, long Max) RangeOf(RawType type) => type switch
    {
        RawType.U8 => (byte.MinValue, byte.MaxValue),
        RawType.S8 => (sbyte.MinValue, sbyte.MaxValue),
        RawType.U16BE or RawType.U16LE => (ushort.MinValue, ushort.MaxValue),
        RawType.S16BE or RawType.S16LE => (short.MinValue, short.MaxValue),
        RawType.U32BE or RawType.U32LE => (uint.MinValue, uint.MaxValue),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static long ReadRaw(ReadOnlySpan<byte> data, int offset, RawType type)
    {
        var size = SizeOf(type);
        if (offset < 0 || offset + size > data.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(offset),
                $"Offset {offset} + {size} Byte liegt außerhalb der Antwort ({data.Length} Byte).");
        }

        var s = data.Slice(offset, size);
        return type switch
        {
            RawType.U8 => s[0],
            RawType.S8 => (sbyte)s[0],
            RawType.U16BE => BinaryPrimitives.ReadUInt16BigEndian(s),
            RawType.U16LE => BinaryPrimitives.ReadUInt16LittleEndian(s),
            RawType.S16BE => BinaryPrimitives.ReadInt16BigEndian(s),
            RawType.S16LE => BinaryPrimitives.ReadInt16LittleEndian(s),
            RawType.U32BE => BinaryPrimitives.ReadUInt32BigEndian(s),
            RawType.U32LE => BinaryPrimitives.ReadUInt32LittleEndian(s),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        };
    }

    public static void WriteRaw(Span<byte> data, int offset, RawType type, long raw)
    {
        var (min, max) = RangeOf(type);
        raw = Math.Clamp(raw, min, max);
        var s = data.Slice(offset, SizeOf(type));
        switch (type)
        {
            case RawType.U8:
                s[0] = (byte)raw;
                break;
            case RawType.S8:
                s[0] = unchecked((byte)(sbyte)raw);
                break;
            case RawType.U16BE:
                BinaryPrimitives.WriteUInt16BigEndian(s, (ushort)raw);
                break;
            case RawType.U16LE:
                BinaryPrimitives.WriteUInt16LittleEndian(s, (ushort)raw);
                break;
            case RawType.S16BE:
                BinaryPrimitives.WriteInt16BigEndian(s, (short)raw);
                break;
            case RawType.S16LE:
                BinaryPrimitives.WriteInt16LittleEndian(s, (short)raw);
                break;
            case RawType.U32BE:
                BinaryPrimitives.WriteUInt32BigEndian(s, (uint)raw);
                break;
            case RawType.U32LE:
                BinaryPrimitives.WriteUInt32LittleEndian(s, (uint)raw);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, null);
        }
    }

    /// <summary>Physikalischer Wert aus den Nutzdaten eines Blocks.</summary>
    public static double Decode(ReadOnlySpan<byte> blockData, MeasurementDefinition measurement)
    {
        ArgumentNullException.ThrowIfNull(measurement);
        if (measurement.Type == RawType.Vag)
        {
            if (measurement.Offset + VagFormula.Size > blockData.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(blockData), $"Messwert '{measurement.Id}' liegt außerhalb der Antwort ({blockData.Length} Byte).");
            }

            // Die Formelnummer kommt vom Steuergerät, nicht aus dem Profil.
            return VagFormula.Decode(blockData[measurement.Offset], blockData[measurement.Offset + 1], blockData[measurement.Offset + 2]);
        }

        var raw = ReadRaw(blockData, measurement.Offset, measurement.Type);
        return (raw * measurement.Factor) + measurement.Add;
    }

    /// <summary>Schreibt einen physikalischen Wert (gerundet, begrenzt) in die Nutzdaten eines Blocks.</summary>
    public static void Encode(Span<byte> blockData, MeasurementDefinition measurement, double physical)
    {
        ArgumentNullException.ThrowIfNull(measurement);
        if (measurement.Type == RawType.Vag)
        {
            var (a, b) = VagFormula.Encode(measurement.Formula, physical);
            blockData[measurement.Offset] = (byte)measurement.Formula;
            blockData[measurement.Offset + 1] = a;
            blockData[measurement.Offset + 2] = b;
            return;
        }

        var raw = (long)Math.Round((physical - measurement.Add) / measurement.Factor, MidpointRounding.AwayFromZero);
        WriteRaw(blockData, measurement.Offset, measurement.Type, raw);
    }
}
