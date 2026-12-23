using System.Text.Json;
using System.Text.Json.Serialization;
using TrackCore.Core.Vehicles;

namespace TrackCore.Core.Lighting;

/// <summary>Leuchten, die ein Lichtspiel schalten kann (ein Bit je Leuchte).</summary>
[Flags]
public enum LightChannels
{
    None = 0,
    LowBeamLeft = 1 << 0,
    LowBeamRight = 1 << 1,
    HighBeam = 1 << 2,
    AngelEyes = 1 << 3,
    IndicatorLeft = 1 << 4,
    IndicatorRight = 1 << 5,
    Fog = 1 << 6,
    Tail = 1 << 7,
    Brake = 1 << 8,
}

/// <summary>Eine Spur im Editor: Leuchte mit Anzeigename.</summary>
public sealed record LightChannelInfo(LightChannels Channel, string Name, string ShortName);

/// <summary>
/// Frei programmierbares Lichtspiel (BMW: „BimmerLights“, VAG: Lichtspiele mit Coming/Leaving Home) für Show- und Trackfahrzeuge: eine Folge von
/// Schritten, je Schritt ein Satz eingeschalteter Leuchten, abgespielt im festen Takt.
/// <para>
/// Läuft nur am virtuellen Fahrzeug (3D-Vorschau). Am echten Fahrzeug wäre das ein Stellgliedtest im
/// Lichtmodul – also schreibend – und bleibt gesperrt. Lichtspiele nur auf abgesperrtem Gelände zeigen.
/// </para>
/// </summary>
public sealed record LightShow
{
    public const int MinSteps = 4;
    public const int MaxSteps = 32;
    public const int MinStepMs = 50;
    public const int MaxStepMs = 1000;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static IReadOnlyList<LightChannelInfo> Channels { get; } =
    [
        new(LightChannels.LowBeamLeft, "Abblendlicht links", "Abbl. L"),
        new(LightChannels.LowBeamRight, "Abblendlicht rechts", "Abbl. R"),
        new(LightChannels.HighBeam, "Fernlicht", "Fernl."),
        new(LightChannels.AngelEyes, "Standlichtringe (Angel Eyes)", "Ringe"),
        new(LightChannels.IndicatorLeft, "Blinker links", "Blink. L"),
        new(LightChannels.IndicatorRight, "Blinker rechts", "Blink. R"),
        new(LightChannels.Fog, "Nebelscheinwerfer", "Nebel"),
        new(LightChannels.Tail, "Rückleuchten", "Rückl."),
        new(LightChannels.Brake, "Bremslicht", "Bremse"),
    ];

    /// <summary>Spuren mit den Begriffen des Fahrzeugs: Standlichtringe gibt es nur bei BMW.</summary>
    public static IReadOnlyList<LightChannelInfo> ChannelsFor(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return vehicle.IsVag
            ? [.. Channels.Select(c => c.Channel == LightChannels.AngelEyes ? c with { Name = "Standlicht / LED-Tagfahrlicht", ShortName = "Standl." } : c)]
            : Channels;
    }

    public string Name { get; init; } = "Neues Lichtspiel";

    /// <summary>Dauer eines Schritts in Millisekunden.</summary>
    public int StepMs { get; init; } = 250;

    public bool Loop { get; init; } = true;

    public IReadOnlyList<LightChannels> Steps { get; init; } = [.. Enumerable.Repeat(LightChannels.None, 16)];

    public TimeSpan Duration => TimeSpan.FromMilliseconds(StepMs * (double)Steps.Count);

    /// <summary>Schritt zum Zeitpunkt <paramref name="elapsed"/> seit dem Start (mit Wiederholung).</summary>
    public int StepAt(TimeSpan elapsed)
    {
        if (Steps.Count == 0)
        {
            return 0;
        }

        var index = (long)(elapsed.TotalMilliseconds / StepMs);
        return Loop ? (int)(index % Steps.Count) : (int)Math.Min(index, Steps.Count - 1);
    }

