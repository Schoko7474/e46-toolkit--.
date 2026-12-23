using TrackCore.Core;
using TrackCore.Core.Profiles;
using TrackCore.Core.Service;
using TrackCore.Protocols.Kwp;

namespace TrackCore.Protocols.Bus;

/// <summary>
/// Erlaubte Dienste. Jede Anfrage wird VOR dem Senden geprüft; alles, was nicht
/// ausdrücklich erlaubt ist, wird blockiert und erreicht nie die Leitung.
/// Grundeinstellung ist <see cref="ReadOnly"/>. Schreibende Dienste gibt es nur als
/// Freigabe für eine einzelne Anfrage (<see cref="FaultClear"/>, <see cref="SimulatedCoding"/>),
/// die die App erst nach ausdrücklicher Bestätigung mitgibt.
/// </summary>
public sealed class RequestPolicy
{
    private delegate bool IoControlCheck(ReadOnlySpan<byte> request);

    /// <summary>Welche Ansteuer-Telegramme (KWP 0x30, UDS 0x2F) die Freigabe umfasst.</summary>
    private readonly IoControlCheck? _ioControl;

    private RequestPolicy(
        string name,
        IReadOnlySet<byte> ds2Commands,
        IReadOnlySet<byte> kwpServices,
        IReadOnlySet<byte> kwpSessions,
        bool simulatorOnly = false,
        IoControlCheck? ioControl = null)
    {
        _ioControl = ioControl;
        Name = name;
        Ds2Commands = ds2Commands;
        KwpServices = kwpServices;
        KwpSessions = kwpSessions;
        SimulatorOnly = simulatorOnly;
    }

    /// <summary>Nur lesen: Identifikation, Messwerte, Sitzungsverwaltung. Kein Schreiben, Löschen, Steuern, Flashen.</summary>
    public static RequestPolicy ReadOnly { get; } = new(
        "Nur lesen",
        new HashSet<byte>
        {
            0x00, // Identifikation
            0x04, // Fehlerspeicher lesen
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
            KwpCodes.DynamicallyDefineLocalIdentifier, // nur Messwerte lesen (2C 10), siehe IsAllowed
            KwpCodes.ReadDtcByStatus,
            KwpCodes.ReadStatusOfDtc,
            KwpCodes.ReadDtcInformation, // UDS
            KwpCodes.ObdCurrentData,
            KwpCodes.ObdStoredCodes,
            KwpCodes.ObdVehicleInformation,
        },
        new HashSet<byte> { KwpCodes.DefaultSession, KwpCodes.UdsDefaultSession, KwpCodes.VagStandardSession });

    /// <summary>
    /// Nur-Lesen-Schutz für die Arbeit am echten Fahrzeug: Identifikation (Teile- und Bosch-Nummern,
    /// Fahrgestellnummer), Messwerte und Fehlerspeicher lesen. Solange er an ist, gilt er für jede Anfrage –
    /// auch wenn eine Seite eine Freigabe mitgibt.
    /// </summary>
    public static RequestPolicy SafeRead { get; } = ReadOnly.Extend("Nur-Lesen-Schutz", ds2: [], kwp: []);

    /// <summary>Lesen + Fehlerspeicher löschen (KWP 0x14, DS2 0x05). Nur pro Anfrage nach Bestätigung.</summary>
    public static RequestPolicy FaultClear { get; } = ReadOnly.Extend(
        "Fehlerspeicher löschen",
        ds2: [0x05],
        kwp: [KwpCodes.ClearDiagnosticInformation]);

    /// <summary>
    /// Lesen + Codierdaten lesen/schreiben (DS2 0x08/0x09). Das Codier-Layout ist ein Modell des
    /// Simulators und am echten Fahrzeug nicht bestätigt: deshalb ausschließlich im Simulator erlaubt.
    /// </summary>
    public static RequestPolicy SimulatedCoding { get; } = ReadOnly.Extend(
        "Codieren (nur Simulator)",
        ds2: [0x08, 0x09],
        kwp: [],
        simulatorOnly: true);

