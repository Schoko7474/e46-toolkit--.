using System.Buffers.Binary;
using System.Text;
using TrackCore.Core.Profiles;
using TrackCore.Core.Service;
using TrackCore.Core.Vehicles;
using TrackCore.Protocols.Ds2;
using TrackCore.Protocols.Kwp;

namespace TrackCore.Simulator;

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
    private readonly BodyModel? _body;

    /// <summary>Lernwerte je Kennung aus <see cref="WorkshopCatalog.AdaptationsFor"/>: im Betrieb leicht vom Neuzustand weggelaufen.</summary>
    private readonly Dictionary<string, double> _learned = new(StringComparer.Ordinal)
    {
        [WorkshopCatalog.AdaptMaf] = 4.2,
        [WorkshopCatalog.AdaptBoost] = -3.6,
        [WorkshopCatalog.AdaptRail] = 2.8,
        [WorkshopCatalog.AdaptThrottle] = 5.1,
        [WorkshopCatalog.AdaptGearbox] = 8.4,
        [WorkshopCatalog.AdaptSteering] = 2.3,
    };

    public ServiceModel(EngineModel engine, TimeProvider? time = null, BodyModel? body = null)
    {
        _body = body;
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

        if (WorkshopCatalog.AdaptationsFor(Vehicle).FirstOrDefault(a => a.EcuId == ecu.Id) is { } adaptation)
        {
            if (request.SequenceEqual(WorkshopCatalog.ReadLearnedRequest(adaptation)))
            {
                return [Ds2Status.Ok, .. EncodeLearned(adaptation)];
            }

            if (request.SequenceEqual(WorkshopCatalog.ResetLearnedRequest(adaptation)))
            {
                ResetLearned(adaptation);
                return [Ds2Status.Ok];
            }
        }

        if (ecu.Id != "KOMBI")
        {
            return null;
        }

        if (request.Length == 3 && request[0] == ServiceTelegrams.ResetServiceCommand && request[1] == 0x30)
        {
            if (request[2] != 0)
            {
                _body?.StartNeedleTest();
            }

            return [Ds2Status.Ok];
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

        if (HandleActuators(request) is { } actuatorReply)
        {
            return actuatorReply;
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

    /// <summary>
    /// Lernwert eines Steuergeräts. Solange ein passender Defekt besteht, läuft die Regelung sofort wieder weg:
    /// Zurücksetzen hilft erst nach der Reparatur.
    /// </summary>
    public double LearnedValue(string adaptationId)
    {
        double stored;
        lock (_gate)
        {
            stored = _learned.GetValueOrDefault(adaptationId);
        }

        (SimFault Fault, double Drift)[] drifts = adaptationId switch
        {
            WorkshopCatalog.AdaptMaf => [(SimFault.MafDrift, 18.5), (SimFault.CrankcaseVentLeak, 14.2)],
            WorkshopCatalog.AdaptBoost => [(SimFault.VntVacuumLeak, 22.4), (SimFault.ChargePipeLeak, 19.7), (SimFault.VntSticking, -18.9)],
            WorkshopCatalog.AdaptRail => [(SimFault.FuelFilterClogged, 15.3), (SimFault.RailRegulator, -12.6)],
            WorkshopCatalog.AdaptThrottle => [(SimFault.EgrStuckOpen, 16.8)],
            _ => [],
        };
        return stored + drifts.Where(d => _engine.IsFaultActive(d.Fault)).Sum(d => d.Drift);
    }

    /// <summary>Was am virtuellen Fahrzeug bei einer Stellgliedprüfung zu sehen und zu hören ist, samt Befund.</summary>
    public (bool Ok, string Text) ObserveActuator(string testId)
    {
        bool Has(SimFault fault) => _engine.IsFaultActive(fault);
        var petrol = Vehicle.Engine.IsPetrol;
        var running = _engine.IsRunning;
        return testId switch
        {
            WorkshopCatalog.Fan => (true, "Der Lüfter läuft an, die Bordspannung geht leicht zurück."),
            WorkshopCatalog.FuelPump when Has(SimFault.FuelFilterClogged) && !petrol => (false, "Die Pumpe läuft, klingt aber gequält: Der Vordruck steigt nur langsam (Filter zugesetzt)."),
            WorkshopCatalog.FuelPump => (true, "Die Pumpe summt gleichmäßig, der Vordruck steht nach drei Sekunden."),
            WorkshopCatalog.Boost when Has(SimFault.VntVacuumLeak) => (false, petrol
                ? "Das Wastegate-Gestänge bewegt sich nicht: Der Steller bekommt keinen Druck."
                : "Das VTG-Gestänge bewegt sich nicht: An der Dose kommt kein Unterdruck an. Es zischt am Schlauch."),
            WorkshopCatalog.Boost when Has(SimFault.VntSticking) => (false, petrol
                ? "Das Wastegate-Gestänge zuckt nur und bleibt geschlossen."
                : "Das VTG-Gestänge ruckt und bleibt im letzten Drittel hängen: Die Leitschaufeln sind verkokt."),
            WorkshopCatalog.Boost => (true, petrol
                ? "Das Wastegate-Gestänge fährt im Takt über den ganzen Weg."
                : "Das VTG-Gestänge fährt zügig über den ganzen Weg." + (running ? " Der Ladedruck steigt dabei leicht." : string.Empty)),
            WorkshopCatalog.Egr when Has(SimFault.EgrStuckOpen) => (false, "Kein Klacken, die Luftmasse ändert sich nicht: Das AGR-Ventil klemmt offen."),
            WorkshopCatalog.Egr => (true, "Das AGR-Ventil klackt im Takt." + (running ? " Die Luftmasse fällt beim Öffnen und kommt zurück." : string.Empty)),
            WorkshopCatalog.Cluster => (true, "Tacho- und Drehzahlnadel laufen gleichmäßig bis zum Anschlag und zurück auf null."),
            _ => (true, "Drehzahlabfall messen und mit den anderen Zylindern vergleichen."),
        };
    }

    private void ResetLearned(AdaptationReset adaptation)
    {
        lock (_gate)
        {
            _learned[adaptation.Id] = 0;
        }
    }

    private byte[] EncodeLearned(AdaptationReset adaptation)
    {
        var data = new byte[2];
        BinaryPrimitives.WriteInt16BigEndian(data, (short)Math.Round(LearnedValue(adaptation.Id) * 10));
        return data;
    }

    /// <summary>Stellglieder (30 LID …), Zylinderabschaltung und Lernwerte des Motorsteuergeräts.</summary>
    private byte[]? HandleActuators(ReadOnlySpan<byte> request)
    {
        if (request.Length < 2)
        {
            return null;
        }

        var positive = (byte)(request[0] + KwpCodes.PositiveResponseOffset);
        byte[] refused = [KwpCodes.NegativeResponse, request[0], KwpCodes.NrcConditionsNotCorrect];
        if (request[0] == KwpCodes.InputOutputControlByLocalIdentifier)
        {
            var lid = request[1];
            if (lid == 0)
            {
                return VagSequence(positive);
            }

            if (!WorkshopCatalog.IsActuatorControl(request) || WorkshopCatalog.TestsFor(Vehicle).All(t => t.Lid != lid))
            {
                return [KwpCodes.NegativeResponse, request[0], KwpCodes.NrcRequestOutOfRange];
            }

            switch (request[2])
            {
                case 0x00:
                    _engine.ReleaseActuator(lid);
                    return [positive, lid, 0x00];
                case 0x01:
                {
                    var value = _engine.ActuatorValue(lid);
                    return request[1] == 0xC3 ? [positive, lid, 0x01, (byte)value] : [positive, lid, 0x01, (byte)(value >> 8), (byte)value];
                }

                default:
                {
                    var value = request.Length == 4 ? request[3] : (request[3] << 8) | request[4];
                    return _engine.TryControlActuator(lid, value) ? [positive, .. request[1..]] : refused;
                }
            }
        }

        foreach (var adaptation in WorkshopCatalog.AdaptationsFor(Vehicle).Where(a => a.EcuId == "DDE"))
        {
            if (request.SequenceEqual(WorkshopCatalog.ReadLearnedRequest(adaptation)))
            {
                return Positive(request, 1, EncodeLearned(adaptation));
            }

            if (request.SequenceEqual(WorkshopCatalog.ResetLearnedRequest(adaptation)))
            {
                ResetLearned(adaptation);
                return [positive, request[1]];
            }
        }

        return request is [KwpCodes.StartRoutineByLocalIdentifier, 0xD0, _]
            ? _engine.TryCutCylinder(request[2]) ? [positive, request[1], request[2]] : refused
            : null;
    }

    private int _vagStep;

    /// <summary>Diagnosesitzung beendet: Die Stellglieddiagnose beginnt beim nächsten Mal von vorn.</summary>
    public void EndVagSequence()
    {
        lock (_gate)
        {
            _vagStep = 0;
        }
    }

    /// <summary>VAG-Stellglieddiagnose: Jede Anfrage schaltet zum nächsten Bauteil, danach beginnt die Reihe von vorn.</summary>
    private byte[] VagSequence(byte positive)
    {
        if (!Vehicle.IsVag || _engine.IsRunning)
        {
            return [KwpCodes.NegativeResponse, KwpCodes.InputOutputControlByLocalIdentifier, KwpCodes.NrcConditionsNotCorrect];
        }

        int[] parts = Vehicle.Engine.IsPetrol ? [1249, 1250, 1251, 1252, 1262, 1247] : [1265, 1262, 1259];
        lock (_gate)
        {
            if (_vagStep == parts.Length)
            {
                _vagStep = 0;
                return [positive, 0x00];
            }

            var part = parts[_vagStep++];
            return [positive, 0x00, (byte)(part >> 8), (byte)part];
        }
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
