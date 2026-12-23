using TrackCore.Core;
using TrackCore.Core.Profiles;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;

namespace TrackCore.Diagnostics;

/// <summary>Ergebnis der Identifikation eines Steuergeräts.</summary>
public sealed record EcuScanResult(
    EcuDefinition Ecu,
    bool Reachable,
    IReadOnlyList<IdentValue> Ident,
    byte[] RawIdent,
    TimeSpan Elapsed,
    string? Error)
{
    public string RawIdentHex => Hex.Format(RawIdent);

    public string? Value(string fieldName) =>
        Ident.FirstOrDefault(v => string.Equals(v.Name, fieldName, StringComparison.Ordinal))?.Value;
}

/// <summary>Sucht die Steuergeräte des Profils und liest ihre Identifikation (nur lesend).</summary>
public static class EcuScanner
{
    public static async Task<IReadOnlyList<EcuScanResult>> ScanAsync(
        DiagnosticBus bus,
        IProgress<EcuScanResult>? progress,
        CancellationToken cancellationToken,
        int retries = 1)
    {
        ArgumentNullException.ThrowIfNull(bus);
        var results = new List<EcuScanResult>();
        foreach (var ecu in bus.Profile.Ecus)
        {
            var result = await IdentifyAsync(bus, ecu, cancellationToken, retries).ConfigureAwait(false);
            results.Add(result);
            progress?.Report(result);
        }

        return results;
    }

    public static async Task<EcuScanResult> IdentifyAsync(
        DiagnosticBus bus,
        EcuDefinition ecu,
        CancellationToken cancellationToken,
        int retries = 1)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(ecu);
        var started = DateTimeOffset.Now;
        try
        {
            var reply = await bus.RequestAsync(ecu, ecu.Ident.Request, cancellationToken, retries).ConfigureAwait(false);
            var payload = reply.PayloadAfterEcho(ecu.Ident.EchoLength);
            IReadOnlyList<IdentValue> ident = ecu.Ident.Fields.Count == 0
                ? [new IdentValue("Kennung", IdentCodec.ReadableText(payload))]
                : IdentCodec.Decode(payload, ecu.Ident);
            return new EcuScanResult(ecu, true, ident, payload, reply.Elapsed, null);
        }
        catch (NegativeResponseException ex) when (ecu.Ident.Fields.Count == 0)
        {
            // Wer ablehnt, ist da: Das Steuergerät antwortet, kennt aber diese Kennungsabfrage nicht.
            return new EcuScanResult(ecu, true, [new IdentValue("Kennung", "antwortet, ohne Kennung")], [], DateTimeOffset.Now - started, ex.Message);
        }
        catch (DiagnosticException ex)
        {
            return new EcuScanResult(ecu, false, [], [], DateTimeOffset.Now - started, ex.Message);
        }
    }
}
