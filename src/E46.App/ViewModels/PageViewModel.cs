using CommunityToolkit.Mvvm.ComponentModel;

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
}

/// <summary>Platzhalter für die Phasen 2–4.</summary>
public sealed class PlaceholderViewModel(string title, string iconKey, string phase, string summary, IReadOnlyList<string> points)
    : PageViewModel(title, iconKey, phase, isAvailable: false)
{
    public string Phase { get; } = phase;

    public string Summary { get; } = summary;

    public IReadOnlyList<string> Points { get; } = points;
}
