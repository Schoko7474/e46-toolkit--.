using TrackCore.Core.Vehicles;
using TrackCore.Transport;

namespace TrackCore.App.Services;

public enum SetupState
{
    /// <summary>Noch nicht prüfbar oder noch nicht bestätigt.</summary>
    Open,

    Ok,

    /// <summary>Geht vermutlich nicht oder nicht zuverlässig.</summary>
    Warning,
}

/// <summary>Bewertung eines Schritts: Zustand, ein Satz und was zu tun ist.</summary>
public sealed record SetupCheck(SetupState State, string Status, IReadOnlyList<string> Instructions);

/// <summary>
/// Regeln des Hardware-Assistenten für das K+DCAN-Kabel. Reine Bewertung ohne Zugriff auf Windows:
/// Die gefundenen Anschlüsse kommen von <see cref="PortDiscovery"/>.
/// </summary>
public static class HardwareAssistant
{
    /// <summary>Werkseinstellung des FTDI-Treibers.</summary>
    public const int FtdiDefaultLatencyMs = 16;

    /// <summary>Empfohlene Einstellung für K-Line.</summary>
    public const int RecommendedLatencyMs = 1;

    /// <summary>Welcher Adapter gemeint ist, wenn „Automatisch“ eingestellt ist.</summary>
    public static AdapterKind AdapterInUse(AdapterKind chosen, VehicleSpec vehicle, SerialPortInfo? port) => chosen != AdapterKind.Auto
        ? chosen
        : ConnectionRoutes.NeedsEnet(vehicle)
            ? AdapterKind.Enet
            : ConnectionRoutes.NeedsCanAdapter(vehicle)
                ? AdapterKind.CanAdapter
                : AdapterKind.KdcanCable;

    /// <summary>Latenz und Kippschalter gibt es nur am K+DCAN-Kabel.</summary>
    public static SetupCheck NotNeeded(AdapterKind adapter) => new(
        SetupState.Ok,
        adapter == AdapterKind.Enet ? "Entfällt beim ENET-Kabel." : "Entfällt beim CAN-Adapter.",
        []);

    /// <summary>Schritt 1 für den Adapter, den das Fahrzeug braucht (<paramref name="chosen"/>: vom Benutzer fest eingestellt).</summary>
    public static SetupCheck CheckAdapter(AdapterKind adapter, bool chosen, IReadOnlyList<SerialPortInfo> ports, SerialPortInfo? selected, bool connected)
    {
        switch (adapter)
        {
            case AdapterKind.Enet:
                return new SetupCheck(
                    connected ? SetupState.Ok : SetupState.Open,
                    connected ? "Fahrzeug antwortet am Netzwerkanschluss." : "ENET-Kabel in Netzwerkanschluss und OBD-Buchse stecken.",
                    connected ? [] :
                    [
                        "Der Netzwerkanschluss muss seine Adresse automatisch beziehen (DHCP). WLAN am besten ausschalten.",
                        "Nach „Zündung an“ etwa 30 Sekunden warten, bis Windows eine Adresse 169.254.x.x vergeben hat.",
                        "Fragt die Windows-Firewall nach, TrackCore im privaten Netzwerk erlauben.",
                    ]);
            case AdapterKind.CanAdapter when selected is null:
                return new SetupCheck(
                    SetupState.Open,
                    "Kein Adapter gefunden.",
                    [
                        "CAN-Adapter mit SLCAN-Firmware einstecken (z. B. CANable, USBtin). Er meldet sich als COM-Port.",
                        "CAN-High auf Pin 6, CAN-Low auf Pin 14, Masse auf Pin 4 oder 5 der OBD-Buchse.",
                    ]);
            case AdapterKind.CanAdapter when selected.IsFtdi && !chosen:
                return new SetupCheck(
                    SetupState.Warning,
                    $"An {selected.PortName} steckt ein FTDI-Kabel.",
                    [
                        "Ein K+DCAN-Kabel übersetzt nur BMW-Telegramme auf CAN. Dieses Fahrzeug braucht einen CAN-Adapter mit SLCAN-Firmware (z. B. CANable, USBtin).",
                        "Hat der CAN-Adapter selbst einen FTDI-Chip (CANUSB), links „CAN-Adapter (SLCAN)“ wählen.",
                    ]);
            case AdapterKind.CanAdapter:
                return new SetupCheck(SetupState.Ok, $"Adapter an {selected.PortName}.", []);
            default:
                return CheckCable(ports, selected);
        }
    }

