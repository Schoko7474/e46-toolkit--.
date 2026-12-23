using System.Numerics;

namespace TrackCore.App.Rendering;

/// <summary>Sammelt Dreiecke für ein Modellteil; Hilfen für Grundkörper.</summary>
public sealed class MeshBuilder
{
    private readonly List<Vector3> _positions = [];
    private readonly List<int> _indices = [];

    public int VertexCount => _positions.Count;

    public bool IsEmpty => _indices.Count == 0;

    public int Add(Vector3 p)
    {
        _positions.Add(p);
        return _positions.Count - 1;
    }

    public void Triangle(int a, int b, int c)
    {
        _indices.Add(a);
        _indices.Add(b);
        _indices.Add(c);
    }

    /// <summary>Viereck a-b-c-d (gegen den Uhrzeigersinn von außen gesehen).</summary>
    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        var i = Add(a);
        Add(b);
        Add(c);
        Add(d);
        Triangle(i, i + 1, i + 2);
        Triangle(i, i + 2, i + 3);
    }

    /// <summary>
    /// Gitterfläche aus Zeilen (z. B. Querschnitte) mit gemeinsamen Eckpunkten (glatt schattiert).
    /// </summary>
    public void Grid(Vector3[][] rows, bool closeRows = false, bool flip = false)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Length < 2)
        {
            return;
        }

        var cols = rows[0].Length;
        var start = _positions.Count;
        foreach (var row in rows)
        {
            if (row.Length != cols)
            {
                throw new ArgumentException("Alle Zeilen brauchen gleich viele Punkte.", nameof(rows));
            }

            _positions.AddRange(row);
        }

        var segments = closeRows ? cols : cols - 1;
        for (var r = 0; r < rows.Length - 1; r++)
        {
            for (var c = 0; c < segments; c++)
            {
                var c1 = (c + 1) % cols;
                var a = start + (r * cols) + c;
                var b = start + (r * cols) + c1;
                var d = start + ((r + 1) * cols) + c;
                var e = start + ((r + 1) * cols) + c1;
                if (flip)
                {
                    Triangle(a, b, e);
                    Triangle(a, e, d);
                }
                else
                {
                    Triangle(a, e, b);
                    Triangle(a, d, e);
                }
            }
        }
    }

    /// <summary>Quader (flach schattiert) um <paramref name="center"/> mit halben Kantenlängen, optional gedreht.</summary>
    public void Box(Vector3 center, Vector3 half, Matrix4x4? rotation = null)
    {
        var r = rotation ?? Matrix4x4.Identity;
        Vector3 P(float x, float y, float z) => center + Vector3.TransformNormal(new Vector3(x * half.X, y * half.Y, z * half.Z), r);
        Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1));
        Quad(P(1, -1, -1), P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1));
        Quad(P(1, -1, 1), P(1, -1, -1), P(1, 1, -1), P(1, 1, 1));
        Quad(P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1));
        Quad(P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), P(-1, 1, -1));
        Quad(P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1));
    }

    /// <summary>Zylinder entlang <paramref name="axis"/> (Mantel glatt, Deckel flach).</summary>
    public void Cylinder(Vector3 center, Vector3 axis, float radius, float halfLength, int segments, bool caps = true)
    {
        var (u, v) = Basis(axis);
        var a = center - (axis * halfLength);
        var b = center + (axis * halfLength);
        var ringA = new Vector3[segments];
        var ringB = new Vector3[segments];
        for (var i = 0; i < segments; i++)
        {
            var t = i * MathF.Tau / segments;
            var offset = ((u * MathF.Cos(t)) + (v * MathF.Sin(t))) * radius;
            ringA[i] = a + offset;
            ringB[i] = b + offset;
        }

        Grid([ringA, ringB], closeRows: true, flip: true);
        if (caps)
        {
            Disc(b, axis, radius, segments);
            Disc(a, -axis, radius, segments);
        }
    }

    /// <summary>Kreisscheibe mit Normale <paramref name="normal"/>.</summary>
    public void Disc(Vector3 center, Vector3 normal, float radius, int segments, float squashV = 1)
    {
        var (u, v) = Basis(normal);
        var c = Add(center);
        var first = _positions.Count;
        for (var i = 0; i < segments; i++)
        {
            var t = i * MathF.Tau / segments;
            Add(center + (u * MathF.Cos(t) * radius) + (v * MathF.Sin(t) * radius * squashV));
        }

        for (var i = 0; i < segments; i++)
        {
            Triangle(c, first + i, first + ((i + 1) % segments));
        }
    }

    /// <summary>Kreisring (z. B. Standlichtring).</summary>
    public void Ring(Vector3 center, Vector3 normal, float inner, float outer, int segments)
    {
        var (u, v) = Basis(normal);
        var ringIn = new Vector3[segments];
        var ringOut = new Vector3[segments];
        for (var i = 0; i < segments; i++)
        {
            var t = i * MathF.Tau / segments;
            var dir = (u * MathF.Cos(t)) + (v * MathF.Sin(t));
            ringIn[i] = center + (dir * inner);
            ringOut[i] = center + (dir * outer);
        }

        Grid([ringIn, ringOut], closeRows: true, flip: true);
    }

    /// <summary>Rotationskörper: Profil (Radius, Position entlang der Achse) um die Achse gedreht.</summary>
    public void Lathe(Vector3 center, Vector3 axis, IReadOnlyList<Vector2> profile, int segments)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var (u, v) = Basis(axis);
        var rows = new Vector3[profile.Count][];
        for (var p = 0; p < profile.Count; p++)
        {
            var row = new Vector3[segments];
            for (var i = 0; i < segments; i++)
            {
                var t = i * MathF.Tau / segments;
                var dir = (u * MathF.Cos(t)) + (v * MathF.Sin(t));
                row[i] = center + (axis * profile[p].Y) + (dir * profile[p].X);
            }

            rows[p] = row;
        }

        Grid(rows, closeRows: true, flip: true);
    }

    public MeshPart Build(string name, Vector3 color) => new(name, [.. _positions], [.. _indices], color);

    /// <summary>Zwei Achsen senkrecht zu <paramref name="n"/>.</summary>
    public static (Vector3 U, Vector3 V) Basis(Vector3 n)
    {
        n = Vector3.Normalize(n);
        var helper = MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        var u = Vector3.Normalize(Vector3.Cross(helper, n));
        var v = Vector3.Cross(n, u);
        return (u, v);
    }
}
