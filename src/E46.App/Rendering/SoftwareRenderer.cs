using System.Numerics;

namespace E46.App.Rendering;

/// <summary>
/// Kleiner Software-Rasterizer (Z-Puffer, Gouraud-Schattierung, Umgebungsspiegelung, Leuchten-Glühen).
/// Läuft ohne Grafikkarte und ohne zusätzliche Bibliothek – auch im Headless-Test.
/// Ausgabe: BGRA-Pixel (32 Bit, deckend).
/// </summary>
public sealed class SoftwareRenderer
{
    private const float Near = 0.12f;
    private const float Far = 700f;

    private readonly Dictionary<(CarScene, Model3D), SceneEnvironment> _environments = [];
    private float[] _depth = [];
    private Vector4[] _clip = [];
    private Vector3[] _world = [];
    private Vector3[] _front = [];
    private Vector3[] _back = [];
    private readonly ClipVertex[] _polyIn = new ClipVertex[4];
    private readonly ClipVertex[] _polyOut = new ClipVertex[5];

    private RenderFrame _frame = null!;
    private SceneLight _light = SceneLight.For(CarScene.Showroom);
    private Vector3 _camera;
    private Matrix4x4 _viewProj;
    private float _focal;

    public int Width { get; private set; }

    public int Height { get; private set; }

    /// <summary>Bild als BGRA (Byte 0 = Blau), Zeile für Zeile.</summary>
    public int[] Pixels { get; private set; } = [];

    /// <summary>Gezeichnete Dreiecke im letzten Bild (für Tests).</summary>
    public int TrianglesDrawn { get; private set; }

    public void Render(RenderFrame frame, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(frame);
        width = Math.Max(width, 8);
        height = Math.Max(height, 8);
        if (width != Width || height != Height)
        {
            Width = width;
            Height = height;
            Pixels = new int[width * height];
            _depth = new float[width * height];
        }

        _frame = frame;
        _light = SceneLight.For(frame.Scene);
        TrianglesDrawn = 0;

        var cam = frame.Camera;
        _camera = cam.Position;
        var shake = frame.Scene == CarScene.Road ? Math.Min(frame.SpeedMps / 60f, 1f) * 0.012f : 0;
        var target = cam.Target + new Vector3(0, MathF.Sin(frame.Time * 23f) * shake, 0);
        var fov = cam.FieldOfView * (1 + (frame.Scene == CarScene.Road ? Math.Min(frame.SpeedMps / 70f, 1f) * 0.12f : 0));
        var view = Matrix4x4.CreateLookAt(_camera, target, Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, width / (float)height, Near, Far);
        _viewProj = view * proj;
        _focal = height / (2 * MathF.Tan(fov / 2));

        DrawBackground(view, fov);
        Array.Fill(_depth, float.MaxValue);

        var env = Environment(frame.Scene, frame.Car);
        foreach (var item in env.Parts)
        {
            DrawPart(item.Part, item.Motion, item.Period, item.Pivot, item.Axis);
        }

        foreach (var part in frame.Car.Parts)
        {
            if (frame.Scene == CarScene.Dyno && part.GroundLit)
            {
                continue;
            }

            DrawPart(part, EnvMotion.None, 0, part.Pivot, part.SpinAxis);
        }

        DrawGlows();
    }

    // ---------------- Hintergrund ----------------

    private void DrawBackground(Matrix4x4 view, float fov)
    {
        // Blickrichtung je Zeile → Höhenwinkel → Himmels-/Raumfarbe.
        var forward = -new Vector3(view.M13, view.M23, view.M33);
        var up = new Vector3(view.M12, view.M22, view.M32);
        var tanHalf = MathF.Tan(fov / 2);
        for (var y = 0; y < Height; y++)
        {
            var ndc = 1 - (2 * (y + 0.5f) / Height);
            var dir = Vector3.Normalize(forward + (up * ndc * tanHalf));
            var color = Pack(_light.Sky(dir.Y));
            Array.Fill(Pixels, color, y * Width, Width);
        }
    }

    // ---------------- Teile ----------------

