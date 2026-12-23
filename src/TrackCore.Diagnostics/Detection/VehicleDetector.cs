using System.Text;
using System.Text.RegularExpressions;
using TrackCore.Core.Profiles;
using TrackCore.Core.Tracing;
using TrackCore.Core.Transport;
using TrackCore.Core.Vehicles;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;
using TrackCore.Protocols.Link;

namespace TrackCore.Diagnostics.Detection;

/// <summary>Ein Weg zum Fahrzeug, den die Erkennung ausprobiert.</summary>
/// <param name="Link">Diagnoseleitung.</param>
/// <param name="Adapter">Anzeigename des Adapters, z. B. „COM5“ oder „ENET 169.254.11.4“.</param>
/// <param name="Open">Baut den Transport neu auf (für Erkennung und anschließende Verbindung).</param>
/// <param name="Echo">Echo-Erkennung (nur echte Eindrahtleitung).</param>
/// <param name="KnownVin">Fahrgestellnummer, die sich schon beim Suchen gemeldet hat (ENET).</param>
public sealed record DetectionRoute(LiveLink Link, string Adapter, Func<IKLineTransport> Open, EchoMode Echo = EchoMode.None, string? KnownVin = null);

/// <summary>Ein gefundenes Steuergerät mit seiner Kennung.</summary>
public sealed record DetectedEcu(string ShortName, byte Address, string Ident);

/// <summary>Ergebnis der automatischen Erkennung.</summary>
public sealed record DetectionResult(
    DetectionRoute Route,
    string? Vin,
    IReadOnlyList<DetectedEcu> Ecus,
    LiveCapabilities Capabilities,
    VehicleMatch Match)
{
    /// <summary>Profil für die Verbindung mit einem (evtl. vom Benutzer korrigierten) Fahrzeug.</summary>
    public VehicleProfile ProfileFor(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        if (Route.Link != LiveLink.BmwKLine || !vehicle.RealVehicleSupported)
        {
            return LiveProfiles.Create(vehicle, Route.Link, Capabilities);
        }

        var profile = ProfileLoader.Load(vehicle);
        return Capabilities.EngineIsKwpStar ? LiveProfiles.OverKwpStar(profile) : profile;
    }
}

/// <summary>
/// Findet heraus, was am Kabel hängt: probiert die Leitungen nacheinander, liest Kennungen und
/// Fahrgestellnummer und schlägt das Fahrzeug vor. Es gehen ausschließlich Lesebefehle auf die Leitung;
/// der Nur-Lesen-Schutz des Busses ist dabei fest eingeschaltet.
/// </summary>
public sealed partial class VehicleDetector(KnownVehicles known, ITraceSink? trace = null)
{
    private readonly ITraceSink _trace = trace ?? NullTraceSink.Instance;

