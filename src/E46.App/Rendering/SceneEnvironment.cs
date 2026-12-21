using System.Numerics;

namespace E46.App.Rendering;

/// <summary>Wie sich ein Umgebungsteil bewegt.</summary>
public enum EnvMotion
{
    None,

    /// <summary>Wandert mit der Fahrstrecke nach hinten (Periode in m).</summary>
    Scroll,

    /// <summary>Prüfstandsrolle dreht mit.</summary>
    Roller,

    /// <summary>Gebläse dreht.</summary>
    Fan,

    /// <summary>Nur von innen sichtbar (Wände der Werkstatt).</summary>
    OneSided,
}

public sealed record EnvPart(MeshPart Part, EnvMotion Motion, float Period, Vector3 Pivot, Vector3 Axis);

/// <summary>Umgebung je Szene: Boden, Straße mit Leitpfosten und Bäumen, Prüfstand mit Rollen.</summary>
public sealed class SceneEnvironment
{
    public const float RollerRadius = 0.24f;
    private const float RollerOffset = 0.26f;

    public List<EnvPart> Parts { get; } = [];

    public static SceneEnvironment Build(CarScene scene, Model3D car)
    {
        ArgumentNullException.ThrowIfNull(car);
        var env = new SceneEnvironment();
        switch (scene)
        {
            case CarScene.Road:
                env.BuildRoad();
                break;
            case CarScene.Dyno:
                env.BuildDyno(car);
                break;
            default:
                env.BuildShowroom();
                break;
        }

        return env;
    }

    private void Add(MeshPart part, EnvMotion motion = EnvMotion.None, float period = 0, Vector3 pivot = default, Vector3? axis = null) =>
        Parts.Add(new EnvPart(part, motion, period, pivot, axis ?? Vector3.UnitX));

    private static float[] Spaced(params (float To, float Step)[] segments)
    {
        var list = new List<float>();
        var current = segments[0].To;
        list.Add(current);
        for (var i = 1; i < segments.Length; i++)
        {
            var (to, step) = segments[i];
            while (current + (step * 0.5f) < to)
            {
                current = Math.Min(current + step, to);
                list.Add(current);
            }

            if (MathF.Abs(list[^1] - to) > 1e-4f)
            {
                list.Add(to);
                current = to;
            }
        }

        return [.. list];
    }

    /// <summary>Bodengitter; Zellen, für die <paramref name="skip"/> zutrifft, bleiben offen (Grube).</summary>
    private static MeshPart Ground(string name, float[] xs, float[] zs, Func<float, float, Vector3> albedo, Func<float, float, bool>? skip = null, float y = 0)
    {
        var builder = new MeshBuilder();
        var colors = new List<Vector3>();
        var index = new int[zs.Length, xs.Length];
        for (var j = 0; j < zs.Length; j++)
        {
            for (var i = 0; i < xs.Length; i++)
            {
                index[j, i] = builder.Add(new Vector3(xs[i], y, zs[j]));
                colors.Add(albedo(xs[i], zs[j]));
            }
        }

        for (var j = 0; j < zs.Length - 1; j++)
        {
            for (var i = 0; i < xs.Length - 1; i++)
            {
                if (skip is not null && skip((xs[i] + xs[i + 1]) / 2, (zs[j] + zs[j + 1]) / 2))
                {
                    continue;
                }

                builder.Triangle(index[j, i], index[j + 1, i], index[j + 1, i + 1]);
                builder.Triangle(index[j, i], index[j + 1, i + 1], index[j, i + 1]);
            }
        }

        var part = builder.Build(name, Vector3.One);
        part.Colors = [.. colors];
        part.GroundLit = true;
        return part;
    }

    // ---------------- Studio ----------------

    private void BuildShowroom()
    {
        var xs = Spaced((-16, 0), (-6, 2f), (-3, 0.75f), (3, 0.3f), (6, 0.75f), (16, 2f));
        var zs = Spaced((-16, 0), (-6, 2f), (-3, 0.6f), (3.5f, 0.3f), (8, 0.5f), (16, 2f));
        Add(Ground("Studioboden", xs, zs, (_, _) => new Vector3(0.20f, 0.21f, 0.245f)));

        var ring = new MeshBuilder();
        ring.Ring(new Vector3(0, 0.002f, 0), Vector3.UnitY, 3.05f, 3.11f, 96);
        var ringPart = ring.Build("Drehteller", new Vector3(0.36f, 0.38f, 0.44f));
        ringPart.GroundLit = true;
        Add(ringPart);
    }

    // ---------------- Straße ----------------

    private const float RoadRight = -2.0f;
    private const float RoadLeft = 5.5f;

