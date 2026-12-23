using System.Security.Cryptography;
using TrackCore.Core.Vehicles;

namespace TrackCore.Core.Coding;

/// <summary>Ein ein-/ausschaltbarer Codierparameter (ein Bit im Codierbereich eines Steuergeräts).</summary>
/// <param name="Category">Gruppe in der Oberfläche (z. B. „Licht“, „Zentralverriegelung“).</param>
/// <param name="Simulated">true: Das virtuelle Fahrzeug zeigt die Wirkung (Licht, Kombi, Ereignisse).</param>
public sealed record CodingParameter(
    string Id,
    string EcuId,
    string Name,
    string Description,
    int Offset,
    byte Mask,
    bool FactoryDefault,
    string HowToTest,
    string Category = "Allgemein",
    bool Simulated = true);

/// <summary>Codierdaten eines Steuergeräts (Rohbytes) mit Prüfsumme für Backups.</summary>
public sealed record CodingImage(string EcuId, byte[] Data)
{
    public string Sha256 => Convert.ToHexString(SHA256.HashData(Data));

    public bool Get(CodingParameter parameter)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        return (Data[parameter.Offset] & parameter.Mask) != 0;
    }

    public CodingImage With(CodingParameter parameter, bool value)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        if (parameter.EcuId != EcuId)
        {
            throw new ArgumentException($"Parameter {parameter.Id} gehört zu {parameter.EcuId}, nicht zu {EcuId}.", nameof(parameter));
        }

        var copy = (byte[])Data.Clone();
        copy[parameter.Offset] = value
            ? (byte)(copy[parameter.Offset] | parameter.Mask)
            : (byte)(copy[parameter.Offset] & ~parameter.Mask);
        return this with { Data = copy };
    }
}

/// <summary>
/// Codierparameter für Grundmodul (GM5 / JBE), Lichtmodul (LSZ / FRM), Kombi, Klimaautomatik (IHKA) und
/// Einparkhilfe (PDC) – die Funktionen, die man aus gängigen Codier-Apps und NCS Expert kennt.
/// <para>
/// WICHTIG: Das Byte-/Bit-Layout und die DS2-Kommandos 0x08 (lesen) / 0x09 (schreiben) sind ein
/// <b>Modell des Simulators</b>. Echte Steuergeräte werden über codierindexabhängige Datensätze
/// codiert; diese sind hier nicht hinterlegt. Deshalb erlaubt der Bus Codieren nur im Simulator
/// (siehe <c>RequestPolicy.SimulatedCoding</c>).
/// </para>
/// </summary>
public static class CodingCatalog
{
    public const int ImageLength = 16;
    public const byte ReadCommand = 0x08;
    public const byte WriteCommand = 0x09;

    private const string GroupLock = "Zentralverriegelung";
    private const string GroupComfort = "Komfort";
    private const string GroupLight = "Licht";
    private const string GroupLed = "LED-Nachrüstung (Kalt- und Warmüberwachung)";
    private const string GroupDisplay = "Anzeige";
    private const string GroupClimate = "Klima";
    private const string GroupParking = "Einparkhilfe";
    private const string OnlyBit = "Im Simulator ohne sichtbare Wirkung: Das Bit wird geschrieben, zurückgelesen und im Backup gesichert.";

    public static class Ids
    {
        // GM5 / JBE
        public const string AutoLock = "VERRIEGELN_ANFAHREN";
        public const string AutoUnlockKey = "ENTRIEGELN_SCHLUESSEL_AB";
        public const string Relock = "AUTO_WIEDERVERRIEGELN";
        public const string SelectiveUnlock = "SELEKTIV_ENTRIEGELN";
        public const string FlashOnLock = "QUITTIERUNG_VERRIEGELN";
        public const string FlashOnUnlock = "QUITTIERUNG_ENTRIEGELN";
        public const string BeepOnLock = "AKUSTIK_VERRIEGELN";
        public const string BeepOnUnlock = "AKUSTIK_ENTRIEGELN";
        public const string ComfortOpen = "KOMFORT_OEFFNEN_FB";
        public const string ComfortClose = "KOMFORT_SCHLIESSEN_FB";
        public const string MirrorFold = "SPIEGEL_ANKLAPPEN";
        public const string TrunkRemote = "HECKKLAPPE_FB";
        public const string InteriorLightDelay = "INNENLICHT_NACHLAUF";
        public const string PanicAlarm = "PANIKALARM_FB";
        public const string RainClosing = "REGENSCHLIESSEN";
        public const string TearWipe = "TRAENENWISCHEN";
        public const string StartStopMemory = "START_STOPP_MEMORY";
        public const string MirrorDip = "SPIEGEL_ABSENKEN";

