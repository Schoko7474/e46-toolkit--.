using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Core.Service;
using TrackCore.Core.Vehicles;
using TrackCore.Diagnostics;

namespace TrackCore.App.ViewModels;

/// <summary>Knopf für eine Stufe.</summary>
public sealed record ActuatorLevelItem(ActuatorTestRow Row, ActuatorLevel Level)
{
    public string Label => Level.Label;
}

/// <summary>Gemessener Drehzahlabfall eines Zylinders.</summary>
/// <param name="Percent">Anteil am stärksten Abfall (für den Balken).</param>
public sealed record CylinderRow(string Name, double Drop, double Percent, bool IsWeak)
{
    public string Text => string.Create(CultureInfo.GetCultureInfo("de-DE"), $"−{Drop:0} 1/min") + (IsWeak ? ", auffällig" : string.Empty);
}

/// <summary>Eine Stellgliedprüfung in der Liste.</summary>
public sealed partial class ActuatorTestRow : ViewModelBase
{
    /// <summary>So oft muss der Sicherheitsschalter einer riskanten Prüfung angeklickt werden.</summary>
    public const int ReleaseClicks = 5;

    public ActuatorTestRow(ActuatorTest test)
    {
        Test = test;
        Levels = [.. test.Levels.Select(l => new ActuatorLevelItem(this, l))];
    }

    public ActuatorTest Test { get; }

    public string Name => Test.Name;

    public string Description => Test.Description;

    public string Expected => Test.Expected;

    public string Condition => Test.Engine switch
    {
        EngineCondition.Off => "Zündung an, Motor aus",
        EngineCondition.Idle => "Motor im Leerlauf",
        _ => "Motor aus oder im Leerlauf",
    };

    public IReadOnlyList<ActuatorLevelItem> Levels { get; }

    /// <summary>Grund und Ersatz, wenn die Prüfung an der aktuellen Verbindung gesperrt ist.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLocked), nameof(IsFree), nameof(NeedsRelease))]
    public partial string? LockedText { get; set; }

    public bool IsLocked => LockedText is not null;

    /// <summary>Klicks auf den Sicherheitsschalter. Beim Verlassen der Seite und bei jedem Verbindungswechsel wieder null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFree), nameof(NeedsRelease), nameof(ReleaseText))]
    public partial int Clicks { get; set; }

    public string? Risk => Test.Risk;

    /// <summary>Riskante Prüfung: Warnung und Sicherheitsschalter statt der Knöpfe.</summary>
    public bool NeedsRelease => !IsLocked && Risk is not null && Clicks < ReleaseClicks;

    public string ReleaseText => $"Sicherheits-Schalter: noch {ReleaseClicks - Clicks}-mal klicken";

    public bool IsFree => !IsLocked && !NeedsRelease;

    [RelayCommand]
    public void Release() => Clicks++;

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    public partial string? Result { get; set; }

    public bool HasResult => Result is not null;

    /// <summary>Wartet auf die Bewertung durch den Benutzer.</summary>
    [ObservableProperty]
    public partial bool NeedsVerdict { get; set; }

    /// <summary>Aus dem Prüfplan hierher gesprungen.</summary>
    [ObservableProperty]
    public partial bool IsHighlighted { get; set; }

    /// <summary>Karte aufgeklappt. Steht hier, weil Karten in Listen beim Seitenwechsel neu entstehen.</summary>
    public bool IsExpanded { get; set; } = true;

    public ObservableCollection<CylinderRow> Cylinders { get; } = [];
}

/// <summary>Ein Lernwert in der Liste.</summary>
public sealed partial class AdaptationRow(AdaptationReset adaptation, string ecuLabel) : ViewModelBase
{
    public AdaptationReset Adaptation { get; } = adaptation;

    public string Name => Adaptation.Name;

    public string EcuLabel { get; } = ecuLabel;

    public string When => Adaptation.When;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLocked), nameof(IsFree))]
    public partial string? LockedText { get; set; }

    public bool IsLocked => LockedText is not null;

    public bool IsFree => !IsLocked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    public partial string? Result { get; set; }

    public bool HasResult => Result is not null;

    [ObservableProperty]
    public partial bool IsHighlighted { get; set; }

    public bool IsExpanded { get; set; } = true;
}

