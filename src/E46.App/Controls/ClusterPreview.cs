using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using E46.Simulator;

namespace E46.App.Controls;

/// <summary>
/// Kombiinstrument im Stil des E46 (Diesel): links klein die Tankanzeige, großer Tacho bis 240 km/h,
/// großer Drehzahlmesser 0–6000 1/min mit variablem Vorwarnfeld ab 4500 (kalt früher) und rotem Bereich
/// ab 4750, unten im Drehzahlmesser die Verbrauchsanzeige (l/100 km), rechts klein die Kühlmitteltemperatur.
/// Orange Beleuchtung bei eingeschalteter Zündung.
/// </summary>
public sealed class ClusterPreview : Control
{
    public static readonly StyledProperty<BodySnapshot?> SnapshotProperty =
        AvaloniaProperty.Register<ClusterPreview, BodySnapshot?>(nameof(Snapshot));

    public const double TachMaxRpm = 6000;
    public const double TachWarnRpm = 4500;
    public const double TachRedRpm = 4750;
    public const double SpeedMax = 240;

    private const double DesignWidth = 800;
    private const double DesignHeight = 310;

    private static readonly Point SpeedCenter = new(265, 150);
    private static readonly Point TachCenter = new(535, 150);
    private static readonly Point FuelCenter = new(80, 205);
    private static readonly Point CoolantCenter = new(720, 205);
    private const double BigRadius = 126;
    private const double SmallRadius = 54;

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private static readonly Color Orange = Color.Parse("#FF8C2A");
    private static readonly IImmutableBrush Lit = new ImmutableSolidColorBrush(Orange);
    private static readonly IImmutableBrush LitSoft = new ImmutableSolidColorBrush(Color.Parse("#B8682A"));
    private static readonly IImmutableBrush Unlit = new ImmutableSolidColorBrush(Color.Parse("#4A3A2C"));
    private static readonly IImmutableBrush NeedleBrush = new ImmutableSolidColorBrush(Color.Parse("#FF4A10"));
    private static readonly IImmutableBrush NeedleGlow = new ImmutableSolidColorBrush(Color.Parse("#55FF4A10"));
    private static readonly IImmutableBrush RedZone = new ImmutableSolidColorBrush(Color.Parse("#E5302A"));
    private static readonly IImmutableBrush RedDim = new ImmutableSolidColorBrush(Color.Parse("#5A1E1C"));
    private static readonly IImmutableBrush Housing = new ImmutableLinearGradientBrush(
        [new ImmutableGradientStop(0, Color.Parse("#16181C")), new ImmutableGradientStop(1, Color.Parse("#08090B"))],
        startPoint: new RelativePoint(0, 0, RelativeUnit.Relative),
        endPoint: new RelativePoint(0, 1, RelativeUnit.Relative));

    private static readonly IImmutableBrush DialFace = new ImmutableRadialGradientBrush(
        [new ImmutableGradientStop(0, Color.Parse("#0B0C0E")), new ImmutableGradientStop(1, Color.Parse("#050506"))],
        radius: 0.5);

    private static readonly IPen Ring = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#2A2E35")), 2.5);
    private static readonly IPen HousingPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#2A2F38")), 2);
    private static readonly IImmutableBrush LcdBg = new ImmutableSolidColorBrush(Color.Parse("#140A04"));
    private static readonly IImmutableBrush LampOff = new ImmutableSolidColorBrush(Color.Parse("#1C1F24"));
    private static readonly IImmutableBrush LampText = new ImmutableSolidColorBrush(Color.Parse("#5C636E"));
    private static readonly IImmutableBrush Amber = new ImmutableSolidColorBrush(Color.Parse("#FFB020"));
    private static readonly IImmutableBrush Red = new ImmutableSolidColorBrush(Color.Parse("#E5484D"));
    private static readonly IImmutableBrush Green = new ImmutableSolidColorBrush(Color.Parse("#2FBF71"));
    private static readonly IImmutableBrush Dark = new ImmutableSolidColorBrush(Color.Parse("#0A0B0D"));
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

    /// <summary>Beginn des Vorwarnfelds: bei kaltem Motor früher (variables Vorwarnfeld).</summary>
    public static double WarnStartRpm(double coolantC) =>
        coolantC >= 70 ? TachWarnRpm : coolantC <= 30 ? 3000 : 3000 + ((TachWarnRpm - 3000) * (coolantC - 30) / 40);

