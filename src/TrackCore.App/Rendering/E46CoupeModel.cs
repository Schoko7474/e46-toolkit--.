using System.Numerics;

namespace TrackCore.App.Rendering;

/// <summary>
/// Eingebautes 3D-Modell: E46 Coupé (320cd), prozedural aus Querschnitten gebaut.
/// Maße nach Datenblatt: Länge 4,49 m, Breite 1,76 m, Höhe 1,37 m, Radstand 2,725 m.
/// Koordinaten: Meter, Y oben, +Z Fahrtrichtung, +X linke Fahrzeugseite.
/// </summary>
public static class E46CoupeModel
{
    public const float HalfLength = 2.244f;
    public const float MaxHalfWidth = 0.878f;
    public const float FrontAxleZ = 1.444f;
    public const float RearAxleZ = -1.281f;
    public const float TrackHalf = 0.74f;
    public const float WheelRadius = 0.316f;

    private const float ArchRadius = 0.368f;
    private const float ArchCenterY = 0.30f;
    private const float WindshieldBaseZ = 0.86f;
    private const float RoofFrontZ = 0.06f;
    private const float RoofRearZ = -0.84f;
    private const float RearWindowBaseZ = -1.56f;
    private const float RoofHeight = 1.372f;
    private const float TopExponent = 9f;
    private const float BottomExponent = 4.5f;
    private const float FrontRound = 0.14f;
    private const float RearRound = 0.13f;

    /// <summary>Türfugen und B-Säule (Coupé: lange, rahmenlose Tür).</summary>
    private const float DoorFrontZ = 0.975f;
    private const float DoorRearZ = -0.37f;

    public static readonly Vector3 PaintColor = new(0.10f, 0.21f, 0.42f);
    private static readonly Vector3 GlassColor = new(0.025f, 0.035f, 0.045f);
    private static readonly Vector3 TrimColor = new(0.028f, 0.03f, 0.034f);
    private static readonly Vector3 LinerColor = new(0.02f, 0.02f, 0.022f);
    private static readonly Vector3 ChromeColor = new(0.70f, 0.72f, 0.76f);
    private static readonly Vector3 SilverColor = new(0.66f, 0.68f, 0.71f);
    private static readonly Vector3 TireColor = new(0.05f, 0.05f, 0.055f);

    // Querschnitt: Abtastung von Boden, Seitenwand (dicht, mit Schulterlinie) und Oberseite.
    private static readonly float[] BottomSamples = [0f, 0.35f, 0.62f, 0.80f, 0.90f];
    private static readonly float[] TopSamples = [0.93f, 0.85f, 0.72f, 0.55f, 0.35f, 0.15f, 0f];
    private const int SideBase = 20;
    private const int HalfCount = 5 + SideBase + 3 + 7;
    private const int ProfileCount = (2 * HalfCount) - 2;

    private static readonly Lazy<Model3D> Cached = new(Create);

    /// <summary>Das (einmal gebaute) eingebaute Modell.</summary>
    public static Model3D Instance => Cached.Value;

    public static Model3D Create()
    {
        var parts = new List<MeshPart>();
        var lamps = new List<LampSpot>();
        BuildBody(parts);
        BuildGreenhouse(parts);
        BuildFront(parts, lamps);
        BuildRear(parts, lamps);
        BuildSides(parts, lamps);
        BuildWheels(parts);

        var inner = new MeshBuilder();
        inner.Box(new Vector3(0, 0.46f, 0), new Vector3(0.56f, 0.30f, 2.0f));
        parts.Add(Part(inner, "Unterboden", LinerColor, 0.02f, 0.05f));

        var model = new Model3D("E46 Coupé (eingebaut)", parts, isBuiltIn: true)
        {
            WheelCenters =
            [
                new(TrackHalf, WheelRadius, FrontAxleZ), new(-TrackHalf, WheelRadius, FrontAxleZ),
                new(TrackHalf, WheelRadius, RearAxleZ), new(-TrackHalf, WheelRadius, RearAxleZ),
            ],
            WheelRadius = WheelRadius,
        };
        model.Lamps.AddRange(lamps);
        return model;
    }

    // ---------------- Karosserie ----------------

    /// <summary>Halbe Breite der Karosserie an der Stelle z (Draufsicht), leicht ausgestellte Radläufe.</summary>
    public static float HalfWidth(float z)
    {
        var w = MaxHalfWidth;
        if (z > 1.50f)
        {
            var t = (z - 1.50f) / (HalfLength - 1.50f);
            w *= 1 - (0.15f * MathF.Pow(t, 2.2f));
        }
        else if (z < -1.70f)
        {
            var t = (-1.70f - z) / (HalfLength - 1.70f);
            w *= 1 - (0.09f * MathF.Pow(t, 2.4f));
        }

        // Kotflügel leicht über den Rädern ausgestellt, Türbereich minimal eingezogen.
        var flare = MathF.Exp(-Square((z - FrontAxleZ) / 0.42f)) + MathF.Exp(-Square((z - RearAxleZ) / 0.46f));
        return w * (0.992f + (0.008f * MathF.Min(flare, 1)));
    }

    private static float Square(float v) => v * v;

    private static float Bottom(float z)
    {
        if (z > 1.85f)
        {
            return 0.17f + (0.06f * ((z - 1.85f) / (HalfLength - 1.85f)));
        }

        return z < -1.75f ? 0.17f + (0.11f * ((-1.75f - z) / (HalfLength - 1.75f))) : 0.17f;
    }

    /// <summary>Oberkante: Motorhaube, Gürtellinie (steigt nach hinten), kurzer hoher Kofferraum.</summary>
    public static float Top(float z)
    {
        if (z >= WindshieldBaseZ)
        {
            var t = (z - WindshieldBaseZ) / (HalfLength - WindshieldBaseZ);
            return 0.952f - (0.212f * MathF.Pow(t, 1.75f));
        }

        if (z >= RearWindowBaseZ)
        {
            return 0.952f + (0.030f * ((WindshieldBaseZ - z) / (WindshieldBaseZ - RearWindowBaseZ)));
        }

        var r = (RearWindowBaseZ - z) / (HalfLength + RearWindowBaseZ);
        return 0.982f + (0.006f * r) - (0.035f * r * r * r);
    }

    /// <summary>Höhe der Schulterlinie (Sicke vom Scheinwerfer zur Heckleuchte, steigt nach hinten).</summary>
    private static float CreaseY(float z) => 0.712f + (0.039f * (2.10f - z));

    /// <summary>Abrundung an Bug und Heck (1 = volle Größe, 0 = Spitze).</summary>
    private static float EndScale(float z)
    {
        var front = HalfLength - FrontRound;
        var rear = -HalfLength + RearRound;
        float t;
        if (z > front)
        {
            t = Math.Clamp((z - front) / FrontRound, 0, 1);
        }
        else if (z < rear)
        {
            t = Math.Clamp((rear - z) / RearRound, 0, 1);
        }
        else
        {
            return 1;
        }

        return MathF.Pow(1 - MathF.Pow(t, 3.0f), 1 / 3.0f);
    }

    private static float ArchBottom(float z)
    {
        foreach (var axle in (ReadOnlySpan<float>)[FrontAxleZ, RearAxleZ])
        {
            var dz = z - axle;
            if (MathF.Abs(dz) < ArchRadius)
            {
                return ArchCenterY + MathF.Sqrt((ArchRadius * ArchRadius) - (dz * dz));
            }
        }

        return float.NegativeInfinity;
    }

    private readonly record struct Section(float HalfWidth, float Mid, float HalfHeight);

    private static Section SectionAt(float z)
    {
        var s = EndScale(z);
        var top = Top(z);
        var bottom = Bottom(z);
        var mid = (top + bottom) / 2;
        var half = (top - bottom) / 2;

        // Bug/Heck laufen etwas unterhalb der Mitte zusammen (Stoßfänger steht vor, Haube fällt ab).
        return new Section(HalfWidth(z) * s, mid - (half * (1 - s) * 0.18f), half * s);
    }

    private static float SuperPow(float value, float exponent) => MathF.Sign(value) * MathF.Pow(MathF.Abs(value), exponent);

    /// <summary>Breitenfaktor je Höhe: Einzug oben (Tumblehome), Einzug unten, Schulterlinie als scharfe Sicke.</summary>
    private static float XFactor(float v, float y, float z)
    {
        var f = 1 - (0.075f * MathF.Pow(MathF.Max(0, v), 1.6f)) - (0.06f * MathF.Pow(MathF.Max(0, -v), 2));
        var d = y - CreaseY(z);
        var crease = d < 0 ? MathF.Pow(MathF.Max(0, 1 + (d / 0.15f)), 1.7f) : MathF.Max(0, 1 - (d / 0.05f));
        var fade = Math.Clamp((HalfLength - 0.05f - MathF.Abs(z)) / 0.30f, 0, 1);

        // Untere Sicke über dem Schweller (leicht eingezogen).
        var lower = MathF.Max(0, 1 - (MathF.Abs(y - 0.40f) / 0.05f));
        return f * (1 + (0.014f * crease * fade) - (0.004f * lower * fade));
    }

    private static Vector2 SidePoint(Section section, float v, float z)
    {
        var n = v > 0 ? TopExponent : BottomExponent;
        var xr = MathF.Pow(MathF.Max(0, 1 - MathF.Pow(MathF.Abs(v), n)), 1 / n);
        var y = section.Mid + (section.HalfHeight * v);
        return new Vector2(section.HalfWidth * xr * XFactor(v, y, z), y);
    }

