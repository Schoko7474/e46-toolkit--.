using System.Buffers.Binary;
using TrackCore.Core.Vehicles;

namespace TrackCore.Core.Service;

/// <summary>Serviceumfang der Wartungsanzeige.</summary>
public enum ServiceItem : byte
{
    /// <summary>Motoröl (CBS) bzw. Ölservice (SIA).</summary>
    EngineOil = 1,

    /// <summary>Bremsflüssigkeit (zeitabhängig).</summary>
    BrakeFluid = 2,

    /// <summary>Fahrzeug-Check (CBS) bzw. Inspektion (SIA).</summary>
    VehicleCheck = 3,

    /// <summary>Bremsbeläge vorn.</summary>
    BrakePadsFront = 4,

    /// <summary>Bremsbeläge hinten.</summary>
    BrakePadsRear = 5,
}

/// <summary>Ein Serviceumfang, wie ihn das Kombi meldet.</summary>
/// <param name="Item">Umfang.</param>
/// <param name="RemainingPercent">Rest in Prozent (0 = fällig).</param>
/// <param name="RemainingKm">Restweg in km (null = rein zeitabhängig). Negativ = überzogen.</param>
/// <param name="RemainingMonths">Restzeit in Monaten (null = rein wegabhängig). Negativ = überzogen.</param>
public sealed record ServiceItemStatus(ServiceItem Item, int RemainingPercent, int? RemainingKm, int? RemainingMonths)
{
    public bool Due => RemainingPercent <= 0 || RemainingKm is <= 0 || RemainingMonths is <= 0;

    public string Name => ServiceTelegrams.NameOf(Item);
}

/// <summary>Im Energiemanagement registrierte Batterie.</summary>
/// <param name="CapacityAh">Kapazität.</param>
/// <param name="Type">Typ.</param>
/// <param name="RegisteredAtKm">Kilometerstand der Registrierung.</param>
/// <param name="DaysSinceRegistration">Tage seit der Registrierung.</param>
/// <param name="StateOfChargePercent">Ladezustand laut IBS.</param>
/// <param name="StateOfHealthPercent">Alterung laut IBS (100 = neu).</param>
public sealed record BatteryRegistration(
    int CapacityAh,
    BatteryType Type,
    int RegisteredAtKm,
    int DaysSinceRegistration,
    int StateOfChargePercent,
    int StateOfHealthPercent);

/// <summary>
/// Telegramme der Servicefunktionen (Batterie registrieren, Service zurücksetzen, DPF-Regeneration).
/// <para>
/// WICHTIG: Wie das Codier-Layout (<see cref="Coding.CodingCatalog"/>) sind diese Telegramme ein
/// <b>Modell des Simulators</b>. Am echten Fahrzeug laufen diese Funktionen über herstellerspezifische
/// Jobs (E46: DS2/KWP, E9x/F0x: UDS über D-CAN), die hier nicht hinterlegt sind. Die schreibenden
/// Telegramme sind deshalb nur im Simulator freigegeben (<c>RequestPolicy.SimulatedService</c>).
/// </para>
/// </summary>
public static class ServiceTelegrams
{
    /// <summary>DS2 (Kombi): Serviceumfänge lesen = Status lesen 0x0B mit Kennung 0x20.</summary>
    public static byte[] ReadServiceRequest() => [0x0B, 0x20];

    /// <summary>DS2 (Kombi): Serviceumfang zurücksetzen (Simulator-Modell).</summary>
    public const byte ResetServiceCommand = 0x0E;

    public static byte[] ResetServiceRequest(ServiceItem item) => [ResetServiceCommand, 0x20, (byte)item];

    /// <summary>KWP (DDE): Batterie lesen = ReadDataByLocalIdentifier 0xB0.</summary>
    public static byte[] ReadBatteryRequest() => [0x21, 0xB0];

    /// <summary>KWP (DDE): Batteriewechsel registrieren = WriteDataByLocalIdentifier 0xB0 (Simulator-Modell).</summary>
    public static byte[] RegisterBatteryRequest(int capacityAh, BatteryType type) =>
        [0x3B, 0xB0, (byte)Math.Clamp(capacityAh, 1, 255), (byte)type];

