using System.Diagnostics;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using TrackCore.App.ViewModels;
using TrackCore.Diagnostics;
using ScottPlot;
using ScottPlot.Avalonia;
using ScottPlot.Plottables;
using ScottPlot.TickGenerators;
using Line = Avalonia.Controls.Shapes.Line;
using Orientation = Avalonia.Layout.Orientation;
using VerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace TrackCore.App.Views;

/// <summary>
/// Stage-Check. Zwei Diagramme über derselben Zeitachse (nie zwei Y-Achsen): Istwert blau, Sollwert grau gestrichelt,
/// Abweichungen rot hinterlegt. Während der Fahrt die letzten 30 Sekunden, danach die ganze Fahrt.
/// </summary>
public sealed partial class StageCheckView : UserControl
{
    private const string ReadoutHint = "Maus über ein Diagramm: Werte zum Zeitpunkt";
    private const double LiveWindow = 30;
    private const int MaxPoints = 1200;

    private static readonly ScottPlot.Color ActualColor = ScottPlot.Color.FromHex("#338CED");
    private static readonly ScottPlot.Color SetColor = ScottPlot.Color.FromHex("#8B95A1");
    private static readonly ScottPlot.Color AlarmColor = ScottPlot.Color.FromHex("#FF5A5F");
    private static readonly ScottPlot.Color Surface = ScottPlot.Color.FromHex("#18202A");
    private static readonly ScottPlot.Color GridColor = ScottPlot.Color.FromHex("#262F3B");
    private static readonly ScottPlot.Color AxisInk = ScottPlot.Color.FromHex("#98A1AD");
    private static readonly TimeSpan LiveChartInterval = TimeSpan.FromMilliseconds(150);
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly Chart _boost = new("Ladedruck [hPa]", [StageTopic.Boost, StageTopic.LimpMode], 800, 2800, p => p.BoostSet, p => p.BoostActual);
    private readonly Chart _rail = new("Raildruck [bar]", [StageTopic.Rail], 0, 1800, p => p.RailSet, p => p.RailActual);
    private readonly Stopwatch _sinceDraw = Stopwatch.StartNew();
    private StageCheckViewModel? _viewModel;

    public StageCheckView()
    {
        InitializeComponent();
        BoostHost.Content = _boost.Control;
        RailHost.Content = _rail.Control;
        foreach (var chart in new[] { _boost, _rail })
        {
            chart.Control.PointerMoved += (_, e) => OnPointerMoved(chart, e);
            chart.Control.PointerExited += (_, _) => HideCrosshair();
        }

        ChartLegend.Content = new WrapPanel
        {
            ItemSpacing = 16,
            Children =
            {
                LegendItem("Ist", new Line { StrokeThickness = 2, Stroke = Brush(ActualColor) }),
                LegendItem("Soll", new Line { StrokeThickness = 2, Stroke = Brush(SetColor), StrokeDashArray = [2, 1.5] }),
                LegendItem("Abweichung", new Line { StrokeThickness = 10, Stroke = Brush(AlarmColor, 0x50) }),
            },
        };
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>Gezeichnete Punkte je Diagramm (für Tests).</summary>
    internal (int Boost, int Rail) ChartPoints => (_boost.Points, _rail.Points);

    /// <summary>Rot hinterlegte Abschnitte im Ladedruck-Diagramm (für Tests).</summary>
    internal int BoostAlarms => _boost.Alarms;

    internal string Readout => ChartReadout.Text ?? string.Empty;

    /// <summary>Für Tests: Fadenkreuz auf einen Zeitpunkt setzen.</summary>
    internal void ShowCrosshair(double seconds) => MoveCrosshair(seconds);

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.ChartChanged -= OnChartChanged;
        }

