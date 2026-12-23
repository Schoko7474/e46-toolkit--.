using TrackCore.Core.Transport;
using TrackCore.Protocols.Can;

namespace TrackCore.Protocols.Gateway;

/// <summary>Diagnoseprotokoll auf dem CAN-Adapter.</summary>
public enum CanDialect
{
    /// <summary>UDS über ISO-TP mit VAG-Kennungen (Golf 6/7, Scirocco, A4 B8/B9, A5, Passat B8 …).</summary>
    VagUds,

    /// <summary>KWP2000 über TP2.0 (Golf 5, Passat B6, Scirocco, CC, A3 8P …).</summary>
    VagTp20,

    /// <summary>D-CAN der BMW ab 03/2007: ISO-TP mit erweiterter Adressierung (0x6F1).</summary>
    BmwDcan,
}

/// <summary>
/// VAG- und BMW-Fahrzeuge über einen CAN-Adapter. Die Zieladresse im KWP-Telegramm ist bei VAG die
/// Steuergeräteadresse aus der Werkstattliste (01 Motor, 17 Kombi, 19 Gateway …), bei BMW die SGBD-Adresse.
/// </summary>
public sealed class CanGatewayTransport(ICanBus bus, CanDialect dialect) : GatewayTransport
{
    /// <summary>OBD-Rundruf (gesetzlich genormte Messwerte und FIN).</summary>
    public const byte ObdFunctionalAddress = 0x33;

    private const byte VagStandardSession = 0x89;

    // VAG-Adresse → UDS-Anfragekennung. Antwort: Motor/Getriebe +8, übrige +0x6A.
    private static readonly Dictionary<byte, (uint Tx, uint Rx)> UdsIds = new()
    {
        [0x01] = (0x7E0, 0x7E8),
        [0x02] = (0x7E1, 0x7E9),
        [0x03] = (0x713, 0x77D),
        [0x08] = (0x746, 0x7B0),
        [0x09] = (0x70E, 0x778),
        [0x15] = (0x715, 0x77F),
        [0x17] = (0x714, 0x77E),
        [0x19] = (0x710, 0x77A),
        [0x44] = (0x712, 0x77C),
    };

    // VAG-Adresse → logische TP2.0-Adresse.
    private static readonly Dictionary<byte, byte> Tp20Addresses = new()
    {
        [0x01] = 0x01,
        [0x02] = 0x02,
        [0x03] = 0x03,
        [0x09] = 0x20,
        [0x17] = 0x07,
        [0x19] = 0x1F,
        [0x44] = 0x09,
        [0x46] = 0x21,
    };

    private Tp20Channel? _tp20;
    private byte _tp20Target;

    public CanDialect Dialect { get; } = dialect;

    public override string Name => $"{bus.Name} · {Describe(Dialect)}";

    public static string Describe(CanDialect dialect) => dialect switch
    {
        CanDialect.VagUds => "UDS über CAN",
        CanDialect.VagTp20 => "TP2.0 (KWP2000 über CAN)",
        _ => "D-CAN (BMW)",
    };

    protected override Task OpenCoreAsync(CancellationToken cancellationToken) => bus.OpenAsync(500_000, cancellationToken);

    protected override async Task CloseCoreAsync()
    {
        if (_tp20 is { } channel)
        {
            _tp20 = null;
            await channel.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        }

        await bus.CloseAsync().ConfigureAwait(false);
    }

    protected override async Task SendCoreAsync(byte target, byte[] data, CancellationToken cancellationToken)
    {
        if (Dialect == CanDialect.VagTp20 && target != ObdFunctionalAddress)
        {
            var channel = await EnsureTp20Async(target, cancellationToken).ConfigureAwait(false);
            await channel.SendAsync(data, cancellationToken).ConfigureAwait(false);
            return;
        }

        await IsoTp(target).SendAsync(data, cancellationToken).ConfigureAwait(false);
    }

    protected override Task<byte[]?> ReceiveCoreAsync(byte target, TimeSpan timeout, CancellationToken cancellationToken) =>
        Dialect == CanDialect.VagTp20 && target != ObdFunctionalAddress
            ? _tp20?.ReceiveAsync(timeout, cancellationToken) ?? Task.FromResult<byte[]?>(null)
            : IsoTp(target).ReceiveAsync(timeout, cancellationToken);

    protected override void DiscardCore() => bus.DiscardInput();

    protected override ValueTask DisposeCoreAsync() => bus.DisposeAsync();

    private IsoTpChannel IsoTp(byte target)
    {
        if (target == ObdFunctionalAddress)
        {
            return new IsoTpChannel(bus, 0x7DF, 0x7E8);
        }

        if (Dialect == CanDialect.BmwDcan)
        {
            return new IsoTpChannel(bus, 0x6F1, 0x600u + target, target, 0xFF);
        }

        return UdsIds.TryGetValue(target, out var ids)
            ? new IsoTpChannel(bus, ids.Tx, ids.Rx)
            : throw new EcuTimeoutException($"Für Steuergerät {target:X2} ist keine UDS-Kennung hinterlegt.", []);
    }

    private async Task<Tp20Channel> EnsureTp20Async(byte target, CancellationToken cancellationToken)
    {
        if (_tp20 is { IsOpen: true } current && _tp20Target == target)
        {
            await current.KeepAliveAsync(cancellationToken).ConfigureAwait(false);
            if (current.IsOpen)
            {
                return current;
            }
        }
        else if (_tp20 is { } other)
        {
            await other.CloseAsync(cancellationToken).ConfigureAwait(false);
        }

        _tp20 = null;
        if (!Tp20Addresses.TryGetValue(target, out var logical))
        {
            throw new EcuTimeoutException($"Für Steuergerät {target:X2} ist keine TP2.0-Adresse hinterlegt.", []);
        }

        var channel = new Tp20Channel(bus, logical);
        if (!await channel.OpenAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new EcuTimeoutException($"Steuergerät {target:X2} öffnet keinen TP2.0-Kanal.", []);
        }

        // Standard-Diagnosesitzung (nur lesend); ohne sie antworten viele Steuergeräte nicht auf 1A/18/21.
        await channel.SendAsync([Kwp.KwpCodes.StartDiagnosticSession, VagStandardSession], cancellationToken).ConfigureAwait(false);
        _ = await channel.ReceiveAsync(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
        _tp20 = channel;
        _tp20Target = target;
        return channel;
    }
}
