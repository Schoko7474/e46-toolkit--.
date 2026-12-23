using System.Diagnostics;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using TrackCore.App.ViewModels;
using TrackCore.Tuning;
using ScottPlot;
using ScottPlot.Avalonia;
using ScottPlot.Plottables;
using ScottPlot.TickGenerators;
using Line = Avalonia.Controls.Shapes.Line;
using Orientation = Avalonia.Layout.Orientation;
using VerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace TrackCore.App.Views;

/// <summary>
/// Performance-Timer. Ein Diagramm Geschwindigkeit über Zeit: gewählter Datenstand hervorgehoben (Blau),
/// Serie als graue, gestrichelte Referenz – dieselbe Farblogik wie im Prüfstand.
/// </summary>
public sealed partial class PerformanceView : UserControl
{
    private const string ReadoutHint = "Maus über das Diagramm: Geschwindigkeit zum Zeitpunkt";
    private const int MaxPoints = 600;

    private static readonly ScottPlot.Color TuneColor = ScottPlot.Color.FromHex("#338CED");
    private static readonly ScottPlot.Color StockColor = ScottPlot.Color.FromHex("#8B95A1");
    private static readonly ScottPlot.Color Surface = ScottPlot.Color.FromHex("#18202A");
    private static readonly ScottPlot.Color GridColor = ScottPlot.Color.FromHex("#262F3B");
    private static readonly ScottPlot.Color AxisInk = ScottPlot.Color.FromHex("#98A1AD");
    private static readonly TimeSpan LiveChartInterval = TimeSpan.FromMilliseconds(80);
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly AvaPlot _chart = new();
    private readonly TextBlock _curveLabel = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _stockLabel = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Control _stockLegend;
    private readonly Stopwatch _sinceDraw = Stopwatch.StartNew();
    private PerformanceViewModel? _viewModel;
    private VerticalLine? _crosshair;

    public PerformanceView()
    {
        InitializeComponent();
        _chart.UserInputProcessor.Disable();
        var plot = _chart.Plot;
        plot.FigureBackground.Color = Surface;
        plot.DataBackground.Color = Surface;
        plot.Axes.Color(AxisInk);
        plot.Axes.FrameWidth(0);
        plot.Grid.MajorLineColor = GridColor;
        plot.Grid.MajorLineWidth = 1;
        plot.XLabel("Zeit seit dem Anrollen [s]", 12);
        plot.YLabel("Geschwindigkeit [km/h]", 12);
        plot.Axes.Bottom.Label.ForeColor = AxisInk;
        plot.Axes.Left.Label.ForeColor = AxisInk;
        plot.Axes.Bottom.TickGenerator = new NumericAutomatic { LabelFormatter = v => v.ToString("0.#", German) };
        plot.Axes.Left.TickGenerator = new NumericFixedInterval(20) { LabelFormatter = v => v.ToString("0", German) };
        plot.HideLegend();
        _chart.PointerMoved += OnPointerMoved;
        _chart.PointerExited += (_, _) => HideCrosshair();
        ChartHost.Content = _chart;

        _stockLegend = LegendItem(_stockLabel, StockColor, dashed: true);
        ChartLegend.Content = new WrapPanel
        {
            ItemSpacing = 16,
            Children = { LegendItem(_curveLabel, TuneColor, dashed: false), _stockLegend },
        };
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>Punkte der hervorgehobenen Kurve (für Tests).</summary>
    internal int CurvePoints { get; private set; }

    /// <summary>Punkte der Serienkurve (für Tests).</summary>
    internal int StockPoints { get; private set; }

    /// <summary>Text der Werteanzeige (für Tests).</summary>
    internal string Readout => ChartReadout.Text ?? string.Empty;

    /// <summary>Für Tests: Fadenkreuz auf einen Zeitpunkt setzen.</summary>
    internal void ShowCrosshair(double seconds) => MoveCrosshair(seconds);

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.ChartChanged -= OnChartChanged;
        }

