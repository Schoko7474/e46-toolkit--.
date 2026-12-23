using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.App.Services;
using TrackCore.Tuning;
using TrackCore.Tuning.EcuFiles;

namespace TrackCore.App.ViewModels;

/// <summary>Ein Befund mit Farbe.</summary>
public sealed record EcuFindingItem(string Text, bool IsError, bool IsWarning)
{
    public bool IsInfo => !IsError && !IsWarning;
}

/// <summary>Eine Zeile des Motorschutz-Checks mit Farbe.</summary>
public sealed record GuardItem(GuardRow Row)
{
    public string Subject => Row.Subject;

    public string Text => Row.Text;

    /// <summary>Grün nur bei bestätigten Adressen: „In Ordnung“ an einer vermuteten Stelle ist noch kein Beleg.</summary>
    public bool IsOk => Row.Status == GuardStatus.Ok && !Row.Suspected;

    public bool IsExceeded => Row.Status == GuardStatus.Exceeded;

    public bool IsOpen => !IsOk && !IsExceeded;

    public string StatusText => Row.Status switch
    {
        GuardStatus.Ok => Row.Suspected ? "in Ordnung, Adresse vermutet" : "in Ordnung",
        GuardStatus.Exceeded => Row.Suspected ? "Grenze überschritten, Adresse vermutet" : "Grenze überschritten",
        GuardStatus.Caution => "knapp an der Grenze",
        _ => "nicht prüfbar",
    };
}

/// <summary>Eine Stufe zur Auswahl in Schritt 2.</summary>
public sealed record StageChoice(StageProfile Profile, bool IsApplied)
{
    public string Name => Profile.Name;

    public string Target => Profile.Target;

    public string Summary => Profile.Summary;

    public string? Notice => Profile.Notice;

    public string ButtonText => IsApplied ? "Angewendet" : "Auf mein Original anwenden";
}

/// <summary>
/// Kennfeld-Werkstatt für echte .bin-Dateien: eine Stufe auf das eigene Original anwenden oder eine eigene Datei
/// damit vergleichen, Motorschutz und Prüfsummen prüfen, fertige Flash-Datei mit Prüfbericht ablegen. Dateien über den
/// Schutzgrenzen bleiben gesperrt. Mit dem Fahrzeug spricht diese Seite nicht.
/// </summary>
public sealed partial class EcuFileViewModel : PageViewModel
{
    /// <summary>Größte Datei, die geladen wird (die Abbilder dieser Steuergeräte haben höchstens 4–8 MiB).</summary>
    public const int MaxFileBytes = 16 * 1024 * 1024;

    /// <summary>Mit Kennung am Anfang, damit auch ältere Editoren die Umlaute richtig zeigen.</summary>
    private static readonly System.Text.UTF8Encoding Utf8WithMark = new(encoderShouldEmitUTF8Identifier: true);

    private readonly AppState _state;
    private byte[]? _original;
    private byte[]? _own;
    private MapDefinitionSet? _definitions;

    /// <summary>Hat der Benutzer die Vorlage selbst gewählt (true) oder entfernt (false)?</summary>
    private bool? _templateChoice;
    private int _run;

    public EcuFileViewModel(AppState state, EcuFileViewModel? previous = null)
        : base("Kennfeld-Werkstatt", "Icon.Chip")
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
        if (previous is not null)
        {
            // Beim Fahrzeugwechsel bleiben die geladenen Dateien stehen und werden neu bewertet.
            (_original, _own, _definitions) = (previous._original, previous._own, previous._definitions);
            (OriginalName, OwnName, OriginalPath, BackupText, Stage) = (previous.OriginalName, previous.OwnName, previous.OriginalPath, previous.BackupText, previous.Stage);
        }

        // Beim EDC16C1 ist die Vorlage von Anfang an gewählt. Woanders gilt sie nur, wenn der Benutzer sie selbst wählt.
        _templateChoice = previous?._templateChoice;
        if (_definitions is null && _templateChoice != false && EcuTemplates.IsMadeFor(state.Vehicle))
        {
            _definitions = EcuTemplates.Edc16C1();
        }
        else if (IsTemplate && !(_templateChoice == true ? EcuTemplates.Fits(state.Vehicle) : EcuTemplates.IsMadeFor(state.Vehicle)))
        {
            _definitions = null;
        }