    private static Vector2 SurfaceByWidth(Section section, float xr, bool top, float z)
    {
        var n = top ? TopExponent : BottomExponent;
        var v = MathF.Pow(MathF.Max(0, 1 - MathF.Pow(xr, n)), 1 / n) * (top ? 1 : -1);
        var y = section.Mid + (section.HalfHeight * v);
        return new Vector2(section.HalfWidth * xr * XFactor(v, y, z), y);
    }

    /// <summary>
    /// Querschnitt an der Stelle z: Boden, Seitenwand (dicht, mit zusätzlichen Punkten an der
    /// Schulterlinie, damit die Sicke im Licht sichtbar wird) und Oberseite – geschlossen.
    /// </summary>
    private static Vector2[] ProfileRow(float z)
    {
        var section = SectionAt(z);
        var half = new List<Vector2>(HalfCount);
        foreach (var xr in BottomSamples)
        {
            half.Add(SurfaceByWidth(section, xr, top: false, z));
        }

        const float VLo = -0.76f;
        const float VHi = 0.89f;
        var vs = new List<float>(SideBase + 3);
        for (var i = 0; i < SideBase; i++)
        {
            vs.Add(VLo + ((VHi - VLo) * i / (SideBase - 1)));
        }

        var vc = section.HalfHeight > 1e-4f ? (CreaseY(z) - section.Mid) / section.HalfHeight : 0;
        foreach (var dv in (ReadOnlySpan<float>)[-0.035f, 0, 0.018f])
        {
            vs.Add(Math.Clamp(vc + dv, VLo + 0.002f, VHi - 0.002f));
        }

        vs.Sort();
        for (var i = 1; i < vs.Count; i++)
        {
            vs[i] = MathF.Max(vs[i], vs[i - 1] + 1e-4f);
        }

        foreach (var v in vs)
        {
            half.Add(SidePoint(section, v, z));
        }

        foreach (var xr in TopSamples)
        {
            half.Add(SurfaceByWidth(section, xr, top: true, z));
        }

        var row = new Vector2[ProfileCount];
        for (var k = 0; k < HalfCount; k++)
        {
            row[k] = half[k];
        }

        for (var k = 1; k < HalfCount - 1; k++)
        {
            var p = half[HalfCount - 1 - k];
            row[HalfCount - 1 + k] = new Vector2(-p.X, p.Y);
        }

        return row;
    }

    /// <summary>Seitliche Außenhaut: x bei Höhe y an der Stelle z (0, wenn außerhalb).</summary>
    public static float SideX(float y, float z)
    {
        var section = SectionAt(z);
        if (section.HalfHeight <= 1e-5f)
        {
            return 0;
        }

        var v = (y - section.Mid) / section.HalfHeight;
        if (MathF.Abs(v) >= 1)
        {
            return 0;
        }

        // Umkehrung der Superellipse: |cos|^(2/n) = (1 - |v|^n)^(1/n)
        var n = v > 0 ? TopExponent : BottomExponent;
        var xr = MathF.Pow(1 - MathF.Pow(MathF.Abs(v), n), 1 / n);
        return section.HalfWidth * xr * XFactor(v, y, z);
    }

    private static bool Inside(float x, float y, float z) => SideX(y, z) >= MathF.Abs(x);

    /// <summary>Vorderste Außenhaut bei (x, y).</summary>
    public static float FrontZ(float x, float y)
    {
        float lo = 1.0f, hi = HalfLength;
        if (!Inside(x, y, lo))
        {
            return lo;
        }

        for (var i = 0; i < 28; i++)
        {
            var m = (lo + hi) / 2;
            if (Inside(x, y, m))
            {
                lo = m;
            }
            else
            {
                hi = m;
            }
        }

        return lo;
    }

    /// <summary>Hinterste Außenhaut bei (x, y).</summary>
    public static float RearZ(float x, float y)
    {
        float lo = -HalfLength, hi = -1.0f;
        if (!Inside(x, y, hi))
        {
            return hi;
        }

        for (var i = 0; i < 28; i++)
        {
            var m = (lo + hi) / 2;
            if (Inside(x, y, m))
            {
                hi = m;
            }
            else
            {
                lo = m;
            }
        }

        return hi;
    }

    private static float[] Stations()
    {
        var list = new List<float>();
        for (var z = -HalfLength; z <= HalfLength + 1e-4f; z += 0.05f)
        {
            list.Add(z);
        }

        // Enge Stationen an den Enden (runde Kanten) und an den Radläufen (scharfe Kante).
        for (var i = 1; i < 12; i++)
        {
            var t = i / 12f;
            list.Add(HalfLength - (FrontRound * t * t));
            list.Add(-HalfLength + (RearRound * t * t));
        }

        foreach (var axle in (ReadOnlySpan<float>)[FrontAxleZ, RearAxleZ])
        {
            for (var i = -16; i <= 16; i++)
            {
                list.Add(axle + (ArchRadius * MathF.Sin(i / 16f * MathF.PI / 2)));
            }

            list.Add(axle - ArchRadius - 0.004f);
            list.Add(axle + ArchRadius + 0.004f);
        }

        list.Add(HalfLength);
        list.Add(-HalfLength);
        list.Sort();
        var result = new List<float>();
        foreach (var z in list)
        {
            if (result.Count == 0 || z - result[^1] > 0.0035f)
            {
                result.Add(z);
            }
        }

        result[^1] = HalfLength;
        result[0] = -HalfLength;
        return [.. result];
    }

    private static void BuildBody(List<MeshPart> parts)
    {
        var stations = Stations();
        var points = new Vector3[stations.Length][];
        var clamped = new bool[stations.Length][];
        for (var i = 0; i < stations.Length; i++)
        {
            var z = stations[i];
            var profile = ProfileRow(z);
            var arch = ArchBottom(z);
            var row = new Vector3[ProfileCount];
            var rowClamped = new bool[ProfileCount];
            for (var j = 0; j < ProfileCount; j++)
            {
                var p = profile[j];
                if (p.Y < arch)
                {
                    p.Y = arch;
                    rowClamped[j] = true;
                }

                row[j] = new Vector3(p.X, p.Y, z);
            }

            points[i] = row;
            clamped[i] = rowClamped;
        }

        var paint = new IndexedSurface();
        var liner = new IndexedSurface();
        for (var i = 0; i < stations.Length - 1; i++)
        {
            for (var j = 0; j < ProfileCount; j++)
            {
                var j1 = (j + 1) % ProfileCount;
                var allClamped = clamped[i][j] && clamped[i][j1] && clamped[i + 1][j] && clamped[i + 1][j1];
                var target = allClamped ? liner : paint;
                target.Quad(points, i, i + 1, j, j1);
            }
        }

        parts.Add(Paint(paint.Builder, "Karosserie"));
        parts.Add(Part(liner.Builder, "Radhaus", LinerColor, 0.02f, 0.03f));
    }

    // ---------------- Dach und Scheiben ----------------

    private readonly record struct GreenhouseSection(float Belt, float Top, float BaseWidth, float TopWidth, float Corner);

    private static GreenhouseSection Greenhouse(float z)
    {
        var belt = Top(z) - 0.012f;
        var top = RoofLine(z);
        var height = MathF.Max(top - belt, 0.0005f);
        var wb = MathF.Max(SideX(belt - 0.004f, z) - 0.03f, 0.1f);
        var wt = wb - (0.17f * (height / (RoofHeight - belt)));
        var rc = MathF.Min(0.06f, height * 0.4f);
        return new GreenhouseSection(belt, top, wb, wt, rc);
    }

    /// <summary>Seitenfläche des Aufbaus: x bei Höhe y (zwischen Gürtellinie und Dachkante).</summary>
    private static float GreenhouseX(float y, float z)
    {
        var g = Greenhouse(z);
        var t = Math.Clamp((y - g.Belt) / MathF.Max(g.Top - g.Corner - g.Belt, 0.0005f), 0, 1);
        return g.BaseWidth + ((g.TopWidth - g.BaseWidth) * t);
    }

    /// <summary>Oberkante der Seitenfläche (Beginn der Dachrundung).</summary>
    private static float GreenhouseSideTop(float z)
    {
        var g = Greenhouse(z);
        return g.Top - g.Corner;
    }

