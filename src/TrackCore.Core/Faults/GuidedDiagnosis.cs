using TrackCore.Core.Service;
using TrackCore.Core.Vehicles;

namespace TrackCore.Core.Faults;

public enum GuideStepKind
{
    /// <summary>Sicht- oder Messprüfung am Fahrzeug, gegebenenfalls mit Live-Werten.</summary>
    Check,

    /// <summary>Bauteil per Stellgliedprüfung ansteuern.</summary>
    Actuator,

    /// <summary>Messfahrt aufzeichnen und im Log-Viewer ansehen.</summary>
    Log,

    /// <summary>Lernwerte zurücksetzen.</summary>
    Adaptation,

    /// <summary>Fehlerspeicher löschen und erneut lesen.</summary>
    Clear,
}

/// <summary>Ein Schritt im Prüfplan.</summary>
/// <param name="TargetId">Stellgliedprüfung oder Lernwert aus <see cref="WorkshopCatalog"/> (sonst null).</param>
public sealed record GuideStep(GuideStepKind Kind, string Title, string How, string Expected, IReadOnlyList<string> Signals, string? TargetId = null);

/// <summary>
/// Macht aus der Reparaturhilfe einen Prüfplan in Werkstatt-Reihenfolge: erst ansehen und von Hand prüfen, dann das
/// Bauteil ansteuern, dann unter Last messen, zuletzt Lernwerte zurücksetzen und den Fehler löschen.
/// </summary>
public static class GuidedDiagnosis
{
    public static IReadOnlyList<GuideStep> Build(DtcKnowledge knowledge, VehicleSpec vehicle)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        ArgumentNullException.ThrowIfNull(vehicle);
        var steps = new List<GuideStep>();
        steps.AddRange(knowledge.Steps.Where(s => s.LiveData.Count == 0).Select(ToStep));
        if (WorkshopCatalog.FindTest(vehicle, knowledge.ActuatorId) is { } test)
        {
            steps.Add(new GuideStep(GuideStepKind.Actuator, $"{test.Name} per Stellglied-Test ansteuern", test.Description, test.Expected, [], test.Id));
        }

        steps.AddRange(knowledge.Steps.Where(s => s.LiveData.Count > 0).Select(ToStep));
        if (knowledge.AllLiveData is { Count: > 0 } signals)
        {
            steps.Add(new GuideStep(
                GuideStepKind.Log,
                "Messfahrt im Log prüfen",
                "Unter „Live Stage-Check“ oder „Live-Daten“ eine Fahrt aufzeichnen (Fehlerbedingung nachfahren), dann die Kurven im Log-Viewer übereinanderlegen.",
                "Soll und Ist laufen ohne bleibende Abweichung zusammen, keine Einbrüche unter Last.",
                signals));
        }

        if (WorkshopCatalog.FindAdaptation(vehicle, knowledge.AdaptationId) is { } adaptation)
        {
            steps.Add(new GuideStep(
                GuideStepKind.Adaptation,
                $"{adaptation.Name} zurücksetzen",
                $"Erst nach der Reparatur: {adaptation.When} {adaptation.Afterwards}",
                "Lernwert steht wieder nahe null und bleibt dort.",
                [],
                adaptation.Id));
        }

        steps.Add(new GuideStep(
            GuideStepKind.Clear,
            "Fehlerspeicher löschen und erneut lesen",
            string.Join(" ", knowledge.BeforeClear),
            "Der Fehler ist nach dem Löschen und einer Probefahrt nicht wieder da.",
            []));
        return steps;
    }

    private static GuideStep ToStep(DtcCheckStep step) => new(GuideStepKind.Check, step.Title, step.How, step.Expected, step.LiveData);
}
