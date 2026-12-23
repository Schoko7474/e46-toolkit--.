using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using TrackCore.App.Rendering;
using TrackCore.App.Services;
using TrackCore.Simulator;

namespace TrackCore.App.Controls;

/// <summary>
/// Interaktive 3D-Ansicht des Fahrzeugs: Maus links ziehen = drehen, rechts/mittig ziehen = verschieben,
/// Mausrad = zoomen, Doppelklick = Ansicht zurücksetzen. Räder drehen mit der Geschwindigkeit,
/// Leuchten folgen dem Fahrzeugzustand.
/// <para>
/// Bildtakt: Die Animation läuft im Takt des Bildschirms (<see cref="TopLevel.RequestAnimationFrame"/>),
/// gerendert wird immer im Hintergrund (paralleler Software-Rasterizer), nie auf dem UI-Thread.
/// Höchstens ein Bild ist in Arbeit; ist es fertig, wird es in den zweiten Bildpuffer kopiert und
/// angezeigt (Doppelpuffer). In Bewegung passt sich die Auflösung an die gemessene Renderzeit an
/// (Ziel ≈ 60 Bilder/s); steht alles still, folgt ein scharfes Standbild, das bei der nächsten
/// Bewegung sofort abgebrochen wird. Ohne Änderung wird nichts gerechnet.
/// </para>
/// </summary>
public sealed class CarViewport : Control
{
    public static readonly StyledProperty<BodySnapshot?> SnapshotProperty =
        AvaloniaProperty.Register<CarViewport, BodySnapshot?>(nameof(Snapshot));

    public static readonly StyledProperty<double> SpeedKmhProperty =
        AvaloniaProperty.Register<CarViewport, double>(nameof(SpeedKmh));

    public static readonly StyledProperty<CarScene> SceneProperty =
        AvaloniaProperty.Register<CarViewport, CarScene>(nameof(Scene));

    public static readonly StyledProperty<Model3D?> ModelProperty =
        AvaloniaProperty.Register<CarViewport, Model3D?>(nameof(Model));

    public static readonly StyledProperty<bool> DrivingLightsProperty =
        AvaloniaProperty.Register<CarViewport, bool>(nameof(DrivingLights));

    public static readonly StyledProperty<CarLights?> LightsOverrideProperty =
        AvaloniaProperty.Register<CarViewport, CarLights?>(nameof(LightsOverride));

    /// <summary>
    /// Ist ein Bild schneller fertig, startet das nächste erst mit dem nächsten Bildschirmtakt;
    /// dauert es länger, startet es sofort (kein Warten auf den Takt).
    /// </summary>
    private const double MinFrameSeconds = 1 / 75.0;

    /// <summary>Zielzeit für ein Bild in Bewegung; darüber sinkt die Auflösung.</summary>
    private const double MotionBudgetMs = 12;

    private const double StillQuality = 1.6;
    private const double StillDelaySeconds = 0.25;
    private const double MotionPixelCap = 1_500_000;
    private const double StillPixelCap = 3_200_000;

    private readonly SoftwareRenderer _renderer = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private WriteableBitmap? _bitmap;
    private WriteableBitmap? _backBitmap;
    private WriteableBitmap? _retiredBitmap;
    private OrbitCamera _camera = OrbitCamera.Default(CarScene.Showroom);
    private CarScene _cameraScene = CarScene.Showroom;
    private bool _cameraMoved;
    private Point? _dragStart;
    private bool _panning;
    private bool _attached;
    private bool _frameRequested;
    private double _lastStep;
    private double _lastStart = double.NegativeInfinity;
    private double _idleSince;
    private double _motionScale = 1;
    private float _speed;
    private float _distance;
    private float _frontAngle;
    private float _rearAngle;
    private float _rollerAngle;
    private bool _dirty = true;
    private bool _highQualityDone;
    private bool _rendering;
    private bool _renderingStill;
    private int _generation;
    private Task<bool>? _renderTask;
    private CancellationTokenSource? _stillCancel;
    private RenderFrame? _lastFrame;
    private int _failures;

