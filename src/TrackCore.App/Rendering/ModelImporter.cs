using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TrackCore.App.Rendering;

/// <summary>Texturbild (BGRA) zum Abtasten der Farben je Eckpunkt.</summary>
public sealed record TextureImage(int Width, int Height, int[] Pixels)
{
    public Vector3 Sample(float u, float v)
    {
        u -= MathF.Floor(u);
        v -= MathF.Floor(v);
        var x = Math.Clamp((int)(u * Width), 0, Width - 1);
        var y = Math.Clamp((int)(v * Height), 0, Height - 1);
        var p = Pixels[(y * Width) + x];
        return new Vector3(((p >> 16) & 0xFF) / 255f, ((p >> 8) & 0xFF) / 255f, (p & 0xFF) / 255f);
    }
}

/// <summary>
/// Lädt Fahrzeugmodelle aus .obj (mit .mtl-Farben) und .glb/.gltf (glTF 2.0, ohne Draco) und passt sie
/// auf E46-Maße an. Leuchten und Räder werden am Namen erkannt (z. B. „headlight“, „tail“, „wheel“).
/// </summary>
public static partial class ModelImporter
{
    public const int MaxTriangles = 600_000;
    public const long MaxFileBytes = 200L * 1024 * 1024;

    /// <summary>Bilddecoder (PNG/JPEG → BGRA). Die App setzt ihn auf Avalonia; ohne Decoder: Grundfarbe.</summary>
    public static Func<byte[], TextureImage?>? DecodeImage { get; set; }

    public static IReadOnlyList<string> Extensions { get; } = [".glb", ".gltf", ".obj"];

    /// <summary>Datei laden, ausrichten (Drehung in 90°-Schritten) und auf Fahrzeuggröße bringen.</summary>
    public static Model3D Load(string path, int rotateXSteps = 0, int rotateYSteps = 0)
    {
        ArgumentNullException.ThrowIfNull(path);
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException("Datei nicht gefunden.", path);
        }

        if (info.Length > MaxFileBytes)
        {
            throw new InvalidDataException("Die Datei ist größer als 200 MB.");
        }

