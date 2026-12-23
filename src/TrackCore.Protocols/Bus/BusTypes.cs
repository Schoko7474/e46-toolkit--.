using TrackCore.Core;
using TrackCore.Core.Profiles;
using TrackCore.Protocols.Link;

namespace TrackCore.Protocols.Bus;

/// <summary>Einstellungen des Diagnose-Busses.</summary>
public sealed record BusOptions
{
    public EchoMode EchoMode { get; init; } = EchoMode.Auto;

    /// <summary>Wiederholungen bei Störungen (Timeout, Prüfsumme, Echo).</summary>
    public int Retries { get; init; } = 2;

    /// <summary>KWP-Sitzungen per TesterPresent aktiv halten.</summary>
    public bool KeepAlive { get; init; } = true;

    public RequestPolicy Policy { get; init; } = RequestPolicy.ReadOnly;

    /// <summary>Nur-Lesen-Schutz beim Verbinden (siehe <see cref="DiagnosticBus.SafeRead"/>). Ab Werk an.</summary>
    public bool SafeRead { get; init; } = true;
}

/// <summary>
/// Antwort eines Steuergeräts. <see cref="Data"/> enthält die Nutzdaten nach dem
/// positiven Präfix (DS2: nach Status 0xA0; KWP: nach Dienst + 0x40).
/// </summary>
public sealed record EcuReply(EcuDefinition Ecu, byte[] Request, byte[] Data, TimeSpan Elapsed)
{
    /// <summary>
    /// Prüft, dass die Antwort die ersten <paramref name="echoLength"/> Anfrage-Parameter
    /// wiederholt (z. B. Local Identifier bei 0x21) und gibt die restlichen Nutzdaten zurück.
    /// </summary>
    public byte[] PayloadAfterEcho(int echoLength)
    {
        if (echoLength == 0)
        {
            return Data;
        }

        if (Data.Length < echoLength || Request.Length < 1 + echoLength)
        {
            throw new UnexpectedResponseException($"Antwort von {Ecu.Id} zu kurz für Echo ({Data.Length} Byte).");
        }

        for (var i = 0; i < echoLength; i++)
        {
            if (Data[i] != Request[1 + i])
            {
                throw new UnexpectedResponseException(
                    $"Antwort von {Ecu.Id} gehört nicht zur Anfrage [{Hex.Format(Request)}]: [{Hex.Format(Data)}].");
            }
        }

        return Data[echoLength..];
    }
}

/// <summary>Momentaufnahme der Bus-Statistik.</summary>
public sealed record BusStatistics(
    long Requests,
    long Responses,
    long Timeouts,
    long ChecksumErrors,
    long EchoErrors,
    long NegativeResponses,
    long Retries,
    long Blocked,
    double LastResponseMs,
    double AverageResponseMs)
{
    public long Errors => Timeouts + ChecksumErrors + EchoErrors + NegativeResponses;
}

internal sealed class BusStatisticsCounter
{
    private readonly Lock _gate = new();
    private long _requests;
    private long _responses;
    private long _timeouts;
    private long _checksum;
    private long _echo;
    private long _negative;
    private long _retries;
    private long _blocked;
    private double _lastMs;
    private double _sumMs;

    public void Request()
    {
        lock (_gate)
        {
            _requests++;
        }
    }

    public void Response(TimeSpan elapsed)
    {
        lock (_gate)
        {
            _responses++;
            _lastMs = elapsed.TotalMilliseconds;
            _sumMs += _lastMs;
        }
    }

    public void Retry()
    {
        lock (_gate)
        {
            _retries++;
        }
    }

    public void Blocked()
    {
        lock (_gate)
        {
            _blocked++;
        }
    }

    public void Error(Exception ex)
    {
        lock (_gate)
        {
            switch (ex)
            {
                case EcuTimeoutException:
                    _timeouts++;
                    break;
                case ChecksumException or FrameFormatException:
                    _checksum++;
                    break;
                case EchoMismatchException:
                    _echo++;
                    break;
                case NegativeResponseException or Ds2StatusException:
                    _negative++;
                    break;
            }
        }
    }

    public BusStatistics Snapshot()
    {
        lock (_gate)
        {
            return new BusStatistics(
                _requests,
                _responses,
                _timeouts,
                _checksum,
                _echo,
                _negative,
                _retries,
                _blocked,
                _lastMs,
                _responses == 0 ? 0 : _sumMs / _responses);
        }
    }
}
