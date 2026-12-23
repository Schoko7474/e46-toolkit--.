namespace TrackCore.Core.Coding;

/// <summary>Geänderter Codierauszug samt Protokoll für den Benutzer.</summary>
/// <param name="Changed">Einträge, die von aktiv auf nicht_aktiv gesetzt wurden, z. B. „KALTUEBERWACHUNG_SL_LI“.</param>
/// <param name="Missing">Schalter, zu denen das gelesene Steuergerät keinen Eintrag hat.</param>
/// <param name="StillActive">Weitere Kalt-/Warmüberwachungen im Auszug, die aktiv bleiben.</param>
public sealed record NcsTraceResult(
    string Text,
    IReadOnlyList<string> Changed,
    IReadOnlyList<CodingParameter> Missing,
    IReadOnlyList<string> StillActive);

/// <summary>
/// Codierauszug von NCS Expert (<c>FSW_PSW.TRC</c> / <c>FSW_PSW.MAN</c>): Name am Zeilenanfang, Wert eingerückt darunter.
/// Das ist der Weg ans echte LSZ: NCS Expert kennt die Byte-Lage zum Codierindex, hier gehen nur
/// Einträge auf nicht_aktiv, die im Auszug des eigenen Fahrzeugs wirklich stehen. Alles andere bleibt Zeichen für Zeichen gleich.
/// </summary>
public static class NcsTrace
{
    private const string Active = "aktiv";
    private const string Inactive = "nicht_aktiv";

    public static NcsTraceResult SwitchOff(string trace, IReadOnlyCollection<CodingParameter> parameters)
    {
        ArgumentNullException.ThrowIfNull(trace);
        ArgumentNullException.ThrowIfNull(parameters);
        var lines = trace.Split('\n');
        var changed = new List<string>();
        var stillActive = new List<string>();
        var found = new HashSet<CodingParameter>();
        string? name = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var text = lines[i].Trim();
            if (text.Length == 0)
            {
                continue;
            }

            if (!char.IsWhiteSpace(lines[i][0]))
            {
                name = text;
                continue;
            }

            if (name is null || text is not (Active or Inactive))
            {
                continue;
            }

            // Je nach Codierindex heißt der Eintrag KALTUEBERWACHUNG_SL oder getrennt nach Seiten …_SL_LI / …_SL_RE.
            var parameter = parameters.FirstOrDefault(p => name == p.Id || name.StartsWith(p.Id + "_", StringComparison.Ordinal));
            if (parameter is null)
            {
                if (text == Active && name.Contains("UEBERWACHUNG_", StringComparison.Ordinal))
                {
                    stillActive.Add(name);
                }

                continue;
            }

            found.Add(parameter);
            if (text == Active)
            {
                lines[i] = lines[i].Replace(Active, Inactive, StringComparison.Ordinal);
                changed.Add(name);
            }
        }

        return new NcsTraceResult(string.Join('\n', lines), changed, [.. parameters.Where(p => !found.Contains(p))], stillActive);
    }
}
