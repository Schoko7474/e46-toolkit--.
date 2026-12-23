using System.ComponentModel;
using System.Diagnostics;

namespace TrackCore.App.Services;

/// <summary>
/// Druckt eine HTML-Datei mit dem vorhandenen Browser als PDF (Edge gehört zu Windows 10 und 11, sonst Chrome).
/// So braucht TrackCore keine eigene PDF-Bibliothek.
/// </summary>
public static class PdfPrinter
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public static string? FindBrowser()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        ];
        string[] programs = [Path.Combine("Microsoft", "Edge", "Application", "msedge.exe"), Path.Combine("Google", "Chrome", "Application", "chrome.exe")];
        return programs.SelectMany(p => roots.Where(r => r.Length > 0).Select(r => Path.Combine(r, p))).FirstOrDefault(File.Exists);
    }

    /// <summary>Gibt den Pfad der PDF-Datei zurück oder null, wenn kein Browser da ist oder der Druck scheitert.</summary>
    /// <param name="browser">Browser (null = suchen).</param>
    /// <param name="extraArguments">Weitere Schalter, nur für Tests.</param>
    public static async Task<string?> PrintAsync(string htmlPath, CancellationToken cancellationToken, string? browser = null, params string[] extraArguments)
    {
        browser ??= FindBrowser();
        if (browser is null)
        {
            return null;
        }

        var pdf = Path.ChangeExtension(Path.GetFullPath(htmlPath), ".pdf");

        // Eigenes Profil: Ein geöffneter Browser des Benutzers würde den Auftrag sonst übernehmen und nichts drucken.
        var profile = Directory.CreateTempSubdirectory("trackcore-pdf-").FullName;
        try
        {
            var start = new ProcessStartInfo(browser) { UseShellExecute = false, CreateNoWindow = true };
            string[] arguments =
            [
                "--headless=new", "--disable-gpu", "--no-first-run", "--disable-extensions", "--no-pdf-header-footer",
                $"--user-data-dir={profile}", $"--print-to-pdf={pdf}", .. extraArguments, new Uri(Path.GetFullPath(htmlPath)).AbsoluteUri,
            ];
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            using var process = Process.Start(start);
            if (process is null)
            {
                return null;
            }

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(Timeout);
            try
            {
                await process.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
            }

            return File.Exists(pdf) && new FileInfo(pdf).Length > 0 ? pdf : null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            AppLog.Error("Bericht als PDF drucken", ex);
            return null;
        }
        finally
        {
            try
            {
                Directory.Delete(profile, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Der Browser hält sein Profil manchmal noch kurz offen; Windows räumt den Temp-Ordner selbst auf.
            }
        }
    }
}
