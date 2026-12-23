using System.Diagnostics;
using TrackCore.Core.Profiles;
using TrackCore.Core.Tracing;
using TrackCore.Core.Transport;
using TrackCore.Protocols.Ds2;
using TrackCore.Protocols.Kwp;
using TrackCore.Protocols.Link;

namespace TrackCore.Protocols.Bus;

/// <summary>
/// Zentrale Zugriffsstelle auf die K-Line. Sorgt dafür, dass
/// <list type="bullet">
/// <item>immer nur eine Anfrage gleichzeitig auf der Leitung ist,</item>
/// <item>Baudrate/Parität passend zum Steuergerät umgeschaltet werden (DS2 9600 8E1, KWP 10400 8N1),</item>
/// <item>KWP-Sitzungen per Fast-Init aufgebaut und per TesterPresent gehalten werden,</item>
/// <item>jede Anfrage vorher gegen die <see cref="RequestPolicy"/> geprüft wird,</item>
/// <item>Störungen begrenzt wiederholt werden.</item>
/// </list>
/// </summary>
public sealed class DiagnosticBus : IAsyncDisposable
{
    private const int SessionMarginMs = 500;

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ITraceSink _trace;
    private readonly Ds2Client _ds2;
    private readonly KwpClient _kwp;
    private readonly BusStatisticsCounter _stats = new();
    private readonly Dictionary<string, KwpSessionState> _sessions = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _lifetime = new();
    private LineSettings? _currentLine;
    private long _lastExchangeEnd;
    private Task? _keepAliveTask;
    private bool _connected;
    private volatile bool _safeRead;

    public DiagnosticBus(IKLineTransport transport, VehicleProfile profile, ITraceSink? trace = null, BusOptions? options = null)
    {
        Transport = transport ?? throw new ArgumentNullException(nameof(transport));
        Profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _trace = trace ?? NullTraceSink.Instance;
        Options = options ?? new BusOptions();
        _safeRead = Options.SafeRead;
        Link = new KLineLink(transport, _trace, Options.EchoMode);
        _ds2 = new Ds2Client(Link, _trace);
        _kwp = new KwpClient(Link, _trace);
    }

    public IKLineTransport Transport { get; }

    public VehicleProfile Profile { get; }

    public BusOptions Options { get; }

    public KLineLink Link { get; }

    public bool IsConnected => _connected;

    /// <summary>
    /// Nur-Lesen-Schutz: Am echten Fahrzeug geht nur <see cref="RequestPolicy.SafeRead"/> auf die Leitung,
    /// auch wenn eine Anfrage eine höhere Freigabe mitbringt. Im Simulator ohne Wirkung.
    /// </summary>
    public bool SafeRead
    {
        get => _safeRead;
        set => _safeRead = value;
    }

    public BusStatistics Statistics => _stats.Snapshot();

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (_connected)
        {
            return;
        }

        var first = Profile.Lines.Values.First();
        await Transport.OpenAsync(first, cancellationToken).ConfigureAwait(false);
        _currentLine = first;
        _connected = true;
        _trace.Write(TraceKind.Line, "BUS", ReadOnlySpan<byte>.Empty, $"Verbunden über {Transport.Name}: {first.Describe()}");

