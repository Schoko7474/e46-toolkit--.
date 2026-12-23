using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;
using TrackCore.Simulator;
using TrackCore.Tuning;
using ScottPlot;
using ScottPlot.Avalonia;
using ScottPlot.Plottables;
using ScottPlot.TickGenerators;
using FontWeight = Avalonia.Media.FontWeight;
using Line = Avalonia.Controls.Shapes.Line;
using Orientation = Avalonia.Layout.Orientation;
using VerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace TrackCore.App.Views;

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

    private const string ReadoutHint = "Maus über das Diagramm: Werte je Drehzahl";

    private readonly List<DynoChart> _charts = [];
    private readonly TextBlock _powerReadout = new()
    {
        Text = ReadoutHint,
        FontSize = 12,
        Foreground = new SolidColorBrush(Avalonia.Media.Color.Parse("#C9CED6")),
        TextWrapping = TextWrapping.Wrap,
    };

    private readonly TextBlock _powerEmpty = new()
    {
        Text = "Noch keine Messung – Test-Map links wählen und „Volllast-Messung starten“. Die gestrichelte Kurve ist die Serie (150 PS / 330 Nm).",
        FontSize = 12,
        Foreground = new SolidColorBrush(Avalonia.Media.Color.Parse("#98A1AD")),
        TextWrapping = TextWrapping.Wrap,
    };

    private DynoViewModel? _viewModel;
    private string _stockLabel = "Serie 150 PS / 330 Nm";

    public DynoView()
    {
        InitializeComponent();
        BuildCharts(new DamageLimits());
    }

    private void BuildCharts(DamageLimits limits)
    {
        _charts.Clear();
        ChartHost.Children.Clear();
        PowerCard.Child = null;
        (_powerReadout.Parent as Panel)?.Children.Remove(_powerReadout);
        (_powerEmpty.Parent as Panel)?.Children.Remove(_powerEmpty);
        _charts.Add(CreateChart("Leistung", "PS", "0", p => p.PowerPs, null, null, null, big: true));
        _charts.Add(CreateChart("Drehmoment", "Nm", "0", p => p.TorqueNm, limits.TorqueNm, DamageSeverity.Warning, EngineModel.Torque, big: true));
        _charts.Add(CreateChart("Ladedruck relativ", "bar", "0.00", p => p.BoostRelBar, limits.BoostRelBar, DamageSeverity.Damage, DamageLimits.BoostRelSignal));
        var engine = limits.Vehicle.Engine;
        _charts.Add(CreateChart(engine.IsUnitInjector ? "PD-Einspritzdruck" : "Raildruck", "bar", "0", p => p.RailBar, limits.RailBar, DamageSeverity.Damage, EngineModel.RailActual));
        _charts.Add(CreateChart("Abgastemperatur", "°C", "0", p => p.EgtC, limits.EgtC, DamageSeverity.Damage, EngineModel.ExhaustTemperature));
        _charts.Add(engine.IsPetrol
            ? CreateChart("Zündwinkelrücknahme (Klopfen)", "°KW", "0.0", p => p.KnockDegrees, limits.KnockDegrees, DamageSeverity.Warning, EngineModel.KnockRetard)
            : CreateChart("Rauchtrübung", "1/m", "0.0", p => p.SootK, limits.SootK, DamageSeverity.Warning, EngineModel.Soot));
        _charts.Add(CreateChart("Abgasgegendruck", "mbar", "0", p => p.BackpressureHpa, null, null, null));
        PowerCard.Child = BuildPowerCard(limits);
        foreach (var chart in _charts.Where(c => !c.Big))
        {
            ChartHost.Children.Add(chart.Card!);
        }
    }

    /// <summary>Anzahl der Kurvenpunkte des Datenstands im ersten Diagramm (für Tests).</summary>
    internal int PlottedPoints => _charts.Count == 0 ? 0 : _charts[0].TunePoints;

    /// <summary>Anzahl der Punkte der Serienkurve (für Tests).</summary>
    internal int StockPoints => _charts.Count == 0 ? 0 : _charts[0].StockPoints;

    /// <summary>Für Tests: Fadenkreuz auf eine Drehzahl setzen.</summary>
    internal void ShowCrosshair(double rpm) => MoveCrosshair(rpm);

    /// <summary>Text der Werteanzeige eines Diagramms (für Tests; 0 und 1 teilen sich das große Diagramm).</summary>
    internal string ReadoutOf(int index) => _charts[index].Readout.Text ?? string.Empty;

    /// <summary>Großes Diagramm (für Tests und Screenshots).</summary>
    internal AvaPlot PowerPlot => _charts[0].Control;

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
        _stockLabel = string.Create(German, $"Serie {viewModel.Vehicle.Engine.PowerPs} PS / {viewModel.Vehicle.Engine.TorqueNm} Nm");
        _powerEmpty.Text = $"Noch keine Messung – Test-Map links wählen und „Volllast-Messung starten“. Die gestrichelte Kurve ist die {_stockLabel}.";
        BuildCharts(viewModel.DamageLimits);
        _viewModel.ResultChanged += UpdateCharts;
        UpdateCharts();
    }

    private Control BuildPowerCard(DamageLimits limits)
    {
        var legend = new WrapPanel { ItemSpacing = 14, LineSpacing = 4 };
        legend.Children.Add(LegendItem("Datenstand", TuneColor, false));
        legend.Children.Add(LegendItem(_stockLabel, StockColor, true));
        legend.Children.Add(LegendItem(string.Create(German, $"Warngrenze Drehmoment {limits.TorqueNm:0} Nm"), WarnColor, true));
        var header = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(4, 0, 4, 4),
            Children =
            {
                new TextBlock { Text = "Leistung und Drehmoment über Drehzahl", FontSize = 16, FontWeight = FontWeight.SemiBold },
                legend,
                _powerReadout,
                _powerEmpty,
            },
        };
        return new StackPanel { Spacing = 0, Children = { header, _charts[0].Control, _charts[1].Control } };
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
                SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(AppFolders.Get(AppFolders.Maps)),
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
                SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(AppFolders.Get(AppFolders.Maps)),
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
        string? signal,
        bool big = false)
    {
        var control = new AvaPlot { Height = big ? 250 : 210 };
        control.UserInputProcessor.Disable();
        var plot = control.Plot;
        plot.FigureBackground.Color = Surface;
        plot.DataBackground.Color = Surface;
        plot.Axes.Color(AxisInk);
        plot.Axes.FrameWidth(0);
        plot.Grid.MajorLineColor = GridColor;
        plot.Grid.MajorLineWidth = 1;
        if (!big || unit == "Nm")
        {
            plot.XLabel("Drehzahl [1/min]", 12);
        }

        plot.YLabel(big ? $"{title} [{unit}]" : unit, big ? 13 : 12);
        plot.Axes.Bottom.Label.ForeColor = AxisInk;
        plot.Axes.Left.Label.ForeColor = AxisInk;
        plot.Axes.Left.TickGenerator = new NumericAutomatic { LabelFormatter = v => v.ToString("#,##0.##", German) };
        plot.Axes.Bottom.TickGenerator = new NumericAutomatic { LabelFormatter = v => v.ToString("0", German) };
        plot.HideLegend();
        if (big)
        {
            control.PointerMoved += (_, e) => OnPointerMoved(control, e);
            control.PointerExited += (_, _) => HideCrosshair();
            return new DynoChart(title, unit, format, select, limit, severity, signal, control, _powerReadout, null, big: true);
        }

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
            Text = ReadoutHint,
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

        var chart = new DynoChart(title, unit, format, select, limit, severity, signal, control, readout, card, big: false);
        control.PointerMoved += (_, e) => OnPointerMoved(control, e);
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
        var visible = _viewModel?.VisiblePoints ?? [];
        var finished = result is not null && _viewModel?.IsAnimating != true;
        _powerEmpty.IsVisible = result is null;
        foreach (var chart in _charts)
        {
            var plot = chart.Control.Plot;
            plot.Clear();
            chart.Crosshair = null;
            chart.TunePoints = 0;
            chart.StockPoints = 0;
            if (result is null && (!chart.Big || stock is null))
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
                line.EnableAutoscale = !chart.Big;
            }

            if (stock is not null)
            {
                AddCurve(plot, stock.Points, chart.Select, StockColor, 2, dashed: true);
                chart.StockPoints = stock.Points.Count;
                if (chart.Big)
                {
                    var peak = stock.Points.MaxBy(chart.Select)!;
                    AddPeakLabel(plot, peak.Rpm, chart.Select(peak), $"Serie {chart.Select(peak).ToString(chart.Format, German)} {chart.Unit}", StockColor, below: true);
                }
            }

            if (visible.Count > 0)
            {
                AddCurve(plot, visible, chart.Select, TuneColor, chart.Big ? 3f : 2.5f, dashed: false);
                chart.TunePoints = visible.Count;
                if (chart.Big)
                {
                    var head = visible[^1];
                    var marker = plot.Add.Marker(head.Rpm, chart.Select(head));
                    marker.MarkerShape = MarkerShape.FilledCircle;
                    marker.MarkerSize = 9;
                    marker.MarkerFillColor = TuneColor;
                    marker.MarkerLineColor = Surface;
                    marker.MarkerLineWidth = 2;
                }
            }

            if (finished && result is not null)
            {
                if (chart.Big)
                {
                    var peak = result.Points.MaxBy(chart.Select)!;
                    AddPeakLabel(plot, peak.Rpm, chart.Select(peak), string.Create(German, $"{chart.Select(peak).ToString(chart.Format, German)} {chart.Unit} bei {Math.Round(peak.Rpm / 10) * 10:0} 1/min"), TuneColor, below: false);
                }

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
            }

            var crosshair = plot.Add.VerticalLine(0);
            crosshair.LineColor = CrosshairColor;
            crosshair.LineWidth = 1;
            crosshair.IsVisible = false;
            crosshair.EnableAutoscale = false;
            chart.Crosshair = crosshair;

            plot.Axes.AutoScale();
            plot.Axes.SetLimitsX(DynoRunner.StartRpm - 100, DynoRunner.EndRpm(_viewModel?.Vehicle ?? Core.Vehicles.VehicleCatalog.Default) + 100);
            var limits = plot.Axes.GetLimits();
            if (chart.Big)
            {
                // Feste Skala ab 0, damit die Kurve während der Messung nicht springt.
                var top = Math.Max(limits.Top, chart.Unit == "PS" ? 160 : 360);
                if (result is not null)
                {
                    top = Math.Max(top, result.Points.Max(chart.Select));
                }

                plot.Axes.SetLimitsY(0, top * 1.16);
            }
            else
            {
                var span = Math.Max(limits.Top - limits.Bottom, 1e-6);
                plot.Axes.SetLimitsY(Math.Max(0, limits.Bottom - (span * 0.05)), limits.Top + (span * 0.08));
            }

            chart.Readout.Text = ReadoutHint;
            chart.Control.Refresh();
        }
    }

    private static void AddPeakLabel(Plot plot, double x, double y, string text, ScottPlot.Color color, bool below)
    {
        var label = plot.Add.Text(text, x, y);
        label.LabelFontSize = 12;
        label.LabelBold = !below;
        label.LabelFontColor = below ? ScottPlot.Color.FromHex("#98A1AD") : ScottPlot.Color.FromHex("#E7E9EC");
        label.LabelBackgroundColor = Surface.WithAlpha(0.85);
        label.LabelBorderColor = color;
        label.LabelBorderWidth = 1;
        label.LabelPadding = 3;
        label.LabelAlignment = below ? Alignment.UpperCenter : Alignment.LowerCenter;
        label.OffsetY = below ? 10 : -10;
    }

    private static void AddCurve(Plot plot, IReadOnlyList<DynoPoint> points, Func<DynoPoint, double> select, ScottPlot.Color color, float width, bool dashed)
    {
        var xs = points.Select(p => p.Rpm).ToArray();
        var ys = points.Select(select).ToArray();
        var scatter = plot.Add.Scatter(xs, ys);
        scatter.Color = color;
        scatter.LineWidth = width;
        scatter.MarkerSize = 0;
        scatter.Smooth = points.Count > 2;
        if (dashed)
        {
            scatter.LinePattern = LinePattern.Dashed;
        }
    }

    private void OnPointerMoved(AvaPlot control, PointerEventArgs e)
    {
        if (_viewModel?.Result is null)
        {
            return;
        }

        var position = e.GetPosition(control);
        var scale = (float)control.DisplayScale;
        var coordinates = control.Plot.GetCoordinates(new Pixel((float)position.X * scale, (float)position.Y * scale));
        MoveCrosshair(coordinates.X);
    }

    private void MoveCrosshair(double rpm)
    {
        var points = _viewModel?.VisiblePoints;
        if (points is null || points.Count == 0)
        {
            return;
        }

        var point = points.MinBy(p => Math.Abs(p.Rpm - rpm))!;
        var index = points.ToList().IndexOf(point);
        var stockPoint = _viewModel?.StockResult is { } stock && index < stock.Points.Count ? stock.Points[index] : null;
        foreach (var chart in _charts)
        {
            if (chart.Crosshair is not { } line)
            {
                continue;
            }

            line.X = point.Rpm;
            line.IsVisible = true;
            if (!chart.Big)
            {
                var text = string.Create(German, $"{point.Rpm:0} 1/min: Datenstand {chart.Select(point).ToString(chart.Format, German)} {chart.Unit}");
                if (stockPoint is not null)
                {
                    text += $" · Serie {chart.Select(stockPoint).ToString(chart.Format, German)} {chart.Unit}";
                }

                chart.Readout.Text = text;
            }

            chart.Control.Refresh();
        }

        var power = string.Create(German, $"{point.Rpm:0} 1/min: Datenstand {point.PowerPs:0} PS / {point.TorqueNm:0} Nm");
        if (stockPoint is not null)
        {
            power += string.Create(German, $" · Serie {stockPoint.PowerPs:0} PS / {stockPoint.TorqueNm:0} Nm");
        }

        _powerReadout.Text = power;
    }

    private void HideCrosshair()
    {
        foreach (var chart in _charts)
        {
            if (chart.Crosshair is { } line)
            {
                line.IsVisible = false;
                chart.Readout.Text = ReadoutHint;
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
        Border? card,
        bool big)
    {
        public bool Big { get; } = big;

        public int StockPoints { get; set; }

        public string Title { get; } = title;

        public string Unit { get; } = unit;

        public string Format { get; } = format;

        public Func<DynoPoint, double> Select { get; } = select;

        public double? Limit { get; } = limit;

        public DamageSeverity? Severity { get; } = severity;

        public string? Signal { get; } = signal;

        public AvaPlot Control { get; } = control;

        public TextBlock Readout { get; } = readout;

        public Border? Card { get; } = card;

        public VerticalLine? Crosshair { get; set; }

        public int TunePoints { get; set; }
    }
}
