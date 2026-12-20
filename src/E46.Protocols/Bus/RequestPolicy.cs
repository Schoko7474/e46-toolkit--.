using E46.Core;
using E46.Core.Profiles;
using E46.Protocols.Kwp;

namespace E46.Protocols.Bus;

/// <summary>
/// Erlaubte Dienste. Jede Anfrage wird VOR dem Senden geprüft; alles, was nicht
/// ausdrücklich erlaubt ist, wird blockiert und erreicht nie die Leitung.
/// Phase 1 nutzt <see cref="ReadOnly"/>: nur lesende Dienste und Sitzungsverwaltung.
/// </summary>
public sealed class RequestPolicy
{
    private RequestPolicy(string name, IReadOnlySet<byte> ds2Commands, IReadOnlySet<byte> kwpServices, IReadOnlySet<byte> kwpSessions)
    {
        Name = name;
        Ds2Commands = ds2Commands;
        KwpServices = kwpServices;
        KwpSessions = kwpSessions;
    }

    /// <summary>Nur lesen: Identifikation, Messwerte, Sitzungsverwaltung. Kein Schreiben, Löschen, Steuern, Flashen.</summary>
    public static RequestPolicy ReadOnly { get; } = new(
        "Nur lesen",
        new HashSet<byte>
        {
            0x00, // Identifikation
            0x0B, // Status / Messwerte lesen
        },
        new HashSet<byte>
        {
            KwpCodes.StartCommunication,
            KwpCodes.StopCommunication,
            KwpCodes.TesterPresent,
            KwpCodes.StartDiagnosticSession, // nur Default-Sitzung, siehe KwpSessions
            KwpCodes.ReadEcuIdentification,
            KwpCodes.ReadDataByLocalIdentifier,
            KwpCodes.ReadDataByCommonIdentifier,
            KwpCodes.ReadDtcByStatus,
        },
        new HashSet<byte> { KwpCodes.DefaultSession });

    public string Name { get; }

    public IReadOnlySet<byte> Ds2Commands { get; }

    public IReadOnlySet<byte> KwpServices { get; }

    public IReadOnlySet<byte> KwpSessions { get; }

    public bool IsAllowed(EcuProtocol protocol, ReadOnlySpan<byte> request, out string reason)
    {
        if (request.IsEmpty)
        {
            reason = "leere Anfrage";
            return false;
        }

        var command = request[0];
        switch (protocol)
        {
            case EcuProtocol.Ds2:
                if (!Ds2Commands.Contains(command))
                {
                    reason = $"DS2-Kommando {Hex.Byte(command)} ist im Modus '{Name}' nicht freigegeben";
                    return false;
                }

                break;

            case EcuProtocol.Kwp2000:
                if (!KwpServices.Contains(command))
                {
                    reason = $"KWP-Dienst {Hex.Byte(command)} ({KwpCodes.DescribeService(command)}) ist im Modus '{Name}' nicht freigegeben";
                    return false;
                }

                if (command == KwpCodes.StartDiagnosticSession &&
                    (request.Length < 2 || !KwpSessions.Contains(request[1])))
                {
                    var session = request.Length < 2 ? "ohne Angabe" : Hex.Byte(request[1]);
                    reason = $"Diagnosesitzung {session} ist im Modus '{Name}' nicht freigegeben";
                    return false;
                }

                break;

            default:
                reason = "unbekanntes Protokoll";
                return false;
        }

        reason = string.Empty;
        return true;
    }

    public void EnsureAllowed(EcuProtocol protocol, ReadOnlySpan<byte> request)
    {
        if (!IsAllowed(protocol, request, out var reason))
        {
            throw new RequestBlockedException($"Anfrage [{Hex.Format(request)}] blockiert: {reason}.");
        }
    }
}