    private static void BuildGreenhouse(List<MeshPart> parts)
    {
        // Stationen von der Frontscheibe bis zur Heckscheibe (absteigend in z).
        var zs = new List<float>();
        void Range(float from, float to, int steps)
        {
            for (var i = 0; i < steps; i++)
            {
                zs.Add(from + ((to - from) * i / steps));
            }
        }

        Range(WindshieldBaseZ, RoofFrontZ, 16);
        Range(RoofFrontZ, RoofRearZ, 12);
        Range(RoofRearZ, RearWindowBaseZ, 16);
        zs.Add(RearWindowBaseZ);

        const int Side = 8;
        const int Corner = 4;
        const int Roof = 8;
        var count = (2 * (Side + Corner)) + Roof + 1;
        var rows = new Vector3[zs.Count][];
        for (var i = 0; i < zs.Count; i++)
        {
            var z = zs[i];
            var g = Greenhouse(z);
            var height = MathF.Max(g.Top - g.Belt, 0.0005f);
            var (wb, wt, rc, top, belt) = (g.BaseWidth, g.TopWidth, g.Corner, g.Top, g.Belt);
            var row = new List<Vector3>(count);

            // Rechte Seite (−x) von unten nach oben, Dach, linke Seite (+x) nach unten.
            for (var k = 0; k < Side; k++)
            {
                var t = k / (float)Side;
                row.Add(new Vector3(-(wb + ((wt - wb) * t)), belt + ((height - rc) * t), z));
            }

            for (var k = 0; k < Corner; k++)
            {
                var a = MathF.PI * (1 - (k / (float)Corner * 0.5f));
                row.Add(new Vector3(-(wt - rc) + (rc * MathF.Cos(a)), top - rc + (rc * MathF.Sin(a)), z));
            }

            for (var k = 0; k <= Roof; k++)
            {
                var t = k / (float)Roof;
                var x = -(wt - rc) + (2 * (wt - rc) * t);
                var crown = 0.018f * (1 - MathF.Pow(x / MathF.Max(wt, 0.01f), 2)) * (height / (RoofHeight - belt));
                row.Add(new Vector3(x, top + crown, z));
            }

            for (var k = Corner - 1; k >= 0; k--)
            {
                var a = MathF.PI * (k / (float)Corner * 0.5f);
                row.Add(new Vector3((wt - rc) + (rc * MathF.Cos(a)), top - rc + (rc * MathF.Sin(a)), z));
            }

            for (var k = Side - 1; k >= 0; k--)
            {
                var t = k / (float)Side;
                row.Add(new Vector3(wb + ((wt - wb) * t), belt + ((height - rc) * t), z));
            }

            rows[i] = [.. row];
        }

        var glass = new IndexedSurface();
        var paint = new IndexedSurface();
        var cols = rows[0].Length;
        for (var i = 0; i < rows.Length - 1; i++)
        {
            var zMid = (zs[i] + zs[i + 1]) / 2;
            var windshield = zMid > RoofFrontZ + 0.01f;
            var rearWindow = zMid < RoofRearZ - 0.01f;
            for (var j = 0; j < cols - 1; j++)
            {
                var isRoof = j >= Side + Corner && j < cols - 1 - Side - Corner;
                var target = isRoof && (windshield || rearWindow) ? glass : paint;
                target.Quad(rows, i, i + 1, j, j + 1);
            }
        }

        parts.Add(Part(glass.Builder, "Scheiben", GlassColor, 0.85f, 0.9f, 80));
        parts.Add(Paint(paint.Builder, "Dach"));
        BuildSideWindows(parts);
    }

    /// <summary>
    /// Seitenfenster als eigene Flächen auf dem Aufbau: rahmenlose Tür, schwarze B-Säule, hinteres
    /// Seitenfenster mit Hofmeister-Knick (die C-Säule knickt unten nach vorn).
    /// </summary>
    private static void BuildSideWindows(List<MeshPart> parts)
    {
        var glass = new MeshBuilder();
        var frame = new MeshBuilder();
        var pillar = new MeshBuilder();
        foreach (var side in (ReadOnlySpan<float>)[1f, -1f])
        {
            WindowPatch(frame, side, 0.014f, 0.0025f);
            WindowPatch(glass, side, 0f, 0.005f);

            // B-Säule (schwarz glänzend) zwischen Türscheibe und hinterem Seitenfenster.
            var rows = new Vector3[7][];
            for (var a = 0; a < rows.Length; a++)
            {
                var s = a / (float)(rows.Length - 1);
                var z0 = DoorRearZ - 0.015f - (0.035f * s);
                var z1 = DoorRearZ + 0.035f - (0.035f * s);
                var row = new Vector3[4];
                for (var b = 0; b < row.Length; b++)
                {
                    var z = z0 + ((z1 - z0) * b / (row.Length - 1));
                    var (lo, hi) = WindowSpan(z, 0.02f);
                    var y = lo + ((hi - lo) * s);
                    row[b] = new Vector3(side * (GreenhouseX(y, z) + 0.008f), y, z);
                }

                rows[a] = row;
            }

            pillar.Grid(rows, flip: side < 0);
        }

        parts.Add(Part(frame, "Fensterrahmen", TrimColor, 0.35f, 0.4f));
        parts.Add(Part(glass, "Seitenscheiben", GlassColor, 0.85f, 0.9f, 80));
        parts.Add(Part(pillar, "B-Säule", new Vector3(0.012f, 0.013f, 0.015f), 0.9f, 0.9f, 90));
    }

    // Fensterlinie: vorn parallel zur A-Säule, oben unter der Dachkante, hinten mit Hofmeister-Knick.
    private const float WindowFrontPillar = 0.065f;
    private const float WindowTopRearZ = -0.70f;
    private const float WindowKinkZ = -1.18f;
    private const float WindowKinkS = 0.42f;
    private const float WindowBottomRearZ = -0.96f;

    private static float WindowBottom(float z) => Top(z) + 0.004f;

    private static float WindowTop(float z) => GreenhouseSideTop(z) - 0.035f;

    /// <summary>Senkrechte Ausdehnung des Seitenfensters an der Stelle z (grow: Rand für den Rahmen).</summary>
    private static (float Lo, float Hi) WindowSpan(float z, float grow)
    {
        var bottom = WindowBottom(z) - grow;
        var top = MathF.Min(WindowTop(z) + grow, GreenhouseSideTop(z + WindowFrontPillar - grow));

        // C-Säule: obere Kante schräg von hinten oben nach unten zum Knick, untere Kante vom Knick nach vorn.
        var kinkY = WindowBottom(WindowKinkZ) + (WindowKinkS * (WindowTop(WindowKinkZ) - WindowBottom(WindowKinkZ)));
        var topRearY = WindowTop(WindowTopRearZ);
        if (z < WindowTopRearZ + grow)
        {
            var t = Math.Clamp((WindowTopRearZ + grow - z) / (WindowTopRearZ - WindowKinkZ), 0, 1.2f);
            top = MathF.Min(top, topRearY + grow + ((kinkY - topRearY) * MathF.Pow(t, 0.9f)));
        }

        if (z < WindowBottomRearZ + grow)
        {
            var t = Math.Clamp((WindowBottomRearZ + grow - z) / (WindowBottomRearZ - WindowKinkZ), 0, 1.2f);
            bottom = MathF.Max(bottom, WindowBottom(z) - grow + ((kinkY - WindowBottom(z)) * MathF.Pow(t, 1.8f)));
        }

        return (bottom, MathF.Max(top, bottom));
    }

    private static void WindowPatch(MeshBuilder builder, float side, float grow, float offset)
    {
        // Spalten von vorn (A-Säule) bis hinten (Knick), je Spalte die senkrechte Ausdehnung.
        var front = WindshieldBaseZ - 0.02f;
        var rear = WindowKinkZ - grow - 0.02f;
        const int Columns = 64;
        const int Rows = 6;
        var grid = new Vector3[Rows + 1][];
        for (var a = 0; a <= Rows; a++)
        {
            grid[a] = new Vector3[Columns + 1];
        }

        for (var b = 0; b <= Columns; b++)
        {
            var z = front + ((rear - front) * b / Columns);
            var (lo, hi) = WindowSpan(z, grow);
            for (var a = 0; a <= Rows; a++)
            {
                var y = lo + ((hi - lo) * a / Rows);
                grid[a][b] = new Vector3(side * (GreenhouseX(y, z) + offset), y, z);
            }
        }

        builder.Grid(grid, flip: side > 0);
    }

    private static float RoofLine(float z)
    {
        if (z > RoofFrontZ)
        {
            var belt = Top(WindshieldBaseZ);
            var t = Math.Clamp((WindshieldBaseZ - z) / (WindshieldBaseZ - RoofFrontZ), 0, 1);
            return belt + ((RoofHeight - belt) * MathF.Pow(t, 0.80f));
        }

        if (z >= RoofRearZ)
        {
            return RoofHeight + (0.008f * MathF.Sin(MathF.PI * (RoofFrontZ - z) / (RoofFrontZ - RoofRearZ)));
        }

        var beltRear = Top(RearWindowBaseZ);
        var r = Math.Clamp((RoofRearZ - z) / (RoofRearZ - RearWindowBaseZ), 0, 1);
        return RoofHeight - ((RoofHeight - beltRear) * MathF.Pow(r, 1.30f));
    }

    // ---------------- Bug ----------------

