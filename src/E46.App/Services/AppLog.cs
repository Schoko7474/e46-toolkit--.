using System.Globalization;

namespace E46.App.Services;

/// <summary>Einfaches Fehlerprotokoll unter <c>Dokumente\Fluxbolt\Logs\fluxbolt.log</c> (für Fehlermeldungen an den Entwickler).</summary>
public static class AppLog
{
    private static readonly Lock Gate = new();

    public static string FilePath => Path.Combine(AppFolders.Get(AppFolders.Logs), "fluxbolt.log");

    public static void Info(string text) => Write("INFO", text);

    public static void Error(string context, Exception ex) => Write("FEHLER", $"{context}: {ex}");

    private static void Write(string level, string text)
    {
        try
        {
            lock (Gate)
            {
                var path = FilePath;
                if (File.Exists(path) && new FileInfo(path).Length > 2_000_000)
                {
                    File.Move(path, Path.ChangeExtension(path, ".alt.log"), overwrite: true);
                }

                File.AppendAllText(path, $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} {level} {text}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Protokoll ist Komfort – nie die App deswegen stoppen.
        }
    }
}
