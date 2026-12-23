using TrackCore.Core;
using TrackCore.Protocols.Kwp;

namespace TrackCore.Protocols;

/// <summary>Basisklasse aller Diagnose-Fehler.</summary>
public class DiagnosticException : Exception
{
    public DiagnosticException(string message)
        : base(message)
    {
    }

    public DiagnosticException(string message, Exception inner)
        : base(message, inner)
    {
    }

    /// <summary>True, wenn eine Wiederholung sinnvoll sein kann (Timeout, Störung).</summary>
    public virtual bool IsTransient => false;
}

/// <summary>
/// Die Verbindung ist getrennt – auch mitten in einer laufenden Abfrage (Fahrzeugwechsel, Kabel gezogen, „Trennen“).
/// Als <see cref="DiagnosticException"/> zeigt sie jede Seite als Meldung an, statt die App zu beenden.
/// </summary>
public sealed class NotConnectedException() : DiagnosticException("Nicht verbunden.");

/// <summary>Keine (vollständige) Antwort innerhalb der Wartezeit.</summary>
public sealed class EcuTimeoutException(string message, byte[] partial) : DiagnosticException(message)
{
    public byte[] PartialData { get; } = partial;

    public override bool IsTransient => true;
}

/// <summary>Prüfsumme eines empfangenen Telegramms stimmt nicht.</summary>
public sealed class ChecksumException(byte[] frame, byte expected, byte actual)
    : DiagnosticException($"Prüfsummenfehler: erwartet {Hex.Byte(expected)}, empfangen {Hex.Byte(actual)} in [{Hex.Format(frame)}].")
{
    public byte[] Frame { get; } = frame;

    public override bool IsTransient => true;
}

/// <summary>Telegramm ist formal ungültig (Länge, Aufbau).</summary>
public sealed class FrameFormatException(string message) : DiagnosticException(message)
{
    public override bool IsTransient => true;
}

/// <summary>Das K-Line-Echo weicht vom gesendeten Telegramm ab (Kollision, Kabel, Kurzschluss).</summary>
public sealed class EchoMismatchException(byte[] sent, byte[] received)
    : DiagnosticException($"K-Line-Echo weicht ab: gesendet [{Hex.Format(sent)}], Echo [{Hex.Format(received)}].")
{
    public byte[] Sent { get; } = sent;

    public byte[] Received { get; } = received;

    public override bool IsTransient => true;
}

/// <summary>Antwort passt nicht zur Anfrage.</summary>
public sealed class UnexpectedResponseException(string message) : DiagnosticException(message)
{
    public override bool IsTransient => true;
}

/// <summary>KWP2000 negative Antwort (7F SID NRC).</summary>
public sealed class NegativeResponseException(byte serviceId, byte responseCode)
    : DiagnosticException(
        $"Steuergerät lehnt Dienst {Hex.Byte(serviceId)} ab: {Hex.Byte(responseCode)} – {KwpCodes.DescribeNrc(responseCode)}.")
{
    public byte ServiceId { get; } = serviceId;

    public byte ResponseCode { get; } = responseCode;

    public override bool IsTransient => ResponseCode == KwpCodes.NrcBusyRepeatRequest;
}

/// <summary>DS2-Antwort mit Status ungleich 0xA0.</summary>
public sealed class Ds2StatusException(byte status)
    : DiagnosticException($"DS2-Steuergerät meldet Status {Hex.Byte(status)} – {Ds2.Ds2Status.Describe(status)}.")
{
    public byte Status { get; } = status;

    public override bool IsTransient => Status == Ds2.Ds2Status.Busy;
}

/// <summary>Anfrage wurde vom Schutz blockiert und NICHT gesendet.</summary>
public sealed class RequestBlockedException(string message) : DiagnosticException(message);
