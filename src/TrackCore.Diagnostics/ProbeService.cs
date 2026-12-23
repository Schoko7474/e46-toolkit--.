using System.Text.Json;
using TrackCore.Core;
using TrackCore.Core.Profiles;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;
using TrackCore.Protocols.Kwp;

namespace TrackCore.Diagnostics;

/// <summary>Ein Ergebnis des Probe-Werkzeugs.</summary>
public sealed record ProbeEntry(string Ecu, string Request, bool Positive, string Status, string Response, int Length);

/// <summary>
/// Werkzeug für den ersten Fahrzeugtest: findet heraus, welche lesenden Anfragen das echte
/// Steuergerät beantwortet. Benutzt ausschließlich lesende Dienste – der Bus blockiert alles
/// andere, bevor es gesendet wird. Ergebnisse werden als JSON gespeichert und dienen dazu,
/// das Fahrzeugprofil zu bestätigen ("verified": true).
/// </summary>
public static class ProbeService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>KWP 0x21: Local Identifier <paramref name="first"/> bis <paramref name="last"/> abfragen.</summary>
    public static Task<IReadOnlyList<ProbeEntry>> ScanLocalIdentifiersAsync(
        DiagnosticBus bus,
        EcuDefinition ecu,
        byte first,
        byte last,
        IProgress<ProbeEntry>? progress,
        CancellationToken cancellationToken) =>
        ScanAsync(bus, ecu, KwpCodes.ReadDataByLocalIdentifier, first, last, progress, cancellationToken);

    /// <summary>KWP 0x1A: Identifikations-Optionen abfragen (üblich 0x80–0x9F).</summary>
    public static Task<IReadOnlyList<ProbeEntry>> ScanIdentificationOptionsAsync(
        DiagnosticBus bus,
        EcuDefinition ecu,
        byte first,
        byte last,
        IProgress<ProbeEntry>? progress,
        CancellationToken cancellationToken) =>
        ScanAsync(bus, ecu, KwpCodes.ReadEcuIdentification, first, last, progress, cancellationToken);

    /// <summary>Eine einzelne (lesende) Anfrage. Nicht freigegebene Dienste werden blockiert.</summary>
    public static async Task<ProbeEntry> TryRequestAsync(
        DiagnosticBus bus,
        EcuDefinition ecu,
        byte[] request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(ecu);
        try
        {
            var reply = await bus.RequestAsync(ecu, request, cancellationToken, retries: 0).ConfigureAwait(false);
            return new ProbeEntry(ecu.Id, Hex.Format(request), true, "positiv", Hex.Format(reply.Data), reply.Data.Length);
        }
        catch (NegativeResponseException ex)
        {
            return new ProbeEntry(ecu.Id, Hex.Format(request), false, $"NRC {Hex.Byte(ex.ResponseCode)} {KwpCodes.DescribeNrc(ex.ResponseCode)}", string.Empty, 0);
        }
        catch (DiagnosticException ex)
        {
            return new ProbeEntry(ecu.Id, Hex.Format(request), false, ex.Message, string.Empty, 0);
        }
    }

    /// <summary>
    /// Prüft, ob ein Steuergerät mit dem Profil-Protokoll antwortet, und falls nicht,
    /// ob es auf der jeweils anderen Leitung (DS2 bzw. KWP2000) unter derselben Adresse reagiert.
    /// </summary>
    public static async Task<IReadOnlyList<ProbeEntry>> DetectProtocolAsync(
        DiagnosticBus bus,
        EcuDefinition ecu,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(ecu);
        var results = new List<ProbeEntry>
        {
            await TryRequestAsync(bus, ecu, ecu.Ident.Request, cancellationToken).ConfigureAwait(false),
        };

        var alternative = ecu.Protocol == EcuProtocol.Kwp2000
            ? (Protocol: EcuProtocol.Ds2, Request: new byte[] { 0x00 })
            : (Protocol: EcuProtocol.Kwp2000, Request: new byte[] { KwpCodes.ReadEcuIdentification, 0x80 });
        var line = bus.Profile.Ecus.FirstOrDefault(e => e.Protocol == alternative.Protocol)?.LineId;
        if (line is null)
        {
            return results;
        }

        var probe = ecu with
        {
            Id = ecu.Id + "?" + alternative.Protocol,
            Protocol = alternative.Protocol,
            LineId = line,
            DiagnosticSession = null,
        };
        results.Add(await TryRequestAsync(bus, probe, alternative.Request, cancellationToken).ConfigureAwait(false));
        return results;
    }

    public static string ToJson(IEnumerable<ProbeEntry> entries, string transportName, string profileId)
    {
        var report = new
        {
            created = DateTimeOffset.Now,
            transport = transportName,
            profile = profileId,
            hint = "Nur lesende Anfragen. Positive Antworten zeigen, welche Datenblöcke das Steuergerät liefert.",
            entries,
        };
        return JsonSerializer.Serialize(report, JsonOptions);
    }

    private static async Task<IReadOnlyList<ProbeEntry>> ScanAsync(
        DiagnosticBus bus,
        EcuDefinition ecu,
        byte service,
        byte first,
        byte last,
        IProgress<ProbeEntry>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(ecu);
        if (ecu.Protocol != EcuProtocol.Kwp2000)
        {
            throw new NotSupportedException("Der Identifier-Scan ist für KWP2000-Steuergeräte gedacht.");
        }

        var results = new List<ProbeEntry>();
        for (var id = (int)first; id <= last; id++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = await TryRequestAsync(bus, ecu, [service, (byte)id], cancellationToken).ConfigureAwait(false);
            results.Add(entry);
            progress?.Report(entry);
        }

        return results;
    }
}
