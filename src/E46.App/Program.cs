using Avalonia;

namespace E46.App;

internal static class Program
{
    // Vor AppMain keine Avalonia-APIs verwenden.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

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
