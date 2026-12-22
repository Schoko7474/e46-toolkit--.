namespace E46.App.Services;

/// <summary>
/// Ablageorte der Benutzerdaten: <c>Dokumente\Fluxbolt\…</c> – getrennt vom Programmordner, damit ein
/// Update (UPDATE.bat) die Programmdateien ersetzen kann, ohne Backups, Einstellungen, Logs,
/// Maps oder 3D-Modelle anzufassen. Ist „Dokumente“ gesperrt (überwachter Ordnerzugriff, OneDrive,
/// fehlende Rechte), weicht die App nach <c>%LOCALAPPDATA%\Fluxbolt\Daten</c> aus, statt beim Start zu scheitern.
/// </summary>
public static class AppFolders
{
    /// <summary>Aufzeichnungen der Live-Daten (CSV).</summary>
    public const string Recordings = "Aufzeichnungen";

    /// <summary>Telegramm-Mitschnitte (Raw-Traces).</summary>
    public const string Traces = "Traces";

    /// <summary>Name des Trace-Ordners bis Version 0.3.</summary>
    internal const string LegacyTraces = "Mitschnitte";

    /// <summary>Fehlerspeicher-Berichte.</summary>
    public const string Reports = "Berichte";

    /// <summary>Backups der Codierdaten.</summary>
    public const string CodingBackups = "Codierung-Backups";

    /// <summary>Prüfstand: Freigabeliste.</summary>
    public const string Dyno = "Pruefstand";

    /// <summary>Einstellungen (Tacho-Layout, 3D-Ansicht …).</summary>
    public const string Settings = "Einstellungen";

    /// <summary>Test-Maps und eigene .bin-Dateien.</summary>
    public const string Maps = "Maps";

    /// <summary>Automatische Sicherungskopien ausgelesener Originaldateien (Kennfeld-Werkstatt).</summary>
    public const string EcuOriginals = "Original-Dateien";

    /// <summary>Importierte 3D-Modelle (.glb/.obj).</summary>
    public const string Models = "3D-Modelle";

    /// <summary>Eigene Lichtspiele (JSON).</summary>
    public const string LightShows = "Lichtspiele";

    /// <summary>Fehlerprotokoll der App.</summary>
    public const string Logs = "Logs";

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, string> Diverted = new(StringComparer.Ordinal);
    private static bool _migrated;
    private static string? _root;

    /// <summary>Für Tests umlenkbar.</summary>
    public static string? RootOverride { get; set; }

    /// <summary>Für Tests: anstelle von „Dokumente“.</summary>
    public static string? DocumentsOverride { get; set; }

    /// <summary>Für Tests: anstelle von <c>%LOCALAPPDATA%\Fluxbolt</c>.</summary>
    public static string? LocalOverride { get; set; }

    /// <summary>Hinweis, wenn die Daten nicht unter „Dokumente“ liegen können (null = alles normal).</summary>
    public static string? StorageNote { get; private set; }

    /// <summary>Meldung der Übernahme aus dem alten Ordner (null = nichts übernommen).</summary>
    public static string? MigrationNote { get; private set; }

    public static IReadOnlyList<string> All { get; } = [Recordings, Traces, Reports, CodingBackups, Dyno, Settings, Maps, EcuOriginals, Models, Logs];

    public static string Root
    {
        get
        {
            if (RootOverride is { } overridden)
            {
                return overridden;
            }

            lock (Gate)
            {
                return _root ??= ChooseRoot();
            }
        }
    }

    /// <summary>Rechnerlokaler Ordner <c>%LOCALAPPDATA%\Fluxbolt</c> (Startmerker, Ausweichordner, installiertes Programm).</summary>
    public static string Local
    {
        get
        {
            if (LocalOverride is { } overridden)
            {
                return overridden;
            }

            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(string.IsNullOrEmpty(local) ? Path.GetTempPath() : local, Branding.DataFolderName);
        }
    }

    private static string ChooseRoot()
    {
        var documents = Documents;
        var root = Path.Combine(documents, Branding.DataFolderName);
        MigrateOnce(Path.Combine(documents, Branding.LegacyDataFolderName), root);
        if (WriteProblem(root) is not { } problem)
        {
            return root;
        }

        var fallback = Path.Combine(Local, "Daten");
        if (WriteProblem(fallback) is not null)
        {
            fallback = Path.Combine(Path.GetTempPath(), Branding.DataFolderName);
        }

        StorageNote = $"„{root}“ ist gesperrt ({problem.TrimEnd('.')}). Fluxbolt speichert deshalb in „{fallback}“. Abhilfe: Windows-Sicherheit → Ransomware-Schutz → „Überwachter Ordnerzugriff“ → Fluxbolt.exe zulassen, oder OneDrive starten.";
        return fallback;
    }

