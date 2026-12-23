using System.Numerics;

namespace TrackCore.App.Rendering;

/// <summary>
/// Kleiner Software-Rasterizer (Z-Puffer, Gouraud-Schattierung, Umgebungsspiegelung, Leuchten-Glühen).
/// Läuft ohne Grafikkarte und ohne zusätzliche Bibliothek – auch im Headless-Test.
/// Ausgabe: BGRA-Pixel (32 Bit, deckend).
/// <para>
/// Ablauf je Bild: (1) Eckpunkte aller Bauteile parallel transformieren und schattieren, Dreiecke
/// aufsetzen; (2) das Bild in waagrechte Streifen teilen und die Streifen parallel rastern
/// (jeder Streifen gehört genau einem Kern – kein Sperren, gleiches Ergebnis wie einfädig);
/// (3) Leuchten-Glühen ebenfalls je Streifen. Ein Bild kann abgebrochen werden.
/// </para>
/// </summary>
public sealed class SoftwareRenderer
{
    private const float Near = 0.12f;
    private const float Far = 700f;
    private const int MinBandRows = 12;

    private readonly Dictionary<(CarScene, Model3D), SceneEnvironment> _environments = [];
    private const int ChunkTriangles = 2048;
    private const int ChunkVertices = 4096;

    private readonly List<PartJob> _jobs = [];
    private readonly List<TriangleChunk> _chunks = [];
    private readonly List<(PartJob Job, int From, int To)> _vertexChunks = [];
    private int _chunkCount;
    private readonly List<GlowSplat> _splats = [];
    private int _jobCount;
    private float[] _depth = [];
    private byte[] _mirrorMask = [];
    private bool _hasMirror;
    private int _mirrorFrom;
    private (int[] Pixels, float[] Depth, int Width, int Height)? _spare;

    private RenderFrame _frame = null!;
    private SceneLight _light = SceneLight.For(CarScene.Showroom);
    private Vector3 _camera;
    private Matrix4x4 _viewProj;
    private Vector3 _bgForward;
    private Vector3 _bgUp;
    private float _bgTanHalf;
    private float _focal;

    public int Width { get; private set; }

    public int Height { get; private set; }

    /// <summary>Bild als BGRA (Byte 0 = Blau), Zeile für Zeile.</summary>
    public int[] Pixels { get; private set; } = [];

    /// <summary>Gezeichnete Dreiecke im letzten Bild (für Tests).</summary>
    public int TrianglesDrawn { get; private set; }

    /// <summary>Rechenzeit des letzten fertigen Bilds in Millisekunden.</summary>
    public double LastRenderMilliseconds { get; private set; }

    /// <summary>Zeit für Aufbereiten und Rastern im letzten Bild (Diagnose).</summary>
    internal (double Prepare, double Raster) LastStageMilliseconds { get; private set; }

    /// <summary>
    /// Wie viele Kerne höchstens mitrechnen. Standard: alle bis auf einen – der bleibt für
    /// UI-Thread und Compositor frei, damit die Oberfläche auch beim Rendern flüssig bleibt.
    /// </summary>
    public int MaxThreads { get; set; } = System.Environment.ProcessorCount > 2 ? System.Environment.ProcessorCount - 1 : System.Environment.ProcessorCount;

    public void Render(RenderFrame frame, int width, int height) => TryRender(frame, width, height, CancellationToken.None);

