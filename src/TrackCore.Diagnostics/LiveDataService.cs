using System.Diagnostics;
using System.Runtime.CompilerServices;
using TrackCore.Core.Profiles;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;

namespace TrackCore.Diagnostics;

/// <summary>Ein Abfragezyklus der Live-Daten.</summary>
public sealed record LiveSample(
    DateTimeOffset Time,
    double Seconds,
    int Cycle,
    IReadOnlyDictionary<string, double> Values,
    IReadOnlyDictionary<string, string> Errors,
    TimeSpan CycleDuration);

/// <summary>Liest einen Messwertblock und prüft Antwortlänge und Echo.</summary>
public static class BlockReader
{
    public static async Task<byte[]> ReadAsync(
        DiagnosticBus bus,
        EcuDefinition ecu,
        DataBlockDefinition block,
        CancellationToken cancellationToken,
        int? retries = null)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(block);
        var reply = await bus.RequestAsync(ecu, block.Request, cancellationToken, retries).ConfigureAwait(false);
        var payload = reply.PayloadAfterEcho(block.EchoLength);
        if (payload.Length < block.ResponseLength)
        {
            throw new UnexpectedResponseException(
                $"Block {block.Id} von {ecu.Id}: {payload.Length} Byte statt erwarteter {block.ResponseLength}.");
        }

        return payload;
    }
}

/// <summary>
/// Fragt ausgewählte Messwerte zyklisch ab. Werte aus demselben Block werden mit einer
/// einzigen Anfrage gelesen; Blöcke werden nach Leitung sortiert, damit möglichst selten
/// zwischen DS2 (9600 8E1) und KWP (10400 8N1) umgeschaltet wird.
/// </summary>
public sealed class LiveDataService(DiagnosticBus bus)
{
    public async IAsyncEnumerable<LiveSample> RunAsync(
        IReadOnlyList<MeasurementDefinition> selection,
        TimeSpan interval,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);

        // Modellgrößen (Abgastemperatur, Drehmoment …) gibt es nur im Simulator – am echten
        // Fahrzeug wird der Block gar nicht erst angefragt.
        var simulated = bus.Transport.IsSimulated;
        var unavailable = selection.Where(m => m.SimulatorOnly && !simulated).ToList();
        var plan = selection
            .Where(m => simulated || !m.SimulatorOnly)
            .GroupBy(m => (m.EcuId, m.BlockId))
            .Select(g =>
            {
                var ecu = bus.Profile.GetEcu(g.Key.EcuId);
                var block = ecu.FindBlock(g.Key.BlockId)
                            ?? throw new KeyNotFoundException($"Block {g.Key.BlockId} fehlt in {ecu.Id}.");
                return (Ecu: ecu, Block: block, Measurements: g.ToList());
            })
            .OrderBy(p => p.Ecu.LineId, StringComparer.Ordinal)
            .ThenBy(p => p.Ecu.Id, StringComparer.Ordinal)
            .ToList();

        var clock = Stopwatch.StartNew();
        var cycle = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            var cycleStart = clock.Elapsed;
            var values = new Dictionary<string, double>(StringComparer.Ordinal);
            var errors = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var m in unavailable)
            {
                errors[m.Id] = "nur im Simulator";
            }

            foreach (var (ecu, block, measurements) in plan)
            {
                var outcome = await ReadSafeAsync(ecu, block, cancellationToken).ConfigureAwait(false);
                if (outcome.Cancelled)
                {
                    yield break;
                }

                foreach (var measurement in measurements)
                {
                    if (outcome.Data is { } data)
                    {
                        values[measurement.Id] = ValueCodec.Decode(data, measurement);
                    }
                    else
                    {
                        errors[measurement.Id] = outcome.Error ?? "Fehler";
                    }
                }
            }

            cycle++;
            var duration = clock.Elapsed - cycleStart;
            yield return new LiveSample(DateTimeOffset.Now, clock.Elapsed.TotalSeconds, cycle, values, errors, duration);

            var wait = interval - duration;
            if (plan.Count == 0 && wait < TimeSpan.FromMilliseconds(200))
            {
                wait = TimeSpan.FromMilliseconds(200); // nichts abzufragen: nicht im Leerlauf kreiseln
            }

            if (wait > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    yield break;
                }
            }
        }
    }

    private async Task<(byte[]? Data, string? Error, bool Cancelled)> ReadSafeAsync(
        EcuDefinition ecu,
        DataBlockDefinition block,
        CancellationToken cancellationToken)
    {
        try
        {
            var data = await BlockReader.ReadAsync(bus, ecu, block, cancellationToken).ConfigureAwait(false);
            return (data, null, false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return (null, null, true);
        }
        catch (DiagnosticException ex)
        {
            return (null, ex.Message, false);
        }
    }
}
