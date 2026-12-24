using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Controls;
using TrackCore.App.Rendering;
using TrackCore.App.Services;
using TrackCore.Core.Coding;
using TrackCore.Core.Profiles;
using TrackCore.Diagnostics;
using TrackCore.Protocols;
using TrackCore.Simulator;

namespace TrackCore.App.ViewModels;

/// <summary>Ein Codierparameter mit Ist-Stand (aus dem Steuergerät) und gewünschtem Stand (Schalter).</summary>
public sealed partial class CodingParameterViewModel(CodingParameter parameter, Action changed) : ViewModelBase
{
    public CodingParameter Parameter { get; } = parameter;

    public string Name => Parameter.Name;

    public string Description => Parameter.Description;

    public string HowToTest => Parameter.HowToTest;

    public string Factory => Parameter.FactoryDefault ? "Werk: aktiv" : "Werk: aus";

    public string Category => Parameter.Category;

    /// <summary>Das virtuelle Fahrzeug zeigt keine Wirkung – nur das Codierbit.</summary>
    public bool OnlyBit => !Parameter.Simulated;

    /// <summary>Passt zum Suchfilter.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;

    public bool Matches(string filter) =>
        filter.Length == 0 ||
        Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        Description.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        Category.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        Parameter.Id.Contains(filter, StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged), nameof(StateText))]
    public partial bool IsCoded { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged))]
    public partial bool Desired { get; set; } = CodingCatalog.IsLampMonitoring(parameter);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSwitch))]
    public partial bool IsKnown { get; set; }

    /// <summary>Die LED-Schalter gelten auch für den Auszug von NCS Expert und gehen deshalb ohne Simulator.</summary>
    public bool CanSwitch => IsKnown || CodingCatalog.IsLampMonitoring(Parameter);

    public bool IsChanged => IsKnown && Desired != IsCoded;

    public string StateText => !IsKnown ? "nicht gelesen" : IsCoded ? "codiert: aktiv" : "codiert: aus";

    partial void OnDesiredChanged(bool value) => changed();

    partial void OnIsKnownChanged(bool value) => OnPropertyChanged(nameof(StateText));

    public void Load(CodingImage image)
    {
        IsKnown = true;
        IsCoded = image.Get(Parameter);
        Desired = IsCoded;
    }
}

/// <summary>Eine Gruppe von Codierparametern (z. B. „Licht“) innerhalb eines Steuergeräts.</summary>
public sealed partial class CodingCategoryViewModel(string name, IReadOnlyList<CodingParameterViewModel> parameters) : ViewModelBase
{
    public string Name { get; } = name;

    public IReadOnlyList<CodingParameterViewModel> Parameters { get; } = parameters;

    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;
}

/// <summary>Codierparameter eines Steuergeräts.</summary>
public sealed partial class CodingEcuViewModel : ViewModelBase
{
    public CodingEcuViewModel(EcuDefinition ecu, Core.Vehicles.VehicleSpec vehicle, Action changed)
    {
        Ecu = ecu;
        Parameters = [.. CodingCatalog.ForEcu(ecu.Id, vehicle).Select(p => new CodingParameterViewModel(p, changed))];
        Categories = [.. Parameters.GroupBy(p => p.Category).Select(g => new CodingCategoryViewModel(g.Key, [.. g]))];
    }

    public EcuDefinition Ecu { get; }