    private static void BuildFront(List<MeshPart> parts, List<LampSpot> lamps)
    {
        var housing = new MeshBuilder();
        var bowls = new MeshBuilder();
        var lowLeft = new MeshBuilder();
        var lowRight = new MeshBuilder();
        var high = new MeshBuilder();
        var rings = new MeshBuilder();
        var indLeft = new MeshBuilder();
        var indRight = new MeshBuilder();
        var black = new MeshBuilder();
        var chrome = new MeshBuilder();
        var fog = new MeshBuilder();
        var plate = new MeshBuilder();
        var plateInk = new MeshBuilder();
        var euBlue = new MeshBuilder();

        foreach (var side in (ReadOnlySpan<float>)[1f, -1f])
        {
            // Scheinwerfer: eine Klarglas-Abdeckung über zwei Rundscheinwerfern mit Standlichtringen –
            // außen Abblendlicht, innen Fernlicht. Sie endet vor dem Blinkerglas (schmale Fuge in Wagenfarbe).
            Vector2[] lampOutline =
            [
                new(0.262f, 0.712f), new(0.45f, 0.716f), new(0.62f, 0.714f), new(0.688f, 0.704f), new(0.713f, 0.676f),
                new(0.713f, 0.634f), new(0.688f, 0.608f), new(0.56f, 0.598f), new(0.38f, 0.600f), new(0.285f, 0.612f), new(0.255f, 0.650f),
            ];
            SurfacePolygon(housing, Mirror(Spline(lampOutline, 48), side), 0.004f, front: true);
            var lowX = side * 0.640f;
            var highX = side * 0.445f;
            const float LampY = 0.656f;
            FrontBlob(bowls, lowX, LampY, 0.066f, 0.066f, 0.006f, 2);
            FrontBlob(bowls, highX, LampY, 0.064f, 0.064f, 0.006f, 2);
            var low = side > 0 ? lowLeft : lowRight;
            var lowCenter = FrontBlob(low, lowX, LampY, 0.042f, 0.042f, 0.010f, 2);
            var highCenter = FrontBlob(high, highX, LampY, 0.040f, 0.040f, 0.010f, 2);
            FrontRing(rings, lowX, LampY, 0.050f, 0.060f, 0.011f);
            FrontRing(rings, highX, LampY, 0.048f, 0.058f, 0.011f);

            // Blinker (Facelift ab 2003): eigenes Glas außen neben dem Abblendlicht, um die Fahrzeugecke gezogen.
            var indicator = CornerLens(side > 0 ? indLeft : indRight, side, 2.140f, 1.940f, 0.622f, 0.694f, 0.646f, 0.684f, 0.009f);

            lamps.Add(new LampSpot(lowCenter.Position + (lowCenter.Normal * LampGap), lowCenter.Normal, LampKind.LowBeam, 0.55f));
            lamps.Add(new LampSpot(highCenter.Position + (highCenter.Normal * LampGap), highCenter.Normal, LampKind.HighBeam, 0.55f));
            lamps.Add(new LampSpot(lowCenter.Position + (lowCenter.Normal * LampGap), lowCenter.Normal, LampKind.AngelEye, 0.17f));
            lamps.Add(new LampSpot(highCenter.Position + (highCenter.Normal * LampGap), highCenter.Normal, LampKind.AngelEye, 0.16f));
            lamps.Add(new LampSpot(indicator.Position + (indicator.Normal * LampGap), indicator.Normal, side > 0 ? LampKind.IndicatorLeft : LampKind.IndicatorRight, 0.24f));

            // Niere: oben an der Haubenkante, innen gerade, außen rund; Chromrahmen, Stäbe.
            Vector2[] kidney =
            [
                new(0.030f, 0.707f), new(0.10f, 0.711f), new(0.172f, 0.705f), new(0.205f, 0.676f), new(0.200f, 0.622f),
                new(0.165f, 0.592f), new(0.09f, 0.586f), new(0.032f, 0.594f), new(0.024f, 0.650f),
            ];
            var kidneyOuter = Mirror(Spline(kidney, 40), side);
            SurfacePolygon(chrome, kidneyOuter, 0.006f, front: true);
            var kidneyInner = Shrink(kidneyOuter, 0.013f);
            SurfacePolygon(black, kidneyInner, 0.009f, front: true);
            for (var k = 0; k < 9; k++)
            {
                var x = side * (0.040f + (k * 0.0185f));
                if (Extent(kidneyInner, x) is { } span)
                {
                    SurfaceQuad(chrome, x - 0.0035f, span.Lo + 0.004f, x + 0.0035f, span.Hi - 0.004f, 0.012f, front: true);
                }
            }

            // Nebelscheinwerfer in schwarzen Einfassungen außen im Stoßfänger.
            Vector2[] fogBay = [new(0.50f, 0.37f), new(0.66f, 0.385f), new(0.745f, 0.36f), new(0.75f, 0.29f), new(0.66f, 0.262f), new(0.52f, 0.27f), new(0.49f, 0.32f)];
            SurfacePolygon(black, Mirror(Spline(fogBay, 32), side), 0.004f, front: true);
            var fogCenter = FrontBlob(fog, side * 0.635f, 0.322f, 0.046f, 0.046f, 0.008f, 2);
            FrontRing(chrome, side * 0.635f, 0.322f, 0.046f, 0.052f, 0.009f);
            lamps.Add(new LampSpot(fogCenter.Position + (fogCenter.Normal * LampGap), fogCenter.Normal, LampKind.Fog, 0.35f));
        }

        // Großer mittlerer Lufteinlass mit Wabengitter-Andeutung, Kennzeichen darüber.
        Vector2[] intake = [new(-0.36f, 0.375f), new(0f, 0.382f), new(0.36f, 0.375f), new(0.40f, 0.33f), new(0.38f, 0.262f), new(0f, 0.252f), new(-0.38f, 0.262f), new(-0.40f, 0.33f)];
        SurfacePolygon(black, Spline(intake, 48), 0.004f, front: true);
        FrontBlob(plate, 0, 0.47f, 0.26f, 0.056f, 0.006f, 10);
        FrontBlob(euBlue, -0.240f, 0.47f, 0.019f, 0.052f, 0.009f, 10);
        PlateText(plateInk, front: true, 0.47f);
        Roundel(parts, front: true);

        parts.Add(Part(housing, "Scheinwerfer-Glas", new Vector3(0.10f, 0.11f, 0.13f), 0.95f, 1.0f, 110));
        parts.Add(Part(bowls, "Reflektoren", new Vector3(0.42f, 0.44f, 0.47f), 0.8f, 0.9f, 80));
        parts.Add(Lamp(lowLeft, "Abblendlicht links", new Vector3(0.55f, 0.57f, 0.60f), LampKind.LowBeam, new Vector3(1.0f, 0.97f, 0.88f), 1));
        parts.Add(Lamp(lowRight, "Abblendlicht rechts", new Vector3(0.55f, 0.57f, 0.60f), LampKind.LowBeam, new Vector3(1.0f, 0.97f, 0.88f), -1));
        parts.Add(Lamp(high, "Fernlicht", new Vector3(0.50f, 0.52f, 0.56f), LampKind.HighBeam, new Vector3(0.95f, 0.97f, 1.0f), 0));
        parts.Add(Lamp(rings, "Standlichtringe", new Vector3(0.55f, 0.58f, 0.62f), LampKind.AngelEye, new Vector3(0.82f, 0.92f, 1.0f), 0));
        parts.Add(Lamp(indLeft, "Blinker vorn links", new Vector3(0.56f, 0.52f, 0.44f), LampKind.IndicatorLeft, new Vector3(1.0f, 0.62f, 0.08f), 1));
        parts.Add(Lamp(indRight, "Blinker vorn rechts", new Vector3(0.56f, 0.52f, 0.44f), LampKind.IndicatorRight, new Vector3(1.0f, 0.62f, 0.08f), -1));
        parts.Add(Lamp(fog, "Nebelscheinwerfer", new Vector3(0.45f, 0.47f, 0.5f), LampKind.Fog, new Vector3(1.0f, 0.96f, 0.86f), 0));
        parts.Add(Part(black, "Gitter vorn", TrimColor, 0.1f, 0.15f));
        parts.Add(Part(chrome, "Niere", ChromeColor, 0.9f, 1.0f, 90));
        parts.Add(Part(plate, "Kennzeichen vorn", new Vector3(0.86f, 0.86f, 0.84f), 0.1f, 0.2f));
        parts.Add(Part(plateInk, "Kennzeichen-Schrift vorn", new Vector3(0.04f, 0.04f, 0.05f), 0.05f, 0.1f));
        parts.Add(Part(euBlue, "EU-Feld vorn", new Vector3(0.05f, 0.16f, 0.55f), 0.05f, 0.1f));
    }

    // ---------------- Heck ----------------

