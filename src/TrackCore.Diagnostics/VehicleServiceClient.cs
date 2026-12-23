using System.Globalization;
using System.Text;
using TrackCore.Core.Profiles;
using TrackCore.Core.Service;
using TrackCore.Core.Vehicles;
using TrackCore.Protocols;
using TrackCore.Protocols.Bus;

namespace TrackCore.Diagnostics;

/// <summary>Ergebnis einer Prüfung.</summary>
public enum CheckVerdict
{
    /// <summary>Alles stimmig.</summary>
    Ok,

    /// <summary>Kleine Abweichung oder unvollständig – genauer hinsehen.</summary>
    Hint,

    /// <summary>Widerspruch zwischen Steuergeräten – Hinweis auf Manipulation oder Tausch.</summary>
    Alarm,
}

/// <summary>Gespeicherter Wert eines Steuergeräts (Kilometerstand oder FIN).</summary>
/// <param name="EcuLabel">Kurzbezeichnung des Steuergeräts.</param>
/// <param name="EcuName">Name des Steuergeräts.</param>
/// <param name="Km">Kilometerstand (null = keiner).</param>
/// <param name="Vin">Fahrgestellnummer (null = keine).</param>
/// <param name="Note">Warum kein Wert vorliegt (nicht gespeichert, nicht lesbar …).</param>
public sealed record StoredValue(string EcuLabel, string EcuName, double? Km, string? Vin, string? Note)
{
    public bool HasValue => Km is not null || Vin is not null;
}

/// <summary>Bewertung des Abgleichs.</summary>
public sealed record CrossCheck(CheckVerdict Verdict, IReadOnlyList<StoredValue> Values, IReadOnlyList<string> Findings, string Headline);

/// <summary>
/// Werkstatt- und Servicefunktionen: Kilometerstand und Fahrgestellnummer aller Steuergeräte abgleichen
/// (Gebrauchtwagen-Check), Wartungsanzeige lesen/zurücksetzen, Batteriewechsel registrieren,
/// Partikelfilter-Regeneration anfordern.
/// <para>
/// Lesen läuft mit der Grundeinstellung (nur lesende Dienste). Alles Schreibende läuft mit der Freigabe
/// <see cref="RequestPolicy.SimulatedService"/> und damit nur gegen den Simulator.
/// </para>
/// </summary>
public sealed class VehicleServiceClient(DiagnosticBus bus, VehicleSpec vehicle)
{
    /// <summary>Bis hierhin gelten Abweichungen als Speicherraster (Steuergeräte speichern nicht jeden Kilometer).</summary>
    public const double OdometerToleranceKm = 100;

    /// <summary>Ab hier ist eine Abweichung ein Alarm.</summary>
    public const double OdometerAlarmKm = 1000;

    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public VehicleSpec Vehicle { get; } = vehicle ?? throw new ArgumentNullException(nameof(vehicle));

    /// <summary>Steuergeräte, die am Kilometer-Abgleich teilnehmen (in dieser Reihenfolge).</summary>
    public static IReadOnlyList<string> OdometerRoles { get; } = ["KOMBI", "LSZ", "EWS", "DDE", "EGS"];

    // ---------------- Gebrauchtwagen-Check ----------------

    public async Task<IReadOnlyList<StoredValue>> ReadOdometersAsync(CancellationToken cancellationToken)
    {
        var values = new List<StoredValue>();
        foreach (var role in OdometerRoles)
        {
            var ecu = bus.Profile.Ecus.FirstOrDefault(e => e.Id == role);
            if (ecu is null)
            {
                values.Add(new StoredValue(RoleLabel(role), RoleLabel(role), null, null, NotInstalledNote(role)));
                continue;
            }

            if (ecu.Odometer is not { } record)
            {
                values.Add(new StoredValue(ecu.Label, ecu.Name, null, null, bus.Profile.Link is null ? "speichert keinen Kilometerstand" : "Abfrage für dieses Fahrzeug nicht hinterlegt"));
                continue;
            }

            try
            {
                var reply = await bus.RequestAsync(ecu, record.Request, cancellationToken).ConfigureAwait(false);
                var payload = reply.PayloadAfterEcho(record.EchoLength);
                if (payload.Length < record.Offset + record.Length)
                {
                    throw new UnexpectedResponseException($"Kilometerstand von {ecu.Id}: {payload.Length} Byte statt {record.ResponseLength}.");
                }

                var km = ValueCodec.ReadRaw(payload, record.Offset, record.Type) * record.Factor;
                values.Add(new StoredValue(ecu.Label, ecu.Name, km, null, record.Verified ? null : "Telegramm am Fahrzeug unbestätigt"));
            }
            catch (DiagnosticException ex) when (ex is not RequestBlockedException)
            {
                values.Add(new StoredValue(ecu.Label, ecu.Name, null, null, $"nicht lesbar: {ex.Message}"));
            }
        }

        return values;
    }