    public async Task<DetectionResult?> DetectAsync(
        IReadOnlyList<DetectionRoute> routes,
        VehicleSpec current,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(current);
        Exception? portError = null;
        foreach (var route in routes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report($"{route.Adapter}: {VehicleGenerations.Describe(route.Link)} wird geprüft …");
            try
            {
                if (await TryRouteAsync(route, current, progress, cancellationToken).ConfigureAwait(false) is { } result)
                {
                    return result;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                portError = ex;
                _trace.Warning("ERKENNUNG", $"{route.Adapter}: {ex.Message}");
            }
        }

        // Ließ sich gar kein Anschluss öffnen, ist das die eigentliche Ursache – nicht „keine Antwort“.
        return portError is null ? null : throw new IOException(portError.Message, portError);
    }

    private async Task<DetectionResult?> TryRouteAsync(DetectionRoute route, VehicleSpec current, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        // Auf derselben Leitung gibt es zwei Generationen; die eindeutigere wird zuerst gefragt.
        LiveCapabilities[] variants = route.Link switch
        {
            LiveLink.BmwDcan => [new(ModernBmw: true), new()],
            LiveLink.BmwEnet => [new(ModernBmw: true)],
            LiveLink.BmwKLine => [new(EngineIsKwp: true), new(EngineIsKwpStar: true), new()],
            _ => [new()],
        };
        var transport = route.Open();
        await using var ownedTransport = transport.ConfigureAwait(false);
        foreach (var variant in variants)
        {
            var profile = LiveProfiles.Probe(route.Link, variant);
            var bus = new DiagnosticBus(transport, profile, _trace, new BusOptions
            {
                EchoMode = route.Echo,
                Policy = RequestPolicy.ReadOnly,
                KeepAlive = false,
                SafeRead = true,
                Retries = 0,
            });
            await using var ownedBus = bus.ConfigureAwait(false);
            await bus.ConnectAsync(cancellationToken).ConfigureAwait(false);
            var ecus = await FindEcusAsync(bus, route.Link, variant, cancellationToken).ConfigureAwait(false);
            if (ecus.Count == 0 || !Confirms(variant, route.Link, ecus.Keys))
            {
                continue;
            }

            progress?.Report($"{ecus.Count} Steuergeräte antworten. Fahrgestellnummer wird gelesen …");
            var capabilities = variant;
            var vin = route.KnownVin ?? await ReadVinAsync(bus, ecus.Keys, cancellationToken).ConfigureAwait(false);
            capabilities = await ReadObdAsync(bus, route.Link, capabilities, cancellationToken).ConfigureAwait(false);
            vin ??= capabilities.ObdAddress is { } address ? await ReadObdVinAsync(bus, route.Link, address, cancellationToken).ConfigureAwait(false) : null;
            var facts = new DetectionFacts(route.Link, vin, capabilities.ModernBmw, capabilities.EngineIsKwp, ecus.GetValueOrDefault(LiveProfiles.EngineId, string.Empty));
            var match = VehicleMatcher.Match(facts, known, current);
            return new DetectionResult(
                route,
                vin,
                [.. ecus.Select(e => (Ecu: profile.GetEcu(e.Key), Ident: e.Value)).Select(e => new DetectedEcu(e.Ecu.Label, e.Ecu.Address, e.Ident))],
                capabilities,
                match);
        }

        return null;
    }

    /// <summary>
    /// F-/G-Serie erkennt man am zentralen Gateway: Ältere Steuergeräte lehnen die UDS-Abfrage zwar ab, antworten
    /// aber auch. An der K-Line gilt KWP2000 nur, wenn das Motorsteuergerät selbst darauf antwortet.
    /// </summary>
    private static bool Confirms(LiveCapabilities variant, LiveLink link, ICollection<string> found) => link switch
    {
        LiveLink.BmwDcan or LiveLink.BmwEnet when variant.ModernBmw => found.Contains("ZGW"),
        LiveLink.BmwKLine when variant.EngineIsKwp || variant.EngineIsKwpStar => found.Contains(LiveProfiles.EngineId),
        _ => true,
    };

    /// <summary>Kennungen von Motor, Gateway und Kombi. Meldet sich eines, ist die Leitung richtig.</summary>
    private static async Task<Dictionary<string, string>> FindEcusAsync(DiagnosticBus bus, LiveLink link, LiveCapabilities variant, CancellationToken cancellationToken)
    {
        // Attempts: so viele Steuergeräte dürfen anfangs schweigen, bevor die Leitung als falsch gilt.
        (string[] Order, int Attempts) plan = link switch
        {
            LiveLink.BmwDcan or LiveLink.BmwEnet when variant.ModernBmw => (["ZGW", LiveProfiles.EngineId, "EWS", "KOMBI"], 1),
            LiveLink.BmwDcan or LiveLink.BmwEnet => ([LiveProfiles.EngineId, "EWS", "KOMBI", "GM5"], 3),
            LiveLink.BmwKLine when variant.EngineIsKwp || variant.EngineIsKwpStar => ([LiveProfiles.EngineId, "KOMBI", "LSZ", "EWS", "GM5"], 1),
            LiveLink.BmwKLine => (["KOMBI", LiveProfiles.EngineId, "GM5", "LSZ", "EWS"], 3),
            LiveLink.VagKwp1281 => ([LiveProfiles.EngineId, "KOMBI"], 2),
            _ => ([LiveProfiles.EngineId, "GATEWAY", "KOMBI"], 2),
        };
        var silent = 0;
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var ecu in plan.Order.Select(id => bus.Profile.Ecus.FirstOrDefault(e => e.Id == id)).OfType<EcuDefinition>())
        {
            var scan = await EcuScanner.IdentifyAsync(bus, ecu, cancellationToken, retries: 0).ConfigureAwait(false);
            if (!scan.Reachable)
            {
                if (found.Count == 0 && ++silent >= plan.Attempts)
                {
                    break;
                }

                continue;
            }

            var ident = scan.Ident.Count > 0 ? scan.Ident[0].Value : string.Empty;
            if (link == LiveLink.VagUds && ecu.Id == LiveProfiles.EngineId)
            {
                // Systembezeichnung enthält Hubraum und Bauart, z. B. „2.0l R4/4V TFSI“.
                var name = await TryAsync(bus, ecu, [0x22, 0xF1, 0x97], cancellationToken).ConfigureAwait(false);
                ident = name is { Length: > 2 } ? $"{ident} {IdentCodec.ReadableText(name.AsSpan(2))}" : ident;
            }

            found[ecu.Id] = ident;
        }

        return found;
    }

