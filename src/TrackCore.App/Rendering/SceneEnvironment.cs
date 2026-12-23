using System.Numerics;

namespace TrackCore.App.Rendering;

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

    /// <summary>Hat einen glänzenden Boden, in dem sich das Fahrzeug spiegelt.</summary>
    public bool Reflective => Parts.Exists(p => p.Part.Reflectivity > 0);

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
        var studio = Ground("Studioboden", xs, zs, (_, _) => new Vector3(0.20f, 0.21f, 0.245f));
        studio.Reflectivity = 0.22f;
        Add(studio);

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
        // Querschnitt: Wiese | Bankett | Fahrbahn (zwei Spuren) | Bankett | Schutzplanke | Wiese.
        // Wiese und Bankett ändern sich nur quer zur Fahrtrichtung, daher wirkt die Fahrt bei jeder
        // Geschwindigkeit gleichmäßig (nichts „steht“, während Linien und Pfosten vorbeiziehen).
        const float Shoulder = 0.75f;
        var xs = Spaced((-70, 0), (-14, 14f), (-6, 4f), (RoadRight - Shoulder - 0.05f, 1.3f), (RoadRight - Shoulder, 0.05f), (RoadRight - 0.05f, 0.35f), (RoadRight, 0.05f), (RoadLeft, 0.5f), (RoadLeft + 0.05f, 0.05f), (RoadLeft + Shoulder, 0.35f), (RoadLeft + Shoulder + 0.05f, 0.05f), (9, 1.5f), (20, 5f), (70, 25f));
        var zs = Spaced((-120, 0), (-40, 20f), (-12, 4f), (30, 0.5f), (60, 2f), (120, 6f), (300, 30f));
        Add(Ground("Straße", xs, zs, (x, _) =>
        {
            if (x >= RoadRight && x <= RoadLeft)
            {
                // Fahrspuren der Reifen etwas dunkler und glatter.
                var lane = MathF.Abs(MathF.Abs(x - (RoadRight + 1.85f)) - 0.75f);
                return new Vector3(0.16f, 0.16f, 0.17f) * (0.93f + (0.07f * SmoothStep(0, 0.4f, lane)));
            }

            if (x >= RoadRight - Shoulder && x <= RoadLeft + Shoulder)
            {
                return new Vector3(0.22f, 0.20f, 0.17f);
            }

            var n = Hash(MathF.Floor(x / 2.5f), 0);
            return new Vector3(0.09f, 0.12f, 0.06f) * (0.88f + (0.24f * n));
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

        // Leitpfosten rechts alle 50 m (weiß, schwarzes Band, Rückstrahler).
        var posts = new MeshBuilder();
        var bands = new MeshBuilder();
        var reflectors = new MeshBuilder();
        for (var z = -60f; z < 250f; z += 50f)
        {
            var x = RoadRight - 0.6f;
            posts.Box(new Vector3(x, 0.5f, z), new Vector3(0.06f, 0.5f, 0.05f));
            bands.Box(new Vector3(x, 0.86f, z), new Vector3(0.062f, 0.09f, 0.052f));
            reflectors.Box(new Vector3(x, 0.86f, z + 0.053f), new Vector3(0.03f, 0.04f, 0.002f));
        }

        // Schutzplanke links: durchgehendes Profil, Pfosten alle 4 m (wandern mit), Rückstrahler alle 48 m.
        var rail = new MeshBuilder();
        var railPosts = new MeshBuilder();
        var railX = RoadLeft + Shoulder - 0.1f;
        for (var j = 0; j < zs.Length - 1; j++)
        {
            var (z0, z1) = (zs[j], zs[j + 1]);
            rail.Quad(new Vector3(railX, 0.48f, z1), new Vector3(railX, 0.48f, z0), new Vector3(railX - 0.04f, 0.58f, z0), new Vector3(railX - 0.04f, 0.58f, z1));
            rail.Quad(new Vector3(railX - 0.04f, 0.58f, z1), new Vector3(railX - 0.04f, 0.58f, z0), new Vector3(railX, 0.66f, z0), new Vector3(railX, 0.66f, z1));
            rail.Quad(new Vector3(railX, 0.66f, z1), new Vector3(railX, 0.66f, z0), new Vector3(railX - 0.04f, 0.74f, z0), new Vector3(railX - 0.04f, 0.74f, z1));
            rail.Quad(new Vector3(railX - 0.04f, 0.74f, z1), new Vector3(railX - 0.04f, 0.74f, z0), new Vector3(railX + 0.03f, 0.76f, z0), new Vector3(railX + 0.03f, 0.76f, z1));
        }

        for (var z = -40f; z < 220f; z += 4f)
        {
            railPosts.Box(new Vector3(railX + 0.12f, 0.36f, z), new Vector3(0.05f, 0.36f, 0.025f));
            railPosts.Box(new Vector3(railX + 0.06f, 0.62f, z), new Vector3(0.06f, 0.1f, 0.02f));
        }

        var railReflectors = new MeshBuilder();
        for (var z = -48f; z < 240f; z += 48f)
        {
            railReflectors.Box(new Vector3(railX - 0.045f, 0.66f, z + 2), new Vector3(0.004f, 0.035f, 0.045f));
        }

        var postPart = posts.Build("Leitpfosten", new Vector3(0.85f, 0.85f, 0.83f));
        Add(postPart, EnvMotion.Scroll, 50);
        Add(bands.Build("Leitpfosten-Band", new Vector3(0.03f, 0.03f, 0.03f)), EnvMotion.Scroll, 50);
        var railPart = rail.Build("Schutzplanke", new Vector3(0.56f, 0.58f, 0.60f));
        railPart.Gloss = 0.35f;
        railPart.Specular = 0.6f;
        Add(railPart);
        Add(railPosts.Build("Plankenpfosten", new Vector3(0.38f, 0.40f, 0.42f)), EnvMotion.Scroll, 4);
        var reflectorPart = reflectors.Build("Rückstrahler", new Vector3(1.0f, 0.55f, 0.1f));
        reflectorPart.Unlit = true;
        Add(reflectorPart, EnvMotion.Scroll, 50);
        var railReflectorPart = railReflectors.Build("Planken-Rückstrahler", new Vector3(1.0f, 0.55f, 0.1f));
        railReflectorPart.Unlit = true;
        Add(railReflectorPart, EnvMotion.Scroll, 48);

        // Bäume (wiederholen sich alle 120 m): Nadel- und Laubbäume, drei Grüntöne.
        var trunks = new MeshBuilder();
        MeshBuilder[] crowns = [new(), new(), new()];
        for (var period = -1; period <= 2; period++)
        {
            for (var t = 0; t < 16; t++)
            {
                var side = t % 2 == 0 ? -1 : 1;
                var z = (period * 120f) + (t * 7.5f) + (Hash(t, 3) * 5f);
                var x = side < 0 ? RoadRight - 4.5f - (Hash(t, 7) * 16) : RoadLeft + 5 + (Hash(t, 11) * 16);
                var height = 5 + (Hash(t, 5) * 5);
                var crown = crowns[t % 3];
                if (t % 3 == 1)
                {
                    // Laubbaum: runde Krone auf höherem Stamm.
                    trunks.Cylinder(new Vector3(x, height * 0.25f, z), Vector3.UnitY, 0.16f, height * 0.25f, 8, caps: false);
                    var r = height * 0.32f;
                    crown.Lathe(new Vector3(x, height * 0.38f, z), Vector3.UnitY, [new(0.05f, 0), new(r * 0.7f, r * 0.15f), new(r, r * 0.7f), new(r * 0.92f, r * 1.3f), new(r * 0.55f, r * 1.75f), new(0.05f, r * 1.9f)], 10);
                }
                else
                {
                    trunks.Cylinder(new Vector3(x, height * 0.2f, z), Vector3.UnitY, 0.18f, height * 0.2f, 8, caps: false);
                    crown.Lathe(new Vector3(x, height * 0.3f, z), Vector3.UnitY, [new(0.05f, 0), new(1.9f, 0.4f), new(1.6f, height * 0.4f), new(0.9f, height * 0.62f), new(0.05f, height * 0.75f)], 10);
                }
            }
        }

        Add(trunks.Build("Stämme", new Vector3(0.20f, 0.14f, 0.09f)), EnvMotion.Scroll, 120);
        Vector3[] greens = [new(0.08f, 0.15f, 0.07f), new(0.13f, 0.19f, 0.07f), new(0.06f, 0.12f, 0.08f)];
        for (var k = 0; k < crowns.Length; k++)
        {
            var crownPart = crowns[k].Build("Baumkronen", greens[k]);
            crownPart.Specular = 0.03f;
            Add(crownPart, EnvMotion.Scroll, 120);
        }

        // Waldrand in mittlerer Entfernung (Silhouette, zieht ebenfalls vorbei).
        var forest = new MeshBuilder();
        foreach (var (x, face) in (ReadOnlySpan<(float, float)>)[(-62f, 1f), (68f, -1f)])
        {
            // Höhe glatt zwischen Stützstellen alle 8 m (periodisch über 120 m).
            float H(float zz)
            {
                var u = (((zz % 120) + 120) % 120) / 8;
                var i = MathF.Floor(u);
                var f = SmoothStep(0, 1, u - i);
                var h0 = Hash(i % 15, x);
                var h1 = Hash((i + 1) % 15, x);
                return 7 + ((h0 + ((h1 - h0) * f)) * 5);
            }

            for (var z = -120f; z < 360f; z += 4f)
            {
                var a = new Vector3(x, -1, z);
                var b = new Vector3(x, -1, z + 4);
                var c = new Vector3(x, H(z + 4), z + 4);
                var d = new Vector3(x, H(z), z);
                if (face > 0)
                {
                    forest.Quad(a, d, c, b);
                }
                else
                {
                    forest.Quad(a, b, c, d);
                }
            }
        }

        var forestPart = forest.Build("Waldrand", new Vector3(0.09f, 0.11f, 0.10f));
        forestPart.Unlit = true;
        Add(forestPart, EnvMotion.Scroll, 120);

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
        var front = car.WheelCenters.Length >= 2 ? (car.WheelCenters[0].Z + car.WheelCenters[1].Z) / 2 : E46CoupeModel.FrontAxleZ;
        var wheelRadius = car.WheelRadius;
        const float PitHalfX = 1.3f;
        const float PitHalfZ = 0.62f;
        const float PitDepth = 0.7f;
        var pitZ0 = rear - PitHalfZ;
        var pitZ1 = rear + PitHalfZ;

        // Hallenboden: Epoxid-Beschichtung, glänzend (das Fahrzeug spiegelt sich), leichte Fleckigkeit.
        var xs = Spaced((-12, 0), (-4, 2f), (-PitHalfX, 0.45f), (PitHalfX, 0.65f), (4, 0.45f), (12, 2f));
        var zs = Spaced((-12, 0), (-5, 1.5f), (pitZ0, 0.4f), (pitZ1, 0.31f), (6, 0.4f), (12, 1.5f));
        var floor = Ground("Werkstattboden", xs, zs, (x, z) =>
        {
            var n = Hash(MathF.Floor(x / 1.5f), MathF.Floor(z / 1.5f));
            return new Vector3(0.27f, 0.285f, 0.31f) * (0.95f + (0.08f * n));
        }, (x, z) => MathF.Abs(x) < PitHalfX && z > pitZ0 && z < pitZ1);
        floor.Reflectivity = 0.32f;
        Add(floor);

        // Gelb-schwarze Sicherheitsmarkierung um die Grube, Fahrspurlinien.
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
        foreach (var x in (ReadOnlySpan<float>)[-2.45f, 2.35f])
        {
            yellow.Quad(new Vector3(x, Y, -7), new Vector3(x, Y, 7), new Vector3(x + 0.1f, Y, 7), new Vector3(x + 0.1f, Y, -7));
        }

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

        // Doppel-Scheitelrollen: je Rad zwei Rollen, das Rad liegt im Scheitel dazwischen. Gerändelt
        // (Streifen zeigen die Drehung), Mitte geteilt (linke/rechte Rolle), Lagerschilde an den Enden.
        var centerY = wheelRadius - MathF.Sqrt(MathF.Pow(wheelRadius + RollerRadius, 2) - (RollerOffset * RollerOffset));
        var openHalf = MathF.Sqrt(MathF.Max((RollerRadius * RollerRadius) - (centerY * centerY), 0.0001f)) + 0.02f;
        foreach (var dz in (ReadOnlySpan<float>)[-RollerOffset, RollerOffset])
        {
            var center = new Vector3(0, centerY, rear + dz);
            var light = new MeshBuilder();
            var dark = new MeshBuilder();
            const int Segments = 40;
            foreach (var (x0, x1) in (ReadOnlySpan<(float, float)>)[(-1.2f, -0.06f), (0.06f, 1.2f)])
            {
                for (var i = 0; i < Segments; i++)
                {
                    var a0 = i * MathF.Tau / Segments;
                    var a1 = (i + 1) * MathF.Tau / Segments;
                    var p0 = center + (new Vector3(0, MathF.Cos(a0), MathF.Sin(a0)) * RollerRadius);
                    var p1 = center + (new Vector3(0, MathF.Cos(a1), MathF.Sin(a1)) * RollerRadius);
                    var target = i % 4 == 0 ? dark : light;
                    target.Quad(p0 + new Vector3(x0, 0, 0), p0 + new Vector3(x1, 0, 0), p1 + new Vector3(x1, 0, 0), p1 + new Vector3(x0, 0, 0));
                }

                dark.Disc(center + new Vector3(x1, 0, 0), Vector3.UnitX, RollerRadius, 24);
                dark.Disc(center + new Vector3(x0, 0, 0), -Vector3.UnitX, RollerRadius, 24);
            }

            var lightPart = light.Build("Rolle", new Vector3(0.62f, 0.64f, 0.66f));
            lightPart.Gloss = 0.5f;
            lightPart.Specular = 0.7f;
            Add(lightPart, EnvMotion.Roller, 0, center, Vector3.UnitX);
            Add(dark.Build("Rolle Riefen", new Vector3(0.22f, 0.23f, 0.25f)), EnvMotion.Roller, 0, center, Vector3.UnitX);
        }

        // Abdeckbleche (Riffelblech) bündig im Boden, offen nur über den Rollen.
        var plates = new MeshBuilder();
        var plateEdges = new MeshBuilder();
        float[] cuts = [pitZ0, rear - RollerOffset - openHalf, rear - RollerOffset + openHalf, rear + RollerOffset - openHalf, rear + RollerOffset + openHalf, pitZ1];
        for (var k = 0; k + 1 < cuts.Length; k += 2)
        {
            var (z0, z1) = (cuts[k], cuts[k + 1]);
            if (z1 - z0 < 0.01f)
            {
                continue;
            }

            plates.Quad(new Vector3(-PitHalfX, 0.004f, z0), new Vector3(-PitHalfX, 0.004f, z1), new Vector3(PitHalfX, 0.004f, z1), new Vector3(PitHalfX, 0.004f, z0));
            for (var x = -PitHalfX + 0.1f; x < PitHalfX; x += 0.2f)
            {
                for (var z = z0 + 0.06f; z < z1 - 0.03f; z += 0.12f)
                {
                    plateEdges.Quad(new Vector3(x, 0.006f, z), new Vector3(x, 0.006f, z + 0.035f), new Vector3(x + 0.07f, 0.006f, z + 0.035f), new Vector3(x + 0.07f, 0.006f, z));
                }
            }
        }

        // Seitenteile über den Rollenenden (darunter Lager und Wirbelstrombremse).
        foreach (var x in (ReadOnlySpan<float>)[-1.2f, 1.2f])
        {
            plates.Quad(new Vector3(x - 0.1f, 0.004f, cuts[1]), new Vector3(x - 0.1f, 0.004f, cuts[4]), new Vector3(x + 0.1f, 0.004f, cuts[4]), new Vector3(x + 0.1f, 0.004f, cuts[1]));
        }

        var platePart = plates.Build("Abdeckblech", new Vector3(0.46f, 0.47f, 0.50f));
        platePart.GroundLit = true;
        Add(platePart);
        var ribPart = plateEdges.Build("Riffelung", new Vector3(0.58f, 0.59f, 0.62f));
        ribPart.GroundLit = true;
        Add(ribPart);

        // Spanngurte von den Abschleppösen zu Bodenankern, Ratschen, Radkeile vorn.
        var straps = new MeshBuilder();
        var ratchets = new MeshBuilder();
        var anchors = new MeshBuilder();
        void Strap(Vector3 from, Vector3 to)
        {
            var dir = Vector3.Normalize(to - from);
            var side = Vector3.Normalize(Vector3.Cross(dir, Vector3.UnitY)) * 0.022f;
            var lift = Vector3.Normalize(Vector3.Cross(side, dir)) * 0.002f;
            straps.Quad(from - side, to - side, to + side, from + side);
            straps.Quad(from + side - lift, to + side - lift, to - side - lift, from - side - lift);
            var r = from + ((to - from) * 0.45f);
            ratchets.Box(r, new Vector3(0.04f, 0.035f, 0.06f), Matrix4x4.CreateWorld(Vector3.Zero, -dir, Vector3.UnitY));
            anchors.Cylinder(to + new Vector3(0, 0.006f, 0), Vector3.UnitY, 0.07f, 0.006f, 16);
            anchors.Box(to + new Vector3(0, 0.03f, 0), new Vector3(0.015f, 0.03f, 0.03f));
        }

        var frontEnd = E46CoupeModel.HalfLength;
        foreach (var x in (ReadOnlySpan<float>)[-1f, 1f])
        {
            Strap(new Vector3(x * 0.42f, 0.24f, frontEnd - 0.35f), new Vector3(x * 0.95f, 0.01f, frontEnd + 0.75f));
            Strap(new Vector3(x * 0.45f, 0.30f, -frontEnd + 0.40f), new Vector3(x * 1.0f, 0.01f, -frontEnd - 0.80f));
        }

        Add(straps.Build("Spanngurte", new Vector3(0.95f, 0.50f, 0.05f)));
        Add(ratchets.Build("Ratschen", new Vector3(0.30f, 0.31f, 0.33f)));
        Add(anchors.Build("Bodenanker", new Vector3(0.20f, 0.21f, 0.23f)));

        var chocks = new MeshBuilder();
        foreach (var x in (ReadOnlySpan<float>)[-0.74f, 0.74f])
        {
            foreach (var dz in (ReadOnlySpan<float>)[-1f, 1f])
            {
                var z = front + (dz * (wheelRadius + 0.05f));
                chocks.Box(new Vector3(x, 0.05f, z), new Vector3(0.09f, 0.05f, 0.07f), Matrix4x4.CreateRotationX(dz * 0.55f));
            }
        }

        Add(chocks.Build("Radkeile", new Vector3(0.85f, 0.62f, 0.06f)));

        // Kühlluftgebläse vor der Front: Trommelgehäuse auf fahrbarem Gestell, Schutzgitter, Lüfterrad.
        var fanZ = E46CoupeModel.HalfLength + 1.25f;
        var fanCenter = new Vector3(0, 0.66f, fanZ);
        var shroud = new MeshBuilder();
        shroud.Cylinder(fanCenter + new Vector3(0, 0, 0.12f), Vector3.UnitZ, 0.56f, 0.24f, 48, caps: false);
        shroud.Ring(fanCenter + new Vector3(0, 0, -0.12f), -Vector3.UnitZ, 0.52f, 0.60f, 48);
        shroud.Ring(fanCenter + new Vector3(0, 0, 0.36f), Vector3.UnitZ, 0.52f, 0.60f, 48);
        Add(shroud.Build("Gebläse", new Vector3(0.16f, 0.17f, 0.19f)));
        var frame = new MeshBuilder();
        foreach (var x in (ReadOnlySpan<float>)[-0.62f, 0.62f])
        {
            frame.Box(new Vector3(x, 0.35f, fanZ + 0.12f), new Vector3(0.03f, 0.35f, 0.03f));
            frame.Box(new Vector3(x, 0.035f, fanZ + 0.12f), new Vector3(0.03f, 0.02f, 0.36f));
            foreach (var dz in (ReadOnlySpan<float>)[-0.3f, 0.3f])
            {
                frame.Cylinder(new Vector3(x, 0.05f, fanZ + 0.12f + dz), Vector3.UnitX, 0.05f, 0.025f, 12);
            }
        }

        frame.Box(new Vector3(0, 0.66f, fanZ + 0.12f), new Vector3(0.62f, 0.025f, 0.025f));
        frame.Cylinder(fanCenter + new Vector3(0, 0, 0.22f), Vector3.UnitZ, 0.11f, 0.08f, 20);
        Add(frame.Build("Gestell", new Vector3(0.85f, 0.45f, 0.08f)));
        var grille = new MeshBuilder();
        foreach (var gz in (ReadOnlySpan<float>)[-0.13f, 0.37f])
        {
            foreach (var r in (ReadOnlySpan<float>)[0.14f, 0.26f, 0.38f, 0.50f])
            {
                grille.Ring(fanCenter + new Vector3(0, 0, gz), gz < 0 ? -Vector3.UnitZ : Vector3.UnitZ, r - 0.008f, r + 0.008f, 48);
            }

            for (var k = 0; k < 4; k++)
            {
                var rot = Matrix4x4.CreateRotationZ(k * MathF.PI / 4);
                grille.Box(fanCenter + new Vector3(0, 0, gz), new Vector3(0.53f, 0.007f, 0.005f), rot);
            }
        }

        var grillePart = grille.Build("Schutzgitter", new Vector3(0.55f, 0.56f, 0.58f));
        grillePart.Gloss = 0.4f;
        Add(grillePart);
        var blades = new MeshBuilder();
        for (var b = 0; b < 7; b++)
        {
            var rot = Matrix4x4.CreateRotationZ(b * MathF.Tau / 7);
            var dir = Vector3.TransformNormal(Vector3.UnitY, rot);
            blades.Box(fanCenter + (dir * 0.28f), new Vector3(0.085f, 0.22f, 0.008f), Matrix4x4.CreateRotationY(0.45f) * rot);
        }

        blades.Disc(fanCenter + new Vector3(0, 0, -0.03f), -Vector3.UnitZ, 0.10f, 20);
        Add(blades.Build("Lüfterrad", new Vector3(0.36f, 0.37f, 0.40f)), EnvMotion.Fan, 0, fanCenter, Vector3.UnitZ);

        // Halle: Wände, Decke (nur von innen sichtbar), Stahlstützen mit Bindern, Lichtband, Rolltor.
        const float Hx = 9;
        const float Hz = 11;
        const float H = 5.6f;
        var walls = new MeshBuilder();
        walls.Quad(new Vector3(-Hx, 0, -Hz), new Vector3(-Hx, H, -Hz), new Vector3(Hx, H, -Hz), new Vector3(Hx, 0, -Hz));
        walls.Quad(new Vector3(Hx, 0, Hz), new Vector3(Hx, H, Hz), new Vector3(-Hx, H, Hz), new Vector3(-Hx, 0, Hz));
        walls.Quad(new Vector3(Hx, 0, -Hz), new Vector3(Hx, H, -Hz), new Vector3(Hx, H, Hz), new Vector3(Hx, 0, Hz));
        walls.Quad(new Vector3(-Hx, 0, Hz), new Vector3(-Hx, H, Hz), new Vector3(-Hx, H, -Hz), new Vector3(-Hx, 0, -Hz));
        walls.Quad(new Vector3(-Hx, H, -Hz), new Vector3(-Hx, H, Hz), new Vector3(Hx, H, Hz), new Vector3(Hx, H, -Hz));
        Add(walls.Build("Halle", new Vector3(0.20f, 0.21f, 0.23f)), EnvMotion.OneSided);

        // Trapezblech: senkrechte Sicken an den Seitenwänden.
        var ribs = new MeshBuilder();
        for (var z = -Hz + 0.2f; z < Hz; z += 0.4f)
        {
            ribs.Quad(new Vector3(Hx - 0.02f, 1.1f, z), new Vector3(Hx - 0.02f, H, z), new Vector3(Hx - 0.02f, H, z + 0.14f), new Vector3(Hx - 0.02f, 1.1f, z + 0.14f));
            ribs.Quad(new Vector3(-Hx + 0.02f, 1.1f, z + 0.14f), new Vector3(-Hx + 0.02f, H, z + 0.14f), new Vector3(-Hx + 0.02f, H, z), new Vector3(-Hx + 0.02f, 1.1f, z));
        }

        Add(ribs.Build("Wandsicken", new Vector3(0.15f, 0.16f, 0.18f)), EnvMotion.OneSided);

        var plinth = new MeshBuilder();
        plinth.Quad(new Vector3(-Hx, 0, -Hz + 0.03f), new Vector3(-Hx, 1.1f, -Hz + 0.03f), new Vector3(Hx, 1.1f, -Hz + 0.03f), new Vector3(Hx, 0, -Hz + 0.03f));
        plinth.Quad(new Vector3(Hx - 0.03f, 0, -Hz), new Vector3(Hx - 0.03f, 1.1f, -Hz), new Vector3(Hx - 0.03f, 1.1f, Hz), new Vector3(Hx - 0.03f, 0, Hz));
        plinth.Quad(new Vector3(-Hx + 0.03f, 0, Hz), new Vector3(-Hx + 0.03f, 1.1f, Hz), new Vector3(-Hx + 0.03f, 1.1f, -Hz), new Vector3(-Hx + 0.03f, 0, -Hz));
        plinth.Quad(new Vector3(Hx, 0, Hz - 0.03f), new Vector3(Hx, 1.1f, Hz - 0.03f), new Vector3(-Hx, 1.1f, Hz - 0.03f), new Vector3(-Hx, 0, Hz - 0.03f));
        Add(plinth.Build("Sockel", new Vector3(0.09f, 0.18f, 0.32f)), EnvMotion.OneSided);

        // Fensterband oben an den Seitenwänden (Tageslicht).
        var windows = new MeshBuilder();
        for (var z = -Hz + 1.0f; z < Hz - 1.0f; z += 2.0f)
        {
            windows.Quad(new Vector3(Hx - 0.05f, 3.9f, z), new Vector3(Hx - 0.05f, 4.7f, z), new Vector3(Hx - 0.05f, 4.7f, z + 1.7f), new Vector3(Hx - 0.05f, 3.9f, z + 1.7f));
            windows.Quad(new Vector3(-Hx + 0.05f, 3.9f, z + 1.7f), new Vector3(-Hx + 0.05f, 4.7f, z + 1.7f), new Vector3(-Hx + 0.05f, 4.7f, z), new Vector3(-Hx + 0.05f, 3.9f, z));
        }

        var windowPart = windows.Build("Fensterband", new Vector3(0.52f, 0.62f, 0.74f));
        windowPart.Unlit = true;
        Add(windowPart, EnvMotion.OneSided);

        // Sektionaltor in der Rückwand.
        var door = new MeshBuilder();
        var doorLines = new MeshBuilder();
        door.Quad(new Vector3(-2.2f, 0, -Hz + 0.05f), new Vector3(-2.2f, 3.6f, -Hz + 0.05f), new Vector3(2.2f, 3.6f, -Hz + 0.05f), new Vector3(2.2f, 0, -Hz + 0.05f));
        for (var y = 0.5f; y < 3.6f; y += 0.52f)
        {
            doorLines.Quad(new Vector3(-2.2f, y, -Hz + 0.07f), new Vector3(-2.2f, y + 0.03f, -Hz + 0.07f), new Vector3(2.2f, y + 0.03f, -Hz + 0.07f), new Vector3(2.2f, y, -Hz + 0.07f));
        }

        Add(door.Build("Rolltor", new Vector3(0.48f, 0.50f, 0.53f)), EnvMotion.OneSided);
        Add(doorLines.Build("Torfugen", new Vector3(0.22f, 0.23f, 0.25f)), EnvMotion.OneSided);

        // Stahlstützen (I-Profil) an den Seitenwänden, Dachbinder darüber.
        var steel = new MeshBuilder();
        for (var z = -Hz + 1.5f; z < Hz; z += 4.0f)
        {
            foreach (var x in (ReadOnlySpan<float>)[Hx - 0.25f, -Hx + 0.25f])
            {
                steel.Box(new Vector3(x, H / 2, z), new Vector3(0.12f, H / 2, 0.012f));
                steel.Box(new Vector3(x, H / 2, z - 0.1f), new Vector3(0.12f, H / 2, 0.01f));
                steel.Box(new Vector3(x, H / 2, z + 0.1f), new Vector3(0.12f, H / 2, 0.01f));
            }

            steel.Box(new Vector3(0, H - 0.35f, z), new Vector3(Hx, 0.05f, 0.08f));
            steel.Box(new Vector3(0, H - 0.75f, z), new Vector3(Hx, 0.03f, 0.06f));
            for (var x = -Hx + 1; x < Hx; x += 2)
            {
                steel.Box(new Vector3(x, H - 0.55f, z), new Vector3(0.025f, 0.2f, 0.025f), Matrix4x4.CreateRotationZ(x % 4 == 1 ? 0.7f : -0.7f));
            }
        }

        Add(steel.Build("Stahlbau", new Vector3(0.12f, 0.24f, 0.44f)));

        // Hallenleuchten: abgehängte LED-Balken in Reihen über dem Prüfstand.
        var fixtures = new MeshBuilder();
        var tubes = new MeshBuilder();
        for (var z = -6f; z <= 6f; z += 3f)
        {
            foreach (var x in (ReadOnlySpan<float>)[-2.6f, 0f, 2.6f])
            {
                fixtures.Box(new Vector3(x, H - 1.25f, z), new Vector3(0.12f, 0.035f, 0.75f));
                tubes.Quad(new Vector3(x - 0.09f, H - 1.29f, z - 0.72f), new Vector3(x + 0.09f, H - 1.29f, z - 0.72f), new Vector3(x + 0.09f, H - 1.29f, z + 0.72f), new Vector3(x - 0.09f, H - 1.29f, z + 0.72f));
                fixtures.Box(new Vector3(x, H - 0.95f, z - 0.6f), new Vector3(0.004f, 0.28f, 0.004f));
                fixtures.Box(new Vector3(x, H - 0.95f, z + 0.6f), new Vector3(0.004f, 0.28f, 0.004f));
            }
        }

        Add(fixtures.Build("Leuchtengehäuse", new Vector3(0.30f, 0.31f, 0.33f)));
        var tubePart = tubes.Build("Hallenlicht", new Vector3(1.0f, 1.0f, 1.0f));
        tubePart.Unlit = true;
        Add(tubePart);

        // Werkstatt: Werkzeugwagen und Reifenstapel an der linken Wand, Messplatz rechts vorn.
        var cabinets = new MeshBuilder();
        var drawers = new MeshBuilder();
        for (var k = 0; k < 3; k++)
        {
            var z = -3.5f + (k * 1.1f);
            cabinets.Box(new Vector3(-Hx + 0.45f, 0.5f, z), new Vector3(0.32f, 0.5f, 0.5f));
            for (var d = 0; d < 5; d++)
            {
                var y = 0.18f + (d * 0.17f);
                drawers.Box(new Vector3(-Hx + 0.775f, y, z), new Vector3(0.006f, 0.006f, 0.42f));
            }
        }

        var cabinetPart = cabinets.Build("Werkzeugwagen", new Vector3(0.62f, 0.07f, 0.06f));
        cabinetPart.Gloss = 0.35f;
        Add(cabinetPart);
        Add(drawers.Build("Schubladengriffe", new Vector3(0.65f, 0.66f, 0.68f)));

        var tires = new MeshBuilder();
        for (var k = 0; k < 4; k++)
        {
            tires.Lathe(new Vector3(-Hx + 0.6f, 0.11f + (k * 0.22f), 1.6f), Vector3.UnitY, [new(0.22f, -0.1f), new(0.31f, -0.11f), new(0.32f, 0), new(0.31f, 0.11f), new(0.22f, 0.1f)], 20);
        }

        Add(tires.Build("Reifenstapel", new Vector3(0.05f, 0.05f, 0.055f)));

        var desk = new MeshBuilder();
        var screen = new MeshBuilder();
        var curve = new MeshBuilder();
        var deskPos = new Vector3(4.3f, 0, 3.4f);
        desk.Box(deskPos + new Vector3(0, 0.45f, 0), new Vector3(0.40f, 0.45f, 0.28f));
        desk.Box(deskPos + new Vector3(0, 1.0f, -0.05f), new Vector3(0.04f, 0.1f, 0.04f));
        var face = Matrix4x4.CreateRotationY(-0.75f);
        var screenCenter = deskPos + new Vector3(0, 1.22f, -0.02f);
        desk.Box(screenCenter, new Vector3(0.36f, 0.22f, 0.025f), face);
        Vector3 S(float u, float v) => screenCenter + Vector3.TransformNormal(new Vector3(u, v, 0.028f), face);
        screen.Quad(S(-0.33f, -0.19f), S(0.33f, -0.19f), S(0.33f, 0.19f), S(-0.33f, 0.19f));
        for (var k = 0; k < 24; k++)
        {
            float U(int i) => -0.29f + (i * 0.58f / 24);
            float V(int i, float scale) => -0.15f + (scale * MathF.Sin(MathF.Min(i / 24f * 1.25f, 1.1f) * MathF.PI / 2.2f));
            curve.Quad(S(U(k), V(k, 0.25f)), S(U(k + 1), V(k + 1, 0.25f)), S(U(k + 1), V(k + 1, 0.25f) + 0.008f), S(U(k), V(k, 0.25f) + 0.008f));
        }

        Add(desk.Build("Messplatz", new Vector3(0.14f, 0.15f, 0.17f)));
        var screenPart = screen.Build("Monitor", new Vector3(0.04f, 0.09f, 0.14f));
        screenPart.Unlit = true;
        Add(screenPart);
        var curvePart = curve.Build("Leistungskurve", new Vector3(1.0f, 0.55f, 0.17f));
        curvePart.Unlit = true;
        Add(curvePart);

    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - (2 * t));
    }

    private static float Hash(float a, float b)
    {
        var h = MathF.Sin((a * 127.1f) + (b * 311.7f)) * 43758.5453f;
        return h - MathF.Floor(h);
    }
}