    public IReadOnlyList<CodingCategoryViewModel> Categories { get; }

    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; } = true;

    public void ApplyFilter(string filter)
    {
        foreach (var p in Parameters)
        {
            p.IsVisible = p.Matches(filter);
        }

        foreach (var c in Categories)
        {
            c.IsVisible = c.Parameters.Any(p => p.IsVisible);
        }

        IsVisible = Categories.Any(c => c.IsVisible);
        IsExpanded |= IsVisible && filter.Length > 0; // Treffer in einer zugeklappten Karte wären nicht zu sehen
    }

    public string Title => Ecu.Name.StartsWith(Ecu.Label, StringComparison.Ordinal) ? Ecu.Name : $"{Ecu.Label} – {Ecu.Name}";

    public IReadOnlyList<CodingParameterViewModel> Parameters { get; }

    [ObservableProperty]
    public partial string ImageText { get; set; } = "Noch nicht gelesen";

    [ObservableProperty]
    public partial string? LastBackup { get; set; }

    public bool HasChanges => Parameters.Any(p => p.IsChanged);

    public void Load(CodingImage image)
    {
        foreach (var p in Parameters)
        {
            p.Load(image);
        }

        ImageText = $"SHA-256 {image.Sha256[..12]}… · {image.Data.Length} Byte";
        OnPropertyChanged(nameof(HasChanges));
    }

    public void Refresh() => OnPropertyChanged(nameof(HasChanges));
}

public sealed record BodyEventItem(string Time, string Source, string Text);

