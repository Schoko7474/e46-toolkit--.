using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using E46.App.Services;
using E46.Tuning;
using E46.Tuning.EcuFiles;

namespace E46.App.ViewModels;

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

    public bool IsOk => Row.Status == GuardStatus.Ok;

    public bool IsExceeded => Row.Status == GuardStatus.Exceeded;

    public bool IsOpen => Row.Status == GuardStatus.NotCheckable;

    public string StatusText => Row.Status switch
    {
        GuardStatus.Ok => "in Ordnung",
        GuardStatus.Exceeded => "Grenze überschritten",
        _ => "nicht prüfbar",
    };
}

/// <summary>
/// Kennfeld-Werkstatt für echte .bin-Dateien: Original und eigene Datei vergleichen, Motorschutz und Prüfsummen
/// prüfen, korrigierte Datei speichern. Mit dem Fahrzeug spricht diese Seite nicht.
/// </summary>
public sealed partial class EcuFileViewModel : PageViewModel
{
    /// <summary>Größte Datei, die geladen wird (die Abbilder dieser Steuergeräte haben höchstens 4–8 MiB).</summary>
    public const int MaxFileBytes = 16 * 1024 * 1024;

    private readonly AppState _state;
    private byte[]? _original;
    private byte[]? _own;
    private MapDefinitionSet? _definitions;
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
            (OriginalName, OwnName, OriginalPath, BackupText) = (previous.OriginalName, previous.OwnName, previous.OriginalPath, previous.BackupText);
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
    [NotifyPropertyChangedFor(nameof(CanCorrect))]
    public partial EcuReport? Report { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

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

    public string OwnText => Describe(OwnName, _own, "Dein abgestimmter Datenstand");

    public string DefinitionText => _definitions is { } d
        ? $"{d.Source} · {d.Maps.Count} Kennfelder"
        : "Optional: TunerPro-Definition (.xdf) oder Adressliste (.csv). Ohne sie ist der Motorschutz-Check nicht möglich.";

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

    public bool CanCorrect => HasChecksums && !Report!.ChecksumsOk && !IsBusy;

    /// <summary>Warum hier nichts ins Steuergerät geschrieben wird.</summary>
    public string TransferNote =>
        $"Diese Seite arbeitet nur mit Dateien. Auslesen und Schreiben über OBD ist nicht eingebaut: Für {_state.Vehicle.Engine.EcuName} fehlen ein bestätigtes Speicherlayout, der Zugang zum Programmiermodus und ein am echten Steuergerät erprobter Ablauf. " +
        "Ein falscher oder abgebrochener Schreibvorgang macht das Steuergerät unbrauchbar. Lies das Original mit einem dafür gebauten Werkzeug aus, prüfe hier und schreibe die gespeicherte Datei mit demselben Werkzeug.";

    public string SuggestedFileName => $"{Path.GetFileNameWithoutExtension(OwnName ?? "datenstand")}_geprueft.bin";

    public async Task LoadOriginalAsync(string name, byte[] data, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!Accept(name, data))
        {
            return;
        }

        (_original, OriginalName, OriginalPath) = (data, name, path);
        BackupText = Backup(name, data);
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

        (_own, OwnName) = (data, name);
        SetMessage(null, false);
        await CompareAsync();
    }

    public async Task LoadDefinitionAsync(string name, string content)
    {
        try
        {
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

    [RelayCommand]
    private async Task RemoveDefinitionAsync()
    {
        _definitions = null;
        RaiseDefinition();
        await CompareAsync();
    }

    /// <summary>Korrigierte Datei zum Speichern (null: nicht möglich, die Meldung erklärt warum).</summary>
    public byte[]? BuildCorrected()
    {
        if (_original is null || _own is null)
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
        (_own, OwnName) = (data, name);
        await CompareAsync();
        SetMessage($"„{name}“ gespeichert: Prüfsummen neu berechnet und nachgerechnet. Das Original ist unverändert.", false);
    }

    /// <summary>Zeigt der Pfad auf das geladene Original oder in den Ordner der Sicherungskopien?</summary>
    public bool IsOriginal(string? path) =>
        path is not null &&
        (string.Equals(Path.GetFullPath(path), OriginalPath is null ? null : Path.GetFullPath(OriginalPath), StringComparison.OrdinalIgnoreCase) ||
         string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(AppFolders.Get(AppFolders.EcuOriginals)), StringComparison.OrdinalIgnoreCase));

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

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanCorrect));

    private int Clamp(int address)
    {
        var last = Math.Max(0, (_own?.Length ?? 0) - Controls.HexDiffView.PageBytes);
        return Math.Clamp(address, 0, last) / Controls.HexDiffView.BytesPerRow * Controls.HexDiffView.BytesPerRow;
    }

    private async Task CompareAsync()
    {
        var run = ++_run;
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

    /// <summary>Sicherungskopie des Originals; der Name trägt die Prüfsumme, damit nie eine andere Datei überschrieben wird.</summary>
    private static string Backup(string name, byte[] data)
    {
        try
        {
            var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
            var path = Path.Combine(AppFolders.Get(AppFolders.EcuOriginals), $"{sha[..12]}_{Path.GetFileName(name)}");
            if (!File.Exists(path))
            {
                File.WriteAllBytes(path, data);
            }

            return $"Sicherungskopie: {path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Sicherungskopie des Originals", ex);
            return $"Keine Sicherungskopie möglich: {ex.Message}";
        }
    }

    private static string Describe(string? name, byte[]? data, string hint) =>
        name is null || data is null ? hint : $"{name} · {EcuFileInspector.Inspect(data) switch { var i => $"{i.SizeText} · {i.IdentText}" }}";

    private void RaiseDefinition()
    {
        OnPropertyChanged(nameof(DefinitionText));
        OnPropertyChanged(nameof(HasDefinitions));
    }

    private void SetMessage(string? text, bool error)
    {
        MessageIsError = error;
        Message = text;
    }
}
