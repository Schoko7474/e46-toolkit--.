using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.Core.Vehicles;

namespace TrackCore.App.ViewModels;

/// <summary>
/// Stufenweise Fahrzeugauswahl in der Kopfzeile: Marke → Baujahr → Baureihe → Modell/Motor. Jede Stufe filtert
/// die nächste (<see cref="VehicleSelection"/>); gewechselt wird erst mit „Übernehmen“.
/// </summary>
public sealed partial class VehiclePickerViewModel : ViewModelBase
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly Func<VehicleSpec, Task> _apply;
    private VehicleSpec _current;

    // Zuletzt gewähltes Modell: Vorbild für die nächste Auswahl, wenn eine Stufe darüber wechselt.
    private VehicleSpec _lastModel;
    private bool _loading;

    public VehiclePickerViewModel(VehicleSpec current, Func<VehicleSpec, Task> apply)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(apply);
        _apply = apply;
        _current = _lastModel = current;
        Reset(current);
    }

    public IReadOnlyList<string> Brands { get; } = VehicleGenerations.Brands;

    [ObservableProperty]
    public partial IReadOnlyList<int> Years { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<VehicleSeries> Series { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<VehicleSpec> Models { get; private set; } = [];

    [ObservableProperty]
    public partial string? SelectedBrand { get; set; }

    [ObservableProperty]
    public partial int? SelectedYear { get; set; }

    [ObservableProperty]
    public partial VehicleSeries? SelectedSeries { get; set; }

    [ObservableProperty]
    public partial VehicleSpec? SelectedModel { get; set; }

    /// <summary>Auswahl mit Baujahr (null, solange eine Stufe fehlt).</summary>
    public VehicleSpec? Selection => SelectedModel is { } model && SelectedYear is { } year ? model.WithYear(year) : null;

    public string Summary => Selection is { } v
        ? string.Create(German, $"{v.Name}: {v.Engine.Code} · {v.Engine.DisplacementCc / 1000:0.0} l {v.Engine.Cylinders}-Zyl. · {v.Engine.PowerPs} PS / {v.Engine.TorqueNm} Nm · gebaut {v.YearFrom}–{v.YearTo}")
        : "Bitte alle vier Felder wählen.";

    public bool TuningUnlocked => Selection?.TuningUnlocked == true;

    public string AccessText => Selection is null
        ? string.Empty
        : TuningUnlocked
            ? "Alle Bereiche: Diagnose, Codierung, Service, Prüfstand, Test-Maps und Kennfeld-Werkstatt"
            : VehicleSpec.TuningLockedNote;

    /// <summary>Stellt die Felder auf ein Fahrzeug (nach Wechsel, Erkennung oder Abbrechen).</summary>
    public void Reset(VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        _current = _lastModel = vehicle;
        _loading = true;
        try
        {
            var generation = vehicle.Generation;
            SelectedBrand = generation.Brand;
            Years = VehicleSelection.YearsOf(generation.Brand);
            SelectedYear = vehicle.Year;
            Series = VehicleSelection.SeriesOf(generation.Brand, vehicle.Year);
            SelectedSeries = Series.First(s => s.Name == generation.Series);
            Models = VehicleSelection.ModelsOf(generation.Brand, vehicle.Year, generation.Series);
            SelectedModel = Models.First(m => m.Id == vehicle.Id);
        }
        finally
        {
            _loading = false;
        }

        RaiseSelection();
    }

    // Beim Tausch der Liste schreibt die ComboBox kurz null zurück; das darf keine Stufe leeren, die gerade gefüllt wird.
    partial void OnSelectedBrandChanged(string? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        // Das Baujahr bleibt, wenn es die Marke damals schon oder noch im Katalog gab.
        var year = SelectedYear ?? _lastModel.Year;
        var years = VehicleSelection.YearsOf(value);
        Fill(() =>
        {
            Years = years;
            SelectedYear = years.MinBy(y => Math.Abs(y - year));
        });
        FillSeries();
    }

    partial void OnSelectedYearChanged(int? value)
    {
        if (!_loading && value is not null)
        {
            FillSeries();
        }
    }

    partial void OnSelectedSeriesChanged(VehicleSeries? value)
    {
        if (!_loading && value is not null)
        {
            FillModels();
        }
    }

    partial void OnSelectedModelChanged(VehicleSpec? value)
    {
        if (!_loading && value is not null)
        {
            _lastModel = value;
            RaiseSelection();
        }
    }

    private void FillSeries()
    {
        if (SelectedBrand is not { } brand || SelectedYear is not { } year)
        {
            return;
        }

        var name = SelectedSeries?.Name ?? _lastModel.Generation.Series;
        var series = VehicleSelection.SeriesOf(brand, year);
        Fill(() =>
        {
            Series = series;
            SelectedSeries = series.FirstOrDefault(s => s.Name == name) ?? series[0];
        });
        FillModels();
    }

    private void FillModels()
    {
        if (SelectedBrand is not { } brand || SelectedYear is not { } year || SelectedSeries is not { } series)
        {
            return;
        }

        var models = VehicleSelection.ModelsOf(brand, year, series.Name);
        Fill(() =>
        {
            Models = models;
            SelectedModel = VehicleSelection.Closest(models, _lastModel);
        });
        RaiseSelection();
    }

    private void Fill(Action change)
    {
        _loading = true;
        try
        {
            change();
        }
        finally
        {
            _loading = false;
        }
    }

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