    private static void BuildRear(List<MeshPart> parts, List<LampSpot> lamps)
    {
        var housing = new MeshBuilder();
        var brake = new MeshBuilder();
        var tail = new MeshBuilder();
        var indLeft = new MeshBuilder();
        var indRight = new MeshBuilder();
        var reverse = new MeshBuilder();
        var black = new MeshBuilder();
        var gaps = new MeshBuilder();
        var reflectors = new MeshBuilder();
        var plate = new MeshBuilder();
        var plateInk = new MeshBuilder();
        var euBlue = new MeshBuilder();
        var exhaust = new MeshBuilder();
        var exhaustInner = new MeshBuilder();

        foreach (var side in (ReadOnlySpan<float>)[1f, -1f])
        {
            // Zweiteilige L-Heckleuchte: außen im Seitenteil (höher, um die Ecke gezogen), innen im Deckel.
            Vector2[] outer =
            [
                new(0.452f, 0.918f), new(0.62f, 0.926f), new(0.78f, 0.918f), new(0.845f, 0.885f), new(0.855f, 0.800f),
                new(0.835f, 0.735f), new(0.74f, 0.740f), new(0.60f, 0.770f), new(0.49f, 0.788f), new(0.452f, 0.815f),
            ];
            Vector2[] inner = [new(0.270f, 0.910f), new(0.36f, 0.918f), new(0.438f, 0.918f), new(0.438f, 0.805f), new(0.36f, 0.812f), new(0.275f, 0.826f), new(0.262f, 0.868f)];
            var outerShape = Mirror(Spline(outer, 44), side);
            var innerShape = Mirror(Spline(inner, 32), side);
            SurfacePolygon(housing, outerShape, 0.004f, front: false);
            SurfacePolygon(housing, innerShape, 0.004f, front: false);

            // Funktionen: oben Schluss-/Bremslicht (Lichtband), unten außen Blinker, innen Rückfahrlicht.
            Vector2[] brakeBand = [new(0.47f, 0.906f), new(0.64f, 0.912f), new(0.79f, 0.902f), new(0.838f, 0.862f), new(0.80f, 0.846f), new(0.64f, 0.856f), new(0.47f, 0.856f)];
            var brakeCenter = SurfacePolygon(brake, Mirror(Spline(brakeBand, 32), side), 0.008f, front: false);
            Vector2[] indicatorBand = [new(0.60f, 0.826f), new(0.76f, 0.818f), new(0.838f, 0.812f), new(0.835f, 0.760f), new(0.74f, 0.758f), new(0.60f, 0.788f)];
            var indCenter = SurfacePolygon(side > 0 ? indLeft : indRight, Mirror(Spline(indicatorBand, 28), side), 0.008f, front: false);
            Vector2[] tailBand = [new(0.285f, 0.902f), new(0.428f, 0.906f), new(0.428f, 0.858f), new(0.285f, 0.856f)];
            var tailCenter = SurfacePolygon(tail, Mirror(Spline(tailBand, 24), side), 0.008f, front: false);
            Vector2[] reverseBox = [new(0.30f, 0.846f), new(0.428f, 0.846f), new(0.428f, 0.815f), new(0.30f, 0.828f)];
            var reverseCenter = SurfacePolygon(reverse, Mirror(Spline(reverseBox, 20), side), 0.008f, front: false);

            lamps.Add(new LampSpot(brakeCenter.Position + (brakeCenter.Normal * LampGap), brakeCenter.Normal, LampKind.Brake, 0.42f));
            lamps.Add(new LampSpot(brakeCenter.Position + (brakeCenter.Normal * LampGap), brakeCenter.Normal, LampKind.Tail, 0.26f));
            lamps.Add(new LampSpot(tailCenter.Position + (tailCenter.Normal * LampGap), tailCenter.Normal, LampKind.Tail, 0.22f));
            lamps.Add(new LampSpot(indCenter.Position + (indCenter.Normal * LampGap), indCenter.Normal, side > 0 ? LampKind.IndicatorLeft : LampKind.IndicatorRight, 0.32f));
            lamps.Add(new LampSpot(reverseCenter.Position + (reverseCenter.Normal * LampGap), reverseCenter.Normal, LampKind.Reverse, 0.25f));

            // Kofferraumfuge seitlich, Rückstrahler im Stoßfänger.
            SurfaceQuad(gaps, side * 0.443f, 0.712f, side * 0.449f, 0.806f, 0.003f, front: false);
            RearBlob(reflectors, side * 0.70f, 0.43f, 0.075f, 0.014f, 0.004f, 6);
        }

        // Kofferraumdeckel-Unterkante, Diffusor, Kennzeichen im Stoßfänger.
        SurfaceQuad(gaps, -0.449f, 0.709f, 0.449f, 0.715f, 0.003f, front: false);
        Vector2[] diffuser = [new(-0.58f, 0.33f), new(0f, 0.335f), new(0.58f, 0.33f), new(0.62f, 0.29f), new(0.58f, 0.25f), new(-0.58f, 0.25f), new(-0.62f, 0.29f)];
        SurfacePolygon(black, Spline(diffuser, 40), 0.004f, front: false);
        RearBlob(plate, 0, 0.56f, 0.26f, 0.056f, 0.006f, 10);
        RearBlob(euBlue, 0.240f, 0.56f, 0.019f, 0.052f, 0.009f, 10);
        PlateText(plateInk, front: false, 0.56f);
        Roundel(parts, front: false);

        // Endrohr links (320cd: einflutig).
        var z = RearZ(0.50f, 0.26f);
        exhaust.Cylinder(new Vector3(0.50f, 0.245f, z - 0.02f), Vector3.UnitZ, 0.043f, 0.09f, 18, caps: false);
        exhaustInner.Disc(new Vector3(0.50f, 0.245f, z - 0.075f), -Vector3.UnitZ, 0.038f, 18);

        parts.Add(Part(housing, "Heckleuchten-Gehäuse", new Vector3(0.20f, 0.025f, 0.03f), 0.9f, 1.0f, 100));
        parts.Add(Lamp(brake, "Bremslicht", new Vector3(0.34f, 0.04f, 0.05f), LampKind.Brake, new Vector3(1.0f, 0.10f, 0.08f), 0));
        parts.Add(Lamp(tail, "Schlusslicht", new Vector3(0.34f, 0.04f, 0.05f), LampKind.Tail, new Vector3(0.85f, 0.05f, 0.05f), 0));
        parts.Add(Lamp(indLeft, "Blinker hinten links", new Vector3(0.36f, 0.30f, 0.27f), LampKind.IndicatorLeft, new Vector3(1.0f, 0.60f, 0.08f), 1));
        parts.Add(Lamp(indRight, "Blinker hinten rechts", new Vector3(0.36f, 0.30f, 0.27f), LampKind.IndicatorRight, new Vector3(1.0f, 0.60f, 0.08f), -1));
        parts.Add(Lamp(reverse, "Rückfahrlicht", new Vector3(0.5f, 0.5f, 0.52f), LampKind.Reverse, Vector3.One, 0));
        parts.Add(Part(black, "Diffusor", TrimColor, 0.1f, 0.15f));
        parts.Add(Part(gaps, "Fugen hinten", new Vector3(0.015f, 0.015f, 0.018f), 0, 0));
        parts.Add(Part(reflectors, "Rückstrahler", new Vector3(0.30f, 0.03f, 0.04f), 0.8f, 0.9f, 80));
        var plateRear = Part(plate, "Kennzeichen hinten", new Vector3(0.86f, 0.86f, 0.84f), 0.1f, 0.2f);
        plateRear.Lamp = LampKind.Plate;
        plateRear.LampColor = new Vector3(0.95f, 0.92f, 0.82f);
        parts.Add(plateRear);
        parts.Add(Part(plateInk, "Kennzeichen-Schrift hinten", new Vector3(0.04f, 0.04f, 0.05f), 0.05f, 0.1f));
        parts.Add(Part(euBlue, "EU-Feld hinten", new Vector3(0.05f, 0.16f, 0.55f), 0.05f, 0.1f));
        parts.Add(Part(exhaust, "Endrohr", ChromeColor, 0.8f, 0.9f, 70));
        parts.Add(Part(exhaustInner, "Endrohr innen", new Vector3(0.01f, 0.01f, 0.01f), 0, 0));
    }

    // Kennzeichen „FB E46“ als 5×7-Punktschrift (zusammengefasste Zeilenstücke).
    private static readonly Dictionary<char, string[]> Glyphs = new()
    {
        ['F'] = ["11111", "10000", "10000", "11110", "10000", "10000", "10000"],
        ['B'] = ["11110", "10001", "10001", "11110", "10001", "10001", "11110"],
        ['E'] = ["11111", "10000", "10000", "11110", "10000", "10000", "11111"],
        ['4'] = ["00010", "00110", "01010", "10010", "11111", "00010", "00010"],
        ['6'] = ["00110", "01000", "10000", "11110", "10001", "10001", "01110"],
    };

    private static void PlateText(MeshBuilder ink, bool front, float y)
    {
        const string Text = "FB E46";
        const float Pixel = 0.0105f;
        const float Advance = 6 * Pixel;
        var x0 = -0.17f;
        for (var c = 0; c < Text.Length; c++)
        {
            if (!Glyphs.TryGetValue(Text[c], out var rows))
            {
                continue;
            }

            for (var r = 0; r < rows.Length; r++)
            {
                var row = rows[r];
                var py = y + (3.5f * Pixel) - ((r + 1) * Pixel);
                var k = 0;
                while (k < row.Length)
                {
                    if (row[k] != '1')
                    {
                        k++;
                        continue;
                    }

                    var start = k;
                    while (k < row.Length && row[k] == '1')
                    {
                        k++;
                    }

                    var a = x0 + (c * Advance) + (start * Pixel);
                    var b = x0 + (c * Advance) + (k * Pixel);

                    // Von hinten gesehen liegt +x links: Schrift spiegeln, damit sie lesbar bleibt.
                    if (front)
                    {
                        SurfaceQuad(ink, a, py, b, py + Pixel, 0.009f, front: true);
                    }
                    else
                    {
                        SurfaceQuad(ink, -b, py, -a, py + Pixel, 0.009f, front: false);
                    }
                }
            }
        }
    }