    private static async Task<string?> ReadVinAsync(DiagnosticBus bus, IEnumerable<string> ecuIds, CancellationToken cancellationToken)
    {
        foreach (var ecu in ecuIds.Select(bus.Profile.GetEcu).Where(e => e.Vin is not null))
        {
            if (FindVin(await TryAsync(bus, ecu, ecu.Vin!.Request, cancellationToken).ConfigureAwait(false)) is { } vin)
            {
                return vin;
            }
        }

        return null;
    }

    /// <summary>Unterstützte OBD-Messwerte abfragen: am CAN-Adapter per Rundruf, am BMW-Kabel direkt beim Motorsteuergerät.</summary>
    private static async Task<LiveCapabilities> ReadObdAsync(DiagnosticBus bus, LiveLink link, LiveCapabilities capabilities, CancellationToken cancellationToken)
    {
        if (link is LiveLink.BmwKLine or LiveLink.VagKwp1281)
        {
            return capabilities;
        }

        byte[] addresses = link switch
        {
            LiveLink.VagTp20 or LiveLink.VagUds => [0x33],
            LiveLink.BmwDcan when bus.Transport is Protocols.Gateway.CanGatewayTransport => [0x33],
            _ => [0x12],
        };
        foreach (var address in addresses)
        {
            var ecu = LiveProfiles.ObdEcu(link, address);
            var pids = new HashSet<byte>();
            for (var start = 0; start <= 0x60; start += 0x20)
            {
                var reply = await TryAsync(bus, ecu, [0x01, (byte)start], cancellationToken).ConfigureAwait(false);
                if (reply is not { Length: >= 5 } || reply[0] != start)
                {
                    break;
                }

                for (var bit = 0; bit < 32; bit++)
                {
                    if ((reply[1 + (bit / 8)] & (0x80 >> (bit % 8))) != 0)
                    {
                        pids.Add((byte)(start + bit + 1));
                    }
                }

                if (!pids.Contains((byte)(start + 0x20)))
                {
                    break;
                }
            }

            if (pids.Count > 0)
            {
                return capabilities with { ObdAddress = address, ObdPids = pids };
            }
        }

        return capabilities;
    }

    private static async Task<string?> ReadObdVinAsync(DiagnosticBus bus, LiveLink link, byte address, CancellationToken cancellationToken) =>
        FindVin(await TryAsync(bus, LiveProfiles.ObdEcu(link, address), [0x09, 0x02], cancellationToken).ConfigureAwait(false));

    private static async Task<byte[]?> TryAsync(DiagnosticBus bus, EcuDefinition ecu, byte[] request, CancellationToken cancellationToken)
    {
        try
        {
            return (await bus.RequestAsync(ecu, request, cancellationToken, retries: 0).ConfigureAwait(false)).Data;
        }
        catch (DiagnosticException)
        {
            return null;
        }
    }

    private static string? FindVin(byte[]? data)
    {
        if (data is null)
        {
            return null;
        }

        var match = VinPattern().Match(Encoding.Latin1.GetString(data));
        return match.Success ? match.Value : null;
    }

    [GeneratedRegex("[A-HJ-NPR-Z0-9]{3}[A-HJ-NPR-Z0-9]{14}")]
    private static partial Regex VinPattern();
}
