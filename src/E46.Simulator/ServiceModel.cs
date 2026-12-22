using System.Text;
using E46.Core.Profiles;
using E46.Core.Service;
using E46.Core.Vehicles;
using E46.Protocols.Ds2;
using E46.Protocols.Kwp;

namespace E46.Simulator;

/// <summary>Testfälle für den Gebrauchtwagen-Check (nur Simulator).</summary>
public enum ManipulationScenario
{
    /// <summary>Alle Steuergeräte passen zusammen.</summary>
    Original,

    /// <summary>Kilometerstand im Kombi zurückgedreht – die anderen Steuergeräte kennen noch den echten Stand.</summary>
    ClusterRolledBack,

    /// <summary>Kombi und Licht-Modul (LSZ/FRM) zurückgedreht – Motorsteuergerät und CAS verraten es.</summary>
    ClusterAndLightModuleRolledBack,

    /// <summary>Gebrauchtes Motorsteuergerät aus einem anderen Fahrzeug eingebaut.</summary>
    EngineEcuSwapped,

    /// <summary>Kombi aus einem anderen Fahrzeug eingebaut (fremde FIN, anderer Kilometerstand).</summary>
    ClusterSwapped,
}

/// <summary>
/// Werkstattdaten des virtuellen Fahrzeugs: gespeicherte Kilometerstände und Fahrgestellnummern je
/// Steuergerät, Wartungsanzeige (CBS/SIA), Batterie-Registrierung (IBS). Beantwortet die Telegramme aus
/// <see cref="ServiceTelegrams"/> und die Kilometer-/FIN-Abfragen aus dem Fahrzeugprofil.
/// </summary>
public sealed class ServiceModel
{
    private readonly Lock _gate = new();
    private readonly EngineModel _engine;
    private readonly TimeProvider _time;
    private readonly long _created;
    private readonly Dictionary<string, double> _odometerOffset = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _vinOverride = new(StringComparer.Ordinal);
    private readonly Dictionary<ServiceItem, ServiceState> _service = [];
    private BatteryRegistration _battery;
    private double _batteryRegisteredKm;
    private long _batteryRegisteredAt;
    private ManipulationScenario _scenario;

    public ServiceModel(EngineModel engine, TimeProvider? time = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _time = time ?? TimeProvider.System;
        _created = _time.GetTimestamp();
        Vehicle = engine.Vehicle;
        var km = engine.OdometerKm;

        // Batterie: ab Werk registriert, seit gut zwei Jahren im Fahrzeug.
        _batteryRegisteredKm = km - 41_380;
        _battery = new BatteryRegistration(Vehicle.Battery.CapacityAh, Vehicle.Battery.Type, (int)_batteryRegisteredKm, 812, 78, 71);

        // Wartungsanzeige: Ölservice bald fällig, Bremsflüssigkeit fällig, Rest im grünen Bereich.
        foreach (var item in ServiceTelegrams.ItemsFor(Vehicle))
        {
            _service[item] = item switch
            {
                ServiceItem.EngineOil => new ServiceState(Vehicle.HasCbs ? 30_000 : 15_000, 24, km - (Vehicle.HasCbs ? 27_400 : 13_900), 15),
                ServiceItem.BrakeFluid => new ServiceState(null, 24, km, 25),
                ServiceItem.VehicleCheck => new ServiceState(Vehicle.HasCbs ? 60_000 : 30_000, 24, km - 21_000, 9),
                ServiceItem.BrakePadsFront => new ServiceState(45_000, null, km - 31_500, 0),
                ServiceItem.BrakePadsRear => new ServiceState(70_000, null, km - 22_000, 0),
                _ => new ServiceState(30_000, 24, km, 0),
            };
        }
    }

    public VehicleSpec Vehicle { get; }

    public ManipulationScenario Scenario
    {
        get
        {
            lock (_gate)
            {
                return _scenario;
            }
        }
    }

    /// <summary>Testfall einspielen (setzt Kilometerstände und FIN der Steuergeräte entsprechend).</summary>
    public void ApplyScenario(ManipulationScenario scenario)
    {
        lock (_gate)
        {
            _scenario = scenario;
            _odometerOffset.Clear();
            _vinOverride.Clear();
            var foreignVin = Vehicle.SimulatorVin[..10] + ForeignSerial();
            switch (scenario)
            {
                case ManipulationScenario.ClusterRolledBack:
                    _odometerOffset["KOMBI"] = -92_000;
                    break;

                case ManipulationScenario.ClusterAndLightModuleRolledBack:
                    _odometerOffset["KOMBI"] = -92_000;
                    _odometerOffset["LSZ"] = -92_000;
                    break;

                case ManipulationScenario.EngineEcuSwapped:
                    _odometerOffset["DDE"] = 38_250;
                    _vinOverride["DDE"] = foreignVin;
                    break;

                case ManipulationScenario.ClusterSwapped:
                    _odometerOffset["KOMBI"] = 61_000 - _engine.OdometerKm;
                    _vinOverride["KOMBI"] = foreignVin;
                    break;
            }
        }
    }

