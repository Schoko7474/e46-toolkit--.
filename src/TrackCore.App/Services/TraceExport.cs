using System.Globalization;
using System.Reflection;
using System.Text;
using TrackCore.Core.Tracing;
using TrackCore.Protocols.Link;
using TrackCore.Transport;

namespace TrackCore.App.Services;

/// <summary>Schreibt den Telegramm-Mitschnitt als Textdatei nach <c>Dokumente\TrackCore\Traces</c>.</summary>
public static class TraceExport
{
    /// <summary>Programmversion ohne Build-Anhang.</summary>
    public static string AppVersion { get; } =
        (typeof(TraceExport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?").Split('+')[0];

    /// <summary>Alle Einträge im Puffer speichern.</summary>
    public static Task<string> SaveAllAsync(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return SaveAsync(state, state.Trace.Snapshot(), null);
    }

    /// <summary>Nur die laufende oder letzte Verbindung speichern (für die Auswertung am echten Fahrzeug).</summary>
    public static Task<string> SaveSessionAsync(AppState state, SerialPortInfo? port)
    {
        ArgumentNullException.ThrowIfNull(state);
        var start = state.LastSession?.Start ?? DateTimeOffset.MinValue;
        return SaveAsync(state, [.. state.Trace.Snapshot().Where(e => e.Time >= start)], port);
    }

    private static async Task<string> SaveAsync(AppState state, IReadOnlyList<TraceEntry> entries, SerialPortInfo? port)
    {
        var now = DateTimeOffset.Now;
        var path = Path.Combine(AppFolders.Get(AppFolders.Traces), $"trace_{now:yyyyMMdd_HHmmss}.txt");
        await File.WriteAllTextAsync(path, Format(state, entries, port, now), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)).ConfigureAwait(false);
        return path;
    }

    internal static string Format(AppState state, IReadOnlyList<TraceEntry> entries, SerialPortInfo? port, DateTimeOffset now)
    {
        var text = new StringBuilder();
        void Line(string value) => text.Append(value).Append("\r\n");

        Line($"# {Branding.Name} {AppVersion}, Raw-Trace");
        Line(string.Create(CultureInfo.InvariantCulture, $"# Erstellt: {now:yyyy-MM-dd HH:mm:ss zzz}"));
        Line($"# Fahrzeug: {state.Vehicle.Name}, Motor {state.Vehicle.Engine.Code}, Profil {state.Profile.Id}");
        if (state.LastSession is { } session)
        {
            Line(string.Create(
                CultureInfo.InvariantCulture,
                $"# Verbindung: {(session.IsSimulated ? "SIMULATOR, kein echtes Fahrzeug" : "echtes Fahrzeug")}, {session.TransportName}, seit {session.Start.ToLocalTime():yyyy-MM-dd HH:mm:ss}"));
            Line($"# Echo-Einstellung: {EchoText(session.EchoMode)}");
            if (!session.IsSimulated)
            {
                Line($"# Nur-Lesen-Schutz: {(state.SafeRead ? "an" : "aus")}");
                if (port is not null)
                {
                    Line($"# Anschluss: {port.PortName}, {(port.IsFtdi ? "FTDI" : "kein FTDI")}, Latenz-Timer {(port.LatencyTimerMs is { } ms ? $"{ms} ms" : "unbekannt")}");
                }
            }
        }

        Line($"# Einträge: {entries.Count}{(entries.Count >= state.Trace.Capacity ? " (Puffer voll, ältere Einträge fehlen)" : string.Empty)}");
        Line("# Achtung: Der Mitschnitt kann die Fahrgestellnummer enthalten. Vor dem Weitergeben prüfen.");
        Line("# Zeit        Art     Kanal  Bytes (hex)  ; Hinweis");
        foreach (var entry in entries)
        {
            Line(entry.ToString());
        }

        return text.ToString();
    }

    private static string EchoText(EchoMode mode) => mode switch
    {
        EchoMode.Expect => "Kabel liefert Echo",
        EchoMode.None => "Kabel ohne Echo",
        _ => "automatisch",
    };
}
