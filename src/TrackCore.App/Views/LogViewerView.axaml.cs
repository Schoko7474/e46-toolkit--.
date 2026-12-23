using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TrackCore.App.ViewModels;
using ScottPlot;
using ScottPlot.Avalonia;
using ScottPlot.Plottables;
using ScottPlot.TickGenerators;

namespace TrackCore.App.Views;

/// <summary>
/// Log-Viewer: ein Diagramm mit einer Y-Achse. Zoomen und Verschieben übernimmt ScottPlot, das Fadenkreuz schreibt die
/// Werte in die Legende darunter.
/// </summary>
public sealed partial class LogViewerView : UserControl
{
    private const string Hint = "Mausrad: zoomen, ziehen: verschieben, Maus über das Diagramm: Werte ablesen";
    private static readonly Color Surface = Color.FromHex("#18202A");
    private static readonly Color GridColor = Color.FromHex("#262F3B");
    private static readonly Color AxisInk = Color.FromHex("#98A1AD");
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly AvaPlot _control = new();
    private VerticalLine? _crosshair;
    private LogViewerViewModel? _viewModel;

    public LogViewerView()
    {
        InitializeComponent();
        var plot = _control.Plot;
        plot.FigureBackground.Color = Surface;
        plot.DataBackground.Color = Surface;
        plot.Axes.Color(AxisInk);
        plot.Axes.FrameWidth(0);
        plot.Grid.MajorLineColor = GridColor;
        plot.Grid.MajorLineWidth = 1;
        plot.XLabel("Zeit [s]", 12);
        plot.Axes.Bottom.Label.ForeColor = AxisInk;
        plot.Axes.Bottom.TickGenerator = new NumericAutomatic { LabelFormatter = v => v.ToString("0.##", German) };
        plot.Axes.Left.TickGenerator = new NumericAutomatic { LabelFormatter = v => v.ToString("#,0.##", German) };
        plot.HideLegend();
        PlotHost.Content = _control;
        _control.PointerMoved += OnPointerMoved;
        _control.PointerExited += (_, _) => ShowCursor(null);
        OpenLogButton.Click += OnOpenFile;
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>Gezeichnete Kurven (für Tests).</summary>
    internal int Curves => _control.Plot.GetPlottables<Scatter>().Count();

    /// <summary>Sichtbarer Zeitbereich (für Tests).</summary>
    internal (double Start, double End) VisibleRange
    {
        get
        {
            var limits = _control.Plot.Axes.GetLimits();
            return (limits.Left, limits.Right);
        }
    }

    /// <summary>Für Tests: Fadenkreuz setzen und Ausschnitt wählen.</summary>
    internal void ShowCursor(double? seconds)
    {
        var time = _viewModel?.SetCursor(seconds);
        LogReadout.Text = time is { } t ? $"Zeitpunkt {t.ToString("0.00", German)} s" : Hint;
        if (_crosshair is { } line)
        {
            line.IsVisible = time is not null;
            line.X = time ?? 0;
            _control.Refresh();
        }
    }

    internal void Zoom(double start, double end)
    {
        _control.Plot.Axes.SetLimitsX(start, end);
        _control.Refresh();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PlotChanged -= Draw;
        }

        _viewModel = DataContext as LogViewerViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PlotChanged += Draw;
            Draw(showAll: true);
        }
    }

    private void Draw(bool showAll)
    {
        if (_viewModel is not { } vm)
        {
            return;
        }

        var plot = _control.Plot;
        var before = plot.Axes.GetLimits();
        plot.Clear();
        _crosshair = null;
        plot.YLabel(vm.AxisLabel, 12);
        plot.Axes.Left.Label.ForeColor = AxisInk;
        if (vm.Recording is { } recording)
        {
            foreach (var row in vm.VisibleSeries)
            {
                var (xs, ys) = vm.Curve(row);
                if (xs.Length < 2)
                {
                    continue;
                }

                var line = plot.Add.Scatter(xs, ys);
                line.Color = Color.FromHex(LogViewerViewModel.Palette[row.Slot!.Value]);
                line.LineWidth = 2;
                line.MarkerSize = 0;
                line.LinePattern = row.IsSetpoint ? LinePattern.Dashed : LinePattern.Solid;
            }

            _crosshair = plot.Add.VerticalLine(0);
            _crosshair.LineColor = AxisInk;
            _crosshair.LineWidth = 1;
            _crosshair.IsVisible = false;
            _crosshair.EnableAutoscale = false;

            // Senkrecht immer alles zeigen, waagrecht den gewählten Ausschnitt behalten.
            plot.Axes.AutoScale();
            if (vm.CommonUnit is null)
            {
                plot.Axes.SetLimitsY(-4, 104);
            }

            if (showAll)
            {
                plot.Axes.SetLimitsX(recording.Seconds[0], Math.Max(recording.Seconds[^1], recording.Seconds[0] + 0.1));
            }
            else
            {
                plot.Axes.SetLimitsX(before.Left, before.Right);
            }
        }

        LogReadout.Text = Hint;
        _control.Refresh();
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        var position = e.GetPosition(_control);
        var scale = (float)_control.DisplayScale;
        ShowCursor(_control.Plot.GetCoordinates(new Pixel((float)position.X * scale, (float)position.Y * scale)).X);
    }

    private async void OnOpenFile(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not { } vm || TopLevel.GetTopLevel(this) is not { } window)
        {
            return;
        }

        try
        {
            var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Messfahrt öffnen",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Aufzeichnung (CSV)") { Patterns = ["*.csv"] }],
            });
            if (files is [var file] && file.TryGetLocalPath() is { } path)
            {
                await vm.OpenAsync(path);
            }
        }
        catch (Exception ex)
        {
            TrackCore.App.Services.AppLog.Error("Aufzeichnung öffnen", ex);
        }
    }
}
