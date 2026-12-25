using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using TrackCore.Core.Profiles;
using TrackCore.Core.Service;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;

namespace TrackCore.App.Services;

/// <summary>
/// Diagnosebericht als druckfertige HTML-Seite (A4, eine Datei, ohne Verweise nach außen). Steht ein Wert nicht zur
/// Verfügung, nennt der Bericht den Grund, statt ihn wegzulassen.
/// </summary>
public static class WorkshopReport
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Liest Kilometerstände, Fahrgestellnummern, Batterie und Wartung und baut den Bericht aus dem laufenden Auftrag.</summary>
    public static async Task<string> CreateAsync(AppState state, DiagnosticBus bus, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        var client = new VehicleServiceClient(bus, state.Vehicle);
        var odometers = VehicleServiceClient.EvaluateOdometers(await client.ReadOdometersAsync(cancellationToken));
        var vins = VehicleServiceClient.EvaluateVins(await client.ReadVinsAsync(cancellationToken), state.Detection?.Vin);
        var (service, serviceError) = await TryAsync(() => client.ReadServiceAsync(cancellationToken));
        var (battery, batteryError) = state.Vehicle.Battery.HasIbs
            ? await TryAsync(() => client.ReadBatteryAsync(cancellationToken))
            : (null, $"kein Batteriesensor (IBS) verbaut, Serienbatterie {state.Vehicle.Battery.CapacityAh} Ah");
        return Build(state, odometers, vins, service, serviceError, battery, batteryError);
    }

    private static string Build(
        AppState state,
        CrossCheck odometers,
        CrossCheck vins,
        IReadOnlyList<ServiceItemStatus>? service,
        string? serviceError,
        BatteryRegistration? battery,
        string? batteryError)
    {
        var job = state.Job;
        var scan = job.LastScan ?? throw new InvalidOperationException("Für den Bericht fehlt der Fahrzeugscan.");
        var vehicle = state.Vehicle;
        var open = job.Found.Count(f => job.StateOf(f) == FoundFaultState.Open);
        var cleared = job.Found.Count(f => job.StateOf(f) == FoundFaultState.Cleared);
        var unknown = job.Found.Count - open - cleared;
        var nothing = scan.Reachable == 0 ? "Nicht geprüft, kein Steuergerät hat geantwortet." : "Keine Fehler gefunden.";
        var vin = state.Detection?.Vin ?? vins.Values.Select(v => v.Vin).Where(v => v is not null).OrderByDescending(v => v!.Length).FirstOrDefault();
        var km = odometers.Values.FirstOrDefault(v => v.Km is not null)?.Km;

        var html = new StringBuilder();
        html.Append("<!DOCTYPE html>\n<html lang=\"de\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\">")
            .Append(German, $"<title>Diagnosebericht {E(vehicle.Name)}</title><style>{Css}</style></head><body><main>")
            .Append(German, $"<header>{Logo()}<div><h1>Diagnosebericht</h1><p>{Branding.Name} {E(TraceExport.AppVersion)}</p></div><p class=\"date\">{DateTime.Now:dd.MM.yyyy}<br>{DateTime.Now:HH:mm} Uhr</p></header>");
        if (job.IsSimulated)
        {
            html.Append("<p class=\"note warn\"><b>Simulation:</b> Alle Werte stammen vom virtuellen Fahrzeug, nicht von einem echten Auto.</p>");
        }

        html.Append("<table class=\"facts\"><tbody>");
        Fact("Fahrzeug", $"{vehicle.Name}, {vehicle.Body}");
        Fact("Motor", vehicle.Engine.Summary);
        Fact("Fahrgestellnummer (FIN)", vin ?? "nicht lesbar");
        Fact("Kilometerstand", km is null ? "nicht lesbar" : string.Create(German, $"{km:N0} km"));
        Fact("Scan", string.Create(German, $"{scan.Started.LocalDateTime:dd.MM.yyyy HH:mm} Uhr, {scan.Reachable} von {scan.Modules.Count} Steuergeräten erreichbar"));
        Fact("Ergebnis", job.Found.Count == 0 ? nothing
            : $"{job.Found.Count} Fehler gefunden, {cleared} gelöscht, {open} noch gespeichert{(unknown == 0 ? string.Empty : $", {unknown} nicht mehr geprüft")}");
        html.Append("</tbody></table>");

        Table("Steuergeräte", ["Steuergerät", "Adresse", "Status", "Teilenummer / Stand"], scan.Modules.Select(m => new[]
        {
            E(m.Ecu.Name),
            E(TrackCore.Core.Hex.Format([m.Ecu.Address])),
            Status(m),
            E(m.Ident.FirstOrDefault(i => i.Value != IdentCodec.NotAvailable)?.Value ?? "–"),
        }));

        Table("Fehlercodes", ["Steuergerät", "Code", "Beschreibung", "Zustand beim Lesen", "Jetzt"], job.Found.Select(f => new[]
        {
            E(f.Ecu.Label),
            $"<b>{E(f.Code)}</b>",
            E(f.Title) + (f.Environment is { } env ? string.Create(German, $"<br><small>erstmals bei {env.OdometerKm:N0} km, {env.Rpm} 1/min, {env.CoolantC} °C, {env.BatteryV:0.0} V</small>") : string.Empty),
            E(f.StateText),
            job.StateOf(f) switch
            {
                FoundFaultState.Open => Badge("bad", "gespeichert"),
                FoundFaultState.Cleared => Badge("ok", "gelöscht"),
                _ => Badge("off", "nicht mehr geprüft"),
            },
        }), nothing);

        if (job.Work.Count > 0)
        {
            Table("Prüfungen und Arbeiten", ["Zeit", "Prüfung", "Ergebnis", "Bewertung"], job.Work.Select(w => new[]
            {
                w.Time.LocalDateTime.ToString("HH:mm", German), E(w.Title), E(w.Result), Verdict(w.Ok),
            }));
        }

        foreach (var guide in job.Guides)
        {
            Table($"Geführte Fehlersuche: {guide.EcuLabel} {guide.Code} {guide.Title}", ["Schritt", "Bewertung", "Notiz"], guide.Steps.Select((s, i) => new[]
            {
                $"{i + 1}. {E(s.Title)}", Verdict(s.Ok), E(s.Note),
            }));
        }

        html.Append("<section><h2>Batterie</h2>");
        html.Append(battery is { } b
            ? string.Create(German, $"<p>Registriert: {b.CapacityAh} Ah {(b.Type == BatteryType.Agm ? "AGM" : "Blei-Säure")} bei {b.RegisteredAtKm:N0} km, vor {b.DaysSinceRegistration} Tagen. Ladezustand {b.StateOfChargePercent} %, Zustand {b.StateOfHealthPercent} %.</p>")
            : $"<p>Nicht gelesen: {E(batteryError ?? "unbekannt")}</p>");
        html.Append("</section>");

        if (service is null)
        {
            html.Append(German, $"<section><h2>Wartung</h2><p>Nicht gelesen: {E(serviceError ?? "unbekannt")}</p></section>");
        }
        else
        {
            Table("Wartung", ["Umfang", "Restlaufzeit", "Status"], service.Select(s => new[]
            {
                E(s.Name),
                string.Join(", ", new[]
                {
                    s.RemainingKm is { } left ? string.Create(German, $"{left:N0} km") : null,
                    s.RemainingMonths is { } months ? $"{months} Monate" : null,
                    $"{s.RemainingPercent} %",
                }.OfType<string>()),
                s.Due ? Badge("bad", "fällig") : s.RemainingPercent < 20 ? Badge("warn", "bald fällig") : Badge("ok", "in Ordnung"),
            }));
        }

        html.Append("<section><h2>Gebrauchtwagen-Check</h2>");
        CrossCheckBlock(odometers);
        CrossCheckBlock(vins);
        html.Append("</section>");
        Rows(["Steuergerät", "Kilometerstand", "Fahrgestellnummer", "Hinweis"], odometers.Values
            .Select(v => (Label: v.EcuLabel, v.Km, Vin: vins.Values.FirstOrDefault(x => x.EcuLabel == v.EcuLabel)?.Vin, v.Note))
            .Concat(vins.Values.Where(v => odometers.Values.All(o => o.EcuLabel != v.EcuLabel)).Select(v => (Label: v.EcuLabel, v.Km, v.Vin, v.Note)))
            .Select(r => new[] { E(r.Label), r.Km is null ? "–" : string.Create(German, $"{r.Km:N0} km"), E(r.Vin ?? "–"), E(r.Note ?? string.Empty) }));

        html.Append("<section class=\"foot\"><p>Zuordnung der Fehlercodes, Adressen und Messwerte nach öffentlich dokumentierten Diagnosebeschreibungen, am Fahrzeug nicht vom Hersteller bestätigt. „Kein Fehler“ heißt: im Fehlerspeicher steht nichts. Der Bericht ersetzt keine Hauptuntersuchung.</p>")
            .Append("<div class=\"sign\"><span>Datum</span><span>Prüfer</span></div></section></main></body></html>\n");
        return html.ToString();

        void Fact(string name, string value) => html.Append(German, $"<tr><th>{E(name)}</th><td>{E(value)}</td></tr>");

        void Table(string title, string[] head, IEnumerable<string[]> rows, string? empty = null)
        {
            var list = rows.ToList();
            html.Append(German, $"<section><h2>{E(title)}</h2>");
            if (list.Count == 0)
            {
                html.Append(German, $"<p>{E(empty ?? "Keine Einträge.")}</p>");
            }
            else
            {
                Rows(head, list);
            }

            html.Append("</section>");
        }

        void Rows(string[] head, IEnumerable<string[]> rows)
        {
            html.Append("<table><thead><tr>").AppendJoin(string.Empty, head.Select(h => $"<th>{E(h)}</th>")).Append("</tr></thead><tbody>");
            foreach (var row in rows)
            {
                html.Append("<tr>").AppendJoin(string.Empty, row.Select(c => $"<td>{c}</td>")).Append("</tr>");
            }

            html.Append("</tbody></table>");
        }

        void CrossCheckBlock(CrossCheck check)
        {
            var kind = check.Verdict switch { CheckVerdict.Ok => "ok", CheckVerdict.Hint => "warn", _ => "bad" };
            html.Append(German, $"<div class=\"note {kind}\"><b>{E(check.Headline)}</b><ul>").AppendJoin(string.Empty, check.Findings.Select(f => $"<li>{E(f)}</li>")).Append("</ul></div>");
        }
    }

    private static string Status(ModuleScan module) => module.State switch
    {
        ModuleState.Ok => Badge("ok", "kein Fehler"),
        ModuleState.Stored => Badge("warn", $"{module.Entries.Count} gespeichert"),
        ModuleState.Faults => Badge("bad", $"{module.Entries.Count} Fehler"),
        ModuleState.Unreadable => Badge("warn", "Fehlerspeicher nicht lesbar"),
        _ => Badge("off", "nicht verbaut / keine Antwort"),
    };

    private static string Verdict(bool? ok) => ok switch
    {
        true => Badge("ok", "in Ordnung"),
        false => Badge("bad", "auffällig"),
        null => "–",
    };

    private static string Badge(string kind, string text) => $"<span class=\"badge {kind}\">{E(text)}</span>";

    /// <summary>Alles, was vom Steuergerät oder vom Benutzer kommt, geht hier durch.</summary>
    private static string E(string text) => Encoder.Encode(text);

    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    private static string Logo()
    {
        using var stream = typeof(WorkshopReport).Assembly.GetManifestResourceStream("logo.svg") ?? throw new InvalidOperationException("Logo fehlt.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static async Task<(T? Value, string? Error)> TryAsync<T>(Func<Task<T>> read)
        where T : class
    {
        try
        {
            return (await read(), null);
        }
        catch (DiagnosticException ex)
        {
            return (null, ex.Message);
        }
    }

    private const string Css = """
        @page { size: A4; margin: 14mm 14mm 16mm; }
        * { box-sizing: border-box; }
        body { margin: 0; background: #e9edf1; color: #1a222b; font: 10pt/1.45 "Segoe UI", Arial, sans-serif; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
        main { max-width: 190mm; margin: 0 auto; padding: 14mm; background: #fff; }
        header { display: flex; align-items: center; gap: 14px; padding-bottom: 10px; border-bottom: 3px solid #18202a; margin-bottom: 12px; }
        header svg { width: 58px; height: 58px; flex: none; }
        header h1 { margin: 0; font-size: 20pt; line-height: 1.15; }
        header p { margin: 0; color: #55606c; }
        header .date { margin-left: auto; text-align: right; }
        h2 { font-size: 12.5pt; margin: 18px 0 6px; break-after: avoid; }
        p { margin: 4px 0; }
        table { width: 100%; border-collapse: collapse; }
        thead { display: table-header-group; }
        tr { break-inside: avoid; }
        th, td { text-align: left; vertical-align: top; padding: 5px 8px; border-bottom: 1px solid #d9dfe5; overflow-wrap: break-word; }
        thead th { background: #f1f4f7; font-size: 9pt; color: #3b4651; }
        .facts th { width: 52mm; color: #55606c; font-weight: 600; }
        small { color: #55606c; }
        .badge { display: inline-block; padding: 1px 8px; border-radius: 9px; font-size: 8.8pt; font-weight: 600; border: 1px solid; white-space: nowrap; }
        .badge.ok { color: #12653a; background: #e6f6ed; border-color: #9fd8b8; }
        .badge.warn { color: #7a4d00; background: #fff4dc; border-color: #ecca85; }
        .badge.bad { color: #a01d23; background: #fdeaeb; border-color: #f0a9ac; }
        .badge.off { color: #55606c; background: #f1f4f7; border-color: #cdd5dc; }
        .note { margin: 8px 0; padding: 8px 12px; border-left: 4px solid #9aa7b6; background: #f5f7f9; break-inside: avoid; }
        .note.ok { border-color: #2f9e63; } .note.warn { border-color: #d99a1c; } .note.bad { border-color: #cf3a40; }
        .note ul { margin: 4px 0 0; padding-left: 18px; }
        .foot { margin-top: 18px; color: #55606c; font-size: 8.8pt; break-inside: avoid; }
        .sign { display: flex; gap: 24px; margin-top: 34px; } .sign span { flex: 1; border-top: 1px solid #1a222b; padding-top: 4px; }
        @media print { body { background: #fff; } main { max-width: none; padding: 0; } }
        """;
}