    /// <summary>Schreibprobe; null = beschreibbar. Ein vorhandener Ordner allein genügt nicht: Der überwachte Ordnerzugriff sperrt erst das Schreiben.</summary>
    private static string? WriteProblem(string root)
    {
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, Settings)).FullName;
            using var probe = new FileStream(Path.Combine(folder, $".schreibprobe-{Environment.ProcessId}"), FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            probe.WriteByte(0);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Abgesicherter Start: ab jetzt einen eigenen, leeren Ordner benutzen. Die bisherigen Dateien bleiben unverändert.
    /// </summary>
    internal static void UseSafeFolder()
    {
        lock (Gate)
        {
            Diverted.Clear();
            _root = Path.Combine(Local, "Abgesichert");
        }
    }

    private static string Documents
    {
        get
        {
            if (DocumentsOverride is { } d)
            {
                return d;
            }

            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return string.IsNullOrEmpty(documents) ? AppContext.BaseDirectory : documents;
        }
    }

    public static string Get(string name)
    {
        var path = Path.Combine(Root, name);
        lock (Gate)
        {
            if (Diverted.TryGetValue(path, out var diverted))
            {
                return diverted;
            }
        }

        if (name == Traces)
        {
            RenameLegacyTraces(path);
        }

        try
        {
            Directory.CreateDirectory(path);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nur dieser Unterordner ist gesperrt: Die App läuft mit einem Ersatz weiter.
            var fallback = Directory.CreateDirectory(Path.Combine(Local, "Daten", name)).FullName;
            lock (Gate)
            {
                Diverted[path] = fallback;
            }

            AppLog.Error($"Ordner „{path}“ ist gesperrt, benutze „{fallback}“", ex);
            return fallback;
        }
    }

    /// <summary>„Mitschnitte“ (bis 0.3) heißt jetzt „Traces“: Ordner samt Inhalt umbenennen, solange es den neuen noch nicht gibt.</summary>
    private static void RenameLegacyTraces(string path)
    {
        var legacy = Path.Combine(Root, LegacyTraces);
        try
        {
            if (Directory.Exists(legacy) && !Directory.Exists(path))
            {
                Directory.Move(legacy, path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Der alte Ordner bleibt, wie er ist; neue Traces landen im neuen Ordner.
            AppLog.Error("Ordner „Mitschnitte“ umbenennen", ex);
        }
    }

    /// <summary>Für Tests: Ordnerwahl und Übernahme von vorn.</summary>
    internal static void ResetMigration()
    {
        lock (Gate)
        {
            _migrated = false;
            _root = null;
            Diverted.Clear();
            MigrationNote = null;
            StorageNote = null;
        }
    }

    /// <summary>
    /// Übernimmt einmalig die Daten aus dem alten Ordner <c>Dokumente\E46Toolkit</c>: Ist der neue Ordner
    /// noch nicht da, wird der alte umbenannt; sonst werden fehlende Dateien kopiert. Nichts wird gelöscht
    /// oder überschrieben.
    /// </summary>
    internal static void MigrateOnce(string legacy, string root)
    {
        lock (Gate)
        {
            if (_migrated)
            {
                return;
            }

            _migrated = true;
            if (!Directory.Exists(legacy))
            {
                return;
            }

            try
            {
                if (!Directory.Exists(root))
                {
                    Directory.Move(legacy, root);
                    MigrationNote = $"Daten aus „{legacy}“ nach „{root}“ übernommen.";
                    return;
                }

                var copied = 0;
                foreach (var file in Directory.EnumerateFiles(legacy, "*", SearchOption.AllDirectories))
                {
                    var target = Path.Combine(root, Path.GetRelativePath(legacy, file));
                    if (File.Exists(target))
                    {
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target);
                    copied++;
                }

                if (copied > 0)
                {
                    MigrationNote = $"{copied} Dateien aus „{legacy}“ übernommen (der alte Ordner bleibt bestehen).";
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MigrationNote = $"Alte Daten konnten nicht übernommen werden: {ex.Message}";
            }
        }
    }
}