    public static SetupCheck CheckCable(IReadOnlyList<SerialPortInfo> ports, SerialPortInfo? selected)
    {
        ArgumentNullException.ThrowIfNull(ports);
        if (ports.Count == 0 || selected is null)
        {
            return new SetupCheck(
                SetupState.Open,
                "Kein Kabel gefunden.",
                [
                    "K+DCAN-Kabel an einen USB-Anschluss des Laptops stecken. Die Suche läuft von selbst weiter.",
                    "Fehlt der Anschluss auch im Geräte-Manager: FTDI-Treiber (VCP) von ftdichip.com installieren.",
                    "Steht dort ein Ausrufezeichen, das Kabel abziehen, Treiber installieren und neu einstecken.",
                ]);
        }

        if (!selected.IsFtdi)
        {
            var other = ports.FirstOrDefault(p => p.IsFtdi);
            return new SetupCheck(
                SetupState.Warning,
                $"{selected.PortName} ist kein FTDI-Kabel.",
                [
                    other is null
                        ? "K+DCAN-Kabel haben einen FTDI-Chip. Prüfen, ob das richtige Kabel steckt."
                        : $"Links den Anschluss {other.PortName} wählen, dort steckt ein FTDI-Kabel.",
                    "Kabel mit CH340- oder PL2303-Chip halten die Zeiten der K-Line meist nicht ein.",
                ]);
        }

        var count = ports.Count(p => p.IsFtdi);
        return new SetupCheck(
            SetupState.Ok,
            count > 1 ? $"FTDI-Kabel an {selected.PortName} ({count} FTDI-Geräte gefunden)." : $"FTDI-Kabel an {selected.PortName}.",
            []);
    }

    public static SetupCheck CheckLatency(SerialPortInfo? selected)
    {
        if (selected is not { IsFtdi: true } port)
        {
            return new SetupCheck(SetupState.Open, "Wird geprüft, sobald ein FTDI-Kabel gewählt ist.", []);
        }

        if (port.LatencyTimerMs is { } ms && !port.LatencyTooHigh)
        {
            return new SetupCheck(SetupState.Ok, $"Steht auf {ms} ms.", []);
        }

        var status = port.LatencyTimerMs is { } high
            ? $"Steht auf {high} ms, nötig ist {RecommendedLatencyMs} ms. Antworten kommen sonst verspätet und in Stücken an."
            : $"Lässt sich nicht auslesen. Ab Werk sind es {FtdiDefaultLatencyMs} ms, nötig ist {RecommendedLatencyMs} ms.";
        return new SetupCheck(
            SetupState.Warning,
            status,
            [
                "Geräte-Manager öffnen und „Anschlüsse (COM & LPT)“ aufklappen.",
                $"„USB Serial Port ({port.PortName})“ doppelklicken, Reiter „Anschlusseinstellungen“, dann „Erweitert…“.",
                $"„Wartezeit (ms)“ (englisch „Latency Timer“) von {port.LatencyTimerMs ?? FtdiDefaultLatencyMs} auf {RecommendedLatencyMs} stellen, zweimal OK.",
                "Kabel kurz abziehen und wieder einstecken. Der Assistent liest den Wert neu ein.",
            ]);
    }

    public static SetupCheck CheckSwitch(VehicleSpec vehicle, bool confirmed)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var connection = vehicle.Connection;
        return new SetupCheck(
            confirmed ? SetupState.Ok : SetupState.Open,
            $"{vehicle.ShortName}: Schalter auf {connection.SwitchPosition}.",
            [
                connection.Note,
                connection.BridgePins7And8
                    ? "Kabel ohne Schalter: Zwischen Pin 7 und Pin 8 am OBD-Stecker muss Durchgang sein (Multimeter)."
                    : "Kabel ohne Schalter: Zwischen Pin 7 und Pin 8 am OBD-Stecker darf kein Durchgang sein (Multimeter).",
            ]);
    }

    public static SetupCheck CheckVehicle(VehicleSpec vehicle, bool confirmed)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return new SetupCheck(
            confirmed ? SetupState.Ok : SetupState.Open,
            confirmed ? "Kabel steckt, Zündung ist an." : "Kabel anstecken und Zündung einschalten.",
            [
                $"OBD-Buchse: {vehicle.Connection.ObdSocket}",
                "Zündung an (Stellung 2), Motor aus. Radio, Licht und Gebläse ausschalten.",
                "Bei längeren Sitzungen ein Ladegerät anschließen. Unter 12 V Bordspannung brechen Steuergeräte die Diagnose ab.",
            ]);
    }

    public static SetupCheck CheckSafeRead(bool on) => on
        ? new SetupCheck(SetupState.Ok, "An. TrackCore sendet am Fahrzeug nur Lesebefehle.", [])
        : new SetupCheck(SetupState.Warning, "Aus. Für die erste Verbindung einschalten.", []);
}
