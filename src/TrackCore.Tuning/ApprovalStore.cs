using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrackCore.Tuning;

public enum BinApproval
{
    /// <summary>Im Prüfstand ist ein Bauteil "kaputtgegangen" – diese Datei darf nie auf das Fahrzeug.</summary>
    Blocked,

    /// <summary>Prüfstand ohne Schaden bestanden. Ist KEINE Flash-Freigabe – nur eine Voraussetzung.</summary>
    PassedSimulation,
}

public sealed record ApprovalRecord(
    string Sha256,
    string FileName,
    BinApproval Status,
    string Reason,
    DateTimeOffset Time,
    IReadOnlyList<string> Findings);

/// <summary>
/// Merkt sich je Datei (SHA-256), ob sie im Prüfstand Schaden verursacht hat. Eine Sperre ist endgültig:
/// Ein späterer Lauf ohne Schaden hebt sie nicht auf – die Datei muss geändert werden (neuer Hash).
/// Der spätere Flasher (Phase 4, echtes Fahrzeug) muss diese Liste prüfen.
/// </summary>
public sealed class ApprovalStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Lock _gate = new();
    private readonly Dictionary<string, ApprovalRecord> _records;
    private string? _unreadable;

    public ApprovalStore(string path)
    {
        FilePath = path ?? throw new ArgumentNullException(nameof(path));
        _records = Load(path);
    }

    public string FilePath { get; }

    public IReadOnlyList<ApprovalRecord> Records
    {
        get
        {
            lock (_gate)
            {
                return [.. _records.Values.OrderByDescending(r => r.Time)];
            }
        }
    }

    public ApprovalRecord? Get(string sha256)
    {
        lock (_gate)
        {
            return _records.GetValueOrDefault(sha256.ToUpperInvariant());
        }
    }

    public bool IsBlocked(string sha256) => Get(sha256)?.Status == BinApproval.Blocked;

    /// <summary>Trägt ein Prüfstandsergebnis ein und gibt den gültigen Eintrag zurück.</summary>
    public ApprovalRecord Record(string sha256, string fileName, DynoResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var key = sha256.ToUpperInvariant();
        lock (_gate)
        {
            if (_records.TryGetValue(key, out var existing) && existing.Status == BinApproval.Blocked)
            {
                return existing;
            }

            var record = result.HasDamage
                ? new ApprovalRecord(
                    key,
                    fileName,
                    BinApproval.Blocked,
                    "Prüfstand: " + string.Join("; ", result.Events.Where(e => e.Limit.Severity == DamageSeverity.Damage).Select(e => e.Headline)),
                    DateTimeOffset.Now,
                    [.. result.Events.Select(e => $"{e.Headline} – {e.Detail}")])
                : new ApprovalRecord(
                    key,
                    fileName,
                    BinApproval.PassedSimulation,
                    "Prüfstand ohne Schaden: " + result.Summary,
                    DateTimeOffset.Now,
                    [.. result.Events.Select(e => $"{e.Headline} – {e.Detail}")]);
            _records[key] = record;
            Save();
            return record;
        }
    }

    /// <summary>
    /// Sperrt eine Datei endgültig, z. B. nach einem Schaden im Live-Betrieb am simulierten Prüfstand.
    /// Gibt den gültigen Eintrag zurück (eine bestehende Sperre bleibt unverändert).
    /// </summary>
    public ApprovalRecord Block(string sha256, string fileName, IReadOnlyList<DamageEvent> events, string source)
    {
        ArgumentNullException.ThrowIfNull(events);
        var damage = events.Where(e => e.Limit.Severity == DamageSeverity.Damage).ToList();
        if (damage.Count == 0)
        {
            throw new ArgumentException("Sperren nur bei einem Bauteilschaden.", nameof(events));
        }

        var key = sha256.ToUpperInvariant();
        lock (_gate)
        {
            if (_records.TryGetValue(key, out var existing) && existing.Status == BinApproval.Blocked)
            {
                return existing;
            }

            var record = new ApprovalRecord(
                key,
                fileName,
                BinApproval.Blocked,
                source + ": " + string.Join("; ", damage.Select(e => e.Headline)),
                DateTimeOffset.Now,
                [.. events.Select(e => $"{e.Headline} – {e.Detail}")]);
            _records[key] = record;
            Save();
            return record;
        }
    }

    /// <summary>
    /// Liest die Liste. Beschädigte Dateien verhindern den Programmstart nicht: Sie werden als „….defekt.json“
    /// aufgehoben, lesbare Einträge bleiben. Betroffene Dateien gelten damit als ungeprüft, nie als freigegeben.
    /// </summary>
    private Dictionary<string, ApprovalRecord> Load(string path)
    {
        var records = new Dictionary<string, ApprovalRecord>(StringComparer.Ordinal);
        try
        {
            if (!File.Exists(path))
            {
                return records;
            }

            var json = File.ReadAllText(path);
            var damaged = false;
            try
            {
                foreach (var record in JsonSerializer.Deserialize<List<ApprovalRecord?>>(json, JsonOptions) ?? [])
                {
                    if (record is not { Sha256.Length: > 0 })
                    {
                        damaged = true;
                        continue;
                    }

                    // Doppelte Einträge: Die Sperre gewinnt.
                    var key = record.Sha256.ToUpperInvariant();
                    if (!records.TryGetValue(key, out var known) || known.Status != BinApproval.Blocked)
                    {
                        records[key] = record with { FileName = record.FileName ?? string.Empty, Reason = record.Reason ?? string.Empty, Findings = record.Findings ?? [] };
                    }
                }
            }
            catch (JsonException)
            {
                damaged = true;
            }

            if (damaged)
            {
                File.Copy(path, Path.ChangeExtension(path, ".defekt.json"), overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Die Liste ist da, aber gerade nicht lesbar: nicht überschreiben, sonst gingen Sperren verloren.
            _unreadable = ex.Message;
        }

        return records;
    }

    private void Save()
    {
        if (_unreadable is { } reason)
        {
            throw new IOException($"Freigabeliste nicht lesbar ({reason})");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_records.Values.OrderBy(r => r.Time).ToList(), JsonOptions));
        File.Move(temp, FilePath, overwrite: true);
    }
}
