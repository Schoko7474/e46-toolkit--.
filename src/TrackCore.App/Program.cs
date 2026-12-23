using System.Runtime.CompilerServices;
using Avalonia;
using TrackCore.App.Rendering;
using TrackCore.App.Services;

namespace TrackCore.App;

internal static class Program
{
    // Vor Run keine Avalonia-APIs verwenden: Auch ein Fehler beim Laden von Avalonia soll gemeldet werden.
    [STAThread]
    public static int Main(string[] args)
    {
        CrashGuard.Install();
        try
        {
            return Run(args);
        }
        catch (Exception ex)
        {
            CrashGuard.Fatal("TrackCore konnte nicht starten oder weiterlaufen", ex);
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string[] args)
    {
        AppLog.Info($"{Branding.Name} {typeof(Program).Assembly.GetName().Version} gestartet");
        foreach (var note in new[] { AppFolders.MigrationNote, AppFolders.StorageNote })
        {
            if (note is not null)
            {
                AppLog.Info(note);
            }
        }

        if (args is [AppUpdater.SwapArgument, var target, var oldProcess])
        {
            return AppUpdater.Swap(target, oldProcess);
        }

        if (args.Contains(CrashGuard.TestArgument))
        {
            throw new InvalidOperationException("Absichtlicher Testfehler (--absturztest)");
        }

        _ = Task.Run(() => E46CoupeModel.Instance); // rechnet über eine Sekunde, sonst wartet das Hauptfenster darauf
        var builder = BuildAvaloniaApp();
        if (StartMarker.Begin(typeof(Program).Assembly.GetName().Version?.ToString() ?? string.Empty))
        {
            builder = builder.With(new Win32PlatformOptions
            {
                RenderingMode = [Win32RenderingMode.Software],
                CompositionMode = [Win32CompositionMode.RedirectionSurface],
            });
        }

        var exitCode = builder.StartWithClassicDesktopLifetime(args);
        StartMarker.Succeeded(); // Wer TrackCore gleich nach dem Intro schließt, hat keinen Absturz erlebt.
        return exitCode;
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
