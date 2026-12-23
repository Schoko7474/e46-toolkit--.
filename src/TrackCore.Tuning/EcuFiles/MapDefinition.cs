using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace TrackCore.Tuning.EcuFiles;

/// <summary>Wofür ein Kennfeld im Motorschutz-Check zählt.</summary>
public enum MapRole
{
    Other,
    Boost,
    Rail,
    Limiter,

    /// <summary>Fahrerwunsch: Pedalstellung und Drehzahl → angefordertes Drehmoment.</summary>
    DriverWish,

    /// <summary>Obergrenze für den Ladedruck-Sollwert (z. B. über dem Luftdruck). Ein Schutz, kein Sollwert.</summary>
    BoostCap,
}

public enum CellType
{
    U8,
    S8,
    U16,
    S16,
    U32,
    S32,
    F32,
}

/// <summary>Bekanntes Kennfeld aus einer Definitionsdatei des Benutzers.</summary>
/// <param name="Convert">Umrechnung Rohwert → Einheit (null: Formel nicht lesbar, der Wert wird nicht bewertet).</param>
/// <param name="Suspected">Adresse nur am Aufbau erkannt oder in der Liste als „vermutet“ geführt.</param>
public sealed record MapDefinition(
    string Name,
    MapRole Role,
    int Address,
    int Rows,
    int Columns,
    CellType Type,
    bool BigEndian,
    string Unit,
    Func<double, double>? Convert,
    bool Suspected = false)
{
    public int Cells => Rows * Columns;

    public int CellSize => Type switch
    {
        CellType.U8 or CellType.S8 => 1,
        CellType.U16 or CellType.S16 => 2,
        _ => 4,
    };

    public int End => Address + (Cells * CellSize);

    /// <summary>Größter Wert, den eine Zelle speichern kann (null bei Gleitkomma).</summary>
    public double? RawMaximum => Type switch
    {
        CellType.U8 => byte.MaxValue,
        CellType.S8 => sbyte.MaxValue,
        CellType.U16 => ushort.MaxValue,
        CellType.S16 => short.MaxValue,
        CellType.U32 => uint.MaxValue,
        CellType.S32 => int.MaxValue,
        _ => null,
    };

    public bool FitsInto(int size) => Address >= 0 && Cells > 0 && (long)Address + ((long)Cells * CellSize) <= size;

    /// <summary>Rohwerte (null, wenn das Kennfeld hinter das Dateiende reicht).</summary>
    public double[]? ReadRaw(ReadOnlySpan<byte> file)
    {
        if (!FitsInto(file.Length))
        {
            return null;
        }

        var values = new double[Cells];
        for (var i = 0; i < values.Length; i++)
        {
            var cell = file.Slice(Address + (i * CellSize), CellSize);
            values[i] = Type switch
            {
                CellType.U8 => cell[0],
                CellType.S8 => (sbyte)cell[0],
                CellType.U16 => BigEndian ? BinaryPrimitives.ReadUInt16BigEndian(cell) : BinaryPrimitives.ReadUInt16LittleEndian(cell),
                CellType.S16 => BigEndian ? BinaryPrimitives.ReadInt16BigEndian(cell) : BinaryPrimitives.ReadInt16LittleEndian(cell),
                CellType.U32 => BigEndian ? BinaryPrimitives.ReadUInt32BigEndian(cell) : BinaryPrimitives.ReadUInt32LittleEndian(cell),
                CellType.S32 => BigEndian ? BinaryPrimitives.ReadInt32BigEndian(cell) : BinaryPrimitives.ReadInt32LittleEndian(cell),
                _ => BigEndian ? BinaryPrimitives.ReadSingleBigEndian(cell) : BinaryPrimitives.ReadSingleLittleEndian(cell),
            };
        }

        return values;
    }

    /// <summary>Umgerechnete Werte (null: außerhalb der Datei oder keine Umrechnung).</summary>
    public double[]? Read(ReadOnlySpan<byte> file) =>
        Convert is { } convert && ReadRaw(file) is { } raw ? [.. raw.Select(convert)] : null;
}

