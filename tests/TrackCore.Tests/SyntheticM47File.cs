using System.Buffers.Binary;
using System.Text;

namespace TrackCore.Tests;

/// <summary>
/// Nachgebauter Serien-Datenstand mit dem Aufbau eines EDC16 am M47TU: Blockverwaltung mit Bosch-Blocksummen,
/// Kennfelder in mehreren Ausführungen hintereinander, Drehzahl als erste Achse, zweite Achse am schnellsten.
/// Adressen und Werte sind erfunden; dazu kommen Stellen, die nur zufällig wie ein Kennfeld der Vorlage aussehen.
/// </summary>
internal static class SyntheticM47File
{
    public const int ProgramStart = 0x20000;
    public const int ProgramEnd = 0x2FFFC;
    public const int DataStart = 0xE0000;
    public const int DataEnd = 0xFF000;

    /// <summary>Kennungen und Wegfahrsperren-Daten: dürfen sich nie ändern.</summary>
    public const int IdentAt = 0x20100;
    public const int IdentLength = 0x200;

    private const int WishAt = 0xE1000;
    private const int LimiterAt = 0xE8000;
    private const int BoostAt = 0xF0000;
    private const int CapAt = 0xF1000;
    private const int RailAt = 0xF4000;

    public const int BoostData = BoostAt + 4 + (2 * 32);
    public const int BoostStep = 0x260;
    public const int RailData = RailAt + 4 + (2 * 32);
    public const int RailStep = 0x480;
    public const int WishData = WishAt + 4 + (2 * 24);
    public const int WishStep = 0x240;
    public const int CapData = CapAt + 4 + (2 * 20);
    public const int LimiterStep = 0x60;
    public const int LimiterData = LimiterAt + 2 + (2 * 20);

    /// <summary>Sieht aus wie ein Ladedruck-Sollwert, liegt aber allein.</summary>
    public const int DecoyMapData = 0xEC000 + 4 + (2 * 20);

    /// <summary>Sieht aus wie ein Drehmomentbegrenzer, liegt aber allein.</summary>
    public const int DecoyCurveData = 0xFA000 + 2 + (2 * 12);

    public static readonly double[] Rpm = [0, 850, 1000, 1250, 1500, 1750, 2000, 2250, 2500, 2750, 3000, 3500, 4000, 4250, 4400, 4750];
    public static readonly double[] LimiterRpm = [0, 500, 750, 1000, 1250, 1500, 1750, 2000, 2250, 2500, 2750, 3000, 3250, 3500, 4000, 4200, 4400, 4600, 4800, 5020];
    public static readonly double[] Quantity = [0, 500, 1000, 1500, 2000, 2500, 3000, 3500, 4000, 4500, 5000, 5500, 6000, 6500, 7000, 7500];
    public static readonly double[] Pedal = [0, 164, 410, 819, 1229, 2458, 4096, 6554, 8192];

    /// <param name="boostPeak">Größter Ladedruck-Sollwert [hPa] (Serie 2400).</param>
    /// <param name="maps">false: Datenteil ohne Kennfelder.</param>
    public static byte[] Build(double boostPeak = 2400, double railPeak = 1600, double torquePeak = 367, string software = "1037399001", bool maps = true)
    {
        var data = new byte[0x100000];
        data.AsSpan().Fill(0xFF);
        var random = new Random(47);
        random.NextBytes(data.AsSpan(ProgramStart, ProgramEnd - ProgramStart));
        random.NextBytes(data.AsSpan(DataStart, 0x800));
        Encoding.ASCII.GetBytes($"0281011414  {software}  EDC16C1").CopyTo(data, IdentAt);
        if (maps)
        {
            WriteMaps(data, boostPeak, railPeak, torquePeak);
        }

        WriteBlock(data, ProgramStart, ProgramEnd);
        WriteBlock(data, DataStart, DataEnd);
        return data;
    }

    /// <summary>Rechnet beide Blöcke neu (für Tests, die das Original selbst verändern).</summary>
    public static void Seal(byte[] data)
    {
        WriteBlock(data, ProgramStart, ProgramEnd);
        WriteBlock(data, DataStart, DataEnd);
    }