    /// <summary>BMW-Emblem: schwarzer Ring, blau-weiße Viertel.</summary>
    private static void Roundel(List<MeshPart> parts, bool front)
    {
        var ring = new MeshBuilder();
        var blue = new MeshBuilder();
        var white = new MeshBuilder();
        var cy = front ? 0.722f : 0.865f;
        const float R = 0.036f;
        const float Inner = 0.024f;
        Vector3 P(float x, float y, float offset) => SurfacePoint(front ? x : -x, y, front, offset);
        const int Segments = 32;
        var start = ring.VertexCount;
        for (var i = 0; i < Segments; i++)
        {
            var t = i * MathF.Tau / Segments;
            ring.Add(P(R * MathF.Cos(t), cy + (R * MathF.Sin(t)), 0.010f));
            ring.Add(P(Inner * MathF.Cos(t), cy + (Inner * MathF.Sin(t)), 0.010f));
        }

        for (var i = 0; i < Segments; i++)
        {
            var a = start + (2 * i);
            var b = start + (2 * ((i + 1) % Segments));
            if (front)
            {
                ring.Triangle(a, b, b + 1);
                ring.Triangle(a, b + 1, a + 1);
            }
            else
            {
                ring.Triangle(a, b + 1, b);
                ring.Triangle(a, a + 1, b + 1);
            }
        }

        for (var q = 0; q < 4; q++)
        {
            var target = q % 2 == 0 ? white : blue;
            var c = target.Add(P(0, cy, 0.011f));
            const int Steps = 8;
            var first = target.VertexCount;
            for (var i = 0; i <= Steps; i++)
            {
                var t = (q * MathF.PI / 2) + (i * MathF.PI / 2 / Steps);
                target.Add(P(Inner * MathF.Cos(t), cy + (Inner * MathF.Sin(t)), 0.011f));
            }

            for (var i = 0; i < Steps; i++)
            {
                if (front)
                {
                    target.Triangle(c, first + i, first + i + 1);
                }
                else
                {
                    target.Triangle(c, first + i + 1, first + i);
                }
            }
        }

        var suffix = front ? "vorn" : "hinten";
        parts.Add(Part(ring, $"Emblem-Ring {suffix}", new Vector3(0.02f, 0.02f, 0.025f), 0.8f, 0.9f, 80));
        parts.Add(Part(blue, $"Emblem blau {suffix}", new Vector3(0.05f, 0.25f, 0.65f), 0.8f, 0.9f, 80));
        parts.Add(Part(white, $"Emblem weiß {suffix}", new Vector3(0.88f, 0.89f, 0.90f), 0.8f, 0.9f, 80));
    }

    // ---------------- Seiten ----------------

    private static void BuildSides(List<MeshPart> parts, List<LampSpot> lamps)
    {
        var gaps = new MeshBuilder();
        var handles = new MeshBuilder();
        var repLeft = new MeshBuilder();
        var repRight = new MeshBuilder();
        var mirrors = new MeshBuilder();
        var mirrorBase = new MeshBuilder();
        var mirrorGlass = new MeshBuilder();
        var sills = new MeshBuilder();

        foreach (var side in (ReadOnlySpan<float>)[1f, -1f])
        {
            // Türfugen (Coupé: lange, rahmenlose Tür), Fuge Kotflügel/Haube oben entlang der Schulter.
            SidePanel(gaps, side, DoorFrontZ - 0.003f, DoorFrontZ + 0.003f, 0.27f, Top(DoorFrontZ) - 0.004f, 0.0025f, 1, 16);
            SidePanel(gaps, side, DoorRearZ - 0.003f, DoorRearZ + 0.003f, 0.27f, Top(DoorRearZ) - 0.004f, 0.0025f, 1, 16);
            SidePanel(gaps, side, DoorRearZ, DoorFrontZ, 0.268f, 0.274f, 0.0025f, 16, 1);

            // Türgriff knapp unter der Schulterlinie, hinten an der Tür.
            var handleZ = DoorRearZ + 0.20f;
            var handleY = CreaseY(handleZ) - 0.028f;
            SidePanel(handles, side, handleZ - 0.075f, handleZ + 0.075f, handleY - 0.012f, handleY + 0.012f, 0.008f, 6, 2);

            // Seitenblinker am Kotflügel hinter dem Radlauf.
            var repZ = FrontAxleZ - ArchRadius - 0.075f;
            var repY = CreaseY(repZ) - 0.02f;
            var rep = SidePanel(side > 0 ? repLeft : repRight, side, repZ - 0.035f, repZ + 0.035f, repY - 0.011f, repY + 0.011f, 0.005f, 4, 2);
            lamps.Add(new LampSpot(rep.Position + (rep.Normal * LampGap), rep.Normal, side > 0 ? LampKind.IndicatorLeft : LampKind.IndicatorRight, 0.14f));

            // Schwellerkante: schmaler dunkler Streifen.
            SidePanel(sills, side, RearAxleZ + ArchRadius + 0.02f, FrontAxleZ - ArchRadius - 0.02f, 0.20f, 0.235f, 0.002f, 24, 2);

            // Außenspiegel an der vorderen Fensterecke: Fuß, gerundetes Gehäuse in Wagenfarbe, Glas nach hinten.
            const float MirrorZ = 0.70f;
            var beltY = Top(MirrorZ);
            var baseX = GreenhouseX(beltY + 0.03f, MirrorZ);
            var housingCenter = new Vector3(side * (baseX + 0.115f), beltY + 0.085f, MirrorZ - 0.03f);
            Ellipsoid(mirrors, housingCenter, new Vector3(0.105f, 0.060f, 0.052f), Matrix4x4.CreateRotationY(side * -0.10f), 2.8f);
            mirrorBase.Box(new Vector3(side * (baseX + 0.035f), beltY + 0.045f, MirrorZ - 0.01f), new Vector3(0.04f, 0.035f, 0.05f), Matrix4x4.CreateRotationZ(side * 0.35f));
            mirrorGlass.Disc(housingCenter + new Vector3(0, 0, -0.050f), -Vector3.UnitZ, 0.090f, 28, 0.55f);
        }

        parts.Add(Part(gaps, "Fugen", new Vector3(0.015f, 0.015f, 0.018f), 0, 0));
        parts.Add(Paint(handles, "Türgriffe"));
        parts.Add(Lamp(repLeft, "Seitenblinker links", new Vector3(0.55f, 0.52f, 0.46f), LampKind.IndicatorLeft, new Vector3(1.0f, 0.62f, 0.08f), 1));
        parts.Add(Lamp(repRight, "Seitenblinker rechts", new Vector3(0.55f, 0.52f, 0.46f), LampKind.IndicatorRight, new Vector3(1.0f, 0.62f, 0.08f), -1));
        parts.Add(Paint(mirrors, "Außenspiegel"));
        parts.Add(Part(mirrorBase, "Spiegelfuß", TrimColor, 0.1f, 0.2f));
        parts.Add(Part(mirrorGlass, "Spiegelglas", new Vector3(0.25f, 0.28f, 0.32f), 0.95f, 1.0f, 120));
        parts.Add(Part(sills, "Schweller", new Vector3(0.05f, 0.08f, 0.15f), 0.3f, 0.4f));
    }

    // ---------------- Räder ----------------

    private static void BuildWheels(List<MeshPart> parts)
    {
        Vector3[] centers =
        [
            new(TrackHalf, WheelRadius, FrontAxleZ), new(-TrackHalf, WheelRadius, FrontAxleZ),
            new(TrackHalf, WheelRadius, RearAxleZ), new(-TrackHalf, WheelRadius, RearAxleZ),
        ];
        Vector2[] tireProfile =
        [
            new(0.222f, -0.098f), new(0.262f, -0.108f), new(0.292f, -0.111f), new(0.309f, -0.104f),
            new(0.316f, -0.088f), new(0.316f, 0.088f), new(0.309f, 0.104f), new(0.292f, 0.111f),
            new(0.262f, 0.108f), new(0.222f, 0.098f),
        ];

        for (var k = 0; k < 4; k++)
        {
            var c = centers[k];
            var side = MathF.Sign(c.X);
            var outward = new Vector3(side, 0, 0);

            var tire = new MeshBuilder();
            tire.Lathe(c, Vector3.UnitX, tireProfile, 40);
            var tirePart = Part(tire, $"Reifen {k}", TireColor, 0.03f, 0.08f, 12);
            parts.Add(tirePart);

            var barrel = new MeshBuilder();
            barrel.Cylinder(c, Vector3.UnitX, 0.214f, 0.094f, 32, caps: false);
            barrel.Disc(c - (outward * 0.02f), outward, 0.212f, 32);
            parts.Add(Part(barrel, $"Felgenbett {k}", new Vector3(0.07f, 0.07f, 0.08f), 0.2f, 0.3f));

            var brakes = new MeshBuilder();
            brakes.Disc(c + (outward * 0.012f), outward, 0.152f, 28);
            parts.Add(Part(brakes, $"Bremsscheibe {k}", new Vector3(0.36f, 0.36f, 0.37f), 0.35f, 0.4f));

            var caliper = new MeshBuilder();
            var caliperAngle = k < 2 ? -0.45f : 0.45f;
            var caliperPos = c + (outward * 0.03f) + new Vector3(0, MathF.Cos(caliperAngle) * 0.12f, -MathF.Sin(caliperAngle) * 0.12f * (k < 2 ? -1 : 1));
            caliper.Box(caliperPos, new Vector3(0.022f, 0.05f, 0.03f), Matrix4x4.CreateRotationX(caliperAngle));
            parts.Add(Part(caliper, $"Bremssattel {k}", new Vector3(0.12f, 0.12f, 0.13f), 0.2f, 0.3f));

            // Felge: Sternspeichen-Design (5 Doppelspeichen), Nabe, Felgenhorn – dreht mit.
            var rim = new MeshBuilder();
            for (var s = 0; s < 5; s++)
            {
                foreach (var offset in (ReadOnlySpan<float>)[-0.13f, 0.13f])
                {
                    var angle = (s * MathF.Tau / 5) + offset;
                    var rot = Matrix4x4.CreateRotationX(angle);
                    var dir = Vector3.TransformNormal(Vector3.UnitY, rot);
                    rim.Box(c + (outward * 0.072f) + (dir * 0.128f), new Vector3(0.012f, 0.078f, 0.0115f), rot);
                }
            }

            rim.Cylinder(c + (outward * 0.075f), outward, 0.05f, 0.012f, 20);
            rim.Ring(c + (outward * 0.088f), outward, 0.196f, 0.219f, 40);
            var rimPart = Part(rim, $"Felge {k}", SilverColor, 0.6f, 0.7f, 60);
            rimPart.Wheel = k;
            rimPart.Pivot = c;
            parts.Add(rimPart);

            var bolts = new MeshBuilder();
            for (var b = 0; b < 5; b++)
            {
                var angle = (b * MathF.Tau / 5) + (MathF.PI / 5);
                var dir = new Vector3(0, MathF.Cos(angle), MathF.Sin(angle));
                bolts.Disc(c + (outward * 0.089f) + (dir * 0.033f), outward, 0.007f, 8);
            }

            var boltPart = Part(bolts, $"Radschrauben {k}", new Vector3(0.18f, 0.18f, 0.2f), 0.4f, 0.5f);
            boltPart.Wheel = k;
            boltPart.Pivot = c;
            parts.Add(boltPart);
        }
    }

