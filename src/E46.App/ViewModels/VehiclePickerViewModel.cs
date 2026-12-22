using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using E46.Core.Vehicles;

namespace E46.App.ViewModels;

/// <summary>
/// Stufenweise Fahrzeugauswahl in der Kopfzeile: Marke → Baureihe → Modell → Baujahr. Jede Stufe füllt die
/// nächste; gewechselt wird erst mit „Übernehmen“.
/// </summary>
public sealed partial class VehiclePickerViewModel : ViewModelBase
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly Func<VehicleSpec, Task> _apply;
    private VehicleSpec _current;
    private bool _loading;

    public VehiclePickerViewModel(VehicleSpec current, Func<VehicleSpec, Task> apply)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(apply);
        _apply = apply;
        _current = current;
        Reset(current);
    }

    public IReadOnlyList<string> Brands { get; } = VehicleGenerations.Brands;

    [ObservableProperty]
    public partial IReadOnlyList<VehicleGeneration> Generations { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<VehicleSpec> Models { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<int> Years { get; private set; } = [];

    [ObservableProperty]
    public partial string? SelectedBrand { get; set; }

    [ObservableProperty]
    public partial VehicleGeneration? SelectedGeneration { get; set; }

    [ObservableProperty]
    public partial VehicleSpec? SelectedModel { get; set; }

    [ObservableProperty]
    public partial int? SelectedYear { get; set; }

    /// <summary>Auswahl mit Baujahr (null, solange eine Stufe fehlt).</summary>
    public VehicleSpec? Selection => SelectedModel is { } model && SelectedYear is { } year ? model.WithYear(year) : null;

    public string Summary => Selection is { } v
        ? string.Create(German, $"{v.Engine.Code} · {v.Engine.DisplacementCc / 1000:0.0} l {v.Engine.Cylinders}-Zyl. · {v.Engine.PowerPs} PS / {v.Engine.TorqueNm} Nm")
        : "Bitte alle vier Felder wählen.";

    public bool TuningUnlocked => Selection?.TuningUnlocked == true;

    public string AccessText => Selection is null
        ? string.Empty
        : TuningUnlocked
            ? "Alle Bereiche: Diagnose, Codierung, Service, Prüfstand und Stage 1/2 im Simulator"
            : VehicleSpec.TuningLockedNote;

    /// <summary>Stellt die Felder auf ein Fahrzeug (nach Wechsel, Erkennung oder Abbrechen).</summary>
    public void Reset(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        _current = vehicle;
        _loading = true;
        try
        {
            var generation = vehicle.Generation;
            SelectedBrand = generation.Brand;
            Generations = VehicleGenerations.OfBrand(generation.Brand);
            SelectedGeneration = generation;
            Models = ModelsOf(generation);
            SelectedModel = Models.First(m => m.Id == vehicle.Id);
            Years = SelectedModel.Years;
            SelectedYear = vehicle.Year;
        }
        finally
        {
            _loading = false;
        }

        RaiseSelection();
    }

    private static List<VehicleSpec> ModelsOf(VehicleGeneration generation) =>
        [.. VehicleCatalog.All.Where(v => v.GenerationId == generation.Id).OrderBy(v => v.Engine.IsPetrol ? 1 : 0).ThenBy(v => v.Engine.PowerPs).ThenBy(v => v.YearFrom)];

    // Beim Tausch der Liste schreibt die ComboBox kurz null zurück; das darf keine Stufe leeren, die gerade gefüllt wird.
    partial void OnSelectedBrandChanged(string? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        Generations = VehicleGenerations.OfBrand(value);
        SelectedGeneration = Generations[0];
    }

    partial void OnSelectedGenerationChanged(VehicleGeneration? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        Models = ModelsOf(value);
        SelectedModel = Models[0];
    }

    partial void OnSelectedModelChanged(VehicleSpec? value)
    {
        if (!_loading && value is not null)
        {
            // Ein schon gewähltes Baujahr bleibt, wenn es das Modell damals gab.
            var year = SelectedYear ?? value.Year;
            Years = value.Years;
            SelectedYear = Math.Clamp(year, value.YearFrom, value.YearTo);
        }

        RaiseSelection();
    }

    partial void OnSelectedYearChanged(int? value) => RaiseSelection();

    private void RaiseSelection()
    {
        OnPropertyChanged(nameof(Selection));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(TuningUnlocked));
        OnPropertyChanged(nameof(AccessText));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private bool CanApply() => Selection is { } v && (v.Id != _current.Id || v.Year != _current.Year);

    [RelayCommand(CanExecute = nameof(CanApply))]
    private Task ApplyAsync() => Selection is { } vehicle ? _apply(vehicle) : Task.CompletedTask;

    [RelayCommand]
    private void Cancel() => Reset(_current);
}