/// <summary>
/// Codierung am virtuellen Fahrzeug ausprobieren. Links die Vorschau (3D-Fahrzeug oder Kombiinstrument,
/// per Knopf umschaltbar, Größe per Splitter), darunter Fahren &amp; Bedienen und das Lichtspiel; rechts die
/// Codierparameter der Karosserie-Steuergeräte.
/// Schreiben läuft über <see cref="CodingService"/>: Backup → Schreiben → Rücklesen → Vergleich.
/// </summary>
public sealed partial class CodingViewModel : PageViewModel
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private readonly AppState _state;
    private readonly DispatcherTimer _timer;
    private BodyModel? _body;
    /// <summary>Immer nur ein Codiervorgang: Ein zweiter wartet, bis der erste fertig ist.</summary>
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    private readonly Dispatcher _ui = Dispatcher.UIThread;

    public CodingViewModel(AppState state)
        : base("Codierung & Fahrzeug", "Icon.Car")
    {
        _state = state;
        Ecus = [.. state.Profile.Ecus.Where(e => CodingCatalog.HasCoding(e.Id)).Select(e => new CodingEcuViewModel(e, state.Vehicle, OnDesiredChanged))];
        LightPositions =
        [
            new OptionItem<LightSwitchPosition>(LightSwitchPosition.Off, "0"),
            new OptionItem<LightSwitchPosition>(LightSwitchPosition.Parking, "Standlicht"),
            new OptionItem<LightSwitchPosition>(LightSwitchPosition.LowBeam, "Abblendlicht"),
        ];
        SelectedLight = LightPositions[0];
        LightShow = new LightShowViewModel(state.Vehicle, () => PreviewCluster = false);
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Render, (_, _) => Tick());
        state.PropertyChanged += OnStateChanged;
        UpdateMode();
    }

    public IReadOnlyList<CodingEcuViewModel> Ecus { get; }

    /// <summary>Lichtspiel-Editor (Show-Modus) für die 3D-Vorschau.</summary>
    public LightShowViewModel LightShow { get; }

    /// <summary>Suchfilter über alle Codierfunktionen (Name, Beschreibung, Gruppe).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterResult))]
    public partial string Filter { get; set; } = string.Empty;

    partial void OnFilterChanged(string value)
    {
        foreach (var ecu in Ecus)
        {
            ecu.ApplyFilter((value ?? string.Empty).Trim());
        }
    }

    public int ParameterCount => Ecus.Sum(e => e.Parameters.Count);

    public string FilterResult
    {
        get
        {
            var visible = Ecus.Sum(e => e.Parameters.Count(p => p.IsVisible));
            return visible == ParameterCount
                ? $"{ParameterCount} Funktionen in {Ecus.Select(e => e.Ecu.Label).Distinct(StringComparer.Ordinal).Count()} Steuergeräten"
                : visible == 0 ? "Keine Funktion passt zur Suche." : $"{visible} von {ParameterCount} Funktionen";
        }
    }

    /// <summary>Kurznamen der codierbaren Steuergeräte, z. B. „GM5, LSZ, KOMBI“.</summary>
    public string EcuNames
    {
        get
        {
            // Bei der F-Serie stecken Komfort und Licht im selben Steuergerät (FEM).
            var names = Ecus.Select(e => e.Ecu.Label).Distinct(StringComparer.Ordinal).ToList();
            return names.Count switch
            {
                0 => "keinem Steuergerät",
                1 => names[0],
                _ => string.Join(", ", names.Take(names.Count - 1)) + " und " + names[^1],
            };
        }
    }

    public string IntroText =>
        $"Codierungen erst am virtuellen {_state.Vehicle.ShortName} ausprobieren: Das Auto reagiert live auf die Codierdaten im simulierten {EcuNames}.";

    /// <summary>Kombi im Stil des gewählten Fahrzeugs (Skalen, Beleuchtung, Tankinhalt).</summary>
    public ClusterStyle ClusterStyle => ClusterStyle.For(_state.Vehicle);

    /// <summary>Hinweis zum 3D-Modell, wenn das gewählte Fahrzeug kein eigenes eingebautes Modell hat.</summary>
    public string? ModelNote => _state.Vehicle.Id != Core.Vehicles.VehicleCatalog.Default.Id && CarModels.IsBuiltIn
        ? $"Für den {_state.Vehicle.ShortName} zeigt die Vorschau das eingebaute E46-Coupé – ein eigenes Modell lässt sich unten importieren."
        : null;

    // ---- Vorschau: 3D-Fahrzeug oder Kombiinstrument ----------------------------------------------

    /// <summary>Vorschau zeigt das Kombiinstrument statt des 3D-Fahrzeugs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewIs3D), nameof(PreviewTitle))]
    public partial bool PreviewCluster { get; set; }

    public bool PreviewIs3D
    {
        get => !PreviewCluster;
        set => PreviewCluster = !value;
    }

    public string PreviewTitle => PreviewCluster ? "Kombiinstrument" : "3D-Fahrzeug";

    /// <summary>„Ansicht wechseln: 3D-Fahrzeug / Kombiinstrument“.</summary>
    [RelayCommand]
    private void TogglePreview() => PreviewCluster = !PreviewCluster;

    public IReadOnlyList<OptionItem<LightSwitchPosition>> LightPositions { get; }

    /// <summary>3D-Modell (eingebaut oder importiert).</summary>
    public CarModelLibrary CarModels => _state.CarModels;

    /// <summary>3D-Szene: Straße (Fahrt) statt Studio. Wechselt beim Losfahren automatisch.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SceneKind), nameof(SceneStudio))]
    public partial bool SceneRoad { get; set; }

    public bool SceneStudio
    {
        get => !SceneRoad;
        set => SceneRoad = !value;
    }

    public CarScene SceneKind => Snapshot?.OnDyno == true ? CarScene.Dyno : SceneRoad ? CarScene.Road : CarScene.Showroom;

    /// <summary>Import eines 3D-Modells (Pfad kommt aus dem Dateidialog der Ansicht).</summary>
    public async Task ImportModelAsync(string path)
    {
        if (await CarModels.ImportAsync(path))
        {
            SetMessage($"3D-Modell übernommen: {CarModels.Description}. Gespeichert in {CarModelLibrary.Folder}.", false);
        }
        else
        {
            SetMessage(CarModels.Error ?? "3D-Modell konnte nicht geladen werden.", true);
        }
    }

    [RelayCommand]
    private void UseBuiltInModel()
    {
        CarModels.UseBuiltIn();
        SetMessage("Eingebautes E46-Coupé-Modell aktiv.", false);
        OnPropertyChanged(nameof(ModelNote));
    }

    [RelayCommand]
    private Task RotateModelUpAsync() => CarModels.RotateAsync(1, 0);

    [RelayCommand]
    private Task RotateModelFrontAsync() => CarModels.RotateAsync(0, 1);

    public ObservableCollection<BodyEventItem> Events { get; } = [];

    public string BackupFolder => AppFolders.Get(AppFolders.CodingBackups);

    [ObservableProperty]
    public partial BodySnapshot? Snapshot { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReadCommand), nameof(WriteCommand), nameof(RestoreCommand))]
    public partial bool IsSimulation { get; set; }

    [ObservableProperty]
    public partial bool IsLiveVehicle { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReadCommand), nameof(WriteCommand), nameof(RestoreCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string Message { get; set; } = "Mit dem Simulator verbinden, dann „Codierung lesen“.";

    [ObservableProperty]
    public partial bool MessageIsError { get; set; }

    [ObservableProperty]
    public partial OptionItem<LightSwitchPosition> SelectedLight { get; set; }

    [ObservableProperty]
    public partial bool LowBeamLeftDefect { get; set; }

    /// <summary>Im virtuellen Fahrzeug stecken hinten LEDs statt Glühlampen.</summary>
    [ObservableProperty]
    public partial bool LedRetrofit { get; set; }

    [ObservableProperty]
    public partial bool ReverseGear { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(WriteCommand))]
    public partial int ChangeCount { get; set; }

    public string WriteText => ChangeCount switch
    {
        0 => "Codierung schreiben",
        1 => "1 Änderung schreiben",
        _ => $"{ChangeCount} Änderungen schreiben",
    };

    public bool HasImage => Ecus.Any(e => e.Parameters.Any(p => p.IsKnown));

    public string StatusLine
    {
        get
        {
            var s = Snapshot;
            if (s is null)
            {
                return "Kein Simulator verbunden";
            }

            var parts = new List<string>
            {
                s.Ignition ? "Zündung ein" : "Zündung aus",
                s.EngineRunning ? "Motor läuft" : "Motor aus",
                string.Create(German, $"{s.SpeedKmh:0} km/h"),
                s.Locked ? "verriegelt" : "entriegelt",
            };
            if (s.DaytimeLights)
            {
                parts.Add("Tagfahrlicht an");
            }

            return string.Join(" · ", parts);
        }
    }

    private bool CanUseBus => IsSimulation && !IsBusy;

    private bool CanWrite => CanUseBus && ChangeCount > 0;

    [RelayCommand(CanExecute = nameof(CanUseBus))]
    private async Task ReadAsync()
    {
        await RunAsync(async (service, ct) =>
        {
            foreach (var group in Ecus)
            {
                group.Load(await service.ReadAsync(group.Ecu, ct));
                group.LastBackup = service.ListBackups(group.Ecu.Id).FirstOrDefault() is { } latest ? Path.GetFileName(latest) : null;
            }

            UpdateChangeCount();
            OnPropertyChanged(nameof(HasImage));
            SetMessage($"Codierdaten von {EcuNames} gelesen.", false);
        });
    }

    [RelayCommand(CanExecute = nameof(CanWrite))]
    private async Task WriteAsync()
    {
        await RunAsync(async (service, ct) =>
        {
            var lines = new List<string>();
            foreach (var group in Ecus.Where(g => g.HasChanges))
            {
                var values = group.Parameters.ToDictionary(p => p.Parameter.Id, p => p.Desired, StringComparer.Ordinal);
                var result = await service.WriteAsync(group.Ecu, values, ct);
                group.Load(result.After);
                group.LastBackup = Path.GetFileName(result.Backup.FilePath);
                lines.Add($"{group.Ecu.Id}: {string.Join(", ", result.Changes)} (Backup {Path.GetFileName(result.Backup.FilePath)}, Rücklesen identisch)");
            }

            UpdateChangeCount();
            SetMessage("Codiert und geprüft. " + string.Join(" · ", lines) + " – jetzt am Fahrzeug links testen.", false);
        });
    }

    [RelayCommand]
    private void Discard()
    {
        foreach (var p in Ecus.SelectMany(g => g.Parameters).Where(p => p.IsKnown))
        {
            p.Desired = p.IsCoded;
        }

        UpdateChangeCount();
    }

    /// <summary>Schreibt das jüngste Backup eines Steuergeräts zurück (Rücklese-Vergleich inklusive).</summary>
    [RelayCommand(CanExecute = nameof(CanUseBus))]
    private async Task RestoreAsync(CodingEcuViewModel? group)
    {
        if (group is null)
        {
            return;
        }

        await RunAsync(async (service, ct) =>
        {
            var latest = service.ListBackups(group.Ecu.Id).FirstOrDefault();
            if (latest is null)
            {
                SetMessage($"Für {group.Ecu.Id} gibt es noch kein Backup.", true);
                return;
            }

            var image = CodingService.LoadBackup(latest);
            await service.RestoreAsync(group.Ecu, image, ct);
            group.Load(image);
            UpdateChangeCount();
            SetMessage($"{group.Ecu.Id}: Backup {Path.GetFileName(latest)} zurückgeschrieben und geprüft.", false);
        });
    }

    // ---- Der Weg ans echte LSZ: Codierauszug von NCS Expert -----------------------------------

    private IEnumerable<CodingParameterViewModel> LampMonitoring =>
        Ecus.SelectMany(e => e.Parameters).Where(p => CodingCatalog.IsLampMonitoring(p.Parameter));

    /// <summary>Das Fahrzeug hat ein LSZ mit Kalt-/Warmüberwachung je Leuchte.</summary>
    public bool HasLampMonitoring => LampMonitoring.Any();

    [ObservableProperty]
    public partial string? NcsMessage { get; set; }

    /// <summary>Beide stehen am selben Rand: Eine neue Meldung löst den Hinweis zum Auszug ab.</summary>
    partial void OnMessageChanged(string value) => NcsMessage = null;

    /// <summary>Ist mindestens eine Überwachung auf „aus“ gestellt? Sonst sagt die Meldung, was fehlt.</summary>
    public bool ReadyForNcsTrace()
    {
        NcsMessage = LampMonitoring.All(p => p.Desired)
            ? "Stelle zuerst unten beim LSZ die Überwachung der betroffenen Leuchten auf „aus“, dann die Datei wählen."
            : null;
        return NcsMessage is null;
    }

    /// <summary>Schaltet im Auszug alles aus, was hier auf „aus“ steht. Ergebnis null: Es gibt nichts zu ändern.</summary>
    public string? ApplyToNcsTrace(string trace)
    {
        var switchedOff = LampMonitoring.Where(p => !p.Desired).Select(p => p.Parameter).ToList();
        var result = NcsTrace.SwitchOff(trace, switchedOff);
        NcsMessage = (result.Missing.Count == switchedOff.Count ? "In dieser Datei steht keiner der gewählten Einträge."
                         : result.Changed.Count == 0 ? "Die gewählten Einträge stehen schon auf nicht_aktiv."
                         : List("Auf nicht_aktiv gesetzt: ", result.Changed))
                     + List(" Dein LSZ hat keinen Eintrag für: ", result.Missing.Select(p => p.Name))
                     + List(" Weiterhin aktiv: ", result.StillActive);
        return result.Changed.Count == 0 ? null : result.Text;

        static string List(string title, IEnumerable<string> items) => items.Any() ? $"{title}{string.Join(", ", items)}." : string.Empty;
    }

    // ---- Szenarien am virtuellen Fahrzeug ----------------------------------------------------

    [RelayCommand]
    private void IgnitionOn() => _body?.IgnitionOn();

    [RelayCommand]
    private void IgnitionOff() => _body?.IgnitionOff();

    [RelayCommand]
    private void StartEngine() => _body?.StartEngine();

    [RelayCommand]
    private void StopEngine() => _body?.StopEngine();

    [RelayCommand]
    private void DriveOff()
    {
        _body?.DriveOff(30);
        SceneRoad = true;
    }

    [RelayCommand]
    private void Halt() => _body?.Halt();

    [RelayCommand]
    private void LockCar() => _body?.Lock();

    [RelayCommand]
    private void UnlockCar() => _body?.Unlock();

    [RelayCommand]
    private void IndicatorLeft() => _body?.TapIndicator(IndicatorSide.Left);

    [RelayCommand]
    private void IndicatorRight() => _body?.TapIndicator(IndicatorSide.Right);

    [RelayCommand]
    private void DriveFast()
    {
        _body?.DriveOff(80);
        SceneRoad = true;
    }

    [RelayCommand]
    private void ClearEvents() => Events.Clear();

    [RelayCommand]
    private async Task StartSimulatorAsync()
    {
        try
        {
            if (await _state.EnsureSimulatorAsync())
            {
                SetMessage("Simulator läuft – das virtuelle Fahrzeug ist bereit.", false);
            }
        }
        catch (Exception ex) when (ex is DiagnosticException or IOException or OperationCanceledException or InvalidOperationException)
        {
            SetMessage("Simulator konnte nicht starten: " + ex.Message, true);
        }
    }

    public bool IsLightOff
    {
        get => SelectedLight.Value == LightSwitchPosition.Off;
        set => SelectLight(value, LightSwitchPosition.Off);
    }

    public bool IsLightParking
    {
        get => SelectedLight.Value == LightSwitchPosition.Parking;
        set => SelectLight(value, LightSwitchPosition.Parking);
    }

    public bool IsLightLowBeam
    {
        get => SelectedLight.Value == LightSwitchPosition.LowBeam;
        set => SelectLight(value, LightSwitchPosition.LowBeam);
    }

    private void SelectLight(bool selected, LightSwitchPosition position)
    {
        if (selected)
        {
            SelectedLight = LightPositions.Single(p => p.Value == position);
        }
    }

    partial void OnSelectedLightChanged(OptionItem<LightSwitchPosition> value)
    {
        OnPropertyChanged(nameof(IsLightOff));
        OnPropertyChanged(nameof(IsLightParking));
        OnPropertyChanged(nameof(IsLightLowBeam));
        if (_body is { } body && value is not null)
        {
            body.SetLightSwitch(value.Value);
        }
    }

    partial void OnLowBeamLeftDefectChanged(bool value)
    {
        if (_state.Simulator is { } sim && sim.Engine.IsFaultActive(SimFault.LowBeamLeft) != value)
        {
            sim.Engine.SetFault(SimFault.LowBeamLeft, value);
        }
    }

    partial void OnLedRetrofitChanged(bool value) => _body?.SetLedRetrofit(value);

    partial void OnReverseGearChanged(bool value) => _body?.SetReverseGear(value);

    partial void OnSnapshotChanged(BodySnapshot? oldValue, BodySnapshot? newValue)
    {
        OnPropertyChanged(nameof(StatusLine));
        if (oldValue?.OnDyno != newValue?.OnDyno)
        {
            OnPropertyChanged(nameof(SceneKind));
        }
    }

    partial void OnChangeCountChanged(int value) => OnPropertyChanged(nameof(WriteText));

    protected override void OnActivated()
    {
        UpdateMode();
        if (_state.Simulator is { } sim)
        {
            // Defekte können inzwischen im Fehlerspeicher repariert worden sein.
            LowBeamLeftDefect = sim.Engine.IsFaultActive(SimFault.LowBeamLeft);
        }

        if (IsSimulation)
        {
            _timer.Start();
            ReadIfNeeded();
        }
        else if (!IsLiveVehicle)
        {
            // Nichts verbunden: Das virtuelle Fahrzeug startet von selbst, damit alles sofort bedienbar ist.
            StartSimulatorCommand.Execute(null);
        }
    }

    private void ReadIfNeeded()
    {
        if (!HasImage && ReadCommand.CanExecute(null))
        {
            ReadCommand.Execute(null);
        }
    }

    public override void Shutdown()
    {
        _timer.Stop();
        LightShow.Stop();
    }

    protected override void OnDeactivated()
    {
        _timer.Stop();
        LightShow.Stop();
    }

    private void OnDesiredChanged() => UpdateChangeCount();

    private void UpdateChangeCount()
    {
        foreach (var group in Ecus)
        {
            group.Refresh();
        }

        ChangeCount = Ecus.SelectMany(g => g.Parameters).Count(p => p.IsChanged);
    }

    private void Tick()
    {
        if (_body is { } body)
        {
            Snapshot = body.Snapshot();
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Mode))
        {
            UpdateMode();
        }
    }

    private void UpdateMode()
    {
        IsSimulation = _state.IsSimulation;
        IsLiveVehicle = _state.IsLiveVehicle;
        if (IsLiveVehicle)
        {
            // Lichtspiel wäre am echten Fahrzeug ein Stellglied-Test (Schreibzugriff) – nur virtuell.
            LightShow.Stop();
        }

        var body = _state.Simulator?.Body;
        if (ReferenceEquals(body, _body))
        {
            return;
        }

        if (_body is not null)
        {
            _body.EventRaised -= OnBodyEvent;
        }

        _body = body;
        Events.Clear();
        foreach (var group in Ecus)
        {
            foreach (var p in group.Parameters)
            {
                p.IsKnown = false;
            }

            group.ImageText = "Noch nicht gelesen";
            group.LastBackup = null;
        }

        UpdateChangeCount();
        OnPropertyChanged(nameof(HasImage));
        if (body is null)
        {
            _timer.Stop();
            Snapshot = null;
            SetMessage(
                IsLiveVehicle
                    ? "Codieren ist nur im Simulator freigegeben: Das Codier-Layout ist am echten Fahrzeug nicht bestätigt. Der Bus blockiert die Codier-Telegramme am Kabel."
                    : "Mit dem Simulator verbinden, dann „Codierung lesen“.",
                IsLiveVehicle);
            return;
        }

        body.EventRaised += OnBodyEvent;
        foreach (var ev in body.Events.TakeLast(30))
        {
            AddEvent(ev);
        }

        LowBeamLeftDefect = _state.Simulator!.Engine.IsFaultActive(SimFault.LowBeamLeft);
        LedRetrofit = false;
        ReverseGear = false;
        SelectedLight = LightPositions[0];
        body.SetLightSwitch(LightSwitchPosition.Off);
        Snapshot = body.Snapshot();
        SetMessage("Simulator verbunden – „Codierung lesen“ holt die Codierdaten.", false);
        if (IsActive)
        {
            _timer.Start();
            ReadIfNeeded();
        }
    }

    // Ereignisse kommen aus dem Simulator-Thread; der Dispatcher stammt aus dem Konstruktor (UI-Thread).
    private void OnBodyEvent(BodyEvent ev) => _ui.Post(() => AddEvent(ev));

    private void AddEvent(BodyEvent ev)
    {
        Events.Insert(0, new BodyEventItem(ev.Time.ToLocalTime().ToString("HH:mm:ss", German), ev.Source, ev.Text));
        while (Events.Count > 80)
        {
            Events.RemoveAt(Events.Count - 1);
        }
    }

    private async Task RunAsync(Func<CodingService, CancellationToken, Task> action)
    {
        await _oneAtATime.WaitAsync();
        try
        {
            var bus = _state.Bus;
            if (bus is null)
            {
                SetMessage("Nicht verbunden.", true);
                return;
            }

            IsBusy = true;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await action(new CodingService(bus, BackupFolder), timeout.Token);
        }
        catch (Exception ex) when (ex is DiagnosticException or CodingException or IOException or FormatException
                                       or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            SetMessage(ex.Message, true);
        }
        finally
        {
            IsBusy = false;
            _oneAtATime.Release();
        }
    }

    private void SetMessage(string text, bool error)
    {
        Message = text;
        MessageIsError = error;
    }
}