    private void BuildRoad()
    {
        var xs = Spaced((-70, 0), (-14, 14f), (-6, 4f), (-2.05f, 1.3f), (RoadRight, 0.05f), (RoadLeft, 0.5f), (RoadLeft + 0.05f, 0.05f), (9, 1.5f), (20, 5f), (70, 25f));
        var zs = Spaced((-120, 0), (-40, 20f), (-12, 4f), (30, 0.5f), (60, 2f), (120, 6f), (300, 30f));
        Add(Ground("Straße", xs, zs, (x, z) =>
        {
            if (x >= RoadRight && x <= RoadLeft)
            {
                return new Vector3(0.16f, 0.16f, 0.17f);
            }

            var n = Hash(MathF.Floor(x / 3), MathF.Floor(z / 7));
            return new Vector3(0.09f, 0.12f, 0.06f) * (0.85f + (0.3f * n));
        }));

        // Randlinien (durchgezogen) und Leitlinie (6 m Strich, 12 m Lücke) – Leitlinie wandert mit.
        var edges = new MeshBuilder();
        foreach (var x in (ReadOnlySpan<float>)[RoadRight + 0.15f, RoadLeft - 0.3f])
        {
            for (var j = 0; j < zs.Length - 1; j++)
            {
                edges.Quad(new Vector3(x, 0.004f, zs[j]), new Vector3(x, 0.004f, zs[j + 1]), new Vector3(x + 0.15f, 0.004f, zs[j + 1]), new Vector3(x + 0.15f, 0.004f, zs[j]));
            }
        }

        var edgePart = edges.Build("Randlinien", new Vector3(0.80f, 0.80f, 0.76f));
        edgePart.GroundLit = true;
        Add(edgePart);

        var dashes = new MeshBuilder();
        for (var z = -60f; z < 240f; z += 18f)
        {
            for (var k = 0; k < 3; k++)
            {
                var z0 = z + (k * 2);
                dashes.Quad(new Vector3(1.69f, 0.005f, z0), new Vector3(1.69f, 0.005f, z0 + 2), new Vector3(1.81f, 0.005f, z0 + 2), new Vector3(1.81f, 0.005f, z0));
            }
        }

        var dashPart = dashes.Build("Leitlinie", new Vector3(0.86f, 0.86f, 0.82f));
        dashPart.GroundLit = true;
        Add(dashPart, EnvMotion.Scroll, 18);

        // Leitpfosten alle 50 m (weiß, schwarzes Band, Rückstrahler).
        var posts = new MeshBuilder();
        var bands = new MeshBuilder();
        var reflectors = new MeshBuilder();
        for (var z = -60f; z < 250f; z += 50f)
        {
            foreach (var x in (ReadOnlySpan<float>)[RoadRight - 0.6f, RoadLeft + 0.6f])
            {
                posts.Box(new Vector3(x, 0.5f, z), new Vector3(0.06f, 0.5f, 0.05f));
                bands.Box(new Vector3(x, 0.86f, z), new Vector3(0.062f, 0.09f, 0.052f));
                var face = x < 0 ? 1 : -1;
                reflectors.Box(new Vector3(x, 0.86f, z + (face * 0.053f)), new Vector3(0.03f, 0.04f, 0.002f));
            }
        }

        var postPart = posts.Build("Leitpfosten", new Vector3(0.85f, 0.85f, 0.83f));
        Add(postPart, EnvMotion.Scroll, 50);
        Add(bands.Build("Leitpfosten-Band", new Vector3(0.03f, 0.03f, 0.03f)), EnvMotion.Scroll, 50);
        var reflectorPart = reflectors.Build("Rückstrahler", new Vector3(1.0f, 0.55f, 0.1f));
        reflectorPart.Unlit = true;
        Add(reflectorPart, EnvMotion.Scroll, 50);

        // Bäume (wiederholen sich alle 120 m).
        var trunks = new MeshBuilder();
        var crowns = new MeshBuilder();
        for (var period = -1; period <= 2; period++)
        {
            for (var t = 0; t < 7; t++)
            {
                var side = t % 2 == 0 ? -1 : 1;
                var z = (period * 120f) + (t * 17f) + (Hash(t, 3) * 9f);
                var x = side < 0 ? RoadRight - 6 - (Hash(t, 7) * 14) : RoadLeft + 6 + (Hash(t, 11) * 14);
                var height = 5 + (Hash(t, 5) * 4);
                trunks.Cylinder(new Vector3(x, height * 0.2f, z), Vector3.UnitY, 0.18f, height * 0.2f, 8, caps: false);
                crowns.Lathe(new Vector3(x, height * 0.3f, z), Vector3.UnitY, [new(0.05f, 0), new(1.9f, 0.4f), new(1.6f, height * 0.4f), new(0.9f, height * 0.62f), new(0.05f, height * 0.75f)], 10);
            }
        }

        Add(trunks.Build("Stämme", new Vector3(0.20f, 0.14f, 0.09f)), EnvMotion.Scroll, 120);
        var crownPart = crowns.Build("Baumkronen", new Vector3(0.08f, 0.15f, 0.07f));
        crownPart.Specular = 0.03f;
        Add(crownPart, EnvMotion.Scroll, 120);

        // Hügel am Horizont (stehen still, sehr weit weg).
        var hills = new MeshBuilder();
        const int Segments = 72;
        for (var i = 0; i < Segments; i++)
        {
            var a0 = i * MathF.Tau / Segments;
            var a1 = (i + 1) * MathF.Tau / Segments;
            var h0 = 12 + (MathF.Sin(a0 * 3) * 9) + (MathF.Sin(a0 * 7 + 1) * 5);
            var h1 = 12 + (MathF.Sin(a1 * 3) * 9) + (MathF.Sin(a1 * 7 + 1) * 5);
            const float R = 420;
            hills.Quad(
                new Vector3(MathF.Sin(a0) * R, -2, MathF.Cos(a0) * R),
                new Vector3(MathF.Sin(a1) * R, -2, MathF.Cos(a1) * R),
                new Vector3(MathF.Sin(a1) * R, h1, MathF.Cos(a1) * R),
                new Vector3(MathF.Sin(a0) * R, h0, MathF.Cos(a0) * R));
        }

        var hillPart = hills.Build("Hügel", new Vector3(0.20f, 0.15f, 0.20f));
        hillPart.Unlit = true;
        Add(hillPart);
    }

