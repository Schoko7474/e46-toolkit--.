using System.Globalization;

namespace TrackCore.App.Services;

/// <summary>Einfaches Fehlerprotokoll unter <c>Dokumente\TrackCore\Logs\trackcore.log</c> (für Fehlermeldungen an den Entwickler).</summary>
public static class AppLog
{
    private static readonly Lock Gate = new();

    public static string FilePath => Path.Combine(AppFolders.Get(AppFolders.Logs), "trackcore.log");

    public static void Info(string text) => Write("INFO", text);

    public static void Error(string context, Exception ex) => Write("FEHLER", $"{context}: {ex}");

    private static void Write(string level, string text)
    {
        try
        {
            Append(FilePath, $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} {level} {text}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Protokoll ist Komfort – nie die App deswegen stoppen.
        }
    }

    /// <summary>Hängt Text an; ab 2 MB beginnt eine neue Datei, die alte bleibt als „….alt.log“.</summary>
    internal static void Append(string path, string text)
    {
        lock (Gate)
        {
            if (File.Exists(path) && new FileInfo(path).Length > 2_000_000)
            {
                File.Move(path, Path.ChangeExtension(path, ".alt.log"), overwrite: true);
            }

            File.AppendAllText(path, text);
        }
    }
}
