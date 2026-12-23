using TrackCore.Core.Transport;

namespace TrackCore.Core.Profiles;

public enum EcuProtocol
{
    /// <summary>BMW DS2: [Adresse][Länge][Daten…][XOR]. Karosserie-Steuergeräte im E46.</summary>
    Ds2,

    /// <summary>KWP2000 (ISO 14230) über K-Line, BMW-Variante. Annahme für die DDE 5.0.</summary>
    Kwp2000,
}

/// <summary>Rohdatentyp eines Messwerts im Antwortblock.</summary>
public enum RawType
{
    U8,
    S8,
    U16BE,
    U16LE,
    S16BE,
    S16LE,
    U32BE,
    U32LE,

    /// <summary>VAG-Messwertblock: Formelnummer, a, b (<see cref="VagFormula"/>).</summary>
    Vag,
}

public enum IdentEncoding
{
    /// <summary>ASCII-Text.</summary>
    Ascii,

    /// <summary>BCD-Ziffern (zwei pro Byte).</summary>
    Bcd,

    /// <summary>Rohbytes als Hex.</summary>
    Hex,

    /// <summary>Vorzeichenlose Ganzzahl (Big Endian) als Dezimalzahl.</summary>
    UInt,
}

/// <summary>Ein Feld in der Identifikationsantwort eines Steuergeräts.</summary>
public sealed record IdentField(string Name, int Offset, int Length, IdentEncoding Encoding);

/// <summary>Wie die Identifikation eines Steuergeräts gelesen und zerlegt wird.</summary>
public sealed record IdentDefinition(byte[] Request, int EchoLength, int ResponseLength, IReadOnlyList<IdentField> Fields);

/// <summary>
/// Ein Datenblock, der mit einer Anfrage gelesen wird und mehrere Messwerte enthält.
/// <see cref="ResponseLength"/> ist die Länge der Nutzdaten nach dem positiven Antwort-Präfix.
/// <see cref="SimulatorOnly"/>: Block gibt es nur im Simulator (Modellgrößen wie Abgastemperatur,
/// Drehmoment, Ruß). Am echten Fahrzeug wird er nie abgefragt.
/// </summary>
public sealed record DataBlockDefinition(string Id, byte[] Request, int EchoLength, int ResponseLength, bool Verified, bool SimulatorOnly = false);

/// <summary>Wie Fehlercodes in der Antwort eines Steuergeräts stehen.</summary>
public enum DtcFormat
{
    /// <summary>KWP2000: je Eintrag 2 Byte Code (SAE J2012) + 1 Byte Status.</summary>
    Sae2Status,

    /// <summary>DS2: je Eintrag 1 Byte Code + 1 Byte Status + 1 Byte Häufigkeit.</summary>
    Byte1StatusCount,

    /// <summary>BMW D-CAN (KWP2000): 2 Byte BMW-Code (hexadezimal) + 1 Byte Status.</summary>
    BmwHex2,

    /// <summary>BMW F/G (UDS): 3 Byte BMW-Code (hexadezimal) + 1 Byte UDS-Status.</summary>
    BmwUds,

    /// <summary>VAG Motor/Getriebe (KWP1281, TP2.0): 2 Byte VAG-Nummer (16384 + P-Code) oder SAE-Code + Status.</summary>
    VagEngine,

    /// <summary>VAG übrige Steuergeräte (KWP1281, TP2.0): fünfstellige VAG-Nummer + Status.</summary>
    VagBody,

    /// <summary>VAG UDS: 2 Byte SAE-Code + 1 Byte Fehlerart + 1 Byte UDS-Status.</summary>
    VagUds,
}

/// <summary>Fehlerspeicher-Zugriff eines Steuergeräts (Anfragen sind Annahmen, solange <see cref="Verified"/> false ist).</summary>
public sealed record FaultMemoryDefinition(
    byte[] ReadRequest,
    byte[] ClearRequest,
    byte[]? EnvironmentRequest,
    DtcFormat Format,
    bool Verified);

/// <summary>
/// Ein gespeicherter Fahrzeugwert in einem Steuergerät (Kilometerstand, Fahrgestellnummer), der für den
/// Gebrauchtwagen-Check gelesen wird. Wie alle Adressen ist die Anfrage eine Annahme, solange
/// <see cref="Verified"/> false ist.
/// </summary>
/// <param name="Request">Anfrage (nur lesende Dienste).</param>
/// <param name="EchoLength">Wie viele Anfrage-Parameter die Antwort wiederholt.</param>
/// <param name="ResponseLength">Nutzdatenlänge der Antwort.</param>
/// <param name="Offset">Position des Werts in den Nutzdaten.</param>
/// <param name="Length">Länge in Byte (FIN: ASCII-Zeichen).</param>
/// <param name="Type">Rohdatentyp (Kilometerstand).</param>
/// <param name="Factor">Umrechnung Rohwert → km.</param>
/// <param name="Verified">Am echten Fahrzeug bestätigt.</param>
public sealed record EcuRecordDefinition(
    byte[] Request,
    int EchoLength,
    int ResponseLength,
    int Offset,
    int Length,
    RawType Type,
    double Factor,
    bool Verified);

