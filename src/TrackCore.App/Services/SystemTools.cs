using System.ComponentModel;
using System.Diagnostics;

namespace TrackCore.App.Services;

/// <summary>Öffnet Windows-Werkzeuge und Ordner. Auf anderen Systemen ohne Wirkung.</summary>
public static class SystemTools
{
    public static bool IsAvailable => OperatingSystem.IsWindows();

    public static bool OpenDeviceManager() => Start("devmgmt.msc");

    public static bool OpenFolder(string path) => Directory.Exists(path) && Start(path);

    public static bool OpenFile(string path) => File.Exists(path) && Start(path);

    private static bool Start(string target)
    {
        if (!IsAvailable)
        {
            return false;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            AppLog.Error($"„{target}“ öffnen", ex);
            return false;
        }
    }
}
