using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using E46.App.Services;
using E46.Core.Service;
using E46.Core.Vehicles;
using E46.Diagnostics;
using E46.Protocols;
using E46.Simulator;

namespace E46.App.ViewModels;

/// <summary>Eine Zeile im Kilometer- oder FIN-Abgleich.</summary>
public sealed record CheckRow(string Label, string Name, string Value, string Note, bool HasValue, bool IsDeviating);

/// <summary>Ein Testfall für den Gebrauchtwagen-Check (Simulator).</summary>
public sealed record CheckScenarioOption(ManipulationScenario Scenario, string Title, string Description)
{
    public override string ToString() => Title;
}

/// <summary>Eine Vorbedingung (z. B. für die DPF-Regeneration).</summary>
public sealed record PreconditionItem(string Text, bool Met);

/// <summary>Batterietyp zur Auswahl.</summary>
public sealed record BatteryTypeOption(BatteryType Type, string Title)
{
    public override string ToString() => Title;
}

/// <summary>Ein Serviceumfang der Wartungsanzeige.</summary>
public sealed partial class ServiceItemRow(ServiceItemStatus status, string remaining) : ViewModelBase
{
    public ServiceItemStatus Status { get; } = status;

    public ServiceItem Item => Status.Item;

    public string Name => Status.Name;

    public double Percent => Status.RemainingPercent;

    public string Remaining { get; } = remaining;

    public bool IsDue => Status.Due;

    public bool IsLow => !Status.Due && Status.RemainingPercent < 20;
}