        _viewModel = DataContext as PerformanceViewModel;
        if (_viewModel is not null)
        {
            _viewModel.ChartChanged += OnChartChanged;
            Draw();
        }
    }

    private void OnChartChanged()
    {
        // Während des Laufs reicht ein Bild alle 80 ms, sonst sofort.
        if (_viewModel?.Phase != PerformancePhase.Running || _sinceDraw.Elapsed >= LiveChartInterval)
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
        var plot = _chart.Plot;
        plot.Clear();
        var target = vm.TargetKmh;
        var stock = Until(vm.StockCurve, target);
        var curve = Until(vm.Curve, target);

        // Ist die Serie selbst gewählt und nur berechnet, lägen zwei gleiche Kurven übereinander.
        var showStock = stock.Count > 1 && (vm.CurveIsDriven || !ReferenceEquals(vm.StockCurve, vm.Curve));
        StockPoints = showStock ? Add(plot, stock, StockColor, 2, dashed: true) : 0;
        CurvePoints = curve.Count > 1 ? Add(plot, curve, TuneColor, 2.5f, dashed: false) : 0;
        _stockLegend.IsVisible = showStock;
        _curveLabel.Text = vm.CurveLabel;
        _stockLabel.Text = vm.StockCurveLabel;

        var crosshair = plot.Add.VerticalLine(0);
        crosshair.LineColor = AxisInk;
        crosshair.LineWidth = 1;
        crosshair.IsVisible = false;
        crosshair.EnableAutoscale = false;
        _crosshair = crosshair;
        ChartReadout.Text = ReadoutHint;

        // Feste Achsen, damit die Kurve während des Laufs nicht springt.
        var end = Math.Max(stock.Count > 0 ? stock[^1].Time : 10, curve.Count > 0 ? curve[^1].Time : 0);
        plot.Axes.SetLimits(0, end * 1.03, 0, target * 1.08);
        _chart.Refresh();
    }

    private static List<SpeedSample> Until(IReadOnlyList<SpeedSample> samples, double targetKmh)
    {
        var result = new List<SpeedSample>();
        foreach (var sample in samples)
        {
            result.Add(sample);
            if (sample.SpeedKmh >= targetKmh)
            {
                break;
            }
        }

        return result;
    }

    private static int Add(Plot plot, List<SpeedSample> samples, ScottPlot.Color color, float width, bool dashed)
    {
        var step = Math.Max(1, samples.Count / MaxPoints);
        var points = samples.Where((_, i) => i % step == 0 || i == samples.Count - 1).ToList();
        var line = plot.Add.Scatter(points.Select(p => p.Time).ToArray(), points.Select(p => p.SpeedKmh).ToArray());
        line.Color = color;
        line.LineWidth = width;
        line.MarkerSize = 0;
        if (dashed)
        {
            line.LinePattern = LinePattern.Dashed;
        }

        return points.Count;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        var position = e.GetPosition(_chart);
        var scale = (float)_chart.DisplayScale;
        MoveCrosshair(_chart.Plot.GetCoordinates(new Pixel((float)position.X * scale, (float)position.Y * scale)).X);
    }

    private void MoveCrosshair(double seconds)
    {
        if (_viewModel is not { } vm || _crosshair is not { } line || vm.IsBusy || vm.Curve.Count < 2)
        {
            return;
        }

        var time = Math.Clamp(seconds, 0, _chart.Plot.Axes.GetLimits().Right);
        line.X = time;
        line.IsVisible = true;
        var text = string.Create(German, $"{time:0.0} s: {vm.SelectedMap.Title} {SpeedAt(vm.Curve, time)}");
        if (StockPoints > 0)
        {
            text += $" · Serie {SpeedAt(vm.StockCurve, time)}";
        }

        ChartReadout.Text = text;
        _chart.Refresh();
    }

    private static string SpeedAt(IReadOnlyList<SpeedSample> samples, double time)
    {
        if (samples.Count == 0 || time > samples[^1].Time)
        {
            return "–";
        }

        return samples.First(s => s.Time >= time).SpeedKmh.ToString("0", German) + " km/h";
    }

    private void HideCrosshair()
    {
        if (_crosshair is { IsVisible: true } line)
        {
            line.IsVisible = false;
            ChartReadout.Text = ReadoutHint;
            _chart.Refresh();
        }
    }

    private static StackPanel LegendItem(TextBlock label, ScottPlot.Color color, bool dashed)
    {
        var swatch = new Line
        {
            StartPoint = new Avalonia.Point(0, 0),
            EndPoint = new Avalonia.Point(18, 0),
            Stroke = new SolidColorBrush(Avalonia.Media.Color.FromRgb(color.R, color.G, color.B)),
            StrokeThickness = 2,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (dashed)
        {
            swatch.StrokeDashArray = [2, 1.5];
        }

        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { swatch, label } };
    }
}
