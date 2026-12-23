using System.Text.Json;
using TrackCore.Core;
using TrackCore.Core.Coding;
using TrackCore.Core.Profiles;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;

namespace TrackCore.Diagnostics;

/// <summary>Gesicherte Codierdaten (wird vor jeder Änderung als JSON abgelegt).</summary>
public sealed record CodingBackup(string EcuId, string Hex, string Sha256, DateTimeOffset Time, string FilePath, bool Simulated);

/// <summary>Ergebnis eines Codiervorgangs.</summary>
public sealed record CodingResult(CodingImage Before, CodingImage After, CodingBackup Backup, IReadOnlyList<string> Changes);

/// <summary>Codieren schlug fehl – mit Hinweis, ob die Wiederherstellung geklappt hat.</summary>
public sealed class CodingException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Codierdaten lesen, sichern, ändern, zurücklesen und vergleichen. Läuft ausschließlich mit der
/// Freigabe <see cref="RequestPolicy.SimulatedCoding"/>, also nur gegen den Simulator: Das Codier-Layout
/// ist am echten Fahrzeug nicht bestätigt (siehe <see cref="CodingCatalog"/>).
/// </summary>
public sealed class CodingService(DiagnosticBus bus, string backupFolder)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string BackupFolder { get; } = backupFolder;

    public async Task<CodingImage> ReadAsync(EcuDefinition ecu, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ecu);
        EnsureCodable(ecu);
        var reply = await bus.RequestAsync(ecu, CodingCatalog.ReadRequest(), cancellationToken, elevation: RequestPolicy.SimulatedCoding)
            .ConfigureAwait(false);
        if (reply.Data.Length != CodingCatalog.ImageLength)
        {
            throw new UnexpectedResponseException(
                $"Codierdaten von {ecu.Id}: {reply.Data.Length} Byte statt {CodingCatalog.ImageLength}.");
        }

        return new CodingImage(ecu.Id, reply.Data);
    }

    /// <summary>
    /// Ändert Parameter: 1. aktuellen Stand lesen, 2. Backup schreiben (Datei + SHA-256),
    /// 3. neue Daten schreiben, 4. zurücklesen und Byte für Byte vergleichen. Weicht etwas ab,
    /// wird das Backup zurückgeschrieben.
    /// </summary>
    public async Task<CodingResult> WriteAsync(
        EcuDefinition ecu,
        IReadOnlyDictionary<string, bool> values,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ecu);
        ArgumentNullException.ThrowIfNull(values);
        var before = await ReadAsync(ecu, cancellationToken).ConfigureAwait(false);
        var target = before;
        var changes = new List<string>();
        foreach (var (id, value) in values)
        {
            var parameter = CodingCatalog.Get(id);
            if (parameter.EcuId != ecu.Id)
            {
                throw new ArgumentException($"{id} gehört nicht zu {ecu.Id}.", nameof(values));
            }

            if (target.Get(parameter) != value)
            {
                target = target.With(parameter, value);
                changes.Add($"{parameter.Name}: {(value ? "aktiv" : "aus")}");
            }
        }

        var backup = SaveBackup(before);
        if (changes.Count == 0)
        {
            return new CodingResult(before, before, backup, changes);
        }

        await WriteImageAsync(ecu, target, cancellationToken).ConfigureAwait(false);
        var after = await ReadAsync(ecu, cancellationToken).ConfigureAwait(false);
        if (!after.Data.AsSpan().SequenceEqual(target.Data))
        {
            await RestoreAsync(ecu, before, cancellationToken).ConfigureAwait(false);
            throw new CodingException(
                $"Rücklesen von {ecu.Id} weicht ab ({Hex.Format(after.Data)} statt {Hex.Format(target.Data)}). Backup wurde zurückgeschrieben.");
        }

        return new CodingResult(before, after, backup, changes);
    }

    /// <summary>Schreibt einen gesicherten Stand zurück und prüft ihn.</summary>
    public async Task RestoreAsync(EcuDefinition ecu, CodingImage image, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        await WriteImageAsync(ecu, image, cancellationToken).ConfigureAwait(false);
        var check = await ReadAsync(ecu, cancellationToken).ConfigureAwait(false);
        if (!check.Data.AsSpan().SequenceEqual(image.Data))
        {
            throw new CodingException($"Wiederherstellung von {ecu.Id} fehlgeschlagen – Rücklesen weicht ab.");
        }
    }

    public static CodingImage LoadBackup(string path)
    {
        var backup = JsonSerializer.Deserialize<CodingBackup>(File.ReadAllText(path), JsonOptions)
                     ?? throw new FormatException("Leere Backup-Datei.");
        var image = new CodingImage(backup.EcuId, Hex.Parse(backup.Hex));
        if (!string.Equals(image.Sha256, backup.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatException($"Backup {Path.GetFileName(path)} ist beschädigt (SHA-256 passt nicht).");
        }

        return image;
    }

    public IReadOnlyList<string> ListBackups(string ecuId) =>
        Directory.Exists(BackupFolder)
            ? [.. Directory.GetFiles(BackupFolder, $"codierung_{ecuId}_*.json").OrderDescending()]
            : [];

    private CodingBackup SaveBackup(CodingImage image)
    {
        Directory.CreateDirectory(BackupFolder);
        var time = DateTimeOffset.Now;
        var path = Path.Combine(BackupFolder, $"codierung_{image.EcuId}_{time:yyyyMMdd_HHmmss_fff}.json");
        var backup = new CodingBackup(image.EcuId, Hex.Format(image.Data), image.Sha256, time, path, bus.Transport.IsSimulated);
        File.WriteAllText(path, JsonSerializer.Serialize(backup, JsonOptions));

        // Sofort zurücklesen: Ein Backup, das sich nicht laden lässt, ist keins.
        var check = LoadBackup(path);
        if (!check.Data.AsSpan().SequenceEqual(image.Data))
        {
            throw new CodingException($"Backup {path} konnte nicht bestätigt werden – Codieren abgebrochen.");
        }

        return backup;
    }

    private async Task WriteImageAsync(EcuDefinition ecu, CodingImage image, CancellationToken cancellationToken)
    {
        EnsureCodable(ecu);
        await bus.RequestAsync(ecu, CodingCatalog.WriteRequest(image), cancellationToken, retries: 1, elevation: RequestPolicy.SimulatedCoding)
            .ConfigureAwait(false);
    }

    private static void EnsureCodable(EcuDefinition ecu)
    {
        if (ecu.Protocol != EcuProtocol.Ds2 || !CodingCatalog.HasCoding(ecu.Id))
        {
            throw new InvalidOperationException($"{ecu.Id} hat keine Codierparameter.");
        }
    }
}
