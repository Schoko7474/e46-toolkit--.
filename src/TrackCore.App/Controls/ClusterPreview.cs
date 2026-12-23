using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using TrackCore.Core.Vehicles;
using TrackCore.Simulator;

namespace TrackCore.App.Controls;

/// <summary>
/// Kombiinstrument im Stil des E46 (Diesel): links klein die Tankanzeige, großer Tacho bis 240 km/h,
/// großer Drehzahlmesser 0–6000 1/min mit variablem Vorwarnfeld ab 4500 (kalt früher) und rotem Bereich
/// ab 4750, unten im Drehzahlmesser die Verbrauchsanzeige (l/100 km), rechts klein die Kühlmitteltemperatur.
/// Orange Beleuchtung bei eingeschalteter Zündung. Skalen und Farben kommen aus <see cref="Style"/>
/// (je Fahrzeugprofil); die Zeiger laufen den Werten im Bildschirmtakt weich nach.
/// </summary>
public sealed class ClusterPreview : Control
{
    public static readonly StyledProperty<BodySnapshot?> SnapshotProperty =
        AvaloniaProperty.Register<ClusterPreview, BodySnapshot?>(nameof(Snapshot));

    public static readonly StyledProperty<ClusterStyle> StyleProperty =
        AvaloniaProperty.Register<ClusterPreview, ClusterStyle>(nameof(Style), ClusterStyle.E46Diesel);

    private const int SpeedChannel = 0;
    private const int RpmChannel = 1;
    private const int EcoChannel = 2;
    private const int FuelChannel = 3;
    private const int CoolantChannel = 4;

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
    private const double SmallStart = 200;
    private const double SmallSweep = 140;
    private const double EcoRadius = 40;
    private const double EcoStart = 228;
    private const double EcoSweep = 92;
    private static readonly Point EcoCenter = new(TachCenter.X + 6, TachCenter.Y + 92);
    private static readonly Rect LcdRect = new(SpeedCenter.X - 54, SpeedCenter.Y + 62, 108, 30);
    private static readonly IPen LcdPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#2A1A0C")), 1);

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private static readonly IImmutableBrush Unlit = new ImmutableSolidColorBrush(Color.Parse("#4A3A2C"));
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

    private readonly NeedleAnimator _needles;
    private readonly StaticLayer _staticLayer = new();

    static ClusterPreview()
    {
        AffectsRender<ClusterPreview>(SnapshotProperty, StyleProperty);
    }

    public ClusterPreview()
    {
        _needles = new NeedleAnimator(this, 5, 0.085);
        _needles.SetEpsilon(SpeedChannel, 0.05);
        _needles.SetEpsilon(RpmChannel, 0.002);
        _needles.SetEpsilon(EcoChannel, 0.02);
        _needles.SetEpsilon(FuelChannel, 0.0005);
        _needles.SetEpsilon(CoolantChannel, 0.0005);
    }

    public BodySnapshot? Snapshot
    {
        get => GetValue(SnapshotProperty);
        set => SetValue(SnapshotProperty, value);
    }

    /// <summary>Skalen und Beleuchtung des Fahrzeugs.</summary>
    public ClusterStyle Style
    {
        get => GetValue(StyleProperty);
        set => SetValue(StyleProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SnapshotProperty || change.Property == StyleProperty)
        {
            var s = Snapshot ?? new BodySnapshot();
            var style = Style;
            var lit = s.Ignition;
            var snap = change.Property == StyleProperty || change.OldValue is null;
            _needles.SetTarget(SpeedChannel, lit ? s.NeedleSweep * style.SpeedMax ?? Math.Clamp(s.SpeedKmh, 0, style.SpeedMax) : 0, snap);
            _needles.SetTarget(RpmChannel, lit ? s.NeedleSweep * style.TachMaxRpm / 1000 ?? Math.Clamp(s.Rpm / 1000, 0, style.TachMaxRpm / 1000) : 0, snap);
            _needles.SetTarget(EcoChannel, lit ? ConsumptionReading(s) : 0, snap);
            _needles.SetTarget(FuelChannel, lit ? Math.Clamp(s.FuelLiters / style.FuelCapacityLiters, 0, 1) : 0, snap);
            _needles.SetTarget(CoolantChannel, lit ? Math.Clamp((s.CoolantC - 50) / 80, 0, 1) : 0, snap);
        }
    }

    /// <summary>Beginn des Vorwarnfelds: bei kaltem Motor früher (variables Vorwarnfeld).</summary>
    public static double WarnStartRpm(double coolantC) => WarnStartRpm(ClusterStyle.E46Diesel, coolantC);

