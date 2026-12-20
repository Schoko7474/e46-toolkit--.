using System.Globalization;
using System.IO.Ports;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace E46.Transport;

/// <summary>Ein gefundener serieller Anschluss.</summary>
public sealed record SerialPortInfo(string PortName, string Description, bool IsFtdi, int? LatencyTimerMs)
{
    /// <summary>FTDI-Standard ist 16 ms – für K-Line zu träge. Empfohlen: 1–2 ms.</summary>
    public bool LatencyTooHigh => LatencyTimerMs is > 2;

    public string Display => LatencyTimerMs is { } latency
        ? $"{PortName} – {Description} (Latenz {latency} ms)"
        : $"{PortName} – {Description}";
}

/// <summary>Findet COM-Ports und erkennt FTDI-Kabel (Hersteller-ID 0403).</summary>
public static class PortDiscovery
{
    public const string FtdiVendorId = "0403";

    public static IReadOnlyList<SerialPortInfo> List()
    {
        var ftdi = OperatingSystem.IsWindows() ? FtdiPortsWindows() :
            OperatingSystem.IsLinux() ? FtdiPortsLinux() : new Dictionary<string, int?>();

        var result = new List<SerialPortInfo>();
        string[] names;
        try
        {
            names = SerialPort.GetPortNames();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            names = [];
        }

        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            var key = OperatingSystem.IsWindows() ? name : Path.GetFileName(name);
            var isFtdi = ftdi.TryGetValue(key, out var latency);
            result.Add(new SerialPortInfo(name, isFtdi ? "FTDI USB-Seriell (K+DCAN?)" : "Serieller Anschluss", isFtdi, latency));
        }

        // FTDI-Kabel zuerst anzeigen.
        return [.. result.OrderByDescending(p => p.IsFtdi)];
    }

    [SupportedOSPlatform("windows")]
    private static Dictionary<string, int?> FtdiPortsWindows()
    {
        var map = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var ftdiBus = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\FTDIBUS");
            if (ftdiBus is null)
            {
                return map;
            }

            foreach (var deviceName in ftdiBus.GetSubKeyNames())
            {
                if (!deviceName.Contains("VID_" + FtdiVendorId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                using var device = ftdiBus.OpenSubKey(deviceName);
                if (device is null)
                {
                    continue;
                }

                foreach (var instance in device.GetSubKeyNames())
                {
                    using var parameters = device.OpenSubKey(instance + @"\Device Parameters");
                    if (parameters?.GetValue("PortName") is string port)
                    {
                        map[port] = parameters.GetValue("LatencyTimer") is int latency ? latency : null;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Ohne Leserechte: Ports trotzdem anzeigen, nur ohne FTDI-Kennzeichnung.
        }

        return map;
    }

    private static Dictionary<string, int?> FtdiPortsLinux()
    {
        var map = new Dictionary<string, int?>(StringComparer.Ordinal);
        const string ttyRoot = "/sys/class/tty";
        if (!Directory.Exists(ttyRoot))
        {
            return map;
        }

        foreach (var tty in Directory.EnumerateDirectories(ttyRoot, "ttyUSB*"))
        {
            var name = Path.GetFileName(tty);
            try
            {
                var device = new DirectoryInfo(Path.Combine(tty, "device")).ResolveLinkTarget(true)?.FullName
                             ?? Path.Combine(tty, "device");
                var dir = new DirectoryInfo(device);
                string? vendor = null;
                for (var i = 0; i < 6 && dir is not null && vendor is null; i++, dir = dir.Parent)
                {
                    var file = Path.Combine(dir.FullName, "idVendor");
                    if (File.Exists(file))
                    {
                        vendor = File.ReadAllText(file).Trim();
                    }
                }

                if (!string.Equals(vendor, FtdiVendorId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                int? latency = null;
                var latencyFile = $"/sys/bus/usb-serial/devices/{name}/latency_timer";
                if (File.Exists(latencyFile) &&
                    int.TryParse(File.ReadAllText(latencyFile).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                {
                    latency = value;
                }

                map[name] = latency;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return map;
    }
}
