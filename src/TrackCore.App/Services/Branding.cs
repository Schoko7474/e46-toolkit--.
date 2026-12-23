namespace TrackCore.App.Services;

/// <summary>Name und Kennzeichen der Anwendung (markenneutral – das Fahrzeug ist nur ein Profil).</summary>
public static class Branding
{
    /// <summary>Anwendungsname.</summary>
    public const string Name = "TrackCore";

    /// <summary>Wortmarke in Großbuchstaben (Kopfzeile).</summary>
    public const string WordMark = "TRACKCORE";

    public const string Tagline = "Diagnose · Codierung · Prüfstand & Kennfeld-Werkstatt";

    /// <summary>Ordner der Benutzerdaten unter „Dokumente“.</summary>
    public const string DataFolderName = "TrackCore";

    /// <summary>Name bis Version 0.6. Steht nur noch hier, in den Skripten und in der CI, um vorhandene Installationen zu übernehmen.</summary>
    public const string FormerName = "Fluxbolt";

    /// <summary>Frühere Datenordner, der jüngste zuerst (Fluxbolt bis 0.6, E46Toolkit bis 0.1).</summary>
    public static IReadOnlyList<string> LegacyDataFolders { get; } = [FormerName, "E46Toolkit"];

    public static string WindowTitle => $"{Name} – {Tagline}";
}