    public async Task<IReadOnlyList<StoredValue>> ReadVinsAsync(CancellationToken cancellationToken)
    {
        var values = new List<StoredValue>();
        foreach (var ecu in bus.Profile.Ecus)
        {
            if (ecu.Vin is not { } record)
            {
                continue;
            }

            try
            {
                var reply = await bus.RequestAsync(ecu, record.Request, cancellationToken).ConfigureAwait(false);
                var payload = reply.PayloadAfterEcho(record.EchoLength);
                if (payload.Length < record.Offset + record.Length)
                {
                    throw new UnexpectedResponseException($"FIN von {ecu.Id}: {payload.Length} Byte statt {record.ResponseLength}.");
                }

                var vin = Encoding.ASCII.GetString(payload, record.Offset, record.Length).Trim('\0', ' ');
                if (vin.Length < 7)
                {
                    values.Add(new StoredValue(ecu.Label, ecu.Name, null, null, "speichert keine Fahrgestellnummer"));
                    continue;
                }

                values.Add(new StoredValue(ecu.Label, ecu.Name, null, vin, record.Verified ? null : "Telegramm am Fahrzeug unbestätigt"));
            }
            catch (DiagnosticException ex) when (ex is not RequestBlockedException)
            {
                values.Add(new StoredValue(ecu.Label, ecu.Name, null, null, $"nicht lesbar: {ex.Message}"));
            }
        }

        return values;
    }

    /// <summary>
    /// Vergleicht die Kilometerstände. Manipulationen senken den Stand; deshalb ist der höchste gespeicherte
    /// Stand die Referenz. Steuergeräte innerhalb von <see cref="OdometerToleranceKm"/> gelten als gleich.
    /// </summary>
    public static CrossCheck EvaluateOdometers(IReadOnlyList<StoredValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var read = values.Where(v => v.Km is not null).ToList();
        if (read.Count < 2)
        {
            return new CrossCheck(CheckVerdict.Hint, values, ["Weniger als zwei Kilometerstände lesbar – kein Abgleich möglich."], "Abgleich unvollständig");
        }

        var max = read.Max(v => v.Km!.Value);
        var top = read.Where(v => max - v.Km!.Value <= OdometerToleranceKm).ToList();
        var findings = new List<string>();
        var verdict = CheckVerdict.Ok;
        foreach (var v in read.Except(top).OrderBy(v => v.Km))
        {
            var diff = max - v.Km!.Value;
            verdict = diff > OdometerAlarmKm ? CheckVerdict.Alarm : (CheckVerdict)Math.Max((int)verdict, (int)CheckVerdict.Hint);
            findings.Add(string.Create(De, $"{v.EcuLabel}: {v.Km:N0} km – {diff:N0} km weniger als {string.Join(", ", top.Select(t => t.EcuLabel))} ({max:N0} km)."));
        }

        if (verdict == CheckVerdict.Ok)
        {
            return new CrossCheck(
                CheckVerdict.Ok,
                values,
                [string.Create(De, $"Alle {read.Count} gespeicherten Kilometerstände passen zusammen (Abweichung ≤ {OdometerToleranceKm:0} km, Speicherraster).")],
                string.Create(De, $"Kilometerstand stimmig: {max:N0} km"));
        }

        var lower = read.Except(top).ToList();
        if (top.Count == 1 && lower.Count >= 2 && lower.Max(v => v.Km!.Value) - lower.Min(v => v.Km!.Value) <= OdometerToleranceKm)
        {
            findings.Add($"Nur {top[0].EcuLabel} liegt höher, alle anderen stimmen überein: vermutlich ein gebrauchtes Steuergerät aus einem anderen Fahrzeug – FIN-Abgleich prüfen.");
        }
        else if (lower.Any(v => v.EcuLabel == "KOMBI" || v.EcuName.StartsWith("Kombi", StringComparison.OrdinalIgnoreCase) || v.EcuName.StartsWith("KOMBI", StringComparison.Ordinal)))
        {
            findings.Add("Das Kombiinstrument zeigt weniger als andere Steuergeräte: typisches Bild eines zurückgedrehten Tachos. Wahrscheinliche echte Laufleistung: mindestens " +
                         string.Create(De, $"{max:N0} km."));
        }

        return new CrossCheck(
            verdict,
            values,
            findings,
            verdict == CheckVerdict.Alarm ? "Alarm: Kilometerstände widersprechen sich" : "Hinweis: kleine Abweichung");
    }

