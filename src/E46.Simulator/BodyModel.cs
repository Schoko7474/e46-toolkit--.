using E46.Core.Coding;
using E46.Core.Faults;

namespace E46.Simulator;

public enum LightSwitchPosition
{
    /// <summary>Stellung 0.</summary>
    Off,

    /// <summary>Standlicht.</summary>
    Parking,

    /// <summary>Abblendlicht.</summary>
    LowBeam,
}

public enum IndicatorSide
{
    Left,
    Right,
    Both,
}

/// <summary>Ein Ereignis im virtuellen Fahrzeug (für das Protokoll in der UI).</summary>
public sealed record BodyEvent(DateTimeOffset Time, string Source, string Text);

/// <summary>Zustand des virtuellen Fahrzeugs zu einem Zeitpunkt (für die Fahrzeugvorschau).</summary>
public sealed record BodySnapshot
{
    public bool Ignition { get; init; }

    public bool EngineRunning { get; init; }

    public bool Locked { get; init; }

    public double SpeedKmh { get; init; }

    public double Rpm { get; init; }

    public double CoolantC { get; init; }

    public double FuelLiters { get; init; }

    public double OutsideC { get; init; }

    public LightSwitchPosition LightSwitch { get; init; }

    public bool ParkingLights { get; init; }

    public bool LowBeamLeft { get; init; }

    public bool LowBeamRight { get; init; }

    /// <summary>Abblendlicht leuchtet als US-Tagfahrlicht (nicht über den Lichtschalter).</summary>
    public bool DaytimeLights { get; init; }

    public bool IndicatorLeft { get; init; }

    public bool IndicatorRight { get; init; }

    /// <summary>Kontrollleuchte Lampendefekt im Kombi.</summary>
    public bool LampWarning { get; init; }

    /// <summary>Motorkontrollleuchte (DDE hat einen Fehler mit Warnlampe).</summary>
    public bool EngineWarning { get; init; }

    public bool GlowLamp { get; init; }

    public bool ChargeWarning { get; init; }

    /// <summary>Text im Kombi-Display (z. B. digitale Geschwindigkeit), null = Kilometerstand.</summary>
    public string? ClusterText { get; init; }

    public double OdometerKm { get; init; }
}

/// <summary>
/// Karosserie des virtuellen E46: Klemme 15, Zentralverriegelung (GM5), Licht und Blinker (LSZ),
/// Kombi. Reagiert live auf die Codierdaten im simulierten Codierbereich, damit Codierungen erst
/// am virtuellen Auto ausprobiert werden können.
/// </summary>
public sealed class BodyModel
{
    public const double AutoLockSpeedKmh = 15;
    private const double FlashPeriodSeconds = 0.66;
    private const ushort LowBeamLeftCode = 0x21;

    private readonly Lock _gate = new();
    private readonly EngineModel _engine;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, byte[]> _coding = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DtcMemory> _dtc = new(StringComparer.Ordinal);
    private readonly List<BodyEvent> _events = [];
    private readonly List<(long Start, int Flashes, IndicatorSide Side)> _flashes = [];
    private readonly long _created;
    private bool _ignition = true;
    private bool _locked;
    private bool _autoLocked;
    private long _ignitionOnAt;
    private LightSwitchPosition _lightSwitch = LightSwitchPosition.Off;

    public BodyModel(EngineModel engine, TimeProvider? time = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _time = time ?? TimeProvider.System;
        _created = _time.GetTimestamp();
        _ignitionOnAt = _created;
        foreach (var ecu in new[] { "GM5", "LSZ", "KOMBI" })
        {
            _coding[ecu] = CodingCatalog.FactoryImage(ecu).Data;
            _dtc[ecu] = new DtcMemory();
        }
    }

    /// <summary>Wird bei jedem neuen Ereignis ausgelöst (beliebiger Thread).</summary>
    public event Action<BodyEvent>? EventRaised;

    public IReadOnlyList<BodyEvent> Events
    {
        get
        {
            lock (_gate)
            {
                return [.. _events];
            }
        }
    }

