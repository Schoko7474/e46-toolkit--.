using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Core.Faults;
using TrackCore.Core.Service;

namespace TrackCore.App.ViewModels;

/// <summary>Fehler, zu dem es einen Prüfplan gibt: gerade gefunden oder aus der Wissensbasis.</summary>
public sealed record GuideTopic(string EcuId, string EcuLabel, DtcKnowledge Knowledge, bool IsFound)
{
    public string Code => Knowledge.Code;

    public string Title => Knowledge.Title;

    public string Source => IsFound ? "Im Fahrzeug gefunden" : EcuLabel;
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
        GuideStepKind.Clear => "Zum Fahrzeugscan (löschen)",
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

/// <summary>
/// Geführte Fehlersuche: Prüfplan je Fehlercode in Werkstatt-Reihenfolge, mit Live-Werten, Sprung zu Stellglied-Test,
/// Log und Adaption, Bewertung je Schritt. Das Ergebnis steht im Diagnosebericht.
/// </summary>
public sealed partial class GuideViewModel : PageViewModel
{
    private readonly AppState _state;
    private readonly Dictionary<string, LiveChipViewModel> _chips;
    private readonly Dictionary<(string Ecu, string Code), IReadOnlyList<GuideStepViewModel>> _plans = [];
    private IDisposable? _subscription;
    private WorkshopJob _job;

    public GuideViewModel(AppState state)
        : base("Geführte Fehlersuche", "Icon.Guide")
    {
        _state = state;
        _job = state.Job;
        _chips = state.Profile.Measurements.ToDictionary(m => m.Id, m => new LiveChipViewModel(m), StringComparer.Ordinal);
        ShowTopics(null);
    }

    public ObservableCollection<GuideTopic> Topics { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTopic), nameof(Steps), nameof(ProgressText))]
    public partial GuideTopic? SelectedTopic { get; set; }

    public bool HasTopic => SelectedTopic is not null;

    public IReadOnlyList<GuideStepViewModel> Steps => SelectedTopic is { } topic ? PlanFor(topic) : [];

    public string ProgressText => $"{Steps.Count(s => s.Verdict is not null)} von {Steps.Count} Schritten bewertet";

    [RelayCommand]
    public void RunStep(GuideStepViewModel? row)
    {
        switch (row?.Step)
        {
            case { Kind: GuideStepKind.Actuator } step when WorkshopCatalog.FindTest(_state.Vehicle, step.TargetId) is { } test:
                _state.RequestNavigation<ActuatorViewModel>(test);
                break;
            case { Kind: GuideStepKind.Adaptation } step when WorkshopCatalog.FindAdaptation(_state.Vehicle, step.TargetId) is { } adaptation:
                _state.RequestNavigation<ActuatorViewModel>(adaptation);
                break;
            case { Kind: GuideStepKind.Log } step:
                _state.RequestNavigation<LogViewerViewModel>(step.Signals);
                break;
            case { Kind: GuideStepKind.Clear }:
                _state.RequestNavigation<VehicleScanViewModel>(SelectedTopic?.EcuId);
                break;
        }
    }

    protected override void OnActivated()
    {
        if (!ReferenceEquals(_job, _state.Job))
        {
            // Neuer Auftrag (Simulator neu gestartet oder anderes Fahrzeug): alte Bewertungen gelten nicht mehr.
            _job = _state.Job;
            _plans.Clear();
        }

        var entry = _state.TakeArgument<TrackCore.Diagnostics.FaultEntry>();
        ShowTopics(entry is null ? SelectedTopic is { } t ? (t.EcuId, t.Code) : null : (entry.Ecu.Id, entry.Code));
        Resubscribe();
    }

    protected override void OnDeactivated()
    {
        _subscription?.Dispose();
        _subscription = null;
    }

    partial void OnSelectedTopicChanged(GuideTopic? value)
    {
        if (IsActive)
        {
            Resubscribe();
        }
    }

    /// <summary>Gefundene Fehler zuerst, dann alle übrigen aus der Wissensbasis.</summary>
    private void ShowTopics((string Ecu, string Code)? select)
    {
        string Label(string ecuId) => _state.Profile.Ecus.FirstOrDefault(e => e.Id == ecuId)?.Label ?? ecuId;
        var found = _job.Found.Select(f => new GuideTopic(f.Ecu.Id, f.Ecu.Label, f.Knowledge, true)).ToList();
        var known = _state.Knowledge.Entries
            .Where(k => found.All(f => f.EcuId != k.EcuId || f.Code != k.Code))
            .OrderBy(k => k.EcuId == "DDE" ? 0 : 1).ThenBy(k => k.EcuId, StringComparer.Ordinal).ThenBy(k => k.Code, StringComparer.Ordinal)
            .Select(k => new GuideTopic(k.EcuId, Label(k.EcuId), k, false));
        SelectedTopic = null;
        Topics.Clear();
        foreach (var topic in found.Concat(known))
        {
            Topics.Add(topic);
        }

        SelectedTopic = Topics.FirstOrDefault(t => select is { } s && t.EcuId == s.Ecu && t.Code == s.Code) ?? Topics.FirstOrDefault();
    }

    private IReadOnlyList<GuideStepViewModel> PlanFor(GuideTopic topic)
    {
        if (!_plans.TryGetValue((topic.EcuId, topic.Code), out var plan))
        {
            plan = [.. GuidedDiagnosis.Build(topic.Knowledge, _state.Vehicle).Select((s, i) => new GuideStepViewModel(
                i + 1, s, [.. s.Signals.Where(_chips.ContainsKey).Select(id => _chips[id])], () => Record(topic)))];
            _plans[(topic.EcuId, topic.Code)] = plan;
        }

        return plan;
    }

    private void Record(GuideTopic topic)
    {
        _job.SetGuide(topic.EcuId, new GuideRecord(
            topic.EcuLabel, topic.Code, topic.Title, [.. PlanFor(topic).Select(s => new GuideStepRecord(s.Title, s.Verdict, s.Note.Trim()))]));
        OnPropertyChanged(nameof(ProgressText));
    }

    private void Resubscribe()
    {
        _subscription?.Dispose();
        _subscription = null;
        var ids = Steps.SelectMany(s => s.Live).Select(c => c.Id).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0)
        {
            return;
        }

        _subscription = _state.Hub.Subscribe(ids, sample =>
        {
            foreach (var id in ids)
            {
                if (sample.Values.TryGetValue(id, out var value))
                {
                    _chips[id].Update(value);
                }
                else if (sample.Errors.TryGetValue(id, out var error))
                {
                    _chips[id].ValueText = error;
                }
            }
        }, TimeSpan.FromMilliseconds(250));
    }
}
