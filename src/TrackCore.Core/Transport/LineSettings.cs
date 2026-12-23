namespace TrackCore.Core.Transport;

/// <summary>Parität der seriellen Leitung.</summary>
public enum SerialParity
{
    None,
    Even,
    Odd,
}

/// <summary>Art der Reizung (Wake-up), bevor ein Steuergerät antwortet.</summary>
public enum WakeupMode
{
    /// <summary>Keine Reizung (z. B. DS2).</summary>
    None,

    /// <summary>KWP2000 Fast-Init: 25 ms Low, 25 ms High, danach StartCommunication.</summary>
    FastInit,

    /// <summary>5-Baud-Reizung (ISO 9141) für KWP1281, übernimmt der KWP1281-Transport.</summary>
    FiveBaud,
}

/// <summary>Rahmen der KWP2000-Telegramme.</summary>
public enum KwpFraming
{
    /// <summary>ISO 14230: Länge im Formatbyte, Summe als Prüfbyte.</summary>
    Iso14230,

    /// <summary>
    /// KWP2000* von BMW: festes Formatbyte 0xB8, eigenes Längenbyte, XOR als Prüfbyte. Ohne Reizung und ohne
    /// StartCommunication, auf derselben Leitung wie DS2.
    /// </summary>
    BmwStar,
}

/// <summary>
/// Physikalische Leitungsparameter und Protokoll-Timing für eine K-Line-Verbindung.
/// Alle Zeiten in Millisekunden. Werte stammen aus dem Fahrzeugprofil.
/// </summary>
public sealed record LineSettings
{
    public required string Id { get; init; }

    public required int BaudRate { get; init; }

    public SerialParity Parity { get; init; } = SerialParity.None;

    public int DataBits { get; init; } = 8;

    public int StopBits { get; init; } = 1;

    public WakeupMode Wakeup { get; init; } = WakeupMode.None;

    public KwpFraming Framing { get; init; } = KwpFraming.Iso14230;

    /// <summary>Fast-Init: Dauer des Low-Pegels (TiniL).</summary>
    public int WakeupLowMs { get; init; } = 25;

    /// <summary>Fast-Init: Dauer des High-Pegels nach dem Low-Pegel.</summary>
    public int WakeupHighMs { get; init; } = 25;

    /// <summary>Ruhezeit auf der Leitung vor einer Reizung (W5).</summary>
    public int IdleBeforeWakeupMs { get; init; } = 300;

    /// <summary>Maximale Wartezeit auf das erste Antwort-Byte (P2max, bewusst großzügig).</summary>
    public int ResponseTimeoutMs { get; init; } = 1000;

    /// <summary>Wartezeit nach "Response Pending" (NRC 0x78, P2*max).</summary>
    public int PendingTimeoutMs { get; init; } = 5000;

    /// <summary>Maximaler Abstand zwischen zwei Bytes eines Telegramms.</summary>
    public int InterByteTimeoutMs { get; init; } = 50;

    /// <summary>Mindestabstand zwischen Antwort und nächster Anfrage (P3min).</summary>
    public int MinRequestGapMs { get; init; } = 55;

    /// <summary>Nach dieser Ruhezeit verwirft das Steuergerät die Sitzung (P3max).</summary>
    public int SessionTimeoutMs { get; init; } = 5000;

    /// <summary>Intervall für TesterPresent, solange eine Sitzung aktiv gehalten wird.</summary>
    public int KeepAliveIntervalMs { get; init; } = 2000;

    /// <summary>
    /// Leitung ohne K-Line-Sitzung (D-CAN, ENET, CAN-Adapter): weder Reizung noch StartCommunication,
    /// StopCommunication oder TesterPresent.
    /// </summary>
    public bool Sessionless { get; init; }

    /// <summary>Dauer eines Zeichens auf der Leitung (Start + Daten + Parität + Stop).</summary>
    public double ByteTimeMs =>
        (1 + DataBits + (Parity == SerialParity.None ? 0 : 1) + StopBits) * 1000.0 / BaudRate;

    /// <summary>True, wenn beide Einstellungen elektrisch dieselbe Leitungskonfiguration ergeben.</summary>
    public bool IsSameWire(LineSettings other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return BaudRate == other.BaudRate && Parity == other.Parity && DataBits == other.DataBits &&
               StopBits == other.StopBits;
    }

    public string Describe() =>
        $"{BaudRate} Baud, {DataBits}{Parity.ToString()[0]}{StopBits}" +
        (Wakeup == WakeupMode.None ? string.Empty : $", {Wakeup}") + (Framing == KwpFraming.BmwStar ? ", KWP2000*" : string.Empty);
}
