using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Simulator;

[assembly: AvaloniaTestApplication(typeof(TrackCore.App.Tests.TestAppBuilder))]

// Alle UI-Tests teilen den Avalonia-Thread und AppFolders.RootOverride: nacheinander ausführen.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace TrackCore.App.Tests;

public sealed class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont();
}

/// <summary>Hilfen für die UI-Tests (Fenster ohne Bildschirm, Warten, Screenshots).</summary>
internal static class Ui
{
    /// <summary>
    /// Zielordner für Screenshots: <c>TRACKCORE_SCREENSHOT_DIR</c>, sonst ein temporärer Ordner
    /// (damit normale Testläufe das Repository nicht verändern).
    /// </summary>
    public static string ScreenshotDir { get; } = CreateScreenshotDir();

    public static (MainWindow Window, MainWindowViewModel ViewModel) OpenMainWindow(SimulatorOptions? simulator = null)
    {
        AppFolders.RootOverride = Path.Combine(Path.GetTempPath(), "trackcore-app-tests", Guid.NewGuid().ToString("N"));
        var state = new AppState(simulatorOptions: simulator ?? new SimulatorOptions());
        var viewModel = new MainWindowViewModel(state);
        var window = new MainWindow { DataContext = viewModel, Width = 1440, Height = 920 };
        window.Show();
        Pump();
        return (window, viewModel);
    }

    public static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    public static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout, string what)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Zeitüberschreitung: {what}");
            }

            Pump();
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Pump();
    }

    public static async Task WaitAsync(TimeSpan duration)
    {
        var end = DateTime.UtcNow + duration;
        while (DateTime.UtcNow < end)
        {
            Pump();
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Pump();
    }

    public static T FindView<T>(Window window)
        where T : Control =>
        window.GetVisualDescendants().OfType<T>().FirstOrDefault()
        ?? throw new InvalidOperationException($"{typeof(T).Name} nicht im Fenster gefunden.");

    /// <summary>Echter Mausklick in die Mitte des Elements.</summary>
    public static void Click(Window window, Control target)
    {
        var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Pump();
    }

    public static string Screenshot(Window window, string name)
    {
        // Ein paar Render-Durchläufe, damit Layout und Diagramme fertig gezeichnet sind.
        for (var i = 0; i < 3; i++)
        {
            Pump();
        }

        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Kein Bild gerendert.");
        var path = Path.Combine(ScreenshotDir, name);
        frame.Save(path, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        return path;
    }

    /// <summary>Ein einzelnes Steuerelement scharf (2×) als Bild speichern.</summary>
    public static string SnapshotControl(Control control, string name)
    {
        Pump();
        var size = new PixelSize((int)Math.Ceiling(control.Bounds.Width * 2), (int)Math.Ceiling(control.Bounds.Height * 2));
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(size, new Vector(192, 192));

        // Zwischengespeicherte Zifferblätter in Export-Auflösung, damit das Bild scharf bleibt.
        TrackCore.App.Controls.StaticLayer.ScaleOverride = 2;
        try
        {
            bitmap.Render(control);
        }
        finally
        {
            TrackCore.App.Controls.StaticLayer.ScaleOverride = null;
        }

        var path = Path.Combine(ScreenshotDir, name);
        bitmap.Save(path, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        return path;
    }

    private static string CreateScreenshotDir()
    {
        var dir = Environment.GetEnvironmentVariable("TRACKCORE_SCREENSHOT_DIR");
        if (string.IsNullOrWhiteSpace(dir))
        {
            dir = Path.Combine(Path.GetTempPath(), "trackcore-app-tests", "screenshots");
        }

        Directory.CreateDirectory(dir);
        return dir;
    }
}
