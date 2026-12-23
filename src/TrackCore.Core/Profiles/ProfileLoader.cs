using System.Text.Json;
using System.Text.Json.Serialization;
using TrackCore.Core.Transport;

namespace TrackCore.Core.Profiles;

/// <summary>Fehler beim Laden oder Prüfen eines Fahrzeugprofils. Enthält alle gefundenen Probleme.</summary>
public sealed class ProfileValidationException(IReadOnlyList<string> errors)
    : Exception("Fahrzeugprofil ist ungültig:" + Environment.NewLine + " - " +
                string.Join(Environment.NewLine + " - ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>
/// Lädt Fahrzeugprofile aus JSON und prüft sie streng. Ein fehlerhaftes Profil wird nie
/// teilweise geladen – lieber gar nicht verbinden als falsche Werte anzeigen.
/// </summary>
public static class ProfileLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Das mitgelieferte Profil für den E46 320d/320cd mit M47TU.</summary>
    public static VehicleProfile LoadDefault() => Load(TrackCore.Core.Vehicles.VehicleCatalog.Default);

    /// <summary>Das mitgelieferte Profil eines Fahrzeugs aus dem <see cref="TrackCore.Core.Vehicles.VehicleCatalog"/>.</summary>
    public static VehicleProfile Load(TrackCore.Core.Vehicles.VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        if (vehicle.EngineBaseId is not { } engineBase || vehicle.IsReference)
        {
            return LiveProfiles.WithChassisModules(vehicle, LoadResource(vehicle.ProfileResource));
        }

        var engine = LoadResource(TrackCore.Core.Vehicles.VehicleCatalog.Get(engineBase).ProfileResource);
        var body = vehicle.BodyBaseId == engineBase
            ? engine
            : LoadResource(TrackCore.Core.Vehicles.VehicleCatalog.Get(vehicle.BodyBaseId ?? engineBase).ProfileResource);
        return LiveProfiles.WithChassisModules(vehicle, DerivedProfile.Create(vehicle, engine, body));
    }

    private static VehicleProfile LoadResource(string resource)
    {
        using var stream = typeof(ProfileLoader).Assembly.GetManifestResourceStream(resource)
                           ?? throw new InvalidOperationException($"Ressource {resource} fehlt.");
        return Load(stream);
    }

    public static VehicleProfile LoadFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Load(stream);
    }

    public static VehicleProfile Load(Stream json)
    {
        ProfileDto dto;
        try
        {
            dto = JsonSerializer.Deserialize<ProfileDto>(json, JsonOptions)
                  ?? throw new ProfileValidationException(["Leeres Profil."]);
        }
        catch (JsonException ex)
        {
            throw new ProfileValidationException([$"JSON-Fehler: {ex.Message}"]);
        }

        return Map(dto);
    }

    private static VehicleProfile Map(ProfileDto dto)
    {
        var errors = new List<string>();

        if (dto.SchemaVersion != 1)
        {
            errors.Add($"Nicht unterstützte schemaVersion {dto.SchemaVersion} (erwartet 1).");
        }

        Require(dto.Id, "id", errors);
        Require(dto.Name, "name", errors);

        var lines = new Dictionary<string, LineSettings>(StringComparer.Ordinal);
        foreach (var l in dto.Lines ?? [])
        {
            if (string.IsNullOrWhiteSpace(l.Id))
            {
                errors.Add("Leitung ohne id.");
                continue;
            }

            if (l.BaudRate is < 300 or > 500_000)
            {
                errors.Add($"Leitung '{l.Id}': unplausible Baudrate {l.BaudRate}.");
            }

            if (!lines.TryAdd(l.Id, new LineSettings
                {
                    Id = l.Id,
                    BaudRate = l.BaudRate,
                    Parity = l.Parity,
                    DataBits = l.DataBits ?? 8,
                    StopBits = l.StopBits ?? 1,
                    Wakeup = l.Wakeup,
                    WakeupLowMs = l.WakeupLowMs ?? 25,
                    WakeupHighMs = l.WakeupHighMs ?? 25,
                    IdleBeforeWakeupMs = l.IdleBeforeWakeupMs ?? 300,
                    ResponseTimeoutMs = l.ResponseTimeoutMs ?? 1000,
                    PendingTimeoutMs = l.PendingTimeoutMs ?? 5000,
                    InterByteTimeoutMs = l.InterByteTimeoutMs ?? 50,
                    MinRequestGapMs = l.MinRequestGapMs ?? 55,
                    SessionTimeoutMs = l.SessionTimeoutMs ?? 5000,
                    KeepAliveIntervalMs = l.KeepAliveIntervalMs ?? 2000,
                }))
            {
                errors.Add($"Leitung '{l.Id}' ist doppelt definiert.");
            }
        }

        var ecus = new List<EcuDefinition>();
        foreach (var e in dto.Ecus ?? [])
        {
            var ecu = MapEcu(e, lines, errors);
            if (ecu is null)
            {
                continue;
            }

            if (ecus.Any(x => x.Id == ecu.Id))
            {
                errors.Add($"Steuergerät '{ecu.Id}' ist doppelt definiert.");
                continue;
            }

            ecus.Add(ecu);
        }

        foreach (var group in ecus.GroupBy(e => (e.LineId, e.Address)).Where(g => g.Count() > 1))
        {
            errors.Add($"Adresse {Hex.Byte(group.Key.Address)} auf Leitung '{group.Key.LineId}' mehrfach vergeben.");
        }

        var charts = new List<ChartDefinition>();
        foreach (var c in dto.Charts ?? [])
        {
            if (string.IsNullOrWhiteSpace(c.Id) || string.IsNullOrWhiteSpace(c.Title))
            {
                errors.Add("Diagramm ohne id oder title.");
                continue;
            }

            charts.Add(new ChartDefinition(c.Id, c.Title, c.Unit ?? string.Empty));
        }

        var measurements = new List<MeasurementDefinition>();
        foreach (var m in dto.Measurements ?? [])
        {
            var measurement = MapMeasurement(m, ecus, charts, errors);
            if (measurement is null)
            {
                continue;
            }

            if (measurements.Any(x => string.Equals(x.Id, measurement.Id, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add($"Messwert '{measurement.Id}' ist doppelt definiert.");
                continue;
            }

            measurements.Add(measurement);
        }

        if (errors.Count > 0)
        {
            throw new ProfileValidationException(errors);
        }

        return new VehicleProfile
        {
            Id = dto.Id!,
            Name = dto.Name!,
            Description = dto.Description ?? string.Empty,
            Disclaimer = dto.Disclaimer ?? string.Empty,
            Lines = lines,
            Ecus = ecus,
            Measurements = measurements,
            Charts = charts,
        };
    }

    private static EcuDefinition? MapEcu(EcuDto e, Dictionary<string, LineSettings> lines, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(e.Id))
        {
            errors.Add("Steuergerät ohne id.");
            return null;
        }

        var prefix = $"Steuergerät '{e.Id}'";
        var ok = true;
        if (string.IsNullOrWhiteSpace(e.Line) || !lines.ContainsKey(e.Line))
        {
            errors.Add($"{prefix}: unbekannte Leitung '{e.Line}'.");
            ok = false;
        }

        var address = TryByte(e.Address, $"{prefix}: address", errors);
        var tester = e.Tester is null ? (byte)0xF1 : TryByte(e.Tester, $"{prefix}: tester", errors);
        byte? session = e.DiagnosticSession is null ? null : TryByte(e.DiagnosticSession, $"{prefix}: diagnosticSession", errors);

        if (e.Ident is null)
        {
            errors.Add($"{prefix}: ident fehlt.");
            return null;
        }

        var identRequest = TryHex(e.Ident.Request, $"{prefix}: ident.request", errors);
        var identFields = new List<IdentField>();
        foreach (var f in e.Ident.Fields ?? [])
        {
            if (string.IsNullOrWhiteSpace(f.Name) || f.Length <= 0 || f.Offset < 0 ||
                f.Offset + f.Length > e.Ident.ResponseLength)
            {
                errors.Add($"{prefix}: Ident-Feld '{f.Name}' liegt außerhalb von responseLength {e.Ident.ResponseLength}.");
                continue;
            }

            identFields.Add(new IdentField(f.Name, f.Offset, f.Length, f.Encoding));
        }

        var blocks = new List<DataBlockDefinition>();
        foreach (var b in e.Blocks ?? [])
        {
            if (string.IsNullOrWhiteSpace(b.Id))
            {
                errors.Add($"{prefix}: Block ohne id.");
                continue;
            }

            if (blocks.Any(x => x.Id == b.Id))
            {
                errors.Add($"{prefix}: Block '{b.Id}' doppelt.");
                continue;
            }

            if (b.ResponseLength <= 0)
            {
                errors.Add($"{prefix}: Block '{b.Id}' braucht responseLength > 0.");
            }

            var request = TryHex(b.Request, $"{prefix}: Block '{b.Id}' request", errors);
            if (request.Length == 0)
            {
                continue;
            }

            var echo = b.EchoLength ?? (e.Protocol == EcuProtocol.Kwp2000 ? 1 : 0);
            if (echo > request.Length - 1)
            {
                errors.Add($"{prefix}: Block '{b.Id}' echoLength {echo} ist länger als die Anfrage-Parameter.");
            }

            blocks.Add(new DataBlockDefinition(b.Id, request, echo, b.ResponseLength, b.Verified, b.SimulatorOnly));
        }

        FaultMemoryDefinition? faults = null;
        if (e.Faults is { } fd)
        {
            var read = TryHex(fd.Read, $"{prefix}: faults.read", errors);
            var clear = TryHex(fd.Clear, $"{prefix}: faults.clear", errors);
            var env = fd.Environment is null ? null : TryHex(fd.Environment, $"{prefix}: faults.environment", errors);
            if (read.Length > 0 && clear.Length > 0)
            {
                if (read[0] == clear[0])
                {
                    errors.Add($"{prefix}: faults.read und faults.clear dürfen nicht derselbe Dienst sein.");
                }

                if (fd.Format == DtcFormat.Byte1StatusCount && env is not null)
                {
                    errors.Add($"{prefix}: Umweltbedingungen gibt es nur im Format Sae2Status.");
                }

                faults = new FaultMemoryDefinition(read, clear, env, fd.Format, fd.Verified);
            }
        }

        var odometer = MapRecord(e.Odometer, e.Protocol, $"{prefix}: odometer", isVin: false, errors);
        var vin = MapRecord(e.Vin, e.Protocol, $"{prefix}: vin", isVin: true, errors);

        if (!ok || identRequest.Length == 0)
        {
            return null;
        }

        var identEcho = e.Ident.EchoLength ?? (e.Protocol == EcuProtocol.Kwp2000 ? 1 : 0);
        return new EcuDefinition
        {
            Id = e.Id,
            Name = e.Name ?? e.Id,
            ShortName = e.ShortName ?? string.Empty,
            Description = e.Description ?? string.Empty,
            Protocol = e.Protocol,
            Address = address,
            TesterAddress = tester,
            LineId = e.Line!,
            DiagnosticSession = session,
            Verified = e.Verified,
            Source = e.Source,
            Ident = new IdentDefinition(identRequest, identEcho, e.Ident.ResponseLength, identFields),
            Blocks = blocks,
            Faults = faults,
            Odometer = odometer,
            Vin = vin,
        };
    }

    private static EcuRecordDefinition? MapRecord(RecordDto? r, EcuProtocol protocol, string what, bool isVin, List<string> errors)
    {
        if (r is null)
        {
            return null;
        }

        var request = TryHex(r.Request, $"{what}.request", errors);
        if (request.Length == 0)
        {
            return null;
        }

        var echo = r.EchoLength ?? (protocol == EcuProtocol.Kwp2000 ? 1 : 0);
        var type = r.Type ?? RawType.U32BE;
        var length = isVin ? r.Length ?? 17 : ValueCodec.SizeOf(type);
        if (isVin && length is not (7 or 17))
        {
            errors.Add($"{what}: Fahrgestellnummer hat 7 oder 17 Zeichen, nicht {length}.");
            return null;
        }

        if (r.Offset < 0 || r.Offset + length > r.ResponseLength)
        {
            errors.Add($"{what}: Wert liegt außerhalb von responseLength {r.ResponseLength}.");
            return null;
        }

        if (r.Factor is <= 0)
        {
            errors.Add($"{what}: factor muss > 0 sein.");
            return null;
        }

        return new EcuRecordDefinition(request, echo, r.ResponseLength, r.Offset, length, type, r.Factor ?? 1, r.Verified);
    }

    private static MeasurementDefinition? MapMeasurement(
        MeasurementDto m,
        List<EcuDefinition> ecus,
        List<ChartDefinition> charts,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(m.Id))
        {
            errors.Add("Messwert ohne id.");
            return null;
        }

        var prefix = $"Messwert '{m.Id}'";
        var ecu = ecus.FirstOrDefault(x => x.Id == m.Ecu);
        if (ecu is null)
        {
            errors.Add($"{prefix}: unbekanntes Steuergerät '{m.Ecu}'.");
            return null;
        }

        var block = m.Block is null ? null : ecu.FindBlock(m.Block);
        if (block is null)
        {
            errors.Add($"{prefix}: Block '{m.Block}' fehlt in '{ecu.Id}'.");
            return null;
        }

        if (m.Offset < 0 || m.Offset + ValueCodec.SizeOf(m.Type) > block.ResponseLength)
        {
            errors.Add($"{prefix}: Offset {m.Offset} ({m.Type}) liegt außerhalb von Block '{block.Id}' ({block.ResponseLength} Byte).");
        }

        if (m.Factor == 0 || double.IsNaN(m.Factor))
        {
            errors.Add($"{prefix}: factor darf nicht 0 sein.");
        }

        if (m.Type == RawType.Vag ? !VagFormula.IsKnown(m.Formula) : m.Formula != 0)
        {
            errors.Add($"{prefix}: formula {m.Formula} passt nicht zum Typ {m.Type}.");
        }

        if (m.Max <= m.Min)
        {
            errors.Add($"{prefix}: max muss größer als min sein.");
        }

        if (string.IsNullOrWhiteSpace(m.Name) || m.Unit is null)
        {
            errors.Add($"{prefix}: name und unit sind Pflicht.");
        }

        if (m.Chart is not null && charts.All(c => c.Id != m.Chart))
        {
            errors.Add($"{prefix}: unbekanntes Diagramm '{m.Chart}'.");
        }

        return new MeasurementDefinition
        {
            Id = m.Id,
            Name = m.Name ?? m.Id,
            Group = m.Group ?? ecu.Id,
            Chart = m.Chart,
            Unit = m.Unit ?? string.Empty,
            EcuId = ecu.Id,
            BlockId = block.Id,
            Offset = m.Offset,
            Type = m.Type,
            Factor = m.Factor,
            Add = m.Add,
            Formula = m.Formula,
            Decimals = m.Decimals,
            Min = m.Min,
            Max = m.Max,
            Verified = m.Verified,
            SimSignal = m.Sim,
            SimulatorOnly = block.SimulatorOnly,
        };
    }

    private static void Require(string? value, string name, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"Pflichtfeld '{name}' fehlt.");
        }
    }

    private static byte TryByte(string? text, string what, List<string> errors)
    {
        try
        {
            return Hex.ParseByte(text ?? string.Empty);
        }
        catch (FormatException ex)
        {
            errors.Add($"{what}: {ex.Message}");
            return 0;
        }
    }

    private static byte[] TryHex(string? text, string what, List<string> errors)
    {
        try
        {
            var bytes = Hex.Parse(text ?? string.Empty);
            if (bytes.Length == 0)
            {
                errors.Add($"{what}: leer.");
            }

            return bytes;
        }
        catch (FormatException ex)
        {
            errors.Add($"{what}: {ex.Message}");
            return [];
        }
    }

    // ---- JSON-DTOs -------------------------------------------------------------------------

    private sealed class ProfileDto
    {
        public int SchemaVersion { get; set; }

        public string? Id { get; set; }

        public string? Name { get; set; }

        public string? Description { get; set; }

        public string? Disclaimer { get; set; }

        public List<LineDto>? Lines { get; set; }

        public List<EcuDto>? Ecus { get; set; }

        public List<ChartDto>? Charts { get; set; }

        public List<MeasurementDto>? Measurements { get; set; }
    }

    private sealed class LineDto
    {
        public string? Id { get; set; }

        public int BaudRate { get; set; }

        public SerialParity Parity { get; set; }

        public int? DataBits { get; set; }

        public int? StopBits { get; set; }

        public WakeupMode Wakeup { get; set; }

        public int? WakeupLowMs { get; set; }

        public int? WakeupHighMs { get; set; }

        public int? IdleBeforeWakeupMs { get; set; }

        public int? ResponseTimeoutMs { get; set; }

        public int? PendingTimeoutMs { get; set; }

        public int? InterByteTimeoutMs { get; set; }

        public int? MinRequestGapMs { get; set; }

        public int? SessionTimeoutMs { get; set; }

        public int? KeepAliveIntervalMs { get; set; }
    }

    private sealed class EcuDto
    {
        public string? Id { get; set; }

        public string? Name { get; set; }

        public string? ShortName { get; set; }

        public string? Description { get; set; }

        public EcuProtocol Protocol { get; set; }

        public string? Address { get; set; }

        public string? Tester { get; set; }

        public string? Line { get; set; }

        public string? DiagnosticSession { get; set; }

        public bool Verified { get; set; }

        public string? Source { get; set; }

        public IdentDto? Ident { get; set; }

        public List<BlockDto>? Blocks { get; set; }

        public FaultsDto? Faults { get; set; }

        public RecordDto? Odometer { get; set; }

        public RecordDto? Vin { get; set; }
    }

    private sealed class RecordDto
    {
        public string? Request { get; set; }

        public int? EchoLength { get; set; }

        public int ResponseLength { get; set; }

        public int Offset { get; set; }

        public int? Length { get; set; }

        public RawType? Type { get; set; }

        public double? Factor { get; set; }

        public bool Verified { get; set; }
    }

    private sealed class IdentDto
    {
        public string? Request { get; set; }

        public int? EchoLength { get; set; }

        public int ResponseLength { get; set; }

        public List<IdentFieldDto>? Fields { get; set; }
    }

    private sealed class IdentFieldDto
    {
        public string? Name { get; set; }

        public int Offset { get; set; }

        public int Length { get; set; }

        public IdentEncoding Encoding { get; set; }
    }

    private sealed class BlockDto
    {
        public string? Id { get; set; }

        public string? Request { get; set; }

        public int? EchoLength { get; set; }

        public int ResponseLength { get; set; }

        public bool Verified { get; set; }

        public bool SimulatorOnly { get; set; }
    }

    private sealed class FaultsDto
    {
        public string? Read { get; set; }

        public string? Clear { get; set; }

        public string? Environment { get; set; }

        public DtcFormat Format { get; set; }

        public bool Verified { get; set; }
    }

    private sealed class ChartDto
    {
        public string? Id { get; set; }

        public string? Title { get; set; }

        public string? Unit { get; set; }
    }

    private sealed class MeasurementDto
    {
        public string? Id { get; set; }

        public string? Name { get; set; }

        public string? Group { get; set; }

        public string? Chart { get; set; }

        public string? Unit { get; set; }

        public string? Ecu { get; set; }

        public string? Block { get; set; }

        public int Offset { get; set; }

        public RawType Type { get; set; }

        public double Factor { get; set; } = 1.0;

        public double Add { get; set; }

        public int Formula { get; set; }

        public int Decimals { get; set; }

        public double Min { get; set; }

        public double Max { get; set; } = 100;

        public bool Verified { get; set; }

        public string? Sim { get; set; }
    }
}
