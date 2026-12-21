using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using E46.Simulator;

namespace E46.App.Controls;

/// <summary>
/// Stilisierte Frontansicht eines E46 Coupés: Doppelscheinwerfer, Blinker, Niere, Verriegelung.
/// Zeichnet den Zustand aus <see cref="BodySnapshot"/> (Licht, Tagfahrlicht, Blinker, ZV).
/// </summary>
public sealed class VehiclePreview : Control
{
    public static readonly StyledProperty<BodySnapshot?> SnapshotProperty =
        AvaloniaProperty.Register<VehiclePreview, BodySnapshot?>(nameof(Snapshot));

    private const double DesignWidth = 600;
    private const double DesignHeight = 300;

    private static readonly IBrush Paint = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#3A4250"), 0), new GradientStop(Color.Parse("#232831"), 1) },
    };

    private static readonly IBrush Glass = new SolidColorBrush(Color.Parse("#141A22"));
    private static readonly IBrush Trim = new SolidColorBrush(Color.Parse("#0C0E12"));
    private static readonly IBrush Chrome = new SolidColorBrush(Color.Parse("#AEB6C2"));
    private static readonly IBrush LampOff = new SolidColorBrush(Color.Parse("#2B313B"));
    private static readonly IBrush LampRim = new SolidColorBrush(Color.Parse("#566070"));
    private static readonly IBrush AmberOff = new SolidColorBrush(Color.Parse("#4A3A1C"));
    private static readonly IBrush AmberOn = new SolidColorBrush(Color.Parse("#FFB020"));
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#E7E9EC"));
    private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#98A1AD"));
    private static readonly IBrush Ok = new SolidColorBrush(Color.Parse("#2FBF71"));
    private static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#F5A524"));
    private static readonly IBrush Floor = new SolidColorBrush(Color.Parse("#0B0D10"));
    private static readonly Typeface Face = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);

    static VehiclePreview()
    {
        AffectsRender<VehiclePreview>(SnapshotProperty);
    }

    public BodySnapshot? Snapshot
    {
        get => GetValue(SnapshotProperty);
        set => SetValue(SnapshotProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? DesignWidth : availableSize.Width;
        return new Size(width, width * DesignHeight / DesignWidth);
    }

    public override void Render(DrawingContext context)
    {
        var scale = Math.Min(Bounds.Width / DesignWidth, Bounds.Height / DesignHeight);
        var offsetX = (Bounds.Width - (DesignWidth * scale)) / 2;
        using var transform = context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, 0));
        var s = Snapshot ?? new BodySnapshot();

        // Boden + Schatten
        context.DrawEllipse(Floor, null, new Point(300, 262), 250, 18);

        // Karosserie: Dach/Scheibe, Motorhaube, Stoßfänger
        var body = Geometry(g =>
        {
            g.BeginFigure(new Point(70, 255), true);
            g.LineTo(new Point(62, 190));
            g.CubicBezierTo(new Point(64, 160), new Point(88, 140), new Point(130, 132));
            g.LineTo(new Point(190, 74));
            g.CubicBezierTo(new Point(220, 50), new Point(380, 50), new Point(410, 74));
            g.LineTo(new Point(470, 132));
            g.CubicBezierTo(new Point(512, 140), new Point(536, 160), new Point(538, 190));
            g.LineTo(new Point(530, 255));
            g.EndFigure(true);
        });
        context.DrawGeometry(Paint, new Pen(Trim, 2), body);

        // Frontscheibe
        var windshield = Geometry(g =>
        {
            g.BeginFigure(new Point(150, 130), true);
            g.LineTo(new Point(200, 82));
            g.CubicBezierTo(new Point(228, 64), new Point(372, 64), new Point(400, 82));
            g.LineTo(new Point(450, 130));
            g.EndFigure(true);
        });
        context.DrawGeometry(Glass, new Pen(Trim, 2), windshield);

        // Außenspiegel
        context.DrawGeometry(Paint, new Pen(Trim, 2), new RectangleGeometry(new Rect(40, 118, 34, 20), 6, 6));
        context.DrawGeometry(Paint, new Pen(Trim, 2), new RectangleGeometry(new Rect(526, 118, 34, 20), 6, 6));

        // Stoßfänger + Lufteinlass
        context.DrawGeometry(Trim, null, new RectangleGeometry(new Rect(190, 222, 220, 22), 8, 8));
        context.DrawGeometry(Trim, null, new RectangleGeometry(new Rect(96, 228, 60, 12), 5, 5));
        context.DrawGeometry(Trim, null, new RectangleGeometry(new Rect(444, 228, 60, 12), 5, 5));

        // Niere
        DrawKidney(context, new Rect(262, 168, 34, 44));
        DrawKidney(context, new Rect(304, 168, 34, 44));
        context.DrawEllipse(Chrome, null, new Point(300, 150), 9, 9);

        // Scheinwerfer-Einheiten (Glas über Doppelrundscheinwerfern)
        DrawHeadlightUnit(context, left: true, s);
        DrawHeadlightUnit(context, left: false, s);

        // Seitliche Blinker (Kotflügel)
        DrawIndicator(context, new Rect(66, 196, 18, 8), s.IndicatorLeft);
        DrawIndicator(context, new Rect(516, 196, 18, 8), s.IndicatorRight);

        // Verriegelung (Schloss über dem Dach)
        DrawLock(context, new Point(300, 26), s.Locked);
    }

    private static void DrawHeadlightUnit(DrawingContext context, bool left, BodySnapshot s)
    {
        var unit = left ? new Rect(96, 160, 148, 50) : new Rect(356, 160, 148, 50);
        context.DrawGeometry(Glass, new Pen(Trim, 2), new RectangleGeometry(unit, 14, 14));

        // Außen = Abblendlicht, innen = Fernlicht; Ringe = Standlicht
        var outer = new Point(left ? unit.X + 36 : unit.Right - 36, unit.Center.Y);
        var inner = new Point(left ? unit.X + 86 : unit.Right - 86, unit.Center.Y);
        var lowBeam = left ? s.LowBeamLeft : s.LowBeamRight;
        DrawLamp(context, outer, 19, lowBeam, s.ParkingLights);
        DrawLamp(context, inner, 17, false, s.ParkingLights);

        // Blinker im Scheinwerfer (außen unten)
        var indicator = left ? new Rect(unit.X + 116, unit.Y + 14, 22, 22) : new Rect(unit.X + 10, unit.Y + 14, 22, 22);
        DrawIndicator(context, indicator, left ? s.IndicatorLeft : s.IndicatorRight);
    }

    private static void DrawLamp(DrawingContext context, Point center, double radius, bool on, bool ring)
    {
        if (on)
        {
            var glow = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop(Color.Parse("#CCF4F8FF"), 0),
                    new GradientStop(Color.Parse("#55BFD8FF"), 0.45),
                    new GradientStop(Color.Parse("#00BFD8FF"), 1),
                },
            };
            context.DrawEllipse(glow, null, center, radius * 2.4, radius * 2.0);
            context.DrawEllipse(new SolidColorBrush(Color.Parse("#F6FAFF")), null, center, radius, radius);
        }
        else
        {
            context.DrawEllipse(LampOff, new Pen(LampRim, 1.5), center, radius, radius);
            context.DrawEllipse(new SolidColorBrush(Color.Parse("#39414D")), null, center, radius * 0.45, radius * 0.45);
        }

        context.DrawEllipse(null, new Pen(ring ? new SolidColorBrush(Color.Parse("#E8F1FF")) : LampRim, ring ? 3 : 1.2), center, radius + 4, radius + 4);
    }

    private static void DrawIndicator(DrawingContext context, Rect rect, bool on)
    {
        if (on)
        {
            var glow = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop(Color.Parse("#AAFFB020"), 0),
                    new GradientStop(Color.Parse("#00FFB020"), 1),
                },
            };
            context.DrawEllipse(glow, null, rect.Center, rect.Width * 1.6, rect.Height * 1.8);
        }

        context.DrawGeometry(on ? AmberOn : AmberOff, null, new RectangleGeometry(rect, 4, 4));
    }

    private static void DrawKidney(DrawingContext context, Rect rect)
    {
        context.DrawGeometry(Trim, new Pen(Chrome, 2.5), new RectangleGeometry(rect, 10, 10));
        for (var x = rect.X + 6; x < rect.Right - 3; x += 6)
        {
            context.DrawLine(new Pen(new SolidColorBrush(Color.Parse("#30363F")), 2), new Point(x, rect.Y + 5), new Point(x, rect.Bottom - 5));
        }
    }

    private static void DrawLock(DrawingContext context, Point center, bool locked)
    {
        var brush = locked ? Ok : Warn;
        var body = new Rect(center.X - 9, center.Y - 2, 18, 14);
        context.DrawGeometry(brush, null, new RectangleGeometry(body, 3, 3));
        var shackle = Geometry(g =>
        {
            g.BeginFigure(new Point(center.X - 6, center.Y - 2), false);
            g.LineTo(new Point(center.X - 6, center.Y - 8));
            g.ArcTo(new Point(center.X + 6, center.Y - 8), new Size(6, 6), 0, false, SweepDirection.Clockwise);
            g.LineTo(new Point(center.X + 6, locked ? center.Y - 2 : center.Y - 6));
            g.EndFigure(false);
        });
        context.DrawGeometry(null, new Pen(brush, 2.5), shackle);
        var text = new FormattedText(locked ? "VERRIEGELT" : "ENTRIEGELT", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 12, brush);
        context.DrawText(text, new Point(center.X + 16, center.Y - 4));
    }

    private static StreamGeometry Geometry(Action<StreamGeometryContext> draw)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            draw(g);
        }

        return geometry;
    }
}

