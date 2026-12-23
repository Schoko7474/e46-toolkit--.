using TrackCore.Core.Profiles;
using TrackCore.Core.Tracing;
using TrackCore.Core.Transport;
using TrackCore.Core.Vehicles;
using TrackCore.Protocols.Bus;
using TrackCore.Simulator;

namespace TrackCore.Tests;

/// <summary>Programmierbarer Transport für Link-Tests (ohne Simulator).</summary>
internal sealed class ScriptedTransport : IKLineTransport
{
    private readonly ByteQueue _rx = new();

    public List<byte[]> Writes { get; } = [];

    public bool Echo { get; set; } = true;

    /// <summary>Antwort auf ein geschriebenes Telegramm (null = keine Antwort).</summary>
    public Func<byte[], byte[]?>? Responder { get; set; }

    /// <summary>Verfälscht das Echo (z. B. für Kollisionstests).</summary>
    public Func<byte[], byte[]>? EchoFilter { get; set; }

    public string Name => "Skript";

    /// <summary>False: verhält sich gegenüber dem Bus wie ein echtes Kabel (für Sperr-Tests).</summary>
    public bool Simulated { get; set; } = true;

    public bool IsSimulated => Simulated;

    public bool IsOpen { get; private set; }

    public LineSettings? CurrentSettings { get; private set; }

    public int Wakeups { get; private set; }

    public Task OpenAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        IsOpen = true;
        CurrentSettings = settings;
        return Task.CompletedTask;
    }

    public Task ConfigureAsync(LineSettings settings, CancellationToken cancellationToken)
    {
        CurrentSettings = settings;
        return Task.CompletedTask;
    }

    public Task CloseAsync()
    {
        IsOpen = false;
        return Task.CompletedTask;
    }

    public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        var bytes = data.ToArray();
        Writes.Add(bytes);
        if (Echo)
        {
            _rx.Enqueue(EchoFilter?.Invoke(bytes) ?? bytes);
        }

        if (Responder?.Invoke(bytes) is { } response)
        {
            _rx.Enqueue(response);
        }

        return Task.CompletedTask;
    }

    public void Inject(byte[] bytes) => _rx.Enqueue(bytes);

    public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken) =>
        _rx.ReadAsync(buffer, timeout, cancellationToken);

    public Task SendWakeupAsync(TimeSpan low, TimeSpan high, CancellationToken cancellationToken)
    {
        Wakeups++;
        return Task.CompletedTask;
    }

    public void DiscardInput() => _rx.Clear();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Gemeinsame Bausteine für Simulator-Tests.</summary>
/// <summary>Uhr, die nur auf Befehl weiterläuft (Motor- und Karosseriemodell rechnen dann genau so weit).</summary>
internal sealed class ManualTime : TimeProvider
{
    private long _ticks = 1;

    public override long GetTimestamp() => _ticks;

    public void Advance(TimeSpan duration) => _ticks += (long)(duration.TotalSeconds * TimestampFrequency);
}

internal static class TestVehicle
{
    /// <summary>Standardprofil mit kurzen Wartezeiten, damit Tests schnell laufen.</summary>
    public static VehicleProfile FastProfile(int sessionTimeoutMs = 5000, int keepAliveMs = 2000, VehicleSpec? vehicle = null)
    {
        var profile = vehicle is null ? ProfileLoader.LoadDefault() : ProfileLoader.Load(vehicle);
        var lines = profile.Lines.ToDictionary(
            kv => kv.Key,
            kv => kv.Value with
            {
                ResponseTimeoutMs = 250,
                IdleBeforeWakeupMs = 20,
                MinRequestGapMs = 5,
                SessionTimeoutMs = sessionTimeoutMs,
                KeepAliveIntervalMs = keepAliveMs,
            });
        return new VehicleProfile
        {
            Id = profile.Id,
            Name = profile.Name,
            Lines = lines,
            Ecus = profile.Ecus,
            Measurements = profile.Measurements,
            Charts = profile.Charts,
        };
    }

    public static SimulatorOptions FastSimulator(EngineScenario scenario = EngineScenario.Idle, VehicleSpec? vehicle = null) => new()
    {
        Vehicle = vehicle ?? VehicleCatalog.Default,
        SimulateWireTiming = false,
        KwpResponseLatencyMs = 2,
        Ds2ResponseLatencyMs = 2,
        InitialScenario = scenario,
    };

    public static async Task<(DiagnosticBus Bus, VirtualKLineBus Sim, TraceBuffer Trace)> ConnectAsync(
        VehicleProfile? profile = null,
        SimulatorOptions? simulator = null,
        BusOptions? options = null)
    {
        profile ??= FastProfile();
        var sim = SimulatedVehicle.Create(profile, simulator ?? FastSimulator());
        var trace = new TraceBuffer();
        var bus = new DiagnosticBus(sim, profile, trace, options ?? new BusOptions { KeepAlive = false });
        await bus.ConnectAsync(TestContext.Current.CancellationToken);
        return (bus, sim, trace);
    }
}
