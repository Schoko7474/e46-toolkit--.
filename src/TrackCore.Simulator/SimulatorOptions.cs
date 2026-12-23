using TrackCore.Core.Vehicles;

namespace TrackCore.Simulator;

/// <summary>Grundeinstellungen des virtuellen Fahrzeugs.</summary>
public sealed record SimulatorOptions
{
    /// <summary>Startwert für das (deterministische) Rauschen.</summary>
    public int Seed { get; init; } = 46;

    /// <summary>Übertragungszeit pro Byte nachbilden (realistische Abfrageraten). Für Tests abschaltbar.</summary>
    public bool SimulateWireTiming { get; init; } = true;

    /// <summary>Antwortzeit der KWP-Steuergeräte (P2).</summary>
    public int KwpResponseLatencyMs { get; init; } = 25;

    /// <summary>Antwortzeit der DS2-Steuergeräte.</summary>
    public int Ds2ResponseLatencyMs { get; init; } = 40;

    /// <summary>Wie lange nach der Reizung StartCommunication akzeptiert wird.</summary>
    public int WakeupWindowMs { get; init; } = 1000;

    public double AmbientTemperature { get; init; } = 15;

    /// <summary>Kühlmittel beim Start (null = Umgebungstemperatur, also Kaltstart).</summary>
    public double? InitialCoolant { get; init; }

    public double AtmosphericPressure { get; init; } = 1013;

    public EngineScenario InitialScenario { get; init; } = EngineScenario.Idle;

    /// <summary>Simuliertes Fahrzeug (Motor, Antrieb, Steuergeräte).</summary>
    public VehicleSpec Vehicle { get; init; } = VehicleCatalog.Default;

    /// <summary>Rußbeladung des Partikelfilters beim Start (g, nur Fahrzeuge mit DPF).</summary>
    public double InitialDpfSootGrams { get; init; } = 14.5;
}

/// <summary>
/// Gezielt einspielbare Störungen. Kann zur Laufzeit geändert werden (z. B. aus der UI).
/// </summary>
public sealed class SimulatorFaults
{
    private volatile int _dropPercent;
    private volatile int _corruptPercent;
    private volatile int _extraLatencyMs;
    private volatile int _pendingCount;
    private volatile bool _disconnected;
    private volatile bool _echoEnabled = true;

    /// <summary>Anteil der Anfragen ohne Antwort (0–100 %).</summary>
    public int DropResponsePercent
    {
        get => _dropPercent;
        set => _dropPercent = Math.Clamp(value, 0, 100);
    }

    /// <summary>Anteil der Antworten mit falscher Prüfsumme (0–100 %).</summary>
    public int CorruptResponsePercent
    {
        get => _corruptPercent;
        set => _corruptPercent = Math.Clamp(value, 0, 100);
    }

    /// <summary>Zusätzliche Antwortverzögerung.</summary>
    public int ExtraLatencyMs
    {
        get => _extraLatencyMs;
        set => _extraLatencyMs = Math.Clamp(value, 0, 10_000);
    }

    /// <summary>KWP: Anzahl "Response Pending" (7F xx 78) vor jeder echten Antwort.</summary>
    public int ResponsePendingCount
    {
        get => _pendingCount;
        set => _pendingCount = Math.Clamp(value, 0, 20);
    }

    /// <summary>Kabel abgezogen: kein Echo, keine Antworten.</summary>
    public bool CableDisconnected
    {
        get => _disconnected;
        set => _disconnected = value;
    }

    /// <summary>Kabel liefert ein K-Line-Echo (wie ein typisches K+DCAN).</summary>
    public bool EchoEnabled
    {
        get => _echoEnabled;
        set => _echoEnabled = value;
    }

    public void Reset()
    {
        DropResponsePercent = 0;
        CorruptResponsePercent = 0;
        ExtraLatencyMs = 0;
        ResponsePendingCount = 0;
        CableDisconnected = false;
        EchoEnabled = true;
    }
}
