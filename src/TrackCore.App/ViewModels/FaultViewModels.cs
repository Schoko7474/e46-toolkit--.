using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using TrackCore.Core.Faults;
using TrackCore.Core.Profiles;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics;

namespace TrackCore.App.ViewModels;

/// <summary>Ein Live-Wert neben einem Prüfschritt.</summary>
public sealed partial class LiveChipViewModel(MeasurementDefinition definition) : ViewModelBase
{
    public string Id => definition.Id;

    public string Name => definition.Name;

    [ObservableProperty]
    public partial string ValueText { get; set; } = "–";

    public void Update(double value) =>
        ValueText = string.Create(
            CultureInfo.GetCultureInfo("de-DE"),
            $"{value.ToString("N" + definition.Decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.GetCultureInfo("de-DE"))} {definition.Unit}").Trim();
}

public sealed class CauseViewModel(DtcCause cause)
{
    public string Part => cause.Part;

    public string Why => cause.Why;

    public string Likelihood => cause.Likelihood switch
    {
        CauseLikelihood.Hoch => "Häufig",
        CauseLikelihood.Mittel => "Möglich",
        _ => "Selten",
    };

    public bool IsHigh => cause.Likelihood == CauseLikelihood.Hoch;

    public bool IsMedium => cause.Likelihood == CauseLikelihood.Mittel;

    public bool IsLow => cause.Likelihood == CauseLikelihood.Gering;
}

/// <summary>Ein Schritt im Prüfplan mit Bewertung und Notiz.</summary>
public sealed partial class GuideStepViewModel(int number, GuideStep step, IReadOnlyList<LiveChipViewModel> live, Action changed) : ViewModelBase
{
    public GuideStep Step { get; } = step;

    public string Number { get; } = $"{number}";

    public string Title => Step.Title;

    public string How => Step.How;

    public string Expected => Step.Expected;

    public bool HasExpected => !string.IsNullOrWhiteSpace(Expected);

    public IReadOnlyList<LiveChipViewModel> Live { get; } = live;

    public bool HasLive => Live.Count > 0;

    public string? ActionText => Step.Kind switch
    {
        GuideStepKind.Actuator => "Stellglied-Test öffnen",
        GuideStepKind.Log => "Log-Viewer öffnen",
        GuideStepKind.Adaptation => "Adaption öffnen",
        GuideStepKind.Clear => "Fehlerspeicher löschen …",
        _ => null,
    };

    public bool HasAction => ActionText is not null;

    /// <summary>true = in Ordnung, false = auffällig, null = offen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOk), nameof(IsBad))]
    public partial bool? Verdict { get; set; }

    [ObservableProperty]
    public partial string Note { get; set; } = string.Empty;

    /// <summary>Ein zweiter Klick auf denselben Knopf nimmt die Bewertung zurück.</summary>
    public bool IsOk
    {
        get => Verdict == true;
        set => Verdict = value ? true : Verdict == true ? null : Verdict;
    }

    public bool IsBad
    {
        get => Verdict == false;
        set => Verdict = value ? false : Verdict == false ? null : Verdict;
    }

    partial void OnVerdictChanged(bool? value) => changed();

    partial void OnNoteChanged(string value) => changed();
}

/// <summary>Ein gefundener Fehler mit Reparaturhilfe und Prüfplan.</summary>
public sealed partial class FaultViewModel : ViewModelBase
{
    public FaultViewModel(FaultEntry entry, VehicleSpec vehicle, IReadOnlyDictionary<string, LiveChipViewModel> chips)
    {
        Entry = entry;
        Causes = [.. entry.Knowledge.Causes.Select(c => new CauseViewModel(c))];
        Steps = [.. GuidedDiagnosis.Build(entry.Knowledge, vehicle).Select((s, i) => new GuideStepViewModel(
            i + 1, s, [.. s.Signals.Where(chips.ContainsKey).Select(id => chips[id])], () => OnPropertyChanged(nameof(ProgressText))))];
    }

    /// <summary>Zuletzt gelesener Eintrag. Ein neuer Scan ersetzt ihn, Bewertungen und Notizen im Prüfplan bleiben.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPresent), nameof(StateText), nameof(Summary), nameof(EnvironmentText), nameof(HasEnvironment))]
    public partial FaultEntry Entry { get; set; }

    /// <summary>Aufgeklappt: Reparaturhilfe und Prüfplan sind zu sehen, die Live-Werte laufen.</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public string Code => Entry.Code;

    public string EcuId => Entry.Ecu.Id;

    public string EcuLabel => Entry.Ecu.Label;

    public string Title => Entry.Title;

    public string Meaning => Entry.Knowledge.Meaning;

    public string? Warning => Entry.Knowledge.Warning;

    public bool HasWarning => !string.IsNullOrWhiteSpace(Warning);

    public IReadOnlyList<string> Symptoms => Entry.Knowledge.Symptoms;

    public bool HasSymptoms => Symptoms.Count > 0;

    public IReadOnlyList<CauseViewModel> Causes { get; }

    public bool HasCauses => Causes.Count > 0;

    /// <summary>Prüfplan in Werkstatt-Reihenfolge, der letzte Schritt ist das Löschen.</summary>
    public IReadOnlyList<GuideStepViewModel> Steps { get; }

    public string ProgressText => $"{Steps.Count(s => s.Verdict is not null)} von {Steps.Count} Schritten bewertet";

    public bool IsPresent => Entry.State == DtcState.Present;

    public string StateText => Entry.State switch
    {
        DtcState.Present => "Vorhanden",
        DtcState.Maturing => "Tritt auf",
        _ => "Gespeichert",
    };

    public string Summary
    {
        get
        {
            var parts = new List<string> { DtcCodec.Describe(Entry.State) };
            if (Entry.WarningLamp)
            {
                parts.Add("Warnlampe");
            }

            parts.Add($"Häufigkeit {Entry.Count}");
            return string.Join(" · ", parts);
        }
    }

    public string? EnvironmentText => Entry.Environment is { } e
        ? string.Create(
            CultureInfo.GetCultureInfo("de-DE"),
            $"Erstes Auftreten: {e.OdometerKm:N0} km · {e.Rpm} 1/min · Kühlmittel {e.CoolantC} °C · {e.BatteryV:0.0} V · {e.SpeedKmh} km/h")
        : null;

    public bool HasEnvironment => EnvironmentText is not null;

    public bool IsUnverifiedCode => !Entry.Knowledge.Verified;
}