/// <summary>Geladene Definitionsdatei.</summary>
public sealed record MapDefinitionSet(string Source, IReadOnlyList<MapDefinition> Maps, int Skipped)
{
    /// <summary>Kennfelder ohne Adresse, die erst im Original gesucht werden (<see cref="MapSearch"/>).</summary>
    public IReadOnlyList<MapPattern> Patterns { get; init; } = [];

    /// <summary>Nach der Suche: Muster ohne brauchbaren Treffer, mit Begründung.</summary>
    public IReadOnlyList<PatternMiss> Misses { get; init; } = [];
}

/// <summary>
/// Liest Kennfeld-Adressen, die der Benutzer mitbringt: TunerPro-Definitionen (<c>.xdf</c>) oder eine einfache
/// <c>.csv</c>. Feste Adressen für echte Steuergeräte liefert TrackCore nicht mit, weil keine bestätigt sind;
/// die mitgelieferte Vorlage (<see cref="EcuTemplates"/>) beschreibt nur den Aufbau der gesuchten Kennfelder.
/// </summary>
public static partial class MapDefinitionReader
{
    public const string CsvHeader = "name;art;adresse;zeilen;spalten;typ;faktor;offset;einheit";

    /// <summary>Zusätzliche Spalten der Vorlage (freiwillig).</summary>
    public const string CsvExtraHeader = "stand;spitze;tiefster;drehzahl_bis;achse2_bis";

    /// <summary>Eintrag in der Spalte „adresse“: Das Kennfeld wird am Aufbau gesucht.</summary>
    public const string SearchAddress = "suche";

    private const int MaxCells = 0x10000;

    /// <exception cref="FormatException">Datei ist keine lesbare Definition (Text ist für den Benutzer gedacht).</exception>
    public static MapDefinitionSet Read(string content, string fileName)
    {
        ArgumentNullException.ThrowIfNull(content);
        return content.TrimStart('\uFEFF', ' ', '\r', '\n', '\t').StartsWith('<') ? ReadXdf(content, fileName) : ReadCsv(content, fileName);
    }

    /// <summary>Zuordnung über übliche Bezeichnungen (deutsch, englisch, Bosch-Kürzel).</summary>
    internal static MapRole RoleOf(string name)
    {
        // Drücke zuerst: Ein „Ladedruckbegrenzer“ wird als Druck bewertet, erst danach zählen die übrigen Begrenzer.
        if (BoostPattern().IsMatch(name))
        {
            return MapRole.Boost;
        }

        if (RailPattern().IsMatch(name))
        {
            return MapRole.Rail;
        }

        if (WishPattern().IsMatch(name))
        {
            return MapRole.DriverWish;
        }

        return LimiterPattern().IsMatch(name) ? MapRole.Limiter : MapRole.Other;
    }

