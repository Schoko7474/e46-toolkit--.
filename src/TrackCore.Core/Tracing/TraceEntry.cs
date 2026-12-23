using System.Globalization;

namespace TrackCore.Core.Tracing;

public enum TraceKind
{
    /// <summary>Gesendetes Telegramm (Tester → Steuergerät).</summary>
    Tx,

    /// <summary>Empfangenes Telegramm (Steuergerät → Tester).</summary>
    Rx,

    /// <summary>Echo-Auffälligkeit auf der K-Line.</summary>
    Echo,

    /// <summary>Fast-Init-Reizung.</summary>
    Wakeup,

    /// <summary>Umschalten der Leitungsparameter (Baudrate/Parität).</summary>
    Line,

    Info,
    Warning,
    Error,
}

/// <summary>Ein Eintrag im Telegramm-Mitschnitt.</summary>
public sealed record TraceEntry(DateTimeOffset Time, TraceKind Kind, string Channel, byte[] Data, string? Note)
{
    public string HexData => Hex.Format(Data);

    public string Arrow => Kind switch
    {
        TraceKind.Tx => "→",
        TraceKind.Rx => "←",
        TraceKind.Wakeup => "⚡",
        TraceKind.Line => "⇄",
        TraceKind.Error => "✖",
        TraceKind.Warning => "!",
        _ => "·",
    };

    public string TimeText => Time.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

    public override string ToString() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{TimeText} {Kind,-7} {Channel,-6} {HexData}{(Note is null ? string.Empty : "  ; " + Note)}");
}
