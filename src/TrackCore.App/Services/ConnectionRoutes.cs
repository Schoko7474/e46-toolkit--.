using TrackCore.Core.Transport;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics.Detection;
using TrackCore.Protocols.Can;
using TrackCore.Protocols.Gateway;
using TrackCore.Protocols.Link;
using TrackCore.Transport;

namespace TrackCore.App.Services;

/// <summary>Adapter zwischen Laptop und Fahrzeug.</summary>
public enum AdapterKind
{
    /// <summary>Alles probieren, was angeschlossen ist.</summary>
    Auto,

    /// <summary>FTDI-basiertes K+DCAN-Kabel: BMW K-Line und D-CAN, VAG K-Line.</summary>
    KdcanCable,

    /// <summary>CAN-Adapter mit SLCAN-Befehlssatz: VAG TP2.0 und UDS, BMW D-CAN.</summary>
    CanAdapter,

    /// <summary>ENET-Kabel: BMW F- und G-Serie.</summary>
    Enet,
}

/// <summary>Einstellungen der Verbindung zum echten Fahrzeug (bleiben beim Fahrzeugwechsel erhalten).</summary>
public sealed record CableSettings
{
    public AdapterKind Adapter { get; init; } = AdapterKind.Auto;

    public string? PortName { get; init; }

    public EchoMode Echo { get; init; } = EchoMode.Auto;

    public SerialOptions Serial { get; init; } = new();
}

/// <summary>Stellt zusammen, welche Diagnoseleitungen mit dem vorhandenen Adapter möglich sind.</summary>
public static class ConnectionRoutes
{
    /// <summary>
    /// Wege in der Reihenfolge, in der sie probiert werden. Leitungen des eingestellten Fahrzeugs kommen zuerst,
    /// damit die Verbindung zum eigenen Auto sofort steht.
    /// </summary>
    public static IReadOnlyList<DetectionRoute> Build(
        CableSettings settings,
        SerialPortInfo? port,
        IReadOnlyList<EnetVehicle> enet,
        VehicleSpec current,
        Func<string, SerialOptions, IKLineTransport> openSerial)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(enet);
        ArgumentNullException.ThrowIfNull(current);
        var routes = new List<DetectionRoute>();
        foreach (var vehicle in enet)
        {
            routes.Add(new DetectionRoute(LiveLink.BmwEnet, $"ENET {vehicle.Address}", () => new EnetTransport(vehicle.Address), KnownVin: vehicle.Vin));
        }

        if (port is not null && settings.Adapter != AdapterKind.Enet)
        {
            var name = port.PortName;
            DetectionRoute[] cable =
            [
                new(LiveLink.BmwDcan, name, () => openSerial(name, settings.Serial), settings.Echo),
                new(LiveLink.BmwKLine, name, () => openSerial(name, settings.Serial), settings.Echo),
                new(LiveLink.VagKwp1281, name, () => new Kwp1281Transport(openSerial(name, settings.Serial))),
            ];
            DetectionRoute[] can =
            [
                new(LiveLink.VagUds, name, () => Can(CanDialect.VagUds)),
                new(LiveLink.VagTp20, name, () => Can(CanDialect.VagTp20)),
                new(LiveLink.BmwDcan, name, () => Can(CanDialect.BmwDcan)),
            ];
            routes.AddRange(settings.Adapter switch
            {
                AdapterKind.KdcanCable => cable,
                AdapterKind.CanAdapter => can,
                _ => port.IsFtdi ? cable : [.. can, .. cable],
            });
            CanGatewayTransport Can(CanDialect dialect) => new(new SlcanBus(openSerial(name, new SerialOptions())), dialect);
        }

        var preferred = current.Generation.Links;
        return [.. routes.OrderBy(r => preferred.Contains(r.Link) ? 0 : 1)];
    }

    /// <summary>Braucht das Fahrzeug einen CAN-Adapter, weil das K+DCAN-Kabel sein Protokoll nicht übersetzt?</summary>
    public static bool NeedsCanAdapter(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return vehicle.Generation.Links.All(l => l is LiveLink.VagTp20 or LiveLink.VagUds);
    }

    /// <summary>Geht es nur über das ENET-Kabel (BMW G-Serie)?</summary>
    public static bool NeedsEnet(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return vehicle.Generation.Links.All(l => l == LiveLink.BmwEnet);
    }

    /// <summary>Welcher Adapter zum eingestellten Fahrzeug passt, in einem Satz.</summary>
    public static string AdapterFor(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return NeedsCanAdapter(vehicle)
            ? $"{vehicle.Generation.Name}: CAN-Adapter mit SLCAN nötig (z. B. CANable). Das K+DCAN-Kabel übersetzt nur BMW-Telegramme auf CAN."
            : NeedsEnet(vehicle)
                ? $"{vehicle.Generation.Name}: ENET-Kabel (OBD auf Netzwerk) nötig."
                : vehicle.Generation.Links.Contains(LiveLink.BmwEnet)
                    ? $"{vehicle.Generation.Name}: K+DCAN-Kabel (Schalter auf D-CAN) oder ENET-Kabel."
                    : $"{vehicle.Generation.Name}: K+DCAN-Kabel, Schalter auf {vehicle.Connection.SwitchPosition}.";
    }
}