        if (Options.KeepAlive)
        {
            _keepAliveTask = Task.Run(() => KeepAliveLoopAsync(_lifetime.Token), CancellationToken.None);
        }
    }

    public async Task DisconnectAsync()
    {
        if (!_connected)
        {
            return;
        }

        await _lifetime.CancelAsync().ConfigureAwait(false);
        if (_keepAliveTask is not null)
        {
            try
            {
                await _keepAliveTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            // Höflich abmelden (best effort, kurze Wartezeit).
            foreach (var state in _sessions.Values.Where(s => s.Active).ToList())
            {
                var ecu = state.Ecu;
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                    var line = Profile.GetLine(ecu);
                    await EnsureLineAsync(line, cts.Token).ConfigureAwait(false);
                    await _kwp.RequestAsync(ecu.Address, ecu.TesterAddress, new[] { KwpCodes.StopCommunication }, line, ecu.Id, cts.Token)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is DiagnosticException or OperationCanceledException)
                {
                    // Nicht kritisch: die Sitzung läuft im Steuergerät nach P3max ohnehin ab.
                }

                state.Active = false;
            }

            await Transport.CloseAsync().ConfigureAwait(false);
            _connected = false;
            _currentLine = null;
            _trace.Write(TraceKind.Line, "BUS", ReadOnlySpan<byte>.Empty, "Verbindung getrennt.");
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Sendet eine Anfrage an ein Steuergerät und gibt die positive Antwort zurück.
    /// Blockierte Anfragen werfen <see cref="RequestBlockedException"/>, ohne dass etwas gesendet wird.
    /// <paramref name="elevation"/> ersetzt die Grundeinstellung für genau diese eine Anfrage
    /// (z. B. <see cref="RequestPolicy.FaultClear"/> nach Bestätigung durch den Benutzer).
    /// </summary>
    public async Task<EcuReply> RequestAsync(
        EcuDefinition ecu,
        ReadOnlyMemory<byte> request,
        CancellationToken cancellationToken,
        int? retries = null,
        RequestPolicy? elevation = null)
    {
        ArgumentNullException.ThrowIfNull(ecu);
        try
        {
            (elevation ?? Options.Policy).EnsureAllowed(ecu.Protocol, request.Span, Transport.IsSimulated);
            if (_safeRead && !Transport.IsSimulated)
            {
                RequestPolicy.SafeRead.EnsureAllowed(ecu.Protocol, request.Span);
            }
        }
        catch (RequestBlockedException ex)
        {
            _stats.Blocked();
            _trace.Error(ecu.Id, ex.Message);
            throw;
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Erst nach dem Warten prüfen: In der Zwischenzeit kann getrennt worden sein.
            if (!_connected)
            {
                throw new NotConnectedException();
            }

            return await RequestCoreAsync(ecu, request, retries ?? Options.Retries, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Erzwingt beim nächsten Zugriff einen neuen Verbindungsaufbau (Fast-Init).</summary>
    public void ResetSessions()
    {
        foreach (var state in _sessions.Values)
        {
            state.Active = false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
        _lifetime.Dispose();

        // _lock bleibt bestehen: Wartende Anfragen bekommen so „Nicht verbunden“ statt einer ObjectDisposedException.
    }

    private async Task<EcuReply> RequestCoreAsync(EcuDefinition ecu, ReadOnlyMemory<byte> request, int retries, CancellationToken cancellationToken)
    {
        var line = Profile.GetLine(ecu);
        var attempt = 0;
        while (true)
        {
            try
            {
                await EnsureLineAsync(line, cancellationToken).ConfigureAwait(false);
                if (ecu.Protocol == EcuProtocol.Kwp2000 && !line.Sessionless)
                {
                    await EnsureKwpSessionAsync(ecu, line, cancellationToken).ConfigureAwait(false);
                }

                await RespectGapAsync(line, cancellationToken).ConfigureAwait(false);
                _stats.Request();
                var stopwatch = Stopwatch.StartNew();
                byte[] data;
                if (ecu.Protocol == EcuProtocol.Ds2)
                {
                    var response = await _ds2.RequestAsync(ecu.Address, request, line, ecu.Id, cancellationToken).ConfigureAwait(false);
                    if (!response.IsOk)
                    {
                        throw new Ds2StatusException(response.Status);
                    }

                    data = response.Payload;
                }
                else
                {
                    var response = await _kwp.RequestAsync(ecu.Address, ecu.TesterAddress, request, line, ecu.Id, cancellationToken)
                        .ConfigureAwait(false);
                    Touch(ecu);
                    data = response[1..];
                }

                MarkExchangeEnd();
                _stats.Response(stopwatch.Elapsed);
                return new EcuReply(ecu, request.ToArray(), data, stopwatch.Elapsed);
            }
            catch (DiagnosticException ex)
            {
                MarkExchangeEnd();
                _stats.Error(ex);
                if (ecu.Protocol == EcuProtocol.Kwp2000 && ex is EcuTimeoutException)
                {
                    // Nach einem Timeout ist unklar, ob die Sitzung noch lebt: neu aufbauen.
                    Session(ecu).Active = false;
                }

                if (!ex.IsTransient || attempt >= retries || cancellationToken.IsCancellationRequested)
                {
                    _trace.Error(ecu.Id, ex.Message);
                    throw;
                }

                attempt++;
                _stats.Retry();
                _trace.Warning(ecu.Id, $"Wiederholung {attempt}/{retries}: {ex.Message}");
                await Task.Delay(Math.Max(line.MinRequestGapMs, 50), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task EnsureLineAsync(LineSettings line, CancellationToken cancellationToken)
    {
        if (_currentLine is not null && _currentLine.IsSameWire(line))
        {
            _currentLine = line;
            return;
        }

        await Transport.ConfigureAsync(line, cancellationToken).ConfigureAwait(false);
        _currentLine = line;
        Link.DiscardInput();
        _trace.Write(TraceKind.Line, "BUS", ReadOnlySpan<byte>.Empty, $"Leitung umgeschaltet: {line.Describe()}");
    }

    private async Task EnsureKwpSessionAsync(EcuDefinition ecu, LineSettings line, CancellationToken cancellationToken)
    {
        var state = Session(ecu);
        if (state.Active && ElapsedMs(state.LastActivity) < line.SessionTimeoutMs - SessionMarginMs)
        {
            return;
        }

        state.Active = false;
        await _kwp.StartCommunicationAsync(ecu.Address, ecu.TesterAddress, line, ecu.Id, cancellationToken).ConfigureAwait(false);
        state.Active = true;
        Touch(ecu);
        MarkExchangeEnd();

        if (ecu.DiagnosticSession is { } session)
        {
            byte[] request = [KwpCodes.StartDiagnosticSession, session];
            Options.Policy.EnsureAllowed(ecu.Protocol, request);
            await RespectGapAsync(line, cancellationToken).ConfigureAwait(false);
            await _kwp.RequestAsync(ecu.Address, ecu.TesterAddress, request, line, ecu.Id, cancellationToken).ConfigureAwait(false);
            Touch(ecu);
            MarkExchangeEnd();
        }
    }

    private async Task KeepAliveLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            if (!await _lock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            {
                continue; // Bus ist beschäftigt – das hält die Sitzung ohnehin aktiv.
            }

            try
            {
                foreach (var state in _sessions.Values)
                {
                    if (!state.Active)
                    {
                        continue;
                    }

                    var ecu = state.Ecu;
                    var line = Profile.GetLine(ecu);
                    var idle = ElapsedMs(state.LastActivity);
                    if (idle >= line.SessionTimeoutMs - SessionMarginMs)
                    {
                        state.Active = false;
                        continue;
                    }

                    if (idle < line.KeepAliveIntervalMs)
                    {
                        continue;
                    }

                    try
                    {
                        await EnsureLineAsync(line, cancellationToken).ConfigureAwait(false);
                        await RespectGapAsync(line, cancellationToken).ConfigureAwait(false);
                        await _kwp.RequestAsync(ecu.Address, ecu.TesterAddress, new[] { KwpCodes.TesterPresent }, line, ecu.Id, cancellationToken)
                            .ConfigureAwait(false);
                        Touch(ecu);
                    }
                    catch (DiagnosticException ex)
                    {
                        state.Active = false;
                        _stats.Error(ex);
                        _trace.Warning(ecu.Id, $"TesterPresent fehlgeschlagen – Sitzung wird neu aufgebaut: {ex.Message}");
                    }
                    finally
                    {
                        MarkExchangeEnd();
                    }
                }
            }
            finally
            {
                _lock.Release();
            }
        }
    }

    private async Task RespectGapAsync(LineSettings line, CancellationToken cancellationToken)
    {
        var elapsed = ElapsedMs(Interlocked.Read(ref _lastExchangeEnd));
        var wait = line.MinRequestGapMs - elapsed;
        if (wait > 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(wait), cancellationToken).ConfigureAwait(false);
        }
    }

    private KwpSessionState Session(EcuDefinition ecu)
    {
        if (!_sessions.TryGetValue(ecu.Id, out var state))
        {
            state = new KwpSessionState(ecu);
            _sessions[ecu.Id] = state;
        }

        return state;
    }

    private void Touch(EcuDefinition ecu) => Session(ecu).LastActivity = Stopwatch.GetTimestamp();

    private void MarkExchangeEnd() => Interlocked.Exchange(ref _lastExchangeEnd, Stopwatch.GetTimestamp());

    private static double ElapsedMs(long timestamp) =>
        timestamp == 0 ? double.MaxValue : Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;

    private sealed class KwpSessionState(EcuDefinition ecu)
    {
        public EcuDefinition Ecu { get; } = ecu;

        public bool Active { get; set; }

        public long LastActivity { get; set; }
    }
}