    /// <summary>
    /// Lesen + Servicefunktionen (Batterie registrieren, Service zurücksetzen, DPF-Regeneration:
    /// DS2 0x0E, KWP 0x31/0x3B). Die Telegramme sind ein Modell des Simulators
    /// (siehe <c>ServiceTelegrams</c>): deshalb ausschließlich im Simulator erlaubt.
    /// </summary>
    public static RequestPolicy SimulatedService { get; } = ReadOnly.Extend(
        "Servicefunktion (nur Simulator)",
        ds2: [0x0E],
        kwp: [KwpCodes.StartRoutineByLocalIdentifier, KwpCodes.WriteDataByLocalIdentifier],
        simulatorOnly: true);

    /// <summary>
    /// Lesen + Stellgliedprüfung (KWP 0x30, UDS 0x2F samt erweiterter Sitzung). Erlaubt sind nur die Telegramme aus
    /// <see cref="WorkshopCatalog.IsActuatorControl"/>. Nur pro Anfrage nach Bestätigung.
    /// </summary>
    public static RequestPolicy ActuatorControl { get; } = ReadOnly.Extend(
        "Stellgliedprüfung",
        ds2: [],
        kwp: [KwpCodes.InputOutputControlByLocalIdentifier, KwpCodes.InputOutputControlByIdentifier],
        sessions: [KwpCodes.UdsExtendedSession],
        ioControl: WorkshopCatalog.IsActuatorControl);

    /// <summary>Lesen + Lernwerte zurücksetzen, nur mit dem Telegramm aus <see cref="WorkshopCatalog.IsAdaptationReset"/>.</summary>
    public static RequestPolicy AdaptationReset { get; } = ReadOnly.Extend(
        "Lernwerte zurücksetzen",
        ds2: [],
        kwp: [KwpCodes.InputOutputControlByLocalIdentifier],
        ioControl: WorkshopCatalog.IsAdaptationReset);

    /// <summary>True: Anfragen mit dieser Freigabe werden an einer echten Leitung immer blockiert.</summary>
    public bool SimulatorOnly { get; }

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

                // BMW liest mit „2C 10 <Kennung> …“ Messwerte direkt aus. Alle anderen Unterfunktionen legen im
                // Steuergerät etwas an oder löschen es und bleiben gesperrt.
                if (command == KwpCodes.DynamicallyDefineLocalIdentifier &&
                    (request.Length < 4 || request.Length % 2 != 0 || request.Length > 2 + (2 * KwpCodes.MaxIdentifiersPerRead) || request[1] != KwpCodes.ReadByIdentifierList))
                {
                    reason = $"KWP-Dienst {Hex.Byte(command)} ist im Modus '{Name}' nur zum Lesen von Messwerten freigegeben ({Hex.Byte(command)} {Hex.Byte(KwpCodes.ReadByIdentifierList)} und 1 bis {KwpCodes.MaxIdentifiersPerRead} Kennungen)";
                    return false;
                }

                if (command is KwpCodes.InputOutputControlByLocalIdentifier or KwpCodes.InputOutputControlByIdentifier && _ioControl?.Invoke(request) != true)
                {
                    reason = $"dieses Ansteuer-Telegramm ist im Modus '{Name}' nicht freigegeben";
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

    /// <summary>Prüft zusätzlich, ob die Freigabe an dieser Leitung gilt (Simulator oder echtes Kabel).</summary>
    public void EnsureAllowed(EcuProtocol protocol, ReadOnlySpan<byte> request, bool simulatedTransport)
    {
        if (SimulatorOnly && !simulatedTransport)
        {
            throw new RequestBlockedException(
                $"Anfrage [{Hex.Format(request)}] blockiert: Modus '{Name}' ist nur im Simulator erlaubt.");
        }

        EnsureAllowed(protocol, request);
    }

    private RequestPolicy Extend(string name, byte[] ds2, byte[] kwp, bool simulatorOnly = false, byte[]? sessions = null, IoControlCheck? ioControl = null) => new(
        name,
        new HashSet<byte>(Ds2Commands.Concat(ds2)),
        new HashSet<byte>(KwpServices.Concat(kwp)),
        new HashSet<byte>(KwpSessions.Concat(sessions ?? [])),
        simulatorOnly,
        ioControl);
}
