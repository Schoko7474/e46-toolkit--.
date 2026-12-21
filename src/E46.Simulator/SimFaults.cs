using E46.Core.Faults;

namespace E46.Simulator;

/// <summary>Typische M47TU-Defekte, die der Simulator gezielt auslösen kann.</summary>
public enum SimFault
{
    VntVacuumLeak,
    VntSticking,
    ChargePipeLeak,
    MafDrift,
    EgrStuckOpen,
    FuelFilterClogged,
    RailRegulator,
    InjectorCylinder3,
    GlowPlugCylinder2,
    GlowControlUnit,
    SwirlFlapActuator,
    ThermostatStuckOpen,
    AlternatorWeak,
    LowBeamLeft,
}

/// <summary>Beschreibung eines simulierbaren Defekts (für die Knöpfe im Simulator).</summary>
public sealed record SimFaultInfo(SimFault Fault, string Title, string Description, string EcuId, string Code, string Symptom);

public static class SimFaultCatalog
{
    public static IReadOnlyList<SimFaultInfo> All { get; } =
    [
        new(SimFault.VntVacuumLeak, "Unterdruckschlauch Ladedrucksteller undicht",
            "Der Schlauch zur Unterdruckdose des VNT-Laders ist porös/abgerutscht: Die Leitschaufeln schließen nicht.",
            "DDE", "P0299", "Kein Ladedruck unter Last, Notlauf, Leistungsverlust"),
        new(SimFault.VntSticking, "VNT-Leitschaufeln verkokt (klemmen)",
            "Die verstellbaren Leitschaufeln des Turboladers klemmen in Richtung 'zu': Überladung.",
            "DDE", "P0234", "Ladedruck schießt über Sollwert, danach Notlauf"),
        new(SimFault.ChargePipeLeak, "Ladeluftschlauch undicht/abgerutscht",
            "Zwischen Lader, Ladeluftkühler und Ansaugbrücke entweicht Ladeluft.",
            "DDE", "P0299", "Pfeifen/Zischen, kein Ladedruck, Notlauf"),
        new(SimFault.MafDrift, "Luftmassenmesser verschmutzt",
            "Der HFM misst zu wenig Luft. Die DDE begrenzt dadurch die Einspritzmenge (Rauchbegrenzer).",
            "DDE", "P0101", "Zäher Motor, deutlich weniger Leistung"),
        new(SimFault.EgrStuckOpen, "AGR-Ventil klemmt offen",
            "Verkoktes AGR-Ventil schließt nicht: zu viel Abgas, zu wenig Frischluft.",
            "DDE", "P0402", "Rußen, Leistungsmangel, unruhiger Leerlauf"),
        new(SimFault.FuelFilterClogged, "Kraftstofffilter zugesetzt",
            "Die Hochdruckpumpe bekommt unter Last zu wenig Kraftstoff.",
            "DDE", "P0087", "Ruckeln/Notlauf bei Volllast, Raildruck bricht ein"),
        new(SimFault.RailRegulator, "Druckregelventil Rail defekt",
            "Das Druckregelventil (DRV) regelt nicht sauber: Raildruck zu hoch und schwankend.",
            "DDE", "P0088", "Ruckeln, Notlauf, ggf. Startprobleme"),
        new(SimFault.InjectorCylinder3, "Injektor Zylinder 3 verschlissen",
            "Der Injektor spritzt ungleichmäßig (Mengenabweichung/Rücklauf erhöht).",
            "DDE", "P0269", "Unrunder Leerlauf, Nageln, Rauch"),
        new(SimFault.GlowPlugCylinder2, "Glühkerze Zylinder 2 defekt",
            "Die Glühkerze hat Unterbrechung oder zu hohen Widerstand.",
            "DDE", "P0672", "Schlechter Kaltstart, weißer Rauch"),
        new(SimFault.GlowControlUnit, "Glühsteuergerät defekt",
            "Das Glühsteuergerät (GSG) schaltet die Glühkerzen nicht oder meldet Fehler.",
            "DDE", "P0670", "Schlechter Kaltstart, Glühlampe/Fehler"),
        new(SimFault.SwirlFlapActuator, "Drallklappen-Steuerung gestört",
            "Umschaltventil oder Unterdruckdose der Drallklappen arbeitet nicht.",
            "DDE", "P2008", "Kaum spürbar, Abgaswerte schlechter – Klappen auf Spiel prüfen!"),
        new(SimFault.ThermostatStuckOpen, "Thermostat klemmt offen",
            "Das Kennfeldthermostat schließt nicht: Motor wird nicht warm.",
            "DDE", "P0128", "Kühlmittel bleibt um 65–70 °C, Heizung lau, Mehrverbrauch"),
        new(SimFault.AlternatorWeak, "Generator lädt nicht richtig",
            "Regler/Generator defekt: Bordnetz fällt unter Ladespannung.",
            "DDE", "P0562", "Batteriespannung < 12 V bei laufendem Motor"),
        new(SimFault.LowBeamLeft, "Abblendlicht links defekt",
            "Glühlampe Abblendlicht links durchgebrannt (Lampenüberwachung LSZ).",
            "LSZ", "21", "Kontrollleuchte Lampendefekt, Abblendlicht links aus"),
    ];

