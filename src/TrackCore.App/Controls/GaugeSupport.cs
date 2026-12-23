using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace TrackCore.App.Controls;

/// <summary>Beschriftungen der Instrumente (immer frisch gesetzt – Avalonia-Texte nicht zwischen Bildern teilen).</summary>
internal static class GaugeText
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Text mittig um <paramref name="center"/> zeichnen.</summary>
    public static void DrawCentered(DrawingContext context, string text, double size, IBrush brush, Typeface face, Point center)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var formatted = new FormattedText(text, German, FlowDirection.LeftToRight, face, size, brush);
        context.DrawText(formatted, new Point(center.X - (formatted.Width / 2), center.Y - (formatted.Height / 2)));
    }
}

/// <summary>
/// Unveränderliche Teile eines Instruments (Zifferblatt, Skala, Beschriftung) als Bild: Sie werden
/// nur neu gezeichnet, wenn sich Größe, Skala oder Beleuchtung ändern. Jedes Bild zeichnet danach
/// nur noch Zeiger und Werte – das hält den UI-Thread bei 60 Bildern/s frei.
/// </summary>
internal sealed class StaticLayer
{
    private RenderTargetBitmap? _bitmap;
    private RenderTargetBitmap? _retired;
    private object? _key;

    /// <summary>Für Bild-Exporte (Tests): Auflösung der Ebene unabhängig vom Fenster.</summary>
    internal static double? ScaleOverride { get; set; }

    /// <summary>Ebene zeichnen; bei neuem <paramref name="key"/> vorher mit <paramref name="draw"/> neu aufbauen.</summary>
    public void Draw(DrawingContext context, Visual owner, Size size, object key, Action<DrawingContext> draw)
    {
        if (size.Width < 1 || size.Height < 1)
        {
            return;
        }

        var scale = ScaleOverride ?? TopLevel.GetTopLevel(owner)?.RenderScaling ?? 1;
        var fullKey = (key, size, scale);
        if (_bitmap is null || !Equals(_key, fullKey))
        {
            // Das alte Bild erst beim nächsten Neuaufbau freigeben: Der Compositor kann es noch zeichnen.
            _retired?.Dispose();
            _retired = _bitmap;
            var pixels = new PixelSize(Math.Max(1, (int)Math.Ceiling(size.Width * scale)), Math.Max(1, (int)Math.Ceiling(size.Height * scale)));
            _bitmap = new RenderTargetBitmap(pixels, new Vector(96 * scale, 96 * scale));
            using (var layer = _bitmap.CreateDrawingContext())
            {
                draw(layer);
            }

            _key = fullKey;
        }

        // Quellrechteck in Pixeln (die Ebene hat die Auflösung des Bildschirms, nicht 96 dpi).
        context.DrawImage(_bitmap, new Rect(0, 0, _bitmap.PixelSize.Width, _bitmap.PixelSize.Height), new Rect(size));
    }
}

/// <summary>
/// Weiche Zeigerbewegung im Takt des Bildschirms: Messwerte kommen in Schritten (5–20 pro Sekunde),
/// die Zeiger laufen ihnen gedämpft nach (kritisch gedämpft, Zeitkonstante <c>tau</c>).
/// Ohne Fenster (Bild-Export, Tests ohne Takt) springen die Zeiger direkt auf den Wert.
/// </summary>
internal sealed class NeedleAnimator
{
    private readonly Visual _owner;
    private readonly double _tau;
    private readonly double[] _current;
    private readonly double[] _target;
    private readonly double[] _epsilon;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _last;
    private bool _requested;

    public NeedleAnimator(Visual owner, int channels, double tau)
    {
        _owner = owner;
        _tau = tau;
        _current = new double[channels];
        _target = new double[channels];
        _epsilon = new double[channels];
        Array.Fill(_epsilon, 1e-3);
    }

    /// <summary>Angezeigter (geglätteter) Wert.</summary>
    public double this[int channel] => _current[channel];

    /// <summary>Ab welcher Abweichung ein Kanal als angekommen gilt (Einheit des Werts).</summary>
    public void SetEpsilon(int channel, double epsilon) => _epsilon[channel] = Math.Max(epsilon, 1e-9);

    public void SetTarget(int channel, double value, bool snap = false)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return;
        }

        _target[channel] = value;
        if (snap || TopLevel.GetTopLevel(_owner) is null)
        {
            _current[channel] = value;
            return;
        }

        Request();
    }

    /// <summary>Alle Kanäle sofort auf ihr Ziel setzen.</summary>
    public void SnapAll() => Array.Copy(_target, _current, _current.Length);

    private void Request()
    {
        if (_requested)
        {
            return;
        }

        if (TopLevel.GetTopLevel(_owner) is not { } top)
        {
            SnapAll();
            return;
        }

        _requested = true;
        _last = _clock.Elapsed.TotalSeconds;
        top.RequestAnimationFrame(_ => OnFrame());
    }

    private void OnFrame()
    {
        _requested = false;
        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _last, 0, 0.1);
        _last = now;
        var k = 1 - Math.Exp(-dt / _tau);
        var moving = false;
        for (var i = 0; i < _current.Length; i++)
        {
            var diff = _target[i] - _current[i];
            if (Math.Abs(diff) <= _epsilon[i])
            {
                _current[i] = _target[i];
                continue;
            }

            _current[i] += diff * k;
            moving = true;
        }

        _owner.InvalidateVisual();
        if (moving)
        {
            Request();
        }
    }
}