    // ---------------- Prüfstand ----------------

    private void BuildDyno(Model3D car)
    {
        var rear = car.WheelCenters.Length >= 4 ? (car.WheelCenters[2].Z + car.WheelCenters[3].Z) / 2 : E46CoupeModel.RearAxleZ;
        var wheelRadius = car.WheelRadius;
        const float PitHalfX = 1.3f;
        const float PitHalfZ = 0.62f;
        const float PitDepth = 0.7f;
        var pitZ0 = rear - PitHalfZ;
        var pitZ1 = rear + PitHalfZ;

        var xs = Spaced((-12, 0), (-4, 2f), (-PitHalfX, 0.45f), (PitHalfX, 0.65f), (4, 0.45f), (12, 2f));
        var zs = Spaced((-12, 0), (-5, 1.5f), (pitZ0, 0.4f), (pitZ1, 0.31f), (6, 0.4f), (12, 1.5f));
        Add(Ground("Werkstattboden", xs, zs, (x, z) =>
        {
            var n = Hash(MathF.Floor(x / 1.5f), MathF.Floor(z / 1.5f));
            return new Vector3(0.25f, 0.25f, 0.26f) * (0.94f + (0.1f * n));
        }, (x, z) => MathF.Abs(x) < PitHalfX && z > pitZ0 && z < pitZ1));

        // Gelb-schwarze Sicherheitsmarkierung um die Grube.
        var yellow = new MeshBuilder();
        var black = new MeshBuilder();
        var stripe = 0;
        void Stripe(Vector3 a, Vector3 b, Vector3 normal)
        {
            var length = Vector3.Distance(a, b);
            var dir = (b - a) / length;
            for (var s = 0f; s < length; s += 0.2f, stripe++)
            {
                var p0 = a + (dir * s);
                var p1 = a + (dir * Math.Min(s + 0.2f, length));
                var target = stripe % 2 == 0 ? yellow : black;
                target.Quad(p0, p1, p1 + (normal * 0.12f), p0 + (normal * 0.12f));
            }
        }

        const float Y = 0.003f;
        Stripe(new Vector3(-PitHalfX - 0.12f, Y, pitZ1), new Vector3(PitHalfX + 0.12f, Y, pitZ1), Vector3.UnitZ);
        Stripe(new Vector3(-PitHalfX - 0.12f, Y, pitZ0 - 0.12f), new Vector3(PitHalfX + 0.12f, Y, pitZ0 - 0.12f), Vector3.UnitZ);
        Stripe(new Vector3(PitHalfX, Y, pitZ0), new Vector3(PitHalfX, Y, pitZ1), Vector3.UnitX);
        Stripe(new Vector3(-PitHalfX - 0.12f, Y, pitZ0), new Vector3(-PitHalfX - 0.12f, Y, pitZ1), Vector3.UnitX);
        var yellowPart = yellow.Build("Markierung gelb", new Vector3(0.85f, 0.68f, 0.08f));
        yellowPart.GroundLit = true;
        Add(yellowPart);
        var blackPart = black.Build("Markierung schwarz", new Vector3(0.05f, 0.05f, 0.05f));
        blackPart.GroundLit = true;
        Add(blackPart);

        // Grube: Wände und Boden (nur von innen sichtbar).
        var pit = new MeshBuilder();
        var yb = -PitDepth;
        pit.Quad(new Vector3(-PitHalfX, yb, pitZ0), new Vector3(PitHalfX, yb, pitZ0), new Vector3(PitHalfX, yb, pitZ1), new Vector3(-PitHalfX, yb, pitZ1));
        pit.Quad(new Vector3(-PitHalfX, yb, pitZ0), new Vector3(-PitHalfX, 0, pitZ0), new Vector3(PitHalfX, 0, pitZ0), new Vector3(PitHalfX, yb, pitZ0));
        pit.Quad(new Vector3(PitHalfX, yb, pitZ1), new Vector3(PitHalfX, 0, pitZ1), new Vector3(-PitHalfX, 0, pitZ1), new Vector3(-PitHalfX, yb, pitZ1));
        pit.Quad(new Vector3(-PitHalfX, yb, pitZ1), new Vector3(-PitHalfX, 0, pitZ1), new Vector3(-PitHalfX, 0, pitZ0), new Vector3(-PitHalfX, yb, pitZ0));
        pit.Quad(new Vector3(PitHalfX, yb, pitZ0), new Vector3(PitHalfX, 0, pitZ0), new Vector3(PitHalfX, 0, pitZ1), new Vector3(PitHalfX, yb, pitZ1));
        Add(pit.Build("Grube", new Vector3(0.07f, 0.07f, 0.08f)));

        // Doppelrolle: zwei Rollen unter der Hinterachse, gerändelt (Streifen zeigen die Drehung).
        var centerY = wheelRadius - MathF.Sqrt(MathF.Pow(wheelRadius + RollerRadius, 2) - (RollerOffset * RollerOffset));
        foreach (var dz in (ReadOnlySpan<float>)[-RollerOffset, RollerOffset])
        {
            var center = new Vector3(0, centerY, rear + dz);
            var light = new MeshBuilder();
            var dark = new MeshBuilder();
            const int Segments = 32;
            for (var i = 0; i < Segments; i++)
            {
                var a0 = i * MathF.Tau / Segments;
                var a1 = (i + 1) * MathF.Tau / Segments;
                var p0 = center + new Vector3(0, MathF.Cos(a0), MathF.Sin(a0)) * RollerRadius;
                var p1 = center + new Vector3(0, MathF.Cos(a1), MathF.Sin(a1)) * RollerRadius;
                var target = i % 4 == 0 ? dark : light;
                target.Quad(p0 + new Vector3(-1.2f, 0, 0), p0 + new Vector3(1.2f, 0, 0), p1 + new Vector3(1.2f, 0, 0), p1 + new Vector3(-1.2f, 0, 0));
            }

            var lightPart = light.Build("Rolle", new Vector3(0.58f, 0.60f, 0.62f));
            lightPart.Gloss = 0.45f;
            lightPart.Specular = 0.6f;
            Add(lightPart, EnvMotion.Roller, 0, center, Vector3.UnitX);
            Add(dark.Build("Rolle Riefen", new Vector3(0.22f, 0.23f, 0.25f)), EnvMotion.Roller, 0, center, Vector3.UnitX);

            var caps = new MeshBuilder();
            caps.Disc(center + new Vector3(1.2f, 0, 0), Vector3.UnitX, RollerRadius, 24);
            caps.Disc(center - new Vector3(1.2f, 0, 0), -Vector3.UnitX, RollerRadius, 24);
            Add(caps.Build("Rollenende", new Vector3(0.18f, 0.18f, 0.2f)));
        }

        // Lagerböcke links/rechts.
        var bearings = new MeshBuilder();
        bearings.Box(new Vector3(1.26f, -0.35f, rear), new Vector3(0.04f, 0.34f, 0.5f));
        bearings.Box(new Vector3(-1.26f, -0.35f, rear), new Vector3(0.04f, 0.34f, 0.5f));
        Add(bearings.Build("Lagerbock", new Vector3(0.10f, 0.22f, 0.42f)));

        // Kühlgebläse vor dem Fahrzeug.
        var fanZ = E46CoupeModel.HalfLength + 1.35f;
        var fanCenter = new Vector3(0, 0.62f, fanZ);
        var housing = new MeshBuilder();
        housing.Box(new Vector3(0, 0.62f, fanZ + 0.12f), new Vector3(0.58f, 0.58f, 0.10f));
        housing.Box(new Vector3(0, 0.02f, fanZ + 0.12f), new Vector3(0.45f, 0.02f, 0.3f));
        housing.Ring(fanCenter + new Vector3(0, 0, -0.02f), -Vector3.UnitZ, 0.47f, 0.53f, 40);
        Add(housing.Build("Gebläse", new Vector3(0.12f, 0.13f, 0.15f)));
        var blades = new MeshBuilder();
        for (var b = 0; b < 6; b++)
        {
            var rot = Matrix4x4.CreateRotationZ(b * MathF.Tau / 6) * Matrix4x4.CreateRotationY(0.0f);
            var dir = Vector3.TransformNormal(Vector3.UnitY, rot);
            blades.Box(fanCenter + (dir * 0.24f) + new Vector3(0, 0, 0.0f), new Vector3(0.07f, 0.2f, 0.01f), Matrix4x4.CreateRotationY(0.35f) * rot);
        }

        blades.Disc(fanCenter + new Vector3(0, 0, -0.03f), -Vector3.UnitZ, 0.08f, 16);
        Add(blades.Build("Lüfterrad", new Vector3(0.30f, 0.31f, 0.34f)), EnvMotion.Fan, 0, fanCenter, Vector3.UnitZ);

        // Halle: Wände, Decke mit Lichtbändern (nur von innen sichtbar).
        var walls = new MeshBuilder();
        const float Hx = 9;
        const float Hz = 11;
        const float H = 5.2f;
        walls.Quad(new Vector3(-Hx, 0, -Hz), new Vector3(-Hx, H, -Hz), new Vector3(Hx, H, -Hz), new Vector3(Hx, 0, -Hz));
        walls.Quad(new Vector3(Hx, 0, Hz), new Vector3(Hx, H, Hz), new Vector3(-Hx, H, Hz), new Vector3(-Hx, 0, Hz));
        walls.Quad(new Vector3(Hx, 0, -Hz), new Vector3(Hx, H, -Hz), new Vector3(Hx, H, Hz), new Vector3(Hx, 0, Hz));
        walls.Quad(new Vector3(-Hx, 0, Hz), new Vector3(-Hx, H, Hz), new Vector3(-Hx, H, -Hz), new Vector3(-Hx, 0, -Hz));
        walls.Quad(new Vector3(-Hx, H, -Hz), new Vector3(-Hx, H, Hz), new Vector3(Hx, H, Hz), new Vector3(Hx, H, -Hz));
        Add(walls.Build("Halle", new Vector3(0.15f, 0.16f, 0.18f)), EnvMotion.OneSided);
        var stripes = new MeshBuilder();
        foreach (var x in (ReadOnlySpan<float>)[-3f, 0f, 3f])
        {
            stripes.Quad(new Vector3(x - 0.15f, H - 0.01f, -8), new Vector3(x - 0.15f, H - 0.01f, 8), new Vector3(x + 0.15f, H - 0.01f, 8), new Vector3(x + 0.15f, H - 0.01f, -8));
        }

        var lightStrips = stripes.Build("Hallenlicht", new Vector3(0.95f, 0.97f, 1.0f));
        lightStrips.Unlit = true;
        Add(lightStrips);

        // Wandsockel (dunkler Streifen) für Tiefe.
        var plinth = new MeshBuilder();
        plinth.Quad(new Vector3(-Hx, 0, -Hz + 0.01f), new Vector3(-Hx, 1.1f, -Hz + 0.01f), new Vector3(Hx, 1.1f, -Hz + 0.01f), new Vector3(Hx, 0, -Hz + 0.01f));
        plinth.Quad(new Vector3(Hx - 0.01f, 0, -Hz), new Vector3(Hx - 0.01f, 1.1f, -Hz), new Vector3(Hx - 0.01f, 1.1f, Hz), new Vector3(Hx - 0.01f, 0, Hz));
        plinth.Quad(new Vector3(-Hx + 0.01f, 0, Hz), new Vector3(-Hx + 0.01f, 1.1f, Hz), new Vector3(-Hx + 0.01f, 1.1f, -Hz), new Vector3(-Hx + 0.01f, 0, -Hz));
        Add(plinth.Build("Sockel", new Vector3(0.09f, 0.18f, 0.32f)), EnvMotion.OneSided);
    }

    private static float Hash(float a, float b)
    {
        var h = MathF.Sin((a * 127.1f) + (b * 311.7f)) * 43758.5453f;
        return h - MathF.Floor(h);
    }
}
