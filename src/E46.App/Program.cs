using Avalonia;
using E46.App.Services;

namespace E46.App;

internal static class Program
{
    // Vor AppMain keine Avalonia-APIs verwenden.
    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                AppLog.Error("Unbehandelter Fehler", ex);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => AppLog.Error("Hintergrundaufgabe", e.Exception);
        AppLog.Info($"{Branding.Name} {typeof(Program).Assembly.GetName().Version} gestartet");
        if (AppFolders.MigrationNote is { } note)
        {
            AppLog.Info(note);
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Wird auch vom Designer und von den Headless-Tests benutzt.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
