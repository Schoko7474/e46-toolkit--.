using TrackCore.Core.Coding;
using TrackCore.Core.Faults;

namespace TrackCore.Simulator;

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

    /// <summary>Nebelscheinwerfer (z. B. Begrüßungslicht).</summary>
    public bool FogLights { get; init; }

    /// <summary>Schlusslicht.</summary>
    public bool TailLights { get; init; }

    /// <summary>Kennzeichenbeleuchtung.</summary>
    public bool PlateLight { get; init; }

    public bool ReverseLight { get; init; }

    /// <summary>Heimleuchten aktiv (Abblendlicht nach dem Abschließen).</summary>
    public bool HomeLights { get; init; }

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

    /// <summary>Zeigertest: Stellung beider Zeiger 0–1, null = kein Zeigertest.</summary>
    public double? NeedleSweep { get; init; }

    /// <summary>Text im Kombi-Display (z. B. digitale Geschwindigkeit), null = Kilometerstand.</summary>
    public string? ClusterText { get; init; }

    public double OdometerKm { get; init; }

    /// <summary>Momentanverbrauch in l/h (für die Verbrauchsanzeige im Kombi).</summary>
    public double FuelRateLph { get; init; }

    /// <summary>Radwinkel in rad (drehende Räder in der 3D-Ansicht).</summary>
    public double WheelAngle { get; init; }

    /// <summary>Fahrzeug steht auf dem Rollenprüfstand.</summary>
    public bool OnDyno { get; init; }

    /// <summary>Fahrpedal 0–100 %.</summary>
    public double Pedal { get; init; }

    /// <summary>Bremslicht (Fahrer bremst oder Fahrzeug verzögert spürbar).</summary>
    public bool BrakeLights { get; init; }

    /// <summary>Momentanverbrauch in l/100 km; null im Stand.</summary>
    public double? FuelPer100Km => SpeedKmh > 3 ? FuelRateLph / SpeedKmh * 100 : null;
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
    private readonly SimFaultInfo[] _chassisFaults;
    private readonly long _created;
    private long? _needleTestAt;
    private bool _ignition = true;
    private bool _locked;
    private bool _autoLocked;
    private long _ignitionOnAt;
    private LightSwitchPosition _lightSwitch = LightSwitchPosition.Off;
    private bool _ledRetrofit;
    private bool _reverseGear;
    private double _lastSpeed;
    private long _lastSpeedAt;
    private long? _homeLightsUntil;
    private long? _welcomeLightsUntil;
    private long? _relockAt;
    private long? _selectiveUnlockAt;
    private const double HomeLightsSeconds = 30;
    private const double WelcomeLightsSeconds = 20;
    private const double RelockSeconds = 120;
    private const double WelcomeTextSeconds = 3;
    private const double NeedleSweepSeconds = 1.8;
    private const double LampTestPeriodSeconds = 0.6;
    private const double LampTestSeconds = 0.15;

    public BodyModel(EngineModel engine, TimeProvider? time = null, IEnumerable<string>? ds2Ecus = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _time = time ?? TimeProvider.System;
        _created = _time.GetTimestamp();
        _ignitionOnAt = _created;
        _chassisFaults = [.. SimFaultCatalog.For(engine.Vehicle).Where(f => f.EcuId is not ("DDE" or "LSZ"))];
        foreach (var ecu in ds2Ecus ?? ["GM5", "LSZ", "KOMBI"])
        {
            if (CodingCatalog.HasCoding(ecu))
            {
                _coding[ecu] = CodingCatalog.FactoryImage(ecu).Data;
            }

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

    public bool Ignition
    {
        get
        {
            lock (_gate)
            {
                return _ignition;
            }
        }
    }

    /// <summary>Stellgliedprüfung Kombi: Beide Zeiger laufen einmal bis zum Anschlag und zurück.</summary>
    public void StartNeedleTest()
    {
        lock (_gate)
        {
            _needleTestAt = _time.GetTimestamp();
        }

        Raise("KOMBI", "Zeigertest: Zeiger laufen bis zum Anschlag und zurück.");
    }

    public bool HasCoding(string ecuId) => _coding.ContainsKey(ecuId);

    public bool IsCoded(string parameterId)
    {
        lock (_gate)
        {
            return IsCodedLocked(parameterId);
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
            _relockAt = null;
            _homeLightsUntil = null;
        }

        Raise("KL15", "Zündung ein (Klemme 15).");
        var memory = new List<string>();
        if (IsCoded(CodingCatalog.Ids.SeatHeatingMemory))
        {
            memory.Add("Sitzheizung Stufe 2");
        }

        if (IsCoded(CodingCatalog.Ids.AcMemory))
        {
            memory.Add("Klimakompressor aus (wie zuletzt)");
        }

        if (IsCoded(CodingCatalog.Ids.RecirculationMemory))
        {
            memory.Add("Umluft an");
        }


        if (IsCoded(CodingCatalog.Ids.StartStopMemory))
        {
            Raise("GM5", "Start-Stopp-Automatik: aus, wie zuletzt eingestellt.");
        }

        if (memory.Count > 0)
        {
            Raise("IHKA", "Memory: " + string.Join(", ", memory) + " – wie vor dem Abstellen.");
        }
    }

    /// <summary>Zündung aus. Geht jederzeit – während der Fahrt geht der Motor aus und das Fahrzeug rollt aus.</summary>
    public bool IgnitionOff()
    {
        var rolling = CurrentSpeed() > 3;
        bool unlock;
        lock (_gate)
        {
            if (!_ignition)
            {
                return true;
            }

            _ignition = false;
            _engine.Scenario = EngineScenario.IgnitionOn;
            _engine.ManualPedal = 0;
            unlock = !rolling && _locked && _autoLocked && IsCodedLocked(CodingCatalog.Ids.AutoUnlockKey);
            if (unlock)
            {
                _locked = false;
            }

            if (!rolling)
            {
                _autoLocked = false;
            }
        }

        Raise("KL15", rolling ? "Zündung aus während der Fahrt – Motor aus, Fahrzeug rollt aus." : "Zündung aus, Motor aus.");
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

    /// <summary>Motor sofort abstellen – auch während der Fahrt (das Fahrzeug rollt dann bis zum Stillstand aus).</summary>
    public void StopEngine()
    {
        var rolling = CurrentSpeed() > 3;
        var wasRunning = _engine.IsRunning;
        _engine.ManualPedal = 0;
        _engine.TargetSpeedKmh = 0;
        _engine.Scenario = EngineScenario.IgnitionOn;
        if (!wasRunning)
        {
            Raise("DDE", "Motor ist bereits aus.");
            return;
        }

        Raise("DDE", rolling
            ? "Motor abgestellt während der Fahrt – Fahrzeug rollt aus (Zündung bleibt an)."
            : "Motor abgestellt (Zündung bleibt an).");
    }

    /// <summary>Losfahren mit Zielgeschwindigkeit (automatisch schalten).</summary>
    public void DriveOff(double targetKmh = 30)
    {
        StartEngine();
        _engine.TargetSpeedKmh = targetKmh;
        _engine.Scenario = EngineScenario.Drive;
        Raise("Fahrer", $"Losfahren auf {targetKmh:0} km/h.");
    }

    /// <summary>Anhalten (bremsen bis zum Stillstand, Motor läuft weiter). Wirkt aus jeder Betriebsart.</summary>
    public void Halt()
    {
        var speed = CurrentSpeed();
        _engine.ManualPedal = 0;
        if (!_engine.IsRunning)
        {
            Raise("Fahrer", speed > 1 ? "Anhalten – Motor ist aus, Fahrzeug rollt aus." : "Fahrzeug steht.");
            return;
        }

        _engine.TargetSpeedKmh = 0;
        if (_engine.Scenario != EngineScenario.Drive)
        {
            // Aus Handbetrieb/Prüfstand: Fahrer nimmt Gas weg und bremst auf der Straße bis zum Stand.
            _engine.Scenario = speed > 1 && _engine.Load == LoadMode.Road ? EngineScenario.Drive : EngineScenario.Idle;
        }

        Raise("Fahrer", speed > 1 ? "Anhalten." : "Fahrzeug steht (Leerlauf).");
    }

    /// <summary>
    /// Abschließen. Im Stand per Fernbedienung (schaltet vorher die Zündung aus, Blinkerquittierung je
    /// nach Codierung), während der Fahrt über den ZV-Taster in der Mittelkonsole (Zündung bleibt an).
    /// </summary>
    public bool Lock()
    {
        if (CurrentSpeed() > 3)
        {
            lock (_gate)
            {
                _locked = true;
            }

            Raise("GM5", "Verriegelt über ZV-Taster (Fahrzeug fährt, Zündung bleibt an).");
            return true;
        }

        IgnitionOff();
        bool flash;
        bool beep;
        bool home;
        lock (_gate)
        {
            _locked = true;
            _autoLocked = false;
            _relockAt = null;
            _welcomeLightsUntil = null;
            flash = IsCodedLocked(CodingCatalog.Ids.FlashOnLock);
            beep = IsCodedLocked(CodingCatalog.Ids.BeepOnLock);
            home = _lightSwitch == LightSwitchPosition.Off && IsCodedLocked(CodingCatalog.Ids.HomeLights);
            if (flash)
            {
                StartFlash(1, IndicatorSide.Both);
            }

            _homeLightsUntil = home ? _time.GetTimestamp() + (long)(HomeLightsSeconds * _time.TimestampFrequency) : null;
        }

        var text = flash ? "Verriegelt – Blinkerquittierung 1×" : "Verriegelt (keine Blinkerquittierung codiert)";
        Raise("GM5", text + (beep ? " · Quittierton." : "."));
        if (IsCoded(CodingCatalog.Ids.ComfortClose))
        {
            Raise("GM5", "Komfortschließen: Taste gehalten – Fenster und Schiebedach schließen.");
        }

        if (IsCoded(CodingCatalog.Ids.MirrorFold))
        {
            Raise("GM5", "Außenspiegel angeklappt.");
        }

        if (home)
        {
            Raise("LSZ", $"Heimleuchten: Abblendlicht bleibt {HomeLightsSeconds:0} s an.");
        }

        return true;
    }

    /// <summary>
    /// Testknopf: Defekt einbauen und den Fehler sofort ins Steuergerät schreiben.
    /// </summary>
    public SimFaultInfo TriggerFault(SimFault fault)
    {
        var info = _engine.InjectFault(fault);
        if (_dtc.TryGetValue(info.EcuId, out var memory))
        {
            var engine = _engine.Snapshot();
            var odometer = _engine.OdometerKm;
            memory.Report(SimFaultCatalog.RawCode(info), true, () => Environment(engine, odometer));
        }

        Raise(info.EcuId, $"Fehler ausgelöst: {info.Code} {info.Title} – im Fehlerspeicher auslesen.");
        return info;
    }

    public void Unlock()
    {
        bool flash;
        bool beep;
        bool welcome;
        bool driverOnly;
        bool allDoors;
        lock (_gate)
        {
            var now = _time.GetTimestamp();
            var secondPress = _selectiveUnlockAt is { } first && _time.GetElapsedTime(first, now).TotalSeconds < 10;
            var selective = IsCodedLocked(CodingCatalog.Ids.SelectiveUnlock);
            driverOnly = _locked && !secondPress && selective;
            allDoors = secondPress && selective;
            _selectiveUnlockAt = driverOnly ? now : null;
            _locked = false;
            _autoLocked = false;
            _homeLightsUntil = null;
            flash = IsCodedLocked(CodingCatalog.Ids.FlashOnUnlock);
            beep = IsCodedLocked(CodingCatalog.Ids.BeepOnUnlock);
            welcome = !_ignition && IsCodedLocked(CodingCatalog.Ids.WelcomeLights);
            if (flash)
            {
                StartFlash(2, IndicatorSide.Both);
            }

            _welcomeLightsUntil = welcome ? now + (long)(WelcomeLightsSeconds * _time.TimestampFrequency) : _welcomeLightsUntil;
            _relockAt = !_ignition && IsCodedLocked(CodingCatalog.Ids.Relock) ? now + (long)(RelockSeconds * _time.TimestampFrequency) : null;
        }

        var text = flash ? "Entriegelt – Blinkerquittierung 2×" : "Entriegelt (keine Blinkerquittierung codiert)";
        if (driverOnly)
        {
            text = "Selektiv entriegelt: nur Fahrertür – erneut drücken für alle Türen" + (flash ? " · Blinkerquittierung 2×" : string.Empty);
        }
        else if (allDoors)
        {
            text = "Alle Türen und Heckklappe entriegelt" + (flash ? " · Blinkerquittierung 2×" : string.Empty);
        }

        Raise("GM5", text + (beep ? " · Quittierton." : "."));
        if (IsCoded(CodingCatalog.Ids.ComfortOpen))
        {
            Raise("GM5", "Komfortöffnen: Taste gehalten – Fenster und Schiebedach öffnen.");
        }

        if (IsCoded(CodingCatalog.Ids.MirrorFold))
        {
            Raise("GM5", "Außenspiegel ausgeklappt.");
        }

        if (welcome)
        {
            Raise("LSZ", $"Begrüßungslicht: Standlichtringe und Nebelscheinwerfer {WelcomeLightsSeconds:0} s an.");
        }
    }

    /// <summary>Blinkerhebel kurz antippen.</summary>
    public void TapIndicator(IndicatorSide side)
    {
        bool ignition;
        bool comfort;
        int flashes;
        lock (_gate)
        {
            ignition = _ignition;
            comfort = ignition && IsCodedLocked(CodingCatalog.Ids.ComfortIndicator);
            flashes = !comfort ? 1 : IsCodedLocked(CodingCatalog.Ids.ComfortIndicatorFive) ? 5 : 3;
            if (ignition)
            {
                StartFlash(flashes, side);
            }
        }

        if (!ignition)
        {
            Raise("LSZ", "Blinker brauchen Zündung (Klemme 15) – erst „Zündung ein“.");
            return;
        }

        Raise("LSZ", comfort ? $"Komfortblinker {Describe(side)}: {flashes}×." : $"Blinker {Describe(side)} angetippt: 1×.");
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

    /// <summary>LEDs statt Glühlampen in Rückfahr-, Brems-, Rück- und Kennzeichenlicht.</summary>
    public void SetLedRetrofit(bool fitted)
    {
        lock (_gate)
        {
            _ledRetrofit = fitted;
        }

        Raise("LSZ", fitted
            ? "LED-Rückleuchten eingebaut: Sie flackern, solange die Kalt- und Warmüberwachung aktiv ist."
            : "Wieder Glühlampen eingebaut.");
    }

    public void SetReverseGear(bool engaged)
    {
        lock (_gate)
        {
            _reverseGear = engaged;
        }

        Raise("LSZ", engaged ? "Rückwärtsgang eingelegt." : "Rückwärtsgang herausgenommen.");
    }

    public BodySnapshot Snapshot()
    {
        var engine = _engine.Snapshot();
        var running = _engine.IsRunning;
        var speed = engine[EngineModel.Speed];
        var lowBeamFault = _engine.IsFaultActive(SimFault.LowBeamLeft);
        var odometer = _engine.OdometerKm;
        var wheelAngle = _engine.WheelAngle;
        var onDyno = _engine.Scenario == EngineScenario.DynoPull || (_engine.Load == LoadMode.Dyno && _engine.Scenario == EngineScenario.Manual);
        var autoLockedNow = false;
        var relockedNow = false;
        var homeEndedNow = false;
        BodySnapshot snapshot;
        lock (_gate)
        {
            var now = _time.GetTimestamp();
            var interval = _time.GetElapsedTime(_lastSpeedAt, now).TotalSeconds;
            var decel = interval is > 0.01 and < 2 ? (_lastSpeed - speed) / 3.6 / interval : 0;
            var braking = (decel > 0.8 && speed > 1) || (speed is > 0.5 and < 3 && _lastSpeed > speed);

            // GM5: Verriegeln beim Anfahren – einmal je Fahrt.
            if (_ignition && !_locked && !_autoLocked && speed > AutoLockSpeedKmh && IsCodedLocked(CodingCatalog.Ids.AutoLock))
            {
                _locked = true;
                _autoLocked = true;
                autoLockedNow = true;
            }

            // GM5: automatisch wiederverriegeln, wenn nach dem Entriegeln nichts passiert.
            if (_relockAt is { } relock && now >= relock)
            {
                _relockAt = null;
                if (!_locked && !_ignition)
                {
                    _locked = true;
                    relockedNow = true;
                }
            }

            var home = _homeLightsUntil is { } homeUntil && now < homeUntil;
            if (_homeLightsUntil is not null && !home)
            {
                _homeLightsUntil = null;
                homeEndedNow = true;
            }

            var welcome = _welcomeLightsUntil is { } welcomeUntil && now < welcomeUntil;
            if (!welcome)
            {
                _welcomeLightsUntil = null;
            }

            var lowBeamRequested = _ignition && _lightSwitch == LightSwitchPosition.LowBeam;
            var engineDay = running && _ignition && _lightSwitch == LightSwitchPosition.Off;
            var drl = !lowBeamRequested && engineDay && IsCodedLocked(CodingCatalog.Ids.UsDaytimeLights);
            var parkingDrl = engineDay && IsCodedLocked(CodingCatalog.Ids.ParkingDaytimeLights);
            var tailDrl = drl && IsCodedLocked(CodingCatalog.Ids.TailWithDaytimeLights);
            var lampOn = lowBeamRequested || drl || home;
            var parking = _lightSwitch != LightSwitchPosition.Off || parkingDrl || welcome;
            var tail = parking || tailDrl || (lampOn && !drl);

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

            foreach (var fault in _chassisFaults)
            {
                if (!_dtc.TryGetValue(fault.EcuId, out var memory))
                {
                    continue;
                }

                if (!_engine.IsFaultActive(fault.Fault))
                {
                    memory.MarkNotPresent(SimFaultCatalog.RawCode(fault));
                }
                else if (_ignition)
                {
                    memory.Report(SimFaultCatalog.RawCode(fault), true, () => Environment(engine, odometer));
                }
            }

            var needleTest = _needleTestAt is { } testAt ? _time.GetElapsedTime(testAt, now).TotalSeconds : double.MaxValue;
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
                ParkingLights = parking,
                LowBeamLeft = lampOn && !lowBeamFault,
                LowBeamRight = lampOn,
                DaytimeLights = drl,
                FogLights = welcome,
                TailLights = RearLamp(tail, "SL", now),
                PlateLight = RearLamp(tail, "KZL", now),
                ReverseLight = RearLamp(_ignition && _reverseGear && speed < 3, "RFS", now),
                HomeLights = home,
                IndicatorLeft = left,
                IndicatorRight = right,
                LampWarning = lampWarning,
                EngineWarning = _ignition && ddeLamp,
                GlowLamp = _ignition && !running && sinceIgnition < 3 && engine[EngineModel.Coolant] < 60,
                ChargeWarning = _ignition && (!running || engine[EngineModel.BatteryVoltage] < 12.6),
                NeedleSweep = _ignition && needleTest < NeedleSweepSeconds
                    ? 1 - Math.Abs((2 * needleTest / NeedleSweepSeconds) - 1)
                    : _ignition && sinceIgnition < NeedleSweepSeconds && IsCodedLocked(CodingCatalog.Ids.NeedleSweep)
                    ? 1 - Math.Abs((2 * sinceIgnition / NeedleSweepSeconds) - 1)
                    : null,
                ClusterText = ClusterDisplay(engine, speed, running, sinceIgnition),
                OdometerKm = odometer,
                FuelRateLph = running ? _engine.FuelRateLph(engine[EngineModel.InjectionQuantity], engine[EngineModel.Rpm]) : 0,
                WheelAngle = wheelAngle,
                OnDyno = onDyno,
                Pedal = engine[EngineModel.Pedal],
                BrakeLights = RearLamp(_ignition && braking, "BL", now),
            };
            _lastSpeed = speed;
            _lastSpeedAt = now;
        }

        if (autoLockedNow)
        {
            Raise("GM5", $"Verriegeln beim Anfahren: Schlösser zu bei {speed:0} km/h.");
        }

        if (relockedNow)
        {
            Raise("GM5", $"Automatisch wiederverriegelt – nach dem Entriegeln {RelockSeconds / 60:0} Minuten keine Tür geöffnet.");
        }

        if (homeEndedNow)
        {
            Raise("LSZ", "Heimleuchten aus.");
        }

        return snapshot;
    }

    /// <summary>Text im Kombi-Display nach Codierung (Vorrang: Begrüßung, Geschwindigkeit, Verbrauch, Öltemperatur).</summary>
    private string? ClusterDisplay(IReadOnlyDictionary<string, double> engine, double speed, bool running, double sinceIgnition)
    {
        if (!_ignition)
        {
            return null;
        }

        if (sinceIgnition < WelcomeTextSeconds && IsCodedLocked(CodingCatalog.Ids.WelcomeText))
        {
            return "Gute Fahrt";
        }

        if (IsCodedLocked(CodingCatalog.Ids.DigitalSpeed))
        {
            return $"{speed:0} km/h";
        }

        if (speed > 3 && running && IsCodedLocked(CodingCatalog.Ids.ConsumptionDisplay))
        {
            var lph = _engine.FuelRateLph(engine[EngineModel.InjectionQuantity], engine[EngineModel.Rpm]);
            return string.Create(System.Globalization.CultureInfo.GetCultureInfo("de-DE"), $"{Math.Clamp(lph / speed * 100, 0, 99):0.0} l/100 km");
        }

        if (speed < 1 && running && IsCodedLocked(CodingCatalog.Ids.OilTemperatureDisplay))
        {
            return $"Öl {engine.GetValueOrDefault(EngineModel.OilTemperature):0} °C";
        }

        return null;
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

    /// <summary>
    /// Leuchtet die Heckleuchte gerade? Eine Glühlampe ist für die kurzen Prüfimpulse des LSZ zu träge. Eine LED blitzt
    /// ausgeschaltet bei der Kaltüberwachung auf und setzt eingeschaltet bei der Warmüberwachung kurz aus.
    /// </summary>
    private bool RearLamp(bool on, string lamp, long now)
    {
        var testing = _ledRetrofit && _ignition
            && _time.GetElapsedTime(_created, now).TotalSeconds % LampTestPeriodSeconds < LampTestSeconds
            && IsCodedLocked(CodingCatalog.MonitoringId(warm: on, lamp));
        return on != testing;
    }

    private void StartFlash(int flashes, IndicatorSide side) => _flashes.Add((_time.GetTimestamp(), flashes, side));

    private bool IsCodedLocked(string parameterId)
    {
        var p = CodingCatalog.Get(parameterId);
        return _coding.TryGetValue(p.EcuId, out var data) && (data[p.Offset] & p.Mask) != 0;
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
