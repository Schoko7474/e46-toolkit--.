namespace TrackCore.Core.Transport;

/// <summary>
/// Byte-Ebene einer K-Line-Verbindung. Implementiert vom echten Kabel (FTDI/COM-Port)
/// und vom Simulator. Alles darüber (DS2, KWP2000, Dienste) ist für beide identisch.
/// </summary>
public interface IKLineTransport : IAsyncDisposable
{
    /// <summary>Anzeigename, z. B. "COM3 (FTDI)" oder "Simulator".</summary>
    string Name { get; }

    /// <summary>True für den Simulator. Die UI zeigt das dauerhaft an.</summary>
    bool IsSimulated { get; }

    bool IsOpen { get; }

    LineSettings? CurrentSettings { get; }

    Task OpenAsync(LineSettings settings, CancellationToken cancellationToken);

    /// <summary>Stellt Baudrate/Parität um, ohne die Verbindung zu schließen.</summary>
    Task ConfigureAsync(LineSettings settings, CancellationToken cancellationToken);

    Task CloseAsync();

    /// <summary>Schreibt Bytes auf die Leitung. Ein K-Line-Kabel liefert sie i. d. R. als Echo zurück.</summary>
    Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken);

    /// <summary>
    /// Liest verfügbare Bytes (mindestens 1, höchstens buffer.Length).
    /// Gibt 0 zurück, wenn innerhalb von <paramref name="timeout"/> nichts ankam.
    /// </summary>
    Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary>Erzeugt das Fast-Init-Muster (Leitung low, dann high).</summary>
    Task SendWakeupAsync(TimeSpan low, TimeSpan high, CancellationToken cancellationToken);

    /// <summary>Verwirft alle bereits empfangenen, noch nicht gelesenen Bytes.</summary>
    void DiscardInput();
}
