using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace TrackCore.App.Controls;

/// <summary>
/// Rundinstrument (270°-Skala). Der Wertebogen trägt den Zustand (Blau → Gelb → Rot), die
/// Schiene darunter ist ein dunkler Ton desselben Blaus; Warn- und Grenzbereiche sind als dünner
/// Außenring markiert. Ein optionaler Sollwert erscheint als Dreieck am Rand. Zustände stehen
/// zusätzlich als Text unter dem Wert (nie nur Farbe).
/// Der Zeiger läuft dem Messwert im Bildschirmtakt weich nach; Zahl und Zustand zeigen immer den
/// echten Wert.
/// </summary>
public sealed class RoundGauge : Control
{
    public static readonly StyledProperty<double?> ValueProperty =
        AvaloniaProperty.Register<RoundGauge, double?>(nameof(Value));

    public static readonly StyledProperty<double?> SetpointProperty =
        AvaloniaProperty.Register<RoundGauge, double?>(nameof(Setpoint));

    public static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<RoundGauge, double>(nameof(Minimum));

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<RoundGauge, double>(nameof(Maximum), 100);

    public static readonly StyledProperty<double?> WarnFromProperty =
        AvaloniaProperty.Register<RoundGauge, double?>(nameof(WarnFrom));

    public static readonly StyledProperty<double?> DangerFromProperty =
        AvaloniaProperty.Register<RoundGauge, double?>(nameof(DangerFrom));

    public static readonly StyledProperty<double?> LowWarnBelowProperty =
        AvaloniaProperty.Register<RoundGauge, double?>(nameof(LowWarnBelow));

    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<RoundGauge, string>(nameof(Title), string.Empty);

    public static readonly StyledProperty<string> UnitProperty =
        AvaloniaProperty.Register<RoundGauge, string>(nameof(Unit), string.Empty);

    public static readonly StyledProperty<int> DecimalsProperty =
        AvaloniaProperty.Register<RoundGauge, int>(nameof(Decimals));

    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<RoundGauge, string?>(nameof(Message));

