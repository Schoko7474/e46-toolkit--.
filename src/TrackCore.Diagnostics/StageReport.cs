using System.Globalization;
using System.Text;
using TrackCore.Core.Vehicles;

namespace TrackCore.Diagnostics;

/// <summary>Auswertung des Stage-Checks als Textdatei neben dem Messprotokoll.</summary>
public static class StageReport
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <param name="source">Woher die Werte stammen, z. B. „K+DCAN an COM5“ oder „Simulator“.</param>
    /// <param name="faultNote">Ergebnis des Fehlerspeicher-Vergleichs in einem Satz.</param>
    public static string Create(StageResult result, VehicleSpec vehicle, string source, DateTimeOffset start, string? logName, string faultNote, string appVersion, StageLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(vehicle);
        var l = limits ?? StageLimits.For(vehicle);
        var text = new StringBuilder();
        Line("LIVE STAGE-CHECK");
        Line(new string('=', 60));
        Line($"Ergebnis:      {result.Headline}");
        Line($"               {result.Detail}");
        Line();
        Line($"Fahrzeug:      {vehicle.Name} ({vehicle.Engine.Code})");
        Line($"Datenquelle:   {source}");
        Line($"Beginn:        {start.ToString("dd.MM.yyyy HH:mm", German)}");
        Line($"Dauer:         {N(result.DurationSeconds)} s, davon {N(result.FullLoadSeconds)} s Volllast in {result.Pulls} Beschleunigung{(result.Pulls == 1 ? string.Empty : "en")}");
        Line($"Messungen:     {result.Samples}{(result.Gaps > 0 ? $", {result.Gaps} Unterbrechung{(result.Gaps == 1 ? string.Empty : "en")}" : string.Empty)}");
        Line($"Kühlmittel:    {DescribeCoolant(result, l).Text}");
        Line($"Fehler:        {faultNote}");
        if (logName is not null)
        {
            Line($"Messwerte:     {logName}");
        }

        Line();
        Line("SOLL UND IST UNTER VOLLLAST");
        foreach (var c in result.Channels)
        {
            Line($"- {StageCheck.Name(c.Topic)}: {Describe(c)}");
        }

        Line();
        Line("VORKOMMNISSE");
        if (result.Events.Count == 0)
        {
            Line("- keine");
        }

        foreach (var e in result.Events)
        {
            Line($"- {Describe(e)}");
        }

        Line();
        Line("SO WIRD BEWERTET");
        Line($"- Nur bei mindestens {N(l.FullLoadPedal)} % Fahrpedal, ab {N(l.FullLoadRpmShare * vehicle.Engine.MaxRpm)} 1/min und ab {N(l.CoolantWarm)} °C Kühlmittel.");
        Line($"- Ladedruck: Abweichung, wenn er {l.BoostSeconds.ToString("0.#", German)} s lang mehr als {N(l.BoostHpa)} hPa bzw. {N(l.BoostShare * 100)} % unter Soll liegt oder mehr als {N(l.OverBoostHpa)} hPa darüber.");
        Line($"- Raildruck: Abweichung, wenn er {l.RailSeconds.ToString("0.#", German)} s lang mehr als {N(l.RailBar)} bar bzw. {N(l.RailShare * 100)} % unter Soll liegt.");
        Line("- Luftmasse: nur ein Hinweis, weil die Regelung sie unter Volllast nicht einstellt.");
        Line($"- Kühlmittel: im grünen Bereich unter {N(l.CoolantHigh)} °C, sofort vom Gas ab {N(l.CoolantStop)} °C.");
        Line("- Fehlerspeicher: vor und nach der Fahrt gelesen, dazwischen nach jeder Beschleunigung und regelmäßig außerhalb der Volllast.");
        Line("- Die Grenzen sind Faustwerte. Sie ersetzen keine Messung auf einem Leistungsprüfstand.");
        Line();
        Line($"Erstellt mit TrackCore {appVersion}. Es wurden nur Messwerte und Fehlercodes gelesen.");
        return text.ToString();

        void Line(string value = "") => text.Append(value).Append("\r\n");
    }

    /// <summary>Eine Größe in einem Satz, z. B. „in Ordnung, im Mittel 12 hPa unter Soll“.</summary>
    public static string Describe(StageChannelResult channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var unit = StageCheck.Unit(channel.Topic);
        return channel.State switch
        {
            StageState.NotAvailable => "nicht prüfbar, das Fahrzeug liefert nicht Soll und Ist",
            StageState.Limited => "nicht bewertet, das Steuergerät hat die Leistung zurückgenommen",
            StageState.TooLittleData => $"zu wenig Volllast ({channel.JudgedSeconds.ToString("0.0", German)} s verglichen)",
            _ => $"{(channel.State == StageState.Ok ? "in Ordnung" : "Abweichung")}, im Mittel {Offset(channel.MeanDeviation, unit)}, größte Abweichung {Offset(channel.WorstDeviation, unit)}, Höchstwert {N(channel.PeakActual)} {unit}",
        };
    }

    /// <summary>Höchste Kühlmitteltemperatur der Fahrt in einem Satz.</summary>
    public static (string Text, StageState State) DescribeCoolant(StageResult result, StageLimits limits)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(limits);
        return result.MaxCoolant switch
        {
            double.NaN => ("nicht gemessen", StageState.NotAvailable),
            var t when t >= limits.CoolantHigh => ($"zu heiß, höchstens {N(t)} °C", StageState.Deviation),
            var t => ($"im grünen Bereich, höchstens {N(t)} °C", StageState.Ok),
        };
    }

    public static string Describe(StageEvent entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var where = entry.Rpm > 0 ? $" bei {N(entry.Rpm)} 1/min" : string.Empty;
        var length = entry.Duration > 0 ? $" ({entry.Duration.ToString("0.0", German)} s lang)" : string.Empty;
        return $"{entry.Seconds.ToString("0.0", German)} s: {entry.Text}{where}{length}";
    }

    private static string Offset(double value, string unit) =>
        Math.Round(value) == 0 ? "auf Soll" : $"{N(Math.Abs(value))} {unit} {(value < 0 ? "unter" : "über")} Soll";

    private static string N(double value) => value.ToString("0", German);
}