    // ---------------- Hilfen ----------------

    private readonly record struct Anchor(Vector3 Position, Vector3 Normal);

    /// <summary>Abstand des Leuchtpunkts vor dem Glas (knapp davor, damit er nicht neben der Karosserie schwebt).</summary>
    private const float LampGap = 0.010f;

    /// <summary>Fläche auf der Bugschürze (folgt der Außenhaut), Umriss als Superellipse.</summary>
    private static Anchor FrontBlob(MeshBuilder builder, float cx, float cy, float rx, float ry, float offset, float n) =>
        SurfaceBlob(builder, cx, cy, rx, ry, offset, n, front: true);

    private static Anchor RearBlob(MeshBuilder builder, float cx, float cy, float rx, float ry, float offset, float n) =>
        SurfaceBlob(builder, cx, cy, rx, ry, offset, n, front: false);

    private static Vector3 SurfacePoint(float x, float y, bool front, float offset)
    {
        // Nicht über die Seitenwand hinaus (sonst landet der Punkt auf dem Dach, der Haube oder mitten auf der Flanke).
        var maxX = SideX(y, front ? 1.93f : -1.93f) - 0.004f;
        x = Math.Clamp(x, -maxX, maxX);
        var z = front ? FrontZ(x, y) : RearZ(x, y);
        var normal = SurfaceNormal(x, y, front);
        return new Vector3(x, y, z) + (normal * offset);
    }

    private static Vector3 SurfaceNormal(float x, float y, bool front)
    {
        const float H = 0.01f;
        Func<float, float, float> zf = front ? FrontZ : RearZ;
        var dzdx = (zf(x + H, y) - zf(x - H, y)) / (2 * H);
        var dzdy = (zf(x, y + H) - zf(x, y - H)) / (2 * H);
        var sign = front ? 1 : -1;
        var n = new Vector3(-dzdx * sign, -dzdy * sign, sign);

        // Sehr flache Stellen (Kotflügelseite): Normale begrenzen, damit sie nicht kippt.
        return Vector3.Normalize(n);
    }

    private static Anchor SurfaceBlob(MeshBuilder builder, float cx, float cy, float rx, float ry, float offset, float n, bool front)
    {
        const int Segments = 28;
        const int Rings = 3;
        var center = builder.Add(SurfacePoint(cx, cy, front, offset));
        var first = builder.VertexCount;
        for (var r = 1; r <= Rings; r++)
        {
            var scale = r / (float)Rings;
            for (var i = 0; i < Segments; i++)
            {
                var t = i * MathF.Tau / Segments;
                var x = cx + (rx * scale * SuperPow(MathF.Cos(t), 2 / n));
                var y = cy + (ry * scale * SuperPow(MathF.Sin(t), 2 / n));
                builder.Add(SurfacePoint(x, y, front, offset));
            }
        }

        for (var i = 0; i < Segments; i++)
        {
            var i1 = (i + 1) % Segments;
            builder.Triangle(center, first + i1, first + i);
        }

        for (var r = 0; r < Rings - 1; r++)
        {
            var a = first + (r * Segments);
            var b = first + ((r + 1) * Segments);
            for (var i = 0; i < Segments; i++)
            {
                var i1 = (i + 1) % Segments;
                builder.Triangle(a + i, a + i1, b + i1);
                builder.Triangle(a + i, b + i1, b + i);
            }
        }

        var position = SurfacePoint(cx, cy, front, offset);
        return new Anchor(position, SurfaceNormal(cx, cy, front));
    }

    private static void FrontRing(MeshBuilder builder, float cx, float cy, float inner, float outer, float offset)
    {
        const int Segments = 36;
        var start = builder.VertexCount;
        for (var i = 0; i < Segments; i++)
        {
            var t = i * MathF.Tau / Segments;
            builder.Add(SurfacePoint(cx + (inner * MathF.Cos(t)), cy + (inner * MathF.Sin(t)), true, offset));
            builder.Add(SurfacePoint(cx + (outer * MathF.Cos(t)), cy + (outer * MathF.Sin(t)), true, offset));
        }

        for (var i = 0; i < Segments; i++)
        {
            var a = start + (2 * i);
            var b = start + (2 * ((i + 1) % Segments));
            builder.Triangle(a, a + 1, b + 1);
            builder.Triangle(a, b + 1, b);
        }
    }

    /// <summary>Geschlossene Catmull-Rom-Kurve durch die Kontrollpunkte (gleichmäßig abgetastet).</summary>
    private static Vector2[] Spline(IReadOnlyList<Vector2> control, int samples)
    {
        var n = control.Count;
        var result = new Vector2[samples];
        for (var i = 0; i < samples; i++)
        {
            var u = i * n / (float)samples;
            var k = (int)MathF.Floor(u);
            var t = u - k;
            var p0 = control[(k - 1 + n) % n];
            var p1 = control[k % n];
            var p2 = control[(k + 1) % n];
            var p3 = control[(k + 2) % n];
            var t2 = t * t;
            var t3 = t2 * t;
            result[i] = 0.5f * ((2 * p1) + ((p2 - p0) * t) + (((2 * p0) - (5 * p1) + (4 * p2) - p3) * t2) + (((3 * p1) - p0 - (3 * p2) + p3) * t3));
        }

        return result;
    }

    /// <summary>Umriss für die rechte Seite spiegeln (x → −x, Reihenfolge umgedreht).</summary>
    private static Vector2[] Mirror(Vector2[] outline, float side)
    {
        if (side > 0)
        {
            return outline;
        }

        var result = new Vector2[outline.Length];
        for (var i = 0; i < outline.Length; i++)
        {
            var p = outline[outline.Length - 1 - i];
            result[i] = new Vector2(-p.X, p.Y);
        }

        return result;
    }

    private static Vector2 Centroid(IReadOnlyList<Vector2> outline)
    {
        var c = Vector2.Zero;
        foreach (var p in outline)
        {
            c += p;
        }

        return c / outline.Count;
    }

    /// <summary>Umriss gleichmäßig nach innen versetzen (für Rahmen).</summary>
    private static Vector2[] Shrink(Vector2[] outline, float amount)
    {
        var c = Centroid(outline);
        var result = new Vector2[outline.Length];
        for (var i = 0; i < outline.Length; i++)
        {
            var d = outline[i] - c;
            var length = d.Length();
            result[i] = length > amount ? c + (d * ((length - amount) / length)) : c;
        }

        return result;
    }

    /// <summary>Senkrechte Ausdehnung eines Umrisses bei x (null, wenn x außerhalb liegt).</summary>
    private static (float Lo, float Hi)? Extent(Vector2[] outline, float x)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (var i = 0; i < outline.Length; i++)
        {
            var a = outline[i];
            var b = outline[(i + 1) % outline.Length];
            if ((a.X - x) * (b.X - x) > 0 || MathF.Abs(b.X - a.X) < 1e-6f)
            {
                continue;
            }

            var y = a.Y + ((b.Y - a.Y) * (x - a.X) / (b.X - a.X));
            lo = MathF.Min(lo, y);
            hi = MathF.Max(hi, y);
        }

