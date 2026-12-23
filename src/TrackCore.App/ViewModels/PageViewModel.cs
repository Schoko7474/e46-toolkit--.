using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrackCore.Core.Vehicles;

namespace TrackCore.App.ViewModels;

public abstract class ViewModelBase : ObservableObject
{
}

/// <summary>Eine Seite in der linken Navigation.</summary>
public abstract class PageViewModel(string title, string iconKey, string? phaseTag = null, bool isAvailable = true) : ViewModelBase
{
    public string Title { get; } = title;

    /// <summary>Schlüssel der Icon-Geometrie in den App-Ressourcen.</summary>
    public string IconKey { get; } = iconKey;

    /// <summary>Kleine Marke neben dem Titel, z. B. „Gesperrt“.</summary>
    public string? PhaseTag { get; } = phaseTag;

    public bool HasPhaseTag => PhaseTag is not null;

    public bool IsAvailable { get; } = isAvailable;

    /// <summary>True, solange die Seite angezeigt wird.</summary>
    public bool IsActive { get; private set; }

    public void SetActive(bool active)
    {
        if (IsActive == active)
        {
            return;
        }

        // Der Zustand wird vorher gesetzt: Wirft das Aktivieren, räumt das spätere Verlassen trotzdem auf.
        IsActive = active;
        if (active)
        {
            OnActivated();
        }
        else
        {
            OnDeactivated();
        }
    }

    /// <summary>Seite wurde angezeigt (z. B. Live-Werte anfordern).</summary>
    protected virtual void OnActivated()
    {
    }

    /// <summary>Seite wurde verlassen (Anforderungen freigeben).</summary>
    protected virtual void OnDeactivated()
    {
    }

    /// <summary>Die Seite wird verworfen (z. B. beim Fahrzeugwechsel): Timer stoppen, Abos lösen.</summary>
    public virtual void Shutdown()
    {
    }
}

/// <summary>
/// Ersetzt Prüfstand, Performance-Timer und Kennfeld-Werkstatt bei Fahrzeugen ohne Tuning-Bereich.
/// </summary>
public sealed partial class TuningLockedViewModel(VehicleSpec vehicle, Action openPicker)
    : PageViewModel("Prüfstand", "Icon.Dyno", "Gesperrt", isAvailable: false)
{
    public string VehicleName { get; } = vehicle.Name;

    public string Note => VehicleSpec.TuningLockedNote;

    /// <summary>Freigeschaltete Fahrzeuge zum Nachlesen.</summary>
    public IReadOnlyList<string> Unlocked { get; } =
        ["BMW: alle E- und F-Baureihen (E36 bis F36, X3, X5)", .. VehicleCatalog.Reference.Where(v => !v.Generation.IsBmwEOrF).Select(v => $"{v.Generation.Brand} {v.Generation.ShortName} {v.ModelName}")];

    [RelayCommand]
    private void ChooseVehicle() => openPicker();
}