    /// <summary>
    /// Vergleicht die Fahrgestellnummern (Kurz-FIN = letzte 7 Zeichen, so speichern sie die meisten
    /// Steuergeräte). Referenz ist <paramref name="referenceVin"/> (z. B. vom Typenschild) oder die häufigste FIN.
    /// </summary>
    public static CrossCheck EvaluateVins(IReadOnlyList<StoredValue> values, string? referenceVin = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        var read = values.Where(v => !string.IsNullOrEmpty(v.Vin)).ToList();
        if (read.Count == 0)
        {
            return new CrossCheck(CheckVerdict.Hint, values, ["Keine Fahrgestellnummer lesbar."], "Abgleich unvollständig");
        }

        var reference = NormalizeShort(referenceVin);
        var source = "Vorgabe";
        if (reference is null)
        {
            var majority = read.GroupBy(v => NormalizeShort(v.Vin)!).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First();
            reference = majority.Key;
            source = majority.Count() > 1 ? "Mehrheit der Steuergeräte" : read[0].EcuLabel;
        }

        var findings = new List<string>();
        foreach (var v in read)
        {
            if (NormalizeShort(v.Vin) != reference)
            {
                findings.Add($"{v.EcuLabel}: FIN …{NormalizeShort(v.Vin)} passt nicht zu …{reference} ({source}) – Steuergerät stammt aus einem anderen Fahrzeug oder wurde umprogrammiert.");
            }
        }

        var longVins = read.Where(v => v.Vin!.Length == 17).Select(v => v.Vin!).Distinct(StringComparer.Ordinal).ToList();
        if (findings.Count == 0)
        {
            var full = longVins.Count == 1 ? $" ({longVins[0]})" : string.Empty;
            return new CrossCheck(CheckVerdict.Ok, values, [$"Alle {read.Count} Steuergeräte tragen dieselbe Fahrgestellnummer …{reference}{full}."], $"FIN stimmig: …{reference}");
        }

        if (referenceVin is not null && read.All(v => NormalizeShort(v.Vin) != reference))
        {
            findings.Add("Keines der Steuergeräte trägt die vorgegebene FIN – Eingabe prüfen.");
        }

        return new CrossCheck(CheckVerdict.Alarm, values, findings, "Alarm: Fahrgestellnummern unterschiedlich");
    }

    /// <summary>
    /// Wartung und Batterie liest der Simulator mit eigenen Telegrammen. An einem echten Fahrzeug mit Live-Profil
    /// gibt es dafür keine bestätigten Abfragen: nichts senden, statt zu raten.
    /// </summary>
    private void RequireKnownTelegram(string what)
    {
        if (bus.Profile.Link is not null)
        {
            throw new RequestBlockedException($"{what}: Für dieses Fahrzeug ist keine bestätigte Abfrage hinterlegt. Es wurde nichts gesendet. Im Simulator funktioniert der Bereich vollständig.");
        }
    }

    // ---------------- Wartungsanzeige (CBS / SIA) ----------------

    public async Task<IReadOnlyList<ServiceItemStatus>> ReadServiceAsync(CancellationToken cancellationToken)
    {
        RequireKnownTelegram("Wartungsanzeige");
        var kombi = bus.Profile.GetEcu("KOMBI");
        var reply = await bus.RequestAsync(kombi, ServiceTelegrams.ReadServiceRequest(), cancellationToken).ConfigureAwait(false);
        try
        {
            return ServiceTelegrams.DecodeServiceStatus(reply.Data);
        }
        catch (FormatException ex)
        {
            throw new UnexpectedResponseException($"Servicestatus vom Kombi: {ex.Message}");
        }
    }