    /// <summary>Stellung der Verbrauchsnadel (l/100 km, 0–30): steht das Auto mit laufendem Motor, am Anschlag.</summary>
    public static double ConsumptionReading(BodySnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (!s.EngineRunning)
        {
            return 0;
        }

        return s.FuelPer100Km is { } per100 ? Math.Clamp(per100, 0, 30) : 30;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? DesignWidth : Math.Min(availableSize.Width, 1000);
        return new Size(width, width * DesignHeight / DesignWidth);
    }

    public override void Render(DrawingContext context)
    {
        var scale = Math.Min(Bounds.Width / DesignWidth, Bounds.Height / DesignHeight);
        var offsetX = (Bounds.Width - (DesignWidth * scale)) / 2;
        using var transform = context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, 0));
        var s = Snapshot ?? new BodySnapshot();
        var lit = s.Ignition;
        var ink = lit ? Lit : Unlit;

        context.DrawGeometry(Housing, HousingPen, new RectangleGeometry(new Rect(4, 6, 792, 298), 70, 70));

        // ---- Tank (klein, links) ----
        DrawSmallDial(context, FuelCenter, lit, Math.Clamp(s.FuelLiters / 63, 0, 1), redBelow: 0.13, redAbove: null, ["0", "1/2", "1/1"], "TANK");

        // ---- Tacho 0–240 km/h ----
        DrawFace(context, SpeedCenter, BigRadius);
        DrawScale(context, SpeedCenter, BigRadius, 0, SpeedMax, 10, 20, v => v.ToString("0", German), ink, null, null, null);
        DrawCentered(context, "km/h", 12, ink, Font, new Point(SpeedCenter.X, SpeedCenter.Y + 40));
        var lcd = new Rect(SpeedCenter.X - 54, SpeedCenter.Y + 62, 108, 30);
        context.DrawGeometry(LcdBg, new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#2A1A0C")), 1), new RectangleGeometry(lcd, 4, 4));
        if (lit)
        {
            var text = s.ClusterText ?? string.Create(German, $"{s.OdometerKm:N0} km");
            DrawCentered(context, text, s.ClusterText is null ? 13 : 16, Lit, FontBold, lcd.Center);
        }

        DrawNeedle(context, SpeedCenter, BigRadius - 10, Angle(lit ? s.SpeedKmh : 0, 0, SpeedMax), lit, 3.2);

        // ---- Drehzahlmesser 0–6 ×1000, Vorwarnfeld und roter Bereich ----
        DrawFace(context, TachCenter, BigRadius);
        var warnStart = WarnStartRpm(s.CoolantC) / 1000;
        DrawScale(context, TachCenter, BigRadius, 0, TachMaxRpm / 1000, 0.5, 1, v => v.ToString("0", German), ink,
            TachRedRpm / 1000, warnStart, lit);
        DrawCentered(context, "1/min ×1000", 11, ink, Font, new Point(TachCenter.X, TachCenter.Y - 44));

        // Verbrauchsanzeige unten im Drehzahlmesser.
        var ecoCenter = new Point(TachCenter.X + 6, TachCenter.Y + 92);
        const double ecoRadius = 40;
        const double ecoStart = 228;
        const double ecoSweep = 92;
        var arcPen = new ImmutablePen(ink, 1.5);
        for (var v = 0; v <= 30; v += 5)
        {
            var a = ecoStart + (ecoSweep * v / 30.0);
            var major = v % 10 == 0;
            context.DrawLine(new ImmutablePen(ink, major ? 2 : 1), Polar(ecoCenter, ecoRadius, a), Polar(ecoCenter, ecoRadius - (major ? 9 : 5), a));
            if (major)
            {
                DrawCentered(context, v.ToString(German), 9, ink, Font, Polar(ecoCenter, ecoRadius + 8, a));
            }
        }

        context.DrawGeometry(null, arcPen, Arc(ecoCenter, ecoRadius, ecoStart, ecoSweep));
        DrawCentered(context, "l/100 km", 8, ink, Font, new Point(ecoCenter.X, ecoCenter.Y - 14));
        var consumption = lit ? ConsumptionReading(s) : 0;
        DrawNeedle(context, ecoCenter, ecoRadius - 4, ecoStart + (ecoSweep * consumption / 30), lit, 2, hub: 4);

        DrawNeedle(context, TachCenter, BigRadius - 10, Angle(lit ? s.Rpm / 1000 : 0, 0, TachMaxRpm / 1000), lit, 3.2);

        // ---- Kühlmittel (klein, rechts) ----
        DrawSmallDial(context, CoolantCenter, lit, Math.Clamp((s.CoolantC - 50) / 80, 0, 1), redBelow: null, redAbove: 0.875, ["50", "90", "130"], "°C");

        // ---- Blinkerpfeile oben in der Mitte ----
        DrawArrow(context, new Point(382, 34), -1, lit && s.IndicatorLeft);
        DrawArrow(context, new Point(418, 34), 1, lit && s.IndicatorRight);

        // ---- Kontrollleuchten unten im V zwischen den Instrumenten (mit Text, nicht nur Farbe) ----
        DrawLamp(context, new Rect(346, 240, 52, 18), "MOTOR", s.EngineWarning && lit, Amber);
        DrawLamp(context, new Rect(402, 240, 52, 18), "GLÜHEN", s.GlowLamp && lit, Amber);
        DrawLamp(context, new Rect(346, 263, 52, 18), "LAMPE", s.LampWarning && lit, Amber);
        DrawLamp(context, new Rect(402, 263, 52, 18), "BATTERIE", s.ChargeWarning && lit, Red);

        // Außentemperatur.
        if (lit)
        {
            DrawCentered(context, string.Create(German, $"{s.OutsideC:0} °C"), 11, LitSoft, FontBold, new Point(400, 292));
        }
    }

    private static double Angle(double v, double min, double max) => 135 + (270 * Math.Clamp((v - min) / (max - min), 0, 1));

    private static Point Polar(Point center, double r, double deg) =>
        new(center.X + (r * Math.Cos(deg * Math.PI / 180)), center.Y + (r * Math.Sin(deg * Math.PI / 180)));

    private static StreamGeometry Arc(Point center, double r, double startDeg, double sweepDeg)
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        g.BeginFigure(Polar(center, r, startDeg), false);
        g.ArcTo(Polar(center, r, startDeg + sweepDeg), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise);
        g.EndFigure(false);
        return geometry;
    }

    private static void DrawFace(DrawingContext context, Point center, double radius)
    {
        context.DrawEllipse(DialFace, Ring, center, radius, radius);
        context.DrawEllipse(null, new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#15181D")), 1), center, radius - 4, radius - 4);
    }

    private static void DrawScale(
        DrawingContext context,
        Point center,
        double radius,
        double min,
        double max,
        double minor,
        double labelStep,
        Func<double, string> label,
        IImmutableBrush ink,
        double? redFrom,
        double? warnFrom,
        bool? lit)
    {
        // Roter Bereich als Band, Vorwarnfeld als gestrichelte Segmente (wie die LED-Felder im E46).
        if (redFrom is { } red)
        {
            var a0 = Angle(red, min, max);
            var a1 = Angle(max, min, max);
            context.DrawGeometry(null, new ImmutablePen(lit == true ? RedZone : RedDim, 7), Arc(center, radius - 9, a0, a1 - a0));
        }

        if (warnFrom is { } warn && redFrom is { } redStart && warn < redStart)
        {
            var steps = (int)Math.Ceiling((redStart - warn) / 0.125);
            for (var i = 0; i < steps; i++)
            {
                var v0 = warn + (i * 0.125);
                var v1 = Math.Min(v0 + 0.08, redStart);
                var a0 = Angle(v0, min, max);
                var a1 = Angle(v1, min, max);
                var brush = lit == true ? (v0 < TachWarnRpm / 1000 ? Amber : Lit) : Unlit;
                context.DrawGeometry(null, new ImmutablePen(brush, 7), Arc(center, radius - 9, a0, a1 - a0));
            }
        }

        for (var v = min; v <= max + 1e-6; v += minor)
        {
            var isLabel = Math.Abs((v / labelStep) - Math.Round(v / labelStep)) < 1e-6;
            var isRed = redFrom is { } r && v >= r - 1e-6;
            var brush = isRed ? (lit == true ? RedZone : RedDim) : ink;
            var a = Angle(v, min, max);
            context.DrawLine(new ImmutablePen(brush, isLabel ? 3 : 1.5), Polar(center, radius - 5, a), Polar(center, radius - (isLabel ? 20 : 13), a));
            if (isLabel)
            {
                DrawCentered(context, label(v), isLabel && max <= 10 ? 19 : 15, brush, FontBold, Polar(center, radius - 36, a));
            }
        }
    }

    private static void DrawNeedle(DrawingContext context, Point center, double length, double angle, bool lit, double width, double hub = 9)
    {
        if (lit)
        {
            context.DrawLine(new ImmutablePen(NeedleGlow, width + 5, lineCap: PenLineCap.Round), Polar(center, -12, angle), Polar(center, length, angle));
        }

        context.DrawLine(new ImmutablePen(lit ? NeedleBrush : Unlit, width, lineCap: PenLineCap.Round), Polar(center, -12, angle), Polar(center, length, angle));
        context.DrawEllipse(Dark, new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#30343B")), 1.5), center, hub, hub);
    }

    private static void DrawSmallDial(
        DrawingContext context,
        Point center,
        bool lit,
        double fraction,
        double? redBelow,
        double? redAbove,
        string[] labels,
        string caption)
    {
        const double start = 200;
        const double sweep = 140;
        DrawFace(context, center, SmallRadius);
        var ink = lit ? Lit : Unlit;
        if (redBelow is { } below)
        {
            context.DrawGeometry(null, new ImmutablePen(lit ? RedZone : RedDim, 5), Arc(center, SmallRadius - 8, start, sweep * below));
        }

        if (redAbove is { } above)
        {
            context.DrawGeometry(null, new ImmutablePen(lit ? RedZone : RedDim, 5), Arc(center, SmallRadius - 8, start + (sweep * above), sweep * (1 - above)));
        }

        for (var i = 0; i <= 8; i++)
        {
            var a = start + (sweep * i / 8);
            var major = i % 4 == 0;
            context.DrawLine(new ImmutablePen(ink, major ? 2.5 : 1.2), Polar(center, SmallRadius - 4, a), Polar(center, SmallRadius - (major ? 14 : 9), a));
        }

        for (var i = 0; i < labels.Length; i++)
        {
            var a = start + (sweep * i / (labels.Length - 1));
            DrawCentered(context, labels[i], 10, ink, Font, Polar(center, SmallRadius - 24, a));
        }

        DrawCentered(context, caption, 10, ink, FontBold, new Point(center.X, center.Y + 16));
        DrawNeedle(context, center, SmallRadius - 8, start + (sweep * (lit ? fraction : 0)), lit, 2.4, hub: 6);
    }

    private static void DrawArrow(DrawingContext context, Point tip, int direction, bool on)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(tip, true);
            g.LineTo(new Point(tip.X - (direction * 14), tip.Y - 10));
            g.LineTo(new Point(tip.X - (direction * 14), tip.Y - 4));
            g.LineTo(new Point(tip.X - (direction * 26), tip.Y - 4));
            g.LineTo(new Point(tip.X - (direction * 26), tip.Y + 4));
            g.LineTo(new Point(tip.X - (direction * 14), tip.Y + 4));
            g.LineTo(new Point(tip.X - (direction * 14), tip.Y + 10));
            g.EndFigure(true);
        }

        context.DrawGeometry(on ? Green : LampOff, null, geometry);
    }

    private static void DrawLamp(DrawingContext context, Rect rect, string label, bool on, IImmutableBrush color)
    {
        context.DrawGeometry(on ? color : LampOff, null, new RectangleGeometry(rect, 4, 4));
        DrawCentered(context, label, 9, on ? Dark : LampText, FontBold, rect.Center);
    }

    private static void DrawCentered(DrawingContext context, string text, double size, IImmutableBrush brush, Typeface face, Point center)
    {
        var formatted = new FormattedText(text, German, FlowDirection.LeftToRight, face, size, brush);
        context.DrawText(formatted, new Point(center.X - (formatted.Width / 2), center.Y - (formatted.Height / 2)));
    }
}
