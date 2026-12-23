using System.Globalization;
using System.Text;
using TrackCore.Core;
using TrackCore.Core.Profiles;
using TrackCore.Core.Vehicles;
using TrackCore.Core.Tracing;
using TrackCore.Core.Transport;
using TrackCore.Diagnostics;
using TrackCore.Protocols.Bus;
using TrackCore.Protocols.Link;
using TrackCore.Simulator;
using TrackCore.Transport;

namespace TrackCore.Cli;

internal static class Program
{
    private const string Usage = """
        TrackCore – Kommandozeile

        Verwendung:
          trackcore-cli ports                               COM-Ports auflisten (FTDI-Kabel markiert)
          trackcore-cli fahrzeuge                           Bekannte Fahrzeuge mit Kabeleinstellung auflisten
          trackcore-cli profile                             Fahrzeugprofil anzeigen (inkl. verified-Status)
          trackcore-cli scan   [Verbindung]                 Steuergeräte suchen und identifizieren
          trackcore-cli live   [Verbindung] [Live-Optionen] Live-Daten anzeigen/aufzeichnen
          trackcore-cli probe  [Verbindung] [Probe-Optionen] Lesende Anfragen am Fahrzeug durchprobieren
          trackcore-cli fehler [Verbindung] [--defekt Name]  Fehlerspeicher aller Steuergeräte lesen (mit Reparaturhilfe)
          trackcore-cli pruefstand [--preset serie|stage1|stage2|motorschaden] [--bin datei.bin] [--export datei.bin]
                                                            Virtueller Leistungsprüfstand mit Schadensmodell

        Verbindung (ohne --port wird IMMER der Simulator benutzt):
          --port COM3          Echtes K+DCAN-Kabel an COM3 (Schalter auf K-Line / Pin 7+8)
          --echo auto|on|off   K-Line-Echo (Standard: auto)
          --dtr / --rts        DTR bzw. RTS setzen (nur falls das Kabel es braucht)
          --trace datei.txt    Telegramm-Mitschnitt in Datei schreiben
          --fahrzeug id        Fahrzeug, z. B. e90-335i oder golf4-19tdi-arl (Standard: e46-320cd)
          --baujahr 2004       Baujahr innerhalb der Bauzeit des Modells
          --profile datei.json Eigenes Fahrzeugprofil statt des eingebauten
          --scenario name      Simulator: ignition | idle | freerev | dyno (Standard: idle)
          --defekt Name        Simulator: Defekt einbauen, z. B. VntVacuumLeak, MafDrift, LowBeamLeft

        Live-Optionen:
          --values rpm,boost_set,boost_act   Messwerte (Standard: alle)
          --interval 200       Abfrage-Intervall in ms (Standard: 0 = so schnell wie möglich)
          --duration 10        Dauer in Sekunden (Standard: 10)
          --csv datei.csv      Aufzeichnung als CSV (Semikolon, Dezimalkomma)

        Probe-Optionen:
          --ecu DDE            Steuergerät (Standard: DDE)
          --detect             Protokoll erkennen (KWP2000 vs. DS2)
          --lids 00-FF         KWP 0x21 Local Identifier durchprobieren
          --ident 80-9F        KWP 0x1A Identifikations-Optionen durchprobieren
          --out probe.json     Ergebnis als JSON speichern
        """;

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            Console.WriteLine(Usage);
            return 0;
        }

        var options = Options.Parse(args.Skip(1));
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        try
        {
            return args[0] switch
            {
                "ports" => Ports(),
                "fahrzeuge" or "vehicles" => Vehicles(),
                "profile" => ShowProfile(options),
                "scan" => await ScanAsync(options, cts.Token),
                "live" => await LiveAsync(options, cts.Token),
                "probe" => await ProbeAsync(options, cts.Token),
                "fehler" or "faults" => await FaultsAsync(options, cts.Token),
                "pruefstand" or "dyno" => Dyno(options),
                _ => Fail($"Unbekannter Befehl '{args[0]}'.{Environment.NewLine}{Environment.NewLine}{Usage}"),
            };
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("Abgebrochen.");
            return 130;
        }
        catch (Exception ex) when (ex is ProfileValidationException or ArgumentException or FormatException or KeyNotFoundException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return Fail(ex.Message);
        }
    }

    private static int Vehicles()
    {
        foreach (var vehicle in VehicleCatalog.All)
        {
            Console.WriteLine($"{vehicle.Id,-20} {vehicle.Name} · {vehicle.Engine.Summary}");
            Console.WriteLine($"{string.Empty,-20} {vehicle.YearFrom}–{vehicle.YearTo} · {string.Join(", ", vehicle.Generation.Links.Select(VehicleGenerations.Describe))} · {(vehicle.TuningUnlocked ? "mit Prüfstand" : "Diagnose, Codierung, Service")}");
        }

        return 0;
    }

    private static int Ports()
    {
        var ports = PortDiscovery.List();
        if (ports.Count == 0)
        {
            Console.WriteLine("Keine seriellen Anschlüsse gefunden. Ist das K+DCAN-Kabel eingesteckt und der FTDI-Treiber installiert?");
            return 1;
        }

        foreach (var port in ports)
        {
            Console.WriteLine($"  {port.Display}");
            if (port.LatencyTooHigh)
            {
                Console.WriteLine("      Hinweis: Latenz-Timer auf 1 ms stellen (Geräte-Manager → Anschlüsse → USB Serial Port →");
                Console.WriteLine("      Eigenschaften → Anschlusseinstellungen → Erweitert → Wartezeit).");
            }
        }

        return 0;
    }

    private static int ShowProfile(Options options)
    {
        var profile = LoadProfile(options);
        Console.WriteLine($"{profile.Name}  [{profile.Id}]");
        Console.WriteLine(profile.Description);
        Console.WriteLine();
        Console.WriteLine($"Hinweis: {profile.Disclaimer}");
        Console.WriteLine();
        foreach (var line in profile.Lines.Values)
        {
            Console.WriteLine($"Leitung {line.Id,-4} {line.Describe()}");
        }

        Console.WriteLine();
        foreach (var ecu in profile.Ecus)
        {
            Console.WriteLine($"{ecu.Id,-6} {Hex.Byte(ecu.Address)} {ecu.Protocol,-8} {(ecu.Verified ? "bestätigt" : "UNBESTÄTIGT"),-12} {ecu.Name}");
        }

        Console.WriteLine();
        foreach (var m in profile.Measurements)
        {
            var block = profile.GetBlock(m);
            Console.WriteLine($"{m.Id,-13} {m.Label,-34} {m.EcuId,-6} [{Hex.Format(block.Request)}] +{m.Offset,-2} {m.Type,-6} {(m.Verified ? "bestätigt" : "UNBESTÄTIGT")}");
        }

        return 0;
    }

    private static async Task<int> ScanAsync(Options options, CancellationToken cancellationToken)
    {
        await using var session = await Session.OpenAsync(options, cancellationToken);
        Console.WriteLine($"Verbunden: {session.Bus.Transport.Name}");
        Console.WriteLine();
        var results = await EcuScanner.ScanAsync(session.Bus, null, cancellationToken);
        foreach (var result in results)
        {
            Console.WriteLine($"{result.Ecu.Label,-7} {Hex.Byte(result.Ecu.Address)}  {(result.Reachable ? "OK" : "keine Antwort"),-14} {result.Ecu.Name}");
            if (result.Reachable)
            {
                foreach (var value in result.Ident)
                {
                    Console.WriteLine($"         {value.Name,-26} {value.Value}");
                }

                Console.WriteLine($"         {"Rohdaten",-26} {result.RawIdentHex}");
            }
            else
            {
                Console.WriteLine($"         {result.Error}");
            }
        }

        PrintStatistics(session);
        return results.Any(r => r.Reachable) ? 0 : 2;
    }

    private static async Task<int> LiveAsync(Options options, CancellationToken cancellationToken)
    {
        await using var session = await Session.OpenAsync(options, cancellationToken);
        var profile = session.Bus.Profile;
        var selection = options.Get("values") is { } list
            ? list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(profile.GetMeasurement).ToList()
            : profile.Measurements.ToList();
        var interval = TimeSpan.FromMilliseconds(options.GetInt("interval", 0));
        var duration = TimeSpan.FromSeconds(options.GetInt("duration", 10));

        using var recorder = options.Get("csv") is { } csv ? new CsvRecorder(csv, selection) : null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(duration);

        Console.WriteLine($"Verbunden: {session.Bus.Transport.Name}. Live-Daten für {duration.TotalSeconds:0} s …");
        if (selection.Any(m => !m.Verified) && !session.Bus.Transport.IsSimulated)
        {
            Console.WriteLine("Achtung: Einige Messwert-Definitionen sind noch UNBESTÄTIGT – Werte können am Fahrzeug falsch sein.");
        }

        var service = new LiveDataService(session.Bus);
        LiveSample? last = null;
        await foreach (var sample in service.RunAsync(selection, interval, stop.Token))
        {
            recorder?.Write(sample);
            last = sample;
            var parts = selection.Select(m => sample.Values.TryGetValue(m.Id, out var v)
                ? $"{m.Id}={v.ToString("F" + m.Decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)}"
                : $"{m.Id}=FEHLER");
            Console.WriteLine($"[{sample.Seconds,6:0.00}s #{sample.Cycle,-4} {sample.CycleDuration.TotalMilliseconds,4:0}ms] {string.Join("  ", parts)}");
        }

        if (last is not null && last.Errors.Count > 0)
        {
            Console.WriteLine();
            foreach (var (id, error) in last.Errors)
            {
                Console.WriteLine($"  {id}: {error}");
            }
        }

        if (recorder is not null)
        {
            Console.WriteLine($"CSV gespeichert: {recorder.FilePath} ({recorder.Rows} Zeilen)");
        }

        PrintStatistics(session);
        return 0;
    }

    private static async Task<int> ProbeAsync(Options options, CancellationToken cancellationToken)
    {
        await using var session = await Session.OpenAsync(options, cancellationToken);
        var ecu = session.Bus.Profile.GetEcu(options.Get("ecu") ?? "DDE");
        var entries = new List<ProbeEntry>();
        var progress = new Progress<ProbeEntry>(Print);

        Console.WriteLine($"Verbunden: {session.Bus.Transport.Name}. Probe an {ecu.Id} ({Hex.Byte(ecu.Address)}) – nur lesende Dienste.");
        if (options.Has("detect") || (!options.Has("lids") && !options.Has("ident")))
        {
            foreach (var entry in await ProbeService.DetectProtocolAsync(session.Bus, ecu, cancellationToken))
            {
                Print(entry);
                entries.Add(entry);
            }
        }

        if (options.Get("lids") is { } lids)
        {
            var (first, last) = ParseRange(lids);
            entries.AddRange(await ProbeService.ScanLocalIdentifiersAsync(session.Bus, ecu, first, last, progress, cancellationToken));
        }

        if (options.Get("ident") is { } ident)
        {
            var (first, last) = ParseRange(ident);
            entries.AddRange(await ProbeService.ScanIdentificationOptionsAsync(session.Bus, ecu, first, last, progress, cancellationToken));
        }

        var positives = entries.Count(e => e.Positive);
        Console.WriteLine();
        Console.WriteLine($"{positives} von {entries.Count} Anfragen positiv beantwortet.");
        if (options.Get("out") is { } outFile)
        {
            await File.WriteAllTextAsync(outFile, ProbeService.ToJson(entries, session.Bus.Transport.Name, session.Bus.Profile.Id), cancellationToken);
            Console.WriteLine($"Ergebnis gespeichert: {outFile}");
        }

        PrintStatistics(session);
        return 0;

        static void Print(ProbeEntry e) =>
            Console.WriteLine($"  [{e.Request,-8}] {(e.Positive ? "+" : "-")} {e.Status,-40} {e.Response}");
    }

    private static (byte First, byte Last) ParseRange(string text)
    {
        var parts = text.Split('-', 2);
        var first = Hex.ParseByte(parts[0]);
        var last = parts.Length > 1 ? Hex.ParseByte(parts[1]) : first;
        return first <= last ? (first, last) : (last, first);
    }

    private static void PrintStatistics(Session session)
    {
        var s = session.Bus.Statistics;
        Console.WriteLine();
        Console.WriteLine($"Statistik: {s.Requests} Anfragen, {s.Responses} Antworten, Ø {s.AverageResponseMs:0} ms, " +
                          $"{s.Timeouts} Timeouts, {s.ChecksumErrors} Prüfsummenfehler, {s.EchoErrors} Echo-Fehler, " +
                          $"{s.NegativeResponses} negative Antworten, {s.Retries} Wiederholungen, {s.Blocked} blockiert.");
        if (session.Bus.Link.EchoDetected is { } echo)
        {
            Console.WriteLine($"K-Line-Echo: {(echo ? "erkannt" : "nicht vorhanden")}");
        }

        if (session.TracePath is { } trace)
        {
            Console.WriteLine($"Mitschnitt: {trace}");
        }
    }

    private static VehicleProfile LoadProfile(Options options) =>
        options.Get("profile") is { } path ? ProfileLoader.LoadFile(path) : ProfileLoader.Load(VehicleOf(options));

    private static VehicleSpec VehicleOf(Options options) =>
        options.Get("fahrzeug") is { } id
            ? options.Get("baujahr") is { } year ? VehicleCatalog.Get(id).WithYear(int.Parse(year, CultureInfo.InvariantCulture)) : VehicleCatalog.Get(id)
            : VehicleCatalog.Default;

    private static async Task<int> FaultsAsync(Options options, CancellationToken cancellationToken)
    {
        await using var session = await Session.OpenAsync(options, cancellationToken);
        if (session.Simulator is { } sim)
        {
            // Defekte wirken erst unter Last: kurz Volllast auf dem Prüfstand fahren.
            sim.Engine.Load = LoadMode.Dyno;
            sim.Engine.BrakeMode = DynoBrakeMode.Hold;
            sim.Engine.BrakeRpm = 2500;
            sim.Engine.ManualPedal = 100;
            sim.Engine.Scenario = EngineScenario.Manual;
            sim.Engine.Advance(TimeSpan.FromSeconds(25));
            sim.Engine.ManualPedal = 0;
            sim.Body.SetLightSwitch(LightSwitchPosition.LowBeam);
            _ = sim.Body.Snapshot();
        }

        var service = new FaultMemoryService(session.Bus, TrackCore.Core.Faults.DtcKnowledgeBase.LoadFor(VehicleOf(options), LoadProfile(options).Measurements.Select(m => m.Id).ToHashSet(StringComparer.Ordinal)));
        var any = false;
        foreach (var result in await service.ReadAllAsync(cancellationToken))
        {
            if (!result.Ok)
            {
                Console.WriteLine($"{result.Ecu.Label,-7} Fehler beim Lesen: {result.Error}");
                continue;
            }

            Console.WriteLine($"{result.Ecu.Label,-7} {result.Entries.Count} Einträge");
            foreach (var e in result.Entries)
            {
                any = true;
                Console.WriteLine($"  {e.Code,-6} {e.Title} – {e.StateText}{(e.WarningLamp ? ", Warnlampe" : string.Empty)}, Häufigkeit {e.Count}");
                foreach (var cause in e.Knowledge.Causes.Take(3))
                {
                    Console.WriteLine($"         [{cause.Likelihood}] {cause.Part}");
                }
            }
        }

        if (!any)
        {
            Console.WriteLine("Keine Fehler gespeichert.");
        }

        return 0;
    }

    private static int Dyno(Options options)
    {
        var vehicle = VehicleOf(options);
        if (!vehicle.TuningUnlocked)
        {
            return Fail($"{vehicle.Name}: {VehicleSpec.TuningLockedNote}.");
        }

        var ident = vehicle.SimSoftwareIdent;
        TrackCore.Core.Tuning.TuneMap tune;
        string name;
        if (options.Get("bin") is { } path)
        {
            var analysis = TrackCore.Tuning.SimBin.Analyze(File.ReadAllBytes(path), ident);
            foreach (var finding in analysis.Findings)
            {
                Console.WriteLine($"[{finding.Level}] {finding.Text}");
            }

            if (!analysis.CanTest || analysis.HasErrors)
            {
                return Fail("Datei kann nicht getestet werden (siehe oben).");
            }

            tune = analysis.Tune!;
            name = Path.GetFileName(path);
        }
        else
        {
            var preset = (options.Get("preset") ?? "serie").ToLowerInvariant() switch
            {
                "aggressiv" or "aggressive" => "stage2",
                "schaden" or "ueberzuechtet" => "motorschaden",
                var other => other,
            };
            var maps = TrackCore.Tuning.TestMaps.For(vehicle);
            tune = (maps.FirstOrDefault(m => m.Id == preset) ?? maps[0]).Tune;
            name = tune.Name;
        }

        if (options.Get("export") is { } export)
        {
            File.WriteAllBytes(export, TrackCore.Tuning.SimBin.Build(tune, null, ident));
            Console.WriteLine($"Simulator-Datenstand gespeichert: {export}");
        }

        var result = TrackCore.Tuning.DynoRunner.Run(tune, vehicle: vehicle);
        var de = CultureInfo.GetCultureInfo("de-DE");
        Console.WriteLine($"Prüfstand: {name}");
        Console.WriteLine("  1/min     PS     Nm   Lader bar   Rail bar   Abgas °C   Ruß 1/m");
        foreach (var p in result.Points)
        {
            Console.WriteLine(string.Create(de, $"  {p.Rpm,5:0} {p.PowerPs,6:0} {p.TorqueNm,6:0} {p.BoostRelBar,11:0.00} {p.RailBar,10:0} {p.EgtC,10:0} {p.SootK,9:0.00}"));
        }

        Console.WriteLine("  " + result.Summary);
        foreach (var e in result.Events)
        {
            Console.WriteLine($"  !! {e.Headline}: {e.Detail}");
        }

        Console.WriteLine(result.HasDamage
            ? "  ERGEBNIS: Schaden – dieser Datenstand wird für das Fahrzeug gesperrt."
            : "  ERGEBNIS: kein Schaden im Modell (das ist keine Freigabe für das echte Fahrzeug).");
        return result.HasDamage ? 2 : 0;
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine($"Fehler: {message}");
        return 1;
    }

    /// <summary>Offene Verbindung inkl. Trace-Datei.</summary>
    private sealed class Session : IAsyncDisposable
    {
        private readonly FileTraceSink? _traceFile;

        private Session(DiagnosticBus bus, FileTraceSink? traceFile)
        {
            Bus = bus;
            _traceFile = traceFile;
        }

        public DiagnosticBus Bus { get; }

        public string? TracePath => _traceFile?.FilePath;

        /// <summary>Nur im Simulationsmodus gesetzt.</summary>
        public VirtualKLineBus? Simulator => Bus.Transport as VirtualKLineBus;

        public static async Task<Session> OpenAsync(Options options, CancellationToken cancellationToken)
        {
            var profile = LoadProfile(options);
            var vehicle = VehicleOf(options);
            IKLineTransport transport;
            if (options.Get("port") is { } port)
            {
                if (!vehicle.RealVehicleSupported)
                {
                    throw new InvalidOperationException($"{vehicle.Name}: Die Kommandozeile spricht am Kabel nur E46-Diesel über die K-Line. Die App TrackCore erkennt das Fahrzeug über „Verbinden“ automatisch.");
                }

                transport = new SerialKLineTransport(port, new SerialOptions { Dtr = options.Has("dtr"), Rts = options.Has("rts") });
            }
            else
            {
                var sim = SimulatedVehicle.Create(profile, new SimulatorOptions { Vehicle = vehicle });
                sim.Engine.Scenario = (options.Get("scenario") ?? "idle").ToLowerInvariant() switch
                {
                    "ignition" or "zuendung" => EngineScenario.IgnitionOn,
                    "freerev" or "gas" => EngineScenario.FreeRev,
                    "dyno" or "pruefstand" => EngineScenario.DynoPull,
                    _ => EngineScenario.Idle,
                };
                if (options.Get("defekt") is { } faultName)
                {
                    var fault = Enum.Parse<SimFault>(faultName, ignoreCase: true);
                    sim.Engine.SetFault(fault, true);
                    Console.WriteLine($"Simulator: Defekt eingebaut – {SimFaultCatalog.Get(fault, vehicle).Title}");
                }

                transport = sim;
                Console.WriteLine("*** SIMULATION – kein echtes Fahrzeug verbunden ***");
            }

            var traceFile = options.Get("trace") is { } tracePath ? new FileTraceSink(tracePath) : null;
            var echo = (options.Get("echo") ?? "auto").ToLowerInvariant() switch
            {
                "on" or "an" => EchoMode.Expect,
                "off" or "aus" => EchoMode.None,
                _ => EchoMode.Auto,
            };
            var bus = new DiagnosticBus(
                transport,
                profile,
                traceFile is null ? NullTraceSink.Instance : traceFile,
                new BusOptions { EchoMode = echo, Policy = RequestPolicy.ReadOnly });
            await bus.ConnectAsync(cancellationToken);
            return new Session(bus, traceFile);
        }

        public async ValueTask DisposeAsync()
        {
            await Bus.DisposeAsync();
            await Bus.Transport.DisposeAsync();
            _traceFile?.Dispose();
        }
    }

    /// <summary>Minimaler Parser für --name wert / --flag.</summary>
    private sealed class Options
    {
        private readonly Dictionary<string, string?> _values = new(StringComparer.OrdinalIgnoreCase);

        public static Options Parse(IEnumerable<string> args)
        {
            var options = new Options();
            var list = args.ToList();
            for (var i = 0; i < list.Count; i++)
            {
                if (!list[i].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new ArgumentException($"Unerwartetes Argument '{list[i]}'.");
                }

                var name = list[i][2..];
                string? value = null;
                if (i + 1 < list.Count && !list[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    value = list[++i];
                }

                options._values[name] = value;
            }

            return options;
        }

        public bool Has(string name) => _values.ContainsKey(name);

        public string? Get(string name) => _values.TryGetValue(name, out var value) ? value : null;

        public int GetInt(string name, int fallback) =>
            Get(name) is { } text ? int.Parse(text, CultureInfo.InvariantCulture) : fallback;
    }
}