    public bool IsFinished(TimeSpan elapsed) => !Loop && elapsed >= Duration;

    /// <summary>Prüft Grenzen (Schrittzahl, Takt) und wirft bei ungültigen Werten.</summary>
    public LightShow Validated()
    {
        if (Steps.Count is < MinSteps or > MaxSteps)
        {
            throw new FormatException($"Ein Lichtspiel hat {MinSteps} bis {MaxSteps} Schritte (hier {Steps.Count}).");
        }

        if (StepMs is < MinStepMs or > MaxStepMs)
        {
            throw new FormatException($"Der Takt liegt zwischen {MinStepMs} und {MaxStepMs} ms (hier {StepMs}).");
        }

        var all = Channels.Aggregate(LightChannels.None, (acc, c) => acc | c.Channel);
        if (Steps.Any(s => (s & ~all) != 0))
        {
            throw new FormatException("Das Lichtspiel enthält unbekannte Leuchten.");
        }

        return this;
    }

    public string ToJson() => JsonSerializer.Serialize(new Dto(1, Name, StepMs, Loop, [.. Steps.Select(Encode)]), Json);

    public static LightShow FromJson(string json)
    {
        var dto = JsonSerializer.Deserialize<Dto>(json, Json) ?? throw new FormatException("Leere Lichtspiel-Datei.");
        if (dto.Format != 1)
        {
            throw new FormatException($"Unbekanntes Lichtspiel-Format {dto.Format}.");
        }

        return new LightShow
        {
            Name = string.IsNullOrWhiteSpace(dto.Name) ? "Lichtspiel" : dto.Name.Trim(),
            StepMs = dto.StepMs,
            Loop = dto.Loop,
            Steps = [.. (dto.Steps ?? []).Select(Decode)],
        }.Validated();
    }

    /// <summary>Lesbare Schreibweise je Schritt, z. B. „LowBeamLeft, Fog“ – leer für „alles aus“.</summary>
    private static string Encode(LightChannels step) => step == LightChannels.None ? string.Empty : step.ToString();

    private static LightChannels Decode(string? step) =>
        string.IsNullOrWhiteSpace(step) ? LightChannels.None
        : Enum.TryParse<LightChannels>(step, ignoreCase: true, out var value) ? value
        : throw new FormatException($"Unbekannte Leuchte im Schritt „{step}“.");

    private sealed record Dto(int Format, string? Name, int StepMs, bool Loop, string[]? Steps);
}

/// <summary>Mitgelieferte Lichtspiele als Startpunkt.</summary>
public static class LightShowPresets
{
    private const LightChannels Low = LightChannels.LowBeamLeft | LightChannels.LowBeamRight;
    private const LightChannels Blink = LightChannels.IndicatorLeft | LightChannels.IndicatorRight;
    private const LightChannels Rings = LightChannels.AngelEyes;
    private const LightChannels Rear = LightChannels.Tail;

    /// <summary>Vorlagen für die Marke: BMW mit Standlichtringen, VAG mit Coming und Leaving Home.</summary>
    public static IReadOnlyList<LightShow> For(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        return vehicle.IsVag ? [.. Vag, .. All.Where(s => s.Name is "Wechselblinken" or "Stroboskop" or "Lauflicht" or "Finale")] : All;
    }

    public static IReadOnlyList<LightShow> Vag { get; } =
    [
        new()
        {
            Name = "Leaving Home",
            StepMs = 200,
            Loop = false,
            Steps =
            [
                Blink, LightChannels.None, Blink, Rings, Rings | Rear, Rings | Rear | LightChannels.Fog, Rings | Rear | LightChannels.Fog | Low,
                Rings | Rear | LightChannels.Fog | Low, Rings | Rear | LightChannels.Fog | Low, Rings | Rear | LightChannels.Fog | Low,
            ],
        },
        new()
        {
            Name = "Coming Home",
            StepMs = 250,
            Loop = false,
            Steps =
            [
                Rings | Rear | LightChannels.Fog | Low, Rings | Rear | LightChannels.Fog | Low, Rings | Rear | LightChannels.Fog | Low | Blink,
                Rings | Rear | LightChannels.Fog | Low, Rings | Rear | LightChannels.Fog, Rings | Rear, Rings, LightChannels.None,
            ],
        },
        new()
        {
            Name = "Abbiegelicht-Welle",
            StepMs = 160,
            Steps =
            [
                Rings | LightChannels.LowBeamLeft, Rings | Low, Rings | LightChannels.LowBeamRight, Rings | LightChannels.LowBeamRight | LightChannels.IndicatorRight,
                Rings | LightChannels.LowBeamRight, Rings | Low, Rings | LightChannels.LowBeamLeft, Rings | LightChannels.LowBeamLeft | LightChannels.IndicatorLeft,
            ],
        },
    ];