    public static SimFaultInfo Get(SimFault fault) => All.Single(f => f.Fault == fault);

    /// <summary>2-Byte-Rohcode für die DDE (SAE J2012) bzw. 1-Byte-Code für DS2.</summary>
    public static ushort RawCode(SimFaultInfo info) =>
        info.EcuId == "DDE" ? DtcCodec.FromSae(info.Code) : Convert.ToUInt16(info.Code, 16);
}

/// <summary>Ein gespeicherter Fehler im simulierten Steuergerät.</summary>
public sealed record SimDtcEntry(ushort Code, bool Present, bool WarningLamp, DtcEnvironment Environment);

/// <summary>Fehlerspeicher eines simulierten Steuergeräts (threadsicher).</summary>
public sealed class DtcMemory
{
    private readonly Lock _gate = new();
    private readonly List<Entry> _entries = [];

    /// <summary>Anzahl der Löschvorgänge (für Tests und Anzeige).</summary>
    public int ClearCount { get; private set; }

    public IReadOnlyList<SimDtcEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries.Select(e => new SimDtcEntry(e.Code, e.Present, e.WarningLamp, e.Environment with { Count = e.Count }))];
            }
        }
    }

    public bool Contains(ushort code)
    {
        lock (_gate)
        {
            return _entries.Any(e => e.Code == code);
        }
    }

    /// <summary>Fehler ist (wieder) aufgetreten.</summary>
    public void Report(ushort code, bool warningLamp, Func<DtcEnvironment> environment)
    {
        lock (_gate)
        {
            var entry = _entries.FirstOrDefault(e => e.Code == code);
            if (entry is null)
            {
                _entries.Add(new Entry(code, environment()) { Present = true, Count = 1, WarningLamp = warningLamp });
                return;
            }

            if (!entry.Present)
            {
                entry.Present = true;
                entry.Count = Math.Min(255, entry.Count + 1);
            }
        }
    }

    /// <summary>Fehler ist im Moment nicht mehr vorhanden (bleibt gespeichert).</summary>
    public void MarkNotPresent(ushort code)
    {
        lock (_gate)
        {
            if (_entries.FirstOrDefault(e => e.Code == code) is { } entry)
            {
                entry.Present = false;
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            ClearCount++;
        }
    }

    private sealed class Entry(ushort code, DtcEnvironment environment)
    {
        public ushort Code { get; } = code;

        public DtcEnvironment Environment { get; } = environment;

        public bool Present { get; set; }

        public bool WarningLamp { get; set; }

        public int Count { get; set; }
    }
}