/// <summary>Kombiinstrument: Tacho, Drehzahlmesser, Display und Kontrollleuchten.</summary>
public sealed class ClusterPreview : Control
{
    public static readonly StyledProperty<BodySnapshot?> SnapshotProperty =
        AvaloniaProperty.Register<ClusterPreview, BodySnapshot?>(nameof(Snapshot));

    private const double DesignWidth = 600;
    private const double DesignHeight = 262;

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private static readonly IBrush Face = new SolidColorBrush(Color.Parse("#0B0D10"));
    private static readonly IBrush Rim = new SolidColorBrush(Color.Parse("#3A404B"));
    private static readonly IBrush Glow = new SolidColorBrush(Color.Parse("#FF9A3C"));
    private static readonly IBrush GlowDim = new SolidColorBrush(Color.Parse("#4A2E16"));
    private static readonly IBrush NeedleBrush = new SolidColorBrush(Color.Parse("#FF5A1F"));
    private static readonly IBrush DisplayBg = new SolidColorBrush(Color.Parse("#1A0E05"));
    private static readonly IBrush Off = new SolidColorBrush(Color.Parse("#2A2F38"));
    private static readonly IBrush Amber = new SolidColorBrush(Color.Parse("#FFB020"));
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#E5484D"));
    private static readonly IBrush Green = new SolidColorBrush(Color.Parse("#2FBF71"));
    private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#98A1AD"));
    private static readonly Typeface Font = new(FontFamily.Default);
    private static readonly Typeface FontBold = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);

    static ClusterPreview()
    {
        AffectsRender<ClusterPreview>(SnapshotProperty);
    }

    public BodySnapshot? Snapshot
    {
        get => GetValue(SnapshotProperty);
        set => SetValue(SnapshotProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? DesignWidth : availableSize.Width;
        return new Size(width, width * DesignHeight / DesignWidth);
    }

    public override void Render(DrawingContext context)
    {
        var scale = Math.Min(Bounds.Width / DesignWidth, Bounds.Height / DesignHeight);
        var offsetX = (Bounds.Width - (DesignWidth * scale)) / 2;
        using var transform = context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, 0));
        var s = Snapshot ?? new BodySnapshot();
        var lit = s.Ignition;

        context.DrawGeometry(new SolidColorBrush(Color.Parse("#101318")), new Pen(Rim, 2), new RectangleGeometry(new Rect(6, 6, 588, 250), 60, 60));

        DrawDial(context, new Point(150, 112), 92, s.SpeedKmh, 0, 260, 20, "km/h", v => v.ToString("0", German), lit, labelEvery: 2);
        DrawDial(context, new Point(450, 112), 92, s.Rpm / 1000, 0, 7, 1, "1/min ×1000", v => v.ToString("0", German), lit, redFrom: 4.75);

        // Display in der Mitte
        var display = new Rect(248, 134, 104, 34);
        context.DrawGeometry(DisplayBg, new Pen(Rim, 1), new RectangleGeometry(display, 4, 4));
        if (lit)
        {
            var text = s.ClusterText ?? $"{s.OdometerKm:N0} km".Replace('\u00A0', ' ');
            DrawCentered(context, text, s.ClusterText is null ? 13 : 17, Glow, FontBold, display.Center);
            DrawCentered(context, $"{s.OutsideC:0} °C", 10, Glow, Font, new Point(display.Center.X, display.Bottom + 10));
        }

        // Kontrollleuchten in einer Reihe unter den Instrumenten – jede mit Beschriftung, nicht nur Farbe.
        var lamps = new (string Label, bool On, IBrush Brush)[]
        {
            ("◀", lit && s.IndicatorLeft, Green),
            ("LAMPE", lit && s.LampWarning, Amber),
            ("MOTOR", s.EngineWarning, Amber),
            ("GLÜHEN", s.GlowLamp, Amber),
            ("BATTERIE", s.ChargeWarning, Red),
            ("▶", lit && s.IndicatorRight, Green),
        };
        const double gap = 6;
        var widths = lamps.Select(l => l.Label.Length <= 1 ? 24.0 : 14 + (l.Label.Length * 6.6)).ToArray();
        var x = 300 - ((widths.Sum() + (gap * (lamps.Length - 1))) / 2);
        for (var i = 0; i < lamps.Length; i++)
        {
            var (label, on, brush) = lamps[i];
            var rect = new Rect(x, 220, widths[i], 20);
            context.DrawGeometry(on ? brush : Off, null, new RectangleGeometry(rect, 4, 4));
            DrawCentered(context, label, 10, on ? Face : Muted, FontBold, rect.Center);
            x += widths[i] + gap;
        }

        // Tank + Kühlmittel (Mitte)
        var fuel = Math.Clamp(s.FuelLiters / 63, 0, 1);
        DrawCentered(context, "TANK", 9, Muted, Font, new Point(300, 52));
        context.DrawGeometry(Off, null, new RectangleGeometry(new Rect(258, 62, 84, 6), 3, 3));
        context.DrawGeometry(lit ? Glow : GlowDim, null, new RectangleGeometry(new Rect(258, 62, 84 * fuel, 6), 3, 3));
        var temp = Math.Clamp((s.CoolantC - 40) / 90, 0, 1);
        DrawCentered(context, "KÜHLMITTEL", 9, Muted, Font, new Point(300, 88));
        context.DrawGeometry(Off, null, new RectangleGeometry(new Rect(258, 98, 84, 6), 3, 3));
        context.DrawGeometry(lit ? Glow : GlowDim, null, new RectangleGeometry(new Rect(258, 98, 84 * temp, 6), 3, 3));
    }

    private static void DrawDial(
        DrawingContext context,
        Point center,
        double radius,
        double value,
        double min,
        double max,
        double step,
        string unit,
        Func<double, string> label,
        bool lit,
        double? redFrom = null,
        int labelEvery = 1)
    {
        context.DrawEllipse(Face, new Pen(Rim, 3), center, radius, radius);
        const double start = 150;
        const double sweep = 240;
        double Angle(double v) => start + (sweep * Math.Clamp((v - min) / (max - min), 0, 1));
        Point Polar(double r, double deg) => new(center.X + (r * Math.Cos(deg * Math.PI / 180)), center.Y + (r * Math.Sin(deg * Math.PI / 180)));

        var ink = lit ? Glow : GlowDim;
        for (var v = min; v <= max + 1e-6; v += step / 2)
        {
            var major = Math.Abs((v / step) - Math.Round(v / step)) < 1e-6;
            var red = redFrom is { } r && v >= r;
            var pen = new Pen(red ? Red : ink, major ? 2 : 1);
            context.DrawLine(pen, Polar(radius - 6, Angle(v)), Polar(radius - (major ? 16 : 11), Angle(v)));
            if (major && Math.Abs((v / step / labelEvery) - Math.Round(v / step / labelEvery)) < 1e-6)
            {
                DrawCentered(context, label(v), 11, red ? Red : ink, Font, Polar(radius - 28, Angle(v)));
            }
        }

        DrawCentered(context, unit, 9, Muted, Font, new Point(center.X, center.Y + (radius * 0.45)));
        if (lit)
        {
            context.DrawLine(new Pen(NeedleBrush, 3, lineCap: PenLineCap.Round), Polar(-10, Angle(value)), Polar(radius - 14, Angle(value)));
        }

        context.DrawEllipse(Rim, null, center, 7, 7);
    }

    private static void DrawCentered(DrawingContext context, string text, double size, IBrush brush, Typeface face, Point center)
    {
        var formatted = new FormattedText(text, German, FlowDirection.LeftToRight, face, size, brush);
        context.DrawText(formatted, new Point(center.X - (formatted.Width / 2), center.Y - (formatted.Height / 2)));
    }
}