        if (EcuTemplates.IsMadeFor(state.Vehicle))
        {
            _ = PlaceTemplate();
        }

        if (previous is not null)
        {
            _ = CompareAsync();
        }
    }

    public string VehicleText => $"{_state.Vehicle.Name} · {_state.Vehicle.Engine.EcuName}";

    [ObservableProperty]
    public partial string? OriginalName { get; private set; }

    [ObservableProperty]
    public partial string? OwnName { get; private set; }

    /// <summary>Speicherort des Originals: Diese Datei wird nie überschrieben.</summary>
    public string? OriginalPath { get; private set; }

    /// <summary>Wo die automatische Sicherungskopie des Originals liegt.</summary>
    [ObservableProperty]
    public partial string? BackupText { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport), nameof(IsComparable), nameof(OriginalText), nameof(OwnText), nameof(Findings), nameof(Guard), nameof(Areas), nameof(Checksums), nameof(AreaSummary), nameof(ChecksumSummary), nameof(HasChecksums), nameof(HasAreas))]
    [NotifyPropertyChangedFor(nameof(ExportText), nameof(DefinitionText), nameof(IsLocked), nameof(Locks), nameof(NeedsConfirmation), nameof(Cautions), nameof(ShowChecklist))]
    [NotifyPropertyChangedFor(nameof(CanCorrect), nameof(CanExport), nameof(CorrectNote))]
    public partial EcuReport? Report { get; private set; }

    /// <summary>Urteil der Motorschutz-Sperre über die geladene Datei.</summary>
    private FlashVerdict _verdict = new([], []);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplyStage), nameof(CanCorrect), nameof(CanExport), nameof(CorrectNote))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Ergebnis der zuletzt gewählten Stufe (null: eigene Datei oder noch keine Wahl).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Stages), nameof(StageSteps), nameof(HasStageSteps), nameof(StageProblems), nameof(HasStageProblems), nameof(StageHeadline))]
    public partial StageResult? Stage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial bool MessageIsError { get; private set; }

    public bool HasMessage => !string.IsNullOrEmpty(Message);

    [ObservableProperty]
    public partial ChangedArea? SelectedArea { get; set; }

    /// <summary>Erste Adresse der Hex-Ansicht.</summary>
    [ObservableProperty]
    public partial int HexAddress { get; set; }

    /// <summary>Eingabefeld „Adresse“ (hexadezimal).</summary>
    [ObservableProperty]
    public partial string AddressInput { get; set; } = string.Empty;

    public byte[]? OriginalBytes => IsComparable ? _original : null;

    public byte[]? OwnBytes => IsComparable ? _own : null;

    public bool HasReport => Report is not null;

    public bool IsComparable => Report?.IsComparable == true;

    public bool HasDefinitions => _definitions is not null;

    public string OriginalText => Describe(OriginalName, _original, "Ausgelesenes Original des Steuergeräts (Backup)");

    public string OwnText => Describe(OwnName, _own, CanUseStages ? "Stufe wählen oder eine eigene Datei laden" : "Dein abgestimmter Datenstand");

    /// <summary>Gibt es für dieses Fahrzeug Stufen? (M47TU mit EDC16C1)</summary>
    public bool CanUseStages => StageProfiles.Fits(_state.Vehicle);

    public bool CanApplyStage => _original is not null && !IsBusy;

    public IReadOnlyList<StageChoice> Stages => CanUseStages ? [.. StageProfiles.All.Select(p => new StageChoice(p, Stage is { Success: true } s && s.Profile == p))] : [];

    public string StageHeadline => Stage switch
    {
        null => string.Empty,
        { Success: true } s => $"Was „{s.Profile.Name}“ an deinem Original ändert",
        var s => $"„{s.Profile.Name}“ ist auf dieses Original nicht anwendbar",
    };

    public IReadOnlyList<string> StageSteps => Stage is { Success: true } s ? s.Steps : [];

    public bool HasStageSteps => StageSteps.Count > 0;

    public string StageProblems => Stage is { Success: false } s ? string.Join(Environment.NewLine, s.Problems) : string.Empty;

    public bool HasStageProblems => StageProblems.Length > 0;

    /// <summary>Ist die mitgelieferte Vorlage gewählt?</summary>
    public bool IsTemplate => _definitions?.Source == EcuTemplates.Edc16C1Name;

    public bool CanUseTemplate => !IsTemplate && EcuTemplates.Fits(_state.Vehicle);

    public string DefinitionText
    {
        get
        {
            if (_definitions is not { } d)
            {
                return "TunerPro-Definition (.xdf) oder Adressliste (.csv)" + (CanUseTemplate ? ", oder die mitgelieferte EDC16C1-Vorlage. " : ". ") +
                       "Ohne Definition ist der Motorschutz-Check nicht möglich.";
            }

            if (d.Patterns.Count == 0)
            {
                return $"{d.Source} · {d.Maps.Count} Kennfelder";
            }

            if (Report?.Definitions is not { } found)
            {
                return $"{d.Source} · sucht Ladedruck, Raildruck, Fahrerwunsch und Drehmomentbegrenzer am Aufbau im Original";
            }

            var text = $"{d.Source} · {found.Maps.Count(m => m.Role != MapRole.Other)} Kennfelder im Original erkannt, Adressen vermutet";
            return found.Misses.Count == 0 ? text : $"{text} · nicht gefunden: {string.Join(", ", found.Misses.Select(m => m.Pattern.Name))}";
        }
    }

    public IReadOnlyList<EcuFindingItem> Findings =>
        [.. (Report?.Findings ?? []).OrderByDescending(f => f.Level).Select(f => new EcuFindingItem(f.Text, f.Level == BinFindingLevel.Error, f.Level == BinFindingLevel.Warning))];

    public IReadOnlyList<GuardItem> Guard => [.. (Report?.Guard ?? []).Select(g => new GuardItem(g))];

    public IReadOnlyList<ChangedArea> Areas => Report?.Areas ?? [];

    public bool HasAreas => Areas.Count > 0;

    public IReadOnlyList<ChecksumState> Checksums => Report?.Checksums ?? [];

    public bool HasChecksums => Checksums.Count > 0;

    public string AreaSummary => HasAreas
        ? string.Create(CultureInfo.GetCultureInfo("de-DE"), $"{Areas.Count} Bereiche, {Report!.ChangedBytes:N0} Byte geändert")
        : "Keine Unterschiede";

    public string ChecksumSummary => !HasChecksums
        ? "Am Original ließ sich kein Verfahren nachweisen. Hier muss das Flash-Werkzeug die Prüfsummen rechnen."
        : Report!.ChecksumsOk
            ? $"Alle {Checksums.Count} am Original nachgewiesenen Prüfsummen stimmen."
            : $"{Checksums.Count(c => !c.IsValid)} von {Checksums.Count} Prüfsummen stimmen nach den Änderungen nicht mehr.";

    /// <summary>Meldung des letzten Exports (null: noch keiner für diese Dateien).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExportText))]
    public partial string? ExportResult { get; private set; }

    /// <summary>Zuletzt gespeicherte Flash-Datei.</summary>
    public string? ExportPath { get; private set; }

    /// <summary>Motorschutz-Sperre: Diese Datei darf nicht ins Auto und lässt sich hier nicht freigeben.</summary>
    public bool IsLocked => IsComparable && _verdict.IsLocked;

    public IReadOnlyList<string> Locks => IsLocked ? _verdict.Locks : [];

    /// <summary>Punkte, die vor dem Export zu bestätigen sind.</summary>
    public IReadOnlyList<string> Cautions => NeedsConfirmation ? _verdict.Cautions : [];

    public bool NeedsConfirmation => IsComparable && _verdict.NeedsConfirmation;

    /// <summary>Der Benutzer hat die offenen Punkte gelesen. Gilt nur für diesen Vergleich.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCorrect), nameof(CanExport), nameof(CorrectNote))]
    public partial bool IsConfirmed { get; set; }

    public bool CanExport => IsComparable && !IsBusy && !IsLocked && (!NeedsConfirmation || IsConfirmed);

    public bool ShowChecklist => IsComparable && !IsLocked;

    public static IReadOnlyList<string> Checklist => FlashExport.Checklist;

    public static bool CanOpenFolders => SystemTools.IsAvailable;

    public string ExportText => ExportResult ?? (!IsComparable
        ? $"Original laden und {(CanUseStages ? "Stufe wählen" : "eigene Datei laden")}. Danach liegt die geprüfte Datei mit einem Klick bereit."
        : IsLocked
        ? "Diese Datei ist für den Export gesperrt."
        : HasChecksums
            ? $"Rechnet die Prüfsummen neu und legt Datei und Prüfbericht in „{AppFolders.ReadyToFlash}“ ab."
            : $"Legt Datei und Prüfbericht in „{AppFolders.ReadyToFlash}“ ab. Die Prüfsummen muss dein Flash-Programm rechnen, weil am Original kein Verfahren nachweisbar ist.");

    /// <summary>Auch die nur korrigierte Datei ist eine Flash-Datei: Es gelten dieselben Bedingungen wie beim Export.</summary>
    public bool CanCorrect => HasChecksums && !Report!.ChecksumsOk && CanExport;

    /// <summary>Warum sich die Prüfsummen gerade nicht korrigieren lassen (leer: kein Hindernis).</summary>
    public string CorrectNote => !HasChecksums || Report!.ChecksumsOk || IsBusy || CanExport
        ? string.Empty
        : IsLocked ? "Gesperrt, siehe Schritt 4." : "Zuerst die Punkte in Schritt 4 bestätigen.";

    /// <summary>Warum hier nichts ins Steuergerät geschrieben wird.</summary>
    public string TransferNote =>
        $"Diese Seite arbeitet nur mit Dateien. Auslesen und Schreiben über OBD ist nicht eingebaut: Für {_state.Vehicle.Engine.EcuName} fehlen ein bestätigtes Speicherlayout, der Zugang zum Programmiermodus und ein am echten Steuergerät erprobter Ablauf. " +
        "Ein falscher oder abgebrochener Schreibvorgang macht das Steuergerät unbrauchbar. Lies das Original mit deinem Flash-Kabel (MPPS, KESS …) aus, prüfe hier und schreibe die Datei aus Schritt 4 mit demselben Kabel.";

    public string SuggestedFileName => $"{Path.GetFileNameWithoutExtension(OwnName ?? "datenstand")}_geprueft.bin";

    public async Task LoadOriginalAsync(string name, byte[] data, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!Accept(name, data))
        {
            return;
        }

        if (Stage is not null)
        {
            // Die Stufe gehörte zum vorigen Original.
            (_own, OwnName, Stage) = (null, null, null);
        }

        (_original, OriginalName, OriginalPath) = (data, name, path);
        OnPropertyChanged(nameof(CanApplyStage));
        BackupText = Backup(name, data, path);
        SetMessage(null, false);
        await CompareAsync();
    }

    public async Task LoadOwnAsync(string name, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!Accept(name, data))
        {
            return;
        }

        (_own, OwnName, Stage) = (data, name, null);
        SetMessage(null, false);
        await CompareAsync();
    }

    /// <summary>
    /// Schritt 2: wendet eine Stufe auf das geladene Original an. Wird sie abgelehnt, bleibt keine Datei stehen, die
    /// man versehentlich exportieren könnte.
    /// </summary>
    [RelayCommand]
    private async Task ApplyStageAsync(StageProfile profile)
    {
        if (!CanUseStages || !CanApplyStage || _original is not { } original)
        {
            return;
        }

        if (_definitions is null)
        {
            (_definitions, _templateChoice) = (EcuTemplates.Edc16C1(), true);
            RaiseDefinition();
        }

        var run = ++_run;
        var (definitions, vehicle) = (_definitions, _state.Vehicle);
        SetMessage(null, false);
        IsBusy = true;
        try
        {
            var result = await Task.Run(() => StageBuilder.Build(original, definitions, vehicle, profile));
            if (run != _run)
            {
                return; // inzwischen wurde eine andere Datei geladen
            }

            (_own, OwnName, Stage) = (result.Data, result.Success ? $"{profile.Name}.bin" : null, result);
        }
        finally
        {
            if (run == _run)
            {
                IsBusy = false;
            }
        }

        await CompareAsync();
    }

    public async Task LoadDefinitionAsync(string name, string content)
    {
        try
        {
            // Eine gespeicherte Kopie der Vorlage ist eine eigene Liste, auch wenn sie gleich heißt.
            _definitions = MapDefinitionReader.Read(content, name);
        }
        catch (FormatException ex)
        {
            SetMessage(ex.Message, true);
            return;
        }

        SetMessage(null, false);
        RaiseDefinition();
        await CompareAsync();
    }

    /// <summary>Wählt die mitgelieferte EDC16C1-Vorlage.</summary>
    [RelayCommand]
    private async Task UseTemplateAsync()
    {
        _definitions = EcuTemplates.Edc16C1();
        _templateChoice = true;
        SetMessage(null, false);
        RaiseDefinition();
        await CompareAsync();
    }

    /// <summary>
    /// Speichert eine Adressliste als CSV zum Weiterbearbeiten: nach einem Vergleich mit den gefundenen Adressen,
    /// sonst liegt die mitgelieferte Liste bereit.
    /// </summary>
    [RelayCommand]
    private void SaveAddressList()
    {
        var found = Report?.Definitions;
        if (found is not { Maps.Count: > 0 })
        {
            var (place, problem) = PlaceTemplate();
            SetMessage(problem is null ? $"Adressliste liegt bereit: {place}" : $"Adressliste konnte nicht gespeichert werden: {problem}", problem is not null);
            return;
        }

        var software = Report?.Original.SoftwareNumbers is { Count: > 0 } numbers ? $"SW{numbers[0]}" : "SW-unbekannt";
        var text = EcuTemplates.ToCsv(found.Maps, $"Adressliste zu {OriginalName}, {Report!.Original.IdentText}\n" +
            "vermutet = nur am Aufbau erkannt. Nach eigener Prüfung in der Spalte stand auf bestaetigt ändern." +
            string.Concat(found.Misses.Select(m => $"\nNicht gefunden: {m.Pattern.Name}")));
        var path = Path.Combine(AppFolders.Get(AppFolders.Maps), $"Adressliste_{software}.csv");
        try
        {
            path = Unused(path);
            File.WriteAllText(path, text, Utf8WithMark);
            SetMessage($"Adressliste gespeichert: {path}", false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetMessage($"Adressliste konnte nicht gespeichert werden: {ex.Message}", true);
        }
    }

    [RelayCommand]
    private async Task RemoveDefinitionAsync()
    {
        _definitions = null;
        _templateChoice = false;
        RaiseDefinition();
        await CompareAsync();
    }

    /// <summary>
    /// Schritt 4: geprüfte Datei mit neu gerechneten Prüfsummen und Prüfbericht nach <c>ReadyToFlash</c>. Die Datei
    /// wird nach dem Schreiben zurückgelesen, denn ein Lesefehler fiele sonst erst im Steuergerät auf.
    /// </summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        if (!CanExport || Report is not { } report || _original is not { } original || _own is not { } own)
        {
            return;
        }

        try
        {
            var package = FlashExport.Create(report, original, own, _state.Vehicle, OriginalName!, OwnName!, DateTimeOffset.Now, TraceExport.AppVersion);
            var path = Unused(Path.Combine(AppFolders.Get(AppFolders.ReadyToFlash), package.BaseName + ".bin"));
            await File.WriteAllBytesAsync(path, package.Data);
            var written = await File.ReadAllBytesAsync(path);
            if (!package.Data.AsSpan().SequenceEqual(written))
            {
                SetMessage($"„{path}“ ließ sich nicht fehlerfrei zurücklesen. Diese Datei nicht verwenden; Datenträger prüfen.", true);
                return;
            }

            await File.WriteAllTextAsync(Path.ChangeExtension(path, null) + "_Pruefbericht.txt", package.Report, Utf8WithMark);
            ExportPath = path;
            ExportResult = $"Gespeichert: {path} (Prüfbericht liegt daneben). {package.ChecksumText}";
            SetMessage(null, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetMessage($"Export nicht möglich: {ex.Message}", true);
        }
    }

    [RelayCommand]
    private void OpenStageCheck() => _state.RequestNavigation<StageCheckViewModel>();

    [RelayCommand]
    private static void OpenExportFolder() => SystemTools.OpenFolder(AppFolders.Get(AppFolders.ReadyToFlash));

    /// <summary>Korrigierte Datei zum Speichern (null: nicht möglich, die Meldung erklärt warum).</summary>
    public byte[]? BuildCorrected()
    {
        if (!CanCorrect || _original is null || _own is null)
        {
            return null;
        }

        var result = ChecksumCorrector.Correct(_original, _own, [.. Checksums.Select(c => c.Block)]);
        if (!result.Success)
        {
            SetMessage(result.Message, true);
        }

        return result.Data;
    }

    /// <summary>Die korrigierte Datei ist gespeichert und wird ab jetzt verglichen.</summary>
    public async Task ReportSavedAsync(string name, byte[] data)
    {
        (_own, OwnName, Stage) = (data, name, null);
        await CompareAsync();
        SetMessage($"„{name}“ gespeichert: Prüfsummen neu berechnet und nachgerechnet. Das Original ist unverändert.", false);
    }

    /// <summary>Zeigt der Pfad auf das geladene Original oder in den Ordner der Sicherungskopien?</summary>
    public bool IsOriginal(string? path) =>
        path is not null &&
        (string.Equals(Path.GetFullPath(path), OriginalPath is null ? null : Path.GetFullPath(OriginalPath), StringComparison.OrdinalIgnoreCase) ||
         string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(AppFolders.Get(AppFolders.EcuBackups)), StringComparison.OrdinalIgnoreCase));

    public void ReportError(string text) => SetMessage(text, true);

    [RelayCommand]
    private void HexUp() => HexAddress = Clamp(HexAddress - Controls.HexDiffView.PageBytes);

    [RelayCommand]
    private void HexDown() => HexAddress = Clamp(HexAddress + Controls.HexDiffView.PageBytes);

    [RelayCommand]
    private void GoToAddress()
    {
        var text = AddressInput.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            text = text[2..];
        }

        if (int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var address) && _own is not null && address < _own.Length)
        {
            HexAddress = Clamp(address);
            SetMessage(null, false);
        }
        else
        {
            SetMessage($"„{AddressInput}“ ist keine Adresse in dieser Datei (hexadezimal, z. B. 1A2B4).", true);
        }
    }

    partial void OnSelectedAreaChanged(ChangedArea? value)
    {
        if (value is not null)
        {
            // Eine Zeile Vorlauf, damit der Anfang der Änderung nicht am Rand klebt.
            HexAddress = Clamp(value.Start - Controls.HexDiffView.BytesPerRow);
        }
    }

    /// <summary>Jeder neue Vergleich wird neu beurteilt und neu bestätigt.</summary>
    partial void OnReportChanging(EcuReport? value)
    {
        IsConfirmed = false;
        _verdict = value is null ? new FlashVerdict([], []) : FlashLock.Judge(value, _state.Vehicle);
        if (value is not null && _state.Approvals.Get(value.Own.Sha256) is { Status: BinApproval.Blocked } blocked)
        {
            _verdict = _verdict with { Locks = [$"Diese Datei hat auf dem virtuellen Prüfstand den Motor zerstört. {blocked.Reason}", .. _verdict.Locks] };
        }
    }

    private int Clamp(int address)
    {
        var last = Math.Max(0, (_own?.Length ?? 0) - Controls.HexDiffView.PageBytes);
        return Math.Clamp(address, 0, last) / Controls.HexDiffView.BytesPerRow * Controls.HexDiffView.BytesPerRow;
    }

    private async Task CompareAsync()
    {
        var run = ++_run;
        ExportResult = null;
        OnPropertyChanged(nameof(OriginalText));
        OnPropertyChanged(nameof(OwnText));
        if (_original is not { } original || _own is not { } own)
        {
            Report = null;
            return;
        }

        IsBusy = true;
        try
        {
            var idents = _state.Detection?.Ecus.Select(e => e.Ident).ToList();
            var (definitions, vehicle) = (_definitions, _state.Vehicle);
            var report = await Task.Run(() => EcuWorkshop.Compare(original, own, definitions, vehicle, idents));
            if (run != _run)
            {
                return; // inzwischen wurde eine andere Datei geladen
            }

            var address = SelectedArea?.Start;
            Report = report;
            OnPropertyChanged(nameof(OriginalBytes));
            OnPropertyChanged(nameof(OwnBytes));
            SelectedArea = report.Areas.FirstOrDefault(a => a.Start == address) ?? (report.Areas.Count > 0 ? report.Areas[0] : null);
        }
        finally
        {
            if (run == _run)
            {
                IsBusy = false;
            }
        }
    }

    private bool Accept(string name, byte[] data)
    {
        if (data.Length is >= 0x1000 and <= MaxFileBytes)
        {
            return true;
        }

        SetMessage(data.Length > MaxFileBytes ? $"„{name}“ ist größer als 16 MiB – das ist kein Abbild eines Motorsteuergeräts." : $"„{name}“ ist mit {data.Length} Byte zu klein für einen Datenstand.", true);
        return false;
    }

    /// <summary>
    /// Schreibgeschützte Sicherungskopie des Originals. Der Name trägt die Prüfsumme; eine vorhandene Datei wird nur
    /// weiterbenutzt, wenn ihr Inhalt stimmt, und nie überschrieben.
    /// </summary>
    private static string Backup(string name, byte[] data, string? source)
    {
        try
        {
            var folder = AppFolders.Get(AppFolders.EcuBackups);
            var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
            var path = source is not null && string.Equals(Path.GetDirectoryName(Path.GetFullPath(source)), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)
                ? Path.GetFullPath(source)
                : Path.Combine(folder, $"{sha[..12]}_{Path.GetFileName(name)}");
            if (!File.Exists(path) || !data.AsSpan().SequenceEqual(File.ReadAllBytes(path)))
            {
                path = Unused(path);
                File.WriteAllBytes(path, data);
            }

            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
            return $"Schreibgeschütztes Backup: {path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Sicherungskopie des Originals", ex);
            return $"Kein Backup möglich: {ex.Message}";
        }
    }

    /// <summary>Derselbe Pfad oder mit angehängter Nummer, wenn es die Datei schon gibt.</summary>
    private static string Unused(string path)
    {
        var (folder, name, extension) = (Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path), Path.GetExtension(path));
        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{name}_{i}{extension}");
        }

        return path;
    }

    private static string Describe(string? name, byte[]? data, string hint) =>
        name is null || data is null ? hint : $"{name} · {EcuFileInspector.Inspect(data) switch { var i => $"{i.SizeText} · {i.IdentText}" }}";

    /// <summary>
    /// Legt die mitgelieferte Adressliste für das EDC16C1 in den Maps-Ordner, damit sie sich ansehen und ergänzen lässt.
    /// Eine vorhandene Datei bleibt unangetastet: Sie kann schon bearbeitet sein.
    /// </summary>
    private static (string? Path, string? Problem) PlaceTemplate()
    {
        try
        {
            var path = Path.Combine(AppFolders.Get(AppFolders.Maps), EcuTemplates.Edc16C1FileName);
            if (!File.Exists(path))
            {
                File.WriteAllText(path, EcuTemplates.Edc16C1Text, Utf8WithMark);
            }

            return (path, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("EDC16C1-Adressliste ablegen", ex);
            return (null, ex.Message);
        }
    }

    private void RaiseDefinition()
    {
        OnPropertyChanged(nameof(DefinitionText));
        OnPropertyChanged(nameof(HasDefinitions));
        OnPropertyChanged(nameof(IsTemplate));
        OnPropertyChanged(nameof(CanUseTemplate));
    }

    private void SetMessage(string? text, bool error)
    {
        MessageIsError = error;
        Message = text;
    }
}