    static CarViewport()
    {
        FocusableProperty.OverrideDefaultValue<CarViewport>(true);
        ClipToBoundsProperty.OverrideDefaultValue<CarViewport>(true);
    }

    public CarViewport()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    /// <summary>Fahrzeugzustand (Licht, Blinker, Bremse, Tempo). Ohne Zustand: <see cref="SpeedKmh"/> und Fahrlicht.</summary>
    public BodySnapshot? Snapshot
    {
        get => GetValue(SnapshotProperty);
        set => SetValue(SnapshotProperty, value);
    }

    /// <summary>Geschwindigkeit, wenn kein <see cref="Snapshot"/> gesetzt ist (Prüfstand).</summary>
    public double SpeedKmh
    {
        get => GetValue(SpeedKmhProperty);
        set => SetValue(SpeedKmhProperty, value);
    }

    public CarScene Scene
    {
        get => GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    /// <summary>3D-Modell (null = eingebautes E46 Coupé).</summary>
    public Model3D? Model
    {
        get => GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    /// <summary>Ohne <see cref="Snapshot"/>: Fahrlicht an (Prüfstand).</summary>
    public bool DrivingLights
    {
        get => GetValue(DrivingLightsProperty);
        set => SetValue(DrivingLightsProperty, value);
    }

    /// <summary>Leuchten fest vorgeben (Lichtshow) – ersetzt die Leuchten aus <see cref="Snapshot"/>.</summary>
    public CarLights? LightsOverride
    {
        get => GetValue(LightsOverrideProperty);
        set => SetValue(LightsOverrideProperty, value);
    }

    /// <summary>Bilder seit dem Start (für Tests).</summary>
    internal int FramesRendered { get; private set; }

    /// <summary>Letztes Bild (BGRA) und Größe (für Tests).</summary>
    internal (int[] Pixels, int Width, int Height) LastImage => (_renderer.Pixels, _renderer.Width, _renderer.Height);

    internal OrbitCamera Camera => _camera;

    /// <summary>Rechenzeit des letzten Bilds (ms) und aktuelle Auflösung (für Tests und Diagnose).</summary>
    internal (double Milliseconds, int Width, int Height, double Scale) RenderStats =>
        (_renderer.LastRenderMilliseconds, _renderer.Width, _renderer.Height, _motionScale);

    /// <summary>Rendert gerade im Hintergrund (für Tests).</summary>
    internal bool IsRendering => _rendering;

    internal Model3D EffectiveModel => Model ?? E46CoupeModel.Instance;

    /// <summary>Für Tests: Fahrstrecke/Radwinkel vorgeben.</summary>
    internal float WheelAngle => _rearAngle;

    /// <summary>Ansicht auf die Grundstellung der Szene.</summary>
    public void ResetView()
    {
        _camera = OrbitCamera.Default(Scene);
        _cameraScene = Scene;
        _cameraMoved = false;
        Invalidate();
    }

    /// <summary>
    /// Sofort ein Bild rendern und anzeigen (für Tests). Wartet ein laufendes Hintergrundbild ab;
    /// im normalen Betrieb rendert ausschließlich der Hintergrund.
    /// </summary>
    public void RenderNow(double quality = 1.5)
    {
        if (_rendering)
        {
            _stillCancel?.Cancel();
            try
            {
                _renderTask?.Wait();
            }
            catch (AggregateException)
            {
                // Abgebrochenes oder fehlerhaftes Hintergrundbild: wird unten ersetzt.
            }

            // Das Ergebnis des Hintergrundbilds verwerfen (es ist älter als dieses).
            _generation++;
        }

        var (w, h) = PixelSize(quality, StillPixelCap);
        if (w < 8 || h < 8)
        {
            return;
        }

        var frame = CreateFrame();
        _lastFrame = frame;
        _renderer.Render(frame, w, h);
        Present();
    }

    /// <summary>Für Tests: Animation um <paramref name="seconds"/> weiterrechnen.</summary>
    internal void Advance(double seconds) => Step((float)seconds);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SceneProperty)
        {
            if (!_cameraMoved || _cameraScene != Scene)
            {
                _camera = OrbitCamera.Default(Scene);
                _cameraScene = Scene;
                _cameraMoved = false;
            }

            Invalidate();
        }
        else if (change.Property == ModelProperty || change.Property == DrivingLightsProperty || change.Property == LightsOverrideProperty)
        {
            Invalidate();
        }
        else if (change.Property == SnapshotProperty || change.Property == SpeedKmhProperty || change.Property == IsVisibleProperty)
        {
            // Neuer Zustand: Ob ein Bild nötig ist (Licht, Tempo), entscheidet der nächste Takt.
            EnsureLoop();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        _lastStep = _clock.Elapsed.TotalSeconds;
        Invalidate();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        _stillCancel?.Cancel();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Invalidate();
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (_bitmap is { } bitmap)
        {
            context.DrawImage(bitmap, new Rect(bitmap.Size), bounds);
        }
        else
        {
            context.FillRectangle(new SolidColorBrush(Color.Parse("#14171D")), bounds);
        }

        // Wieder sichtbar geworden (z. B. Ansicht umgeschaltet) und noch Arbeit offen?
        if ((_dirty || !_highQualityDone) && !_frameRequested && !_rendering)
        {
            Dispatcher.UIThread.Post(EnsureLoop, DispatcherPriority.Background);
        }
    }

    // ---------------- Maus ----------------

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (e.ClickCount >= 2)
        {
            ResetView();
            e.Handled = true;
            return;
        }

        _dragStart = point.Position;
        _panning = point.Properties.IsRightButtonPressed || point.Properties.IsMiddleButtonPressed
            || e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragStart is not { } start)
        {
            return;
        }

