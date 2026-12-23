using System.Globalization;
using TrackCore.Core;
using TrackCore.Core.Faults;
using TrackCore.Core.Profiles;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;
using TrackCore.Protocols.Kwp;

namespace TrackCore.Diagnostics;

/// <summary>Ein gelesener Fehlerspeichereintrag mit Reparaturhilfe.</summary>
public sealed record FaultEntry(
    EcuDefinition Ecu,
    int RawCode,
    string Code,
    DtcState State,
    bool WarningLamp,
    int Count,
    DtcEnvironment? Environment,
    DtcKnowledge Knowledge,
    bool HasKnowledge)
{
    public string Title => Knowledge.Title;

    public string StateText => DtcCodec.Describe(State);
}

/// <summary>Ergebnis für ein Steuergerät.</summary>
public sealed record FaultReadResult(EcuDefinition Ecu, IReadOnlyList<FaultEntry> Entries, string? Error, DateTimeOffset Time)
{
    public bool Ok => Error is null;
}

/// <summary>
/// Liest und löscht Fehlerspeicher. Lesen läuft im Grundmodus "Nur lesen"; Löschen nutzt die
/// Freigabe <see cref="RequestPolicy.FaultClear"/> für genau diese Anfrage.
/// </summary>
public sealed class FaultMemoryService(DiagnosticBus bus, DtcKnowledgeBase knowledge)
{
    public IEnumerable<EcuDefinition> EcusWithFaultMemory => bus.Profile.Ecus.Where(e => e.Faults is not null);

    public async Task<IReadOnlyList<FaultReadResult>> ReadAllAsync(CancellationToken cancellationToken)
    {
        var results = new List<FaultReadResult>();
        foreach (var ecu in EcusWithFaultMemory)
        {
            results.Add(await ReadAsync(ecu, cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    /// <param name="codesOnly">Nur Codes und Status, ohne die Umgebungsdaten je Eintrag: eine einzige Anfrage, auch während einer Messung.</param>
    public async Task<FaultReadResult> ReadAsync(EcuDefinition ecu, CancellationToken cancellationToken, bool codesOnly = false)
    {
        ArgumentNullException.ThrowIfNull(ecu);
        var faults = ecu.Faults ?? throw new InvalidOperationException($"{ecu.Id} hat keinen Fehlerspeicher im Profil.");
        try
        {
            var reply = await bus.RequestAsync(ecu, faults.ReadRequest, cancellationToken).ConfigureAwait(false);
            var raw = Parse(faults.Format, reply.Data);
            var entries = new List<FaultEntry>();
            foreach (var (code, status, count) in raw)
            {
                DtcEnvironment? env = null;
                if (!codesOnly && faults.EnvironmentRequest is { } envPrefix)
                {
                    env = await TryReadEnvironmentAsync(ecu, envPrefix, (ushort)code, cancellationToken).ConfigureAwait(false);
                }

                var (state, lamp) = faults.Format is DtcFormat.BmwUds or DtcFormat.VagUds
                    ? DtcCodec.DecodeUdsStatus(status)
                    : DtcCodec.DecodeStatus(status);
                var text = FormatCode(faults.Format, code);
                var info = knowledge.Find(ecu.Id, text);
                entries.Add(new FaultEntry(
                    ecu,
                    code,
                    text,
                    state,
                    lamp,
                    env?.Count ?? count,
                    env,
                    info ?? DtcKnowledgeBase.Unknown(ecu.Id, text),
                    info is not null));
            }

            return new FaultReadResult(ecu, entries, null, DateTimeOffset.Now);
        }
        catch (DiagnosticException ex)
        {
            return new FaultReadResult(ecu, [], ex.Message, DateTimeOffset.Now);
        }
    }

    /// <summary>Löscht den Fehlerspeicher eines Steuergeräts (nach Bestätigung durch den Benutzer).</summary>
    public async Task ClearAsync(EcuDefinition ecu, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ecu);
        var faults = ecu.Faults ?? throw new InvalidOperationException($"{ecu.Id} hat keinen Fehlerspeicher im Profil.");
        await bus.RequestAsync(ecu, faults.ClearRequest, cancellationToken, retries: 1, elevation: RequestPolicy.FaultClear)
            .ConfigureAwait(false);
    }

    /// <summary>Fehlercode als Text, so wie ihn Werkstatt und Fehlerlisten nennen.</summary>
    public static string FormatCode(DtcFormat format, int code) => format switch
    {
        DtcFormat.Sae2Status => DtcCodec.ToSae((ushort)code),
        DtcFormat.VagUds => DtcCodec.ToSae((ushort)(code >> 8)),
        DtcFormat.VagEngine => DtcCodec.VagEngineCode(code),
        DtcFormat.VagBody => code.ToString("00000", CultureInfo.InvariantCulture),
        DtcFormat.BmwHex2 => code.ToString("X4", CultureInfo.InvariantCulture),
        DtcFormat.BmwUds => code.ToString("X6", CultureInfo.InvariantCulture),
        _ => code.ToString("X2", CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// Zerlegt die Antwort (ohne Dienst-/Statusbyte). KWP2000 und DS2: Anzahl, dann je drei Byte.
    /// UDS: Unterfunktion und Statusmaske, dann je vier Byte bis zum Ende.
    /// </summary>
    public static IReadOnlyList<(int Code, byte Status, int Count)> Parse(DtcFormat format, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            throw new UnexpectedResponseException("Fehlerspeicher: leere Antwort.");
        }

        var result = new List<(int, byte, int)>();
        if (format is DtcFormat.BmwUds or DtcFormat.VagUds)
        {
            if (data.Length < 2 || (data.Length - 2) % 4 != 0)
            {
                throw new UnexpectedResponseException($"Fehlerspeicher: unvollständige UDS-Antwort ({Hex.Format(data)}).");
            }

            for (var i = 2; i < data.Length; i += 4)
            {
                result.Add(((data[i] << 16) | (data[i + 1] << 8) | data[i + 2], data[i + 3], 1));
            }

            return result;
        }

        var count = data[0];
        const int entryLength = 3;
        if (data.Length < 1 + (count * entryLength))
        {
            throw new UnexpectedResponseException(
                $"Fehlerspeicher: {count} Einträge gemeldet, aber nur {data.Length - 1} Byte Daten ({Hex.Format(data)}).");
        }

        for (var i = 0; i < count; i++)
        {
            var e = data.Slice(1 + (i * entryLength), entryLength);
            result.Add(format == DtcFormat.Byte1StatusCount
                ? (e[0], e[1], e[2])
                : ((e[0] << 8) | e[1], e[2], 1));
        }

        return result;
    }

    private async Task<DtcEnvironment?> TryReadEnvironmentAsync(EcuDefinition ecu, byte[] prefix, ushort code, CancellationToken cancellationToken)
    {
        try
        {
            byte[] request = [.. prefix, (byte)(code >> 8), (byte)code];
            var reply = await bus.RequestAsync(ecu, request, cancellationToken, retries: 1).ConfigureAwait(false);

            // Antwort: Anzahl, Code (2), Status, Umweltbedingungen.
            var data = reply.Data;
            return data.Length >= 4 + DtcEnvironment.Length ? DtcEnvironment.Decode(data.AsSpan(4)) : null;
        }
        catch (NegativeResponseException ex) when (ex.ResponseCode == KwpCodes.NrcRequestOutOfRange)
        {
            return null;
        }
    }
}
