using System.ComponentModel;
using System.Diagnostics;

namespace TrackCore.App.Services;

/// <summary>
/// Merkt sich in <c>%LOCALAPPDATA%\TrackCore\start.txt</c>, ob der letzte Start bis zum Fenster kam. Ein Absturz im
/// Grafiktreiber beendet den Prozess, ohne dass .NET ihn abfangen könnte; danach zeichnet TrackCore bis zur nächsten
/// Version ohne Grafikkarte.
/// </summary>
public static class StartMarker
{
    private const string Hardware = "grafikkarte";
    private const string Software = "software";

    private static string FilePath => Path.Combine(AppFolders.Local, "start.txt");

    /// <summary>Hinweis beim ersten Start nach einem Abbruch (sonst null).</summary>
    public static string? Note { get; private set; }

    /// <summary>Start beginnt. Ergebnis: true = ohne Grafikkarte zeichnen.</summary>
    public static bool Begin(string version)
    {
        Note = null;
        try
        {
            var saved = File.Exists(FilePath) ? File.ReadAllText(FilePath).Split('|') : [];
            var software = false;
            if (saved.Length == 3 && saved[0] == version)
            {
                var aborted = saved[1] == Hardware && !IsRunning(saved[2]);
                software = aborted || saved[1] == Software;
                if (aborted)
                {
                    Note = "Der letzte Start ist abgebrochen, bevor das Fenster offen war. TrackCore zeichnet jetzt ohne Grafikkarte; ein neuer Grafiktreiber behebt das meist dauerhaft.";
                    AppLog.Info(Note);
                }
            }

            Directory.CreateDirectory(AppFolders.Local);
            File.WriteAllText(FilePath, $"{version}|{(software ? Software : Hardware)}|{Environment.ProcessId}");
            return software;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Das Fenster ist offen und gezeichnet. Der Merker „software“ bleibt, sonst bräche jeder zweite Start ab.</summary>
    public static void Succeeded()
    {
        try
        {
            if (File.Exists(FilePath) && File.ReadAllText(FilePath).Contains($"|{Hardware}|", StringComparison.Ordinal))
            {
                File.Delete(FilePath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Startmerker", ex);
        }
    }

    /// <summary>Läuft der andere Start noch (ungeduldiger zweiter Doppelklick)? Dann ist er nicht abgebrochen.</summary>
    private static bool IsRunning(string processId)
    {
        try
        {
            using var process = Process.GetProcessById(int.TryParse(processId, out var id) ? id : 0);
            using var self = Process.GetCurrentProcess();
            return process.Id != self.Id && process.ProcessName == self.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }
}
