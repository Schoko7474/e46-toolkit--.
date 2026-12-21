using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using E46.App.Services;
using E46.App.ViewModels;
using E46.Simulator;
using E46.Tuning;
using ScottPlot;
using ScottPlot.Avalonia;
using ScottPlot.Plottables;
using ScottPlot.TickGenerators;
using FontWeight = Avalonia.Media.FontWeight;
using Line = Avalonia.Controls.Shapes.Line;
using Orientation = Avalonia.Layout.Orientation;
using VerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace E46.App.Views;

/// <summary>
/// Prüfstand. Sechs Diagramme über der Drehzahl (eine Größe je Diagramm, nie zwei Y-Achsen):
/// Datenstand hervorgehoben (Blau), Serie als graue Referenz, Schadensgrenze gestrichelt.
/// Ein gemeinsames Fadenkreuz zeigt beim Überfahren die Werte in allen Diagrammen.
/// </summary>
public sealed partial class DynoView : UserControl
{
    private const long MaxFileBytes = 4 * 1024 * 1024;

    // Emphasis: Datenstand im ersten Farbslot, Serie neutral grau.
    private static readonly ScottPlot.Color TuneColor = ScottPlot.Color.FromHex("#338CED");
    private static readonly ScottPlot.Color StockColor = ScottPlot.Color.FromHex("#6E7681");
    private static readonly ScottPlot.Color DangerColor = ScottPlot.Color.FromHex("#E5484D");
    private static readonly ScottPlot.Color WarnColor = ScottPlot.Color.FromHex("#F5A524");
    private static readonly ScottPlot.Color CrosshairColor = ScottPlot.Color.FromHex("#98A1AD");
    private static readonly ScottPlot.Color Surface = ScottPlot.Color.FromHex("#171A20");
    private static readonly ScottPlot.Color GridColor = ScottPlot.Color.FromHex("#262B33");
    private static readonly ScottPlot.Color AxisInk = ScottPlot.Color.FromHex("#98A1AD");
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly List<DynoChart> _charts = [];
    private DynoViewModel? _viewModel;

    public DynoView()
    {
        InitializeComponent();
        var limits = new DamageLimits();
        _charts.Add(CreateChart("Leistung", "PS", "0", p => p.PowerPs, null, null, null));
        _charts.Add(CreateChart("Drehmoment", "Nm", "0", p => p.TorqueNm, limits.TorqueNm, DamageSeverity.Warning, EngineModel.Torque));
        _charts.Add(CreateChart("Ladedruck relativ", "bar", "0.00", p => p.BoostRelBar, limits.BoostRelBar, DamageSeverity.Damage, DamageLimits.BoostRelSignal));
        _charts.Add(CreateChart("Raildruck", "bar", "0", p => p.RailBar, limits.RailBar, DamageSeverity.Damage, EngineModel.RailActual));
        _charts.Add(CreateChart("Abgastemperatur", "°C", "0", p => p.EgtC, limits.EgtC, DamageSeverity.Damage, EngineModel.ExhaustTemperature));
        _charts.Add(CreateChart("Rauchtrübung", "1/m", "0.0", p => p.SootK, limits.SootK, DamageSeverity.Warning, EngineModel.Soot));
        foreach (var chart in _charts)
        {
            ChartHost.Children.Add(chart.Card);
        }
    }

    /// <summary>Anzahl der Kurvenpunkte des Datenstands im ersten Diagramm (für Tests).</summary>
    internal int PlottedPoints => _charts.Count == 0 ? 0 : _charts[0].TunePoints;

    /// <summary>Für Tests: Fadenkreuz auf eine Drehzahl setzen.</summary>
    internal void ShowCrosshair(double rpm) => MoveCrosshair(rpm);