    private void DrawPart(MeshPart part, EnvMotion motion, float period, Vector3 pivot, Vector3 axis)
    {
        var count = part.Positions.Length;
        if (_clip.Length < count)
        {
            var size = Math.Max(count, _clip.Length * 2);
            _clip = new Vector4[size];
            _world = new Vector3[size];
            _front = new Vector3[size];
            _back = new Vector3[size];
        }

        var transform = Matrix4x4.Identity;
        var translate = Vector3.Zero;
        var spinning = false;
        switch (motion)
        {
            case EnvMotion.Scroll:
                translate = new Vector3(0, 0, -(_frame.Distance % period));
                break;
            case EnvMotion.Roller:
                transform = Rotation(axis, -_frame.RollerAngle, pivot);
                spinning = true;
                break;
            case EnvMotion.Fan:
                transform = Rotation(axis, _frame.Time * Math.Min(_frame.SpeedMps, 30f) * 0.9f, pivot);
                spinning = true;
                break;
            default:
                if (part.Wheel >= 0)
                {
                    var angle = part.Wheel < 2 ? _frame.FrontWheelAngle : _frame.RearWheelAngle;
                    transform = Rotation(axis, angle, pivot);
                    spinning = true;
                }

                break;
        }

        var lampLevel = 0f;
        if (part.Lamp != LampKind.None)
        {
            lampLevel = _frame.Lights.Level(part.Lamp, part.Pivot.X);
        }

        var colors = part.Colors;
        for (var i = 0; i < count; i++)
        {
            var p = part.Positions[i];
            var n = part.Normals[i];
            if (spinning)
            {
                p = Vector3.Transform(p, transform);
                n = Vector3.TransformNormal(n, transform);
            }

            p += translate;
            _world[i] = p;
            _clip[i] = Vector4.Transform(new Vector4(p, 1), _viewProj);
            var albedo = colors is null ? part.Color : colors[i];
            if (part.GroundLit)
            {
                var g = Fog(Ground(albedo, p), p);
                _front[i] = g;
                _back[i] = g;
                continue;
            }

            if (part.Unlit)
            {
                var u = Fog(albedo, p);
                _front[i] = u;
                _back[i] = u;
                continue;
            }

            var front = Shade(part, albedo, p, n);
            var back = Shade(part, albedo, p, -n);
            if (lampLevel > 0)
            {
                var emissive = part.LampColor * lampLevel;
                front = (front * (1 - (lampLevel * 0.85f))) + emissive;
                back = (back * (1 - (lampLevel * 0.85f))) + (emissive * 0.6f);
            }

            if (part.Emission != Vector3.Zero)
            {
                front += part.Emission;
                back += part.Emission;
            }

            _front[i] = Fog(front, p);
            _back[i] = Fog(back, p);
        }

        var indices = part.Indices;
        var oneSided = motion == EnvMotion.OneSided;
        for (var t = 0; t + 2 < indices.Length; t += 3)
        {
            DrawTriangle(indices[t], indices[t + 1], indices[t + 2], oneSided);
        }
    }