    private static MapDefinitionSet ReadCsv(string content, string fileName)
    {
        var lines = content.TrimStart('\uFEFF').Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').ToList();
        var header = lines.Count == 0 ? string.Empty : lines[0].Replace(" ", string.Empty, StringComparison.Ordinal).TrimEnd(';');
        if (!header.Equals(CsvHeader, StringComparison.OrdinalIgnoreCase) && !header.Equals($"{CsvHeader};{CsvExtraHeader}", StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatException($"„{fileName}“ ist keine Kennfeld-Liste. Erste Zeile muss lauten: {CsvHeader}");
        }

        var maps = new List<MapDefinition>();
        var patterns = new List<MapPattern>();
        for (var i = 1; i < lines.Count; i++)
        {
            var f = lines[i].Split(';').Select(c => c.Trim()).ToArray();
            if (f.Length >= 9 && f[2].Equals(SearchAddress, StringComparison.OrdinalIgnoreCase))
            {
                patterns.Add(Pattern(f) ?? throw new FormatException(
                    $"„{fileName}“, Eintrag {i}: „{lines[i]}“ ist nicht lesbar. Beispiel: Ladedruck-Soll;ladedruck;suche;8..20;8..20;u16be;1;0;hPa;vermutet;1700..2900;700..1500;3800..6500;2500..12000"));
                continue;
            }

            if (f.Length < 9 || Address(f[2]) is not { } address || !int.TryParse(f[3], out var rows) || !int.TryParse(f[4], out var columns) ||
                rows < 1 || columns < 1 || (long)rows * columns > MaxCells || CellTypeOf(f[5]) is not var (type, bigEndian) || Number(f[6]) is not { } factor || Number(f[7]) is not { } offset)
            {
                throw new FormatException($"„{fileName}“, Eintrag {i}: „{lines[i]}“ ist nicht lesbar. Beispiel: Ladedruck-Soll;ladedruck;0x1A2B4;16;16;u16be;1;0;hPa");
            }

            var suspected = f.Length > 9 && f[9].StartsWith("vermutet", StringComparison.OrdinalIgnoreCase);
            maps.Add(new MapDefinition(f[0], RoleOf(f[1], f[0]), address, rows, columns, type, bigEndian, f[8], x => (x * factor) + offset, suspected));
        }

        return new MapDefinitionSet(fileName, maps, 0) { Patterns = patterns };
    }

    private static MapRole RoleOf(string kind, string name) => kind.ToLowerInvariant() switch
    {
        "ladedruck" => MapRole.Boost,
        "ladedruckgrenze" => MapRole.BoostCap,
        "raildruck" => MapRole.Rail,
        "begrenzer" => MapRole.Limiter,
        "fahrerwunsch" => MapRole.DriverWish,
        "" => RoleOf(name),
        _ => MapRole.Other,
    };

    /// <summary>Gesuchtes Kennfeld: Zeilen und Spalten als Bereich, dazu die Merkmale in den Zusatzspalten.</summary>
    private static MapPattern? Pattern(string[] f)
    {
        if (f.Length < 13 || Range(f[3]) is not { } rows || Range(f[4]) is not { } columns || CellTypeOf(f[5]) is not var (type, bigEndian) || type is not (CellType.U16 or CellType.S16) ||
            Number(f[6]) is not { } factor || factor <= 0 || Number(f[7]) is not { } offset ||
            Range(f[10]) is not { } peak || Range(f[11]) is not { } lowest || Range(f[12]) is not { } rpm ||
            rows.From < 1 || columns.From < 2 || rows.To > MapSearch.MaxAxis || columns.To > MapSearch.MaxAxis)
        {
            return null;
        }

        var second = f.Length > 13 && f[13].Length > 0 ? Range(f[13]) : null;
        return second is null && rows.To > 1
            ? null
            : new MapPattern(f[0], RoleOf(f[1], f[0]), rows, columns, type, bigEndian, factor, offset, f[8], peak, lowest, rpm, second);
    }

    /// <summary>„8..20“ oder eine einzelne Zahl.</summary>
    private static ValueRange? Range(string text)
    {
        var parts = text.Split("..");
        return parts.Length is 1 or 2 && Number(parts[0]) is { } from && Number(parts[^1]) is { } to && from <= to ? new ValueRange(from, to) : null;
    }

    private static MapDefinitionSet ReadXdf(string content, string fileName)
    {
        XElement root;
        try
        {
            using var reader = XmlReader.Create(new StringReader(content), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            root = XDocument.Load(reader).Root!;
        }
        catch (XmlException ex)
        {
            throw new FormatException($"„{fileName}“ ist keine lesbare XDF-Datei: {ex.Message}", ex);
        }

        if (root.Name.LocalName != "XDFFORMAT")
        {
            throw new FormatException($"„{fileName}“ ist keine TunerPro-Definition (XDFFORMAT fehlt).");
        }

        var header = root.Element("XDFHEADER");
        var defaults = header?.Element("DEFAULTS");
        var baseOffset = header?.Element("BASEOFFSET");
        var shift = Address(baseOffset?.Attribute("offset")?.Value ?? "0") ?? 0;
        if (baseOffset?.Attribute("subtract")?.Value == "1")
        {
            shift = -shift;
        }

        var maps = new List<MapDefinition>();
        var skipped = 0;
        foreach (var element in root.Elements())
        {
            var data = element.Name.LocalName switch
            {
                "XDFTABLE" => element.Elements("XDFAXIS").FirstOrDefault(a => a.Attribute("id")?.Value == "z"),
                "XDFCONSTANT" => element,
                _ => null,
            };
            if (data is null)
            {
                continue;
            }

            if (Create(element.Element("title")?.Value.Trim() ?? "ohne Namen", data, defaults, shift) is { } map)
            {
                maps.Add(map);
            }
            else
            {
                skipped++;
            }
        }

        return new MapDefinitionSet(fileName, maps, skipped);
    }

    private static MapDefinition? Create(string name, XElement data, XElement? defaults, int shift)
    {
        var embedded = data.Element("EMBEDDEDDATA");
        if (embedded?.Attribute("mmedaddress")?.Value is not { } addressText || Address(addressText) is not { } address)
        {
            return null;
        }

        int Attribute(string key, int fallback) => embedded.Attribute(key)?.Value is { } text && Address(text) is { } value ? value : fallback;
        bool Default(string key) => defaults?.Attribute(key)?.Value == "1";

        // Bit 0: mit Vorzeichen, Bit 1: niederwertiges Byte zuerst, Bit 16: Gleitkomma.
        var flags = embedded.Attribute("mmedtypeflags") is null ? (Default("signed") ? 1 : 0) | (Default("lsbfirst") ? 2 : 0) | (Default("float") ? 0x10000 : 0) : Attribute("mmedtypeflags", 0);
        var bits = Attribute("mmedelementsizebits", Address(defaults?.Attribute("datasizeinbits")?.Value ?? "8") ?? 8);
        CellType? type = (bits, Signed: (flags & 1) != 0, Float: (flags & 0x10000) != 0) switch
        {
            (32, _, true) => CellType.F32,
            (_, _, true) => null,
            (8, false, _) => CellType.U8,
            (8, true, _) => CellType.S8,
            (16, false, _) => CellType.U16,
            (16, true, _) => CellType.S16,
            (32, false, _) => CellType.U32,
            (32, true, _) => CellType.S32,
            _ => null,
        };
        var rows = Math.Max(1, Attribute("mmedrowcount", 1));
        var columns = Math.Max(1, Attribute("mmedcolcount", 1));

        // Abweichende Zeilen- oder Spaltenabstände und spaltenweise Ablage sind nicht umgesetzt: lieber auslassen als falsch lesen.
        var minor = Attribute("mmedminorstridebits", 0);
        var major = Attribute("mmedmajorstridebits", 0);
        if (type is null || (flags & 4) != 0 || (minor != 0 && minor != bits) || (major != 0 && major != bits * columns) || (long)rows * columns > MaxCells)
        {
            return null;
        }

        return new MapDefinition(name, RoleOf(name), address + shift, rows, columns, type.Value, (flags & 2) == 0, data.Element("units")?.Value.Trim() ?? string.Empty, Equation.Parse(data.Element("MATH")?.Attribute("equation")?.Value));
    }

    private static int? Address(string text)
    {
        text = text.Trim();
        var negative = text.StartsWith('-');
        var digits = negative ? text[1..] : text;
        var ok = digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(digits.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
            : int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        return ok ? negative ? -value : value : null;
    }

    private static double? Number(string text) =>
        double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    private static (CellType Type, bool BigEndian)? CellTypeOf(string text) => text.ToLowerInvariant() switch
    {
        "u8" => (CellType.U8, true),
        "s8" => (CellType.S8, true),
        "u16be" => (CellType.U16, true),
        "u16le" => (CellType.U16, false),
        "s16be" => (CellType.S16, true),
        "s16le" => (CellType.S16, false),
        "u32be" => (CellType.U32, true),
        "u32le" => (CellType.U32, false),
        "s32be" => (CellType.S32, true),
        "s32le" => (CellType.S32, false),
        "f32be" => (CellType.F32, true),
        "f32le" => (CellType.F32, false),
        _ => null,
    };

    [GeneratedRegex(@"ladedruck|\bboost|charge.?pressure|turbo.?pressure|\bLDR", RegexOptions.IgnoreCase)]
    private static partial Regex BoostPattern();

    [GeneratedRegex(@"rail|kraftstoffdruck|fuel.?pressure", RegexOptions.IgnoreCase)]
    private static partial Regex RailPattern();

    [GeneratedRegex(@"fahrerwunsch|driver.?(?:wish|demand|request)|accped_trq", RegexOptions.IgnoreCase)]
    private static partial Regex WishPattern();

    [GeneratedRegex(@"begrenz|limit|drehmoment.?max|max.?drehmoment|max.?torque|torque.?max", RegexOptions.IgnoreCase)]
    private static partial Regex LimiterPattern();
}