    /// <summary>KWP (DDE): Zwangsregeneration des Partikelfilters = StartRoutineByLocalIdentifier 0xC0 (Simulator-Modell).</summary>
    public static byte[] DpfRegenerationRequest() => [0x31, 0xC0];

    public const int BatteryPayloadLength = 10;

    public static string NameOf(ServiceItem item) => item switch
    {
        ServiceItem.EngineOil => "Motoröl",
        ServiceItem.BrakeFluid => "Bremsflüssigkeit",
        ServiceItem.VehicleCheck => "Fahrzeug-Check",
        ServiceItem.BrakePadsFront => "Bremsbeläge vorn",
        ServiceItem.BrakePadsRear => "Bremsbeläge hinten",
        _ => item.ToString(),
    };

    /// <summary>Welche Umfänge die Wartungsanzeige des Fahrzeugs kennt.</summary>
    public static IReadOnlyList<ServiceItem> ItemsFor(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return vehicle.HasCbs
            ? [ServiceItem.EngineOil, ServiceItem.BrakeFluid, ServiceItem.VehicleCheck, ServiceItem.BrakePadsFront, ServiceItem.BrakePadsRear]
            : [ServiceItem.EngineOil, ServiceItem.VehicleCheck, ServiceItem.BrakeFluid];
    }

    // Antwort Servicestatus: [Anzahl] dann je Umfang 6 Byte: Id, Prozent, km/10 (S16BE, 0x7FFF = keiner), Monate (S8, 0x7F = keiner).
    public static byte[] EncodeServiceStatus(IReadOnlyList<ServiceItemStatus> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var data = new byte[1 + (items.Count * 5)];
        data[0] = (byte)items.Count;
        for (var i = 0; i < items.Count; i++)
        {
            var o = 1 + (i * 5);
            var it = items[i];
            data[o] = (byte)it.Item;
            data[o + 1] = (byte)Math.Clamp(it.RemainingPercent, 0, 100);
            BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(o + 2), it.RemainingKm is { } km ? (short)Math.Clamp(km / 10, -32000, 32000) : short.MaxValue);
            data[o + 4] = it.RemainingMonths is { } m ? (byte)(sbyte)Math.Clamp(m, -120, 120) : (byte)0x7F;
        }

        return data;
    }

    public static IReadOnlyList<ServiceItemStatus> DecodeServiceStatus(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty || data.Length < 1 + (data[0] * 5))
        {
            throw new FormatException("Servicestatus: Antwort zu kurz.");
        }

        var items = new List<ServiceItemStatus>();
        for (var i = 0; i < data[0]; i++)
        {
            var o = 1 + (i * 5);
            var km = BinaryPrimitives.ReadInt16BigEndian(data[(o + 2)..]);
            var months = (sbyte)data[o + 4];
            items.Add(new ServiceItemStatus(
                (ServiceItem)data[o],
                data[o + 1],
                km == short.MaxValue ? null : km * 10,
                months == 0x7F ? null : months));
        }

        return items;
    }

    // Antwort Batterie: Ah, Typ, km bei Registrierung (U32BE), Tage (U16BE), SoC %, SoH %.
    public static byte[] EncodeBattery(BatteryRegistration battery)
    {
        ArgumentNullException.ThrowIfNull(battery);
        var data = new byte[BatteryPayloadLength];
        data[0] = (byte)battery.CapacityAh;
        data[1] = (byte)battery.Type;
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(2), (uint)Math.Max(0, battery.RegisteredAtKm));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), (ushort)Math.Clamp(battery.DaysSinceRegistration, 0, ushort.MaxValue));
        data[8] = (byte)Math.Clamp(battery.StateOfChargePercent, 0, 100);
        data[9] = (byte)Math.Clamp(battery.StateOfHealthPercent, 0, 100);
        return data;
    }

    public static BatteryRegistration DecodeBattery(ReadOnlySpan<byte> data)
    {
        if (data.Length < BatteryPayloadLength)
        {
            throw new FormatException("Batteriedaten: Antwort zu kurz.");
        }

        return new BatteryRegistration(
            data[0],
            (BatteryType)data[1],
            (int)BinaryPrimitives.ReadUInt32BigEndian(data[2..]),
            BinaryPrimitives.ReadUInt16BigEndian(data[6..]),
            data[8],
            data[9]);
    }
}
