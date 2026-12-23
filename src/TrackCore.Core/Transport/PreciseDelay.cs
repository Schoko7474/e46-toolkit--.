using System.Diagnostics;

namespace TrackCore.Core.Transport;

/// <summary>
/// Genaue kurze Wartezeiten. Thread.Sleep hat unter Windows oft nur ~15,6 ms Auflösung –
/// für das 25-ms-Fast-Init-Muster zu grob. Deshalb: grob schlafen, Rest aktiv warten.
/// </summary>
public static class PreciseDelay
{
    public static void Wait(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        var coarse = duration.TotalMilliseconds - 17;
        if (coarse > 1)
        {
            Thread.Sleep(TimeSpan.FromMilliseconds(coarse));
        }

        var spinner = default(SpinWait);
        while (stopwatch.Elapsed < duration)
        {
            if (duration - stopwatch.Elapsed > TimeSpan.FromMilliseconds(2))
            {
                Thread.Yield();
            }
            else
            {
                spinner.SpinOnce(-1);
            }
        }
    }
}