        var name = Path.GetFileName(path);
        var parts = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".obj" => LoadObj(path),
            ".glb" => LoadGltf(File.ReadAllBytes(path), Path.GetDirectoryName(path), binary: true),
            ".gltf" => LoadGltf(File.ReadAllBytes(path), Path.GetDirectoryName(path), binary: false),
            _ => throw new InvalidDataException("Nur .glb, .gltf und .obj werden unterstützt."),
        };

        return Fit(name, parts, rotateXSteps, rotateYSteps);
    }

    /// <summary>Teile ausrichten, skalieren (Länge 4,49 m), auf den Boden stellen, Leuchten/Räder erkennen.</summary>
    public static Model3D Fit(string name, List<MeshPart> parts, int rotateXSteps, int rotateYSteps)
    {
        ArgumentNullException.ThrowIfNull(parts);
        parts.RemoveAll(p => p.TriangleCount == 0);
        if (parts.Count == 0)
        {
            throw new InvalidDataException("Das Modell enthält keine Dreiecke.");
        }

        var triangles = parts.Sum(p => p.TriangleCount);
        if (triangles > MaxTriangles)
        {
            throw new InvalidDataException($"Das Modell hat {triangles:N0} Dreiecke – höchstens {MaxTriangles:N0} gehen flüssig. Bitte vereinfachen (Decimate).");
        }

        var rotation = Matrix4x4.CreateRotationX(rotateXSteps * MathF.PI / 2) * Matrix4x4.CreateRotationY(rotateYSteps * MathF.PI / 2);
        var (min, max) = Bounds(parts, rotation);
        var size = max - min;

        // Automatik: steht das Modell hochkant (Z oben) oder liegt es quer (Länge in X)?
        if (rotateXSteps == 0 && size.Y > Math.Max(size.X, size.Z) * 1.2f)
        {
            rotation = Matrix4x4.CreateRotationX(-MathF.PI / 2) * rotation;
            (min, max) = Bounds(parts, rotation);
            size = max - min;
        }

        if (rotateYSteps == 0 && size.X > size.Z * 1.25f)
        {
            rotation *= Matrix4x4.CreateRotationY(MathF.PI / 2);
            (min, max) = Bounds(parts, rotation);
            size = max - min;
        }

        var length = Math.Max(size.X, size.Z);
        var scale = length > 1e-6f ? 4.49f / length : 1;
        var center = (min + max) / 2;
        var matrix = rotation
            * Matrix4x4.CreateTranslation(-center.X, -min.Y, -center.Z)
            * Matrix4x4.CreateScale(scale);
        foreach (var part in parts)
        {
            part.Transform(matrix);
        }

        // Fahrtrichtung: Scheinwerfer gehören nach vorn (+Z). Zeigen sie nach hinten, um 180° drehen.
        if (rotateYSteps == 0 && FacesBackwards(parts))
        {
            var turn = Matrix4x4.CreateRotationY(MathF.PI);
            foreach (var part in parts)
            {
                part.Transform(turn);
            }
        }

        SplitIndicators(parts);
        var model = new Model3D(name, parts, isBuiltIn: false);
        Detect(model);
        return model;
    }

    /// <summary>
    /// Enthält ein Blinkerteil beide Fahrzeugseiten (oft bei Exporten), wird es in links (+x) und rechts (−x)
    /// geteilt – sonst würde es als Ganzes einer Seite zugeordnet und auf der falschen Seite mitleuchten.
    /// </summary>
    private static void SplitIndicators(List<MeshPart> parts)
    {
        for (var i = parts.Count - 1; i >= 0; i--)
        {
            var part = parts[i];
            var (min, max) = part.Bounds();
            if (LampFromName(part.Name) != LampKind.IndicatorLeft || min.X > -0.05f || max.X < 0.05f)
            {
                continue;
            }

            var halves = new[] { part.Subset(c => c.X >= 0), part.Subset(c => c.X < 0) }.OfType<MeshPart>().ToList();
            parts.RemoveAt(i);
            parts.InsertRange(i, halves);
        }
    }

    private static bool FacesBackwards(List<MeshPart> parts)
    {
        static float? MeanZ(IEnumerable<MeshPart> selection)
        {
            var list = selection.ToList();
            return list.Count == 0 ? null : list.Average(p => (p.Bounds().Min.Z + p.Bounds().Max.Z) / 2);
        }

        var front = MeanZ(parts.Where(p => LampFromName(p.Name) is LampKind.LowBeam or LampKind.HighBeam or LampKind.AngelEye));
        var rear = MeanZ(parts.Where(p => LampFromName(p.Name) is LampKind.Tail or LampKind.Brake or LampKind.Reverse));
        return (front, rear) switch
        {
            ({ } f, { } r) => f < r,
            ({ } f, null) => f < 0,
            (null, { } r) => r > 0,
            _ => false,
        };
    }

    private static (Vector3 Min, Vector3 Max) Bounds(List<MeshPart> parts, Matrix4x4 rotation)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var part in parts)
        {
            foreach (var p in part.Positions)
            {
                var q = Vector3.Transform(p, rotation);
                min = Vector3.Min(min, q);
                max = Vector3.Max(max, q);
            }
        }

        return (min, max);
    }

    [GeneratedRegex("wheel|tyre|tire|rim|felge|reifen|rad_|_rad\\b", RegexOptions.IgnoreCase)]
    private static partial Regex WheelName();

    private static LampKind LampFromName(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("angel", StringComparison.Ordinal) || n.Contains("ring", StringComparison.Ordinal) && n.Contains("light", StringComparison.Ordinal))
        {
            return LampKind.AngelEye;
        }

        if (n.Contains("brake", StringComparison.Ordinal) || n.Contains("brems", StringComparison.Ordinal))
        {
            return LampKind.Brake;
        }

        if (n.Contains("indicator", StringComparison.Ordinal) || n.Contains("blinker", StringComparison.Ordinal) || n.Contains("turn", StringComparison.Ordinal) || n.Contains("signal", StringComparison.Ordinal))
        {
            return LampKind.IndicatorLeft;
        }

        if (n.Contains("reverse", StringComparison.Ordinal) || n.Contains("rueckfahr", StringComparison.Ordinal) || n.Contains("rückfahr", StringComparison.Ordinal))
        {
            return LampKind.Reverse;
        }

        if (n.Contains("tail", StringComparison.Ordinal) || n.Contains("rear_light", StringComparison.Ordinal) || n.Contains("rearlight", StringComparison.Ordinal)
            || n.Contains("rücklicht", StringComparison.Ordinal) || n.Contains("ruecklicht", StringComparison.Ordinal) || n.Contains("heckleuchte", StringComparison.Ordinal))
        {
            return LampKind.Tail;
        }

        if (n.Contains("headlight", StringComparison.Ordinal) || n.Contains("head_light", StringComparison.Ordinal) || n.Contains("headlamp", StringComparison.Ordinal)
            || n.Contains("scheinwerfer", StringComparison.Ordinal) || n.Contains("front_light", StringComparison.Ordinal) || n.Contains("frontlight", StringComparison.Ordinal))
        {
            return LampKind.LowBeam;
        }

        return LampKind.None;
    }

    /// <summary>Leuchten und Räder am Teilenamen erkennen; Leuchtpunkte je Fahrzeugseite setzen.</summary>
    private static void Detect(Model3D model)
    {
        var (min, max) = model.Bounds();
        var wheels = new List<(MeshPart Part, Vector3 Center)>();
        var lamps = 0;
        foreach (var part in model.Parts)
        {
            var (a, b) = part.Bounds();
            var size = b - a;
            var center = (a + b) / 2;

            if (WheelName().IsMatch(part.Name) && size.Y < 1.2f && size.Z < 1.2f && size.X < 0.6f)
            {
                wheels.Add((part, center));
            }

            var kind = LampFromName(part.Name);
            if (kind == LampKind.None)
            {
                continue;
            }

            lamps++;
            part.Lamp = kind;
            part.LampColor = kind switch
            {
                LampKind.Tail => new Vector3(0.85f, 0.05f, 0.05f),
                LampKind.Brake => new Vector3(1.0f, 0.1f, 0.08f),
                LampKind.IndicatorLeft => new Vector3(1.0f, 0.6f, 0.08f),
                LampKind.AngelEye => new Vector3(0.82f, 0.92f, 1.0f),
                _ => new Vector3(1.0f, 0.97f, 0.88f),
            };

            // Leuchtpunkte je Seite (ein Teil enthält oft beide Seiten).
            foreach (var side in (ReadOnlySpan<int>)[1, -1])
            {
                var sum = Vector3.Zero;
                var count = 0;
                foreach (var p in part.Positions)
                {
                    if (MathF.Sign(p.X) == side || MathF.Abs(p.X) < 0.02f)
                    {
                        sum += p;
                        count++;
                    }
                }

                if (count == 0)
                {
                    continue;
                }

                var spot = sum / count;
                var normal = spot.Z > 0 ? Vector3.UnitZ : -Vector3.UnitZ;
                var lampKind = kind == LampKind.IndicatorLeft && side < 0 ? LampKind.IndicatorRight : kind;
                var size2 = kind is LampKind.LowBeam ? 0.55f : 0.3f;
                model.Lamps.Add(new LampSpot(spot + (normal * 0.04f), normal, lampKind, size2));
            }

            if (kind == LampKind.IndicatorLeft)
            {
                // Blinkerteil: nach Lage auf links/rechts verteilen (Mitte des Teils entscheidet).
                var (pa, pb) = part.Bounds();
                part.Lamp = (pa.X + pb.X) / 2 < 0 ? LampKind.IndicatorRight : LampKind.IndicatorLeft;
            }

            part.Pivot = new Vector3(0, part.Pivot.Y, part.Pivot.Z);
        }

        // Räder: vorn = größere z-Mitte, links = +x.
        if (wheels.Count >= 2)
        {
            var midZ = (min.Z + max.Z) / 2;
            foreach (var (part, center) in wheels)
            {
                var front = center.Z > midZ;
                var left = center.X > 0;
                part.Wheel = (front ? 0 : 2) + (left ? 0 : 1);
                part.Pivot = center;
                part.SpinAxis = Vector3.UnitX;
            }

            var rear = wheels.Where(w => w.Center.Z <= midZ).ToList();
            if (rear.Count > 0)
            {
                var radius = rear.Average(w => (w.Part.Bounds().Max.Y - w.Part.Bounds().Min.Y) / 2);
                var rz = rear.Average(w => w.Center.Z);
                var fz = wheels.Where(w => w.Center.Z > midZ).Select(w => w.Center.Z).DefaultIfEmpty(rz + 2.7f).Average();
                var track = Math.Max(0.5f, wheels.Average(w => MathF.Abs(w.Center.X)));
                model.WheelRadius = Math.Clamp(radius, 0.2f, 0.45f);
                model.WheelCenters =
                [
                    new(track, model.WheelRadius, fz), new(-track, model.WheelRadius, fz),
                    new(track, model.WheelRadius, rz), new(-track, model.WheelRadius, rz),
                ];
            }
        }
        else
        {
            var length = max.Z - min.Z;
            model.WheelCenters =
            [
                new(0.74f, 0.316f, max.Z - (length * 0.195f)), new(-0.74f, 0.316f, max.Z - (length * 0.195f)),
                new(0.74f, 0.316f, min.Z + (length * 0.2f)), new(-0.74f, 0.316f, min.Z + (length * 0.2f)),
            ];
        }

        var notes = new List<string>();
        if (lamps == 0)
        {
            notes.Add("keine Leuchten am Namen erkannt (Licht-Vorschau nur am eingebauten Modell)");
        }

        if (wheels.Count < 2)
        {
            notes.Add("keine einzelnen Räder erkannt (Räder drehen nicht)");
        }

        model.Note = notes.Count == 0 ? null : string.Join("; ", notes);
    }

    // ---------------- OBJ ----------------

    private static List<MeshPart> LoadObj(string path)
    {
        var positions = new List<Vector3>();
        var vertexColors = new List<Vector3?>();
        var uvs = new List<Vector2>();
        var materials = new Dictionary<string, (Vector3 Color, TextureImage? Texture, Vector3 Emission)>(StringComparer.Ordinal);
        var groups = new Dictionary<string, ObjGroup>(StringComparer.Ordinal);
        var group = "Modell";
        var material = string.Empty;
        var folder = Path.GetDirectoryName(path) ?? ".";
        var faces = 0;

        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var tokens = line.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            switch (tokens[0])
            {
                case "v" when tokens.Length >= 4:
                    positions.Add(new Vector3(F(tokens[1]), F(tokens[2]), F(tokens[3])));
                    vertexColors.Add(tokens.Length >= 7 ? new Vector3(F(tokens[4]), F(tokens[5]), F(tokens[6])) : null);
                    break;
                case "vt" when tokens.Length >= 3:
                    uvs.Add(new Vector2(F(tokens[1]), 1 - F(tokens[2])));
                    break;
                case "o" or "g":
                    group = tokens.Length > 1 ? string.Join(' ', tokens.Skip(1)) : "Modell";
                    break;
                case "usemtl":
                    material = tokens.Length > 1 ? tokens[1] : string.Empty;
                    break;
                case "mtllib" when tokens.Length > 1:
                    foreach (var (key, value) in LoadMtl(Path.Combine(folder, string.Join(' ', tokens.Skip(1)))))
                    {
                        materials[key] = value;
                    }

                    break;
                case "f" when tokens.Length >= 4:
                    var key2 = group + "|" + material;
                    if (!groups.TryGetValue(key2, out var target))
                    {
                        target = new ObjGroup(group + (material.Length > 0 ? " " + material : string.Empty), material);
                        groups[key2] = target;
                    }

                    var corner = new int[tokens.Length - 1];
                    for (var i = 1; i < tokens.Length; i++)
                    {
                        corner[i - 1] = target.Vertex(tokens[i], positions, vertexColors, uvs);
                    }

                    for (var i = 1; i + 1 < corner.Length; i++)
                    {
                        target.Indices.Add(corner[0]);
                        target.Indices.Add(corner[i]);
                        target.Indices.Add(corner[i + 1]);
                        faces++;
                    }

                    if (faces > MaxTriangles)
                    {
                        throw new InvalidDataException($"Das Modell hat mehr als {MaxTriangles:N0} Dreiecke. Bitte vereinfachen.");
                    }

                    break;
            }
        }

        var parts = new List<MeshPart>();
        foreach (var g in groups.Values)
        {
            var (color, texture, emission) = materials.TryGetValue(g.Material, out var m) ? m : (new Vector3(0.6f, 0.62f, 0.66f), null, Vector3.Zero);
            var part = new MeshPart(g.Name, [.. g.Positions], [.. g.Indices], color) { Gloss = 0.3f, Specular = 0.4f, Emission = emission };
            if (texture is not null || g.Colors.Any(c => c is not null))
            {
                var colors = new Vector3[g.Positions.Count];
                for (var i = 0; i < colors.Length; i++)
                {
                    colors[i] = g.Colors[i] ?? (texture is not null && g.Uvs[i] is { } uv ? texture.Sample(uv.X, uv.Y) * color : color);
                }

                part.Colors = colors;
            }

            parts.Add(part);
        }

        return parts;
    }

    private sealed class ObjGroup(string name, string material)
    {
        private readonly Dictionary<(int, int), int> _map = [];

        public string Name { get; } = name;

        public string Material { get; } = material;

        public List<Vector3> Positions { get; } = [];

        public List<Vector3?> Colors { get; } = [];

        public List<Vector2?> Uvs { get; } = [];

        public List<int> Indices { get; } = [];

        public int Vertex(string token, List<Vector3> positions, List<Vector3?> colors, List<Vector2> uvs)
        {
            var parts = token.Split('/');
            var v = Resolve(int.Parse(parts[0], CultureInfo.InvariantCulture), positions.Count);
            var t = parts.Length > 1 && parts[1].Length > 0 ? Resolve(int.Parse(parts[1], CultureInfo.InvariantCulture), uvs.Count) : -1;
            if ((uint)v >= (uint)positions.Count)
            {
                throw new InvalidDataException($"OBJ: Eckpunkt {parts[0]} existiert nicht.");
            }

            if (!_map.TryGetValue((v, t), out var index))
            {
                index = Positions.Count;
                Positions.Add(positions[v]);
                Colors.Add(colors[v]);
                Uvs.Add(t >= 0 && t < uvs.Count ? uvs[t] : null);
                _map[(v, t)] = index;
            }

            return index;
        }

        private static int Resolve(int index, int count) => index < 0 ? count + index : index - 1;
    }

    private static Dictionary<string, (Vector3 Color, TextureImage? Texture, Vector3 Emission)> LoadMtl(string path)
    {
        var result = new Dictionary<string, (Vector3, TextureImage?, Vector3)>(StringComparer.Ordinal);
        if (!File.Exists(path))
        {
            return result;
        }

        var folder = Path.GetDirectoryName(path) ?? ".";
        string? name = null;
        var color = new Vector3(0.6f);
        TextureImage? texture = null;
        var emission = Vector3.Zero;
        void Flush()
        {
            if (name is not null)
            {
                result[name] = (color, texture, emission);
            }
        }

        foreach (var raw in File.ReadLines(path))
        {
            var tokens = raw.Trim().Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
            {
                continue;
            }

            switch (tokens[0])
            {
                case "newmtl":
                    Flush();
                    name = tokens.Length > 1 ? tokens[1] : string.Empty;
                    color = new Vector3(0.6f);
                    texture = null;
                    emission = Vector3.Zero;
                    break;
                case "Kd" when tokens.Length >= 4:
                    color = new Vector3(F(tokens[1]), F(tokens[2]), F(tokens[3]));
                    break;
                case "Ke" when tokens.Length >= 4:
                    emission = new Vector3(F(tokens[1]), F(tokens[2]), F(tokens[3]));
                    break;
                case "map_Kd" when tokens.Length > 1:
                    var file = Path.Combine(folder, tokens[^1]);
                    if (File.Exists(file) && DecodeImage is { } decode)
                    {
                        texture = decode(File.ReadAllBytes(file));
                    }

                    break;
            }
        }

        Flush();
        return result;
    }

    private static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    // ---------------- glTF / GLB ----------------

    private static List<MeshPart> LoadGltf(byte[] data, string? folder, bool binary)
    {
        byte[] jsonBytes;
        byte[]? bin = null;
        if (binary)
        {
            if (data.Length < 20 || BitConverter.ToUInt32(data, 0) != 0x46546C67)
            {
                throw new InvalidDataException("Keine gültige .glb-Datei (Kennung „glTF“ fehlt).");
            }

            if (BitConverter.ToUInt32(data, 4) != 2)
            {
                throw new InvalidDataException("Nur glTF 2.0 wird unterstützt.");
            }

            var offset = 12;
            jsonBytes = [];
            while (offset + 8 <= data.Length)
            {
                var length = (int)BitConverter.ToUInt32(data, offset);
                var type = BitConverter.ToUInt32(data, offset + 4);
                if (length < 0 || offset + 8 + length > data.Length)
                {
                    throw new InvalidDataException("Die .glb-Datei ist abgeschnitten.");
                }

                var chunk = data.AsSpan(offset + 8, length).ToArray();
                if (type == 0x4E4F534A)
                {
                    jsonBytes = chunk;
                }
                else if (type == 0x004E4942)
                {
                    bin = chunk;
                }

                offset += 8 + length;
            }

            if (jsonBytes.Length == 0)
            {
                throw new InvalidDataException("Die .glb-Datei enthält keinen JSON-Teil.");
            }
        }
        else
        {
            jsonBytes = data;
        }

        using var doc = JsonDocument.Parse(jsonBytes);
        var root = doc.RootElement;
        if (root.TryGetProperty("extensionsRequired", out var required))
        {
            foreach (var ext in required.EnumerateArray())
            {
                var e = ext.GetString() ?? string.Empty;
                if (e.Contains("draco", StringComparison.OrdinalIgnoreCase) || e.Contains("meshopt", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Das Modell ist komprimiert ({e}). Bitte ohne Draco/Meshopt-Kompression exportieren (z. B. in Blender: Export glTF, Kompression aus).");
                }
            }
        }

        var gltf = new Gltf(root, bin, folder);
        var parts = new List<MeshPart>();
        var scene = root.TryGetProperty("scene", out var s) ? s.GetInt32() : 0;
        if (root.TryGetProperty("scenes", out var scenes) && scenes.GetArrayLength() > scene
            && scenes[scene].TryGetProperty("nodes", out var nodes))
        {
            foreach (var node in nodes.EnumerateArray())
            {
                gltf.Node(node.GetInt32(), Matrix4x4.Identity, parts, 0);
            }
        }
        else if (root.TryGetProperty("meshes", out var meshes))
        {
            for (var m = 0; m < meshes.GetArrayLength(); m++)
            {
                gltf.Mesh(m, Matrix4x4.Identity, $"Mesh {m}", parts);
            }
        }

        return parts;
    }

    private sealed class Gltf(JsonElement root, byte[]? bin, string? folder)
    {
        private readonly Dictionary<int, byte[]> _buffers = [];
        private readonly Dictionary<int, TextureImage?> _images = [];
        private int _triangles;

        public void Node(int index, Matrix4x4 parent, List<MeshPart> parts, int depth)
        {
            if (depth > 64 || !root.TryGetProperty("nodes", out var nodes) || index >= nodes.GetArrayLength())
            {
                return;
            }

            var node = nodes[index];
            var local = Matrix4x4.Identity;
            if (node.TryGetProperty("matrix", out var m) && m.GetArrayLength() == 16)
            {
                var v = m.EnumerateArray().Select(e => e.GetSingle()).ToArray();

                // glTF: Spalten-Hauptordnung; System.Numerics: Zeilenvektoren → direkt übernehmen.
                local = new Matrix4x4(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]);
            }
            else
            {
                var scale = node.TryGetProperty("scale", out var sc) ? Vec3(sc) : Vector3.One;
                var rotation = node.TryGetProperty("rotation", out var r) && r.GetArrayLength() == 4
                    ? new Quaternion(r[0].GetSingle(), r[1].GetSingle(), r[2].GetSingle(), r[3].GetSingle())
                    : Quaternion.Identity;
                var translation = node.TryGetProperty("translation", out var t) ? Vec3(t) : Vector3.Zero;
                local = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
            }

            var world = local * parent;
            var name = node.TryGetProperty("name", out var n) ? n.GetString() ?? $"Node {index}" : $"Node {index}";
            if (node.TryGetProperty("mesh", out var mesh))
            {
                Mesh(mesh.GetInt32(), world, name, parts);
            }

            if (node.TryGetProperty("children", out var children))
            {
                foreach (var child in children.EnumerateArray())
                {
                    Node(child.GetInt32(), world, parts, depth + 1);
                }
            }
        }

        public void Mesh(int index, Matrix4x4 world, string nodeName, List<MeshPart> parts)
        {
            var mesh = root.GetProperty("meshes")[index];
            var meshName = mesh.TryGetProperty("name", out var mn) ? mn.GetString() : null;
            var p = 0;
            foreach (var primitive in mesh.GetProperty("primitives").EnumerateArray())
            {
                p++;
                var mode = primitive.TryGetProperty("mode", out var md) ? md.GetInt32() : 4;
                if (mode != 4 || !primitive.TryGetProperty("attributes", out var attributes) || !attributes.TryGetProperty("POSITION", out var pos))
                {
                    continue;
                }

                var positions = ReadVec3(pos.GetInt32());
                for (var i = 0; i < positions.Length; i++)
                {
                    positions[i] = Vector3.Transform(positions[i], world);
                }

                int[] indices;
                if (primitive.TryGetProperty("indices", out var ind))
                {
                    indices = ReadIndices(ind.GetInt32());
                }
                else
                {
                    indices = Enumerable.Range(0, positions.Length - (positions.Length % 3)).ToArray();
                }

                if (indices.Any(i => (uint)i >= (uint)positions.Length))
                {
                    throw new InvalidDataException("glTF: Index außerhalb der Eckpunkte.");
                }

                _triangles += indices.Length / 3;
                if (_triangles > MaxTriangles)
                {
                    throw new InvalidDataException($"Das Modell hat mehr als {MaxTriangles:N0} Dreiecke. Bitte vereinfachen (Decimate).");
                }

                var color = new Vector3(0.62f, 0.64f, 0.68f);
                var emission = Vector3.Zero;
                var gloss = 0.3f;
                TextureImage? texture = null;
                var materialName = string.Empty;
                if (primitive.TryGetProperty("material", out var matIndex) && root.TryGetProperty("materials", out var materials))
                {
                    var material = materials[matIndex.GetInt32()];
                    materialName = material.TryGetProperty("name", out var mname) ? mname.GetString() ?? string.Empty : string.Empty;
                    if (material.TryGetProperty("pbrMetallicRoughness", out var pbr))
                    {
                        if (pbr.TryGetProperty("baseColorFactor", out var bcf) && bcf.GetArrayLength() >= 3)
                        {
                            color = new Vector3(bcf[0].GetSingle(), bcf[1].GetSingle(), bcf[2].GetSingle());
                            color = new Vector3(MathF.Pow(color.X, 1 / 2.2f), MathF.Pow(color.Y, 1 / 2.2f), MathF.Pow(color.Z, 1 / 2.2f));
                        }

                        var metallic = pbr.TryGetProperty("metallicFactor", out var mf) ? mf.GetSingle() : 1f;
                        var roughness = pbr.TryGetProperty("roughnessFactor", out var rf) ? rf.GetSingle() : 1f;
                        gloss = Math.Clamp((1 - roughness) * (0.3f + (0.6f * metallic)), 0.05f, 0.9f);
                        if (pbr.TryGetProperty("baseColorTexture", out var tex) && tex.TryGetProperty("index", out var ti))
                        {
                            texture = Texture(ti.GetInt32());
                        }
                    }

                    if (material.TryGetProperty("emissiveFactor", out var ef) && ef.GetArrayLength() >= 3)
                    {
                        emission = new Vector3(ef[0].GetSingle(), ef[1].GetSingle(), ef[2].GetSingle());
                    }
                }

                var name = string.Join(' ', new[] { nodeName, meshName, materialName }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal));
                if (p > 1)
                {
                    name += $" #{p}";
                }

                var part = new MeshPart(name, positions, indices, color) { Gloss = gloss, Specular = 0.2f + gloss, Emission = emission };
                Vector3[]? colors = null;
                if (attributes.TryGetProperty("COLOR_0", out var col))
                {
                    colors = ReadColors(col.GetInt32(), positions.Length);
                }

                if (texture is not null && attributes.TryGetProperty("TEXCOORD_0", out var uv))
                {
                    var uvs = ReadVec2(uv.GetInt32());
                    colors ??= Enumerable.Repeat(Vector3.One, positions.Length).ToArray();
                    for (var i = 0; i < positions.Length && i < uvs.Length; i++)
                    {
                        colors[i] *= texture.Sample(uvs[i].X, uvs[i].Y) * color;
                    }
                }
                else if (colors is not null)
                {
                    for (var i = 0; i < colors.Length; i++)
                    {
                        colors[i] *= color;
                    }
                }

                part.Colors = colors;
                parts.Add(part);
            }
        }

        private TextureImage? Texture(int textureIndex)
        {
            if (DecodeImage is null || !root.TryGetProperty("textures", out var textures) || textureIndex >= textures.GetArrayLength()
                || !textures[textureIndex].TryGetProperty("source", out var src))
            {
                return null;
            }

            var imageIndex = src.GetInt32();
            if (_images.TryGetValue(imageIndex, out var cached))
            {
                return cached;
            }

            TextureImage? result = null;
            try
            {
                var image = root.GetProperty("images")[imageIndex];
                byte[]? bytes = null;
                if (image.TryGetProperty("bufferView", out var bv))
                {
                    bytes = View(bv.GetInt32()).ToArray();
                }
                else if (image.TryGetProperty("uri", out var uri))
                {
                    bytes = Uri(uri.GetString() ?? string.Empty);
                }

                result = bytes is null ? null : DecodeImage(bytes);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or FormatException or ArgumentException or NotSupportedException)
            {
                result = null;
            }

            _images[imageIndex] = result;
            return result;
        }

        private byte[] Buffer(int index)
        {
            if (_buffers.TryGetValue(index, out var cached))
            {
                return cached;
            }

            var buffer = root.GetProperty("buffers")[index];
            byte[] data;
            if (buffer.TryGetProperty("uri", out var uri))
            {
                data = Uri(uri.GetString() ?? string.Empty);
            }
            else
            {
                data = bin ?? throw new InvalidDataException("glTF: Binärteil fehlt.");
            }

            _buffers[index] = data;
            return data;
        }

        private byte[] Uri(string uri)
        {
            if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                var comma = uri.IndexOf(',', StringComparison.Ordinal);
                return Convert.FromBase64String(uri[(comma + 1)..]);
            }

            var file = Path.GetFullPath(Path.Combine(folder ?? ".", System.Uri.UnescapeDataString(uri)));
            var baseFolder = Path.GetFullPath(folder ?? ".");
            if (!file.StartsWith(baseFolder, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("glTF: Verweis auf eine Datei außerhalb des Modellordners.");
            }

            return File.ReadAllBytes(file);
        }

        private ReadOnlySpan<byte> View(int index)
        {
            var view = root.GetProperty("bufferViews")[index];
            var buffer = Buffer(view.GetProperty("buffer").GetInt32());
            var offset = view.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0;
            var length = view.GetProperty("byteLength").GetInt32();
            if (offset < 0 || length < 0 || offset + length > buffer.Length)
            {
                throw new InvalidDataException("glTF: Pufferbereich außerhalb der Daten.");
            }

            return buffer.AsSpan(offset, length);
        }

        private (byte[] Data, int Offset, int Stride, int Count, int Component, int Size, bool Normalized) Accessor(int index)
        {
            var accessor = root.GetProperty("accessors")[index];
            var count = accessor.GetProperty("count").GetInt32();
            var component = accessor.GetProperty("componentType").GetInt32();
            var size = accessor.GetProperty("type").GetString() switch
            {
                "SCALAR" => 1,
                "VEC2" => 2,
                "VEC3" => 3,
                "VEC4" => 4,
                _ => throw new InvalidDataException("glTF: Datentyp nicht unterstützt."),
            };
            var normalized = accessor.TryGetProperty("normalized", out var n) && n.GetBoolean();
            var componentBytes = component switch
            {
                5120 or 5121 => 1,
                5122 or 5123 => 2,
                5125 or 5126 => 4,
                _ => throw new InvalidDataException("glTF: Komponententyp nicht unterstützt."),
            };
            if (!accessor.TryGetProperty("bufferView", out var bv))
            {
                return (new byte[count * size * componentBytes], 0, size * componentBytes, count, component, size, normalized);
            }

            var view = root.GetProperty("bufferViews")[bv.GetInt32()];
            var buffer = Buffer(view.GetProperty("buffer").GetInt32());
            var offset = (view.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0)
                + (accessor.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
            var stride = view.TryGetProperty("byteStride", out var st) ? st.GetInt32() : size * componentBytes;
            if (count > 0 && offset + ((long)stride * (count - 1)) + (size * componentBytes) > buffer.Length)
            {
                throw new InvalidDataException("glTF: Zugriff außerhalb der Daten.");
            }

            return (buffer, offset, stride, count, component, size, normalized);
        }

        private static float Component(byte[] data, int offset, int type, bool normalized) => type switch
        {
            5126 => BitConverter.ToSingle(data, offset),
            5121 => normalized ? data[offset] / 255f : data[offset],
            5120 => normalized ? Math.Max((sbyte)data[offset] / 127f, -1) : (sbyte)data[offset],
            5123 => normalized ? BitConverter.ToUInt16(data, offset) / 65535f : BitConverter.ToUInt16(data, offset),
            5122 => normalized ? Math.Max(BitConverter.ToInt16(data, offset) / 32767f, -1) : BitConverter.ToInt16(data, offset),
            5125 => BitConverter.ToUInt32(data, offset),
            _ => 0,
        };

        private static int ComponentBytes(int type) => type switch
        {
            5120 or 5121 => 1,
            5122 or 5123 => 2,
            _ => 4,
        };

        private Vector3[] ReadVec3(int accessor)
        {
            var (data, offset, stride, count, type, size, normalized) = Accessor(accessor);
            var cb = ComponentBytes(type);
            var result = new Vector3[count];
            for (var i = 0; i < count; i++)
            {
                var o = offset + (i * stride);
                result[i] = new Vector3(
                    Component(data, o, type, normalized),
                    size > 1 ? Component(data, o + cb, type, normalized) : 0,
                    size > 2 ? Component(data, o + (2 * cb), type, normalized) : 0);
            }

            return result;
        }

        private Vector2[] ReadVec2(int accessor)
        {
            var (data, offset, stride, count, type, _, normalized) = Accessor(accessor);
            var cb = ComponentBytes(type);
            var result = new Vector2[count];
            for (var i = 0; i < count; i++)
            {
                var o = offset + (i * stride);
                result[i] = new Vector2(Component(data, o, type, normalized), Component(data, o + cb, type, normalized));
            }

            return result;
        }

        private Vector3[] ReadColors(int accessor, int expected)
        {
            var colors = ReadVec3(accessor);
            return colors.Length == expected ? colors : Enumerable.Repeat(Vector3.One, expected).ToArray();
        }

        private int[] ReadIndices(int accessor)
        {
            var (data, offset, stride, count, type, _, _) = Accessor(accessor);
            var result = new int[count];
            for (var i = 0; i < count; i++)
            {
                var o = offset + (i * stride);
                result[i] = type switch
                {
                    5121 => data[o],
                    5123 => BitConverter.ToUInt16(data, o),
                    5125 => (int)BitConverter.ToUInt32(data, o),
                    _ => throw new InvalidDataException("glTF: Indextyp nicht unterstützt."),
                };
            }

            return result;
        }

        private static Vector3 Vec3(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());
    }

    /// <summary>Schreibt ein Modell als .glb (für Tests und den Export des eingebauten Modells).</summary>
    public static byte[] WriteGlb(IReadOnlyList<(string Name, Vector3[] Positions, int[] Indices, Vector3 Color)> meshes)
    {
        ArgumentNullException.ThrowIfNull(meshes);
        using var bin = new MemoryStream();
        var bufferViews = new List<object>();
        var accessors = new List<object>();
        var meshList = new List<object>();
        var nodes = new List<object>();
        var materials = new List<object>();
        for (var m = 0; m < meshes.Count; m++)
        {
            var (name, positions, indices, color) = meshes[m];
            var posOffset = (int)bin.Length;
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var p in positions)
            {
                bin.Write(BitConverter.GetBytes(p.X));
                bin.Write(BitConverter.GetBytes(p.Y));
                bin.Write(BitConverter.GetBytes(p.Z));
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }

            bufferViews.Add(new { buffer = 0, byteOffset = posOffset, byteLength = positions.Length * 12 });
            accessors.Add(new { bufferView = bufferViews.Count - 1, componentType = 5126, count = positions.Length, type = "VEC3", min = new[] { min.X, min.Y, min.Z }, max = new[] { max.X, max.Y, max.Z } });
            var posAccessor = accessors.Count - 1;
            var indOffset = (int)bin.Length;
            foreach (var i in indices)
            {
                bin.Write(BitConverter.GetBytes((uint)i));
            }

            bufferViews.Add(new { buffer = 0, byteOffset = indOffset, byteLength = indices.Length * 4 });
            accessors.Add(new { bufferView = bufferViews.Count - 1, componentType = 5125, count = indices.Length, type = "SCALAR" });
            var indAccessor = accessors.Count - 1;
            materials.Add(new { name = name + "_mat", pbrMetallicRoughness = new { baseColorFactor = new[] { color.X, color.Y, color.Z, 1f } } });
            meshList.Add(new { name, primitives = new[] { new { attributes = new { POSITION = posAccessor }, indices = indAccessor, material = materials.Count - 1 } } });
            nodes.Add(new { name, mesh = meshList.Count - 1 });
        }

        while (bin.Length % 4 != 0)
        {
            bin.WriteByte(0);
        }

        var json = JsonSerializer.Serialize(new
        {
            asset = new { version = "2.0", generator = "TrackCore" },
            scene = 0,
            scenes = new[] { new { nodes = Enumerable.Range(0, nodes.Count).ToArray() } },
            nodes,
            meshes = meshList,
            materials,
            accessors,
            bufferViews,
            buffers = new[] { new { byteLength = bin.Length } },
        });
        var jsonBytes = Encoding.UTF8.GetBytes(json);
        var pad = (4 - (jsonBytes.Length % 4)) % 4;
        var jsonChunk = jsonBytes.Concat(Enumerable.Repeat((byte)' ', pad)).ToArray();
        var binChunk = bin.ToArray();
        using var output = new MemoryStream();
        output.Write(BitConverter.GetBytes(0x46546C67u));
        output.Write(BitConverter.GetBytes(2u));
        output.Write(BitConverter.GetBytes((uint)(12 + 8 + jsonChunk.Length + 8 + binChunk.Length)));
        output.Write(BitConverter.GetBytes((uint)jsonChunk.Length));
        output.Write(BitConverter.GetBytes(0x4E4F534Au));
        output.Write(jsonChunk);
        output.Write(BitConverter.GetBytes((uint)binChunk.Length));
        output.Write(BitConverter.GetBytes(0x004E4942u));
        output.Write(binChunk);
        return output.ToArray();
    }
}
