using System.Globalization;
using System.Text.RegularExpressions;
using TrackCore.Core.Vehicles;

namespace TrackCore.Diagnostics.Detection;

/// <summary>Wie sicher das Fahrzeug erkannt ist.</summary>
public enum DetectionConfidence
{
    /// <summary>Nur Marke oder Baureihengruppe klar: Der Benutzer muss das Modell wählen.</summary>
    Uncertain,

    /// <summary>Baureihe klar, Modell passt zu den Motordaten.</summary>
    Likely,

    /// <summary>Fahrgestellnummer wurde schon einmal bestätigt oder lässt nur ein Modell zu.</summary>
    Certain,
}

/// <summary>Was am Fahrzeug gelesen wurde.</summary>
public sealed record DetectionFacts(LiveLink Link, string? Vin, bool ModernBmw, bool EngineIsKwp, string EngineIdent);

/// <summary>Vorschlag für die Fahrzeugauswahl mit Begründung.</summary>
public sealed record VehicleMatch(
    VehicleSpec Vehicle,
    DetectionConfidence Confidence,
    IReadOnlyList<VehicleGeneration> Generations,
    IReadOnlyList<string> Evidence);

/// <summary>Ordnet gelesene Daten einem Fahrzeug aus dem Katalog zu.</summary>
public static partial class VehicleMatcher
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static VehicleMatch Match(DetectionFacts facts, KnownVehicles known, VehicleSpec current)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(current);
        var evidence = new List<string> { $"Protokoll: {VehicleGenerations.Describe(facts.Link)}" };
        if (known.Find(facts.Vin) is { } remembered)
        {
            evidence.Add("Fahrgestellnummer ist von einer früheren Verbindung bekannt.");
            return new VehicleMatch(remembered, DetectionConfidence.Certain, [remembered.Generation], evidence);
        }

        var vin = VinDecoder.Decode(facts.Vin);
        var generations = Generations(facts, vin);
        if (vin is { Brand: { } brand })
        {
            evidence.Add(vin.Generations.Count > 0
                ? $"Fahrgestellnummer: {brand} {string.Join(" oder ", vin.Generations.Select(g => g.Name))}{(vin.ModelYear is { } y ? $", Modelljahr {y}" : string.Empty)}"
                : $"Fahrgestellnummer: {brand}");
        }

        if (known.FindByTypeKey(vin?.TypeKey) is { } sameType && generations.Contains(sameType.Generation))
        {
            evidence.Add($"Gleicher Typschlüssel ({vin!.TypeKey}) wie ein bereits bestätigter {sameType.ShortName}.");
            return new VehicleMatch(sameType, DetectionConfidence.Likely, [sameType.Generation], evidence);
        }

        var ids = generations.Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        var models = VehicleCatalog.All.Where(v => ids.Contains(v.GenerationId)).ToList();
        if (vin?.ModelYear is { } year)
        {
            models = Narrow(models, v => year >= v.YearFrom && year <= v.YearTo + 1);
        }

        var engine = ReadEngine(facts.EngineIdent);
        var engineMatched = false;
        if (engine.Liters is { } liters)
        {
            var fitting = Narrow(models, v => Math.Abs(Math.Round(v.Engine.DisplacementCc / 1000, 1) - liters) < 0.05);
            engineMatched = fitting.Count < models.Count;
            models = fitting;
            evidence.Add(string.Create(German, $"Motorsteuergerät nennt {liters:0.0} l Hubraum{(engine.Fuel is { } f ? f == FuelKind.Diesel ? ", Diesel" : ", Benziner" : string.Empty)}."));
        }

        if (engine.Fuel is { } fuel)
        {
            models = Narrow(models, v => v.Engine.Fuel == fuel);
        }

        if (engine.UnitInjector)
        {
            models = Narrow(models, v => v.Engine.IsUnitInjector);
        }

        if (facts.Link == LiveLink.BmwKLine && facts.EngineIsKwp)
        {
            // DDE5 (M47TU, M57) spricht KWP2000; ältere Motorsteuergeräte an dieser Leitung sprechen DS2.
            models = Narrow(models, v => v.GenerationId == "e46" && !v.Engine.IsPetrol);
            evidence.Add("Motorsteuergerät spricht KWP2000: E46 Diesel mit DDE.");
        }

        // Das eingestellte Fahrzeug bleibt, wenn es zu allem Gelesenen passt.
        var stays = models.Any(v => v.Id == current.Id);
        var vehicle = stays ? current : models[0];
        if (vin?.ModelYear is { } modelYear)
        {
            vehicle = vehicle.WithYear(modelYear);
        }

        var clearGeneration = models.Select(v => v.GenerationId).Distinct(StringComparer.Ordinal).Count() == 1;
        var confidence = models.Count == 1 && vin is not null
            ? DetectionConfidence.Certain
            : clearGeneration && (engineMatched || engine.Fuel is not null)
                ? DetectionConfidence.Likely
                : DetectionConfidence.Uncertain;
        if (confidence != DetectionConfidence.Certain)
        {
            evidence.Add(clearGeneration
                ? "Mehrere Modelle passen. Bitte Modell und Baujahr prüfen."
                : "Die Baureihe steht nicht in der Fahrgestellnummer. Bitte Fahrzeug einmal auswählen, es wird für diese Fahrgestellnummer gemerkt.");
        }

        return new VehicleMatch(vehicle, confidence, [.. models.Select(v => v.Generation).Distinct()], evidence);
    }

    /// <summary>Hubraum und Bauart aus der Kennung, z. B. „1,9l R4 EDC“ oder „2.0l R4/4V TFSI“.</summary>
    public static (double? Liters, FuelKind? Fuel, bool UnitInjector) ReadEngine(string ident)
    {
        ArgumentNullException.ThrowIfNull(ident);
        var match = LitersPattern().Match(ident);
        double? liters = match.Success
            ? double.Parse($"{match.Groups[1].Value}.{match.Groups[2].Value}", CultureInfo.InvariantCulture)
            : null;
        FuelKind? fuel = DieselPattern().IsMatch(ident) ? FuelKind.Diesel
            : PetrolPattern().IsMatch(ident) ? FuelKind.Petrol
            : null;
        return (liters, fuel, ident.Contains("PDE", StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<VehicleGeneration> Generations(DetectionFacts facts, VinInfo? vin)
    {
        if (vin is { Generations.Count: > 0 })
        {
            return vin.Generations;
        }

        var byLink = VehicleGenerations.All
            .Where(g => g.Links.Contains(facts.Link))
            .Where(g => !g.IsBmw || facts.Link is not (LiveLink.BmwDcan or LiveLink.BmwEnet) || facts.ModernBmw == (g.Family == VehicleFamily.F0x))
            .ToList();
        if (vin?.Brand is { } brand && byLink.Any(g => g.Brand == brand))
        {
            byLink.RemoveAll(g => g.Brand != brand);
        }

        return byLink;
    }

    /// <summary>Filtert, aber nie auf eine leere Liste: Widersprüchliche Angaben dürfen die Auswahl nicht leeren.</summary>
    private static List<VehicleSpec> Narrow(List<VehicleSpec> models, Func<VehicleSpec, bool> condition)
    {
        var narrowed = models.Where(condition).ToList();
        return narrowed.Count > 0 ? narrowed : models;
    }

    [GeneratedRegex(@"(?<!\d)([1-4])[.,](\d)\s*[lL](?![a-z])")]
    private static partial Regex LitersPattern();

    [GeneratedRegex(@"EDC|TDI|\bCR\b|DDE|SIMOS PD|PDE", RegexOptions.IgnoreCase)]
    private static partial Regex DieselPattern();

    [GeneratedRegex(@"TFSI|TSI|FSI|MED\s?\d|MOTRONIC|\bME7|SIMOS|\bMSV|\bMSD|MEVD|/\d?V ?T|R4/5VT", RegexOptions.IgnoreCase)]
    private static partial Regex PetrolPattern();
}