    public DtcMemory FaultMemory(string ecuId) =>
        _dtc.TryGetValue(ecuId, out var memory) ? memory : throw new KeyNotFoundException($"Kein Fehlerspeicher für {ecuId}.");

    public bool HasFaultMemory(string ecuId) => _dtc.ContainsKey(ecuId);

    public bool HasCoding(string ecuId) => _coding.ContainsKey(ecuId);

    public bool IsCoded(string parameterId)
    {
        var p = CodingCatalog.Get(parameterId);
        lock (_gate)
        {
            return (_coding[p.EcuId][p.Offset] & p.Mask) != 0;
        }
    }

    public byte[] ReadCoding(string ecuId, int offset, int length)
    {
        lock (_gate)
        {
            var data = _coding[ecuId];
            if (offset < 0 || length <= 0 || offset + length > data.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(length), "Bereich außerhalb des Codierbereichs.");
            }

            return data.AsSpan(offset, length).ToArray();
        }
    }

    public void WriteCoding(string ecuId, int offset, ReadOnlySpan<byte> values)
    {
        List<string> changes;
        lock (_gate)
        {
            var data = _coding[ecuId];
            if (offset < 0 || values.IsEmpty || offset + values.Length > data.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(values), "Bereich außerhalb des Codierbereichs.");
            }

            var before = (byte[])data.Clone();
            values.CopyTo(data.AsSpan(offset));
            changes = [.. CodingCatalog.ForEcu(ecuId)
                .Where(p => ((before[p.Offset] ^ data[p.Offset]) & p.Mask) != 0)
                .Select(p => $"{p.Name}: {((data[p.Offset] & p.Mask) != 0 ? "aktiv" : "aus")}")];
        }

        Raise(ecuId, changes.Count == 0 ? "Codierdaten geschrieben (keine Änderung)." : "Codiert – " + string.Join(", ", changes));
    }

    // ---- Szenarien --------------------------------------------------------------------------

    public void IgnitionOn()
    {
        lock (_gate)
        {
            if (_ignition)
            {
                return;
            }

            _ignition = true;
            _ignitionOnAt = _time.GetTimestamp();
        }

        Raise("KL15", "Zündung ein (Klemme 15).");
    }

    public bool IgnitionOff()
    {
        if (CurrentSpeed() > 3)
        {
            Raise("KL15", "Zündung aus abgelehnt: Fahrzeug rollt noch.");
            return false;
        }

        bool unlock;
        lock (_gate)
        {
            if (!_ignition)
            {
                return true;
            }

            _ignition = false;
            _engine.Scenario = EngineScenario.IgnitionOn;
            unlock = _locked && _autoLocked && IsCodedLocked(CodingCatalog.Ids.AutoUnlockKey);
            if (unlock)
            {
                _locked = false;
            }

            _autoLocked = false;
        }

        Raise("KL15", "Zündung aus, Motor aus.");
        if (unlock)
        {
            Raise("GM5", "Automatisch entriegelt (Zündung aus nach Verriegeln beim Anfahren).");
        }

        return true;
    }

    public void StartEngine()
    {
        IgnitionOn();
        if (_engine.IsRunning)
        {
            return;
        }

        _engine.TargetSpeedKmh = 0;
        _engine.Scenario = EngineScenario.Idle;
        Raise("DDE", "Motor gestartet (Leerlauf).");
    }

    public void StopEngine()
    {
        if (CurrentSpeed() > 3)
        {
            Raise("DDE", "Motor aus abgelehnt: Fahrzeug fährt.");
            return;
        }

        _engine.Scenario = EngineScenario.IgnitionOn;
        Raise("DDE", "Motor abgestellt (Zündung bleibt an).");
    }

    /// <summary>Losfahren mit Zielgeschwindigkeit (automatisch schalten).</summary>
    public void DriveOff(double targetKmh = 30)
    {
        StartEngine();
        _engine.TargetSpeedKmh = targetKmh;
        _engine.Scenario = EngineScenario.Drive;
        Raise("Fahrer", $"Losfahren auf {targetKmh:0} km/h.");
    }

    /// <summary>Anhalten (bremsen bis zum Stillstand, Motor läuft weiter).</summary>
    public void Halt()
    {
        if (_engine.Scenario != EngineScenario.Drive)
        {
            return;
        }

        _engine.TargetSpeedKmh = 0;
        Raise("Fahrer", "Anhalten.");
    }

    /// <summary>Abschließen mit der Fernbedienung (schaltet vorher die Zündung aus).</summary>
    public bool Lock()
    {
        if (CurrentSpeed() > 3)
        {
            Raise("GM5", "Abschließen per Fernbedienung nur im Stand.");
            return false;
        }

        if (!IgnitionOff())
        {
            return false;
        }

        bool flash;
        lock (_gate)
        {
            _locked = true;
            _autoLocked = false;
            flash = IsCodedLocked(CodingCatalog.Ids.FlashOnLock);
            if (flash)
            {
                StartFlash(1, IndicatorSide.Both);
            }
        }

        Raise("GM5", flash ? "Verriegelt – Blinkerquittierung 1×." : "Verriegelt (keine Blinkerquittierung codiert).");
        return true;
    }

    public void Unlock()
    {
        bool flash;
        lock (_gate)
        {
            _locked = false;
            _autoLocked = false;
            flash = IsCodedLocked(CodingCatalog.Ids.FlashOnUnlock);
            if (flash)
            {
                StartFlash(2, IndicatorSide.Both);
            }
        }

        Raise("GM5", flash ? "Entriegelt – Blinkerquittierung 2×." : "Entriegelt (keine Blinkerquittierung codiert).");
    }

    /// <summary>Blinkerhebel kurz antippen.</summary>
    public void TapIndicator(IndicatorSide side)
    {
        bool comfort;
        lock (_gate)
        {
            if (!_ignition)
            {
                return;
            }

            comfort = IsCodedLocked(CodingCatalog.Ids.ComfortIndicator);
            StartFlash(comfort ? 3 : 1, side);
        }

        Raise("LSZ", comfort ? $"Komfortblinker {Describe(side)}: 3×." : $"Blinker {Describe(side)} angetippt: 1×.");
    }

    public void SetLightSwitch(LightSwitchPosition position)
    {
        lock (_gate)
        {
            _lightSwitch = position;
        }

        Raise("LSZ", position switch
        {
            LightSwitchPosition.LowBeam => "Lichtschalter: Abblendlicht.",
            LightSwitchPosition.Parking => "Lichtschalter: Standlicht.",
            _ => "Lichtschalter: 0.",
        });
    }

    public BodySnapshot Snapshot()
    {
        var engine = _engine.Snapshot();
        var running = _engine.IsRunning;
        var speed = engine[EngineModel.Speed];
        var lowBeamFault = _engine.IsFaultActive(SimFault.LowBeamLeft);
        var odometer = _engine.OdometerKm;
        var autoLockedNow = false;
        BodySnapshot snapshot;
        lock (_gate)
        {
            var now = _time.GetTimestamp();

            // GM5: Verriegeln beim Anfahren – einmal je Fahrt.
            if (_ignition && !_locked && !_autoLocked && speed > AutoLockSpeedKmh && IsCodedLocked(CodingCatalog.Ids.AutoLock))
            {
                _locked = true;
                _autoLocked = true;
                autoLockedNow = true;
            }

            var lowBeamRequested = _ignition && _lightSwitch == LightSwitchPosition.LowBeam;
            var drl = !lowBeamRequested && running && _ignition && _lightSwitch == LightSwitchPosition.Off &&
                      IsCodedLocked(CodingCatalog.Ids.UsDaytimeLights);
            var lampOn = lowBeamRequested || drl;

            // LSZ: Lampenüberwachung (bei eingeschaltetem Licht oder mit Kaltüberwachung).
            var lsz = _dtc["LSZ"];
            var monitored = lampOn || (_ignition && IsCodedLocked(CodingCatalog.Ids.ColdMonitoring));
            if (lowBeamFault && monitored)
            {
                lsz.Report(LowBeamLeftCode, true, () => Environment(engine, odometer));
            }
            else if (!lowBeamFault)
            {
                lsz.MarkNotPresent(LowBeamLeftCode);
            }

            var lampWarning = _ignition && lsz.Entries.Any(e => e.Code == LowBeamLeftCode && e.Present);
            var ddeLamp = _engine.Dtc.Entries.Any(e => e.Present && e.WarningLamp);
            var sinceIgnition = _time.GetElapsedTime(_ignitionOnAt, now).TotalSeconds;
            _flashes.RemoveAll(f => _time.GetElapsedTime(f.Start, now).TotalSeconds > f.Flashes * FlashPeriodSeconds);
            var left = _flashes.Any(f => f.Side != IndicatorSide.Right && Lit(f.Start, now));
            var right = _flashes.Any(f => f.Side != IndicatorSide.Left && Lit(f.Start, now));

            snapshot = new BodySnapshot
            {
                Ignition = _ignition,
                EngineRunning = running && _ignition,
                Locked = _locked,
                SpeedKmh = speed,
                Rpm = engine[EngineModel.Rpm],
                CoolantC = engine[EngineModel.Coolant],
                FuelLiters = engine[EngineModel.FuelLevel],
                OutsideC = engine[EngineModel.OutsideTemperature],
                LightSwitch = _lightSwitch,
                ParkingLights = _lightSwitch != LightSwitchPosition.Off,
                LowBeamLeft = lampOn && !lowBeamFault,
                LowBeamRight = lampOn,
                DaytimeLights = drl,
                IndicatorLeft = left,
                IndicatorRight = right,
                LampWarning = lampWarning,
                EngineWarning = _ignition && ddeLamp,
                GlowLamp = _ignition && !running && sinceIgnition < 3 && engine[EngineModel.Coolant] < 60,
                ChargeWarning = _ignition && (!running || engine[EngineModel.BatteryVoltage] < 12.6),
                ClusterText = _ignition && IsCodedLocked(CodingCatalog.Ids.DigitalSpeed) ? $"{speed:0} km/h" : null,
                OdometerKm = odometer,
            };
        }

        if (autoLockedNow)
        {
            Raise("GM5", $"Verriegeln beim Anfahren: Schlösser zu bei {speed:0} km/h.");
        }

        return snapshot;
    }

    private static string Describe(IndicatorSide side) => side switch
    {
        IndicatorSide.Left => "links",
        IndicatorSide.Right => "rechts",
        _ => "beidseitig",
    };

    private static DtcEnvironment Environment(IReadOnlyDictionary<string, double> engine, double odometerKm) => new(
        1,
        (int)odometerKm,
        (int)engine.GetValueOrDefault(EngineModel.Rpm),
        (int)engine.GetValueOrDefault(EngineModel.Coolant),
        engine.GetValueOrDefault(EngineModel.BatteryVoltage),
        (int)engine.GetValueOrDefault(EngineModel.Speed));

    private bool Lit(long start, long now)
    {
        var t = _time.GetElapsedTime(start, now).TotalSeconds;
        return t % FlashPeriodSeconds < FlashPeriodSeconds / 2;
    }

    private void StartFlash(int flashes, IndicatorSide side) => _flashes.Add((_time.GetTimestamp(), flashes, side));

    private bool IsCodedLocked(string parameterId)
    {
        var p = CodingCatalog.Get(parameterId);
        return (_coding[p.EcuId][p.Offset] & p.Mask) != 0;
    }

    private double CurrentSpeed() => _engine.Get(EngineModel.Speed);

    private void Raise(string source, string text)
    {
        var e = new BodyEvent(_time.GetUtcNow(), source, text);
        lock (_gate)
        {
            _events.Add(e);
            if (_events.Count > 200)
            {
                _events.RemoveAt(0);
            }
        }

        EventRaised?.Invoke(e);
    }
}