/// <summary>
/// Werkstatt-Tab „Service &amp; Fahrzeug-Check“: Gebrauchtwagen-Check (Kilometerstand und FIN aller
/// Steuergeräte), Wartungsanzeige zurücksetzen (CBS/SIA), Batteriewechsel registrieren, DPF-Regeneration.
/// Lesen geht auch am echten Fahrzeug (nur lesende Dienste); alles Schreibende nur im Simulator und erst
/// nach Bestätigung.
/// </summary>
public sealed partial class ServiceViewModel : PageViewModel
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private static readonly string[] DpfIds =
        ["dpf_soot", "dpf_ash", "dpf_dp", "dpf_temp", "dpf_regen", "dpf_km", "coolant", "rpm", "speed", "fuel_level"];

    private readonly AppState _state;
    private IDisposable? _subscription;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Func<Task>? _pendingAction;

    public ServiceViewModel(AppState state)
        : base("Service & Check", "Icon.Service")
    {
        _state = state;
        Vehicle = state.Vehicle;
        Scenarios =
        [
            new(ManipulationScenario.Original, "Originalzustand", "Alle Steuergeräte passen zusammen."),
            new(ManipulationScenario.ClusterRolledBack, "Tacho zurückgedreht", "Kombi zeigt 92.000 km weniger – die anderen Steuergeräte kennen noch den echten Stand."),
            new(ManipulationScenario.ClusterAndLightModuleRolledBack, $"Kombi und {Vehicle.LightModuleName} zurückgedreht", "Beide Anzeigen-Speicher manipuliert – Motorsteuergerät und Zugangssystem verraten es."),
            new(ManipulationScenario.EngineEcuSwapped, Vehicle.IsVag ? "Gebrauchtes Motorsteuergerät eingebaut" : $"Gebrauchte {Vehicle.Engine.EcuKind} eingebaut", "Motorsteuergerät aus einem anderen Fahrzeug: fremde FIN, höherer Kilometerstand."),
            new(ManipulationScenario.ClusterSwapped, "Kombi getauscht", "Kombiinstrument aus einem anderen Fahrzeug: fremde FIN, 61.000 km."),
        ];
        SelectedScenario = Scenarios[0];
        BatteryCapacities = Vehicle.Battery.AllowedCapacities;
        SelectedCapacity = Vehicle.Battery.CapacityAh;
        BatteryTypes = [new(BatteryType.LeadAcid, "Blei-Säure (Nassbatterie)"), new(BatteryType.Agm, "AGM (Vlies)")];
        SelectedBatteryType = BatteryTypes.First(t => t.Type == Vehicle.Battery.Type);
        InitializeInjectors();
        _state.PropertyChanged += OnStateChanged;
        UpdatePreconditions(new Dictionary<string, double>());
    }

    public VehicleSpec Vehicle { get; }

    public string Subtitle => string.Create(
        German,
        $"{Vehicle.Name} · {(Vehicle.HasCbs ? "CBS-Wartungsanzeige" : Vehicle.IsVag ? "Service-Intervallanzeige (WIV)" : "SIA-Serviceanzeige")} · {(Vehicle.Battery.HasIbs ? "Batteriesensor (IBS)" : "ohne IBS")} · {(Vehicle.Engine.HasDpf ? "mit Partikelfilter" : "ohne Partikelfilter")}");

    public bool IsSimulation => _state.IsSimulation;

    public bool IsLiveVehicle => _state.IsLiveVehicle;

    /// <summary>Hinweis oben: Simulator / echtes Fahrzeug.</summary>
    public string ModeNote => _state.IsLiveVehicle
        ? "Echtes Fahrzeug: Kilometerstände, FIN und Wartungsanzeige werden nur gelesen (Telegramme unbestätigt). Zurücksetzen, Registrieren und Regenerieren sind am echten Fahrzeug gesperrt."
        : Vehicle.RealVehicleSupported
            ? "Im Simulator voll testbar. Am echten E46 wird später nur gelesen – Schreiben bleibt dort gesperrt, bis die Telegramme bestätigt sind."
            : $"Im Simulator voll testbar. {Vehicle.RealVehicleNote}";

    // ---------------- Bestätigung und Meldungen ----------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingConfirmation))]
    public partial string? ConfirmText { get; set; }

    public bool HasPendingConfirmation => ConfirmText is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; set; }

    [ObservableProperty]
    public partial bool MessageIsError { get; set; }

    public bool HasMessage => !string.IsNullOrEmpty(Message);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCheckCommand), nameof(ReadServiceCommand), nameof(ReadBatteryCommand), nameof(ConfirmCommand))]
    public partial bool IsBusy { get; set; }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task ConfirmAsync()
    {
        var action = _pendingAction;
        _pendingAction = null;
        ConfirmText = null;
        if (action is not null)
        {
            await RunAsync(action);
        }
    }

    [RelayCommand]
    private void CancelConfirm()
    {
        _pendingAction = null;
        ConfirmText = null;
        SetMessage("Abgebrochen – es wurde nichts geändert.", false);
    }

    private void AskConfirmation(string text, Func<Task> action)
    {
        if (_state.IsLiveVehicle)
        {
            SetMessage("Am echten Fahrzeug gesperrt: Diese Funktion schreibt ins Steuergerät und ist nur im Simulator freigegeben.", true);
            return;
        }

        _pendingAction = action;
        ConfirmText = text;
    }

    // ---------------- Gebrauchtwagen-Check ----------------

    public ObservableCollection<CheckRow> OdometerRows { get; } = [];

    public ObservableCollection<CheckRow> VinRows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OdometerOk), nameof(OdometerAlarm), nameof(OdometerHint), nameof(HasCheck))]
    public partial CheckVerdict? OdometerVerdict { get; set; }

    [ObservableProperty]
    public partial string OdometerHeadline { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<string> OdometerFindings { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VinOk), nameof(VinAlarm), nameof(VinHint))]
    public partial CheckVerdict? VinVerdict { get; set; }

    [ObservableProperty]
    public partial string VinHeadline { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<string> VinFindings { get; set; } = [];

    /// <summary>FIN vom Typenschild / Fahrzeugschein (optional, sonst zählt die Mehrheit der Steuergeräte).</summary>
    [ObservableProperty]
    public partial string ReferenceVin { get; set; } = string.Empty;

    public bool HasCheck => OdometerVerdict is not null;

    public bool OdometerOk => OdometerVerdict == CheckVerdict.Ok;

    public bool OdometerHint => OdometerVerdict == CheckVerdict.Hint;

    public bool OdometerAlarm => OdometerVerdict == CheckVerdict.Alarm;

    public bool VinOk => VinVerdict == CheckVerdict.Ok;

    public bool VinHint => VinVerdict == CheckVerdict.Hint;

    public bool VinAlarm => VinVerdict == CheckVerdict.Alarm;

    public IReadOnlyList<CheckScenarioOption> Scenarios { get; }

    [ObservableProperty]
    public partial CheckScenarioOption SelectedScenario { get; set; }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RunCheckAsync() => RunAsync(async () =>
    {
        var client = await ClientAsync();
        var odometers = await client.ReadOdometersAsync(CancellationToken.None);
        var vins = await client.ReadVinsAsync(CancellationToken.None);
        var odo = VehicleServiceClient.EvaluateOdometers(odometers);
        var vin = VehicleServiceClient.EvaluateVins(vins, string.IsNullOrWhiteSpace(ReferenceVin) ? null : ReferenceVin);
        var max = odometers.Where(v => v.Km is not null).Select(v => v.Km!.Value).DefaultIfEmpty(0).Max();
        OdometerRows.Clear();
        foreach (var v in odometers)
        {
            var deviating = v.Km is { } km && max - km > VehicleServiceClient.OdometerToleranceKm;
            OdometerRows.Add(new CheckRow(
                v.EcuLabel,
                v.EcuName,
                v.Km is { } k ? string.Create(German, $"{k:N0} km") : "–",
                v.Note ?? string.Empty,
                v.Km is not null,
                deviating));
        }

        var majority = vins.Where(v => v.Vin is not null).GroupBy(v => v.Vin![^7..]).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
        var reference = string.IsNullOrWhiteSpace(ReferenceVin) ? majority : ReferenceVin.Trim().ToUpperInvariant()[^Math.Min(7, ReferenceVin.Trim().Length)..];
        VinRows.Clear();
        foreach (var v in vins)
        {
            VinRows.Add(new CheckRow(
                v.EcuLabel,
                v.EcuName,
                v.Vin ?? "–",
                v.Note ?? string.Empty,
                v.Vin is not null,
                v.Vin is { } text && reference is not null && text[^7..] != reference));
        }

        OdometerVerdict = odo.Verdict;
        OdometerHeadline = odo.Headline;
        OdometerFindings = odo.Findings;
        VinVerdict = vin.Verdict;
        VinHeadline = vin.Headline;
        VinFindings = vin.Findings;
        var alarm = odo.Verdict == CheckVerdict.Alarm || vin.Verdict == CheckVerdict.Alarm;
        SetMessage(alarm
            ? "Abgleich fertig: Widersprüche gefunden – Details unten."
            : "Abgleich fertig: Kilometerstände und Fahrgestellnummern sind stimmig.", alarm);
    });

    [RelayCommand]
    private async Task ApplyScenarioAsync()
    {
        if (_state.IsLiveVehicle)
        {
            SetMessage("Testfälle gibt es nur im Simulator.", true);
            return;
        }

        if (!await _state.EnsureSimulatorAsync() || _state.Simulator is not { } sim)
        {
            return;
        }

        sim.Service.ApplyScenario(SelectedScenario.Scenario);
        SetMessage($"Testfall „{SelectedScenario.Title}“ eingespielt. Jetzt „Abgleich starten“.", false);
        await RunCheckAsync();
    }

    // ---------------- Wartungsanzeige ----------------

    public ObservableCollection<ServiceItemRow> ServiceItems { get; } = [];

    public string ServiceSystemText => Vehicle.HasCbs
        ? "CBS – zustandsabhängige Wartung. Das Kombi rechnet Restweg und Restzeit je Umfang."
        : Vehicle.IsVag
            ? "WIV – Service-Intervallanzeige des VW-Konzerns: Ölservice und Inspektion nach Weg und Zeit (LongLife oder fest). Bremsbeläge haben nur einen Verschleißkontakt, kein Intervall."
            : "SIA – Service-Intervall-Anzeige des E46: Ölservice und Inspektion nach Weg, Bremsflüssigkeit nach Zeit. Bremsbeläge haben nur einen Verschleißkontakt, kein Intervall.";

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task ReadServiceAsync() => RunAsync(async () =>
    {
        var client = await ClientAsync();
        ShowService(await client.ReadServiceAsync(CancellationToken.None));
        SetMessage("Wartungsanzeige gelesen.", false);
    });

    [RelayCommand]
    private void ResetService(ServiceItemRow? row)
    {
        if (row is null)
        {
            return;
        }

        AskConfirmation(
            $"„{row.Name}“ im Kombi zurücksetzen? Das Intervall beginnt neu – nur nach erledigtem Service.",
            async () =>
            {
                var client = await ClientAsync();
                var after = await client.ResetServiceAsync(row.Item, CancellationToken.None);
                ShowService(await client.ReadServiceAsync(CancellationToken.None));
                SetMessage($"{after.Name} zurückgesetzt: {RemainingText(after)}.", false);
            });
    }

    private void ShowService(IReadOnlyList<ServiceItemStatus> items)
    {
        ServiceItems.Clear();
        foreach (var item in items)
        {
            ServiceItems.Add(new ServiceItemRow(item, RemainingText(item)));
        }
    }

    private static string RemainingText(ServiceItemStatus s)
    {
        var parts = new List<string>();
        if (s.RemainingKm is { } km)
        {
            parts.Add(km < 0 ? string.Create(German, $"{-km:N0} km überzogen") : string.Create(German, $"noch {km:N0} km"));
        }

        if (s.RemainingMonths is { } m)
        {
            parts.Add(m < 0 ? $"{-m} Monate überzogen" : m == 1 ? "noch 1 Monat" : $"noch {m} Monate");
        }

        return parts.Count == 0 ? $"{s.RemainingPercent} %" : string.Join(" · ", parts);
    }

    // ---------------- Batterie ----------------

    public bool HasIbs => Vehicle.Battery.HasIbs;

    public string BatteryNote => HasIbs
        ? string.Create(German, $"Der {Vehicle.ShortName} hat einen intelligenten Batteriesensor (IBS). Nach dem Tausch muss die neue Batterie registriert werden, sonst lädt das Energiemanagement mit der Kennlinie der alten Batterie (Über- oder Unterladung). Bei anderer Kapazität oder anderem Typ zusätzlich codieren (Fahrzeugauftrag).")
        : string.Create(German, $"Der {Vehicle.ShortName} hat keinen IBS: Ein Batteriewechsel muss nicht registriert werden. Gleiche Kapazität ({Vehicle.Battery.CapacityAh} Ah) und Bauart einbauen.");

    public IReadOnlyList<int> BatteryCapacities { get; }

    [ObservableProperty]
    public partial int SelectedCapacity { get; set; }

    public IReadOnlyList<BatteryTypeOption> BatteryTypes { get; }

    [ObservableProperty]
    public partial BatteryTypeOption SelectedBatteryType { get; set; }

    [ObservableProperty]
    public partial string BatteryStatus { get; set; } = "Noch nicht gelesen.";

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task ReadBatteryAsync() => RunAsync(async () =>
    {
        if (!HasIbs)
        {
            BatteryStatus = $"Kein IBS – Serienbatterie {Vehicle.Battery.CapacityAh} Ah {TypeName(Vehicle.Battery.Type)}.";
            return;
        }

        var client = await ClientAsync();
        ShowBattery(await client.ReadBatteryAsync(CancellationToken.None));
    });

    [RelayCommand]
    private void RegisterBattery()
    {
        if (!HasIbs)
        {
            SetMessage(BatteryNote, false);
            return;
        }

        var ah = SelectedCapacity;
        var type = SelectedBatteryType.Type;
        AskConfirmation(
            string.Create(German, $"Batteriewechsel registrieren: {ah} Ah, {TypeName(type)}? Nur nach dem Einbau einer neuen Batterie."),
            async () =>
            {
                var client = await ClientAsync();
                var after = await client.RegisterBatteryAsync(ah, type, CancellationToken.None);
                ShowBattery(after);
                SetMessage(string.Create(German, $"Batteriewechsel registriert: {after.CapacityAh} Ah {TypeName(after.Type)} bei {after.RegisteredAtKm:N0} km."), false);
            });
    }

    private void ShowBattery(BatteryRegistration b) => BatteryStatus = string.Create(
        German,
        $"Registriert: {b.CapacityAh} Ah {TypeName(b.Type)} · bei {b.RegisteredAtKm:N0} km · vor {b.DaysSinceRegistration} Tagen · Ladezustand {b.StateOfChargePercent} % · Zustand {b.StateOfHealthPercent} %");

    private static string TypeName(BatteryType type) => type == BatteryType.Agm ? "AGM" : "Blei-Säure";

    // ---------------- Partikelfilter ----------------

    public bool HasDpf => Vehicle.Engine.HasDpf;

    public string DpfNote => HasDpf
        ? string.Create(German, $"{Vehicle.Engine.Code}: Das Motorsteuergerät regeneriert ab ca. {EngineModel.DpfRegenThreshold:0} g Ruß selbst (Fahrt über 50 km/h). Die Zwangsregeneration im Stand braucht Kühlmittel über {EngineModel.DpfMinCoolant:0} °C, stehendes Fahrzeug, keinen Notlauf und mindestens 15 % Tank (1/4 empfohlen).")
        : $"Der {Vehicle.ShortName} ({Vehicle.Year}, {Vehicle.Engine.Code}) hat keinen Dieselpartikelfilter – Regeneration entfällt.";

    [ObservableProperty]
    public partial string DpfSoot { get; set; } = "–";

    [ObservableProperty]
    public partial double DpfLoadPercent { get; set; }

    [ObservableProperty]
    public partial string DpfAsh { get; set; } = "–";

    [ObservableProperty]
    public partial string DpfPressure { get; set; } = "–";

    [ObservableProperty]
    public partial string DpfTemperature { get; set; } = "–";

    [ObservableProperty]
    public partial string DpfDistance { get; set; } = "–";

    [ObservableProperty]
    public partial string DpfState { get; set; } = "–";

    [ObservableProperty]
    public partial bool DpfRegenerating { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<PreconditionItem> Preconditions { get; set; } = [];

    [RelayCommand]
    private void RequestRegeneration()
    {
        if (!HasDpf)
        {
            SetMessage(DpfNote, false);
            return;
        }

        AskConfirmation(
            "Zwangsregeneration anfordern? Der Motor läuft dabei 10–20 Minuten mit erhöhter Leerlaufdrehzahl, die Abgasanlage wird über 600 °C heiß. Nicht in geschlossenen Räumen ohne Absaugung, nichts Brennbares unter dem Fahrzeug.",
            async () =>
            {
                var client = await ClientAsync();
                try
                {
                    await client.RequestDpfRegenerationAsync(CancellationToken.None);
                    SetMessage("Regeneration angefordert – das Motorsteuergerät heizt auf. Fortschritt unten (Rußmasse, Temperatur vor DPF).", false);
                }
                catch (NegativeResponseException)
                {
                    var open = Preconditions.Where(p => !p.Met).Select(p => p.Text).ToList();
                    SetMessage(
                        "Das Motorsteuergerät lehnt ab (Bedingungen nicht erfüllt)" + (open.Count > 0 ? ": " + string.Join(" · ", open) : "."),
                        true);
                }
            });
    }

    [RelayCommand]
    private async Task SimStartEngineAsync()
    {
        if (await SimulatorAsync() is { } sim)
        {
            sim.Body.StartEngine();
            SetMessage("Motor läuft (Simulator).", false);
        }
    }

    [RelayCommand]
    private async Task SimWarmUpAsync()
    {
        if (await SimulatorAsync() is { } sim)
        {
            if (!sim.Engine.IsRunning)
            {
                sim.Body.StartEngine();
            }

            sim.Engine.WarmUp();
            SetMessage("Motor ist betriebswarm (Simulator: Kühlmittel 90 °C).", false);
        }
    }

    [RelayCommand]
    private async Task SimLoadSootAsync()
    {
        if (await SimulatorAsync() is { } sim)
        {
            sim.Engine.SetDpfSoot(27.5);
            SetMessage("Simulator: Rußbeladung auf 27,5 g gesetzt (viel Kurzstrecke).", false);
        }
    }

    private void UpdateDpf(IReadOnlyDictionary<string, double> v)
    {
        if (v.TryGetValue("dpf_soot", out var soot))
        {
            DpfSoot = soot.ToString("0.0", German) + " g";
            DpfLoadPercent = Math.Clamp(soot / EngineModel.DpfRegenThreshold * 100, 0, 150);
        }

        if (v.TryGetValue("dpf_ash", out var ash))
        {
            DpfAsh = ash.ToString("0", German) + " g";
        }

        if (v.TryGetValue("dpf_dp", out var dp))
        {
            DpfPressure = dp.ToString("0", German) + " mbar";
        }

        if (v.TryGetValue("dpf_temp", out var t))
        {
            DpfTemperature = t.ToString("0", German) + " °C";
        }

        if (v.TryGetValue("dpf_km", out var km))
        {
            DpfDistance = km.ToString("0", German) + " km";
        }

        if (v.TryGetValue("dpf_regen", out var regen))
        {
            DpfRegenerating = regen >= 1;
            DpfState = (int)Math.Round(regen) switch
            {
                1 => "angefordert – heizt auf",
                2 => "Regeneration aktiv",
                _ => "keine Regeneration",
            };
        }

        UpdatePreconditions(v);
    }

    private void UpdatePreconditions(IReadOnlyDictionary<string, double> v)
    {
        if (!HasDpf)
        {
            Preconditions = [];
            return;
        }

        var coolant = v.TryGetValue("coolant", out var c) ? c : (double?)null;
        var rpm = v.TryGetValue("rpm", out var r) ? r : (double?)null;
        var speed = v.TryGetValue("speed", out var s) ? s : (double?)null;
        var fuel = v.TryGetValue("fuel_level", out var f) ? f : (double?)null;
        var limp = _state.Simulator?.Engine.LimpMode ?? false;
        Preconditions =
        [
            new(rpm is { } rr ? string.Create(German, $"Motor läuft ({rr:0} 1/min)") : "Motor läuft", rpm > 400),
            new(coolant is { } cc ? string.Create(German, $"Kühlmittel über {EngineModel.DpfMinCoolant:0} °C (jetzt {cc:0} °C)") : $"Kühlmittel über {EngineModel.DpfMinCoolant:0} °C", coolant > EngineModel.DpfMinCoolant),
            new("Fahrzeug steht", speed is < 1),
            new("Kein Notlauf", !limp),
            new(fuel is { } ff ? string.Create(German, $"Tank nicht fast leer, mind. 15 % (jetzt {ff:0} l)") : "Tank nicht fast leer, mind. 15 %", fuel >= Vehicle.FuelTankLiters * 0.15),
        ];
    }

    // ---------------- Infrastruktur ----------------

    private bool CanRun() => !IsBusy;

    /// <summary>Führt Aktionen nacheinander aus (nie zwei Anfragen gleichzeitig auf dem Bus).</summary>
    private async Task RunAsync(Func<Task> action)
    {
        await _gate.WaitAsync();
        IsBusy = true;
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is DiagnosticException or InvalidOperationException or ArgumentException or KeyNotFoundException or TimeoutException)
        {
            SetMessage(ex.Message, true);
        }
        finally
        {
            IsBusy = false;
            _gate.Release();
        }
    }

    private async Task<VehicleServiceClient> ClientAsync()
    {
        if (!_state.IsConnected && !await _state.EnsureSimulatorAsync())
        {
            throw new InvalidOperationException("Nicht verbunden – unter „Verbindung“ Simulator oder Kabel wählen.");
        }

        return new VehicleServiceClient(_state.Bus ?? throw new InvalidOperationException("Nicht verbunden."), Vehicle);
    }

    private async Task<VirtualKLineBus?> SimulatorAsync()
    {
        if (_state.IsLiveVehicle)
        {
            SetMessage("Nur im Simulator.", true);
            return null;
        }

        return await _state.EnsureSimulatorAsync() ? _state.Simulator : null;
    }

    private void SetMessage(string text, bool error)
    {
        Message = text;
        MessageIsError = error;
    }

    protected override void OnActivated()
    {
        Resubscribe();
        if (_state.IsConnected && ServiceItems.Count == 0)
        {
            // Beim Öffnen gleich den Stand zeigen (nur lesende Anfragen).
            _ = RunAsync(async () =>
            {
                var client = await ClientAsync();
                ShowService(await client.ReadServiceAsync(CancellationToken.None));
                if (HasIbs)
                {
                    ShowBattery(await client.ReadBatteryAsync(CancellationToken.None));
                }
            });
        }
    }

    protected override void OnDeactivated()
    {
        _subscription?.Dispose();
        _subscription = null;
    }

    public override void Shutdown() => OnDeactivated();

    private void Resubscribe()
    {
        _subscription?.Dispose();
        _subscription = null;
        if (_state.IsConnected && IsActive)
        {
            var ids = InjectorBalance.SignalsFor(Vehicle).Concat(HasDpf ? DpfIds : []).Distinct(StringComparer.Ordinal)
                .Where(id => _state.Profile.Measurements.Any(m => m.Id == id));
            _subscription = _state.Hub.Subscribe(ids, OnLiveValues, TimeSpan.FromMilliseconds(300));
        }
    }

    private void OnLiveValues(LiveSample sample)
    {
        UpdateInjectors(sample.Values);
        if (HasDpf)
        {
            UpdateDpf(sample.Values);
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.Mode))
        {
            return;
        }

        OnPropertyChanged(nameof(IsSimulation));
        OnPropertyChanged(nameof(IsLiveVehicle));
        OnPropertyChanged(nameof(ModeNote));
        if (!_state.IsConnected)
        {
            ServiceItems.Clear();
        }

        if (IsActive)
        {
            OnActivated();
        }
    }
}