    private static void WriteMaps(byte[] data, double boostPeak, double railPeak, double torquePeak)
    {
        for (var i = 0; i < 3; i++)
        {
            var part = 1 - (0.01 * i);
            Map(data, BoostAt + (i * BoostStep), Rpm, Quantity, (r, q) => 990 + ((boostPeak - 990) * part * Math.Min(1, r / 2250) * Math.Pow(Math.Min(1, q / 6000), 0.8)));
        }

        for (var i = 0; i < 2; i++)
        {
            Map(data, RailAt + (i * RailStep), Rpm, Quantity, (r, q) => 10 * (300 + ((railPeak - 300) * Math.Min(1, (0.35 + (0.65 * r / 3500)) * (0.3 + (0.7 * Math.Min(1, q / 5500)))))));
            Map(data, WishAt + (i * WishStep), Rpm[1..], Pedal, (r, p) => 10 * (-35 - (0.002 * r) + ((torquePeak * 1.15) + 35 - (0.012 * Math.Abs(r - 2250))) * Math.Pow(p / 8192, 0.6 + (r / 9000))));
        }

        // Sechs Begrenzer: Zwei bestimmen das Serienmoment, die übrigen liegen weit darüber (Getriebe, Anfahren, Abregelung).
        for (var i = 0; i < 6; i++)
        {
            var main = i is 1 or 3;
            Curve(data, LimiterAt + (i * LimiterStep), LimiterRpm, r => 10 * (r > 5000 ? 0 : main ? torquePeak * Torque(r) : i == 5 ? 620 - (0.02 * r) : 500 - i));
        }

        double[] ambient = [600, 700, 750, 805, 830, 900, 930, 950, 960, 980];
        Map(data, CapAt, [1000, 1500, 2000, 2500, 3000, 3500, 4000, 4100, 4200, 4600], ambient, (r, a) => 2640 - ((980 - a) * (1.0 + (r / 1400))));
        Map(data, 0xEC000, [1000, 1500, 2000, 2500, 3000, 3500, 4000, 4100, 4200, 4600], [0, 500, 1000, 1500, 2000, 2500, 3000, 3500, 4000, 4500], (r, q) => 1000 + (1400 * Math.Min(1, r / 3000) * q / 4500));
        Curve(data, 0xFA000, [0, 300, 1200, 1600, 1900, 2300, 2790, 3290, 3400, 3500, 4000, 4500], r => 10 * (r > 4400 ? 0 : 320 - (0.02 * r)));
    }

    private static double Torque(double rpm) => rpm < 1000 ? 0.62 : rpm < 2000 ? 0.62 + (0.38 * (rpm - 1000) / 1000) : rpm <= 3000 ? 1 : rpm <= 4600 ? 1 - (0.17 * (rpm - 3000) / 1600) : 0.7;

    private static void Map(byte[] data, int at, double[] first, double[] second, Func<double, double, double> value)
    {
        SyntheticEcuFile.Write16(data, at, first.Length);
        SyntheticEcuFile.Write16(data, at + 2, second.Length);
        Axis(data, at + 4, first);
        Axis(data, at + 4 + (2 * first.Length), second);
        var cells = at + 4 + (2 * (first.Length + second.Length));
        for (var i = 0; i < first.Length; i++)
        {
            for (var k = 0; k < second.Length; k++)
            {
                BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(cells + (2 * ((i * second.Length) + k))), (short)Math.Round(value(first[i], second[k])));
            }
        }
    }

    private static void Curve(byte[] data, int at, double[] axis, Func<double, double> value)
    {
        SyntheticEcuFile.Write16(data, at, axis.Length);
        Axis(data, at + 2, axis);
        for (var i = 0; i < axis.Length; i++)
        {
            SyntheticEcuFile.Write16(data, at + 2 + (2 * (axis.Length + i)), value(axis[i]));
        }
    }

    private static void Axis(byte[] data, int at, double[] axis)
    {
        for (var i = 0; i < axis.Length; i++)
        {
            SyntheticEcuFile.Write16(data, at + (2 * i), axis[i]);
        }
    }

    /// <summary>
    /// Verwaltung am Blockanfang: Start und Ende, Kennung, Ende der zweiten Summe. Beide Summen ergänzen ihr letztes
    /// Wort so, dass Bereichssumme + FADECAFE = CAFEAFFE gilt.
    /// </summary>
    private static void WriteBlock(byte[] data, int start, int end)
    {
        var mark = start + 0x3C;
        var inner = end - 0x100;
        SyntheticEcuFile.Write32(data, mark - 8, 0x00800000u + (uint)start, true);
        SyntheticEcuFile.Write32(data, mark - 4, 0x00800000u + (uint)end - 1, true);
        SyntheticEcuFile.Write32(data, mark, 0xFADECAFE, true);
        SyntheticEcuFile.Write32(data, mark + 4, 0xCAFEAFFE, true);
        SyntheticEcuFile.Write32(data, mark + 12, 0x00800000u + (uint)inner - 8, true);
        Balance(data, mark - 16, inner);
        Balance(data, start, end);
    }

    private static void Balance(byte[] data, int start, int end)
    {
        uint sum = 0xFADECAFE;
        for (var i = start; i < end - 4; i += 4)
        {
            sum += BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(i));
        }

        SyntheticEcuFile.Write32(data, end - 4, unchecked(0xCAFEAFFE - sum), true);
    }
}
