using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace TrackCore.App.Services;

/// <summary>Eine neuere Version mit ihrem Windows-Paket.</summary>
public sealed record AppUpdate(Version Version, Uri Package, long Size, string Sha256);

/// <summary>Das Update ging nicht. Die Meldung ist für den Benutzer geschrieben.</summary>
public sealed class UpdateException(string message) : Exception(message);

/// <summary>
/// Update auf Knopfdruck, ohne Skript und ohne Konsolenfenster: GitHub nach dem neuesten Release fragen, das Paket nach
/// <c>%LOCALAPPDATA%\TrackCore\Update</c> laden, die Prüfsumme vergleichen und die neue TrackCore.exe auspacken. Die
/// neue EXE läuft dann unsichtbar mit <see cref="SwapArgument"/>: Sie wartet auf das Ende der alten, nimmt deren Platz
/// ein und startet sie. Ein laufendes Einzeldatei-Programm kann sich nicht selbst austauschen, weil es seine
/// Bibliotheken erst bei Bedarf aus der EXE liest. <c>Dokumente\TrackCore</c> kommt nicht vor.
/// </summary>
public sealed class AppUpdater
{
    public const string SwapArgument = "--austauschen";
    public const string PackageName = "TrackCore-win-x64.zip";
    private const string DoneArgument = "--aktualisiert";
    private const string FailedArgument = "--update-fehlgeschlagen";
    private const string ProgramName = "TrackCore.exe";

    /// <summary>Eintrag unter „Installierte Apps“: AppId aus <c>tools/installer/TrackCore.iss</c> und „_is1“.</summary>
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{5E98510A-0FF8-4A6D-ADF5-08218460C50E}_is1";

    /// <summary>So lange darf der Download ohne ein einziges Byte stehen.</summary>
    private static readonly TimeSpan Stall = TimeSpan.FromSeconds(30);

    private static readonly Uri Source = new(typeof(AppUpdater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "UpdateSource").Value!);

    private readonly HttpClient _http;

    /// <summary>Die Programmdatei, die ausgetauscht wird; null = Start aus dem Quellcode.</summary>
    private readonly string? _program;

    /// <param name="handler">Für Tests: anstelle des Internets.</param>
    /// <param name="program">Für Tests: anstelle der laufenden EXE.</param>
    public AppUpdater(HttpMessageHandler? handler = null, string? program = null)
    {
        _http = new HttpClient(handler ?? new HttpClientHandler()) { Timeout = Stall };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(Branding.Name);
        _program = program ?? (File.Exists(Path.Combine(AppContext.BaseDirectory, "TrackCore.dll")) ? null : Environment.ProcessPath);
    }

    /// <summary>Laufende Version, dreistellig wie die Release-Namen.</summary>
    public static Version Current { get; } = ThreeParts(typeof(AppUpdater).Assembly.GetName().Version!);

    private static string Folder => Path.Combine(AppFolders.Local, "Update");

