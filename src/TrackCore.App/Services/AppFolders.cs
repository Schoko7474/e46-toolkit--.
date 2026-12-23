namespace TrackCore.App.Services;

/// <summary>
/// Ablageorte der Benutzerdaten: <c>Dokumente\TrackCore\…</c> – getrennt vom Programmordner, damit ein
/// Update (<see cref="AppUpdater"/>) das Programm ersetzen kann, ohne Backups, Einstellungen, Logs,
/// Maps oder 3D-Modelle anzufassen. Ist „Dokumente“ gesperrt (überwachter Ordnerzugriff, OneDrive,
/// fehlende Rechte), weicht die App nach <c>%LOCALAPPDATA%\TrackCore\Daten</c> aus, statt beim Start zu scheitern.
/// Daten aus der Zeit vor der Umbenennung (<c>Dokumente\Fluxbolt</c>) übernimmt der erste Start.
/// </summary>
public static class AppFolders
{
    /// <summary>Aufzeichnungen der Live-Daten (CSV).</summary>
    public const string Recordings = "Aufzeichnungen";

    /// <summary>Telegramm-Mitschnitte (Raw-Traces).</summary>
    public const string Traces = "Traces";

    /// <summary>Merker in den Einstellungen: Die Daten der alten Version sind übernommen, nicht noch einmal nachsehen.</summary>
    internal const string MigrationMarker = "uebernommen.txt";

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

    /// <summary>Automatische, schreibgeschützte Sicherungskopien ausgelesener Originaldateien (Kennfeld-Werkstatt).</summary>
    public const string EcuBackups = "Backups";

    /// <summary>Name des Ordners mit den Sicherungskopien in Version 0.6 und 0.7.</summary>
    internal const string LegacyEcuBackups = "Original-Dateien";

    /// <summary>Geprüfte Datenstände für das Flash-Programm, jeweils mit Prüfbericht (Kennfeld-Werkstatt, Schritt 4).</summary>
    public const string ReadyToFlash = "ReadyToFlash";

    /// <summary>Importierte 3D-Modelle (.glb/.obj).</summary>
    public const string Models = "3D-Modelle";

    /// <summary>Eigene Lichtspiele (JSON).</summary>
    public const string LightShows = "Lichtspiele";

    /// <summary>Fehlerprotokoll der App und Messprotokolle des Stage-Checks.</summary>
    public const string Logs = "Logs";

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, string> Diverted = new(StringComparer.Ordinal);
    private static string? _root;

    /// <summary>Für Tests umlenkbar.</summary>
    public static string? RootOverride { get; set; }

    /// <summary>Für Tests: anstelle von „Dokumente“.</summary>
    public static string? DocumentsOverride { get; set; }

    /// <summary>Für Tests: anstelle von <c>%LOCALAPPDATA%</c>.</summary>
    public static string? LocalOverride { get; set; }

    /// <summary>Hinweis, wenn die Daten nicht unter „Dokumente“ liegen können (null = alles normal).</summary>
    public static string? StorageNote { get; private set; }

    /// <summary>Meldung der Übernahme aus dem alten Ordner (null = bei diesem Start nichts übernommen).</summary>
    public static string? MigrationNote { get; private set; }

    public static IReadOnlyList<string> All { get; } = [Recordings, Traces, Reports, CodingBackups, Dyno, Settings, Maps, EcuBackups, ReadyToFlash, Models, Logs];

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

    /// <summary>Rechnerlokaler Ordner <c>%LOCALAPPDATA%\TrackCore</c> (Startmerker, Ausweichordner, installiertes Programm).</summary>
    public static string Local => Path.Combine(LocalAppData, Branding.DataFolderName);

    private static string LocalAppData
    {
        get
        {
            if (LocalOverride is { } overridden)
            {
                return overridden;
            }

            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrEmpty(local) ? Path.GetTempPath() : local;
        }
    }

