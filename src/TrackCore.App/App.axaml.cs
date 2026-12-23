using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using TrackCore.App.Rendering;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;

namespace TrackCore.App;

public sealed partial class App : Application
{
    /// <summary>So viele Bedienfehler übersteht eine Sitzung; danach ist der Zustand zu zweifelhaft zum Weiterarbeiten.</summary>
    private const int MaxHandledErrors = 25;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        ModelImporter.DecodeImage = TextureDecoder.Decode;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var viewModel = CreateViewModel();
            viewModel.Notice ??= StartMarker.Note;
            _ = viewModel.State.CarModels.LoadSavedAsync();
            var window = new MainWindow { DataContext = viewModel };
            window.Opened += (_, _) =>
            {
                // Zwei Sekunden Bild: Erst dann haben Fenster und Grafiktreiber den Start wirklich überstanden.
                DispatcherTimer.RunOnce(StartMarker.Succeeded, TimeSpan.FromSeconds(2));
                KeepRunningOnErrors(viewModel);
            };
            desktop.MainWindow = window;
            desktop.ShutdownRequested += async (_, _) => await viewModel.State.DisconnectAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Lädt die Oberfläche mit den gespeicherten Einstellungen. Geht das schief, startet die App abgesichert mit
    /// Standardwerten in einem leeren Ordner; die eigenen Dateien bleiben unverändert.
    /// </summary>
    internal static MainWindowViewModel CreateViewModel(Func<MainWindowViewModel>? create = null)
    {
        try
        {
            var viewModel = (create ?? (() => new MainWindowViewModel()))();
            viewModel.Notice ??= AppFolders.StorageNote ?? RenameNote(Environment.ProcessPath);
            return viewModel;
        }
        catch (Exception ex)
        {
            var data = AppFolders.Root;
            var log = CrashGuard.Write("Start mit gespeicherten Einstellungen", ex);
            AppFolders.UseSafeFolder();
            return new MainWindowViewModel(new AppState())
            {
                Notice = $"Abgesicherter Start mit Standardwerten: Die Einstellungen in „{data}“ ließen sich nicht laden ({ex.GetBaseException().Message}). Deine Dateien sind unverändert. Einzelheiten: {log}",
            };
        }
    }

    /// <summary>
    /// Hinweis zum Umstieg: was übernommen wurde und ob die Programmdatei noch den alten Namen trägt. Der alte
    /// UPDATE.bat (bis 0.6) legt das neue Programm noch als Fluxbolt.exe ab. Der neue UPDATE.bat, den er mitbringt,
    /// schließt den Umstieg ab.
    /// </summary>
    internal static string? RenameNote(string? processPath)
    {
        var oldFile = string.Equals(Path.GetFileNameWithoutExtension(processPath), Branding.FormerName, StringComparison.OrdinalIgnoreCase)
            ? $"{Branding.FormerName} heißt jetzt {Branding.Name}. Bitte UPDATE.bat noch einmal doppelklicken: Danach heißen auch Programmdatei und Verknüpfungen {Branding.Name}."
            : null;
        var note = string.Join(' ', new[] { oldFile, AppFolders.MigrationNote }.Where(text => text is not null));
        return note.Length > 0 ? note : null;
    }

    /// <summary>Ein Fehler bei der Bedienung beendet die App nicht mehr: Er wird protokolliert und oben im Fenster gemeldet.</summary>
    private static void KeepRunningOnErrors(MainWindowViewModel viewModel)
    {
        var handled = 0;
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            if (++handled > MaxHandledErrors)
            {
                return;
            }

            e.Handled = true;
            var log = CrashGuard.Write("Fehler bei der Bedienung", e.Exception);
            viewModel.Notice = $"Unerwarteter Fehler: {e.Exception.GetBaseException().Message} Bitte TrackCore neu starten, falls etwas nicht reagiert. Einzelheiten: {log}";
        };
    }
}
