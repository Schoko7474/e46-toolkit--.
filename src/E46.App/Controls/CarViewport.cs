using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using E46.App.Rendering;
using E46.Simulator;

namespace E46.App.Controls;

/// <summary>
/// Interaktive 3D-Ansicht des Fahrzeugs: Maus links ziehen = drehen, rechts/mittig ziehen = verschieben,
/// Mausrad = zoomen, Doppelklick = Ansicht zurücksetzen. Räder drehen mit der Geschwindigkeit,
/// Leuchten folgen dem Fahrzeugzustand. Gerendert wird im Hintergrund (Software-Rasterizer).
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

    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(33);

    private readonly SoftwareRenderer _renderer = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private DispatcherTimer? _timer;
    private WriteableBitmap? _bitmap;
    private OrbitCamera _camera = OrbitCamera.Default(CarScene.Showroom);
    private CarScene _cameraScene = CarScene.Showroom;
    private bool _cameraMoved;
    private Point? _dragStart;
    private bool _panning;
    private double _lastTick;
    private double _idleSince;
    private float _speed;
    private float _distance;
    private float _frontAngle;
    private float _rearAngle;
    private float _rollerAngle;
    private bool _dirty = true;
    private bool _highQualityDone;
    private bool _rendering;
    private RenderFrame? _lastFrame;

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

    /// <summary>Bilder seit dem Start (für Tests).</summary>
    internal int FramesRendered { get; private set; }

    /// <summary>Letztes Bild (BGRA) und Größe (für Tests).</summary>
    internal (int[] Pixels, int Width, int Height) LastImage => (_renderer.Pixels, _renderer.Width, _renderer.Height);

    internal OrbitCamera Camera => _camera;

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

    /// <summary>Sofort (synchron) ein Bild rendern – für Tests und das erste Bild.</summary>
    public void RenderNow(double quality = 1.5)
    {
        if (_rendering)
        {
            _dirty = true;
            return;
        }

        var frame = CreateFrame();
        var (w, h) = PixelSize(quality);
        if (w < 8 || h < 8)
        {
            return;
        }

        _renderer.Render(frame, w, h);
        CopyToBitmap();
        FramesRendered++;
        InvalidateVisual();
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
        else if (change.Property == SnapshotProperty || change.Property == ModelProperty || change.Property == DrivingLightsProperty)
        {
            Invalidate();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _timer = new DispatcherTimer(FrameInterval, DispatcherPriority.Background, OnTick);
        _timer.Start();
        _lastTick = _clock.Elapsed.TotalSeconds;
        Invalidate();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer?.Stop();
        _timer = null;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Invalidate();
        if (_bitmap is null && e.NewSize.Width > 8 && e.NewSize.Height > 8)
        {
            RenderNow();
        }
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

    // ---------------- Animation ----------------

    private void Invalidate()
    {
        _dirty = true;
        _highQualityDone = false;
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

    private void OnTick(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = (float)(now - _lastTick);
        _lastTick = now;
        if (!IsEffectivelyVisible || Bounds.Width < 8 || Bounds.Height < 8)
        {
            return;
        }

        Step(dt);
        var moving = _speed > 0.02f || TargetSpeedMps() > 0.02f || Scene == CarScene.Dyno && (Snapshot?.EngineRunning ?? SpeedKmh > 0);
        var frame = CreateFrame();
        var lightsChanged = _lastFrame is null || _lastFrame.Lights != frame.Lights;
        if (moving || _dirty || lightsChanged || _dragStart is not null)
        {
            _idleSince = now;
            _highQualityDone = false;
            StartRender(frame, 1.0);
            _dirty = false;
        }
        else if (!_highQualityDone && now - _idleSince > 0.3)
        {
            _highQualityDone = true;
            StartRender(frame, 2.0);
        }
    }

    private RenderFrame CreateFrame()
    {
        var snapshot = Snapshot;
        var lights = snapshot is not null ? CarLights.FromSnapshot(snapshot) : DrivingLights ? CarLights.Driving : default;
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

    private (int Width, int Height) PixelSize(double quality)
    {
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var factor = Math.Clamp(quality * Math.Min(scaling, 1.5), 0.75, 2.5);

        // Obergrenze, damit große Fenster flüssig bleiben.
        var pixels = Bounds.Width * Bounds.Height * factor * factor;
        if (pixels > 2_600_000)
        {
            factor *= Math.Sqrt(2_600_000 / pixels);
        }

        return ((int)(Bounds.Width * factor), (int)(Bounds.Height * factor));
    }

    private void StartRender(RenderFrame frame, double quality)
    {
        if (_rendering)
        {
            _dirty = true;
            return;
        }

        var (w, h) = PixelSize(quality);
        if (w < 8 || h < 8)
        {
            return;
        }

        _rendering = true;
        _lastFrame = frame;
        Task.Run(() => _renderer.Render(frame, w, h)).ContinueWith(
            task =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    _rendering = false;
                    if (task.IsFaulted)
                    {
                        return;
                    }

                    CopyToBitmap();
                    FramesRendered++;
                    InvalidateVisual();
                });
            },
            TaskScheduler.Default);
    }

    private void CopyToBitmap()
    {
        var w = _renderer.Width;
        var h = _renderer.Height;
        if (w == 0 || h == 0)
        {
            return;
        }

        if (_bitmap is null || _bitmap.PixelSize.Width != w || _bitmap.PixelSize.Height != h)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }

        using var buffer = _bitmap.Lock();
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
}