    private static Matrix4x4 Rotation(Vector3 axis, float angle, Vector3 pivot) =>
        Matrix4x4.CreateTranslation(-pivot) * Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(axis), angle) * Matrix4x4.CreateTranslation(pivot);

    private Vector3 Shade(MeshPart part, Vector3 albedo, Vector3 p, Vector3 n)
    {
        var v = _camera - p;
        var vl = v.Length();
        v = vl > 1e-6f ? v / vl : Vector3.UnitZ;
        var hemi = (n.Y * 0.5f) + 0.5f;
        var light = Vector3.Lerp(_light.AmbientGround, _light.AmbientSky, hemi);
        var spec = Vector3.Zero;
        foreach (var (dir, color) in _light.Lights)
        {
            var d = Vector3.Dot(n, dir);
            if (d > 0)
            {
                light += color * d;
                var h = Vector3.Normalize(dir + v);
                var s = Vector3.Dot(n, h);
                if (s > 0)
                {
                    spec += color * (MathF.Pow(s, part.Shininess) * part.Specular);
                }
            }
        }

        var result = (albedo * light) + spec;
        if (part.Gloss > 0)
        {
            var nv = Math.Max(Vector3.Dot(n, v), 0);
            var fresnel = 0.22f + (0.78f * MathF.Pow(1 - nv, 3));
            var r = (2 * Vector3.Dot(n, v) * n) - v;
            result += _light.Environment(r) * (part.Gloss * fresnel);
        }

        return result;
    }

    /// <summary>Boden: Grundfarbe × Umgebungslicht × Schatten + Lichtkegel der Leuchten.</summary>
    private Vector3 Ground(Vector3 albedo, Vector3 p)
    {
        var lights = _frame.Lights;
        var shade = _light.GroundAmbient * Shadow(p);
        var pool = Vector3.Zero;
        var road = _frame.Scene == CarScene.Road;
        var reach = road ? 22f : 5.5f;
        var beam = road ? 1.6f : 0.6f;
        var front = E46CoupeModel.HalfLength;

        foreach (var (on, side) in (ReadOnlySpan<(bool, float)>)[(lights.LowBeamLeft, 1f), (lights.LowBeamRight, -1f)])
        {
            if (!on)
            {
                continue;
            }

            var dz = p.Z - front;
            if (dz > 0)
            {
                var spread = 0.42f + (0.21f * dz);
                var lateral = (p.X - (side * (0.62f + (0.05f * dz)))) / spread;
                var along = SmoothStep(0.15f, 2.4f, dz) * MathF.Exp(-dz / (reach * (side < 0 ? 1.25f : 1f)));
                pool += new Vector3(1.0f, 0.95f, 0.84f) * (beam * along * MathF.Exp(-lateral * lateral));
            }
        }

        if (lights.HighBeam)
        {
            var dz = p.Z - front;
            if (dz > 0)
            {
                var lateral = p.X / (0.8f + (0.12f * dz));
                pool += new Vector3(0.95f, 0.97f, 1.0f) * (1.2f * SmoothStep(0.5f, 4f, dz) * MathF.Exp(-dz / 60f) * MathF.Exp(-lateral * lateral));
            }
        }

        if (lights.AngelEyes)
        {
            var dz = (p.Z - (front + 0.35f)) / 0.55f;
            pool += new Vector3(0.75f, 0.85f, 1.0f) * (0.12f * MathF.Exp(-(dz * dz)) * MathF.Exp(-(p.X * p.X) / 0.8f));
        }

        var tail = lights.Level(LampKind.Brake, 0);
        if (tail > 0)
        {
            var dz = (p.Z + front + 0.3f) / 0.6f;
            pool += new Vector3(0.95f, 0.06f, 0.05f) * (0.42f * tail * MathF.Exp(-(dz * dz)) * MathF.Exp(-(p.X * p.X) / 0.9f));
        }

        foreach (var (on, side) in (ReadOnlySpan<(bool, float)>)[(lights.IndicatorLeft, 1f), (lights.IndicatorRight, -1f)])
        {
            if (!on)
            {
                continue;
            }

            foreach (var z in (ReadOnlySpan<float>)[front + 0.2f, -front - 0.2f, 1.05f])
            {
                var dx = p.X - (side * 0.95f);
                var dz = p.Z - z;
                pool += new Vector3(1.0f, 0.58f, 0.08f) * (0.38f * MathF.Exp(-((dx * dx) + (dz * dz)) / 0.35f));
            }
        }

        var color = (albedo * shade) + (pool * (0.35f + (albedo.Length() * 0.9f)));
        if (_frame.Scene == CarScene.Showroom)
        {
            var r = MathF.Sqrt((p.X * p.X) + (p.Z * p.Z));
            color = Vector3.Lerp(color, _light.Horizon, SmoothStep(4.5f, 14f, r));
        }

        return color;
    }

    private float Shadow(Vector3 p)
    {
        if (p.Y > 0.05f)
        {
            return 1;
        }

        var qx = Math.Max(MathF.Abs(p.X) - 0.6f, 0);
        var qz = Math.Max(MathF.Abs(p.Z) - 1.9f, 0);
        var d2 = (qx * qx) + (qz * qz);
        var s = 1 - (0.72f * MathF.Exp(-d2 / 0.10f));
        foreach (var w in _frame.Car.WheelCenters)
        {
            var dx = (p.X - w.X) / 0.17f;
            var dz = (p.Z - w.Z) / 0.32f;
            s *= 1 - (0.5f * MathF.Exp(-((dx * dx) + (dz * dz))));
        }

        return s;
    }

    private Vector3 Fog(Vector3 color, Vector3 p)
    {
        if (_frame.Scene != CarScene.Road)
        {
            return color;
        }

        var d = Vector3.Distance(p, _camera);
        var f = 1 - MathF.Exp(-d / 140f);
        return Vector3.Lerp(color, _light.Horizon, f * f);
    }

    // ---------------- Dreiecke ----------------

    private struct ClipVertex
    {
        public Vector4 Clip;
        public Vector3 Color;
    }

    private void DrawTriangle(int a, int b, int c, bool oneSided)
    {
        var ca = _clip[a];
        var cb = _clip[b];
        var cc = _clip[c];

        // Grobe Sichtprüfung (alle drei Punkte außerhalb derselben Seite).
        if ((ca.X > ca.W && cb.X > cb.W && cc.X > cc.W) || (ca.X < -ca.W && cb.X < -cb.W && cc.X < -cc.W)
            || (ca.Y > ca.W && cb.Y > cb.W && cc.Y > cc.W) || (ca.Y < -ca.W && cb.Y < -cb.W && cc.Y < -cc.W))
        {
            return;
        }

        var wa = _world[a];
        var n = Vector3.Cross(_world[b] - wa, _world[c] - wa);
        var facing = Vector3.Dot(n, _camera - wa) >= 0;
        if (oneSided && !facing)
        {
            return;
        }

        var colors = facing ? _front : _back;
        var inA = ca.Z >= 0;
        var inB = cb.Z >= 0;
        var inC = cc.Z >= 0;
        if (inA && inB && inC)
        {
            Raster(ca, colors[a], cb, colors[b], cc, colors[c]);
            return;
        }

        if (!inA && !inB && !inC)
        {
            return;
        }

        // An der Nahebene abschneiden (Sutherland-Hodgman, eine Ebene).
        _polyIn[0] = new ClipVertex { Clip = ca, Color = colors[a] };
        _polyIn[1] = new ClipVertex { Clip = cb, Color = colors[b] };
        _polyIn[2] = new ClipVertex { Clip = cc, Color = colors[c] };
        var outCount = 0;
        for (var i = 0; i < 3; i++)
        {
            var cur = _polyIn[i];
            var next = _polyIn[(i + 1) % 3];
            var curIn = cur.Clip.Z >= 0;
            var nextIn = next.Clip.Z >= 0;
            if (curIn)
            {
                _polyOut[outCount++] = cur;
            }

            if (curIn != nextIn)
            {
                var t = cur.Clip.Z / (cur.Clip.Z - next.Clip.Z);
                _polyOut[outCount++] = new ClipVertex
                {
                    Clip = Vector4.Lerp(cur.Clip, next.Clip, t),
                    Color = Vector3.Lerp(cur.Color, next.Color, t),
                };
            }
        }

        for (var i = 1; i + 1 < outCount; i++)
        {
            Raster(_polyOut[0].Clip, _polyOut[0].Color, _polyOut[i].Clip, _polyOut[i].Color, _polyOut[i + 1].Clip, _polyOut[i + 1].Color);
        }
    }

    private void Raster(Vector4 c0, Vector3 col0, Vector4 c1, Vector3 col1, Vector4 c2, Vector3 col2)
    {
        if (c0.W <= 1e-6f || c1.W <= 1e-6f || c2.W <= 1e-6f)
        {
            return;
        }

        var w = Width;
        var h = Height;
        var x0 = ((c0.X / c0.W) * 0.5f + 0.5f) * w;
        var y0 = (0.5f - ((c0.Y / c0.W) * 0.5f)) * h;
        var z0 = c0.Z / c0.W;
        var x1 = ((c1.X / c1.W) * 0.5f + 0.5f) * w;
        var y1 = (0.5f - ((c1.Y / c1.W) * 0.5f)) * h;
        var z1 = c1.Z / c1.W;
        var x2 = ((c2.X / c2.W) * 0.5f + 0.5f) * w;
        var y2 = (0.5f - ((c2.Y / c2.W) * 0.5f)) * h;
        var z2 = c2.Z / c2.W;

        var area = ((x1 - x0) * (y2 - y0)) - ((x2 - x0) * (y1 - y0));
        if (MathF.Abs(area) < 1e-7f)
        {
            return;
        }

        if (area < 0)
        {
            (x1, x2) = (x2, x1);
            (y1, y2) = (y2, y1);
            (z1, z2) = (z2, z1);
            (col1, col2) = (col2, col1);
            area = -area;
        }

        var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(x0, MathF.Min(x1, x2))));
        var maxX = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(x0, MathF.Max(x1, x2))));
        var minY = Math.Max(0, (int)MathF.Floor(MathF.Min(y0, MathF.Min(y1, y2))));
        var maxY = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(y0, MathF.Max(y1, y2))));
        if (minX > maxX || minY > maxY)
        {
            return;
        }

        TrianglesDrawn++;
        var inv = 1 / area;
        var dx0 = -(y2 - y1);
        var dx1 = -(y0 - y2);
        var dx2 = -(y1 - y0);
        col0 = Vector3.Clamp(col0, Vector3.Zero, Vector3.One) * 255;
        col1 = Vector3.Clamp(col1, Vector3.Zero, Vector3.One) * 255;
        col2 = Vector3.Clamp(col2, Vector3.Zero, Vector3.One) * 255;
        var pixels = Pixels;
        var depth = _depth;

        for (var y = minY; y <= maxY; y++)
        {
            var py = y + 0.5f;
            var px = minX + 0.5f;
            var e0 = ((x2 - x1) * (py - y1)) - ((y2 - y1) * (px - x1));
            var e1 = ((x0 - x2) * (py - y2)) - ((y0 - y2) * (px - x2));
            var e2 = ((x1 - x0) * (py - y0)) - ((y1 - y0) * (px - x0));
            var row = y * w;
            var inside = false;
            for (var x = minX; x <= maxX; x++, e0 += dx0, e1 += dx1, e2 += dx2)
            {
                if (e0 < 0 || e1 < 0 || e2 < 0)
                {
                    if (inside)
                    {
                        break;
                    }

                    continue;
                }

                inside = true;
                var b0 = e0 * inv;
                var b1 = e1 * inv;
                var b2 = e2 * inv;
                var z = (b0 * z0) + (b1 * z1) + (b2 * z2);
                var index = row + x;
                if (z >= depth[index] || z > 1)
                {
                    continue;
                }

                depth[index] = z;
                var r = (int)((b0 * col0.X) + (b1 * col1.X) + (b2 * col2.X));
                var g = (int)((b0 * col0.Y) + (b1 * col1.Y) + (b2 * col2.Y));
                var bl = (int)((b0 * col0.Z) + (b1 * col1.Z) + (b2 * col2.Z));
                pixels[index] = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | bl;
            }
        }
    }

    // ---------------- Glühen ----------------

    private void DrawGlows()
    {
        var lights = _frame.Lights;
        foreach (var lamp in _frame.Car.Lamps)
        {
            var level = lights.Level(lamp.Kind, lamp.Position.X);
            if (level <= 0)
            {
                continue;
            }

            var clip = Vector4.Transform(new Vector4(lamp.Position, 1), _viewProj);
            if (clip.W <= Near || clip.Z < 0)
            {
                continue;
            }

            var sx = ((clip.X / clip.W) * 0.5f + 0.5f) * Width;
            var sy = (0.5f - ((clip.Y / clip.W) * 0.5f)) * Height;
            var depth = clip.Z / clip.W;
            var cx = (int)sx;
            var cy = (int)sy;
            if (cx < 0 || cy < 0 || cx >= Width || cy >= Height)
            {
                continue;
            }

            // Verdeckt? Tiefe am Mittelpunkt vergleichen (kleine Toleranz).
            var occluded = 0;
            for (var oy = -1; oy <= 1; oy++)
            {
                for (var ox = -1; ox <= 1; ox++)
                {
                    var px = Math.Clamp(cx + (ox * 2), 0, Width - 1);
                    var py = Math.Clamp(cy + (oy * 2), 0, Height - 1);
                    if (_depth[(py * Width) + px] < depth - 0.00012f)
                    {
                        occluded++;
                    }
                }
            }

            var visible = 1 - (occluded / 9f);
            if (visible <= 0.05f)
            {
                continue;
            }

            var toCam = Vector3.Normalize(_camera - lamp.Position);
            var facing = Math.Max(Vector3.Dot(lamp.Normal, toCam), 0);
            var strength = lamp.Kind is LampKind.LowBeam or LampKind.HighBeam or LampKind.Fog
                ? 0.12f + (0.88f * facing * facing)
                : 0.3f + (0.7f * facing);
            var radius = Math.Min(lamp.Size * _focal / clip.W, Height * 0.45f);
            if (radius < 1.5f)
            {
                continue;
            }

            var color = LampGlowColor(lamp.Kind) * (strength * visible * level);
            Splat(sx, sy, radius, color);
        }
    }

    private static Vector3 LampGlowColor(LampKind kind) => kind switch
    {
        LampKind.LowBeam => new Vector3(1.0f, 0.95f, 0.85f),
        LampKind.HighBeam => new Vector3(0.9f, 0.95f, 1.0f),
        LampKind.AngelEye => new Vector3(0.65f, 0.80f, 1.0f),
        LampKind.IndicatorLeft or LampKind.IndicatorRight => new Vector3(1.0f, 0.55f, 0.05f),
        LampKind.Tail => new Vector3(0.9f, 0.05f, 0.04f),
        LampKind.Brake => new Vector3(1.0f, 0.10f, 0.06f),
        LampKind.Fog => new Vector3(1.0f, 0.95f, 0.8f),
        _ => new Vector3(1, 1, 1),
    };

    private void Splat(float sx, float sy, float radius, Vector3 color)
    {
        var minX = Math.Max(0, (int)(sx - radius));
        var maxX = Math.Min(Width - 1, (int)(sx + radius));
        var minY = Math.Max(0, (int)(sy - radius));
        var maxY = Math.Min(Height - 1, (int)(sy + radius));
        var inv = 1 / radius;
        for (var y = minY; y <= maxY; y++)
        {
            var dy = (y + 0.5f - sy) * inv;
            for (var x = minX; x <= maxX; x++)
            {
                var dx = (x + 0.5f - sx) * inv;
                var d2 = (dx * dx) + (dy * dy);
                if (d2 >= 1)
                {
                    continue;
                }

                var d = MathF.Sqrt(d2);
                var falloff = MathF.Pow(1 - d, 2.4f);
                var core = d < 0.16f ? (1 - (d / 0.16f)) * 0.9f : 0;
                var add = (color * falloff * 255) + (new Vector3(255, 255, 255) * core * MathF.Min(color.Length(), 1));
                var index = (y * Width) + x;
                var p = Pixels[index];
                var r = Math.Min(255, ((p >> 16) & 0xFF) + (int)add.X);
                var g = Math.Min(255, ((p >> 8) & 0xFF) + (int)add.Y);
                var b = Math.Min(255, (p & 0xFF) + (int)add.Z);
                Pixels[index] = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
            }
        }
    }

    // ---------------- Hilfen ----------------

    private static int Pack(Vector3 c)
    {
        c = Vector3.Clamp(c, Vector3.Zero, Vector3.One) * 255;
        return unchecked((int)0xFF000000) | ((int)c.X << 16) | ((int)c.Y << 8) | (int)c.Z;
    }

    internal static float SmoothStep(float a, float b, float x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - (2 * t));
    }

    private SceneEnvironment Environment(CarScene scene, Model3D car)
    {
        if (!_environments.TryGetValue((scene, car), out var env))
        {
            // Alte Umgebungen anderer Modelle verwerfen (Speicher).
            foreach (var key in _environments.Keys.Where(k => k.Item1 == scene).ToList())
            {
                _environments.Remove(key);
            }

            env = SceneEnvironment.Build(scene, car);
            _environments[(scene, car)] = env;
        }

        return env;
    }

    /// <summary>Licht und Himmel einer Szene.</summary>
    private sealed class SceneLight
    {
        public required (Vector3 Dir, Vector3 Color)[] Lights { get; init; }

        public required Vector3 AmbientSky { get; init; }

        public required Vector3 AmbientGround { get; init; }

        public required float GroundAmbient { get; init; }

        public required Vector3 Horizon { get; init; }

        public required Func<float, Vector3> Sky { get; init; }

        public required Func<Vector3, Vector3> Environment { get; init; }

        private static readonly SceneLight Studio = new()
        {
            Lights =
            [
                (Vector3.Normalize(new Vector3(0.55f, 0.85f, 0.6f)), new Vector3(1.0f, 0.97f, 0.92f) * 0.85f),
                (Vector3.Normalize(new Vector3(-0.7f, 0.45f, -0.45f)), new Vector3(0.55f, 0.65f, 0.9f) * 0.38f),
            ],
            AmbientSky = new Vector3(0.24f, 0.26f, 0.31f),
            AmbientGround = new Vector3(0.06f, 0.06f, 0.07f),
            GroundAmbient = 1f,
            Horizon = new Vector3(0.085f, 0.095f, 0.12f),
            Sky = e => Vector3.Lerp(new Vector3(0.085f, 0.095f, 0.12f), new Vector3(0.035f, 0.04f, 0.055f), SmoothStep(0, 0.6f, e)),
            Environment = r =>
            {
                if (r.Y < 0)
                {
                    return new Vector3(0.05f, 0.05f, 0.06f);
                }

                var c = new Vector3(0.08f, 0.09f, 0.11f);
                var box = SmoothStep(0.42f, 0.58f, r.Y) * (1 - SmoothStep(0.80f, 0.93f, r.Y)) * (1 - SmoothStep(0.30f, 0.55f, MathF.Abs(r.X)));
                c += new Vector3(0.75f, 0.76f, 0.8f) * box;

                if (r.Y < 0.12f)
                {
                    c += new Vector3(0.22f, 0.24f, 0.30f) * (1 - (r.Y / 0.12f));
                }

                return c;
            },
        };

        private static readonly SceneLight Dusk = new()
        {
            Lights =
            [
                (Vector3.Normalize(new Vector3(-0.45f, 0.28f, -0.85f)), new Vector3(1.0f, 0.62f, 0.42f) * 0.8f),
                (Vector3.Normalize(new Vector3(0.3f, 0.9f, 0.3f)), new Vector3(0.35f, 0.42f, 0.62f) * 0.4f),
            ],
            AmbientSky = new Vector3(0.22f, 0.24f, 0.34f),
            AmbientGround = new Vector3(0.05f, 0.05f, 0.05f),
            GroundAmbient = 0.62f,
            Horizon = new Vector3(0.62f, 0.44f, 0.40f),
            Sky = e => e < 0
                ? new Vector3(0.06f, 0.07f, 0.06f)
                : e < 0.16f
                    ? Vector3.Lerp(new Vector3(0.80f, 0.52f, 0.38f), new Vector3(0.38f, 0.33f, 0.46f), e / 0.16f)
                    : Vector3.Lerp(new Vector3(0.38f, 0.33f, 0.46f), new Vector3(0.08f, 0.12f, 0.26f), SmoothStep(0.16f, 0.75f, e)),
            Environment = r => r.Y < 0
                ? new Vector3(0.07f, 0.07f, 0.08f)
                : r.Y < 0.16f
                    ? Vector3.Lerp(new Vector3(0.95f, 0.58f, 0.40f), new Vector3(0.40f, 0.36f, 0.50f), r.Y / 0.16f)
                    : Vector3.Lerp(new Vector3(0.40f, 0.36f, 0.50f), new Vector3(0.10f, 0.14f, 0.30f), SmoothStep(0.16f, 0.8f, r.Y)),
        };

        private static readonly SceneLight Workshop = new()
        {
            Lights =
            [
                (Vector3.Normalize(new Vector3(0.15f, 1f, 0.25f)), new Vector3(0.95f, 0.97f, 1.0f) * 0.75f),
                (Vector3.Normalize(new Vector3(-0.6f, 0.5f, 0.6f)), new Vector3(0.6f, 0.68f, 0.85f) * 0.32f),
            ],
            AmbientSky = new Vector3(0.20f, 0.21f, 0.24f),
            AmbientGround = new Vector3(0.08f, 0.08f, 0.09f),
            GroundAmbient = 0.9f,
            Horizon = new Vector3(0.11f, 0.115f, 0.13f),
            Sky = e => Vector3.Lerp(new Vector3(0.12f, 0.125f, 0.14f), new Vector3(0.06f, 0.065f, 0.075f), SmoothStep(0, 0.7f, e)),
            Environment = r =>
            {
                if (r.Y < 0)
                {
                    return new Vector3(0.10f, 0.10f, 0.11f);
                }

                var c = new Vector3(0.10f, 0.11f, 0.12f);
                if (r.Y > 0.55f && MathF.Abs((r.Z * 2.5f) - MathF.Round(r.Z * 2.5f)) < 0.14f)
                {
                    c += new Vector3(1.0f, 1.0f, 1.05f);
                }

                return c;
            },
        };

        public static SceneLight For(CarScene scene) => scene switch
        {
            CarScene.Road => Dusk,
            CarScene.Dyno => Workshop,
            _ => Studio,
        };
    }
}