        // LSZ / FRM
        public const string UsDaytimeLights = "US_TAGFAHRLICHT";
        public const string ParkingDaytimeLights = "STANDLICHT_TAGFAHRLICHT";
        public const string TailWithDaytimeLights = "RUECKLICHT_TAGFAHRLICHT";
        public const string ComfortIndicator = "KOMFORTBLINKER";
        public const string ComfortIndicatorFive = "KOMFORTBLINKER_5X";
        public const string HomeLights = "HEIMLEUCHTEN";
        public const string WelcomeLights = "BEGRUESSUNGSLICHT";
        public const string FogWithHighBeam = "NEBEL_BEI_FERNLICHT";
        public const string ColdMonitoring = "KALTUEBERWACHUNG";
        public const string LedTailMonitoring = "LED_RUECKLICHT_UEBERWACHUNG";
        public const string EmergencyBrakeFlash = "BREMSLICHT_BLINKEN";

        // Kombi
        public const string DigitalSpeed = "DIGITALTACHO";
        public const string ConsumptionDisplay = "VERBRAUCH_DISPLAY";
        public const string WelcomeText = "BEGRUESSUNG_DISPLAY";
        public const string OilTemperatureDisplay = "OELTEMPERATUR_DISPLAY";
        public const string SeatbeltGong = "GURTWARNUNG";
        public const string SpeedWarning = "GESCHWINDIGKEITSWARNUNG";
        public const string ServiceOnStart = "SERVICEANZEIGE_START";
        public const string NeedleSweep = "ZEIGERTEST";
        public const string LapTimer = "LAP_TIMER";

        // IHKA
        public const string SeatHeatingMemory = "SITZHEIZUNG_MEMORY";
        public const string AcMemory = "KLIMA_MEMORY";
        public const string RecirculationMemory = "UMLUFT_MEMORY";
        public const string ResidualHeat = "RESTWAERME";
        public const string AucDefault = "AUC_AUTOMATIK";

        // PDC
        public const string PdcAuto = "PDC_RUECKWAERTSGANG";
        public const string PdcFront = "PDC_VORNE_ANFAHREN";
        public const string PdcLoud = "PDC_WARNTON_LAUT";
        public const string PdcTrailer = "PDC_ANHAENGER_AUS";
        public const string PdcAudioMute = "PDC_AUDIO_ABSENKUNG";
    }