    /// <summary>Ein Bild rendern. <c>false</c>, wenn es abgebrochen wurde (Pixel sind dann unvollständig).</summary>
    public bool TryRender(RenderFrame frame, int width, int height, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        width = Math.Max(width, 8);
        height = Math.Max(height, 8);
        if (width != Width || height != Height)
        {
            Resize(width, height);
        }

        _frame = frame;
        _light = SceneLight.For(frame.Scene);

        var cam = frame.Camera;
        _camera = cam.Position;
        var shake = frame.Scene == CarScene.Road ? Math.Min(frame.SpeedMps / 60f, 1f) * 0.012f : 0;
        var target = cam.Target + new Vector3(0, MathF.Sin(frame.Time * 23f) * shake, 0);
        var fov = cam.FieldOfView * (1 + (frame.Scene == CarScene.Road ? Math.Min(frame.SpeedMps / 70f, 1f) * 0.12f : 0));
        var view = Matrix4x4.CreateLookAt(_camera, target, Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, width / (float)height, Near, Far);
        _viewProj = view * proj;
        _focal = height / (2 * MathF.Tan(fov / 2));
        _bgForward = -new Vector3(view.M13, view.M23, view.M33);
        _bgUp = new Vector3(view.M12, view.M22, view.M32);
        _bgTanHalf = MathF.Tan(fov / 2);

        // (1) Bauteile sammeln und parallel aufbereiten.
        _jobCount = 0;
        var env = Environment(frame.Scene, frame.Car);

        // Reihenfolge: Fahrzeug, dann sein Spiegelbild im glänzenden Boden, dann die Umgebung. Das
        // Spiegelbild liegt „unter“ dem Boden: Was das Fahrzeug verdeckt, fällt schon beim Tiefentest
        // weg, der Boden mischt sich danach darüber. Die Kopie übernimmt die Farben des echten
        // Fahrzeugs (keine zweite Schattierung) und zeigt nur Vorderseiten.
        _hasMirror = env.Reflective;
        var carFrom = _jobCount;
        foreach (var part in frame.Car.Parts)
        {
            if (frame.Scene == CarScene.Dyno && part.GroundLit)
            {
                continue;
            }

            AddJob(part, EnvMotion.None, 0, part.Pivot, part.SpinAxis);
        }

        _mirrorFrom = _jobCount;
        if (_hasMirror)
        {
            for (int c = carFrom, end = _jobCount; c < end; c++)
            {
                var source = _jobs[c];
                if (!source.Part.GroundLit)
                {
                    AddJob(source.Part, EnvMotion.None, 0, source.Part.Pivot, source.Part.SpinAxis);
                    _jobs[_jobCount - 1].Source = source;
                }
            }
        }

        foreach (var item in env.Parts)
        {
            AddJob(item.Part, item.Motion, item.Period, item.Pivot, item.Axis);
        }

        var options = new ParallelOptions { MaxDegreeOfParallelism = MaxThreads, CancellationToken = cancel };
        try
        {
            // Große Bauteile (Karosserie, Boden) in Stücke teilen, damit alle Kerne gleich viel tun.
            BuildChunks();
            Parallel.For(0, _vertexChunks.Count, options, i =>
            {
                var (job, from, to) = _vertexChunks[i];
                ShadeVertices(job, from, to);
            });
            Parallel.For(0, _chunkCount, options, i => SetupTriangles(_chunks[i]));
            var prepared = System.Diagnostics.Stopwatch.GetTimestamp();
            var drawn = 0;
            for (var i = 0; i < _chunkCount; i++)
            {
                drawn += _chunks[i].TriCount;
            }

            TrianglesDrawn = drawn;

            // (2) Streifen parallel rastern.
            var bands = BandCount(height);
            Parallel.For(0, bands, options, b =>
            {
                var (y0, y1) = BandRows(b, bands, height);
                RasterBand(y0, y1, cancel);
            });

            // (3) Glühen der Leuchten (Verdeckung braucht den fertigen Z-Puffer).
            var rastered = System.Diagnostics.Stopwatch.GetTimestamp();
            LastStageMilliseconds = (
                System.Diagnostics.Stopwatch.GetElapsedTime(started, prepared).TotalMilliseconds,
                System.Diagnostics.Stopwatch.GetElapsedTime(prepared, rastered).TotalMilliseconds);
            CollectGlows();
            if (_splats.Count > 0)
            {
                Parallel.For(0, bands, options, b =>
                {
                    var (y0, y1) = BandRows(b, bands, height);
                    foreach (var splat in _splats)
                    {
                        Splat(splat, y0, y1);
                    }
                });
            }
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        LastRenderMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return true;
    }

    private void Resize(int width, int height)
    {
        // Zwei Größen im Wechsel (bewegt/ruhend) ohne neue Puffer.
        if (_spare is { } spare && spare.Width == width && spare.Height == height)
        {
            _spare = Width > 0 ? (Pixels, _depth, Width, Height) : null;
            Pixels = spare.Pixels;
            _depth = spare.Depth;
        }
        else
        {
            _spare = Width > 0 ? (Pixels, _depth, Width, Height) : _spare;
            Pixels = new int[width * height];
            _depth = new float[width * height];
        }

        if (_mirrorMask.Length < width * height)
        {
            _mirrorMask = new byte[width * height];
        }

        Width = width;
        Height = height;
    }

    private int BandCount(int height) =>
        Math.Clamp(height / MinBandRows, 1, Math.Max(1, MaxThreads * 4));

    private static (int Y0, int Y1) BandRows(int band, int bands, int height) =>
        (band * height / bands, ((band + 1) * height / bands) - 1);

    private void AddJob(MeshPart part, EnvMotion motion, float period, Vector3 pivot, Vector3 axis)
    {
        if (_jobCount == _jobs.Count)
        {
            _jobs.Add(new PartJob());
        }

        var job = _jobs[_jobCount++];
        job.Source = null;
        job.Part = part;
        job.Motion = motion;
        job.Period = period;
        job.Pivot = pivot;
        job.Axis = axis;
    }

    private void BuildChunks()
    {
        _vertexChunks.Clear();
        _chunkCount = 0;
        for (var j = 0; j < _jobCount; j++)
        {
            var job = _jobs[j];
            var part = job.Part;
            var vertices = part.Positions.Length;
            job.Ensure(vertices);
            PrepareMotion(job);
            for (var from = 0; from < vertices; from += ChunkVertices)
            {
                _vertexChunks.Add((job, from, Math.Min(vertices, from + ChunkVertices)));
            }

            var triangles = part.Indices.Length / 3;
            for (var from = 0; from < triangles; from += ChunkTriangles)
            {
                if (_chunkCount == _chunks.Count)
                {
                    _chunks.Add(new TriangleChunk());
                }

                var chunk = _chunks[_chunkCount++];
                chunk.Reset(job, from, Math.Min(triangles, from + ChunkTriangles));
                chunk.JobIndex = j;
            }
        }
    }

    // ---------------- Hintergrund ----------------

    private void DrawBackgroundRows(int y0, int y1)
    {
        // Blickrichtung je Zeile → Höhenwinkel → Himmels-/Raumfarbe.
        for (var y = y0; y <= y1; y++)
        {
            var ndc = 1 - (2 * (y + 0.5f) / Height);
            var dir = Vector3.Normalize(_bgForward + (_bgUp * ndc * _bgTanHalf));
            var color = Pack(_light.Sky(dir.Y));
            Array.Fill(Pixels, color, y * Width, Width);
            Array.Fill(_depth, float.MaxValue, y * Width, Width);
            if (_hasMirror)
            {
                Array.Clear(_mirrorMask, y * Width, Width);
            }
        }
    }

    // ---------------- Teile ----------------

    /// <summary>Bewegung des Bauteils in diesem Bild (Rad, Rolle, Lüfter, Straße).</summary>
    private void PrepareMotion(PartJob job)
    {
        var part = job.Part;
        job.Transform = Matrix4x4.Identity;
        job.Translate = Vector3.Zero;
        job.Spinning = false;
        switch (job.Motion)
        {
            case EnvMotion.Scroll:
                job.Translate = new Vector3(0, 0, -(_frame.Distance % job.Period));
                break;
            case EnvMotion.Roller:
                job.Transform = Rotation(job.Axis, -_frame.RollerAngle, job.Pivot);
                job.Spinning = true;
                break;
            case EnvMotion.Fan:
                job.Transform = Rotation(job.Axis, _frame.Time * Math.Min(_frame.SpeedMps, 30f) * 0.9f, job.Pivot);
                job.Spinning = true;
                break;
            default:
                if (part.Wheel >= 0)
                {
                    var angle = part.Wheel < 2 ? _frame.FrontWheelAngle : _frame.RearWheelAngle;
                    job.Transform = Rotation(job.Axis, angle, job.Pivot);
                    job.Spinning = true;
                }

                break;
        }

        job.LampLevel = part.Lamp != LampKind.None ? _frame.Lights.Level(part.Lamp, part.Pivot.X) : 0;
    }

    private void ShadeVertices(PartJob job, int from, int to)
    {
        var part = job.Part;
        var clip = job.Clip;
        var world = job.World;
        var frontColors = job.Front;
        var backColors = job.Back;
        var transform = job.Transform;
        var translate = job.Translate;
        var spinning = job.Spinning;
        var lampLevel = job.LampLevel;
        var colors = part.Colors;
        if (job.Source is not null)
        {
            // Spiegelbild: nur Lage (an y = 0 gespiegelt), Farben kommen vom echten Bauteil.
            for (var i = from; i < to; i++)
            {
                var p = part.Positions[i];
                if (spinning)
                {
                    p = Vector3.Transform(p, transform);
                }

                p += translate;
                p.Y = -p.Y;
                world[i] = p;
                clip[i] = Vector4.Transform(new Vector4(p, 1), _viewProj);
            }

            return;
        }

        for (var i = from; i < to; i++)
        {
            var p = part.Positions[i];
            var n = part.Normals[i];
            if (spinning)
            {
                p = Vector3.Transform(p, transform);
                n = Vector3.TransformNormal(n, transform);
            }

            p += translate;
            world[i] = p;
            clip[i] = Vector4.Transform(new Vector4(p, 1), _viewProj);
            var albedo = colors is null ? part.Color : colors[i];
            if (part.GroundLit)
            {
                var g = Fog(Ground(albedo, p), p);
                frontColors[i] = g;
                backColors[i] = g;
                continue;
            }

            if (part.Unlit)
            {
                var u = Fog(albedo, p);
                frontColors[i] = u;
                backColors[i] = u;
                continue;
            }

            var front = Shade(part, albedo, p, n);
            var back = ShadeBack(albedo, -n);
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

            frontColors[i] = Fog(front, p);
            backColors[i] = Fog(back, p);
        }
    }

    private void SetupTriangles(TriangleChunk chunk)
    {
        var job = chunk.Job;
        var indices = job.Part.Indices;
        var oneSided = job.Motion == EnvMotion.OneSided;
        Span<ClipVertex> polyIn = stackalloc ClipVertex[3];
        Span<ClipVertex> polyOut = stackalloc ClipVertex[4];
        for (var t = chunk.From * 3; t < chunk.To * 3; t += 3)
        {
            SetupTriangle(chunk, indices[t], indices[t + 1], indices[t + 2], oneSided, polyIn, polyOut);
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

    /// <summary>
    /// Rückseite (Innenflächen, die durch Scheiben/Radhäuser sichtbar sind): nur Umgebungs- und
    /// Streulicht, ohne Glanz – spart den teuren Teil der Schattierung für die Hälfte der Flächen.
    /// </summary>
    private Vector3 ShadeBack(Vector3 albedo, Vector3 n)
    {
        var hemi = (n.Y * 0.5f) + 0.5f;
        var light = Vector3.Lerp(_light.AmbientGround, _light.AmbientSky, hemi);
        foreach (var (dir, color) in _light.Lights)
        {
            var d = Vector3.Dot(n, dir);
            if (d > 0)
            {
                light += color * d;
            }
        }

        return albedo * light;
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

    /// <summary>Aufgesetztes Dreieck in Bildkoordinaten (Farben 0…255, Umlauf positiv).</summary>
    private struct ScreenTriangle
    {
        public float X0, Y0, Z0, X1, Y1, Z1, X2, Y2, Z2;
        public Vector3 C0, C1, C2;
        public float Inv;
        public int MinX, MaxX, MinY, MaxY;

        /// <summary>
        /// 0 = normal (auch das Fahrzeug, das vor dem Spiegelbild gezeichnet wird), 1 = Spiegelbild,
        /// 2 = spiegelnder Boden (mischt mit dem Spiegelbild), 3 = Umgebung (verdeckt das Spiegelbild).
        /// </summary>
        public byte Mode;
        public float Blend;
    }

    private void SetupTriangle(TriangleChunk chunk, int a, int b, int c, bool oneSided, Span<ClipVertex> polyIn, Span<ClipVertex> polyOut)
    {
        var job = chunk.Job;
        var clip = job.Clip;
        var ca = clip[a];
        var cb = clip[b];
        var cc = clip[c];

        // Grobe Sichtprüfung (alle drei Punkte außerhalb derselben Seite).
        if ((ca.X > ca.W && cb.X > cb.W && cc.X > cc.W) || (ca.X < -ca.W && cb.X < -cb.W && cc.X < -cc.W)
            || (ca.Y > ca.W && cb.Y > cb.W && cc.Y > cc.W) || (ca.Y < -ca.W && cb.Y < -cb.W && cc.Y < -cc.W))
        {
            return;
        }

        var world = job.World;
        var wa = world[a];
        var n = Vector3.Cross(world[b] - wa, world[c] - wa);
        var facing = Vector3.Dot(n, _camera - wa) >= 0;
        if (oneSided && !facing)
        {
            return;
        }

        // Spiegelbild: Umlaufsinn ist durch die Spiegelung umgekehrt; Rückseiten entfallen.
        var source = job.Source ?? job;
        if (job.Source is not null)
        {
            facing = !facing;
            if (!facing)
            {
                return;
            }
        }

        var colors = facing ? source.Front : source.Back;
        var inA = ca.Z >= 0;
        var inB = cb.Z >= 0;
        var inC = cc.Z >= 0;
        if (inA && inB && inC)
        {
            AddScreenTriangle(chunk, ca, colors[a], cb, colors[b], cc, colors[c]);
            return;
        }

        if (!inA && !inB && !inC)
        {
            return;
        }

        // An der Nahebene abschneiden (Sutherland-Hodgman, eine Ebene).
        polyIn[0] = new ClipVertex { Clip = ca, Color = colors[a] };
        polyIn[1] = new ClipVertex { Clip = cb, Color = colors[b] };
        polyIn[2] = new ClipVertex { Clip = cc, Color = colors[c] };
        var outCount = 0;
        for (var i = 0; i < 3; i++)
        {
            var cur = polyIn[i];
            var next = polyIn[(i + 1) % 3];
            var curIn = cur.Clip.Z >= 0;
            var nextIn = next.Clip.Z >= 0;
            if (curIn)
            {
                polyOut[outCount++] = cur;
            }

            if (curIn != nextIn)
            {
                var t = cur.Clip.Z / (cur.Clip.Z - next.Clip.Z);
                polyOut[outCount++] = new ClipVertex
                {
                    Clip = Vector4.Lerp(cur.Clip, next.Clip, t),
                    Color = Vector3.Lerp(cur.Color, next.Color, t),
                };
            }
        }

        for (var i = 1; i + 1 < outCount; i++)
        {
            AddScreenTriangle(chunk, polyOut[0].Clip, polyOut[0].Color, polyOut[i].Clip, polyOut[i].Color, polyOut[i + 1].Clip, polyOut[i + 1].Color);
        }
    }

    private void AddScreenTriangle(TriangleChunk chunk, Vector4 c0, Vector3 col0, Vector4 c1, Vector3 col1, Vector4 c2, Vector3 col2)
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

        ref var tri = ref chunk.Next();
        tri.X0 = x0;
        tri.Y0 = y0;
        tri.Z0 = z0;
        tri.X1 = x1;
        tri.Y1 = y1;
        tri.Z1 = z1;
        tri.X2 = x2;
        tri.Y2 = y2;
        tri.Z2 = z2;
        tri.C0 = Vector3.Clamp(col0, Vector3.Zero, Vector3.One) * 255;
        tri.C1 = Vector3.Clamp(col1, Vector3.Zero, Vector3.One) * 255;
        tri.C2 = Vector3.Clamp(col2, Vector3.Zero, Vector3.One) * 255;
        tri.Inv = 1 / area;
        tri.MinX = minX;
        tri.MaxX = maxX;
        tri.MinY = minY;
        tri.MaxY = maxY;
        var reflectivity = chunk.Job.Part.Reflectivity;
        tri.Mode = !_hasMirror || chunk.JobIndex < _mirrorFrom ? (byte)0
            : chunk.Job.Source is not null ? (byte)1
            : reflectivity > 0 ? (byte)2 : (byte)3;
        tri.Blend = reflectivity;
    }

    private void RasterBand(int y0, int y1, CancellationToken cancel)
    {
        DrawBackgroundRows(y0, y1);
        for (var j = 0; j < _chunkCount; j++)
        {
            if (cancel.IsCancellationRequested)
            {
                return;
            }

            var chunk = _chunks[j];
            var tris = chunk.Tris;
            for (var t = 0; t < chunk.TriCount; t++)
            {
                ref readonly var tri = ref tris[t];
                if (tri.MaxY < y0 || tri.MinY > y1)
                {
                    continue;
                }

                if (tri.Mode != 0)
                {
                    RasterMirrored(in tri, Math.Max(tri.MinY, y0), Math.Min(tri.MaxY, y1));
                }
                else
                {
                    Raster(in tri, Math.Max(tri.MinY, y0), Math.Min(tri.MaxY, y1));
                }
            }
        }
    }

    private void Raster(in ScreenTriangle tri, int fromY, int toY)
    {
        var w = Width;
        var x0 = tri.X0;
        var y0 = tri.Y0;
        var x1 = tri.X1;
        var y1 = tri.Y1;
        var x2 = tri.X2;
        var y2 = tri.Y2;
        var z0 = tri.Z0;
        var z1 = tri.Z1;
        var z2 = tri.Z2;
        var col0 = tri.C0;
        var col1 = tri.C1;
        var col2 = tri.C2;
        var inv = tri.Inv;
        var minX = tri.MinX;
        var maxX = tri.MaxX;
        var dx0 = -(y2 - y1);
        var dx1 = -(y0 - y2);
        var dx2 = -(y1 - y0);
        var pixels = Pixels;
        var depth = _depth;

        for (var y = fromY; y <= toY; y++)
        {
            var py = y + 0.5f;
            var px = minX + 0.5f;
            var e0 = ((x2 - x1) * (py - y1)) - ((y2 - y1) * (px - x1));
            var e1 = ((x0 - x2) * (py - y2)) - ((y0 - y2) * (px - x2));
            var e2 = ((x1 - x0) * (py - y0)) - ((y1 - y0) * (px - x0));

            // Spanne der Zeile direkt aus den Kantenfunktionen (großzügig gerundet), statt das
            // ganze Rechteck abzulaufen.
            var start = minX;
            var end = maxX;
            if (!Span(e0, dx0, minX, ref start, ref end) || !Span(e1, dx1, minX, ref start, ref end) || !Span(e2, dx2, minX, ref start, ref end))
            {
                continue;
            }

            var skip = start - minX;
            e0 += dx0 * skip;
            e1 += dx1 * skip;
            e2 += dx2 * skip;
            var row = y * w;
            var inside = false;
            for (var x = start; x <= end; x++, e0 += dx0, e1 += dx1, e2 += dx2)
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

    /// <summary>
    /// Rastern mit Spiegelbild: Pixel des Spiegelbilds sind markiert. Echte Flächen ersetzen sie ohne
    /// Tiefenvergleich (das Spiegelbild liegt „unter“ dem Boden), der glänzende Boden mischt sich darüber.
    /// </summary>
    private void RasterMirrored(in ScreenTriangle tri, int fromY, int toY)
    {
        var w = Width;
        var x0 = tri.X0;
        var y0 = tri.Y0;
        var x1 = tri.X1;
        var y1 = tri.Y1;
        var x2 = tri.X2;
        var y2 = tri.Y2;
        var inv = tri.Inv;
        var minX = tri.MinX;
        var maxX = tri.MaxX;
        var dx0 = -(y2 - y1);
        var dx1 = -(y0 - y2);
        var dx2 = -(y1 - y0);
        var pixels = Pixels;
        var depth = _depth;
        var mask = _mirrorMask;
        var mode = tri.Mode;
        var keep = tri.Blend;
        var take = 1 - keep;

        for (var y = fromY; y <= toY; y++)
        {
            var py = y + 0.5f;
            var px = minX + 0.5f;
            var e0 = ((x2 - x1) * (py - y1)) - ((y2 - y1) * (px - x1));
            var e1 = ((x0 - x2) * (py - y2)) - ((y0 - y2) * (px - x2));
            var e2 = ((x1 - x0) * (py - y0)) - ((y1 - y0) * (px - x0));
            var start = minX;
            var end = maxX;
            if (!Span(e0, dx0, minX, ref start, ref end) || !Span(e1, dx1, minX, ref start, ref end) || !Span(e2, dx2, minX, ref start, ref end))
            {
                continue;
            }

            var skip = start - minX;
            e0 += dx0 * skip;
            e1 += dx1 * skip;
            e2 += dx2 * skip;
            var row = y * w;
            var inside = false;
            for (var x = start; x <= end; x++, e0 += dx0, e1 += dx1, e2 += dx2)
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
                var z = (b0 * tri.Z0) + (b1 * tri.Z1) + (b2 * tri.Z2);
                var index = row + x;
                var mirrored = mask[index] != 0;
                if (z > 1 || (z >= depth[index] && (mode == 1 || !mirrored)))
                {
                    continue;
                }

                var r = (b0 * tri.C0.X) + (b1 * tri.C1.X) + (b2 * tri.C2.X);
                var g = (b0 * tri.C0.Y) + (b1 * tri.C1.Y) + (b2 * tri.C2.Y);
                var bl = (b0 * tri.C0.Z) + (b1 * tri.C1.Z) + (b2 * tri.C2.Z);
                if (mode == 2 && mirrored)
                {
                    var old = pixels[index];
                    r = (r * take) + (((old >> 16) & 0xFF) * keep);
                    g = (g * take) + (((old >> 8) & 0xFF) * keep);
                    bl = (bl * take) + ((old & 0xFF) * keep);
                }

                depth[index] = z;
                mask[index] = mode == 1 ? (byte)1 : (byte)0;
                pixels[index] = unchecked((int)0xFF000000) | ((int)r << 16) | ((int)g << 8) | (int)bl;
            }
        }
    }

    /// <summary>Schränkt die Spalten ein, in denen <c>e + d·(x − minX) ≥ 0</c> gelten kann.</summary>
    private static bool Span(float e, float d, int minX, ref int start, ref int end)
    {
        if (d > 0)
        {
            if (e < 0)
            {
                start = Math.Max(start, minX + (int)(-e / d) - 1);
            }
        }
        else if (d < 0)
        {
            if (e < 0)
            {
                return false;
            }

            end = Math.Min(end, minX + (int)(e / -d) + 1);
        }
        else if (e < 0)
        {
            return false;
        }

        return start <= end;
    }

    /// <summary>Arbeitsspeicher eines Bauteils (wird über Bilder hinweg wiederverwendet).</summary>
    private sealed class PartJob
    {
        public MeshPart Part = null!;

        /// <summary>Gesetzt: diese Aufgabe ist das Spiegelbild von <see cref="Source"/>.</summary>
        public PartJob? Source;
        public EnvMotion Motion;
        public float Period;
        public Vector3 Pivot;
        public Vector3 Axis;
        public Matrix4x4 Transform;
        public Vector3 Translate;
        public bool Spinning;
        public float LampLevel;
        public Vector4[] Clip = [];
        public Vector3[] World = [];
        public Vector3[] Front = [];
        public Vector3[] Back = [];

        public void Ensure(int vertices)
        {
            if (Clip.Length < vertices)
            {
                Clip = new Vector4[vertices];
                World = new Vector3[vertices];
                Front = new Vector3[vertices];
                Back = new Vector3[vertices];
            }
        }
    }

    /// <summary>Bis zu <see cref="ChunkTriangles"/> Dreiecke eines Bauteils, fertig aufgesetzt.</summary>
    private sealed class TriangleChunk
    {
        public PartJob Job = null!;
        public int JobIndex;
        public int From;
        public int To;
        public ScreenTriangle[] Tris = [];
        public int TriCount;

        public void Reset(PartJob job, int from, int to)
        {
            Job = job;
            From = from;
            To = to;
            TriCount = 0;

            // Nahebene kann aus einem Dreieck zwei machen.
            var needed = to - from + 8;
            if (Tris.Length < needed)
            {
                Tris = new ScreenTriangle[needed + (needed / 4)];
            }
        }

        public ref ScreenTriangle Next()
        {
            if (TriCount == Tris.Length)
            {
                Array.Resize(ref Tris, Tris.Length * 2);
            }

            return ref Tris[TriCount++];
        }
    }

    private readonly record struct GlowSplat(float X, float Y, float Radius, Vector3 Color);

    private void CollectGlows()
    {
        _splats.Clear();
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
            var towards = Vector3.Dot(lamp.Normal, toCam);
            var facing = Math.Max(towards, 0);

            // Zeigt das Glas von der Kamera weg, bleibt kein Schein neben der Karosserie stehen.
            var turned = Math.Clamp((towards + 0.15f) / 0.35f, 0, 1);
            var strength = turned * (lamp.Kind is LampKind.LowBeam or LampKind.HighBeam or LampKind.Fog
                ? 0.12f + (0.88f * facing * facing)
                : 0.3f + (0.7f * facing));
            if (strength <= 0.01f)
            {
                continue;
            }

            var radius = Math.Min(lamp.Size * _focal / clip.W, Height * 0.45f);
            if (radius < 1.5f)
            {
                continue;
            }

            _splats.Add(new GlowSplat(sx, sy, radius, LampGlowColor(lamp.Kind) * (strength * visible * level)));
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

    private void Splat(GlowSplat splat, int bandY0, int bandY1)
    {
        var (sx, sy, radius, color) = splat;
        var minX = Math.Max(0, (int)(sx - radius));
        var maxX = Math.Min(Width - 1, (int)(sx + radius));
        var minY = Math.Max(bandY0, (int)(sy - radius));
        var maxY = Math.Min(bandY1, (int)(sy + radius));
        var inv = 1 / radius;
        var white = MathF.Min(color.Length(), 1) * 255;
        var pixels = Pixels;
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
                var core = d < 0.16f ? (1 - (d / 0.16f)) * 0.9f * white : 0;
                var add = (color * (falloff * 255)) + new Vector3(core);
                var index = (y * Width) + x;
                var p = pixels[index];
                var r = Math.Min(255, ((p >> 16) & 0xFF) + (int)add.X);
                var g = Math.Min(255, ((p >> 8) & 0xFF) + (int)add.Y);
                var b = Math.Min(255, (p & 0xFF) + (int)add.Z);
                pixels[index] = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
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
