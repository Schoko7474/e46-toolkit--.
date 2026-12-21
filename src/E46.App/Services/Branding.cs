namespace E46.App.Services;

/// <summary>Name und Kennzeichen der Anwendung (markenneutral – das Fahrzeug ist nur ein Profil).</summary>
public static class Branding
{
    /// <summary>Anwendungsname.</summary>
    public const string Name = "Fluxbolt";

    /// <summary>Wortmarke in Großbuchstaben (Kopfzeile).</summary>
    public const string WordMark = "FLUXBOLT";

    public const string Tagline = "Diagnose · Codierung · Tuning";

    /// <summary>Ordner der Benutzerdaten unter „Dokumente“.</summary>
    public const string DataFolderName = "Fluxbolt";

    /// <summary>Früherer Ordnername (bis Version 0.1) – wird beim ersten Start übernommen.</summary>
    public const string LegacyDataFolderName = "E46Toolkit";

    public static string WindowTitle => $"{Name} – {Tagline}";
}