        _viewModel = DataContext as StageCheckViewModel;
        if (_viewModel is not null)
        {
            _viewModel.ChartChanged += OnChartChanged;
            Draw();
        }
    }

    private void OnChartChanged()
    {
        if (_viewModel?.IsRunning != true || _sinceDraw.Elapsed >= LiveChartInterval)
        {
            Draw();
        }
    }

    private void Draw()
    {
        if (_viewModel is not { } vm)
        {
            return;
        }

        _sinceDraw.Restart();
        var end = vm.Points.Count > 0 ? vm.Points[^1].Seconds : 0;
        var start = vm.IsRunning ? Math.Max(0, end - LiveWindow) : 0;
        end = Math.Max(end, start + (vm.IsRunning || vm.Points.Count == 0 ? LiveWindow : 1));
        ChartReadout.Text = ReadoutHint;
        _boost.Draw(vm.Points, vm.StageEvents, start, end);
        _rail.Draw(vm.Points, vm.StageEvents, start, end);
    }

    private void OnPointerMoved(Chart chart, PointerEventArgs e)
    {
        var position = e.GetPosition(chart.Control);
        var scale = (float)chart.Control.DisplayScale;
        MoveCrosshair(chart.Control.Plot.GetCoordinates(new Pixel((float)position.X * scale, (float)position.Y * scale)).X);
    }

    private void MoveCrosshair(double seconds)
    {
        if (_viewModel is not { IsRunning: false } vm || vm.Points.Count < 2 || seconds < 0 || seconds > vm.Points[^1].Seconds)
        {
            return;
        }

        var point = vm.Points.MinBy(p => Math.Abs(p.Seconds - seconds));
        _boost.ShowCrosshair(point.Seconds);
        _rail.ShowCrosshair(point.Seconds);
        var parts = new List<string>();
        if (vm.HasBoost)
        {
            parts.Add($"Ladedruck Soll {Text(point.BoostSet)}, Ist {Text(point.BoostActual)} hPa");
        }

        if (vm.HasRail)
        {
            parts.Add($"Raildruck Soll {Text(point.RailSet)}, Ist {Text(point.RailActual)} bar");
        }

        ChartReadout.Text = $"{point.Seconds.ToString("0.0", German)} s: {string.Join(" · ", parts)}";

        static string Text(double? value) => value?.ToString("0", German) ?? "–";
    }

    private void HideCrosshair()
    {
        _boost.HideCrosshair();
        _rail.HideCrosshair();
        ChartReadout.Text = ReadoutHint;
    }

    private static SolidColorBrush Brush(ScottPlot.Color color, byte alpha = 0xFF) => new(Avalonia.Media.Color.FromArgb(alpha, color.R, color.G, color.B));

    private static StackPanel LegendItem(string text, Line swatch)
    {
        swatch.StartPoint = new Avalonia.Point(0, 0);
        swatch.EndPoint = new Avalonia.Point(18, 0);
        swatch.VerticalAlignment = VerticalAlignment.Center;
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { swatch, new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center } },
        };
    }

    /// <summary>Ein Diagramm mit Soll, Ist und hinterlegten Abweichungen.</summary>
    private sealed class Chart
    {
        private readonly StageTopic[] _topics;
        private readonly double _low;
        private readonly double _high;
        private readonly Func<StagePoint, double?> _set;
        private readonly Func<StagePoint, double?> _actual;
        private VerticalLine? _crosshair;

        public Chart(string label, StageTopic[] topics, double low, double high, Func<StagePoint, double?> set, Func<StagePoint, double?> actual)
        {
            (_topics, _low, _high, _set, _actual) = (topics, low, high, set, actual);
            Control.UserInputProcessor.Disable();
            var plot = Control.Plot;
            plot.FigureBackground.Color = Surface;
            plot.DataBackground.Color = Surface;
            plot.Axes.Color(AxisInk);
            plot.Axes.FrameWidth(0);
            plot.Grid.MajorLineColor = GridColor;
            plot.Grid.MajorLineWidth = 1;
            plot.XLabel("Zeit [s]", 12);
            plot.YLabel(label, 12);
            plot.Axes.Bottom.Label.ForeColor = AxisInk;
            plot.Axes.Left.Label.ForeColor = AxisInk;
            plot.Axes.Bottom.TickGenerator = new NumericAutomatic { LabelFormatter = v => v.ToString("0.#", German) };
            plot.Axes.Left.TickGenerator = new NumericAutomatic { LabelFormatter = v => v.ToString("0", German) };

            // Gleicher Platz für die Beschriftung, damit beide Zeitachsen genau übereinander liegen.
            plot.Axes.Left.MinimumSize = 64;
            plot.Axes.Left.MaximumSize = 64;
            plot.HideLegend();
        }

        public AvaPlot Control { get; } = new();

        public int Points { get; private set; }

        public int Alarms { get; private set; }

        public void Draw(IReadOnlyList<StagePoint> points, IReadOnlyList<StageEvent> events, double start, double end)
        {
            var plot = Control.Plot;
            plot.Clear();
            Alarms = 0;
            foreach (var e in events.Where(e => _topics.Contains(e.Topic) && e.Severity != StageSeverity.Hint && e.Seconds + e.Duration >= start))
            {
                var span = plot.Add.HorizontalSpan(e.Seconds, e.Seconds + Math.Max(e.Duration, 0.2));
                span.FillStyle.Color = AlarmColor.WithAlpha(0.28);
                span.LineStyle.Width = 0;
                Alarms++;
            }

            var set = Add(plot, points, _set, start, SetColor, dashed: true);
            var actual = Add(plot, points, _actual, start, ActualColor, dashed: false);
            Points = actual.Count;
            var crosshair = plot.Add.VerticalLine(0);
            crosshair.LineColor = AxisInk;
            crosshair.LineWidth = 1;
            crosshair.IsVisible = false;
            crosshair.EnableAutoscale = false;
            _crosshair = crosshair;
            var top = Math.Max(_high, set.Concat(actual).DefaultIfEmpty(0).Max() * 1.05);
            plot.Axes.SetLimits(start, end, _low, top);
            Control.Refresh();
        }

        public void ShowCrosshair(double seconds)
        {
            if (_crosshair is { } line)
            {
                line.X = seconds;
                line.IsVisible = true;
                Control.Refresh();
            }
        }

        public void HideCrosshair()
        {
            if (_crosshair is { IsVisible: true } line)
            {
                line.IsVisible = false;
                Control.Refresh();
            }
        }

        private static List<double> Add(Plot plot, IReadOnlyList<StagePoint> points, Func<StagePoint, double?> value, double start, ScottPlot.Color color, bool dashed)
        {
            var visible = points.Where(p => p.Seconds >= start && value(p) is not null).ToList();
            if (visible.Count < 2)
            {
                return [];
            }

            var step = Math.Max(1, visible.Count / MaxPoints);
            visible = [.. visible.Where((_, i) => i % step == 0 || i == visible.Count - 1)];
            var ys = visible.Select(p => value(p)!.Value).ToList();
            var line = plot.Add.Scatter(visible.Select(p => p.Seconds).ToArray(), ys.ToArray());
            line.Color = color;
            line.LineWidth = dashed ? 2 : 2.5f;
            line.MarkerSize = 0;
            if (dashed)
            {
                line.LinePattern = LinePattern.Dashed;
            }

            return ys;
        }
    }
}
