using E46.Core.Profiles;
using E46.Core.Transport;
using E46.Protocols.Ds2;
using E46.Protocols.Kwp;

namespace E46.Simulator;

/// <summary>Liefert die Nutzdaten eines Messwertblocks aus dem Motormodell.</summary>
public sealed class SimSignalSource(VehicleProfile profile, EngineModel engine)
{
    public EngineModel Engine { get; } = engine;

    public byte[] BuildBlock(EcuDefinition ecu, DataBlockDefinition block)
    {
        ArgumentNullException.ThrowIfNull(ecu);
        ArgumentNullException.ThrowIfNull(block);
        var data = new byte[block.ResponseLength];
        var snapshot = Engine.Snapshot();
        foreach (var measurement in profile.MeasurementsInBlock(ecu.Id, block.Id))
        {
            if (measurement.SimSignal is { } signal && snapshot.TryGetValue(signal, out var value))
            {
                ValueCodec.Encode(data, measurement, value);
            }
        }

        return data;
    }
}

/// <summary>Basisklasse eines simulierten Steuergeräts.</summary>
public abstract class VirtualEcu
{
    private long _requests;

    protected VirtualEcu(EcuDefinition definition, LineSettings line, SimSignalSource signals, IReadOnlyDictionary<string, string> identValues)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        Line = line ?? throw new ArgumentNullException(nameof(line));
        Signals = signals ?? throw new ArgumentNullException(nameof(signals));
        IdentBytes = IdentCodec.Encode(definition.Ident, identValues);
    }

    public EcuDefinition Definition { get; }

    public LineSettings Line { get; }

    public byte[] IdentBytes { get; }

    public long RequestsHandled => Interlocked.Read(ref _requests);

    public abstract TimeSpan ResponseLatency { get; }

    protected SimSignalSource Signals { get; }

    /// <summary>Verarbeitet eine Anfrage (Nutzdaten ohne Rahmen). null = keine Antwort.</summary>
    public byte[]? Handle(ReadOnlySpan<byte> request, long timestamp)
    {
        Interlocked.Increment(ref _requests);
        return HandleCore(request, timestamp);
    }

    /// <summary>Die Leitung wurde gereizt (Fast-Init).</summary>
    public virtual void OnWakeup(long timestamp)
    {
    }

    protected abstract byte[]? HandleCore(ReadOnlySpan<byte> request, long timestamp);

    /// <summary>Sucht einen Block, dessen Anfrage exakt passt.</summary>
    protected DataBlockDefinition? FindBlock(ReadOnlySpan<byte> request)
    {
        foreach (var block in Definition.Blocks)
        {
            if (request.SequenceEqual(block.Request))
            {
                return block;
            }
        }

        return null;
    }
}

/// <summary>Simuliertes DS2-Steuergerät (GM5, LSZ, Kombi). Kein Sitzungsaufbau nötig.</summary>
public sealed class SimDs2Ecu(
    EcuDefinition definition,
    LineSettings line,
    SimSignalSource signals,
    IReadOnlyDictionary<string, string> identValues,
    TimeSpan latency)
    : VirtualEcu(definition, line, signals, identValues)
{
    public override TimeSpan ResponseLatency => latency;

    protected override byte[]? HandleCore(ReadOnlySpan<byte> request, long timestamp)
    {
        if (request.SequenceEqual(Definition.Ident.Request))
        {
            return [Ds2Status.Ok, .. IdentBytes];
        }

        if (FindBlock(request) is { } block)
        {
            return [Ds2Status.Ok, .. Signals.BuildBlock(Definition, block)];
        }

        return [Ds2Status.UnknownCommand];
    }
}

/// <summary>
/// Simuliertes KWP2000-Steuergerät (DDE 5.0): antwortet erst nach Fast-Init + StartCommunication,
/// verwirft die Sitzung nach P3max ohne Anfrage, kennt Ident, Messwertblöcke und TesterPresent.
/// </summary>
public sealed class SimKwpEcu(
    EcuDefinition definition,
    LineSettings line,
    SimSignalSource signals,
    IReadOnlyDictionary<string, string> identValues,
    TimeSpan latency,
    TimeSpan wakeupWindow,
    TimeProvider time)
    : VirtualEcu(definition, line, signals, identValues)
{
    private readonly Lock _gate = new();
    private long _wakeupAt;
    private long _lastRequest;
    private bool _active;

    public override TimeSpan ResponseLatency => latency;

    public bool CommunicationActive
    {
        get
        {
            lock (_gate)
            {
                return _active;
            }
        }
    }

    public override void OnWakeup(long timestamp)
    {
        lock (_gate)
        {
            _wakeupAt = timestamp;
            _active = false;
        }
    }

    protected override byte[]? HandleCore(ReadOnlySpan<byte> request, long timestamp)
    {
        lock (_gate)
        {
            var sid = request[0];
            if (sid == KwpCodes.StartCommunication)
            {
                if (_wakeupAt == 0 || time.GetElapsedTime(_wakeupAt, timestamp) > wakeupWindow)
                {
                    return null; // ohne vorherige Reizung keine Reaktion
                }

                _wakeupAt = 0;
                _active = true;
                _lastRequest = timestamp;
                return [0xC1, 0xEF, 0x8F];
            }

            if (!_active)
            {
                return null;
            }

            if (time.GetElapsedTime(_lastRequest, timestamp) > TimeSpan.FromMilliseconds(Line.SessionTimeoutMs))
            {
                _active = false; // P3max überschritten: Sitzung verworfen
                return null;
            }

            _lastRequest = timestamp;
            switch (sid)
            {
                case KwpCodes.StopCommunication:
                    _active = false;
                    return [0xC2];

                case KwpCodes.TesterPresent:
                    return request.Length > 1 && request[1] == 0x02 ? null : [0x7E];

                case KwpCodes.StartDiagnosticSession:
                    if (request.Length < 2)
                    {
                        return Negative(sid, KwpCodes.NrcSubFunctionNotSupported);
                    }

                    return request[1] switch
                    {
                        KwpCodes.DefaultSession => [0x50, KwpCodes.DefaultSession],
                        KwpCodes.ProgrammingSession => Negative(sid, KwpCodes.NrcConditionsNotCorrect),
                        _ => Negative(sid, KwpCodes.NrcSubFunctionNotSupported),
                    };
            }

            if (request.SequenceEqual(Definition.Ident.Request))
            {
                return Positive(request, Definition.Ident.EchoLength, IdentBytes);
            }

            if (FindBlock(request) is { } block)
            {
                return Positive(request, block.EchoLength, Signals.BuildBlock(Definition, block));
            }

            return sid is KwpCodes.ReadDataByLocalIdentifier or KwpCodes.ReadEcuIdentification
                or KwpCodes.ReadDataByCommonIdentifier
                ? Negative(sid, KwpCodes.NrcRequestOutOfRange)
                : Negative(sid, KwpCodes.NrcServiceNotSupported);
        }
    }

    private static byte[] Positive(ReadOnlySpan<byte> request, int echoLength, byte[] payload)
    {
        var echo = request.Slice(1, Math.Min(echoLength, request.Length - 1));
        return [(byte)(request[0] + KwpCodes.PositiveResponseOffset), .. echo, .. payload];
    }

    private static byte[] Negative(byte sid, byte code) => [KwpCodes.NegativeResponse, sid, code];
}
