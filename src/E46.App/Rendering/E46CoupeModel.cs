using System.Numerics;

namespace E46.App.Rendering;

/// <summary>
/// Eingebautes 3D-Modell: E46 Coupé (320cd), prozedural aus Querschnitten gebaut.
/// Maße nach Datenblatt: Länge 4,49 m, Breite 1,76 m, Höhe 1,37 m, Radstand 2,725 m.
/// Koordinaten: Meter, Y oben, +Z Fahrtrichtung, +X linke Fahrzeugseite.
/// </summary>
public static class E46CoupeModel
{
    public const float HalfLength = 2.245f;
    public const float MaxHalfWidth = 0.878f;
    public const float FrontAxleZ = 1.37f;
    public const float RearAxleZ = -1.355f;
    public const float TrackHalf = 0.74f;
    public const float WheelRadius = 0.316f;

    private const float ArchRadius = 0.372f;
    private const float ArchCenterY = 0.30f;
    private const float WindshieldBaseZ = 0.80f;
    private const float RoofFrontZ = -0.02f;
    private const float RoofRearZ = -0.72f;
    private const float RearWindowBaseZ = -1.30f;
    private const float RoofHeight = 1.375f;
    private const float TopExponent = 9f;
    private const float BottomExponent = 4.5f;
    private const float FrontRound = 0.17f;
    private const float RearRound = 0.15f;

    public static readonly Vector3 PaintColor = new(0.10f, 0.21f, 0.42f);
    private static readonly Vector3 GlassColor = new(0.025f, 0.035f, 0.045f);
    private static readonly Vector3 TrimColor = new(0.028f, 0.03f, 0.034f);
    private static readonly Vector3 LinerColor = new(0.02f, 0.02f, 0.022f);
    private static readonly Vector3 ChromeColor = new(0.70f, 0.72f, 0.76f);
    private static readonly Vector3 SilverColor = new(0.66f, 0.68f, 0.71f);
    private static readonly Vector3 TireColor = new(0.05f, 0.05f, 0.055f);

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

    /// <summary>Halbe Breite der Karosserie an der Stelle z (Draufsicht).</summary>
    public static float HalfWidth(float z)
    {
        if (z > 1.55f)
        {
            var t = (z - 1.55f) / (HalfLength - 1.55f);
            return MaxHalfWidth * (1 - (0.16f * MathF.Pow(t, 2.2f)));
        }

        if (z < -1.75f)
        {
            var t = (-1.75f - z) / (HalfLength - 1.75f);
            return MaxHalfWidth * (1 - (0.085f * MathF.Pow(t, 2.4f)));
        }

        return MaxHalfWidth;
    }

    private static float Bottom(float z)
    {
        if (z > 1.85f)
        {
            return 0.17f + (0.05f * ((z - 1.85f) / (HalfLength - 1.85f)));
        }

        return z < -1.9f ? 0.17f + (0.10f * ((-1.9f - z) / (HalfLength - 1.9f))) : 0.17f;
    }

    /// <summary>Oberkante: Motorhaube, Gürtellinie, Kofferraum.</summary>
    public static float Top(float z)
    {
        if (z >= WindshieldBaseZ)
        {
            var t = (z - WindshieldBaseZ) / (HalfLength - WindshieldBaseZ);
            return 0.948f - (0.218f * MathF.Pow(t, 1.35f));
        }

        if (z >= RearWindowBaseZ)
        {
            return 0.948f + (0.022f * ((WindshieldBaseZ - z) / (WindshieldBaseZ - RearWindowBaseZ)));
        }

        var r = (RearWindowBaseZ - z) / (HalfLength + RearWindowBaseZ);
        return 0.97f + (0.006f * r) - (0.06f * r * r * r);
    }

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