    public static IReadOnlyList<CodingParameter> All { get; } =
    [
        // ---------------- GM5 / JBE: Zentralverriegelung und Komfort ----------------
        new(Ids.AutoLock, "GM5", "Verriegeln beim Anfahren",
            "Zentralverriegelung schließt automatisch, sobald das Fahrzeug schneller als 15 km/h fährt.",
            0x02, 0x01, false, "Zündung ein, Motor starten, 'Losfahren (> 15 km/h)' – die Schlösser müssen zufallen.", GroupLock),
        new(Ids.AutoUnlockKey, "GM5", "Entriegeln beim Zündung aus",
            "Nach automatischem Verriegeln öffnet die ZV wieder, sobald die Zündung ausgeschaltet wird.",
            0x02, 0x02, false, "Nach dem automatischen Verriegeln anhalten und 'Zündung aus' drücken.", GroupLock),
        new(Ids.Relock, "GM5", "Automatisch wiederverriegeln",
            "Wird nach dem Entriegeln per Funkschlüssel innerhalb von 2 Minuten keine Tür geöffnet (hier: Zündung nicht eingeschaltet), verriegelt das Fahrzeug wieder.",
            0x02, 0x04, true, "'Aufschließen' und 2 Minuten nichts tun – das Fahrzeug verriegelt sich wieder (Ereignis GM5).", GroupLock),
        new(Ids.SelectiveUnlock, "GM5", "Selektives Entriegeln (erst Fahrertür)",
            "Erster Druck auf den Funkschlüssel entriegelt nur die Fahrertür, ein zweiter Druck alle Türen und die Heckklappe.",
            0x02, 0x08, false, "Zweimal 'Aufschließen' – erst Fahrertür, dann alle Türen (Ereignisse).", GroupLock),
        new(Ids.FlashOnLock, "GM5", "Blinkerquittierung beim Verriegeln",
            "Beim Abschließen mit der Fernbedienung blinken alle Blinker einmal.",
            0x03, 0x01, false, "Zündung aus, 'Abschließen' – alle Blinker leuchten einmal auf.", GroupLock),
        new(Ids.FlashOnUnlock, "GM5", "Blinkerquittierung beim Entriegeln",
            "Beim Aufschließen mit der Fernbedienung blinken alle Blinker zweimal.",
            0x03, 0x02, false, "'Aufschließen' – alle Blinker leuchten zweimal auf.", GroupLock),
        new(Ids.BeepOnLock, "GM5", "Akustische Quittierung beim Verriegeln",
            "Zusätzlich zum Blinken ein kurzer Quittierton (Sirene/Hupe) beim Abschließen.",
            0x03, 0x04, false, "'Abschließen' – das Ereignis meldet den Quittierton.", GroupLock),
        new(Ids.BeepOnUnlock, "GM5", "Akustische Quittierung beim Entriegeln",
            "Kurzer Quittierton beim Aufschließen mit der Fernbedienung.",
            0x03, 0x08, false, "'Aufschließen' – das Ereignis meldet den Quittierton.", GroupLock),
        new(Ids.ComfortOpen, "GM5", "Komfortöffnen über Funkschlüssel",
            "Taste 'Entriegeln' gedrückt halten: Fenster und Schiebedach fahren auf (Lüften vor dem Einsteigen).",
            0x04, 0x01, true, "'Aufschließen' – das Ereignis meldet: Fenster öffnen, solange die Taste gehalten wird.", GroupComfort),
        new(Ids.ComfortClose, "GM5", "Komfortschließen über Funkschlüssel",
            "Taste 'Verriegeln' gedrückt halten: Fenster und Schiebedach schließen.",
            0x04, 0x02, true, "'Abschließen' – das Ereignis meldet: Fenster schließen, solange die Taste gehalten wird.", GroupComfort),
        new(Ids.MirrorFold, "GM5", "Außenspiegel beim Verriegeln anklappen",
            "Elektrisch anklappbare Spiegel klappen beim Abschließen an und beim Aufschließen wieder aus (Ausstattung vorausgesetzt).",
            0x04, 0x04, false, "'Abschließen' / 'Aufschließen' – Ereignisse 'Spiegel angeklappt/ausgeklappt'.", GroupComfort),
        new(Ids.TrunkRemote, "GM5", "Heckklappe über Funkschlüssel",
            "Langer Druck auf die Kofferraumtaste öffnet die Heckklappe auch bei verriegeltem Fahrzeug.",
            0x04, 0x08, true, OnlyBit, GroupComfort, Simulated: false),
        new(Ids.InteriorLightDelay, "GM5", "Innenlicht länger nachleuchten (20 s)",
            "Innenlicht bleibt nach dem Schließen der Türen 20 statt 10 Sekunden an.",
            0x05, 0x01, false, OnlyBit, GroupComfort, Simulated: false),
        new(Ids.PanicAlarm, "GM5", "Panikalarm über Funkschlüssel",
            "Taste 'Verriegeln' lange gedrückt löst den Alarm aus (nur mit DWA).",
            0x05, 0x02, false, OnlyBit, GroupComfort, Simulated: false),
        new(Ids.RainClosing, "GM5", "Regenschließen",
            "Meldet der Regensensor bei verriegeltem Fahrzeug Regen, schließen Fenster und Schiebedach (Regensensor vorausgesetzt).",
            0x05, 0x04, false, OnlyBit, GroupComfort, Simulated: false),
        new(Ids.TearWipe, "GM5", "Tränenwischen",
            "Nach dem Scheibenwaschen wischt der Scheibenwischer nach einigen Sekunden noch einmal nach.",
            0x05, 0x08, false, OnlyBit, GroupComfort, Simulated: false),
        new(Ids.StartStopMemory, "GM5", "Start-Stopp-Automatik: letzte Einstellung merken",
            "Die Start-Stopp-Automatik bleibt nach dem Neustart so, wie sie zuletzt eingestellt war.",
            0x05, 0x10, false, "'Zündung aus', dann 'Zündung ein' – das Ereignis meldet die gemerkte Einstellung.", GroupComfort),
        new(Ids.MirrorDip, "GM5", "Beifahrerspiegel beim Rückwärtsfahren absenken",
            "Der Beifahrerspiegel zeigt beim Einlegen des Rückwärtsgangs den Bordstein (Spiegel-Memory vorausgesetzt).",
            0x05, 0x20, false, OnlyBit, GroupComfort, Simulated: false),

        // ---------------- LSZ / FRM: Licht ----------------
        new(Ids.UsDaytimeLights, "LSZ", "Tagfahrlicht über Abblendlicht",
            "Bei laufendem Motor und Lichtschalter auf 0 leuchtet das Abblendlicht als Tagfahrlicht.",
            0x05, 0x10, false, "Lichtschalter auf 0, 'Motor starten' – beide Abblendlichter gehen an.", GroupLight),
        new(Ids.ParkingDaytimeLights, "LSZ", "US-Standlicht / Angel Eyes als Tagfahrlicht",
            "Bei laufendem Motor leuchten Standlichtringe (Angel Eyes) und Schlusslicht dauerhaft – ohne Abblendlicht.",
            0x05, 0x20, false, "Lichtschalter auf 0, 'Motor starten' – die Ringe leuchten, das Abblendlicht bleibt aus.", GroupLight),
        new(Ids.TailWithDaytimeLights, "LSZ", "Rückleuchten mit Tagfahrlicht",
            "Beim Tagfahrlicht (Abblendlicht) leuchten auch die Rückleuchten.",
            0x05, 0x40, false, "Tagfahrlicht codieren, 'Motor starten' und das Heck in der 3D-Ansicht ansehen.", GroupLight),
        new(Ids.ComfortIndicator, "LSZ", "Komfortblinker / Tippblinken (3×)",
            "Kurzes Antippen des Blinkerhebels lässt den Blinker dreimal blinken.",
            0x06, 0x04, false, "Zündung ein, Blinker links/rechts antippen – drei Blinkzyklen.", GroupLight),
        new(Ids.ComfortIndicatorFive, "LSZ", "Tippblinken 5× statt 3×",
            "Verlängert den Komfortblinker auf fünf Blinkzyklen (nur zusammen mit dem Komfortblinker).",
            0x06, 0x08, false, "Komfortblinker und diesen Parameter codieren, Blinker antippen – fünf Blinkzyklen.", GroupLight),
        new(Ids.HomeLights, "LSZ", "Heimleuchten (Follow-me-home)",
            "Nach dem Abstellen und Abschließen leuchtet das Abblendlicht noch 30 Sekunden den Weg zur Haustür aus.",
            0x06, 0x10, false, "Lichtschalter auf 0, 'Abschließen' – das Abblendlicht bleibt 30 s an.", GroupLight),
        new(Ids.WelcomeLights, "LSZ", "Begrüßungslicht beim Entriegeln",
            "Beim Aufschließen gehen Standlichtringe, Schlusslicht und Nebelscheinwerfer für 20 Sekunden an.",
            0x06, 0x20, false, "Zündung aus, 'Aufschließen' – Ringe und Nebelscheinwerfer leuchten 20 s.", GroupLight),
        new(Ids.FogWithHighBeam, "LSZ", "Nebelscheinwerfer bleiben bei Fernlicht an",
            "Serienmäßig schalten die Nebelscheinwerfer beim Fernlicht ab; codiert bleiben sie an.",
            0x06, 0x40, false, OnlyBit, GroupLight, Simulated: false),
        new(Ids.ColdMonitoring, "LSZ", "Kaltüberwachung der Scheinwerfer",
            "Das LSZ prüft die Scheinwerferlampen auch im ausgeschalteten Zustand mit kurzen Prüfimpulsen. Ausschalten nur bei Nachrüst-LEDs sinnvoll.",
            0x07, 0x01, true, "Simulator: Abblendlicht links defekt einbauen – mit Kaltüberwachung meldet das LSZ den Fehler schon bei ausgeschaltetem Licht.", GroupLight),
        new(Ids.LedTailMonitoring, "LSZ", "Lampenüberwachung Rückleuchten für LED",
            "Passt die Lastüberwachung an LED-Rückleuchten an (keine Fehlermeldung 'Lampe defekt' nach dem Umbau).",
            0x07, 0x02, false, OnlyBit, GroupLight, Simulated: false),
        new(Ids.EmergencyBrakeFlash, "LSZ", "Bremslicht blinkt bei Gefahrenbremsung",
            "Bei sehr starker Verzögerung blinkt das Bremslicht (adaptives Bremslicht).",
            0x07, 0x04, false, OnlyBit, GroupLight, Simulated: false),
        .. LampMonitoring("RFS", "Rückfahrscheinwerfer", 0x01, "Rückwärtsgang einlegen",
            " Die BMW-Diagnosebeschreibung nennt am E46-LSZ keinen eigenen Ausgang für den Rückfahrscheinwerfer: Flackert er trotzdem weiter, LED, Masse und Rückfahrlichtschalter prüfen."),
        .. LampMonitoring("BL", "Bremslicht", 0x02, "losfahren und anhalten"),
        .. LampMonitoring("SL", "Stand- und Rücklicht", 0x04, "Standlicht einschalten"),
        .. LampMonitoring("KZL", "Kennzeichenbeleuchtung", 0x08, "Standlicht einschalten"),

        // ---------------- Kombi: Anzeige ----------------
        new(Ids.DigitalSpeed, "KOMBI", "Digitale Geschwindigkeit im Display",
            "Das Kombi zeigt die Geschwindigkeit zusätzlich digital im Display an.",
            0x09, 0x20, false, "Zündung ein, losfahren – im Kombi-Display erscheint z. B. '32 km/h'.", GroupDisplay),
        new(Ids.ConsumptionDisplay, "KOMBI", "Momentanverbrauch im Display",
            "Während der Fahrt zeigt das Display den Momentanverbrauch in l/100 km (wenn die digitale Geschwindigkeit aus ist).",
            0x09, 0x40, false, "Losfahren und auf 'Kombiinstrument' umschalten – im Display steht z. B. '6,4 l/100 km'.", GroupDisplay),
        new(Ids.WelcomeText, "KOMBI", "Begrüßung im Display bei Zündung ein",
            "Nach dem Einschalten der Zündung steht drei Sekunden 'Gute Fahrt' im Display.",
            0x09, 0x80, false, "'Zündung aus', dann 'Zündung ein' – im Display erscheint 'Gute Fahrt'.", GroupDisplay),
        new(Ids.OilTemperatureDisplay, "KOMBI", "Öltemperatur im Display",
            "Im Stand bei laufendem Motor zeigt das Display die Öltemperatur (wie im Kombi-Testmodus).",
            0x0A, 0x01, false, "'Motor starten', Fahrzeug steht – im Display steht z. B. 'Öl 78 °C'.", GroupDisplay),
        new(Ids.SeatbeltGong, "KOMBI", "Gurtwarnung (Gong)",
            "Warnton, solange der Fahrer nicht angeschnallt ist. Ab Werk aktiv.",
            0x0A, 0x02, true, OnlyBit, GroupDisplay, Simulated: false),
        new(Ids.SpeedWarning, "KOMBI", "Geschwindigkeitswarnung (Gong ab 120 km/h)",
            "Einmaliger Gong beim Überschreiten von 120 km/h.",
            0x0A, 0x04, false, OnlyBit, GroupDisplay, Simulated: false),
        new(Ids.ServiceOnStart, "KOMBI", "Serviceanzeige beim Start",
            "Restweg bis zum nächsten Service beim Einschalten der Zündung anzeigen. Ab Werk aktiv.",
            0x0A, 0x08, true, OnlyBit, GroupDisplay, Simulated: false),
        new(Ids.NeedleSweep, "KOMBI", "Zeigertest (Staging) bei Zündung ein",
            "Beim Einschalten der Zündung laufen Tacho- und Drehzahlnadel einmal bis zum Anschlag und zurück.",
            0x0A, 0x10, false, "'Zündung aus', dann 'Zündung ein' und auf das Kombiinstrument schauen – die Zeiger laufen einmal durch.", GroupDisplay),
        new(Ids.LapTimer, "KOMBI", "Rundenzeit-Anzeige (Laptimer)",
            "Schaltet den Menüpunkt für Rundenzeiten in der Multifunktionsanzeige frei.",
            0x0A, 0x20, false, OnlyBit, GroupDisplay, Simulated: false),

        // ---------------- IHKA: Klima ----------------
        new(Ids.SeatHeatingMemory, "IHKA", "Sitzheizungs-Memory",
            "Die zuletzt gewählte Sitzheizungsstufe wird beim nächsten Zündung-ein wieder eingeschaltet.",
            0x02, 0x01, false, "'Zündung aus', dann 'Zündung ein' – Ereignis IHKA: Sitzheizung Stufe 2 wieder an.", GroupClimate),
        new(Ids.AcMemory, "IHKA", "Klimakompressor-Memory",
            "Der Klimakompressor bleibt nach einem Neustart in der zuletzt gewählten Stellung (statt immer an).",
            0x02, 0x02, false, "'Zündung aus', dann 'Zündung ein' – Ereignis IHKA.", GroupClimate),
        new(Ids.RecirculationMemory, "IHKA", "Umluft-Memory",
            "Umluft bleibt nach dem Neustart eingeschaltet, wenn sie vorher an war.",
            0x02, 0x04, false, "'Zündung aus', dann 'Zündung ein' – Ereignis IHKA.", GroupClimate),
        new(Ids.ResidualHeat, "IHKA", "Restwärme ohne Zündung",
            "Die REST-Taste nutzt die Motorwärme bis zu 15 Minuten nach dem Abstellen.",
            0x02, 0x08, true, OnlyBit, GroupClimate, Simulated: false),
        new(Ids.AucDefault, "IHKA", "Automatische Umluft (AUC) ab Start",
            "Der Schadstoffsensor schaltet ab Zündung-ein automatisch auf Umluft.",
            0x02, 0x10, false, OnlyBit, GroupClimate, Simulated: false),

        // ---------------- PDC: Einparkhilfe ----------------
        new(Ids.PdcAuto, "PDC", "PDC beim Rückwärtsgang automatisch an",
            "Die Einparkhilfe startet beim Einlegen des Rückwärtsgangs. Ab Werk aktiv.",
            0x02, 0x01, true, OnlyBit, GroupParking, Simulated: false),
        new(Ids.PdcFront, "PDC", "PDC vorne beim Anfahren wieder aktiv",
            "Nach dem Rangieren bleibt die vordere Einparkhilfe bis 15 km/h aktiv.",
            0x02, 0x02, false, OnlyBit, GroupParking, Simulated: false),
        new(Ids.PdcLoud, "PDC", "Lauterer Warnton",
            "Erhöht die Lautstärke des PDC-Warntons.",
            0x02, 0x04, false, OnlyBit, GroupParking, Simulated: false),
        new(Ids.PdcTrailer, "PDC", "PDC hinten aus bei Anhängerbetrieb",
            "Mit Anhänger schweigt die hintere Einparkhilfe. Ab Werk aktiv.",
            0x02, 0x08, true, OnlyBit, GroupParking, Simulated: false),
        new(Ids.PdcAudioMute, "PDC", "Radio leiser bei PDC-Warnung",
            "Senkt die Audio-Lautstärke, solange die Einparkhilfe warnt.",
            0x02, 0x10, false, OnlyBit, GroupParking, Simulated: false),
    ];