    private static string ChooseRoot()
    {
        var documents = Documents;
        var root = Path.Combine(documents, Branding.DataFolderName);
        string[] legacy = [.. Branding.LegacyDataFolders.Select(name => Path.Combine(documents, name))];

        // Zuerst der alte Ausweichordner: Dort liegen Daten, wenn „Dokumente“ gesperrt war oder ist.
        var fallback = Path.Combine(Local, "Daten");
        var fallbackNote = Migrate([Path.Combine(LocalAppData, Branding.FormerName, "Daten")], fallback);
        var note = Migrate(legacy, root);
        if (WriteProblem(root) is not { } problem)
        {
            MigrationNote = note ?? fallbackNote;
            return root;
        }

        if (WriteProblem(fallback) is not null)
        {
            fallback = Path.Combine(Path.GetTempPath(), Branding.DataFolderName);
        }

        // Windows kann die alte App zugelassen haben, die neue aber noch nicht: Lesen geht dann trotzdem.
        MigrationNote = fallbackNote ?? Migrate(legacy, fallback, move: false);
        StorageNote = $"„{root}“ ist gesperrt ({problem.TrimEnd('.')}). TrackCore speichert deshalb in „{fallback}“. Abhilfe: Windows-Sicherheit → Ransomware-Schutz → „Überwachter Ordnerzugriff“ → TrackCore.exe zulassen, oder OneDrive starten.";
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

        if (name is Traces or EcuBackups)
        {
            RenameLegacy(name == Traces ? LegacyTraces : LegacyEcuBackups, path);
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

    /// <summary>
    /// „Mitschnitte“ (bis 0.3) heißt jetzt „Traces“, „Original-Dateien“ (bis 0.7) „Backups“: Ordner samt Inhalt
    /// umbenennen, solange es den neuen noch nicht gibt.
    /// </summary>
    private static void RenameLegacy(string legacyName, string path)
    {
        var legacy = Path.Combine(Root, legacyName);
        try
        {
            if (Directory.Exists(legacy) && !Directory.Exists(path))
            {
                Directory.Move(legacy, path);
                if (legacyName == LegacyEcuBackups)
                {
                    // Bis 0.7 waren die Kopien noch beschreibbar.
                    foreach (var file in Directory.EnumerateFiles(path, "*.*", SearchOption.TopDirectoryOnly))
                    {
                        File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Der alte Ordner bleibt, wie er ist; neue Dateien landen im neuen Ordner.
            AppLog.Error($"Ordner „{legacyName}“ umbenennen", ex);
        }
    }

    /// <summary>Für Tests: Ordnerwahl und Übernahme von vorn.</summary>
    internal static void ResetMigration()
    {
        lock (Gate)
        {
            _root = null;
            Diverted.Clear();
            MigrationNote = null;
            StorageNote = null;
        }
    }

    /// <summary>
    /// Übernimmt die Daten der alten Version aus dem ersten vorhandenen Ordner in <paramref name="sources"/>. Gibt es
    /// den neuen Ordner noch nicht, wird der alte umbenannt; sonst (oder wenn das Umbenennen nicht geht) werden
    /// fehlende Dateien kopiert. Nichts wird gelöscht oder überschrieben. Ein Merker sorgt dafür, dass das nur einmal
    /// geschieht: Sonst kämen später gelöschte Dateien bei jedem Start aus dem alten Ordner zurück.
    /// </summary>
    /// <returns>Meldung für den Benutzer oder null, wenn es nichts zu übernehmen gab.</returns>
    internal static string? Migrate(IEnumerable<string> sources, string root, bool move = true)
    {
        var marker = Path.Combine(root, Settings, MigrationMarker);
        if (sources.FirstOrDefault(Directory.Exists) is not { } legacy || File.Exists(marker))
        {
            return null;
        }

        try
        {
            string note;
            if (move && !Directory.Exists(root) && TryRename(legacy, root))
            {
                note = $"Deine Daten aus „{legacy}“ liegen jetzt in „{root}“.";
            }
            else
            {
                var (copied, failed) = CopyMissing(legacy, root);
                if (failed is not null)
                {
                    // Ohne Merker: Der nächste Start holt den Rest nach.
                    return $"Aus „{legacy}“ ließen sich nicht alle Dateien übernehmen ({failed}). Der alte Ordner ist unverändert, der nächste Start versucht es noch einmal.";
                }

                note = $"Deine Daten aus „{legacy}“ sind nach „{root}“ kopiert ({copied} Dateien). Der alte Ordner bleibt als Sicherung stehen.";
            }

            Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
            File.WriteAllText(marker, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {note}{Environment.NewLine}");
            return note;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Die Daten aus „{legacy}“ konnten nicht übernommen werden: {ex.Message}";
        }
    }

    /// <summary>Umbenennen ist sofort fertig, egal wie viele Daten es sind. Es scheitert, wenn ein Programm dort eine Datei offen hält.</summary>
    private static bool TryRename(string from, string to)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            Directory.Move(from, to);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static (int Copied, string? Failed) CopyMissing(string from, string to)
    {
        var copied = 0;
        string? failed = null;
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            if (File.Exists(target))
            {
                continue;
            }

            try
            {
                // Erst vollständig kopieren, dann umbenennen: Ein Abbruch hinterlässt keine halbe Datei unter dem richtigen Namen.
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var part = target + ".teil";
                File.Copy(file, part, overwrite: true);
                File.Move(part, target);
                copied++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed ??= ex.Message;
            }
        }

        return (copied, failed);
    }
}
