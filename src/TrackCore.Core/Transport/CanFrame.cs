namespace TrackCore.Core.Transport;

/// <summary>Eine CAN-Botschaft mit 11-Bit-Kennung.</summary>
public sealed record CanFrame(uint Id, byte[] Data)
{
    public override string ToString() => $"{Id:X3} [{Hex.Format(Data)}]";
}

/// <summary>CAN-Ebene eines Adapters (SLCAN-Gerät am Fahrzeug oder nachgebildeter Bus im Test).</summary>
public interface ICanBus : IAsyncDisposable
{
    string Name { get; }

    bool IsOpen { get; }

    Task OpenAsync(int bitrate, CancellationToken cancellationToken);

    Task SendAsync(CanFrame frame, CancellationToken cancellationToken);

    /// <summary>Nächste Botschaft oder null, wenn innerhalb von <paramref name="timeout"/> nichts ankam.</summary>
    Task<CanFrame?> ReceiveAsync(TimeSpan timeout, CancellationToken cancellationToken);

    void DiscardInput();

    Task CloseAsync();
}