    /// <summary>Kennung der Lampenüberwachung wie in NCS Expert, z. B. <c>KALTUEBERWACHUNG_RFS</c>.</summary>
    public static string MonitoringId(bool warm, string lamp) => $"{(warm ? "WARM" : "KALT")}UEBERWACHUNG_{lamp}";

    /// <summary>Schalter der LED-Nachrüstung (Kalt- und Warmüberwachung je Leuchte).</summary>
    public static bool IsLampMonitoring(CodingParameter parameter)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        return parameter.Category == GroupLed;
    }

    private static CodingParameter[] LampMonitoring(string lamp, string name, byte mask, string switchOn, string note = "") =>
    [
        new(MonitoringId(false, lamp), "LSZ", $"Kaltüberwachung {name}",
            $"Das LSZ prüft die ausgeschaltete Lampe mit kurzen Stromstößen, LEDs blitzen dabei auf. Aus: kein Aufblitzen mehr, aber auch keine Warnung bei Ausfall.{note}",
            0x08, mask, true, $"„LED-Rückleuchten nachgerüstet“ einschalten und das Heck ansehen: {name} blitzt im ausgeschalteten Zustand auf, bis der Schalter aus ist.", GroupLed),
        new(MonitoringId(true, lamp), "LSZ", $"Warmüberwachung {name}",
            $"Das LSZ misst die eingeschaltete Lampe mit kurzen Unterbrechungen, LEDs flackern dabei. Aus: ruhiges Licht, aber keine Warnung bei Ausfall.{note}",
            0x08, (byte)(mask << 4), true, $"„LED-Rückleuchten nachgerüstet“ einschalten, {switchOn} und das Heck ansehen: {name} flackert, bis der Schalter aus ist.", GroupLed),
    ];

    public static IEnumerable<CodingParameter> ForEcu(string ecuId) => All.Where(p => p.EcuId == ecuId);

    /// <summary>Parameter eines Steuergeräts mit den Begriffen des Fahrzeugs (VAG: Coming Home statt Heimleuchten, Bordnetz statt LSZ …).</summary>
    public static IEnumerable<CodingParameter> ForEcu(string ecuId, VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var parameters = ForEcu(ecuId).Where(p => IsAvailable(p.Id, vehicle));
        return vehicle.IsVag ? parameters.Select(VagWording) : parameters;
    }

    /// <summary>
    /// Gibt es die Funktion in dieser Baureihe? Richtet sich nach Elektronikgeneration und Bauzeit; die
    /// Ausstattung des einzelnen Fahrzeugs (Regensensor, PDC vorne, Klappspiegel …) kommt noch dazu.
    /// </summary>
    public static bool IsAvailable(string id, VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        var generation = vehicle.Generation;
        var early = generation.Id is "e36" or "corrado" or "golf4" or "bora" or "a38l" or "leon1m";
        var bmwModern = generation.Family == VehicleFamily.F0x;
        var vagModern = generation.LightModule == "BCM" || generation.Id is "golf6" or "scirocco3" or "cc" or "passatb7";
        if (IsLampMonitoring(Get(id)))
        {
            return generation.LightModule == "LSZ";
        }

        return id switch
        {
            // Beim LSZ übernehmen das die einzelnen Schalter der LED-Nachrüstung.
            Ids.LedTailMonitoring => !early && generation.LightModule != "LSZ",
            Ids.NeedleSweep => vehicle.IsVag && generation.Id != "corrado" && generation.Family == VehicleFamily.Pq35,
            Ids.LapTimer => vehicle.IsVag && generation.LightModule == "BCM",
            Ids.TearWipe or Ids.RainClosing => vehicle.IsVag && !early,
            Ids.StartStopMemory => bmwModern || vagModern,
            Ids.MirrorDip => bmwModern || (vehicle.IsVag && !early),

            // Frühe Elektronik ohne Displayfunktionen, Lampenüberwachung für LED und Lichtinszenierung.
            Ids.DigitalSpeed or Ids.ConsumptionDisplay or Ids.WelcomeText or Ids.OilTemperatureDisplay or Ids.SpeedWarning
                => !early || (generation.Id != "e36" && generation.Id != "corrado" && id == Ids.ConsumptionDisplay),
            Ids.WelcomeLights or Ids.HomeLights or Ids.EmergencyBrakeFlash or Ids.ComfortIndicatorFive
                or Ids.ParkingDaytimeLights or Ids.TailWithDaytimeLights => !early,
            Ids.PdcFront or Ids.PdcAudioMute or Ids.PdcTrailer => !early,
            Ids.AucDefault or Ids.ResidualHeat => generation.Id != "corrado",
            _ => true,
        };
    }

    /// <summary>Alle Codierfunktionen eines Fahrzeugs.</summary>
    public static IEnumerable<CodingParameter> For(VehicleSpec vehicle) =>
        All.Select(p => p.EcuId).Distinct().SelectMany(ecu => ForEcu(ecu, vehicle));

    private static readonly (string Bmw, string Vag)[] VagTerms =
    [
        ("US-Standlicht / Angel Eyes als Tagfahrlicht", "Standlicht als Tagfahrlicht (US-Codierung)"),
        ("Standlichtringe (Angel Eyes)", "Standlicht"),
        ("gehen Standlichtringe, Schlusslicht", "gehen Standlicht, Schlusslicht"),
        ("die Ringe leuchten", "das Standlicht leuchtet"),
        ("Ringe und Nebelscheinwerfer", "Standlicht und Nebelscheinwerfer"),
        ("Heimleuchten (Follow-me-home)", "Coming Home"),
        ("Begrüßungslicht beim Entriegeln", "Leaving Home (Begrüßungslicht beim Entriegeln)"),
        ("Das LSZ prüft", "Das Bordnetz-Steuergerät prüft"),
        ("meldet das LSZ", "meldet das Bordnetz-Steuergerät"),
        ("Ereignis GM5", "Ereignis Komfortsteuergerät"),
        ("Ereignis IHKA", "Ereignis Climatronic"),
        ("(wie im Kombi-Testmodus)", "(Anzeige im Schalttafeleinsatz)"),
        ("Automatische Umluft (AUC)", "Automatische Umluft (Luftgütesensor)"),
    ];

    private static CodingParameter VagWording(CodingParameter parameter)
    {
        static string T(string text) => VagTerms.Aggregate(text, (t, term) => t.Replace(term.Bmw, term.Vag, StringComparison.Ordinal));
        return parameter with { Name = T(parameter.Name), Description = T(parameter.Description), HowToTest = T(parameter.HowToTest) };
    }

    public static CodingParameter Get(string id) =>
        All.FirstOrDefault(p => p.Id == id) ?? throw new KeyNotFoundException($"Codierparameter '{id}' unbekannt.");

    public static bool HasCoding(string ecuId) => All.Any(p => p.EcuId == ecuId);

    /// <summary>Codierung ab Werk (EU-Ausstattung) für das simulierte Steuergerät.</summary>
    public static CodingImage FactoryImage(string ecuId)
    {
        var data = new byte[ImageLength];
        data[0] = 0x01; // Format des Simulator-Codierbereichs
        var seed = ecuId.Aggregate(0x5A, (acc, c) => (acc * 31) + c);
        for (var i = 1; i < ImageLength; i++)
        {
            // Füllbytes, die "anderen" (nicht abgebildeten) Codierungen entsprechen – müssen erhalten bleiben.
            data[i] = (byte)((seed >> (i % 8)) ^ (i * 0x1D));
        }

        foreach (var p in ForEcu(ecuId))
        {
            data[p.Offset] = p.FactoryDefault ? (byte)(data[p.Offset] | p.Mask) : (byte)(data[p.Offset] & ~p.Mask);
        }

        return new CodingImage(ecuId, data);
    }

    public static byte[] ReadRequest() => [ReadCommand, 0x00, ImageLength];

    public static byte[] WriteRequest(CodingImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Data.Length != ImageLength)
        {
            throw new ArgumentException($"Codierbereich muss {ImageLength} Byte lang sein.", nameof(image));
        }

        return [WriteCommand, 0x00, .. image.Data];
    }
}