    /// <summary>Warum sich diese Kopie nicht austauschen lässt (null = es geht).</summary>
    public string? Obstacle()
    {
        if (_program is null)
        {
            return "Diese Kopie läuft aus dem Quellcode. Sie wird mit Git aktualisiert.";
        }

        if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(_program)).Length > 1)
        {
            return "TrackCore ist mehrmals geöffnet. Schließe die anderen Fenster und klicke noch einmal.";
        }

        var folder = Path.GetDirectoryName(_program)!;
        try
        {
            using var probe = new FileStream(Path.Combine(folder, $".schreibprobe-{Environment.ProcessId}"), FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"TrackCore liegt in einem geschützten Ordner („{folder}“). Installiere es einmal mit TrackCore-Setup.exe, danach geht das Update hier.";
        }
    }

    /// <summary>Fragt GitHub nach dem neuesten Release. null = Diese Version ist aktuell.</summary>
    public async Task<AppUpdate?> CheckAsync()
    {
        var release = await _http.GetFromJsonAsync<Release>(Source).ConfigureAwait(false);
        if (!Version.TryParse(release?.Tag?.TrimStart('v'), out var parsed))
        {
            throw new UpdateException("GitHub hat unerwartet geantwortet. Bitte später noch einmal versuchen.");
        }

        var version = ThreeParts(parsed);
        if (version <= Current)
        {
            return null;
        }

        var asset = release!.Assets?.FirstOrDefault(a => a.Name == PackageName);
        return asset is { Url: { } url, Size: > 0, Digest: { } digest } && digest.StartsWith("sha256:", StringComparison.Ordinal)
            ? new AppUpdate(version, url, asset.Size, digest["sha256:".Length..])
            : throw new UpdateException($"Version {version} ist angekündigt, ihr Windows-Paket ist auf GitHub aber noch nicht vollständig. Bitte später noch einmal versuchen.");
    }

    /// <summary>Lädt und prüft das Paket. Ergebnis: Pfad der ausgepackten neuen EXE.</summary>
    public async Task<string> DownloadAsync(AppUpdate update, IProgress<int> percent)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(percent);
        if (Directory.Exists(Folder))
        {
            Directory.Delete(Folder, recursive: true);
        }

        var zip = Path.Combine(Directory.CreateDirectory(Folder).FullName, PackageName);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using (var response = await _http.GetAsync(update.Package, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            await using var file = File.Create(zip);
            using var stall = new CancellationTokenSource();
            var buffer = new byte[128 * 1024];
            long done = 0;
            while (true)
            {
                stall.CancelAfter(Stall);
                var read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                sha.AppendData(buffer, 0, read);
                await file.WriteAsync(buffer.AsMemory(0, read), CancellationToken.None).ConfigureAwait(false);
                done += read;
                percent.Report((int)Math.Min(100, 100 * done / update.Size));
            }
        }

        if (!Convert.ToHexString(sha.GetHashAndReset()).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new UpdateException("Das geladene Paket ist beschädigt, die Prüfsumme passt nicht. Bitte noch einmal versuchen.");
        }

        var program = Path.Combine(Folder, ProgramName);
        using (var archive = ZipFile.OpenRead(zip))
        {
            (archive.GetEntry(ProgramName) ?? throw new UpdateException($"Im Paket fehlt {ProgramName}.")).ExtractToFile(program);
        }

        File.Delete(zip);
        return program;
    }

    /// <summary>Startet die neue EXE als unsichtbaren Helfer. Danach muss sich TrackCore beenden.</summary>
    public void StartSwap(string newProgram) =>
        Launch(newProgram, Path.GetDirectoryName(_program)!, SwapArgument, _program!, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));

    /// <summary>Der Helfer: läuft in der neuen EXE und zeigt kein Fenster.</summary>
    public static int Swap(string target, string oldProcess)
    {
        var folder = Path.GetDirectoryName(target)!;
        try
        {
            WaitForExit(int.Parse(oldProcess, CultureInfo.InvariantCulture));
            Replace(Environment.ProcessPath!, target);
            AppLog.Info($"Update: „{target}“ ist jetzt Version {Current}");
        }
        catch (Exception ex)
        {
            AppLog.Error($"Update: „{target}“ austauschen", ex);
            Launch(target, folder, FailedArgument);
            return 1;
        }

        if (OperatingSystem.IsWindows())
        {
            RegisterVersion(folder);
        }

        Launch(target, folder, DoneArgument);
        return 0;
    }

    /// <summary>Tauscht die EXE aus. Scheitert es, liegt die alte wieder an ihrem Platz.</summary>
    internal static void Replace(string newProgram, string target)
    {
        // Erst vollständig daneben kopieren, dann umbenennen: So bleibt nie eine halbe EXE zurück.
        var fresh = target + ".neu";
        var old = target + ".alt";
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Copy(newProgram, fresh, overwrite: true);
                File.Move(target, old, overwrite: true);
                try
                {
                    File.Move(fresh, target);
                    return;
                }
                catch
                {
                    File.Move(old, target);
                    throw;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 20)
            {
                // Der Virenscanner hält eine frische EXE oft einige Sekunden fest.
                Thread.Sleep(500);
            }
        }
    }

    /// <summary>Hinweis nach dem Neustart durch den Helfer (sonst null).</summary>
    public static string? StartNote(IReadOnlyCollection<string>? arguments) =>
        arguments?.Contains(DoneArgument) == true ? $"TrackCore ist jetzt auf Version {Current}. Deine Daten sind unverändert."
        : arguments?.Contains(FailedArgument) == true ? $"Das Update ließ sich nicht einspielen, Version {Current} läuft weiter. Bitte noch einmal versuchen. Einzelheiten: {AppLog.FilePath}"
        : null;

    /// <summary>Räumt nach einem gelungenen Start auf: Download-Ordner und vorige EXE.</summary>
    public static void CleanUp(string? program)
    {
        try
        {
            File.Delete(program + ".alt");
            File.Delete(program + ".neu");
            if (Directory.Exists(Folder))
            {
                Directory.Delete(Folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Der nächste Start versucht es wieder.
            AppLog.Error("Reste des Updates löschen", ex);
        }
    }

    /// <summary>Fehler beim Update in einem Satz, der sagt, was zu tun ist. null = kein erwarteter Fehler.</summary>
    public static string? Explain(Exception ex) => ex switch
    {
        UpdateException => ex.Message,
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } => "GitHub nimmt gerade keine weiteren Anfragen an. Bitte in einer Stunde noch einmal versuchen.",
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "Auf GitHub ist keine Version zum Herunterladen sichtbar.",
        HttpRequestException { StatusCode: { } status } => $"GitHub meldet Fehler {(int)status}. Bitte später noch einmal versuchen.",
        HttpRequestException or HttpIOException or OperationCanceledException => "Keine Verbindung zu GitHub oder sie ist abgebrochen. Ist der Laptop im Internet? Dann noch einmal versuchen.",
        JsonException or InvalidDataException => "Die Daten von GitHub sind unlesbar. Bitte später noch einmal versuchen.",
        IOException or UnauthorizedAccessException or Win32Exception => $"Das Update ging nicht: {ex.Message} TrackCore läuft unverändert weiter.",
        _ => null,
    };

    private static void Launch(string program, string folder, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder });
    }

    private static void WaitForExit(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
            {
                throw new UpdateException("Die laufende Version hat sich nicht beendet.");
            }
        }
        catch (ArgumentException)
        {
            // Schon beendet.
        }
    }

    /// <summary>Damit Windows unter „Installierte Apps“ die neue Version zeigt. Eine Kopie ohne Installation hat dort keinen Eintrag.</summary>
    [SupportedOSPlatform("windows")]
    private static void RegisterVersion(string folder)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey, writable: true);
            if (key?.GetValue("InstallLocation") is string location && string.Equals(location.TrimEnd('\\'), folder, StringComparison.OrdinalIgnoreCase))
            {
                key.SetValue("DisplayVersion", Current.ToString());
            }
        }
        catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Version in „Installierte Apps“ eintragen", ex);
        }
    }

    private static Version ThreeParts(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));

    private sealed record Release([property: JsonPropertyName("tag_name")] string? Tag, [property: JsonPropertyName("assets")] IReadOnlyList<Asset>? Assets);

    private sealed record Asset(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("digest")] string? Digest,
        [property: JsonPropertyName("browser_download_url")] Uri? Url);
}