    public static IReadOnlyList<LightShow> All { get; } =
    [
        new()
        {
            Name = "Begrüßung",
            StepMs = 180,
            Loop = false,
            Steps =
            [
                LightChannels.None, Rings, LightChannels.None, Rings, Rings | Rear, Rings | Rear | LightChannels.Fog,
                Rings | Rear | LightChannels.Fog | LightChannels.LowBeamLeft, Rings | Rear | LightChannels.Fog | Low,
                Rings | Rear | Low | LightChannels.HighBeam, Rings | Rear | Low, Rings | Rear | Low | Blink, Rings | Rear | Low,
                Rings | Rear | Low | Blink, Rings | Rear | Low, Rings | Rear, Rings | Rear,
            ],
        },
        new()
        {
            Name = "Wechselblinken",
            StepMs = 220,
            Steps =
            [
                Rings | LightChannels.LowBeamLeft | LightChannels.IndicatorLeft | Rear, Rings | Rear,
                Rings | LightChannels.LowBeamRight | LightChannels.IndicatorRight | Rear, Rings | Rear,
                Rings | LightChannels.LowBeamLeft | LightChannels.IndicatorLeft | Rear, Rings | Rear,
                Rings | LightChannels.LowBeamRight | LightChannels.IndicatorRight | Rear, Rings | Rear,
            ],
        },
        new()
        {
            Name = "Stroboskop",
            StepMs = 120,
            Steps =
            [
                LightChannels.HighBeam | Low | LightChannels.Brake, LightChannels.None,
                LightChannels.HighBeam | Low | LightChannels.Brake, LightChannels.None,
                LightChannels.None, LightChannels.None, LightChannels.None, LightChannels.None,
            ],
        },
        new()
        {
            Name = "Herzschlag Angel Eyes",
            StepMs = 120,
            Steps =
            [
                Rings | Rear, LightChannels.None, Rings | Rear, LightChannels.None,
                LightChannels.None, LightChannels.None, LightChannels.None, LightChannels.None,
            ],
        },
        new()
        {
            Name = "Lauflicht",
            StepMs = 140,
            Steps =
            [
                LightChannels.IndicatorLeft, LightChannels.LowBeamLeft, LightChannels.Fog | Rings,
                LightChannels.LowBeamRight, LightChannels.IndicatorRight, LightChannels.LowBeamRight,
                LightChannels.Fog | Rings, LightChannels.LowBeamLeft,
            ],
        },
        new()
        {
            Name = "Finale",
            StepMs = 110,
            Steps =
            [
                Rings, Rings | LightChannels.Fog, Rings | LightChannels.Fog | Low, Rings | LightChannels.Fog | Low | LightChannels.HighBeam,
                LightChannels.None, Rings | LightChannels.Fog | Low | LightChannels.HighBeam | Blink | Rear | LightChannels.Brake, LightChannels.None,
                Rings | LightChannels.Fog | Low | LightChannels.HighBeam | Blink | Rear | LightChannels.Brake,
                Rings | Rear, Rings | Rear | Blink, Rings | Rear, Rings | Rear | Blink,
                Rings | Rear | Low, Rings | Rear | Low, Rings | Rear | Low, Rings | Rear | Low,
            ],
        },
    ];
}
