using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using TrackCore.Diagnostics;

namespace TrackCore.App.Controls;

/// <summary>Ein Balken: Zylindernummer, Wert (null = keiner) und Bewertung.</summary>
public sealed record CylinderBar(int Cylinder, double? Value, CylinderVerdict Verdict);

/// <summary>
/// Balken je Zylinder um eine Nulllinie: nach oben Mehrmenge, nach unten Mindermenge. Der helle Bereich in der
/// Mitte ist unauffällig, die gestrichelten Linien markieren den Richtwert für Verschleiß.
/// </summary>
public sealed class CylinderBars : Control
{
    public static readonly StyledProperty<IReadOnlyList<CylinderBar>?> BarsProperty =
        AvaloniaProperty.Register<CylinderBars, IReadOnlyList<CylinderBar>?>(nameof(Bars));

    public static readonly StyledProperty<double> RangeProperty =
        AvaloniaProperty.Register<CylinderBars, double>(nameof(Range), 5);

    public static readonly StyledProperty<double> OkLimitProperty =
        AvaloniaProperty.Register<CylinderBars, double>(nameof(OkLimit));

    public static readonly StyledProperty<double> WornLimitProperty =
        AvaloniaProperty.Register<CylinderBars, double>(nameof(WornLimit));

    public static readonly StyledProperty<string> ValueFormatProperty =
        AvaloniaProperty.Register<CylinderBars, string>(nameof(ValueFormat), "+0.0;-0.0;0.0");

    private const int MaxCylinders = 12;
    private const double AxisWidth = 34;
    private const double LabelHeight = 20;

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private static readonly Typeface Regular = new("avares://TrackCore/Assets/Fonts#Barlow");
    private static readonly Typeface Bold = new("avares://TrackCore/Assets/Fonts#Barlow Semi Condensed", FontStyle.Normal, FontWeight.SemiBold);
    private static readonly IImmutableBrush Text = Brush("#EEF2F6");
    private static readonly IImmutableBrush Muted = Brush("#9AA7B6");
    private static readonly IImmutableBrush Band = Brush("#1F3DCB80");
    private static readonly IImmutableBrush Track = Brush("#202A36");
    private static readonly IImmutableBrush Idle = Brush("#5B6B7D");
    private static readonly IImmutableBrush Ok = Brush("#3DCB80");
    private static readonly IImmutableBrush Warn = Brush("#F2B33D");
    private static readonly IImmutableBrush Danger = Brush("#FF5A5F");
    private static readonly ImmutablePen Axis = new(Brush("#9AA7B6"), 1.5);
    private static readonly ImmutablePen Limit = new(Brush("#FF5A5F"), 1, new ImmutableDashStyle([4, 4], 0));

    private readonly NeedleAnimator _animator;

    static CylinderBars()
    {
        AffectsRender<CylinderBars>(BarsProperty, RangeProperty, OkLimitProperty, WornLimitProperty, ValueFormatProperty);
    }

    public CylinderBars()
    {
        _animator = new NeedleAnimator(this, MaxCylinders, 0.18);
        MinHeight = 170;
    }

    public IReadOnlyList<CylinderBar>? Bars
    {
        get => GetValue(BarsProperty);
        set => SetValue(BarsProperty, value);
    }

    /// <summary>Skalenende (gilt nach oben und unten).</summary>
    public double Range
    {
        get => GetValue(RangeProperty);
        set => SetValue(RangeProperty, value);
    }

    /// <summary>Bis zu diesem Betrag unauffällig (0 = kein Band).</summary>
    public double OkLimit
    {
        get => GetValue(OkLimitProperty);
        set => SetValue(OkLimitProperty, value);
    }

    /// <summary>Richtwert für Verschleiß (0 = keine Linie).</summary>
    public double WornLimit
    {
        get => GetValue(WornLimitProperty);
        set => SetValue(WornLimitProperty, value);
    }