        return MathF.Pow(1 - MathF.Pow(t, 2.6f), 1 / 2.6f);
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
        return new Section(HalfWidth(z) * s, mid + (half * (1 - s) * 0.15f), half * s);
    }

    private static float SuperPow(float value, float exponent) => MathF.Sign(value) * MathF.Pow(MathF.Abs(value), exponent);

    private static Vector3 ProfilePoint(Section section, float angle)
    {
        var c = MathF.Cos(angle);
        var s = MathF.Sin(angle);
        var n = s > 0 ? TopExponent : BottomExponent;
        var x = section.HalfWidth * SuperPow(c, 2 / n);
        var v = SuperPow(s, 2 / n);
        var y = section.Mid + (section.HalfHeight * v);
        x *= 1 - (0.075f * MathF.Pow(MathF.Max(0, v), 1.6f)) - (0.06f * MathF.Pow(MathF.Max(0, -v), 2));
        return new Vector3(x, y, 0);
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
        var x = section.HalfWidth * xr;
        x *= 1 - (0.075f * MathF.Pow(MathF.Max(0, v), 1.6f)) - (0.06f * MathF.Pow(MathF.Max(0, -v), 2));
        return x;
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
        for (var z = -HalfLength; z <= HalfLength + 1e-4f; z += 0.055f)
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
        const int ProfileCount = 56;
        var stations = Stations();
        var points = new Vector3[stations.Length][];
        var clamped = new bool[stations.Length][];
        for (var i = 0; i < stations.Length; i++)
        {
            var z = stations[i];
            var section = SectionAt(z);
            var arch = ArchBottom(z);
            var row = new Vector3[ProfileCount];
            var rowClamped = new bool[ProfileCount];
            for (var j = 0; j < ProfileCount; j++)
            {
                var angle = (-MathF.PI / 2) + (j * MathF.Tau / ProfileCount);
                var p = ProfilePoint(section, angle);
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

        Range(WindshieldBaseZ, RoofFrontZ, 14);
        Range(RoofFrontZ, -0.24f, 4);
        Range(-0.24f, -0.30f, 1);
        Range(-0.30f, RoofRearZ, 6);
        Range(RoofRearZ, -0.88f, 3);
        Range(-0.88f, RearWindowBaseZ, 9);
        zs.Add(RearWindowBaseZ);

        const int Side = 4;
        const int Corner = 4;
        const int Roof = 8;
        var count = (2 * (Side + Corner)) + Roof + 1;
        var rows = new Vector3[zs.Count][];
        for (var i = 0; i < zs.Count; i++)
        {
            var z = zs[i];
            var belt = Top(z) - 0.012f;
            var top = RoofLine(z);
            var height = MathF.Max(top - belt, 0.0005f);
            var wb = MathF.Max(SideX(belt - 0.004f, z) - 0.03f, 0.1f);
            var wt = wb - (0.17f * (height / (RoofHeight - belt)));
            var rc = MathF.Min(0.06f, height * 0.4f);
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
        var trim = new IndexedSurface();
        var cols = rows[0].Length;
        for (var i = 0; i < rows.Length - 1; i++)
        {
            var zMid = (zs[i] + zs[i + 1]) / 2;
            var windshield = zMid > RoofFrontZ;
            var rearWindow = zMid < RoofRearZ;
            for (var j = 0; j < cols - 1; j++)
            {
                var isSide = j < Side + (Corner / 2) || j >= cols - 1 - Side - (Corner / 2);
                var isCorner = !isSide && (j < Side + Corner || j >= cols - 1 - Side - Corner);
                IndexedSurface target;
                if (isSide)
                {
                    target = zMid < -0.95f ? paint : zMid is < -0.24f and > -0.30f ? trim : glass;
                }
                else if (isCorner)
                {
                    target = paint;
                }
                else
                {
                    target = windshield || rearWindow ? glass : paint;
                }

                target.Quad(rows, i, i + 1, j, j + 1);
            }
        }

        parts.Add(Part(glass.Builder, "Scheiben", GlassColor, 0.85f, 0.9f, 80));
        parts.Add(Paint(paint.Builder, "Dach"));
        parts.Add(Part(trim.Builder, "Fensterrahmen", TrimColor, 0.3f, 0.3f));
    }

    private static float RoofLine(float z)
    {
        if (z > RoofFrontZ)
        {
            var belt = Top(WindshieldBaseZ);
            var t = (WindshieldBaseZ - z) / (WindshieldBaseZ - RoofFrontZ);
            return belt + ((RoofHeight - belt) * MathF.Pow(t, 0.82f));
        }

        if (z >= RoofRearZ)
        {
            return RoofHeight + (0.006f * MathF.Sin(MathF.PI * (RoofFrontZ - z) / (RoofFrontZ - RoofRearZ)));
        }

        var beltRear = Top(RearWindowBaseZ);
        var r = (RoofRearZ - z) / (RoofRearZ - RearWindowBaseZ);
        return RoofHeight - ((RoofHeight - beltRear) * MathF.Pow(r, 1.35f));
    }

    // ---------------- Bug ----------------

    private static void BuildFront(List<MeshPart> parts, List<LampSpot> lamps)
    {
        var housing = new MeshBuilder();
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
            // Scheinwerfer: dunkles Gehäuse, zwei Rundscheinwerfer mit Standlichtring, Blinker außen.
            FrontBlob(housing, side * 0.565f, 0.668f, 0.24f, 0.068f, 0.004f, 3.2f);
            var low = side > 0 ? lowLeft : lowRight;
            var lowCenter = FrontBlob(low, side * 0.665f, 0.666f, 0.056f, 0.056f, 0.009f, 2);
            var highCenter = FrontBlob(high, side * 0.46f, 0.668f, 0.053f, 0.053f, 0.009f, 2);
            FrontRing(rings, side * 0.665f, 0.666f, 0.058f, 0.07f, 0.011f);
            FrontRing(rings, side * 0.46f, 0.668f, 0.055f, 0.066f, 0.011f);
            var indCenter = FrontBlob(side > 0 ? indLeft : indRight, side * 0.775f, 0.655f, 0.026f, 0.042f, 0.009f, 3);

            lamps.Add(new LampSpot(lowCenter.Position + (lowCenter.Normal * 0.03f), lowCenter.Normal, LampKind.LowBeam, 0.55f));
            lamps.Add(new LampSpot(highCenter.Position + (highCenter.Normal * 0.03f), highCenter.Normal, LampKind.HighBeam, 0.55f));
            lamps.Add(new LampSpot(lowCenter.Position + (lowCenter.Normal * 0.035f), lowCenter.Normal, LampKind.AngelEye, 0.17f));
            lamps.Add(new LampSpot(highCenter.Position + (highCenter.Normal * 0.035f), highCenter.Normal, LampKind.AngelEye, 0.16f));
            lamps.Add(new LampSpot(indCenter.Position + (indCenter.Normal * 0.03f), indCenter.Normal, side > 0 ? LampKind.IndicatorLeft : LampKind.IndicatorRight, 0.32f));

            // Seitliche Lufteinlässe mit Nebelscheinwerfern.
            FrontBlob(black, side * 0.585f, 0.33f, 0.135f, 0.058f, 0.004f, 5);
            var fogCenter = FrontBlob(fog, side * 0.60f, 0.33f, 0.045f, 0.045f, 0.008f, 2);
            lamps.Add(new LampSpot(fogCenter.Position + (fogCenter.Normal * 0.03f), fogCenter.Normal, LampKind.Fog, 0.35f));

            // Niere: Chromrahmen, schwarze Füllung, Stäbe.
            FrontBlob(chrome, side * 0.108f, 0.615f, 0.078f, 0.088f, 0.005f, 3.4f);
            FrontBlob(black, side * 0.108f, 0.615f, 0.064f, 0.074f, 0.008f, 3.4f);
            for (var k = -3; k <= 3; k++)
            {
                FrontBlob(chrome, (side * 0.108f) + (k * 0.017f), 0.615f, 0.0035f, 0.066f, 0.011f, 6);
            }
        }

        // Mittlerer Lufteinlass, Kennzeichen.
        FrontBlob(black, 0, 0.33f, 0.33f, 0.052f, 0.004f, 6);
        FrontBlob(plate, 0, 0.462f, 0.26f, 0.057f, 0.006f, 10);
        FrontBlob(euBlue, -0.243f, 0.462f, 0.017f, 0.052f, 0.009f, 10);
        PlateText(plateInk, front: true, 0.462f);

        parts.Add(Part(housing, "Scheinwerfer-Gehäuse", new Vector3(0.12f, 0.13f, 0.15f), 0.75f, 0.9f, 60));
        parts.Add(Lamp(lowLeft, "Abblendlicht links", new Vector3(0.55f, 0.57f, 0.60f), LampKind.LowBeam, new Vector3(1.0f, 0.97f, 0.88f), 1));
        parts.Add(Lamp(lowRight, "Abblendlicht rechts", new Vector3(0.55f, 0.57f, 0.60f), LampKind.LowBeam, new Vector3(1.0f, 0.97f, 0.88f), -1));
        parts.Add(Lamp(high, "Fernlicht", new Vector3(0.50f, 0.52f, 0.56f), LampKind.HighBeam, new Vector3(0.95f, 0.97f, 1.0f), 0));
        parts.Add(Lamp(rings, "Standlichtringe", new Vector3(0.36f, 0.38f, 0.42f), LampKind.AngelEye, new Vector3(0.82f, 0.92f, 1.0f), 0));
        parts.Add(Lamp(indLeft, "Blinker vorn links", new Vector3(0.48f, 0.34f, 0.12f), LampKind.IndicatorLeft, new Vector3(1.0f, 0.62f, 0.08f), 1));
        parts.Add(Lamp(indRight, "Blinker vorn rechts", new Vector3(0.48f, 0.34f, 0.12f), LampKind.IndicatorRight, new Vector3(1.0f, 0.62f, 0.08f), -1));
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
        var brake = new MeshBuilder();
        var tail = new MeshBuilder();
        var indLeft = new MeshBuilder();
        var indRight = new MeshBuilder();
        var reverse = new MeshBuilder();
        var black = new MeshBuilder();
        var plate = new MeshBuilder();
        var plateInk = new MeshBuilder();
        var euBlue = new MeshBuilder();
        var exhaust = new MeshBuilder();
        var exhaustInner = new MeshBuilder();

        foreach (var side in (ReadOnlySpan<float>)[1f, -1f])
        {
            // L-förmige Heckleuchte: außen oben Brems-/Schlusslicht, darunter Blinker, innen Schlusslicht + Rückfahrlicht.
            var brakeCenter = RearBlob(brake, side * 0.69f, 0.835f, 0.15f, 0.042f, 0.006f, 6);
            var indCenter = RearBlob(side > 0 ? indLeft : indRight, side * 0.70f, 0.76f, 0.13f, 0.028f, 0.006f, 6);
            var tailCenter = RearBlob(tail, side * 0.44f, 0.852f, 0.12f, 0.032f, 0.006f, 6);
            var reverseCenter = RearBlob(reverse, side * 0.33f, 0.852f, 0.026f, 0.024f, 0.009f, 4);
            lamps.Add(new LampSpot(brakeCenter.Position + (brakeCenter.Normal * 0.03f), brakeCenter.Normal, LampKind.Brake, 0.42f));
            lamps.Add(new LampSpot(brakeCenter.Position + (brakeCenter.Normal * 0.03f), brakeCenter.Normal, LampKind.Tail, 0.26f));
            lamps.Add(new LampSpot(tailCenter.Position + (tailCenter.Normal * 0.03f), tailCenter.Normal, LampKind.Tail, 0.22f));
            lamps.Add(new LampSpot(indCenter.Position + (indCenter.Normal * 0.03f), indCenter.Normal, side > 0 ? LampKind.IndicatorLeft : LampKind.IndicatorRight, 0.32f));
            lamps.Add(new LampSpot(reverseCenter.Position + (reverseCenter.Normal * 0.03f), reverseCenter.Normal, LampKind.Reverse, 0.25f));
        }

        RearBlob(black, 0, 0.30f, 0.56f, 0.06f, 0.004f, 6);
        RearBlob(plate, 0, 0.55f, 0.26f, 0.057f, 0.006f, 10);
        RearBlob(euBlue, 0.243f, 0.55f, 0.017f, 0.052f, 0.009f, 10);
        PlateText(plateInk, front: false, 0.55f);

        // Endrohr links (320cd: einflutig).
        var z = RearZ(0.52f, 0.25f);
        exhaust.Cylinder(new Vector3(0.52f, 0.235f, z - 0.02f), Vector3.UnitZ, 0.043f, 0.09f, 18, caps: false);
        exhaustInner.Disc(new Vector3(0.52f, 0.235f, z - 0.075f), -Vector3.UnitZ, 0.038f, 18);

        parts.Add(Lamp(brake, "Bremslicht", new Vector3(0.30f, 0.03f, 0.04f), LampKind.Brake, new Vector3(1.0f, 0.10f, 0.08f), 0));
        parts.Add(Lamp(tail, "Schlusslicht", new Vector3(0.30f, 0.03f, 0.04f), LampKind.Tail, new Vector3(0.85f, 0.05f, 0.05f), 0));
        parts.Add(Lamp(indLeft, "Blinker hinten links", new Vector3(0.40f, 0.26f, 0.12f), LampKind.IndicatorLeft, new Vector3(1.0f, 0.60f, 0.08f), 1));
        parts.Add(Lamp(indRight, "Blinker hinten rechts", new Vector3(0.40f, 0.26f, 0.12f), LampKind.IndicatorRight, new Vector3(1.0f, 0.60f, 0.08f), -1));
        parts.Add(Lamp(reverse, "Rückfahrlicht", new Vector3(0.5f, 0.5f, 0.52f), LampKind.Reverse, Vector3.One, 0));
        parts.Add(Part(black, "Diffusor", TrimColor, 0.1f, 0.15f));
        parts.Add(Part(plate, "Kennzeichen hinten", new Vector3(0.86f, 0.86f, 0.84f), 0.1f, 0.2f));
        parts.Add(Part(plateInk, "Kennzeichen-Schrift hinten", new Vector3(0.04f, 0.04f, 0.05f), 0.05f, 0.1f));
        parts.Add(Part(euBlue, "EU-Feld hinten", new Vector3(0.05f, 0.16f, 0.55f), 0.05f, 0.1f));
        parts.Add(Part(exhaust, "Endrohr", ChromeColor, 0.8f, 0.9f, 70));
        parts.Add(Part(exhaustInner, "Endrohr innen", new Vector3(0.01f, 0.01f, 0.01f), 0, 0));
    }

    private static void PlateText(MeshBuilder ink, bool front, float y)
    {
        // Angedeutete Schrift: sechs schmale Balken.
        float[] xs = [-0.17f, -0.115f, -0.05f, 0.03f, 0.09f, 0.15f];
        foreach (var x in xs)
        {
            if (front)
            {
                FrontBlob(ink, x, y, 0.017f, 0.034f, 0.009f, 8);
            }
            else
            {
                RearBlob(ink, -x, y, 0.017f, 0.034f, 0.009f, 8);
            }
        }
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

        foreach (var side in (ReadOnlySpan<float>)[1f, -1f])
        {
            // Türfugen (Coupé: lange Tür), Griff, Seitenblinker am Kotflügel.
            SidePanel(gaps, side, 0.924f, 0.930f, 0.27f, 0.955f, 0.0025f, 1, 10);
            SidePanel(gaps, side, -0.535f, -0.529f, 0.27f, 0.975f, 0.0025f, 1, 10);
            SidePanel(gaps, side, -0.535f, 0.930f, 0.268f, 0.274f, 0.0025f, 12, 1);
            SidePanel(handles, side, -0.43f, -0.30f, 0.858f, 0.878f, 0.007f, 4, 1);
            var rep = SidePanel(side > 0 ? repLeft : repRight, side, 1.03f, 1.10f, 0.805f, 0.83f, 0.004f, 3, 1);
            lamps.Add(new LampSpot(rep.Position + (rep.Normal * 0.02f), rep.Normal, side > 0 ? LampKind.IndicatorLeft : LampKind.IndicatorRight, 0.14f));

            // Außenspiegel.
            var x = SideX(1.0f, 0.62f);
            var tilt = Matrix4x4.CreateRotationY(side * 0.12f);
            mirrors.Box(new Vector3(side * (x + 0.10f), 1.035f, 0.57f), new Vector3(0.075f, 0.052f, 0.07f), tilt);
            mirrorBase.Box(new Vector3(side * (x + 0.03f), 1.0f, 0.62f), new Vector3(0.04f, 0.018f, 0.05f));
            mirrorGlass.Quad(
                new Vector3(side * (x + 0.035f), 0.99f, 0.497f),
                new Vector3(side * (x + 0.165f), 0.99f, 0.497f + (side * 0.016f)),
                new Vector3(side * (x + 0.165f), 1.08f, 0.497f + (side * 0.016f)),
                new Vector3(side * (x + 0.035f), 1.08f, 0.497f));
        }

        parts.Add(Part(gaps, "Fugen", new Vector3(0.015f, 0.015f, 0.018f), 0, 0));
        parts.Add(Part(handles, "Türgriffe", new Vector3(0.16f, 0.17f, 0.19f), 0.5f, 0.6f));
        parts.Add(Lamp(repLeft, "Seitenblinker links", new Vector3(0.45f, 0.32f, 0.12f), LampKind.IndicatorLeft, new Vector3(1.0f, 0.62f, 0.08f), 1));
        parts.Add(Lamp(repRight, "Seitenblinker rechts", new Vector3(0.45f, 0.32f, 0.12f), LampKind.IndicatorRight, new Vector3(1.0f, 0.62f, 0.08f), -1));
        parts.Add(Paint(mirrors, "Außenspiegel"));
        parts.Add(Part(mirrorBase, "Spiegelfuß", TrimColor, 0.1f, 0.2f));
        parts.Add(Part(mirrorGlass, "Spiegelglas", new Vector3(0.25f, 0.28f, 0.32f), 0.95f, 1.0f, 120));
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

    /// <summary>Fläche auf der Bugschürze (folgt der Außenhaut), Umriss als Superellipse.</summary>
    private static Anchor FrontBlob(MeshBuilder builder, float cx, float cy, float rx, float ry, float offset, float n) =>
        SurfaceBlob(builder, cx, cy, rx, ry, offset, n, front: true);

    private static Anchor RearBlob(MeshBuilder builder, float cx, float cy, float rx, float ry, float offset, float n) =>
        SurfaceBlob(builder, cx, cy, rx, ry, offset, n, front: false);

    private static Vector3 SurfacePoint(float x, float y, bool front, float offset)
    {
        // Nicht über die Seitenwand hinaus (sonst landet der Punkt auf dem Dach oder der Haube).
        var maxX = SideX(y, front ? 1.3f : -1.4f) - 0.004f;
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