    private const double StartAngle = 135;
    private const double SweepAngle = 270;

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private static readonly IImmutableBrush Track = new ImmutableSolidColorBrush(Color.Parse("#1D3550"));
    private static readonly IImmutableBrush Accent = new ImmutableSolidColorBrush(Color.Parse("#4C9AFF"));
    private static readonly IImmutableBrush Warn = new ImmutableSolidColorBrush(Color.Parse("#F5A524"));
    private static readonly IImmutableBrush Danger = new ImmutableSolidColorBrush(Color.Parse("#E5484D"));
    private static readonly IImmutableBrush Ink = new ImmutableSolidColorBrush(Color.Parse("#E7E9EC"));
    private static readonly IImmutableBrush Muted = new ImmutableSolidColorBrush(Color.Parse("#98A1AD"));
    private static readonly IImmutableBrush TickInk = new ImmutableSolidColorBrush(Color.Parse("#4A515C"));
    private static readonly IImmutableBrush Needle = new ImmutableSolidColorBrush(Color.Parse("#F2F4F7"));
    private static readonly IImmutableBrush Hub = new ImmutableSolidColorBrush(Color.Parse("#2A2F38"));
    private static readonly IPen MinorTickPen = new ImmutablePen(TickInk, 1);
    private static readonly IPen MajorTickPen = new ImmutablePen(Muted, 1.2);
    private static readonly IPen HubPen = new ImmutablePen(TickInk, 1);
    private static readonly Typeface Face = new(FontFamily.Default);
    private static readonly Typeface FaceBold = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);

    private readonly NeedleAnimator _needle;
    private readonly StaticLayer _staticLayer = new();

    public RoundGauge()
    {
        _needle = new NeedleAnimator(this, 1, 0.11);
    }

    static RoundGauge()
    {
        AffectsRender<RoundGauge>(
            ValueProperty, SetpointProperty, MinimumProperty, MaximumProperty, WarnFromProperty, DangerFromProperty,
            LowWarnBelowProperty, TitleProperty, UnitProperty, DecimalsProperty, MessageProperty);
    }

    public double? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double? Setpoint
    {
        get => GetValue(SetpointProperty);
        set => SetValue(SetpointProperty, value);
    }

    public double Minimum
    {
        get => GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double? WarnFrom
    {
        get => GetValue(WarnFromProperty);
        set => SetValue(WarnFromProperty, value);
    }

    public double? DangerFrom
    {
        get => GetValue(DangerFromProperty);
        set => SetValue(DangerFromProperty, value);
    }

    public double? LowWarnBelow
    {
        get => GetValue(LowWarnBelowProperty);
        set => SetValue(LowWarnBelowProperty, value);
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Unit
    {
        get => GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    public int Decimals
    {
        get => GetValue(DecimalsProperty);
        set => SetValue(DecimalsProperty, value);
    }

    /// <summary>Ersetzt den Wert durch einen Hinweis (z. B. "nur Simulator", "Fehler").</summary>
    public string? Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    /// <summary>Zustand eines Werts gegenüber den Grenzen.</summary>
    public static GaugeState StateOf(double value, double? warnFrom, double? dangerFrom, double? lowWarnBelow) =>
        dangerFrom is { } d && value >= d ? GaugeState.Danger
        : (warnFrom is { } w && value >= w) || (lowWarnBelow is { } l && value < l) ? GaugeState.Warn
        : GaugeState.Normal;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty || change.Property == MessageProperty)
        {
            var hadValue = change.Property == ValueProperty
                ? change.OldValue is double old && !double.IsNaN(old)
                : Value is { } && Message is null;
            var value = Value ?? Minimum;
            _needle.SetEpsilon(0, Math.Max(Maximum - Minimum, 1e-6) * 0.0004);

            // Erster Wert (oder nach einem Hinweis): direkt hinspringen statt vom Anschlag zu laufen.
            _needle.SetTarget(0, double.IsNaN(value) ? Minimum : value, snap: !hadValue || Message is not null);
        }
        else if (change.Property == MinimumProperty || change.Property == MaximumProperty)
        {
            _needle.SetTarget(0, Value ?? Minimum, snap: true);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var side = Math.Min(
            double.IsInfinity(availableSize.Width) ? 220 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 220 : availableSize.Height);
        return new Size(side, side);
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 40)
        {
            return;
        }

        var center = new Point(Bounds.Width / 2, Bounds.Height / 2 + (size * 0.03));
        var radius = (size / 2) - 10;
        var thickness = Math.Max(6, size * 0.055);
        var arcRadius = radius - (thickness / 2) - 6;
        var min = Minimum;
        var max = Maximum > Minimum ? Maximum : Minimum + 1;

        // Zifferblatt (Grenzbereiche, Schiene, Skala, Titel) als zwischengespeichertes Bild.
        _staticLayer.Draw(
            context,
            this,
            Bounds.Size,
            (min, max, LowWarnBelow, WarnFrom, DangerFrom, Title),
            layer => DrawDial(layer, center, radius, thickness, arcRadius, min, max, size));

        var hasValue = Message is null && Value is { } && !double.IsNaN(Value.Value);
        var value = hasValue ? Value!.Value : min;
        var shown = hasValue ? _needle[0] : min;
        var state = hasValue ? StateOf(value, WarnFrom, DangerFrom, LowWarnBelow) : GaugeState.Normal;
        if (hasValue)
        {
            var fraction = Math.Clamp((shown - min) / (max - min), 0, 1);
            if (fraction > 0.002)
            {
                var fill = state switch
                {
                    GaugeState.Danger => Danger,
                    GaugeState.Warn => Warn,
                    _ => Accent,
                };
                DrawArc(context, center, arcRadius, StartAngle, SweepAngle * fraction, new Pen(fill, thickness, lineCap: PenLineCap.Round));
            }
        }

        // Sollwert-Marke (Dreieck außen)
        if (Setpoint is { } set && !double.IsNaN(set))
        {
            var angle = AngleOf(set, min, max);
            var tip = Polar(center, arcRadius + (thickness / 2) + 1, angle);
            var left = Polar(center, arcRadius + (thickness / 2) + 9, angle - 3.2);
            var right = Polar(center, arcRadius + (thickness / 2) + 9, angle + 3.2);
            var triangle = new StreamGeometry();
            using (var g = triangle.Open())
            {
                g.BeginFigure(tip, true);
                g.LineTo(left);
                g.LineTo(right);
                g.EndFigure(true);
            }

            context.DrawGeometry(Ink, null, triangle);
        }

        // Zeiger
        if (hasValue)
        {
            var angle = AngleOf(shown, min, max);
            var needleEnd = Polar(center, arcRadius - (thickness / 2) - 2, angle);
            var needleBack = Polar(center, size * 0.06, angle + 180);
            context.DrawLine(new Pen(Needle, Math.Max(2, size * 0.012), lineCap: PenLineCap.Round), needleBack, needleEnd);
        }

        context.DrawEllipse(Hub, HubPen, center, size * 0.045, size * 0.045);

        // Texte
        if (hasValue)
        {
            DrawCentered(context, Format(value, Decimals), size * 0.13, Ink, FaceBold, new Point(center.X, center.Y + (size * 0.19)));
        }
        else
        {
            DrawCentered(context, Message ?? "–", size * 0.075, Muted, FaceBold, new Point(center.X, center.Y + (size * 0.2)));
        }

        var unitLine = Unit;
        if (Setpoint is { } sp && !double.IsNaN(sp))
        {
            unitLine = $"{Unit} · Soll {Format(sp, Decimals)}";
        }

        DrawCentered(context, unitLine, size * 0.056, Muted, Face, new Point(center.X, center.Y + (size * 0.31)));

        var status = state switch
        {
            GaugeState.Danger => "Grenze",
            GaugeState.Warn => "Warnung",
            _ => null,
        };
        if (status is not null)
        {
            DrawCentered(context, status, size * 0.052, state == GaugeState.Danger ? Danger : Warn, FaceBold, new Point(center.X, center.Y + (size * 0.39)));
        }
    }

    private void DrawDial(DrawingContext context, Point center, double radius, double thickness, double arcRadius, double min, double max, double size)
    {
        // Grenzbereiche als dünner Außenring
        DrawZone(context, center, radius - 1.5, min, max, LowWarnBelow is { } low ? (min, low) : null, Warn);
        DrawZone(context, center, radius - 1.5, min, max, WarnFrom is { } wf ? (wf, DangerFrom ?? max) : null, Warn);
        DrawZone(context, center, radius - 1.5, min, max, DangerFrom is { } df ? (df, max) : null, Danger);

        // Schiene + Skalenstriche
        DrawArc(context, center, arcRadius, StartAngle, SweepAngle, new Pen(Track, thickness, lineCap: PenLineCap.Round));
        DrawTicks(context, center, arcRadius - (thickness / 2) - 4, min, max, size);

        // Titel nur, wenn er nicht außerhalb (z. B. als Kartenkopf) steht: oberhalb der Nabe,
        // innerhalb der Skalenbeschriftung.
        if (!string.IsNullOrEmpty(Title))
        {
            DrawCentered(context, Title, size * 0.055, Muted, Face, new Point(center.X, center.Y - (size * 0.16)));
        }
    }

    private static string Format(double value, int decimals) =>
        value.ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), German);

    private static double AngleOf(double value, double min, double max) =>
        StartAngle + (SweepAngle * Math.Clamp((value - min) / (max - min), 0, 1));

    private static Point Polar(Point center, double radius, double degrees)
    {
        var rad = degrees * Math.PI / 180;
        return new Point(center.X + (radius * Math.Cos(rad)), center.Y + (radius * Math.Sin(rad)));
    }

    private static void DrawArc(DrawingContext context, Point center, double radius, double start, double sweep, IPen pen)
    {
        if (sweep <= 0.01)
        {
            return;
        }

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            var p0 = Polar(center, radius, start);
            var p1 = Polar(center, radius, start + sweep);
            g.BeginFigure(p0, false);
            g.ArcTo(p1, new Size(radius, radius), 0, sweep > 180, SweepDirection.Clockwise);
            g.EndFigure(false);
        }

        context.DrawGeometry(null, pen, geometry);
    }

    private static void DrawZone(DrawingContext context, Point center, double radius, double min, double max, (double From, double To)? zone, IBrush brush)
    {
        if (zone is not { } z || z.To <= z.From)
        {
            return;
        }

        var a0 = AngleOf(Math.Max(min, z.From), min, max);
        var a1 = AngleOf(Math.Min(max, z.To), min, max);
        DrawArc(context, center, radius, a0, a1 - a0, new Pen(brush, 3));
    }

    private static void DrawTicks(DrawingContext context, Point center, double radius, double min, double max, double size)
    {
        var step = NiceStep((max - min) / 5);
        var minor = step / 5;
        var pen = MinorTickPen;
        var majorPen = MajorTickPen;
        var first = Math.Ceiling(min / minor) * minor;
        for (var v = first; v <= max + (minor / 2); v += minor)
        {
            var isMajor = Math.Abs((v / step) - Math.Round(v / step)) < 1e-6;
            var angle = AngleOf(v, min, max);
            var outer = Polar(center, radius, angle);
            var inner = Polar(center, radius - (isMajor ? 7 : 3.5), angle);
            context.DrawLine(isMajor ? majorPen : pen, inner, outer);
            // Die unteren Enden des Bogens (je ~35°) bleiben ohne Zahl: Dort steht der große Messwert.
            var nearEnd = angle - StartAngle < 35 || StartAngle + SweepAngle - angle < 35;
            if (isMajor && !nearEnd)
            {
                var label = Polar(center, radius - 17 - (size * 0.02), angle);
                DrawCentered(context, FormatTick(v, step), size * 0.048, Muted, Face, label);
            }
        }
    }

    private static string FormatTick(double v, double step)
    {
        if (step >= 1000 && Math.Abs(v) >= 1000)
        {
            return (v / 1000).ToString("0.#", German) + "k";
        }

        return v.ToString(step < 1 ? "0.0" : "0", German);
    }

    private static double NiceStep(double raw)
    {
        if (raw <= 0)
        {
            return 1;
        }

        var exp = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var f = raw / exp;
        var nice = f switch
        {
            < 1.5 => 1,
            < 3 => 2,
            < 7 => 5,
            _ => 10,
        };
        return nice * exp;
    }

    private static void DrawCentered(DrawingContext context, string text, double fontSize, IBrush brush, Typeface face, Point anchor) =>
        GaugeText.DrawCentered(context, text, Math.Max(8, fontSize), brush, face, anchor);
}

public enum GaugeState
{
    Normal,
    Warn,
    Danger,
}