/// <summary>Ein Steuergerät im Fahrzeug.</summary>
public sealed record EcuDefinition
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    /// <summary>Kurzbezeichnung, wie sie in Diagnosetools steht (z. B. „JBE“, „FRM2“, „CAS3“).</summary>
    public string ShortName { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public required EcuProtocol Protocol { get; init; }

    public required byte Address { get; init; }

    /// <summary>Tester-Adresse (nur KWP2000, üblich 0xF1).</summary>
    public byte TesterAddress { get; init; } = 0xF1;

    public required string LineId { get; init; }

    /// <summary>Optional: Diagnosesitzung, die nach StartCommunication geöffnet wird (z. B. 0x81).</summary>
    public byte? DiagnosticSession { get; init; }

    /// <summary>True, wenn Adresse/Protokoll am echten Fahrzeug bestätigt wurden.</summary>
    public bool Verified { get; init; }

    public string? Source { get; init; }

    public required IdentDefinition Ident { get; init; }

    public IReadOnlyList<DataBlockDefinition> Blocks { get; init; } = [];

    /// <summary>Fehlerspeicher (null = nicht definiert).</summary>
    public FaultMemoryDefinition? Faults { get; init; }

    /// <summary>Gespeicherter Kilometerstand (null = speichert keinen).</summary>
    public EcuRecordDefinition? Odometer { get; init; }

    /// <summary>Gespeicherte Fahrgestellnummer (null = speichert keine).</summary>
    public EcuRecordDefinition? Vin { get; init; }

    /// <summary>Anzeigename kurz: <see cref="ShortName"/> oder die Kennung.</summary>
    public string Label => string.IsNullOrEmpty(ShortName) ? Id : ShortName;

    public DataBlockDefinition? FindBlock(string blockId) =>
        Blocks.FirstOrDefault(b => string.Equals(b.Id, blockId, StringComparison.Ordinal));
}

/// <summary>Ein Live-Messwert: wo er steht und wie er umgerechnet wird.</summary>
public sealed record MeasurementDefinition
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public string Group { get; init; } = "Allgemein";

    /// <summary>Diagramm, in dem der Wert erscheint (null = nur Kachel).</summary>
    public string? Chart { get; init; }

    public required string Unit { get; init; }

    public required string EcuId { get; init; }

    public required string BlockId { get; init; }

    public required int Offset { get; init; }

    public required RawType Type { get; init; }

    /// <summary>Physikalischer Wert = Rohwert × Factor + Add.</summary>
    public double Factor { get; init; } = 1.0;

    public double Add { get; init; }

    /// <summary>VAG-Messwertformel (nur bei <see cref="RawType.Vag"/>).</summary>
    public int Formula { get; init; }

    public int Decimals { get; init; }

    /// <summary>Plausibler Anzeigebereich (für Diagrammachsen und Warnungen).</summary>
    public double Min { get; init; }

    public double Max { get; init; } = 100;

    /// <summary>True, wenn Position und Umrechnung am echten Fahrzeug bestätigt wurden.</summary>
    public bool Verified { get; init; }

    /// <summary>Signalname im Simulator.</summary>
    public string? SimSignal { get; init; }

    /// <summary>Nur im Simulator vorhanden (Block ist <see cref="DataBlockDefinition.SimulatorOnly"/>).</summary>
    public bool SimulatorOnly { get; init; }

    public string Label => string.IsNullOrEmpty(Unit) ? Name : $"{Name} [{Unit}]";
}

/// <summary>Benanntes Diagramm in der Live-Daten-Ansicht.</summary>
public sealed record ChartDefinition(string Id, string Title, string Unit);

/// <summary>Alles, was die App über ein Fahrzeug wissen muss. Wird aus JSON geladen.</summary>
public sealed class VehicleProfile
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public string Description { get; init; } = string.Empty;

    public string Disclaimer { get; init; } = string.Empty;

    /// <summary>
    /// Leitung, wenn das Profil zu einem echten Fahrzeug gehört (<see cref="LiveProfiles"/>). null = Simulator-Profil.
    /// </summary>
    public TrackCore.Core.Vehicles.LiveLink? Link { get; init; }

    public required IReadOnlyDictionary<string, LineSettings> Lines { get; init; }

    public required IReadOnlyList<EcuDefinition> Ecus { get; init; }

    public required IReadOnlyList<MeasurementDefinition> Measurements { get; init; }

    public IReadOnlyList<ChartDefinition> Charts { get; init; } = [];

    public EcuDefinition GetEcu(string ecuId) =>
        Ecus.FirstOrDefault(e => string.Equals(e.Id, ecuId, StringComparison.Ordinal))
        ?? throw new KeyNotFoundException($"Steuergerät '{ecuId}' ist im Profil nicht definiert.");

    public LineSettings GetLine(EcuDefinition ecu)
    {
        ArgumentNullException.ThrowIfNull(ecu);
        return Lines.TryGetValue(ecu.LineId, out var line)
            ? line
            : throw new KeyNotFoundException($"Leitung '{ecu.LineId}' ist im Profil nicht definiert.");
    }

    public DataBlockDefinition GetBlock(MeasurementDefinition measurement)
    {
        ArgumentNullException.ThrowIfNull(measurement);
        return GetEcu(measurement.EcuId).FindBlock(measurement.BlockId)
               ?? throw new KeyNotFoundException(
                   $"Block '{measurement.BlockId}' fehlt in Steuergerät '{measurement.EcuId}'.");
    }

    public MeasurementDefinition GetMeasurement(string id) =>
        Measurements.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException($"Messwert '{id}' ist im Profil nicht definiert.");

    public IEnumerable<MeasurementDefinition> MeasurementsInBlock(string ecuId, string blockId) =>
        Measurements.Where(m => m.EcuId == ecuId && m.BlockId == blockId);
}
