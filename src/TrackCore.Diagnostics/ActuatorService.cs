using System.Buffers.Binary;
using System.Diagnostics;
using TrackCore.Core.Profiles;
using TrackCore.Core.Service;
using TrackCore.Core.Vehicles;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;
using TrackCore.Protocols.Kwp;

namespace TrackCore.Diagnostics;

/// <summary>Ergebnis einer Stellgliedprüfung.</summary>
/// <param name="Stopped">Vorzeitig vom Benutzer beendet.</param>
/// <param name="RpmBefore">Drehzahl vor der Ansteuerung.</param>
/// <param name="RpmDrop">Drehzahlabfall während der Ansteuerung (nur Zylinder-Selektivtest).</param>
/// <param name="ReturnError">Das Stellglied ließ sich nicht ausdrücklich zurückgeben (null = zurückgegeben).</param>
public sealed record ActuatorRun(ActuatorTest Test, ActuatorLevel Level, bool Stopped, double? RpmBefore, double? RpmDrop, string? ReturnError);

/// <summary>Lernwert vor und nach dem Zurücksetzen (null = am Fahrzeug nicht lesbar).</summary>
public sealed record AdaptationResult(AdaptationReset Adaptation, double? Before, double? After);

/// <summary>
/// Stellgliedprüfungen und Lernwerte. Ablauf immer gleich: Motorzustand messen, am Fahrzeug den aktuellen Stellwert nur
/// lesen (kennt das Steuergerät die Kennung und passt die Länge?), dann ansteuern, während der Prüfung weiter messen und
/// das Stellglied in jedem Fall an das Steuergerät zurückgeben.
/// </summary>
public sealed class ActuatorService(DiagnosticBus bus, VehicleSpec vehicle)
{
    private const double StoppedRpm = 50;
    private const double IdleMinRpm = 400;
    private const double IdleMaxRpm = 1300;
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);

    private bool Simulated => bus.Transport.IsSimulated;

    /// <summary>Weg der Prüfung an der aktuellen Verbindung, mit Begründung, wenn sie gesperrt ist.</summary>
    public (ActuatorWire Wire, string? Reason) WireFor(ActuatorTest test) => Simulated
        ? (test.Lid == 0 ? ActuatorWire.Model : ActuatorWire.Kwp, null)
        : WorkshopCatalog.LiveWire(test, vehicle);

    /// <param name="step">Zeit zwischen zwei Stellwerten beim Takten. Tests verkürzen sie, dann zählen drei Schritte statt der Prüfdauer.</param>
    public async Task<ActuatorRun> RunAsync(ActuatorTest test, ActuatorLevel level, CancellationToken stop, TimeSpan? step = null)
    {
        ArgumentNullException.ThrowIfNull(test);
        ArgumentNullException.ThrowIfNull(level);
        var (wire, reason) = WireFor(test);
        if (wire == ActuatorWire.None)
        {
            throw new InvalidOperationException(reason);
        }

        var ecu = bus.Profile.GetEcu(test.EcuId);
        var rpmBefore = await CheckEngineAsync(test.Engine, stop).ConfigureAwait(false);
        if (!Simulated)
        {
            await ProbeAsync(ecu, test, wire, stop).ConfigureAwait(false);
        }

        var pause = step ?? TimeSpan.FromSeconds(1);
        var stopped = false;
        double? drop = null;
        string? returnError = null;
        try
        {
            if (wire == ActuatorWire.Uds)
            {
                await SendAsync(ecu, test, [KwpCodes.StartDiagnosticSession, KwpCodes.UdsExtendedSession], stop).ConfigureAwait(false);
            }

            var clock = Stopwatch.StartNew();
            for (var i = 0; step is null ? clock.Elapsed < test.Duration : i < 3; i++)
            {
                if (i < level.Values.Count || level.Values.Count > 1)
                {
                    await SendAsync(ecu, test, WorkshopCatalog.StartRequest(test, level.Values[i % level.Values.Count], wire), stop).ConfigureAwait(false);
                }

                await Task.Delay(pause, stop).ConfigureAwait(false);
                var rpm = await CheckEngineAsync(test.Engine, stop).ConfigureAwait(false);
                if (test.Id == WorkshopCatalog.InjectorCut && (clock.Elapsed >= Settle || step is not null))
                {
                    drop = Math.Max(drop ?? 0, rpmBefore - rpm ?? 0);
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            stopped = true;
        }
        finally
        {
            returnError = await ReturnControlAsync(ecu, test, wire).ConfigureAwait(false);
        }

        return new ActuatorRun(test, level, stopped, rpmBefore, drop, returnError);
    }

    /// <summary>VAG KWP1281: schaltet zum nächsten Stellglied. null = die Reihe ist zu Ende.</summary>
    /// <param name="first">Beginn der Reihe: Nur hier wird der Motorzustand gemessen, eine Messwertabfrage dazwischen könnte die Reihe abbrechen.</param>
    public async Task<int?> NextVagActuatorAsync(bool first, CancellationToken cancellationToken)
    {
        if (first)
        {
            await CheckEngineAsync(EngineCondition.Off, cancellationToken).ConfigureAwait(false);
        }

        var reply = await bus.RequestAsync(
            bus.Profile.GetEcu("DDE"), WorkshopCatalog.VagNextActuatorRequest(), cancellationToken, retries: 0, elevation: RequestPolicy.ActuatorControl).ConfigureAwait(false);
        var data = reply.PayloadAfterEcho(1);
        return data.Length >= 2 ? BinaryPrimitives.ReadUInt16BigEndian(data) : null;
    }

    /// <summary>VAG KWP1281: Reihe abbrechen. Mit dem Ende der Sitzung gibt das Steuergerät das Stellglied frei.</summary>
    public async Task StopVagActuatorsAsync()
    {
        await bus.RequestAsync(bus.Profile.GetEcu("DDE"), new[] { KwpCodes.StopCommunication }, CancellationToken.None, retries: 0).ConfigureAwait(false);
        bus.ResetSessions();
    }

    /// <summary>Lernwert zurücksetzen. Am Fahrzeug nur mit vollständig dokumentiertem Telegramm.</summary>
    public async Task<AdaptationResult> ResetAsync(AdaptationReset adaptation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(adaptation);
        var ecu = bus.Profile.GetEcu(adaptation.EcuId);
        if (!Simulated)
        {
            var (request, reason) = WorkshopCatalog.LiveReset(adaptation, vehicle);
            if (request is null)
            {
                throw new InvalidOperationException(reason);
            }

            await CheckEngineAsync(EngineCondition.Off, cancellationToken).ConfigureAwait(false);
            await bus.RequestAsync(ecu, request, cancellationToken, retries: 0, elevation: RequestPolicy.AdaptationReset).ConfigureAwait(false);
            return new AdaptationResult(adaptation, null, null);
        }

        var before = await ReadLearnedAsync(adaptation, cancellationToken).ConfigureAwait(false);
        await bus.RequestAsync(ecu, WorkshopCatalog.ResetLearnedRequest(adaptation), cancellationToken, retries: 0, elevation: RequestPolicy.SimulatedService).ConfigureAwait(false);
        return new AdaptationResult(adaptation, before, await ReadLearnedAsync(adaptation, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Gelernter Wert (nur Simulator).</summary>
    public async Task<double> ReadLearnedAsync(AdaptationReset adaptation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(adaptation);
        var ecu = bus.Profile.GetEcu(adaptation.EcuId);
        var reply = await bus.RequestAsync(ecu, WorkshopCatalog.ReadLearnedRequest(adaptation), cancellationToken).ConfigureAwait(false);
        return BinaryPrimitives.ReadInt16BigEndian(reply.PayloadAfterEcho(ecu.Protocol == EcuProtocol.Kwp2000 ? 1 : 0)) / 10.0;
    }

    /// <summary>Misst Drehzahl und Geschwindigkeit und bricht ab, wenn der Zustand nicht zur Prüfung passt.</summary>
    private async Task<double?> CheckEngineAsync(EngineCondition condition, CancellationToken cancellationToken)
    {
        var rpm = await ReadSignalAsync("rpm", cancellationToken).ConfigureAwait(false)
                  ?? throw new InvalidOperationException("Die Drehzahl ist nicht lesbar. Ohne sie wird kein Stellglied angesteuert.");
        if (await ReadSignalAsync("speed", cancellationToken).ConfigureAwait(false) is > 1)
        {
            throw new InvalidOperationException("Das Fahrzeug fährt. Stellgliedprüfungen gibt es nur im Stand.");
        }

        var problem = condition switch
        {
            EngineCondition.Off when rpm > StoppedRpm => "Der Motor läuft. Diese Prüfung braucht Zündung an und Motor aus.",
            EngineCondition.Idle when rpm < IdleMinRpm => "Der Motor steht. Diese Prüfung braucht den Motor im Leerlauf.",
            _ when rpm > IdleMaxRpm => $"Die Drehzahl ist zu hoch ({rpm:0} 1/min). Fuß vom Gas.",
            _ => null,
        };
        return problem is null ? rpm : throw new InvalidOperationException(problem);
    }

    private async Task<double?> ReadSignalAsync(string id, CancellationToken cancellationToken)
    {
        if (bus.Profile.Measurements.FirstOrDefault(m => m.Id == id) is not { } measurement || (measurement.SimulatorOnly && !Simulated))
        {
            return null;
        }

        var ecu = bus.Profile.GetEcu(measurement.EcuId);
        return ValueCodec.Decode(await BlockReader.ReadAsync(bus, ecu, bus.Profile.GetBlock(measurement), cancellationToken).ConfigureAwait(false), measurement);
    }

    /// <summary>Nur lesen: Kennt das Steuergerät die Kennung, und ist der Stellwert so lang wie dokumentiert?</summary>
    private async Task ProbeAsync(EcuDefinition ecu, ActuatorTest test, ActuatorWire wire, CancellationToken cancellationToken)
    {
        var reply = await bus.RequestAsync(ecu, WorkshopCatalog.ProbeRequest(test, wire), cancellationToken, elevation: RequestPolicy.ActuatorControl).ConfigureAwait(false);
        var length = reply.PayloadAfterEcho(2).Length;
        if (length != test.Size)
        {
            throw new UnexpectedResponseException($"{test.Name}: Das Steuergerät meldet {length} Byte statt {test.Size}. Die Kennung passt nicht zu diesem Steuergerät, es wurde nichts angesteuert.");
        }
    }

    private Task<EcuReply> SendAsync(EcuDefinition ecu, ActuatorTest test, byte[] request, CancellationToken cancellationToken) =>
        bus.RequestAsync(ecu, request, cancellationToken, retries: 0, elevation: test.Lid == 0 ? RequestPolicy.SimulatedService : RequestPolicy.ActuatorControl);

    private async Task<string?> ReturnControlAsync(EcuDefinition ecu, ActuatorTest test, ActuatorWire wire)
    {
        // Auch nach Abbruch oder Fehler, deshalb ohne das Abbruchsignal des Benutzers und mit einem zweiten Versuch.
        string? error = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                await SendAsync(ecu, test, WorkshopCatalog.StopRequest(test, wire), CancellationToken.None).ConfigureAwait(false);
                if (wire == ActuatorWire.Uds)
                {
                    await SendAsync(ecu, test, [KwpCodes.StartDiagnosticSession, KwpCodes.UdsDefaultSession], CancellationToken.None).ConfigureAwait(false);
                }

                return null;
            }
            catch (Exception ex) when (ex is DiagnosticException or InvalidOperationException or ObjectDisposedException or IOException)
            {
                error = ex.Message;
            }
        }

        return $"Das Stellglied ließ sich nicht ausdrücklich zurückgeben ({error}). Zündung ausschalten: Danach steuert wieder das Steuergerät.";
    }
}