    public string ValueFormat
    {
        get => GetValue(ValueFormatProperty);
        set => SetValue(ValueFormatProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != BarsProperty)
        {
            return;
        }

        var bars = Bars ?? [];
        for (var i = 0; i < Math.Min(bars.Count, MaxCylinders); i++)
        {
            _animator.SetEpsilon(i, Range / 500);
            _animator.SetTarget(i, bars[i].Value ?? 0, change.OldValue is null);
        }

        // Für Screenreader: Werte als Text.
        AutomationProperties.SetName(this, string.Join(", ", bars.Select(b => $"Zylinder {b.Cylinder}: {(b.Value is { } v ? v.ToString(ValueFormat, German) : "kein Wert")}")));
    }

    public override void Render(DrawingContext context)
    {
        var bars = Bars ?? [];
        if (bars.Count == 0 || Bounds.Width < 60 || Bounds.Height < 60)
        {
            return;
        }

        var plot = new Rect(AxisWidth, 6, Bounds.Width - AxisWidth, Bounds.Height - LabelHeight - 6);
        var zero = plot.Center.Y;
        var half = (plot.Height / 2) - 16; // Platz für die Zahl am Balkenende
        var range = Math.Max(Range, 1e-6);
        double Y(double value) => zero - (Math.Clamp(value / range, -1, 1) * half);

        if (OkLimit > 0)
        {
            context.DrawRectangle(Band, null, new Rect(plot.X, Y(OkLimit), plot.Width, Y(-OkLimit) - Y(OkLimit)));
        }

        var slot = plot.Width / bars.Count;
        var width = Math.Min(44, slot * 0.56);
        for (var i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            var x = plot.X + (slot * (i + 0.5));
            context.DrawRectangle(Track, null, new RoundedRect(new Rect(x - (width / 2), Y(range), width, Y(-range) - Y(range)), 4));
            if (bar.Value is { } value && i < MaxCylinders)
            {
                var y = Y(_animator[i]);
                var brush = bar.Verdict switch
                {
                    CylinderVerdict.Ok => Ok,
                    CylinderVerdict.Observe => Warn,
                    CylinderVerdict.Worn => Danger,
                    _ => Idle,
                };
                var top = Math.Min(y, zero);
                context.DrawRectangle(brush, null, new RoundedRect(new Rect(x - (width / 2), top, width, Math.Max(2, Math.Abs(y - zero))), 3));
                var up = _animator[i] >= 0;
                GaugeText.DrawCentered(context, value.ToString(ValueFormat, German), 14, Text, Bold, new Point(x, up ? y - 9 : y + 9));
            }
            else
            {
                GaugeText.DrawCentered(context, "–", 14, Muted, Bold, new Point(x, zero - 10));
            }

            GaugeText.DrawCentered(context, $"Zyl. {bar.Cylinder}", 12, Muted, Regular, new Point(x, Bounds.Height - (LabelHeight / 2)));
        }

        if (WornLimit > 0 && WornLimit < range)
        {
            context.DrawLine(Limit, new Point(plot.X, Y(WornLimit)), new Point(plot.Right, Y(WornLimit)));
            context.DrawLine(Limit, new Point(plot.X, Y(-WornLimit)), new Point(plot.Right, Y(-WornLimit)));
            DrawAxisLabel(context, WornLimit, Y(WornLimit));
            DrawAxisLabel(context, -WornLimit, Y(-WornLimit));
        }

        context.DrawLine(Axis, new Point(plot.X, zero), new Point(plot.Right, zero));
        DrawAxisLabel(context, 0, zero);
    }

    private static void DrawAxisLabel(DrawingContext context, double value, double y) =>
        GaugeText.DrawCentered(context, value.ToString("+0.#;-0.#;0", German), 11, Muted, Regular, new Point((AxisWidth / 2) - 2, y));

    private static ImmutableSolidColorBrush Brush(string color) => new(Color.Parse(color));
}
