using TrackCore.Core.Faults;
using TrackCore.Core.Vehicles;

namespace TrackCore.Simulator;

/// <summary>Typische Defekte, die der Simulator gezielt auslösen kann (Auswahl je Fahrzeug: <see cref="SimFaultCatalog.For"/>).</summary>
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

    // Nur Benziner
    IgnitionCoilCylinder2,
    KnockSensor,
    CamshaftTiming,
    CrankcaseVentLeak,

    // Fahrwerk und Rückhaltesysteme
    WheelSpeedFrontLeft,
    BeltTensionerDriver,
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
        new(SimFault.WheelSpeedFrontLeft, "Raddrehzahlfühler vorne links unterbrochen",
            "Die Leitung zum Drehzahlfühler vorne links ist gebrochen: ABS und Fahrstabilität schalten ab.",
            "DSC", "21", "ABS- und DSC-Leuchte an, Tacho kann ausfallen"),
        new(SimFault.BeltTensionerDriver, "Gurtstraffer Fahrer: Widerstand zu hoch",
            "Übergangswiderstand am Stecker unter dem Fahrersitz: Der Zündkreis des Gurtstraffers ist gestört.",
            "SRS", "02", "Airbagleuchte dauerhaft an"),
    ];

    private static IEnumerable<SimFaultInfo> Chassis => All.Where(f => f.EcuId is "DSC" or "SRS");

    /// <summary>Beschreibung für den M47TU (E46 320cd).</summary>
    public static SimFaultInfo Get(SimFault fault) => All.Single(f => f.Fault == fault);

    /// <summary>Beschreibung passend zum Fahrzeug.</summary>
    public static SimFaultInfo Get(SimFault fault, VehicleSpec vehicle) => For(vehicle).Single(f => f.Fault == fault);

    /// <summary>Defekte, die es an einem Fahrzeug gibt – mit den dort üblichen Bauteilen und Fehlercodes.</summary>
    public static IReadOnlyList<SimFaultInfo> For(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var engine = vehicle.Engine;
        var lamp = Get(SimFault.LowBeamLeft) with
        {
            Description = $"Glühlampe Abblendlicht links durchgebrannt (Lampenüberwachung {vehicle.LightModuleName}).",
        };
        if (engine.IsPetrol)
        {
            return [.. Petrol(vehicle).Where(f => IsPossible(f.Fault, engine)), Get(SimFault.ThermostatStuckOpen), Get(SimFault.AlternatorWeak), lamp, .. Chassis];
        }

        if (engine.IsUnitInjector)
        {
            return [.. All.Except(Chassis).Where(f => f.Fault is not (SimFault.FuelFilterClogged or SimFault.RailRegulator or SimFault.SwirlFlapActuator
                    or SimFault.InjectorCylinder3 or SimFault.LowBeamLeft or SimFault.MafDrift)),
                new(SimFault.MafDrift, "Luftmassenmesser (G70) verschmutzt",
                    "Der LMM misst zu wenig Luft. Das Motorsteuergerät begrenzt dadurch die Einspritzmenge (Rauchbegrenzung, MWB 003/008).",
                    "DDE", "P0101", "Zäher Motor, deutlich weniger Leistung"),
                new(SimFault.InjectorCylinder3, "PD-Element Zylinder 3 verschlissen",
                    "Magnetventil oder Pumpenelement der Pumpe-Düse-Einheit arbeitet ungleichmäßig: Mengenabweichung in MWB 013, Schaltzeitabweichung in MWB 023.",
                    "DDE", "P0269", "Unrunder Leerlauf, Nageln, Motor schüttelt"),
                lamp, .. Chassis];
        }

        return [.. All.Except(Chassis).Where(f => f.Fault != SimFault.LowBeamLeft), lamp, .. Chassis];
    }

    /// <summary>Kein Lader: keine Ladedruckfehler. Saugrohreinspritzung: keine Hochdruckfehler.</summary>
    private static bool IsPossible(SimFault fault, EngineSpec engine) => fault switch
    {
        SimFault.VntVacuumLeak or SimFault.VntSticking or SimFault.ChargePipeLeak => engine.Turbocharged,
        SimFault.FuelFilterClogged or SimFault.RailRegulator => engine.Injection != InjectionSystem.PortInjection,
        _ => true,
    };

    private static IEnumerable<SimFaultInfo> Petrol(VehicleSpec vehicle)
    {
        var twin = vehicle.Engine.Cylinders > 4;
        yield return new(SimFault.VntVacuumLeak,
            twin ? "Wastegate-Steller undicht (Lader rasseln)" : "Ladedruckregelventil N75 defekt",
            twin
                ? "Unterdruckversorgung oder Gestänge der Wastegates hat Spiel: Die Klappen schließen nicht, der Ladedruck fehlt."
                : "Das Magnetventil für die Ladedruckbegrenzung lässt das Wastegate offen: kein Ladedruck.",
            "DDE", "P0299", "Kein Ladedruck unter Last, Notlauf, Leistungsverlust");
        yield return new(SimFault.VntSticking, "Wastegate klemmt geschlossen",
            "Das Wastegate öffnet nicht: Der Ladedruck läuft über den Sollwert.",
            "DDE", "P0234", "Ladedruck schießt über Sollwert, danach Notlauf");
        yield return new(SimFault.ChargePipeLeak,
            twin ? "Ladeluftrohr abgerutscht" : "Schubumluftventil N249 undicht",
            twin
                ? "Das Kunststoffrohr zwischen Ladeluftkühler und Drosselklappe ist gerissen oder abgesprungen."
                : "Die Membran des Schubumluftventils ist gerissen: Ladeluft strömt vor den Verdichter zurück.",
            "DDE", "P0299", "Zischen, kein Ladedruck, Notlauf");
        yield return new(SimFault.MafDrift, "Luftmasse unplausibel",
            "Gemessene Luftmasse zu klein (Sensor verschmutzt oder Falschluft): Das Gemisch wird über die Lambdasonde nachgeregelt.",
            "DDE", "P0101", "Zäher Motor, Gemischkorrektur hoch");
        yield return new(SimFault.FuelFilterClogged, "Kraftstoff-Hochdruckpumpe verschlissen",
            "Die Hochdruckpumpe hält den Raildruck unter Last nicht" + (vehicle.Engine.Code == "CCZB" ? " (Rollenstößel und Nocken prüfen)." : " (bekannte Schwachstelle der frühen Pumpen)."),
            "DDE", "P0087", "Lange Startzeit, Ruckeln, Notlauf bei Volllast");
        yield return new(SimFault.RailRegulator, "Mengensteuerventil der Hochdruckpumpe defekt",
            "Das Ventil regelt den Raildruck nicht sauber: zu hoch und schwankend.",
            "DDE", "P0088", "Ruckeln, Notlauf");
        yield return new(SimFault.InjectorCylinder3, "Injektor Zylinder 3 verschlissen",
            "Der Hochdruckinjektor spritzt zu wenig oder tropft nach: Verbrennungsaussetzer.",
            "DDE", "P0303", "Unrunder Leerlauf, Ruckeln, Kraftstoffgeruch");
        yield return new(SimFault.IgnitionCoilCylinder2, "Zündspule Zylinder 2 defekt",
            "Die Stabzündspule liefert keinen sicheren Funken.",
            "DDE", "P0302", "Motor schüttelt, Aussetzer unter Last");
        yield return new(SimFault.KnockSensor, "Klopfsensor ohne Signal",
            "Ohne Klopfsignal fährt das Steuergerät einen späten Sicherheitszündwinkel.",
            "DDE", "P0327", "Weniger Leistung, höhere Abgastemperatur");
        yield return new(SimFault.CamshaftTiming,
            twin ? "VANOS-Verstellung träge" : "Steuerkette gelängt",
            twin
                ? "Magnetventil oder Verstelleinheit der Einlassnockenwelle verschmutzt: Istwinkel folgt dem Sollwert nicht."
                : "Kettenspanner und Steuerkette haben Spiel: Nockenwelle steht nicht mehr passend zur Kurbelwelle.",
            "DDE", "P0016", twin ? "Unrunder Leerlauf, wenig Drehmoment unten" : "Rasseln beim Kaltstart – Motor nicht weiterfahren!");
        yield return new(SimFault.CrankcaseVentLeak, "Kurbelgehäuseentlüftung undicht",
            "Die Membran der Entlüftung ist gerissen: Falschluft, das Gemisch magert ab.",
            "DDE", "P0171", "Pfeifen im Leerlauf, Gemischkorrektur hoch");
    }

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