    /// <summary>Kilometerstand, den ein Steuergerät gespeichert hat (Speicherraster wie im Fahrzeug: nicht jedes Gerät sofort).</summary>
    public double StoredOdometer(string ecuId)
    {
        double offset;
        lock (_gate)
        {
            offset = _odometerOffset.GetValueOrDefault(ecuId);
        }

        var km = Math.Max(0, _engine.OdometerKm + offset);
        return ecuId switch
        {
            "KOMBI" => Math.Floor(km),
            "DDE" or "EGS" => Math.Floor(km / 16) * 16, // Motor/Getriebe speichern im 16-km-Raster
            _ => Math.Floor(km / 8) * 8,
        };
    }

    /// <summary>Gespeicherte Fahrgestellnummer (17 Zeichen; Kurz-FIN = letzte 7).</summary>
    public string StoredVin(string ecuId)
    {
        lock (_gate)
        {
            return _vinOverride.TryGetValue(ecuId, out var vin) ? vin : Vehicle.SimulatorVin;
        }
    }

    public BatteryRegistration Battery
    {
        get
        {
            lock (_gate)
            {
                return CurrentBattery();
            }
        }
    }

    /// <summary>Batteriewechsel registrieren: setzt Kapazität, Typ und Alterungswerte des IBS zurück.</summary>
    public BatteryRegistration RegisterBattery(int capacityAh, BatteryType type)
    {
        if (!Vehicle.Battery.HasIbs)
        {
            throw new InvalidOperationException($"{Vehicle.ShortName} hat keinen IBS – ein Batteriewechsel muss nicht registriert werden.");
        }

        if (!Vehicle.Battery.AllowedCapacities.Contains(capacityAh))
        {
            throw new ArgumentOutOfRangeException(nameof(capacityAh), $"{capacityAh} Ah kennt das Energiemanagement nicht.");
        }

        lock (_gate)
        {
            _batteryRegisteredKm = _engine.OdometerKm;
            _batteryRegisteredAt = _time.GetTimestamp();
            _battery = new BatteryRegistration(capacityAh, type, (int)_batteryRegisteredKm, 0, 92, 100);
            return CurrentBattery();
        }
    }

    public IReadOnlyList<ServiceItemStatus> ServiceStatus()
    {
        var km = _engine.OdometerKm;
        lock (_gate)
        {
            return [.. _service.Select(pair => pair.Value.Status(pair.Key, km, ElapsedMonths()))];
        }
    }

    /// <summary>Serviceumfang zurücksetzen (Intervall beginnt neu).</summary>
    public ServiceItemStatus ResetService(ServiceItem item)
    {
        lock (_gate)
        {
            if (!_service.TryGetValue(item, out var state))
            {
                throw new KeyNotFoundException($"{ServiceTelegrams.NameOf(item)} gibt es in der Wartungsanzeige des {Vehicle.ShortName} nicht.");
            }

            _service[item] = state with { DoneAtKm = _engine.OdometerKm, AgeMonths = -ElapsedMonths() };
            return _service[item].Status(item, _engine.OdometerKm, ElapsedMonths());
        }
    }

    /// <summary>Beantwortet Kilometer-, FIN- und Service-Telegramme. null = gehört nicht hierher.</summary>
    internal byte[]? HandleDs2(EcuDefinition ecu, ReadOnlySpan<byte> request)
    {
        if (ecu.Odometer is { } odo && request.SequenceEqual(odo.Request))
        {
            return [Ds2Status.Ok, .. EncodeOdometer(ecu, odo)];
        }

        if (ecu.Vin is { } vin && request.SequenceEqual(vin.Request))
        {
            return [Ds2Status.Ok, .. EncodeVin(ecu, vin)];
        }

        if (ecu.Id != "KOMBI")
        {
            return null;
        }

        if (request.SequenceEqual(ServiceTelegrams.ReadServiceRequest()))
        {
            return [Ds2Status.Ok, .. ServiceTelegrams.EncodeServiceStatus(ServiceStatus())];
        }

        if (request.Length == 3 && request[0] == ServiceTelegrams.ResetServiceCommand && request[1] == 0x20)
        {
            var item = (ServiceItem)request[2];
            lock (_gate)
            {
                if (!_service.ContainsKey(item))
                {
                    return [Ds2Status.ParameterError];
                }
            }

            ResetService(item);
            return [Ds2Status.Ok];
        }

        return null;
    }

