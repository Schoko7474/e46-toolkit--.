using System.Buffers.Binary;
using System.Text;
using TrackCore.Tuning;

namespace TrackCore.Tests;

/// <summary>
/// Nachgebauter Datenstand in der Art eines Bosch-Steuergeräts: Zufallsbytes als Programmcode, Kennung,
/// zwei Kennfelder, eine Kennlinie und eine Prüfsummentabelle. Kein echter Datenstand, keine echten Adressen.
/// </summary>
internal sealed class SyntheticEcuFile
{
    public const int BoostAt = 0x41000;
    public const int RailAt = 0x42000;
    public const int LimiterAt = 0x43000;
    public const int TableAt = 0x7F000;

    /// <summary>Beginn der Werte (hinter Kopf und Achsen) im 16×12-Ladedruckkennfeld.</summary>
    public const int BoostData = BoostAt + 4 + (2 * (16 + 12));
    public const int RailData = RailAt + 4 + (2 * (16 + 10));
    public const int LimiterData = LimiterAt + 2 + (2 * 14);

    public static byte[] Build(bool bigEndian = true, bool checksums = true, string ident = "0281011414", string software = "1037372345", string family = "EDC16C1", uint baseAddress = 0)
    {
        var data = new byte[0x80000];
        new Random(4711).NextBytes(data);
        data.AsSpan(0x40000, 0x10000).Fill(0xFF);
        Encoding.ASCII.GetBytes($"{ident}  {software}  {family}").CopyTo(data, 0x40100);

        double[] rpm = [.. Enumerable.Range(0, 16).Select(i => 800.0 + (i * 280))];
        double[] mg = [.. Enumerable.Range(0, 12).Select(i => 500.0 + (i * 500))];
        WriteMap(data, BoostAt, rpm, mg, (x, y) => 1050 + (1350 * Math.Min(1, x / 5.0) * (y + 1) / 12), bigEndian);
        WriteMap(data, RailAt, rpm, mg[..10], (x, y) => 3000 + (13000 * Math.Min(1, (x + 3) / 14.0) * (y + 4) / 13), bigEndian);
        Write16(data, LimiterAt, 14, bigEndian);
        for (var i = 0; i < 14; i++)
        {
            Write16(data, LimiterAt + 2 + (i * 2), 750 + (i * 330), bigEndian);
            Write16(data, LimiterData + (i * 2), 3000 + (3000 * Math.Sin((i + 1) / 15.0 * Math.PI)), bigEndian);
        }

        if (checksums)
        {
            // Zwei Einträge: Programm (0x00000–0x3FFFF) und Kennfelder (0x40000–0x4FFFF), Summe und Kehrwert.
            WriteEntry(data, TableAt, 0x00000, 0x3FFFF, baseAddress, bigEndian);
            WriteEntry(data, TableAt + 16, 0x40000, 0x4FFFF, baseAddress, bigEndian);
        }

        return data;
    }

    public static void Scale(byte[] data, int address, int cells, double factor, bool bigEndian = true)
    {
        for (var i = 0; i < cells; i++)
        {
            Write16(data, address + (i * 2), Read16(data, address + (i * 2), bigEndian) * factor, bigEndian);
        }
    }

    public static int Read16(byte[] data, int at, bool bigEndian = true) =>
        bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at)) : BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));

    public static void Write16(byte[] data, int at, double value, bool bigEndian = true)
    {
        var v = (ushort)Math.Clamp(Math.Round(value), 0, 65535);
        if (bigEndian)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(at), v);
        }
        else
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), v);
        }
    }

    public static void Write32(byte[] data, int at, uint value, bool bigEndian)
    {
        if (bigEndian)
        {
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(at), value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(at), value);
        }
    }

    private static void WriteMap(byte[] data, int at, double[] x, double[] y, Func<int, int, double> value, bool bigEndian)
    {
        Write16(data, at, x.Length, bigEndian);
        Write16(data, at + 2, y.Length, bigEndian);
        for (var i = 0; i < x.Length; i++)
        {
            Write16(data, at + 4 + (i * 2), x[i], bigEndian);
        }

        for (var i = 0; i < y.Length; i++)
        {
            Write16(data, at + 4 + ((x.Length + i) * 2), y[i], bigEndian);
        }

        for (var i = 0; i < y.Length; i++)
        {
            for (var k = 0; k < x.Length; k++)
            {
                Write16(data, at + 4 + ((x.Length + y.Length + (i * x.Length) + k) * 2), value(k, i), bigEndian);
            }
        }
    }

    private static void WriteEntry(byte[] data, int at, int start, int end, uint baseAddress, bool bigEndian)
    {
        uint sum = 0;
        for (var i = start; i < end; i += 2)
        {
            sum += (uint)Read16(data, i, bigEndian);
        }

        Write32(data, at, baseAddress + (uint)start, bigEndian);
        Write32(data, at + 4, baseAddress + (uint)end, bigEndian);
        Write32(data, at + 8, sum, bigEndian);
        Write32(data, at + 12, ~sum, bigEndian);
    }
}
