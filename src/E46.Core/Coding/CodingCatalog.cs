using System.Security.Cryptography;

namespace E46.Core.Coding;

/// <summary>Ein ein-/ausschaltbarer Codierparameter (ein Bit im Codierbereich eines Steuergeräts).</summary>
public sealed record CodingParameter(
    string Id,
    string EcuId,
    string Name,
    string Description,
    int Offset,
    byte Mask,
    bool FactoryDefault,
    string HowToTest);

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
/// Codierparameter für GM5, LSZ und Kombi.
/// <para>
/// WICHTIG: Das Byte-/Bit-Layout und die DS2-Kommandos 0x08 (lesen) / 0x09 (schreiben) sind ein
/// <b>Modell des Simulators</b>. Echte E46-Steuergeräte werden über codierindexabhängige Datensätze
/// codiert; diese sind hier nicht hinterlegt. Deshalb erlaubt der Bus Codieren nur im Simulator
/// (siehe <c>RequestPolicy.SimulatedCoding</c>).
/// </para>
/// </summary>
public static class CodingCatalog
{
    public const int ImageLength = 16;
    public const byte ReadCommand = 0x08;
    public const byte WriteCommand = 0x09;

    public static class Ids
    {
        public const string AutoLock = "VERRIEGELN_ANFAHREN";
        public const string AutoUnlockKey = "ENTRIEGELN_SCHLUESSEL_AB";
        public const string FlashOnLock = "QUITTIERUNG_VERRIEGELN";
        public const string FlashOnUnlock = "QUITTIERUNG_ENTRIEGELN";
        public const string UsDaytimeLights = "US_TAGFAHRLICHT";
        public const string ComfortIndicator = "KOMFORTBLINKER";
        public const string ColdMonitoring = "KALTUEBERWACHUNG";
        public const string DigitalSpeed = "DIGITALTACHO";
    }

    public static IReadOnlyList<CodingParameter> All { get; } =
    [
        new(Ids.AutoLock, "GM5", "Verriegeln beim Anfahren",
            "Zentralverriegelung schließt automatisch, sobald das Fahrzeug schneller als 15 km/h fährt.",
            0x02, 0x01, false, "Zündung ein, Motor starten, 'Losfahren (> 15 km/h)' – die Schlösser müssen zufallen."),
        new(Ids.AutoUnlockKey, "GM5", "Entriegeln beim Zündung aus",
            "Nach automatischem Verriegeln öffnet die ZV wieder, sobald die Zündung ausgeschaltet wird.",
            0x02, 0x02, false, "Nach dem automatischen Verriegeln anhalten und 'Zündung aus' drücken."),
        new(Ids.FlashOnLock, "GM5", "Blinkerquittierung beim Verriegeln",
            "Beim Abschließen mit der Fernbedienung blinken alle Blinker einmal.",
            0x03, 0x01, false, "Zündung aus, 'Abschließen' – alle Blinker leuchten einmal auf."),
        new(Ids.FlashOnUnlock, "GM5", "Blinkerquittierung beim Entriegeln",
            "Beim Aufschließen mit der Fernbedienung blinken alle Blinker zweimal.",
            0x03, 0x02, false, "'Aufschließen' – alle Blinker leuchten zweimal auf."),
        new(Ids.UsDaytimeLights, "LSZ", "US-Tagfahrlicht (Abblendlicht)",
            "Bei laufendem Motor und Lichtschalter auf 0 leuchtet das Abblendlicht als Tagfahrlicht.",
            0x05, 0x10, false, "Lichtschalter auf 0, 'Motor starten' – beide Abblendlichter gehen an."),
        new(Ids.ComfortIndicator, "LSZ", "Komfortblinker (3× blinken)",
            "Kurzes Antippen des Blinkerhebels lässt den Blinker dreimal blinken.",
            0x06, 0x04, false, "Zündung ein, Blinker links/rechts antippen – drei Blinkzyklen."),
        new(Ids.ColdMonitoring, "LSZ", "Kaltüberwachung der Lampen",
            "Das LSZ prüft die Lampen auch im ausgeschalteten Zustand mit kurzen Prüfimpulsen. Ausschalten nur bei Nachrüst-LEDs sinnvoll.",
            0x07, 0x01, true, "Simulator: Abblendlicht links defekt einbauen – mit Kaltüberwachung meldet das LSZ den Fehler schon bei ausgeschaltetem Licht."),
        new(Ids.DigitalSpeed, "KOMBI", "Digitale Geschwindigkeit im Display",
            "Das Kombi zeigt die Geschwindigkeit zusätzlich digital im Display an.",
            0x09, 0x20, false, "Zündung ein, losfahren – im Kombi-Display erscheint z. B. '32 km/h'."),
    ];

    public static IEnumerable<CodingParameter> ForEcu(string ecuId) => All.Where(p => p.EcuId == ecuId);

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