    internal byte[]? HandleKwp(EcuDefinition ecu, ReadOnlySpan<byte> request)
    {
        if (ecu.Odometer is { } odo && request.SequenceEqual(odo.Request))
        {
            return Positive(request, odo.EchoLength, EncodeOdometer(ecu, odo));
        }

        if (ecu.Vin is { } vin && request.SequenceEqual(vin.Request))
        {
            return Positive(request, vin.EchoLength, EncodeVin(ecu, vin));
        }

        if (ecu.Id != "DDE")
        {
            return null;
        }

        if (request.SequenceEqual(ServiceTelegrams.ReadBatteryRequest()))
        {
            return Positive(request, 1, ServiceTelegrams.EncodeBattery(Battery));
        }

        if (request.Length == 4 && request[0] == KwpCodes.WriteDataByLocalIdentifier && request[1] == 0xB0)
        {
            if (!Vehicle.Battery.HasIbs)
            {
                return [KwpCodes.NegativeResponse, request[0], KwpCodes.NrcServiceNotSupported];
            }

            if (!Vehicle.Battery.AllowedCapacities.Contains(request[2]) || request[3] > (byte)BatteryType.Agm)
            {
                return [KwpCodes.NegativeResponse, request[0], KwpCodes.NrcRequestOutOfRange];
            }

            RegisterBattery(request[2], (BatteryType)request[3]);
            return [(byte)(request[0] + KwpCodes.PositiveResponseOffset), 0xB0];
        }

        if (request.SequenceEqual(ServiceTelegrams.DpfRegenerationRequest()))
        {
            if (!Vehicle.Engine.HasDpf)
            {
                return [KwpCodes.NegativeResponse, request[0], KwpCodes.NrcRequestOutOfRange];
            }

            var result = _engine.RequestDpfRegeneration();
            return result.Accepted
                ? [(byte)(request[0] + KwpCodes.PositiveResponseOffset), 0xC0]
                : [KwpCodes.NegativeResponse, request[0], KwpCodes.NrcConditionsNotCorrect];
        }

        return null;
    }

    private byte[] EncodeOdometer(EcuDefinition ecu, EcuRecordDefinition odo)
    {
        var data = new byte[odo.ResponseLength];
        var raw = (long)Math.Round(StoredOdometer(ecu.Id) / odo.Factor);
        ValueCodec.WriteRaw(data, odo.Offset, odo.Type, Math.Clamp(raw, ValueCodec.RangeOf(odo.Type).Min, ValueCodec.RangeOf(odo.Type).Max));
        return data;
    }

    private byte[] EncodeVin(EcuDefinition ecu, EcuRecordDefinition vin)
    {
        var data = new byte[vin.ResponseLength];
        var text = StoredVin(ecu.Id);
        text = vin.Length == 7 ? text[^7..] : text;
        Encoding.ASCII.GetBytes(text).CopyTo(data, vin.Offset);
        return data;
    }

    private static byte[] Positive(ReadOnlySpan<byte> request, int echoLength, byte[] payload)
    {
        var echo = request.Slice(1, Math.Min(echoLength, request.Length - 1));
        return [(byte)(request[0] + KwpCodes.PositiveResponseOffset), .. echo, .. payload];
    }

    private BatteryRegistration CurrentBattery()
    {
        var days = _batteryRegisteredAt == 0
            ? _battery.DaysSinceRegistration
            : (int)_time.GetElapsedTime(_batteryRegisteredAt).TotalDays;
        return _battery with { DaysSinceRegistration = days };
    }

    private int ElapsedMonths() => (int)(_time.GetElapsedTime(_created).TotalDays / 30.4);

    private string ForeignSerial() => Vehicle.Family switch
    {
        VehicleFamily.E46 => "PK51734",
        VehicleFamily.E9x => "NM02817",
        VehicleFamily.Pq34 or VehicleFamily.Pq35 => "W419027",
        _ => "DX48211",
    };

    private sealed record ServiceState(int? IntervalKm, int? IntervalMonths, double DoneAtKm, int AgeMonths)
    {
        public ServiceItemStatus Status(ServiceItem item, double odometer, int elapsedMonths)
        {
            int? kmLeft = IntervalKm is { } km ? (int)Math.Round(km - (odometer - DoneAtKm)) : null;
            int? monthsLeft = IntervalMonths is { } months ? months - (AgeMonths + elapsedMonths) : null;
            var kmShare = IntervalKm is { } ik && kmLeft is { } kl ? kl / (double)ik : 1;
            var timeShare = IntervalMonths is { } im && monthsLeft is { } ml ? ml / (double)im : 1;
            var percent = (int)Math.Round(Math.Clamp(Math.Min(kmShare, timeShare), 0, 1) * 100);
            return new ServiceItemStatus(item, percent, kmLeft, monthsLeft);
        }
    }
}
