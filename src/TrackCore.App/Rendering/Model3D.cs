using System.Numerics;

namespace TrackCore.App.Rendering;

/// <summary>Welche Leuchte ein Modellteil ist (für Licht-Vorschau und Glühen).</summary>
public enum LampKind
{
    None,
    AngelEye,
    LowBeam,
    HighBeam,
    IndicatorLeft,
    IndicatorRight,
    Tail,
    Brake,
    Fog,
    Reverse,
    Plate,
}

/// <summary>Ein Teil eines 3D-Modells: Dreiecke mit einer Farbe und Materialwerten.</summary>
public sealed class MeshPart
{
    public MeshPart(string name, Vector3[] positions, int[] indices, Vector3 color)
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(indices);
        Name = name;
        Positions = positions;
        Indices = indices;
        Color = color;
        Normals = ComputeNormals(positions, indices);
    }

    public string Name { get; }

    public Vector3[] Positions { get; private set; }

    public int[] Indices { get; }

    public Vector3[] Normals { get; private set; }

    /// <summary>Farbe je Eckpunkt (z. B. aus einer Textur), sonst <see cref="Color"/>.</summary>
    public Vector3[]? Colors { get; set; }

    /// <summary>Grundfarbe (0–1, sRGB-nah).</summary>
    public Vector3 Color { get; set; }

    /// <summary>Spiegelung der Umgebung (0 = matt, 1 = Chrom).</summary>
    public float Gloss { get; set; } = 0.15f;

    /// <summary>Glanzpunkt-Stärke.</summary>
    public float Specular { get; set; } = 0.25f;

    public float Shininess { get; set; } = 24;

    /// <summary>Leuchte (null = normales Bauteil).</summary>
    public LampKind Lamp { get; set; }

    /// <summary>Farbe der eingeschalteten Leuchte.</summary>
    public Vector3 LampColor { get; set; } = Vector3.One;

    /// <summary>Leuchtet immer (selbstleuchtendes Material eines importierten Modells).</summary>
    public Vector3 Emission { get; set; }

    /// <summary>Rad-Index (0 VL, 1 VR, 2 HL, 3 HR), das Teil dreht mit; −1 = fest.</summary>
    public int Wheel { get; set; } = -1;

    /// <summary>Drehpunkt (Radmitte) für drehende Teile.</summary>
    public Vector3 Pivot { get; set; }

    /// <summary>Drehachse für drehende Teile.</summary>
    public Vector3 SpinAxis { get; set; } = Vector3.UnitX;

    /// <summary>Boden-Teil: Farbe kommt aus der Bodenbeleuchtung der Szene (Schatten, Lichtkegel).</summary>
    public bool GroundLit { get; set; }

    /// <summary>Unbeleuchtet: Farbe wird direkt gezeigt.</summary>
    public bool Unlit { get; set; }

    /// <summary>Glänzender Boden: so stark spiegelt sich das Fahrzeug darin (0 = gar nicht).</summary>
    public float Reflectivity { get; set; }

    public int TriangleCount => Indices.Length / 3;

    /// <summary>Eckpunkte mit einer Matrix umrechnen (Import: Achsen und Größe).</summary>
    public void Transform(Matrix4x4 matrix)
    {
        var positions = new Vector3[Positions.Length];
        for (var i = 0; i < positions.Length; i++)
        {
            positions[i] = Vector3.Transform(Positions[i], matrix);
        }

        Positions = positions;
        Pivot = Vector3.Transform(Pivot, matrix);
        SpinAxis = Vector3.Normalize(Vector3.TransformNormal(SpinAxis, matrix));
        Normals = ComputeNormals(positions, Indices);
    }

    /// <summary>Nur die Dreiecke, deren Mitte die Bedingung erfüllt (null, wenn keins übrig bleibt).</summary>
    public MeshPart? Subset(Func<Vector3, bool> centroid)
    {
        ArgumentNullException.ThrowIfNull(centroid);
        var map = new Dictionary<int, int>();
        var positions = new List<Vector3>();
        var colors = Colors is null ? null : new List<Vector3>();
        var indices = new List<int>();
        for (var i = 0; i + 2 < Indices.Length; i += 3)
        {
            var (a, b, c) = (Indices[i], Indices[i + 1], Indices[i + 2]);
            if (!centroid((Positions[a] + Positions[b] + Positions[c]) / 3))
            {
                continue;
            }

            foreach (var index in (ReadOnlySpan<int>)[a, b, c])
            {
                if (!map.TryGetValue(index, out var target))
                {
                    target = positions.Count;
                    map[index] = target;
                    positions.Add(Positions[index]);
                    colors?.Add(Colors![index]);
                }

                indices.Add(target);
            }
        }

        return indices.Count == 0 ? null : new MeshPart(Name, [.. positions], [.. indices], Color)
        {
            Colors = colors?.ToArray(),
            Gloss = Gloss,
            Specular = Specular,
            Shininess = Shininess,
            Emission = Emission,
            LampColor = LampColor,
        };
    }

    /// <summary>Glatte Normalen: Flächennormalen an gemeinsamen Eckpunkten gemittelt.</summary>
    public static Vector3[] ComputeNormals(Vector3[] positions, int[] indices)
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(indices);
        var normals = new Vector3[positions.Length];
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var a = positions[indices[i]];
            var b = positions[indices[i + 1]];
            var c = positions[indices[i + 2]];
            var n = Vector3.Cross(b - a, c - a);
            normals[indices[i]] += n;
            normals[indices[i + 1]] += n;
            normals[indices[i + 2]] += n;
        }

        for (var i = 0; i < normals.Length; i++)
        {
            var length = normals[i].Length();
            normals[i] = length > 1e-12f ? normals[i] / length : Vector3.UnitY;
        }

        return normals;
    }

    public (Vector3 Min, Vector3 Max) Bounds()
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in Positions)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }

        return (min, max);
    }
}

/// <summary>Leuchtpunkt für das Glühen einer eingeschalteten Leuchte.</summary>
public readonly record struct LampSpot(Vector3 Position, Vector3 Normal, LampKind Kind, float Size);

/// <summary>3D-Modell (Fahrzeug): Teile, Leuchtpunkte, Achsen. Einheit Meter, Y oben, +Z vorn, +X links.</summary>
public sealed class Model3D
{
    public Model3D(string name, IReadOnlyList<MeshPart> parts, bool isBuiltIn)
    {
        Name = name;
        Parts = parts;
        IsBuiltIn = isBuiltIn;
    }

    public string Name { get; }

    public IReadOnlyList<MeshPart> Parts { get; }

    public bool IsBuiltIn { get; }

    public List<LampSpot> Lamps { get; } = [];

    /// <summary>Radmitten (VL, VR, HL, HR) – für Prüfstandsrollen und Schatten.</summary>
    public Vector3[] WheelCenters { get; set; } =
    [
        new(0.74f, 0.316f, 1.37f), new(-0.74f, 0.316f, 1.37f), new(0.74f, 0.316f, -1.355f), new(-0.74f, 0.316f, -1.355f),
    ];

    public float WheelRadius { get; set; } = 0.316f;

    /// <summary>Hinweis zum Modell (z. B. „keine Leuchten erkannt“).</summary>
    public string? Note { get; set; }

    public int TriangleCount => Parts.Sum(p => p.TriangleCount);

    public (Vector3 Min, Vector3 Max) Bounds()
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var part in Parts)
        {
            var (a, b) = part.Bounds();
            min = Vector3.Min(min, a);
            max = Vector3.Max(max, b);
        }

        return Parts.Count == 0 ? (Vector3.Zero, Vector3.Zero) : (min, max);
    }
}
