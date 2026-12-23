namespace TrackCore.Core.Vehicles;

/// <summary>
/// Motorsteuergeräte-Familien, wie sie in Bezeichnungen und in echten Datenständen stehen. Die Zuordnung zum
/// Motor ist eine Katalogangabe; verbindlich ist immer das Etikett auf dem Steuergerät.
/// </summary>
public static class EcuFamilies
{
    // Längere Namen zuerst: „MEVD17“ enthält sonst nie einen eigenen Treffer.
    private static readonly string[] Known =
    [
        "EDC15", "EDC16", "EDC17", "MD1", "MEVD17", "MEV17", "MED17", "MED9", "ME9", "ME7", "MG1",
        "MSD80", "MSD81", "MSD85", "MSD87", "MSV70", "MSV80", "MSV90", "MS41", "MS42", "MS43", "MS45", "MSS50", "MSS54",
    ];

    /// <summary>Erste bekannte Familie in einem Text (null: keine).</summary>
    public static string? Find(string? text) =>
        text is null ? null : Known.Where(k => text.Contains(k, StringComparison.OrdinalIgnoreCase)).MinBy(k => text.IndexOf(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Gleiche Bauart? Die MSD80/81/85 und die MSV-Reihe unterscheiden sich nur in der Ausführung und gelten
    /// jeweils als eine Familie.
    /// </summary>
    public static bool Same(string left, string right) =>
        string.Equals(Group(left), Group(right), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Steuergeräte, deren Datenstand der Hersteller signiert (RSA). Eine neu berechnete Prüfsumme genügt dort
    /// nicht: Das Steuergerät lehnt einen geänderten Datenstand trotzdem ab.
    /// </summary>
    public static bool IsSigned(string? family) => family is "EDC17" or "MEVD17" or "MEV17" or "MED17" or "MD1" or "MG1";

    /// <summary>Motorsteuergerät ab Werk für einen BMW-Motorcode der E- und F-Baureihen.</summary>
    internal static string ForBmw(string engineCode, VehicleGeneration generation) => engineCode.Split(' ')[0] switch
    {
        "M47D20" or "M57D30" or "M57D25" => "DDE 4 (Bosch EDC15)",
        "M47D20TÜ" or "M57D30TÜ" or "M57D25TÜ" => "DDE 5 (Bosch EDC16)",
        "M47D20TÜ2" or "M57D30TÜ2" or "M57D30TOP" => "DDE 6 (Bosch EDC16)",
        "N47D20" or "N47D20TOP" or "N57D30" or "N57D30TOP" or "N57D30TÜ" or "N57D30S1" => "DDE 7 (Bosch EDC17)",
        "B37D15" or "B47D20" or "B47D20TOP" or "B57D30" => generation.IsBmwEOrF ? "DDE 8 (Bosch EDC17)" : "DDE 8 (Bosch EDC17/MD1)",
        "N42B18" or "N42B20" or "N45B16" or "N46B18" or "N46B20" => "Bosch ME9",
        "N43B16" or "N43B20" or "N53B30" or "N54B30" or "N54B30TO" => "Siemens/Continental MSD80/MSD81",
        "N52B25" or "N52B30" => "Siemens/Continental MSV70/MSV80",
        "N13B16" or "N20B20" or "N55B30" => "Bosch MEVD17",
        "B38B15" or "B48B20" or "B58B30" => generation.IsBmwEOrF ? "Bosch MEVD17" : "Bosch MG1",
        "M52B20TÜ" or "M52B25TÜ" or "M52B28TÜ" => "Siemens MS42",
        "M52B25" or "M52B28" => "Siemens MS41",
        "M54B22" or "M54B25" or "M54B30" => generation.Id is "e60" or "e61" or "e83" ? "Siemens MS45" : "Siemens MS43",
        "S50B32" => "Siemens MSS50",
        "S54B32" => "Siemens MSS54",
        _ => "Motorsteuergerät Benzin",
    };

    private static string Group(string family) => family.ToUpperInvariant() switch
    {
        ['M', 'S', 'D', ..] => "MSD",
        ['M', 'S', 'V', ..] => "MSV",
        "MEV17" or "MEVD17" => "MEVD17",
        var other => other,
    };
}