    /// <summary>Text der Werteanzeige eines Diagramms (für Tests).</summary>
    internal string ReadoutOf(int index) => _charts[index].Readout.Text ?? string.Empty;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not DynoViewModel viewModel || ReferenceEquals(viewModel, _viewModel))
        {
            return;
        }

        if (_viewModel is not null)
        {
            _viewModel.ResultChanged -= UpdateCharts;
        }

        _viewModel = viewModel;
        _viewModel.ResultChanged += UpdateCharts;
        UpdateCharts();
    }

    private async void OnLoadFile(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not { } vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Datenstand laden",
                AllowMultiple = false,
                SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(AppFolders.Get("Pruefstand")),
                FileTypeFilter = [new FilePickerFileType("Datenstand (*.bin)") { Patterns = ["*.bin"] }, FilePickerFileTypes.All],
            });
            if (files.Count == 0)
            {
                return;
            }

            await using var stream = await files[0].OpenReadAsync();
            if (stream.CanSeek && stream.Length > MaxFileBytes)
            {
                vm.ReportError($"{files[0].Name} ist größer als 4 MiB – das ist kein Simulator-Datenstand.");
                return;
            }

            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            vm.LoadFile(files[0].Name, buffer.ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            vm.ReportError($"Datei konnte nicht gelesen werden: {ex.Message}");
        }
    }

    private async void OnSaveFile(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not { } vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        if (vm.GetExportBytes() is not { } bytes)
        {
            vm.ReportError("Kein Datenstand zum Speichern.");
            return;
        }

        try
        {
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Datenstand speichern",
                SuggestedFileName = vm.SuggestedFileName,
                DefaultExtension = "bin",
                SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(AppFolders.Get("Pruefstand")),
                FileTypeChoices = [new FilePickerFileType("Datenstand (*.bin)") { Patterns = ["*.bin"] }],
            });
            if (file is null)
            {
                return;
            }

            await using (var stream = await file.OpenWriteAsync())
            {
                await stream.WriteAsync(bytes);
            }

            vm.ReportSaved(file.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            vm.ReportError($"Datei konnte nicht gespeichert werden: {ex.Message}");
        }
    }

    private DynoChart CreateChart(
        string title,
        string unit,
        string format,
        Func<DynoPoint, double> select,
        double? limit,
        DamageSeverity? severity,
        string? signal)
    {
        var control = new AvaPlot { Height = 210 };
        control.UserInputProcessor.Disable();
        var plot = control.Plot;
        plot.FigureBackground.Color = Surface;
        plot.DataBackground.Color = Surface;
        plot.Axes.Color(AxisInk);
        plot.Axes.FrameWidth(0);
        plot.Grid.MajorLineColor = GridColor;
        plot.Grid.MajorLineWidth = 1;
        plot.XLabel("Drehzahl [1/min]", 12);
        plot.YLabel(unit, 12);
        plot.Axes.Bottom.Label.ForeColor = AxisInk;
        plot.Axes.Left.Label.ForeColor = AxisInk;
        plot.Axes.Left.TickGenerator = new NumericAutomatic { LabelFormatter = v => v.ToString("#,##0.##", German) };
        plot.Axes.Bottom.TickGenerator = new NumericAutomatic { LabelFormatter = v => v.ToString("0", German) };
        plot.HideLegend();

        // Legende im Kopf der Karte (nicht im Plot): Datenstand, Serie, ggf. Grenze.
        var legend = new WrapPanel { ItemSpacing = 12 };
        legend.Children.Add(LegendItem("Datenstand", TuneColor, false));
        legend.Children.Add(LegendItem("Serie", StockColor, false));
        if (limit is { } l)
        {
            var color = severity == DamageSeverity.Damage ? DangerColor : WarnColor;
            var text = (severity == DamageSeverity.Damage ? "Schadensgrenze " : "Warngrenze ") + l.ToString(format, German) + " " + unit;
            legend.Children.Add(LegendItem(text, color, true));
        }

        var readout = new TextBlock
        {
            Text = "Maus über das Diagramm: Werte je Drehzahl",
            FontSize = 11,
            Foreground = new SolidColorBrush(Avalonia.Media.Color.Parse("#98A1AD")),
            TextWrapping = TextWrapping.Wrap,
        };
        var header = new StackPanel
        {
            Margin = new Thickness(4, 0, 4, 2),
            Spacing = 3,
            Children = { new TextBlock { Text = title, FontWeight = FontWeight.SemiBold }, legend, readout },
        };
        var card = new Border
        {
            Classes = { "card" },
            Padding = new Thickness(10, 10, 10, 6),
            Child = new StackPanel { Orientation = Orientation.Vertical, Children = { header, control } },
        };

        var chart = new DynoChart(title, unit, format, select, limit, severity, signal, control, readout, card);
        control.PointerMoved += (_, e) => OnPointerMoved(chart, e);
        control.PointerExited += (_, _) => HideCrosshair();
        return chart;
    }

    private static Control LegendItem(string text, ScottPlot.Color color, bool dashed)
    {
        var swatch = new Line
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(18, 0),
            Stroke = new SolidColorBrush(Avalonia.Media.Color.FromRgb(color.R, color.G, color.B)),
            StrokeThickness = 2,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (dashed)
        {
            swatch.StrokeDashArray = [2, 1.5];
        }

        var label = new TextBlock
        {
            Text = text,
            FontSize = 12,
            Foreground = new SolidColorBrush(Avalonia.Media.Color.Parse("#C9CED6")),
            VerticalAlignment = VerticalAlignment.Center,
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { swatch, label } };
    }

    private void UpdateCharts()
    {
        var result = _viewModel?.Result;
        var stock = _viewModel?.StockResult;
        foreach (var chart in _charts)
        {
            var plot = chart.Control.Plot;
            plot.Clear();
            chart.Crosshair = null;
            chart.TunePoints = 0;
            if (result is null)
            {
                chart.Control.Refresh();
                continue;
            }

            if (chart.Limit is { } limit)
            {
                var line = plot.Add.HorizontalLine(limit);
                line.LineColor = chart.Severity == DamageSeverity.Damage ? DangerColor : WarnColor;
                line.LineWidth = 1.5f;
                line.LinePattern = LinePattern.Dashed;
                line.EnableAutoscale = true;
            }

            if (stock is not null)
            {
                AddCurve(plot, stock.Points, chart.Select, StockColor, 2);
            }

            AddCurve(plot, result.Points, chart.Select, TuneColor, 2.5f);
            chart.TunePoints = result.Points.Count;

            // Grenzüberschreitungen als Punkt am Spitzenwert (Ring in Kartenfarbe trennt ihn von der Kurve).
            foreach (var ev in result.Events.Where(e => e.Limit.Signal == chart.Signal))
            {
                var marker = plot.Add.Marker(ev.AtRpm, ev.Peak);
                marker.MarkerShape = MarkerShape.FilledCircle;
                marker.MarkerSize = 10;
                marker.MarkerFillColor = ev.Limit.Severity == DamageSeverity.Damage ? DangerColor : WarnColor;
                marker.MarkerLineColor = Surface;
                marker.MarkerLineWidth = 2;
            }

            var crosshair = plot.Add.VerticalLine(0);
            crosshair.LineColor = CrosshairColor;
            crosshair.LineWidth = 1;
            crosshair.IsVisible = false;
            crosshair.EnableAutoscale = false;
            chart.Crosshair = crosshair;

            plot.Axes.AutoScale();
            plot.Axes.SetLimitsX(DynoRunner.StartRpm - 100, DynoRunner.EndRpm + 100);
            var limits = plot.Axes.GetLimits();
            var span = Math.Max(limits.Top - limits.Bottom, 1e-6);
            plot.Axes.SetLimitsY(Math.Max(0, limits.Bottom - (span * 0.05)), limits.Top + (span * 0.08));
            chart.Readout.Text = "Maus über das Diagramm: Werte je Drehzahl";
            chart.Control.Refresh();
        }
    }

    private static void AddCurve(Plot plot, IReadOnlyList<DynoPoint> points, Func<DynoPoint, double> select, ScottPlot.Color color, float width)
    {
        var xs = points.Select(p => p.Rpm).ToArray();
        var ys = points.Select(select).ToArray();
        var scatter = plot.Add.Scatter(xs, ys);
        scatter.Color = color;
        scatter.LineWidth = width;
        scatter.MarkerSize = 0;
    }

    private void OnPointerMoved(DynoChart chart, PointerEventArgs e)
    {
        if (_viewModel?.Result is null)
        {
            return;
        }

        var position = e.GetPosition(chart.Control);
        var scale = (float)chart.Control.DisplayScale;
        var coordinates = chart.Control.Plot.GetCoordinates(new Pixel((float)position.X * scale, (float)position.Y * scale));
        MoveCrosshair(coordinates.X);
    }

    private void MoveCrosshair(double rpm)
    {
        var result = _viewModel?.Result;
        if (result is null || result.Points.Count == 0)
        {
            return;
        }

        var point = result.Points.MinBy(p => Math.Abs(p.Rpm - rpm))!;
        var index = result.Points.ToList().IndexOf(point);
        var stockPoint = _viewModel?.StockResult is { } stock && index < stock.Points.Count ? stock.Points[index] : null;
        foreach (var chart in _charts)
        {
            if (chart.Crosshair is not { } line)
            {
                continue;
            }

            line.X = point.Rpm;
            line.IsVisible = true;
            var text = string.Create(German, $"{point.Rpm:0} 1/min: Datenstand {chart.Select(point).ToString(chart.Format, German)} {chart.Unit}");
            if (stockPoint is not null)
            {
                text += $" · Serie {chart.Select(stockPoint).ToString(chart.Format, German)} {chart.Unit}";
            }

            chart.Readout.Text = text;
            chart.Control.Refresh();
        }
    }

    private void HideCrosshair()
    {
        foreach (var chart in _charts)
        {
            if (chart.Crosshair is { } line)
            {
                line.IsVisible = false;
                chart.Readout.Text = "Maus über das Diagramm: Werte je Drehzahl";
                chart.Control.Refresh();
            }
        }
    }

    private sealed class DynoChart(
        string title,
        string unit,
        string format,
        Func<DynoPoint, double> select,
        double? limit,
        DamageSeverity? severity,
        string? signal,
        AvaPlot control,
        TextBlock readout,
        Border card)
    {
        public string Title { get; } = title;

        public string Unit { get; } = unit;

        public string Format { get; } = format;

        public Func<DynoPoint, double> Select { get; } = select;

        public double? Limit { get; } = limit;

        public DamageSeverity? Severity { get; } = severity;

        public string? Signal { get; } = signal;

        public AvaPlot Control { get; } = control;

        public TextBlock Readout { get; } = readout;

        public Border Card { get; } = card;

        public VerticalLine? Crosshair { get; set; }

        public int TunePoints { get; set; }
    }
}
