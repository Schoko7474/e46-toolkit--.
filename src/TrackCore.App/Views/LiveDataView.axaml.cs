using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using TrackCore.App.ViewModels;
using TrackCore.Core.Profiles;
using TrackCore.Diagnostics;
using ScottPlot;
using ScottPlot.Avalonia;
using ScottPlot.Plottables;
using ScottPlot.TickGenerators;
using Orientation = Avalonia.Layout.Orientation;
using VerticalAlignment = Avalonia.Layout.VerticalAlignment;
using FontWeight = Avalonia.Media.FontWeight;
using Line = Avalonia.Controls.Shapes.Line;

namespace TrackCore.App.Views;

/// <summary>
/// Live-Daten-Ansicht. Die Diagramme werden im Code aufgebaut (ScottPlot), weil sich ihre
/// Anzahl mit der Messwert-Auswahl ändert: ein Diagramm je Größe/Einheit, nie zwei Y-Achsen.
/// </summary>
public sealed partial class LiveDataView : UserControl
{
    // Kategorische Farben (für dunklen Hintergrund geprüft, feste Reihenfolge):
    // Blau, Orange, Türkis, Gelb. Die Farbe hängt am Messwert, nicht an der Auswahl.
    private static readonly string[] SeriesColors = ["#338CED", "#E76624", "#00A888", "#D28E05"];

    private static readonly ScottPlot.Color Surface = ScottPlot.Color.FromHex("#171A20");
    private static readonly ScottPlot.Color Grid = ScottPlot.Color.FromHex("#262B33");
    private static readonly ScottPlot.Color AxisInk = ScottPlot.Color.FromHex("#98A1AD");
    private static readonly ScottPlot.Color TextInk = ScottPlot.Color.FromHex("#E7E9EC");

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private const double KeepSeconds = 130;

    private readonly List<ChartPanel> _charts = [];
    private readonly DispatcherTimer _refreshTimer;
    private LiveDataViewModel? _viewModel;
    private double _latestSeconds;
    private bool _dirty;

