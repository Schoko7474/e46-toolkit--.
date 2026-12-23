using TrackCore.Core.Vehicles;

namespace TrackCore.App.Services;

/// <summary>Anschluss für eine Diagnoseleitung: Kabel, Schalter und Pins an der OBD-Buchse.</summary>
public sealed record InterfaceHint(string Title, string Vehicles, string Cable, string Switch, string Pins, bool IsCurrent);

/// <summary>Stecker- und Schalterhinweise für alle Leitungen, die TrackCore am echten Fahrzeug spricht.</summary>
public static class InterfaceGuide
{
    public static IReadOnlyList<InterfaceHint> For(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        (LiveLink Link, string Vehicles, string Cable, string Switch, string Pins)[] rows =
        [
            (LiveLink.BmwKLine, "BMW E36, E39, E46, E53, E83", "K+DCAN-Kabel (FTDI)",
                "Schalter auf K-Line: Pin 7 und Pin 8 gebrückt. Ohne Brücke fehlt ein Teil der Steuergeräte.",
                "Pin 7 K-Line, Pin 8 zweite K-Line, Pin 16 Plus, Pin 4 und 5 Masse. Ältere Fahrzeuge: runde 20-Pin-Buchse im Motorraum mit Adapter."),
            (LiveLink.BmwDcan, "BMW E8x, E9x (E90, E91, E92), E60, E63, E70; F-Baureihen mit weniger Diensten als über ENET", "K+DCAN-Kabel (FTDI)",
                "Schalter auf D-CAN: Pin 7 und Pin 8 getrennt. Fahrzeuge vor etwa 03/2007 sprechen dasselbe Telegrammformat noch auf der K-Line (Pin 7).",
                "Pin 6 CAN-High, Pin 14 CAN-Low, Pin 16 Plus, Pin 4 und 5 Masse."),
            (LiveLink.BmwEnet, "BMW F- und G-Baureihen", "ENET-Kabel (OBD auf Netzwerkstecker RJ45)",
                "Kein Schalter. Netzwerkkarte auf automatische Adresse (DHCP) stellen, WLAN aus, nach Zündung an etwa 30 Sekunden warten.",
                "Pin 3, 11, 12 und 13 Ethernet, Pin 8 Aktivierung (über 510 Ω an Pin 16), Pin 4 und 5 Masse."),
            (LiveLink.VagKwp1281, "VW, Audi, Seat, Škoda bis etwa 2004 (z. B. Golf 4)", "K+DCAN-Kabel (FTDI)",
                "Schalter auf K-Line. VAG nutzt nur Pin 7, die Brücke zu Pin 8 stört nicht.",
                "Pin 7 K-Line, Pin 16 Plus, Pin 4 und 5 Masse."),
            (LiveLink.VagTp20, "VW, Audi, Seat, Škoda etwa 2004 bis 2010 (z. B. Golf 5)", "CAN-Adapter mit SLCAN (z. B. CANable, USBtin)",
                "Kein Schalter. Das K+DCAN-Kabel geht hier nicht: Es übersetzt nur BMW-Telegramme auf CAN.",
                "Pin 6 CAN-High, Pin 14 CAN-Low, Pin 4 oder 5 Masse."),
            (LiveLink.VagUds, "VW, Audi, Seat, Škoda ab etwa 2009 (z. B. Golf 6 GTI, Golf 7)", "CAN-Adapter mit SLCAN (z. B. CANable, USBtin)",
                "Kein Schalter. Das K+DCAN-Kabel geht hier nicht.",
                "Pin 6 CAN-High, Pin 14 CAN-Low, Pin 4 oder 5 Masse."),
        ];
        return [.. rows
            .Select(r => new InterfaceHint($"{(r.Link <= LiveLink.BmwEnet ? "BMW" : "VAG")} {VehicleGenerations.Describe(r.Link)}", r.Vehicles, r.Cable, r.Switch, r.Pins, vehicle.Generation.Links.Contains(r.Link)))
            .OrderByDescending(r => r.IsCurrent)];
    }
}