/// <summary>
/// Servicefunktionen für die Werkstatt: Stellglieder am stehenden Fahrzeug ansteuern und Lernwerte zurücksetzen. Im
/// Simulator vollständig, am echten Fahrzeug nur mit dokumentierten Telegrammen, ausgeschaltetem Nur-Lesen-Schutz und
/// Rückfrage. Gesperrte Funktionen nennen den Grund und eine Prüfung von Hand.
/// </summary>
public sealed partial class ActuatorViewModel : WorkshopPageViewModel
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private static readonly string[] LiveIds = ["rpm", "ubatt", "maf_act", "boost_act", "rail_act"];

    private readonly Dictionary<string, LiveChipViewModel> _chips;
    private readonly Dictionary<string, double> _drops = new(StringComparer.Ordinal);
    private IDisposable? _subscription;

    public ActuatorViewModel(AppState state)
        : base(state, "Stellglieder & Adaptionen", "Icon.Actuator")
    {
        Tests = [.. WorkshopCatalog.TestsFor(Vehicle).Select(t => new ActuatorTestRow(t))];
        Adaptations = [.. WorkshopCatalog.AdaptationsFor(Vehicle).Select(a => new AdaptationRow(a, state.Profile.Ecus.FirstOrDefault(e => e.Id == a.EcuId)?.Label ?? a.EcuId))];
        _chips = LiveIds.Select(id => state.Profile.Measurements.FirstOrDefault(m => m.Id == id)).OfType<TrackCore.Core.Profiles.MeasurementDefinition>().ToDictionary(m => m.Id, m => new LiveChipViewModel(m), StringComparer.Ordinal);
        State.PropertyChanged += OnStateChanged;
        UpdateLocks();
    }

    private VehicleSpec Vehicle => State.Vehicle;

    public string VehicleName => Vehicle.Name;

    public IReadOnlyList<ActuatorTestRow> Tests { get; }

    public IReadOnlyList<AdaptationRow> Adaptations { get; }

    public IReadOnlyCollection<LiveChipViewModel> Live => _chips.Values;

    /// <summary>Motor an/aus gibt es nur am virtuellen Fahrzeug.</summary>
    public bool CanControlEngine => !State.IsLiveVehicle;

    /// <summary>Länge einer Stufe beim Takten; Tests verkürzen sie.</summary>
    internal TimeSpan? Step { get; set; }

    // ---------------- Stellglieder ----------------

    [RelayCommand]
    public Task RunTestAsync(ActuatorLevelItem? item)
    {
        if (item is null || !item.Row.IsFree)
        {
            return Task.CompletedTask;
        }

        if (!State.IsLiveVehicle)
        {
            return RunAsync(token => RunTestCoreAsync(item, token));
        }

        Ask(
            $"{item.Row.Name}, {item.Label}: jetzt ansteuern? Fahrzeug steht, Gang heraus, Handbremse fest, niemand im Motorraum. {item.Row.Condition}. " +
            $"TrackCore beendet die Ansteuerung nach {item.Row.Test.Duration.TotalSeconds:0} s von selbst.",
            token => RunTestCoreAsync(item, token));
        return Task.CompletedTask;
    }

    private async Task RunTestCoreAsync(ActuatorLevelItem item, CancellationToken token)
    {
        var row = item.Row;
        var bus = await BusAsync();
        row.Result = null;
        row.NeedsVerdict = false;
        row.IsRunning = true;
        try
        {
            var run = await new ActuatorService(bus, Vehicle).RunAsync(row.Test, item.Level, token, Step);
            var lines = new List<string>();
            var ok = (bool?)null;
            if (run.RpmDrop is { } drop)
            {
                AddCylinder(row, item.Level, drop);
                lines.Add(CylinderText(row));
            }
            else if (State.Simulator is { } sim)
            {
                (ok, var text) = sim.Service.ObserveActuator(row.Test.Id);
                lines.Add($"Beobachtung am virtuellen Fahrzeug: {text}");
            }
            else
            {
                lines.Add(run.Stopped ? "Vorzeitig beendet." : "Angesteuert. Was war zu sehen und zu hören?");
            }

            if (run.ReturnError is { } error)
            {
                lines.Add(error);
                SetMessage(error, true);
            }

            row.Result = string.Join(" ", lines);
            row.NeedsVerdict = true;
            State.Job.Work.Add(new WorkEntry(DateTimeOffset.Now, $"Stellglied-Test {row.Name}: {item.Label}", row.Result, ok));
        }
        finally
        {
            row.IsRunning = false;
        }
    }

    /// <summary>Bewertung des Benutzers für die letzte Prüfung dieser Zeile.</summary>
    [RelayCommand]
    public void RateOk(ActuatorTestRow row) => Rate(row, true);

    [RelayCommand]
    public void RateBad(ActuatorTestRow row) => Rate(row, false);

    private void Rate(ActuatorTestRow row, bool ok)
    {
        var index = State.Job.Work.FindLastIndex(w => w.Title.StartsWith($"Stellglied-Test {row.Name}", StringComparison.Ordinal));
        if (index >= 0)
        {
            State.Job.Work[index] = State.Job.Work[index] with { Ok = ok };
            SetMessage($"{row.Name}: als „{(ok ? "in Ordnung" : "auffällig")}“ für den Diagnosebericht notiert.", false);
        }

        row.NeedsVerdict = false;
    }

    private void AddCylinder(ActuatorTestRow row, ActuatorLevel level, double drop)
    {
        _drops[level.Label] = drop;
        var strongest = Math.Max(1, _drops.Values.Max());
        var sorted = _drops.Values.Order().ToList();
        var median = sorted[sorted.Count / 2];
        row.Cylinders.Clear();
        foreach (var known in row.Test.Levels.Where(l => _drops.ContainsKey(l.Label)))
        {
            var value = _drops[known.Label];
            row.Cylinders.Add(new CylinderRow(known.Label, value, 100 * value / strongest, _drops.Count > 2 && value < 0.7 * median));
        }
    }

    private static string CylinderText(ActuatorTestRow row)
    {
        if (row.Cylinders.Count < row.Test.Levels.Count)
        {
            return $"{row.Cylinders.Count} von {row.Test.Levels.Count} Zylindern gemessen. Für den Vergleich alle Zylinder prüfen.";
        }

        var weak = row.Cylinders.Where(c => c.IsWeak).Select(c => c.Name).ToList();
        return weak.Count == 0
            ? "Alle Zylinder fallen ähnlich stark ab: kein auffälliger Zylinder."
            : $"{string.Join(", ", weak)} fällt deutlich weniger ab und trägt wenig bei: Injektor, Zündung und Kompression dort prüfen.";
    }

    // ---------------- VAG: Stellglieddiagnose in fester Reihenfolge ----------------

    public bool IsVag => Vehicle.IsVag;

    public ObservableCollection<string> VagSteps { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VagButtonText))]
    public partial bool VagRunning { get; private set; }

    public string VagButtonText => VagRunning ? "Nächstes Bauteil" : "Stellglieddiagnose starten";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVagLocked), nameof(IsVagFree))]
    public partial string? VagLockedText { get; private set; }

    public bool IsVagLocked => VagLockedText is not null;

    public bool IsVagFree => !IsVagLocked;

    [RelayCommand]
    public Task VagNextAsync()
    {
        if (IsVagLocked)
        {
            return Task.CompletedTask;
        }

        if (!State.IsLiveVehicle || VagRunning)
        {
            return RunAsync(VagNextCoreAsync);
        }

        Ask("Stellglieddiagnose starten? Das Motorsteuergerät schaltet die Bauteile nacheinander. Zündung an, Motor aus, niemand im Motorraum.", VagNextCoreAsync);
        return Task.CompletedTask;
    }

    private async Task VagNextCoreAsync(CancellationToken token)
    {
        var bus = await BusAsync();
        var service = new ActuatorService(bus, Vehicle);
        if (!VagRunning)
        {
            VagSteps.Clear();

            // Messwertabfragen in derselben Sitzung könnten die Reihe abbrechen.
            Unsubscribe();
            await State.Hub.SettleAsync();
        }

        var part = await service.NextVagActuatorAsync(first: !VagRunning, token);
        VagRunning = part is not null;
        if (part is { } number)
        {
            var text = $"{number:00000} {WorkshopCatalog.VagActuatorName(number)}";
            VagSteps.Add(text);
            State.Job.Work.Add(new WorkEntry(DateTimeOffset.Now, "VAG-Stellglieddiagnose", text, null));
            SetMessage($"Angesteuert wird: {text}. Klacken oder Bewegung prüfen, dann „Nächstes Bauteil“.", false);
        }
        else
        {
            SetMessage(VagSteps.Count == 0 ? "Das Steuergerät bietet keine Stellglieddiagnose an." : $"Reihe beendet, {VagSteps.Count} Bauteile angesteuert.", false);
            await service.StopVagActuatorsAsync();
            Subscribe();
        }
    }

    [RelayCommand]
    public Task VagStopAsync() => RunAsync(async _ =>
    {
        VagRunning = false;
        await new ActuatorService(await BusAsync(), Vehicle).StopVagActuatorsAsync();
        Subscribe();
        SetMessage("Stellglieddiagnose beendet, das Steuergerät hat das Bauteil freigegeben.", false);
    });

    // ---------------- Lernwerte ----------------

    [RelayCommand]
    public void ResetAdaptation(AdaptationRow? row)
    {
        if (row is null || row.IsLocked)
        {
            return;
        }

        Ask(
            $"{row.Name} zurücksetzen? {row.Adaptation.When}{(State.IsLiveVehicle ? " Zündung an, Motor aus." : string.Empty)}",
            async token =>
            {
                var bus = await BusAsync();
                var result = await new ActuatorService(bus, Vehicle).ResetAsync(row.Adaptation, token);
                var values = result is { Before: { } before, After: { } after }
                    ? string.Create(German, $"Lernwert vorher {before:+0.0;−0.0;0.0} {row.Adaptation.Unit}, nachher {after:+0.0;−0.0;0.0} {row.Adaptation.Unit}. ") +
                      (Math.Abs(after) > 5 ? "Der Wert läuft sofort wieder weg: Die Ursache besteht noch, erst reparieren. " : string.Empty)
                    : "Das Steuergerät hat das Zurücksetzen bestätigt. ";
                var ok = result.After is not { } left || Math.Abs(left) <= 5;
                row.Result = $"{values}Danach: {row.Adaptation.Afterwards}";
                State.Job.Work.Add(new WorkEntry(DateTimeOffset.Now, $"Adaption zurückgesetzt: {row.Name}", values.Trim(), ok));
                SetMessage($"{row.Name} zurückgesetzt.", !ok);
            });
    }

    // ---------------- Simulator ----------------

    [RelayCommand]
    public Task StartEngineAsync() => RunAsync(async _ =>
    {
        await BusAsync();
        State.Simulator?.Body.StartEngine();
        SetMessage("Motor läuft (Simulator).", false);
    });

    [RelayCommand]
    public Task StopEngineAsync() => RunAsync(async token =>
    {
        await BusAsync();
        if (State.Simulator is { } sim)
        {
            sim.Body.StopEngine();
            for (var i = 0; i < 50 && sim.Engine.Get("rpm") > 40; i++)
            {
                await Task.Delay(100, token);
            }

            SetMessage("Motor aus, Zündung an (Simulator).", false);
        }
    });

    public override void Shutdown()
    {
        base.Shutdown();
        State.PropertyChanged -= OnStateChanged;
    }

    protected override void OnActivated()
    {
        var test = State.TakeArgument<ActuatorTest>();
        var adaptation = State.TakeArgument<AdaptationReset>();
        foreach (var row in Tests)
        {
            row.IsHighlighted = row.Test.Id == test?.Id;
        }

        foreach (var row in Adaptations)
        {
            row.IsHighlighted = row.Adaptation.Id == adaptation?.Id;
        }

        Subscribe();
    }

    private void Subscribe()
    {
        Unsubscribe();
        _subscription = _chips.Count == 0 || !IsActive || VagRunning ? null : State.Hub.Subscribe([.. _chips.Keys], sample =>
        {
            foreach (var (id, value) in sample.Values)
            {
                if (_chips.TryGetValue(id, out var chip))
                {
                    chip.Update(value);
                }
            }
        }, TimeSpan.FromMilliseconds(250));
    }

    /// <summary>Seite verlassen: Ansteuerung sofort beenden, damit nichts unbeobachtet weiterläuft.</summary>
    protected override void OnDeactivated()
    {
        Stop();
        Unsubscribe();
        WithdrawReleases();
    }

    private void WithdrawReleases()
    {
        foreach (var row in Tests)
        {
            row.Clicks = 0;
        }
    }

    private void Unsubscribe()
    {
        _subscription?.Dispose();
        _subscription = null;
    }

    private void UpdateLocks()
    {
        foreach (var row in Tests)
        {
            var (wire, reason) = State.IsLiveVehicle ? WorkshopCatalog.LiveWire(row.Test, Vehicle) : (ActuatorWire.Model, null);
            row.LockedText = wire == ActuatorWire.None ? $"Am Fahrzeug gesperrt: {reason} Von Hand prüfen: {row.Test.Alternative}" : null;
        }

        foreach (var row in Adaptations)
        {
            var (request, reason) = State.IsLiveVehicle ? WorkshopCatalog.LiveReset(row.Adaptation, Vehicle) : ([], null);
            row.LockedText = request is null ? $"Am Fahrzeug gesperrt: {reason} So geht es: {row.Adaptation.Alternative}" : null;
        }

        VagLockedText = State.IsLiveVehicle && State.Profile.Link != LiveLink.VagKwp1281
            ? "Am Fahrzeug nur über KWP1281 (K-Line, z. B. Golf 4). Über CAN (TP2.0, UDS) unterscheiden sich die Kennungen je Steuergerät und sind nicht hinterlegt: VCDS oder ODIS benutzen."
            : null;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.Mode))
        {
            return;
        }

        OnPropertyChanged(nameof(IsLiveVehicle));
        OnPropertyChanged(nameof(CanControlEngine));
        VagRunning = false;
        VagSteps.Clear();
        _drops.Clear();
        foreach (var row in Tests)
        {
            row.Result = null;
            row.NeedsVerdict = false;
            row.Cylinders.Clear();
        }

        foreach (var row in Adaptations)
        {
            row.Result = null;
        }

        WithdrawReleases();
        UpdateLocks();
    }
}