    /// <summary>Serviceumfang zurücksetzen (nur Simulator) und neuen Stand zurücklesen.</summary>
    public async Task<ServiceItemStatus> ResetServiceAsync(ServiceItem item, CancellationToken cancellationToken)
    {
        var kombi = bus.Profile.GetEcu("KOMBI");
        await bus.RequestAsync(kombi, ServiceTelegrams.ResetServiceRequest(item), cancellationToken, retries: 0, elevation: RequestPolicy.SimulatedService)
            .ConfigureAwait(false);
        var after = await ReadServiceAsync(cancellationToken).ConfigureAwait(false);
        return after.FirstOrDefault(s => s.Item == item)
               ?? throw new UnexpectedResponseException($"{ServiceTelegrams.NameOf(item)} fehlt nach dem Zurücksetzen.");
    }

    // ---------------- Batterie ----------------

    public async Task<BatteryRegistration> ReadBatteryAsync(CancellationToken cancellationToken)
    {
        RequireKnownTelegram("Batteriedaten");
        var dde = bus.Profile.GetEcu("DDE");
        var reply = await bus.RequestAsync(dde, ServiceTelegrams.ReadBatteryRequest(), cancellationToken).ConfigureAwait(false);
        try
        {
            return ServiceTelegrams.DecodeBattery(reply.PayloadAfterEcho(1));
        }
        catch (FormatException ex)
        {
            throw new UnexpectedResponseException($"Batteriedaten vom Motorsteuergerät ({Vehicle.Engine.EcuKind}): {ex.Message}");
        }
    }

    /// <summary>Batteriewechsel im Energiemanagement registrieren (nur Fahrzeuge mit IBS, nur Simulator).</summary>
    public async Task<BatteryRegistration> RegisterBatteryAsync(int capacityAh, BatteryType type, CancellationToken cancellationToken)
    {
        if (!Vehicle.Battery.HasIbs)
        {
            throw new InvalidOperationException($"{Vehicle.ShortName} hat keinen intelligenten Batteriesensor (IBS): Ein Batteriewechsel muss nicht registriert werden – gleiche Kapazität und Bauart einbauen.");
        }

        if (!Vehicle.Battery.AllowedCapacities.Contains(capacityAh))
        {
            throw new ArgumentOutOfRangeException(nameof(capacityAh), string.Create(De, $"{capacityAh} Ah ist für den {Vehicle.ShortName} nicht vorgesehen ({string.Join(" / ", Vehicle.Battery.AllowedCapacities)} Ah)."));
        }

        var dde = bus.Profile.GetEcu("DDE");
        await bus.RequestAsync(dde, ServiceTelegrams.RegisterBatteryRequest(capacityAh, type), cancellationToken, retries: 0, elevation: RequestPolicy.SimulatedService)
            .ConfigureAwait(false);
        var after = await ReadBatteryAsync(cancellationToken).ConfigureAwait(false);
        if (after.CapacityAh != capacityAh || after.Type != type)
        {
            throw new UnexpectedResponseException($"Das Motorsteuergerät ({Vehicle.Engine.EcuKind}) meldet nach der Registrierung andere Batteriedaten zurück.");
        }

        return after;
    }

    // ---------------- Partikelfilter ----------------

    /// <summary>Zwangsregeneration anfordern (nur Fahrzeuge mit DPF, nur Simulator). Die DDE prüft die Vorbedingungen selbst.</summary>
    public async Task RequestDpfRegenerationAsync(CancellationToken cancellationToken)
    {
        if (!Vehicle.Engine.HasDpf)
        {
            throw new InvalidOperationException($"{Vehicle.ShortName} ({Vehicle.Engine.Code}) hat keinen Dieselpartikelfilter.");
        }

        var dde = bus.Profile.GetEcu("DDE");
        await bus.RequestAsync(dde, ServiceTelegrams.DpfRegenerationRequest(), cancellationToken, retries: 0, elevation: RequestPolicy.SimulatedService)
            .ConfigureAwait(false);
    }

    private static string? NormalizeShort(string? vin)
    {
        if (string.IsNullOrWhiteSpace(vin))
        {
            return null;
        }

        var clean = new string([.. vin.Trim().ToUpperInvariant().Where(char.IsLetterOrDigit)]);
        return clean.Length >= 7 ? clean[^7..] : clean;
    }

    private string RoleLabel(string role) => role switch
    {
        "EGS" => "EGS",
        "EWS" => Vehicle.AccessModuleName,
        "LSZ" => Vehicle.LightModuleName,
        _ => role,
    };

    private string NotInstalledNote(string role) => role switch
    {
        "EGS" when !Vehicle.Drivetrain.Automatic => $"nicht verbaut ({Vehicle.Drivetrain.Gearbox})",
        _ => "nicht verbaut",
    };
}