    /// <summary>Beginn des Vorwarnfelds für ein Kombi.</summary>
    public static double WarnStartRpm(ClusterStyle style, double coolantC)
    {
        ArgumentNullException.ThrowIfNull(style);
        if (!style.HasColdWarning)
        {
            return style.TachWarnRpm;
        }

        var cold = style.TachWarnRpm - 1500;
        return coolantC >= 70 ? style.TachWarnRpm : coolantC <= 30 ? cold : cold + ((style.TachWarnRpm - cold) * (coolantC - 30) / 40);
    }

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
        if (!double.IsInfinity(availableSize.Height))
        {
            // In der Vorschau (feste Höhe) das Seitenverhältnis halten statt abzuschneiden.
            width = Math.Min(width, availableSize.Height * DesignWidth / DesignHeight);
        }

        return new Size(width, width * DesignHeight / DesignWidth);
    }

    public override void Render(DrawingContext context)
    {
        var scale = Math.Min(Bounds.Width / DesignWidth, Bounds.Height / DesignHeight);
        var offsetX = (Bounds.Width - (DesignWidth * scale)) / 2;
        var offsetY = Math.Max(0, (Bounds.Height - (DesignHeight * scale)) / 2);
        var placement = Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY);
        var s = Snapshot ?? new BodySnapshot();
        var style = Style;
        var lit = s.Ignition;
        var palette = Palette.For(style);

        // Vorwarnfeld in Segmentschritten: Das Zifferblatt wird beim Warmlaufen nur selten neu gezeichnet.
        var warnStart = style.HasColdWarning ? Math.Round(WarnStartRpm(style, s.CoolantC) / 125) * 0.125 : style.TachRedRpm / 1000;
        _staticLayer.Draw(context, this, Bounds.Size, (style, lit, warnStart), layer =>
        {
            using var t = layer.PushTransform(placement);
            DrawDials(layer, style, palette, lit, warnStart);
        });

        using var transform = context.PushTransform(placement);
        var lcd = LcdRect;
        if (lit)
        {
            var text = s.ClusterText ?? string.Create(German, $"{s.OdometerKm:N0} km");
            DrawCentered(context, text, s.ClusterText is null ? 13 : 16, palette.Lit, FontBold, lcd.Center);
        }

        DrawNeedle(context, FuelCenter, SmallRadius - 8, SmallStart + (SmallSweep * _needles[FuelChannel]), lit, 2.4, palette, hub: 6);
        DrawNeedle(context, SpeedCenter, BigRadius - 10, Angle(_needles[SpeedChannel], 0, style.SpeedMax), lit, 3.2, palette);
        DrawNeedle(context, EcoCenter, EcoRadius - 4, EcoStart + (EcoSweep * _needles[EcoChannel] / 30), lit, 2, palette, hub: 4);
        DrawNeedle(context, TachCenter, BigRadius - 10, Angle(_needles[RpmChannel], 0, style.TachMaxRpm / 1000), lit, 3.2, palette);
        DrawNeedle(context, CoolantCenter, SmallRadius - 8, SmallStart + (SmallSweep * _needles[CoolantChannel]), lit, 2.4, palette, hub: 6);

        // ---- Blinkerpfeile oben in der Mitte ----
        DrawArrow(context, new Point(382, 34), -1, lit && s.IndicatorLeft);
        DrawArrow(context, new Point(418, 34), 1, lit && s.IndicatorRight);

        // ---- Kontrollleuchten unten im V zwischen den Instrumenten (mit Text, nicht nur Farbe) ----
        DrawLamp(context, new Rect(346, 240, 52, 18), "MOTOR", s.EngineWarning && lit, Amber);
        if (style.HasGlowLamp)
        {
            DrawLamp(context, new Rect(402, 240, 52, 18), "GLÜHEN", s.GlowLamp && lit, Amber);
        }
        else
        {
            DrawLamp(context, new Rect(402, 240, 52, 18), "EPC", s.EngineWarning && lit, Amber);
        }

        DrawLamp(context, new Rect(346, 263, 52, 18), "LAMPE", s.LampWarning && lit, Amber);
        DrawLamp(context, new Rect(402, 263, 52, 18), "BATTERIE", s.ChargeWarning && lit, Red);

        // Außentemperatur.
        if (lit)
        {
            DrawCentered(context, string.Create(German, $"{s.OutsideC:0} °C"), 11, palette.LitSoft, FontBold, new Point(400, 292));
        }
    }

    /// <summary>Unveränderliche Teile: Gehäuse, Zifferblätter, Skalen, Beschriftung.</summary>
    private static void DrawDials(DrawingContext context, ClusterStyle style, Palette palette, bool lit, double warnStart)
    {
        var ink = lit ? palette.Lit : Unlit;
        context.DrawGeometry(Housing, HousingPen, new RectangleGeometry(new Rect(4, 6, 792, 298), 70, 70));

        // ---- Tank (klein, links) ----
        DrawSmallDial(context, FuelCenter, lit, palette, redBelow: 0.13, redAbove: null, ["0", "1/2", "1/1"], "TANK");

        // ---- Tacho ----
        DrawFace(context, SpeedCenter, BigRadius);
        DrawScale(context, SpeedCenter, BigRadius, 0, style.SpeedMax, style.SpeedMinor, style.SpeedLabelStep, v => v.ToString("0", German), ink, null, null, null, palette, style);
        DrawCentered(context, "km/h", 12, ink, Font, new Point(SpeedCenter.X, SpeedCenter.Y + 40));
        context.DrawGeometry(LcdBg, LcdPen, new RectangleGeometry(LcdRect, 4, 4));

        // ---- Drehzahlmesser ×1000, Vorwarnfeld und roter Bereich ----
        DrawFace(context, TachCenter, BigRadius);
        DrawScale(context, TachCenter, BigRadius, 0, style.TachMaxRpm / 1000, 0.5, 1, v => v.ToString("0", German), ink,
            style.TachRedRpm / 1000, warnStart, lit, palette, style);
        DrawCentered(context, "1/min ×1000", 11, ink, Font, new Point(TachCenter.X, TachCenter.Y - 44));

        // Verbrauchsanzeige unten im Drehzahlmesser.
        for (var v = 0; v <= 30; v += 5)
        {
            var a = EcoStart + (EcoSweep * v / 30.0);
            var major = v % 10 == 0;
            context.DrawLine(new ImmutablePen(ink, major ? 2 : 1), Polar(EcoCenter, EcoRadius, a), Polar(EcoCenter, EcoRadius - (major ? 9 : 5), a));
            if (major)
            {
                DrawCentered(context, v.ToString(German), 9, ink, Font, Polar(EcoCenter, EcoRadius + 8, a));
            }
        }

        context.DrawGeometry(null, new ImmutablePen(ink, 1.5), Arc(EcoCenter, EcoRadius, EcoStart, EcoSweep));
        DrawCentered(context, "l/100 km", 8, ink, Font, new Point(EcoCenter.X, EcoCenter.Y - 14));

        // ---- Kühlmittel (klein, rechts) ----
        DrawSmallDial(context, CoolantCenter, lit, palette, redBelow: null, redAbove: 0.875, ["50", "90", "130"], "°C");

        if (style.Caption is { Length: > 0 } caption)
        {
            DrawCentered(context, caption, 9, LampText, Font, new Point(400, 16));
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
        bool? lit,
        Palette palette,
        ClusterStyle style)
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
                var brush = lit == true ? (v0 < style.TachWarnRpm / 1000 ? Amber : palette.Lit) : Unlit;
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
                var fontSize = max <= 10 ? 19 : max / labelStep > 13 ? 13 : 15;
                DrawCentered(context, label(v), fontSize, brush, FontBold, Polar(center, radius - 36, a));
            }
        }
    }

    private static void DrawNeedle(DrawingContext context, Point center, double length, double angle, bool lit, double width, Palette palette, double hub = 9)
    {
        if (lit)
        {
            context.DrawLine(new ImmutablePen(palette.NeedleGlow, width + 5, lineCap: PenLineCap.Round), Polar(center, -12, angle), Polar(center, length, angle));
        }

        context.DrawLine(new ImmutablePen(lit ? palette.Needle : Unlit, width, lineCap: PenLineCap.Round), Polar(center, -12, angle), Polar(center, length, angle));
        context.DrawEllipse(Dark, new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#30343B")), 1.5), center, hub, hub);
    }

    private static void DrawSmallDial(
        DrawingContext context,
        Point center,
        bool lit,
        Palette palette,
        double? redBelow,
        double? redAbove,
        string[] labels,
        string caption)
    {
        const double start = SmallStart;
        const double sweep = SmallSweep;
        DrawFace(context, center, SmallRadius);
        var ink = lit ? palette.Lit : Unlit;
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

    private static void DrawCentered(DrawingContext context, string text, double size, IImmutableBrush brush, Typeface face, Point center) =>
        GaugeText.DrawCentered(context, text, size, brush, face, center);

    /// <summary>Beleuchtungsfarben eines Kombis (einmal je Stil angelegt).</summary>
    private sealed record Palette(IImmutableBrush Lit, IImmutableBrush LitSoft, IImmutableBrush Needle, IImmutableBrush NeedleGlow)
    {
        private static readonly Dictionary<ClusterStyle, Palette> Cache = [];

        public static Palette For(ClusterStyle style)
        {
            if (!Cache.TryGetValue(style, out var palette))
            {
                var light = style.Light;
                var soft = Color.FromRgb((byte)(light.R * 0.72), (byte)(light.G * 0.72), (byte)(light.B * 0.72));
                palette = new Palette(
                    new ImmutableSolidColorBrush(light),
                    new ImmutableSolidColorBrush(soft),
                    new ImmutableSolidColorBrush(style.Needle),
                    new ImmutableSolidColorBrush(Color.FromArgb(0x55, style.Needle.R, style.Needle.G, style.Needle.B)));
                Cache[style] = palette;
            }

            return palette;
        }
    }
}

/// <summary>Skalen und Beleuchtung eines Kombiinstruments (je Fahrzeug).</summary>
public sealed record ClusterStyle(
    string Caption,
    double TachMaxRpm,
    double TachWarnRpm,
    double TachRedRpm,
    double SpeedMax,
    double SpeedMinor,
    double SpeedLabelStep,
    Color Light,
    Color Needle,
    double FuelCapacityLiters)
{
    /// <summary>Variables Vorwarnfeld bei kaltem Motor (BMW); VAG-Kombis haben nur den festen roten Bereich.</summary>
    public bool HasColdWarning { get; init; } = true;

    /// <summary>Vorglühleuchte (Diesel); Benziner zeigen an dieser Stelle die EPC-Leuchte.</summary>
    public bool HasGlowLamp { get; init; } = true;

    /// <summary>E46 Diesel: orange, 0–6000 1/min, 240 km/h, 63 l Tank.</summary>
    public static ClusterStyle E46Diesel { get; } = new(string.Empty, 6000, 4500, 4750, 240, 10, 20, Color.Parse("#FF8C2A"), Color.Parse("#FF4A10"), 63);

    /// <summary>E90/E91 Diesel: orange, 0–6000 1/min, 260 km/h, 51 l Tank.</summary>
    public static ClusterStyle E9xDiesel { get; } = new("E91", 6000, 4400, 4750, 260, 10, 20, Color.Parse("#FF9A3D"), Color.Parse("#FF5A1F"), 51);

    /// <summary>F06 Diesel (Black Panel): weiß, 0–6000 1/min, 300 km/h, 70 l Tank.</summary>
    public static ClusterStyle F0xDiesel { get; } = new("F06", 6000, 4800, 5000, 300, 10, 20, Color.Parse("#E8EEF5"), Color.Parse("#FF5A2A"), 70);

    /// <summary>E90 335i: orange, Drehzahlmesser bis 7500 1/min, roter Bereich ab 7000, 260 km/h, 60 l Tank.</summary>
    public static ClusterStyle E90Petrol { get; } = new("E90", 7500, 6500, 7000, 260, 10, 20, Color.Parse("#FF9A3D"), Color.Parse("#FF5A1F"), 60) { HasGlowLamp = false };

    /// <summary>Golf 4 / Bora / Leon TDI: blaue Skalen, rote Zeiger, 0–6000 1/min, 260 km/h, 55 l Tank.</summary>
    public static ClusterStyle Golf4Diesel { get; } = new("Golf 4", 6000, 4800, 4800, 260, 10, 20, Color.Parse("#5B9DFF"), Color.Parse("#FF3B30"), 55) { HasColdWarning = false };

    /// <summary>Golf 5 / A3 8P TDI: blaue Skalen, rote Zeiger, 0–6000 1/min, 260 km/h, 55 l Tank.</summary>
    public static ClusterStyle Golf5Diesel { get; } = new("Golf 5", 6000, 5000, 5000, 260, 10, 20, Color.Parse("#7DB4FF"), Color.Parse("#FF3B30"), 55) { HasColdWarning = false };

    /// <summary>Golf 6 GTI / A3 2.0 TFSI: weiße Skalen, rote Zeiger, bis 7500 1/min, 280 km/h, 55 l Tank.</summary>
    public static ClusterStyle Golf6Petrol { get; } = new("Golf 6 GTI", 7500, 6500, 6500, 280, 10, 20, Color.Parse("#EEF2F7"), Color.Parse("#FF3B30"), 55) { HasColdWarning = false, HasGlowLamp = false };

    /// <summary>Kombi des gewählten Fahrzeugs.</summary>
    public static ClusterStyle For(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return vehicle.Family switch
        {
            VehicleFamily.E9x => vehicle.Engine.IsPetrol ? E90Petrol : E9xDiesel,
            VehicleFamily.F0x => F0xDiesel,
            VehicleFamily.Pq34 => Golf4Diesel,
            VehicleFamily.Pq35 => vehicle.Engine.IsPetrol ? Golf6Petrol : Golf5Diesel,
            _ => E46Diesel,
        };
    }
}