        var position = e.GetPosition(this);
        var delta = position - start;
        _dragStart = position;
        if (_panning)
        {
            _camera.Pan((float)delta.X, (float)delta.Y);
        }
        else
        {
            _camera.Orbit((float)delta.X, (float)delta.Y);
        }

        _cameraMoved = true;
        Invalidate();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragStart = null;
        e.Pointer.Capture(null);
        Invalidate();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _camera.Zoom((float)e.Delta.Y);
        _cameraMoved = true;
        Invalidate();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case Key.Left:
                _camera.Orbit(-20, 0);
                break;
            case Key.Right:
                _camera.Orbit(20, 0);
                break;
            case Key.Up:
                _camera.Orbit(0, 15);
                break;
            case Key.Down:
                _camera.Orbit(0, -15);
                break;
            case Key.Add or Key.OemPlus:
                _camera.Zoom(1);
                break;
            case Key.Subtract or Key.OemMinus:
                _camera.Zoom(-1);
                break;
            case Key.Home:
                ResetView();
                break;
            default:
                return;
        }

        _cameraMoved = true;
        Invalidate();
        e.Handled = true;
    }

    // ---------------- Animation & Bildtakt ----------------

    private void Invalidate()
    {
        _dirty = true;
        _highQualityDone = false;
        if (_renderingStill)
        {
            // Scharfes Standbild nicht abwarten – die Bewegung hat Vorrang.
            _stillCancel?.Cancel();
        }

        EnsureLoop();
    }

    private void EnsureLoop()
    {
        if (!_attached || _rendering)
        {
            // Ein fertiges Bild stößt den nächsten Takt selbst an.
            return;
        }

        RequestFrame();
    }

    private void RequestFrame()
    {
        if (_frameRequested || !_attached)
        {
            return;
        }

        _frameRequested = true;
        if (TopLevel.GetTopLevel(this) is { } top)
        {
            top.RequestAnimationFrame(_ => OnAnimationFrame());
        }
        else
        {
            DispatcherTimer.RunOnce(OnAnimationFrame, TimeSpan.FromMilliseconds(16), DispatcherPriority.Render);
        }
    }

    private void OnAnimationFrame()
    {
        _frameRequested = false;
        Pump(fromAnimationFrame: true);
    }

    private float TargetSpeedMps() => (float)((Snapshot?.SpeedKmh ?? SpeedKmh) / 3.6);

    private void Step(float dt)
    {
        dt = Math.Clamp(dt, 0, 0.25f);
        var target = TargetSpeedMps();
        _speed += (target - _speed) * (1 - MathF.Exp(-dt / 0.35f));
        if (MathF.Abs(_speed) < 0.01f && target == 0)
        {
            _speed = 0;
        }

        var radius = EffectiveModel.WheelRadius;
        var travel = _speed * dt;
        _distance += travel;
        _rearAngle = (_rearAngle + (travel / radius)) % MathF.Tau;
        if (Scene == CarScene.Dyno)
        {
            _rollerAngle = (_rollerAngle + (travel / SceneEnvironment.RollerRadius)) % MathF.Tau;
        }
        else
        {
            _frontAngle = (_frontAngle + (travel / radius)) % MathF.Tau;
        }

        if (_distance > 100_000)
        {
            _distance -= 72_000;
        }
    }

    /// <summary>Ein Takt: Animation weiterrechnen und – wenn nötig und der Renderer frei ist – ein Bild anstoßen.</summary>
    private void Pump(bool fromAnimationFrame = false)
    {
        if (!_attached || _rendering)
        {
            return;
        }

        var now = _clock.Elapsed.TotalSeconds;
        if (!IsEffectivelyVisible || Bounds.Width < 8 || Bounds.Height < 8)
        {
            // Unsichtbar: nichts rechnen. Render() bzw. eine Eigenschaft weckt den Takt wieder.
            _lastStep = now;
            return;
        }

        Step((float)(now - _lastStep));
        _lastStep = now;
        var frame = CreateFrame();
        var lightsChanged = _lastFrame is null || _lastFrame.Lights != frame.Lights;
        var moving = _speed > 0.02f || TargetSpeedMps() > 0.02f;
        if (moving || _dirty || lightsChanged)
        {
            _idleSince = now;
            _highQualityDone = false;
            if (!fromAnimationFrame && now - _lastStart < MinFrameSeconds)
            {
                // Bild war schneller fertig als der Bildschirm: auf seinen nächsten Takt warten.
                RequestFrame();
                return;
            }

            _dirty = false;
            StartRender(frame, _motionScale, MotionPixelCap, still: false);
        }
        else if (!_highQualityDone)
        {
            if (now - _idleSince >= StillDelaySeconds && _dragStart is null)
            {
                _highQualityDone = true;
                StartRender(frame, StillQuality, StillPixelCap, still: true);
            }
            else
            {
                RequestFrame();
            }
        }
    }

    private RenderFrame CreateFrame()
    {
        var snapshot = Snapshot;
        var lights = LightsOverride ?? (snapshot is not null ? CarLights.FromSnapshot(snapshot) : DrivingLights ? CarLights.Driving : default);
        var load = snapshot is not null ? (float)(snapshot.Pedal / 100) : 0.5f;
        return new RenderFrame(
            EffectiveModel,
            Scene,
            lights,
            _camera.Clone(),
            _speed,
            _distance,
            _frontAngle,
            _rearAngle,
            _rollerAngle,
            (float)_clock.Elapsed.TotalSeconds,
            load);
    }

    private (int Width, int Height) PixelSize(double quality, double pixelCap)
    {
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var factor = Math.Clamp(quality * Math.Min(scaling, 1.5), 0.4, 2.5);

        // Obergrenze, damit große Fenster flüssig bleiben.
        var pixels = Bounds.Width * Bounds.Height * factor * factor;
        if (pixels > pixelCap)
        {
            factor *= Math.Sqrt(pixelCap / pixels);
        }

        // In 5-%-Schritten, damit die Puffer nicht bei jedem Bild neu entstehen.
        factor = Math.Max(0.2, Math.Round(factor * 20) / 20);
        return ((int)(Bounds.Width * factor), (int)(Bounds.Height * factor));
    }

    private void StartRender(RenderFrame frame, double quality, double pixelCap, bool still)
    {
        var (w, h) = PixelSize(quality, pixelCap);
        if (w < 8 || h < 8)
        {
            return;
        }

        _rendering = true;
        _renderingStill = still;
        _lastStart = _clock.Elapsed.TotalSeconds;
        _lastFrame = frame;
        var generation = _generation;
        _stillCancel?.Dispose();
        _stillCancel = still ? new CancellationTokenSource() : null;
        var token = _stillCancel?.Token ?? CancellationToken.None;
        var renderer = _renderer;

        // Den Dispatcher hier (UI-Thread) festhalten: Die Fortsetzung läuft auf einem Pool-Thread,
        // und Dispatcher.UIThread darf von dort nicht erst aufgelöst werden.
        var dispatcher = Dispatcher.UIThread;
        var task = Task.Run(() => renderer.TryRender(frame, w, h, token));
        _renderTask = task;
        task.ContinueWith(
            t => dispatcher.Post(() => OnRendered(t, generation, still), DispatcherPriority.Render),
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
    }

    private void OnRendered(Task<bool> task, int generation, bool still)
    {
        _rendering = false;
        _renderingStill = false;
        if (task.IsFaulted)
        {
            // Nicht endlos wiederholen, wenn ein (importiertes) Modell den Renderer stört.
            if (_failures++ < 3)
            {
                AppLog.Error("3D-Ansicht", task.Exception?.GetBaseException() ?? new InvalidOperationException("Bild fehlgeschlagen"));
            }
        }
        else if (task.Result && generation == _generation)
        {
            Present();
            if (!still)
            {
                AdaptResolution(_renderer.LastRenderMilliseconds);
            }
        }
        else if (still)
        {
            // Standbild abgebrochen: später erneut.
            _highQualityDone = false;
        }

        Pump();
    }

    /// <summary>Auflösung in Bewegung an die Renderzeit anpassen (schnell runter, langsam rauf).</summary>
    private void AdaptResolution(double milliseconds)
    {
        if (milliseconds > MotionBudgetMs * 1.15)
        {
            _motionScale = Math.Max(0.45, _motionScale * Math.Clamp(Math.Sqrt(MotionBudgetMs / milliseconds), 0.75, 0.95));
        }
        else if (milliseconds < MotionBudgetMs * 0.6)
        {
            _motionScale = Math.Min(1, _motionScale + 0.04);
        }
    }

    private void Present()
    {
        var w = _renderer.Width;
        var h = _renderer.Height;
        if (w == 0 || h == 0)
        {
            return;
        }

        // In den gerade nicht angezeigten Puffer schreiben, dann tauschen.
        var target = _backBitmap;
        if (target is null || target.PixelSize.Width != w || target.PixelSize.Height != h)
        {
            // Erst ein Bild später freigeben – der Compositor kann den alten Puffer noch zeichnen.
            _retiredBitmap?.Dispose();
            _retiredBitmap = target;
            target = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }

        using (var buffer = target.Lock())
        {
            var pixels = _renderer.Pixels;
            if (buffer.RowBytes == w * 4)
            {
                Marshal.Copy(pixels, 0, buffer.Address, w * h);
            }
            else
            {
                for (var y = 0; y < h; y++)
                {
                    Marshal.Copy(pixels, y * w, buffer.Address + (y * buffer.RowBytes), w);
                }
            }
        }

        _backBitmap = _bitmap;
        _bitmap = target;
        FramesRendered++;
        InvalidateVisual();
    }
}