    public LiveDataView()
    {
        InitializeComponent();
        _refreshTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Render, (_, _) => RefreshCharts());
    }

    /// <summary>Anzahl der aktuell angezeigten Diagramme (für Tests).</summary>
    internal int ChartCount => _charts.Count;

    /// <summary>Anzahl der Datenpunkte im ersten Diagramm (für Tests).</summary>
    internal int FirstChartPoints => _charts.Count == 0 ? 0 : _charts[0].Series.Sum(s => s.Xs.Count);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _refreshTimer.Start();
        _dirty = true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _refreshTimer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        // Beim Seitenwechsel wird der DataContext kurz auf null gesetzt. Die Ansicht bleibt
        // dann am ViewModel angemeldet, damit die Diagramme ihre Daten behalten.
        if (DataContext is not LiveDataViewModel viewModel || ReferenceEquals(viewModel, _viewModel))
        {
            return;
        }

        if (_viewModel is not null)
        {
            _viewModel.SampleReceived -= OnSample;
            _viewModel.ChartsReset -= RebuildCharts;
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        _viewModel = viewModel;
        _viewModel.SampleReceived += OnSample;
        _viewModel.ChartsReset += RebuildCharts;
        _viewModel.PropertyChanged += OnViewModelChanged;
        RebuildCharts();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LiveDataViewModel.WindowSeconds))
        {
            _dirty = true;
        }
    }

    private void RebuildCharts()
    {
        ChartHost.Children.Clear();
        _charts.Clear();
        _latestSeconds = 0;
        if (_viewModel is null)
        {
            return;
        }

        var selected = _viewModel.SelectedMeasurements.Select(m => m.Definition).ToList();
        var all = _viewModel.Measurements.Select(m => m.Definition).ToList();
        foreach (var chart in _viewModel.Charts)
        {
            // Feste Reihenfolge je Diagramm: Ist-Werte zuerst, Sollwerte danach.
            var members = all
                .Where(m => m.Chart == chart.Id)
                .OrderBy(m => m.Id.EndsWith("_set", StringComparison.Ordinal) ? 1 : 0)
                .ToList();
            if (!members.Any(selected.Contains))
            {
                continue;
            }

            var panel = CreatePanel(chart, members, selected);
            _charts.Add(panel);
            ChartHost.Children.Add(panel.Card);
        }

        _dirty = true;
    }

    private static ChartPanel CreatePanel(ChartDefinition chart, List<MeasurementDefinition> members, List<MeasurementDefinition> selected)
    {
        var plotControl = new AvaPlot { Height = 190 };
        plotControl.UserInputProcessor.Disable();
        var plot = plotControl.Plot;
        plot.FigureBackground.Color = Surface;
        plot.DataBackground.Color = Surface;
        plot.Axes.Color(AxisInk);
        plot.Axes.FrameWidth(0);
        plot.Grid.MajorLineColor = Grid;
        plot.Grid.MajorLineWidth = 1;
        plot.XLabel("Zeit [s]", 12);
        plot.YLabel(chart.Unit, 12);
        plot.Axes.Bottom.Label.ForeColor = AxisInk;
        plot.Axes.Left.Label.ForeColor = AxisInk;
        plot.Axes.Left.TickGenerator = new NumericAutomatic { LabelFormatter = FormatTick };
        plot.Axes.Bottom.TickGenerator = new NumericAutomatic { LabelFormatter = FormatTick };

        var series = new List<ChartSeries>();
        for (var i = 0; i < members.Count; i++)
        {
            var definition = members[i];
            if (!selected.Contains(definition))
            {
                continue;
            }

            var xs = new List<double>();
            var ys = new List<double>();
            var scatter = plot.Add.Scatter(xs, ys);
            scatter.MarkerSize = 0;
            scatter.LineWidth = 2;
            scatter.Color = ScottPlot.Color.FromHex(SeriesColors[i % SeriesColors.Length]);
            scatter.LegendText = definition.Name;
            if (definition.Id.EndsWith("_set", StringComparison.Ordinal))
            {
                // Sollwert zusätzlich gestrichelt, damit er nicht nur an der Farbe erkennbar ist.
                scatter.LinePattern = LinePattern.Dashed;
            }

            series.Add(new ChartSeries(definition, xs, ys, scatter));
        }

        // Legende als Kopfzeile über dem Diagramm statt im Plot: verdeckt keine Kurven.
        plot.HideLegend();
        var header = new StackPanel { Margin = new Thickness(4, 0, 4, 2), Spacing = 2 };
        header.Children.Add(new TextBlock { Text = chart.Title, FontWeight = FontWeight.SemiBold });
        if (series.Count >= 2)
        {
            var legend = new WrapPanel { ItemSpacing = 12 };
            foreach (var s in series)
            {
                legend.Children.Add(CreateLegendItem(s));
            }

            header.Children.Add(legend);
        }

        var card = new Border
        {
            Classes = { "card" },
            Padding = new Thickness(10, 10, 10, 6),
            Margin = new Thickness(0, 0, 8, 8),
            Child = new StackPanel { Children = { header, plotControl }, Orientation = Orientation.Vertical },
        };
        return new ChartPanel(chart, plotControl, series, card);
    }

    private static Control CreateLegendItem(ChartSeries series)
    {
        var color = series.Plottable.Color;
        var swatch = new Line
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(18, 0),
            Stroke = new SolidColorBrush(Avalonia.Media.Color.FromRgb(color.R, color.G, color.B)),
            StrokeThickness = 2,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (series.Plottable.LinePattern.Equals(LinePattern.Dashed))
        {
            swatch.StrokeDashArray = [2, 1.5];
        }

        var label = new TextBlock
        {
            Text = series.Definition.Name,
            FontSize = 12,
            Foreground = new SolidColorBrush(Avalonia.Media.Color.Parse("#C9CED6")),
            VerticalAlignment = VerticalAlignment.Center,
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { swatch, label } };
    }

    private static string FormatTick(double value) => value.ToString("#,##0.##", German);

    private void OnSample(LiveSample sample)
    {
        _latestSeconds = sample.Seconds;
        foreach (var chart in _charts)
        {
            foreach (var s in chart.Series)
            {
                if (!sample.Values.TryGetValue(s.Definition.Id, out var value))
                {
                    continue;
                }

                s.Xs.Add(sample.Seconds);
                s.Ys.Add(value);
                var drop = 0;
                while (drop < s.Xs.Count && s.Xs[drop] < sample.Seconds - KeepSeconds)
                {
                    drop++;
                }

                if (drop > 0)
                {
                    s.Xs.RemoveRange(0, drop);
                    s.Ys.RemoveRange(0, drop);
                }
            }
        }

        _dirty = true;
    }

    private void RefreshCharts()
    {
        if (!_dirty || _viewModel is null)
        {
            return;
        }

        _dirty = false;
        double window = _viewModel.WindowSeconds;
        var xMax = Math.Max(window, _latestSeconds);
        var xMin = xMax - window;
        foreach (var chart in _charts)
        {
            var (yMin, yMax) = ComputeYRange(chart, xMin);
            chart.Control.Plot.Axes.SetLimits(xMin, xMax, yMin, yMax);
            chart.Control.Refresh();
        }
    }

    /// <summary>
    /// Y-Bereich aus den sichtbaren Werten (mit Rand), aber nie enger als 10 % des
    /// Messbereichs aus dem Profil – sonst wird Sensorrauschen zur Achterbahn.
    /// </summary>
    private static (double Min, double Max) ComputeYRange(ChartPanel chart, double xMin)
    {
        var profileMin = chart.Series.Min(s => s.Definition.Min);
        var profileMax = chart.Series.Max(s => s.Definition.Max);
        var minSpan = Math.Max((profileMax - profileMin) * 0.1, 1);

        var lo = double.PositiveInfinity;
        var hi = double.NegativeInfinity;
        foreach (var s in chart.Series)
        {
            for (var i = 0; i < s.Xs.Count; i++)
            {
                if (s.Xs[i] < xMin)
                {
                    continue;
                }

                lo = Math.Min(lo, s.Ys[i]);
                hi = Math.Max(hi, s.Ys[i]);
            }
        }

        if (double.IsInfinity(lo))
        {
            return (profileMin, profileMax);
        }

        var span = Math.Max(hi - lo, minSpan);
        var mid = (hi + lo) / 2;
        var half = span / 2 * 1.12;
        return (mid - half, mid + half);
    }

    private sealed record ChartSeries(MeasurementDefinition Definition, List<double> Xs, List<double> Ys, Scatter Plottable);

    private sealed record ChartPanel(ChartDefinition Definition, AvaPlot Control, List<ChartSeries> Series, Border Card);
}
