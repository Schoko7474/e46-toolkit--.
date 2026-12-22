using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using E46.Core.Vehicles;

namespace E46.App.ViewModels;

public abstract class ViewModelBase : ObservableObject
{
}

/// <summary>Eine Seite in der linken Navigation.</summary>
public abstract class PageViewModel(string title, string iconKey, string? phaseTag = null, bool isAvailable = true) : ViewModelBase
{
    public string Title { get; } = title;

    /// <summary>Schlüssel der Icon-Geometrie in den App-Ressourcen.</summary>
    public string IconKey { get; } = iconKey;

    /// <summary>z. B. "Phase 2" für noch nicht gebaute Bereiche.</summary>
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

/// <summary>Platzhalter für die Phasen 2–4.</summary>
public sealed class PlaceholderViewModel(string title, string iconKey, string phase, string summary, IReadOnlyList<string> points)
    : PageViewModel(title, iconKey, phase, isAvailable: false)
{
    public string Phase { get; } = phase;

    public string Summary { get; } = summary;

    public IReadOnlyList<string> Points { get; } = points;
}

/// <summary>
/// Ersetzt Prüfstand und Performance-Timer bei Fahrzeugen, die nicht als Motorsport-/Testfahrzeug hinterlegt sind.
/// </summary>
public sealed partial class TuningLockedViewModel(VehicleSpec vehicle, Action openPicker)
    : PageViewModel("Prüfstand & Stage 1/2", "Icon.Dyno", "Gesperrt", isAvailable: false)
{
    public string VehicleName { get; } = vehicle.Name;

    public string Note => VehicleSpec.TuningLockedNote;

    /// <summary>Freigeschaltete Fahrzeuge zum Nachlesen.</summary>
    public IReadOnlyList<string> Unlocked { get; } =
        [.. VehicleCatalog.Unlocked.Select(v => v.TuningYear is null ? $"{v.Generation.Brand} {v.Generation.ShortName} {v.ModelName}" : $"{v.Generation.Brand} {v.Generation.ShortName} {v.ModelName}, Baujahr {v.TuningYear}")];

    [RelayCommand]
    private void ChooseVehicle() => openPicker();
}
