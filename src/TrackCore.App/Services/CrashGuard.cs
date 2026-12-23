using System.Globalization;
using System.Runtime.InteropServices;

namespace TrackCore.App.Services;

/// <summary>
/// Schutznetz: Jeder Fehler, der die App beenden würde, landet in <c>Dokumente\TrackCore\Logs\crash.log</c> und
/// wird als Windows-Meldung angezeigt. Die App verschwindet damit nie lautlos.
/// </summary>
public static class CrashGuard
{
    public const string FileName = "crash.log";

    /// <summary>Startparameter, der absichtlich einen Startfehler auslöst (prüft Protokoll und Meldung, auch im CI).</summary>
    public const string TestArgument = "--absturztest";

    private static int _reported;

    /// <summary>Muss die erste Anweisung des Programms sein.</summary>
    public static void Install()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Fatal("Unbehandelter Fehler", e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => AppLog.Error("Hintergrundaufgabe", e.Exception);
    }

    /// <summary>Protokolliert den Fehler, der die App beendet, und zeigt ihn an (nur den ersten; Folgefehler nur ins Protokoll).</summary>
    public static void Fatal(string context, object error)
    {
        var path = Write(context, error);
        if (Interlocked.Exchange(ref _reported, 1) != 0)
        {
            return;
        }

        var cause = error is Exception ex ? $"{ex.GetBaseException().GetType().Name}: {ex.GetBaseException().Message}" : error.ToString();
        var text = $"{Branding.Name} musste beendet werden.\n\n{context}:\n{cause}\n\n" +
                   (path is null ? "Das Protokoll konnte nicht geschrieben werden." : $"Einzelheiten stehen in:\n{path}");
        if (OperatingSystem.IsWindows())
        {
            const uint iconError = 0x10, taskModal = 0x2000, foreground = 0x10000, topmost = 0x40000; // auch vor dem Intro
            _ = MessageBoxW(0, text, $"{Branding.Name} – Fehler", iconError | taskModal | foreground | topmost);
        }
        else
        {
            Console.Error.WriteLine(text);
        }
    }

    /// <summary>Schreibt den Fehler ins Absturzprotokoll; ist der Datenordner nicht benutzbar, nach <c>%LOCALAPPDATA%</c> oder TEMP.</summary>
    /// <returns>Pfad der Datei oder null.</returns>
    public static string? Write(string context, object error)
    {
        var entry = string.Create(
            CultureInfo.InvariantCulture,
            $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss} {Branding.Name} {typeof(CrashGuard).Assembly.GetName().Version} · {RuntimeInformation.OSDescription} · {CultureInfo.CurrentCulture.Name}{Environment.NewLine}{context}: {error}{Environment.NewLine}{Environment.NewLine}");
        foreach (var folder in (Func<string>[])[() => AppFolders.Get(AppFolders.Logs), () => Path.Combine(AppFolders.Local, AppFolders.Logs), Path.GetTempPath])
        {
            try
            {
                var path = Path.Combine(Directory.CreateDirectory(folder()).FullName, FileName);
                AppLog.Append(path, entry);
                return path;
            }
            catch (Exception)
            {
                // Hier darf nichts mehr scheitern: nächsten Ordner versuchen.
            }
        }

        return null;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(nint window, string text, string caption, uint type);
}