        return hi > lo ? (lo, hi) : null;
    }

    /// <summary>
    /// Fläche mit freiem (sternförmigem) Umriss auf Bug oder Heck, folgt der Außenhaut.
    /// Umriss gegen den Uhrzeigersinn von vorn gesehen (Bug) bzw. wie mit <see cref="Mirror"/> erzeugt.
    /// </summary>
    private static Anchor SurfacePolygon(MeshBuilder builder, Vector2[] outline, float offset, bool front)
    {
        const int Rings = 3;
        var c = Centroid(outline);
        var n = outline.Length;

        // Umlaufsinn so wählen, dass die Fläche nach außen zeigt.
        var area = 0f;
        for (var i = 0; i < n; i++)
        {
            var a = outline[i];
            var b = outline[(i + 1) % n];
            area += (a.X * b.Y) - (b.X * a.Y);
        }

        var ccw = (area > 0) == front;
        var vertices = new Dictionary<Vector2, int>();
        var points = new List<Vector3>();
        int Vertex(Vector2 q)
        {
            if (!vertices.TryGetValue(q, out var index))
            {
                var point = SurfacePoint(q.X, q.Y, front, offset);
                index = builder.Add(point);
                vertices[q] = index;
                points.Add(point);
            }

            return index;
        }

        var baseIndex = Vertex(c);
        Vector3 At(Vector2 q) => points[Vertex(q) - baseIndex];

        // An der Fahrzeugecke würde ein gerades Dreieck unter das Blech tauchen: Kanten teilen, bis sie der Haut folgen.
        float Sag(Vector2 u, Vector2 v) => Vector3.Distance(SurfacePoint((u.X + v.X) / 2, (u.Y + v.Y) / 2, front, offset), (At(u) + At(v)) / 2);

        void Tri(Vector2 u, Vector2 v, Vector2 w, int depth)
        {
            if (depth < 9)
            {
                var (uv, vw, wu) = (Sag(u, v), Sag(v, w), Sag(w, u));
                var worst = MathF.Max(uv, MathF.Max(vw, wu));
                if (worst > 0.0015f)
                {
                    if (worst == uv)
                    {
                        Split(u, v, w, depth);
                    }
                    else if (worst == vw)
                    {
                        Split(v, w, u, depth);
                    }
                    else
                    {
                        Split(w, u, v, depth);
                    }

                    return;
                }
            }

            if (ccw)
            {
                builder.Triangle(Vertex(u), Vertex(v), Vertex(w));
            }
            else
            {
                builder.Triangle(Vertex(u), Vertex(w), Vertex(v));
            }
        }

        void Split(Vector2 u, Vector2 v, Vector2 w, int depth)
        {
            var m = (u + v) / 2;
            Tri(u, m, w, depth + 1);
            Tri(m, v, w, depth + 1);
        }

        Vector2 Ring(int r, int i) => r == Rings ? outline[i % n] : c + ((outline[i % n] - c) * (r / (float)Rings));
        for (var i = 0; i < n; i++)
        {
            Tri(c, Ring(1, i), Ring(1, i + 1), 0);
            for (var r = 1; r < Rings; r++)
            {
                Tri(Ring(r, i), Ring(r + 1, i), Ring(r + 1, i + 1), 0);
                Tri(Ring(r, i), Ring(r + 1, i + 1), Ring(r, i + 1), 0);
            }
        }

        return new Anchor(SurfacePoint(c.X, c.Y, front, offset), SurfaceNormal(c.X, c.Y, front));
    }

    /// <summary>
    /// Glas um die vordere Fahrzeugecke: von zFront (Bug) bis zRear (Kotflügel), Höhe vorn yLo0..yHi0, hinten yLo1..yHi1.
    /// Über die Seitenwand (y, z) aufgebaut, damit es der Rundung ohne Verzerrung folgt.
    /// </summary>
    private static Anchor CornerLens(MeshBuilder builder, float side, float zFront, float zRear, float yLo0, float yHi0, float yLo1, float yHi1, float offset)
    {
        const int Along = 28;
        const int Up = 8;
        (Vector3 Position, Vector3 Normal) At(float t, float v)
        {
            // Enden abrunden: die Höhe läuft an beiden Seiten weich zusammen.
            var ends = MathF.Pow(1 - MathF.Pow(MathF.Abs((2 * t) - 1), 5), 0.5f);
            var lo = yLo0 + ((yLo1 - yLo0) * t);
            var hi = yHi0 + ((yHi1 - yHi0) * t);
            var y = ((lo + hi) / 2) + ((hi - lo) * (v - 0.5f) * (0.35f + (0.65f * ends)));
            var z = zFront + ((zRear - zFront) * t);
            const float H = 0.004f;
            var normal = Vector3.Normalize(new Vector3(side, -(SideX(y + H, z) - SideX(y - H, z)) / (2 * H), -(SideX(y, z + H) - SideX(y, z - H)) / (2 * H)));
            return (new Vector3(side * SideX(y, z), y, z) + (normal * offset), normal);
        }

        var rows = new Vector3[Up + 1][];
        for (var a = 0; a <= Up; a++)
        {
            var row = new Vector3[Along + 1];
            for (var b = 0; b <= Along; b++)
            {
                row[b] = At(b / (float)Along, a / (float)Up).Position;
            }

            rows[a] = row;
        }

        // Umlaufsinn aus der ersten Zelle: Fläche muss nach außen zeigen.
        var mid = At(0.5f, 0.5f);
        var (p0, p1, p2) = (rows[Up / 2][Along / 2], rows[Up / 2][(Along / 2) + 1], rows[(Up / 2) + 1][Along / 2]);
        var probe = new MeshBuilder();
        probe.Grid([[p0, p1], [p2, p2 + p1 - p0]]);
        var outward = Vector3.Dot(probe.Build("", Vector3.One).Normals[0], mid.Normal) > 0;
        builder.Grid(rows, flip: !outward);
        return new Anchor(mid.Position, mid.Normal);
    }

    /// <summary>Rechteck (x0..x1, y0..y1) auf Bug oder Heck, unterteilt, damit es der Wölbung folgt.</summary>
    private static void SurfaceQuad(MeshBuilder builder, float x0, float y0, float x1, float y1, float offset, bool front)
    {
        var nx = Math.Clamp((int)MathF.Ceiling(MathF.Abs(x1 - x0) / 0.04f), 1, 24);
        var ny = Math.Clamp((int)MathF.Ceiling(MathF.Abs(y1 - y0) / 0.04f), 1, 12);
        var rows = new Vector3[ny + 1][];
        for (var a = 0; a <= ny; a++)
        {
            var y = y0 + ((y1 - y0) * a / ny);
            var row = new Vector3[nx + 1];
            for (var b = 0; b <= nx; b++)
            {
                row[b] = SurfacePoint(x0 + ((x1 - x0) * b / nx), y, front, offset);
            }

            rows[a] = row;
        }

        builder.Grid(rows, flip: !front);
    }

    /// <summary>Gerundeter Körper (Superellipsoid), z. B. Spiegelgehäuse.</summary>
    private static void Ellipsoid(MeshBuilder builder, Vector3 center, Vector3 half, Matrix4x4 rotation, float exponent)
    {
        const int Segments = 24;
        const int Rings = 12;
        var rows = new Vector3[Rings + 1][];
        for (var i = 0; i <= Rings; i++)
        {
            var phi = (-MathF.PI / 2) + (MathF.PI * i / Rings);
            var row = new Vector3[Segments];
            for (var k = 0; k < Segments; k++)
            {
                var theta = k * MathF.Tau / Segments;
                var cp = SuperPow(MathF.Cos(phi), 2 / exponent);
                var local = new Vector3(
                    cp * SuperPow(MathF.Cos(theta), 2 / exponent) * half.X,
                    SuperPow(MathF.Sin(phi), 2 / exponent) * half.Y,
                    cp * SuperPow(MathF.Sin(theta), 2 / exponent) * half.Z);
                row[k] = center + Vector3.TransformNormal(local, rotation);
            }

            rows[i] = row;
        }

        // Umlaufsinn prüfen: Normale des ersten Vierecks muss nach außen zeigen.
        var a = rows[Rings / 2][0];
        var b = rows[Rings / 2][1];
        var d = rows[(Rings / 2) + 1][0];
        var outward = Vector3.Dot(Vector3.Cross(d - a, b - a), a - center) > 0;
        builder.Grid(rows, closeRows: true, flip: !outward);
    }

    /// <summary>Fläche auf der Seitenwand (Fugen, Griffe, Seitenblinker).</summary>
    private static Anchor SidePanel(MeshBuilder builder, float side, float z0, float z1, float y0, float y1, float offset, int nz, int ny)
    {
        var rows = new Vector3[ny + 1][];
        for (var a = 0; a <= ny; a++)
        {
            var y = y0 + ((y1 - y0) * a / ny);
            var row = new Vector3[nz + 1];
            for (var b = 0; b <= nz; b++)
            {
                var z = z0 + ((z1 - z0) * b / nz);
                row[b] = new Vector3(side * (SideX(y, z) + offset), y, z);
            }

            rows[a] = row;
        }

        builder.Grid(rows);
        var cy = (y0 + y1) / 2;
        var cz = (z0 + z1) / 2;
        return new Anchor(new Vector3(side * (SideX(cy, cz) + offset), cy, cz), new Vector3(side, 0, 0));
    }

    private static MeshPart Paint(MeshBuilder builder, string name) => Part(builder, name, PaintColor, 0.55f, 0.8f, 70);

    private static MeshPart Part(MeshBuilder builder, string name, Vector3 color, float gloss, float specular, float shininess = 30)
    {
        var part = builder.Build(name, color);
        part.Gloss = gloss;
        part.Specular = specular;
        part.Shininess = shininess;
        return part;
    }

    private static MeshPart Lamp(MeshBuilder builder, string name, Vector3 offColor, LampKind kind, Vector3 onColor, int side)
    {
        var part = Part(builder, name, offColor, 0.7f, 0.9f, 80);
        part.Lamp = kind;
        part.LampColor = onColor;
        part.Pivot = new Vector3(side, 0, 0);
        return part;
    }

    private static MeshPart Paint(IndexedSurface surface, string name) => Paint(surface.Builder, name);

    /// <summary>Gitterzellen in einen Baukasten übernehmen; gleiche Gitterpunkte teilen sich Eckpunkte.</summary>
    private sealed class IndexedSurface
    {
        private readonly Dictionary<(int, int), int> _map = [];

        public MeshBuilder Builder { get; } = new();

        public void Quad(Vector3[][] grid, int i0, int i1, int jA, int jB)
        {
            var cols = grid[0].Length;
            var a = Index(grid, i0, jA % cols);
            var b = Index(grid, i0, jB % cols);
            var c = Index(grid, i1, jB % cols);
            var d = Index(grid, i1, jA % cols);
            Builder.Triangle(a, c, b);
            Builder.Triangle(a, d, c);
        }

        private int Index(Vector3[][] grid, int i, int j)
        {
            if (!_map.TryGetValue((i, j), out var index))
            {
                index = Builder.Add(grid[i][j]);
                _map[(i, j)] = index;
            }

            return index;
        }
    }
}
