using Avalonia;
using Avalonia.Headless.XUnit;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Core.Vehicles;

namespace TrackCore.App.Tests;

/// <summary>Der Start darf an keinem Zustand des Rechners scheitern: gesperrte Ordner, beschädigte Einstellungen.</summary>
public sealed class StartupTests : IDisposable
{
    private readonly string _pc = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "trackcore-app-tests", Guid.NewGuid().ToString("N"))).FullName;

    public StartupTests()
    {
        AppFolders.RootOverride = null;
        AppFolders.DocumentsOverride = Directory.CreateDirectory(Path.Combine(_pc, "Dokumente")).FullName;
        AppFolders.LocalOverride = Path.Combine(_pc, "Lokal");
        AppFolders.ResetMigration();
    }

    private string Data => Path.Combine(_pc, "Dokumente", "TrackCore");

    public void Dispose()
    {
        AppFolders.DocumentsOverride = null;
        AppFolders.LocalOverride = null;
        AppFolders.ResetMigration();
    }

    private void Save(string folder, string file, string content)
    {
        Directory.CreateDirectory(Path.Combine(Data, folder));
        File.WriteAllText(Path.Combine(Data, folder, file), content);
    }

    private static MainWindowViewModel Start()
    {
        var viewModel = App.CreateViewModel();
        var window = new MainWindow { DataContext = viewModel, Width = 1440, Height = 920 };
        window.Show();
        Ui.Pump();
        window.Close();
        return viewModel;
    }

    [AvaloniaTheory]
    [InlineData("""{"id":"e46-320cd","year":null}""", "e46-320cd")]
    [InlineData("""{"id":"e90-335i","year":"2007"}""", "e90-335i")]
    [InlineData("""{"id":"e90-335i","name":"BMW E90 335i"}""", "e90-335i")]
    [InlineData("""{"id":5}""", "e46-320cd")]
    [InlineData("[]", "e46-320cd")]
    [InlineData("null", "e46-320cd")]
    [InlineData("", "e46-320cd")]
    [InlineData("\0\0\0\0", "e46-320cd")]
    public void Unbrauchbare_Fahrzeugwahl_verhindert_den_Start_nicht(string content, string expected)
    {
        Save(AppFolders.Settings, "fahrzeug.json", content);
        var viewModel = Start();
        Assert.Equal(expected, viewModel.State.Vehicle.Id);
        Assert.Null(viewModel.Notice);
    }

    [AvaloniaTheory]
    [InlineData("[null]")]
    [InlineData("null")]
    [InlineData("""[{"Minimum":0}]""")]
    [InlineData("""{"rpm":1}""")]
    [InlineData("""[{"Measurement":"rpm","Min":-1e300,"Max":1e300}]""")]
    public void Beschaedigte_Tachobelegung_verhindert_den_Start_nicht(string content)
    {
        Save(AppFolders.Settings, "tacho.json", content);
        var viewModel = Start();
        Assert.NotEmpty(viewModel.Dashboard.Gauges);
        Assert.Null(viewModel.Notice);
    }

    [AvaloniaTheory]
    [InlineData("kaputt")]
    [InlineData("\0\0\0\0")]
    [InlineData("[null]")]
    [InlineData("""[{"FileName":"ohne-hash.bin"}]""")]
    public void Beschaedigte_Freigabeliste_verhindert_den_Start_nicht(string content)
    {
        Save(AppFolders.Dyno, "freigaben.json", content);
        var viewModel = Start();
        Assert.Empty(viewModel.State.Approvals.Records);
        Assert.Null(viewModel.Notice);
        Assert.Equal(content, File.ReadAllText(Path.Combine(Data, AppFolders.Dyno, "freigaben.defekt.json")));
    }

    [AvaloniaFact]
    public void Gesperrter_Dokumente_Ordner_weicht_aus_und_sagt_es()
    {
        // Eine Datei anstelle des Ordners sperrt ihn auf jedem Betriebssystem (auch für Administratoren).
        File.WriteAllText(Data, "kein Ordner");
        var viewModel = Start();
        Assert.StartsWith(Path.Combine(_pc, "Lokal"), AppFolders.Root, StringComparison.Ordinal);
        Assert.Contains("Überwachter Ordnerzugriff", viewModel.Notice, StringComparison.Ordinal);
        Assert.Contains(AppFolders.Root, viewModel.Notice, StringComparison.Ordinal);
        Assert.True(File.Exists(AppLog.FilePath) || Directory.Exists(AppFolders.Get(AppFolders.Logs)));
    }

    [AvaloniaFact]
    public void Einzelner_gesperrter_Unterordner_weicht_aus()
    {
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, AppFolders.Dyno), "kein Ordner");
        var viewModel = Start();
        Assert.Equal(Data, AppFolders.Root);
        Assert.Empty(viewModel.State.Approvals.Records);
        Assert.StartsWith(Path.Combine(_pc, "Lokal"), AppFolders.Get(AppFolders.Dyno), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Unerwarteter_Fehler_startet_abgesichert_mit_Standardwerten()
    {
        Save(AppFolders.Settings, "fahrzeug.json", """{"id":"e90-335i"}""");
        var viewModel = App.CreateViewModel(() => throw new InvalidOperationException("Testfehler beim Laden"));
        Assert.Equal(VehicleCatalog.Default.Id, viewModel.State.Vehicle.Id);
        Assert.Contains("Standardwerten", viewModel.Notice, StringComparison.Ordinal);
        Assert.StartsWith(Path.Combine(_pc, "Lokal"), AppFolders.Root, StringComparison.Ordinal);
        Assert.Contains("Testfehler beim Laden", File.ReadAllText(Path.Combine(Data, AppFolders.Logs, CrashGuard.FileName)), StringComparison.Ordinal);

        // Die eigenen Dateien bleiben, wie sie sind.
        Assert.Equal("""{"id":"e90-335i"}""", File.ReadAllText(Path.Combine(Data, AppFolders.Settings, "fahrzeug.json")));
    }

    [AvaloniaFact]
    public void Jedes_Fahrzeug_des_Katalogs_laesst_sich_nach_einem_Neustart_oeffnen()
    {
        var failed = new List<string>();
        foreach (var vehicle in VehicleCatalog.All)
        {
            VehicleSettings.Save(vehicle.WithYear(vehicle.YearTo));
            var viewModel = App.CreateViewModel();
            if (viewModel.Notice is { } notice)
            {
                failed.Add($"{vehicle.Id}: {notice}");
                AppFolders.ResetMigration();
                continue;
            }

            Assert.Equal((vehicle.Id, vehicle.YearTo), (viewModel.State.Vehicle.Id, viewModel.State.Vehicle.Year));
        }

        Assert.Empty(failed);
    }

    /// <summary>Je Bauart ein Fahrzeug: wechseln, Simulator verbinden und jede Seite öffnen.</summary>
    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Jede_Motorbauart_laesst_sich_waehlen_und_zeigt_alle_Seiten(int part)
    {
        var kinds = VehicleCatalog.All
            .GroupBy(v => (v.Engine.IsPetrol, v.Engine.Turbocharged, v.Engine.Injection, v.Engine.Cylinders, v.Generation.Brand, v.TuningUnlocked))
            .Select(g => g.First())
            .Where((_, index) => index % 4 == part)
            .ToList();
        Assert.NotEmpty(kinds);

        var viewModel = App.CreateViewModel();
        var window = new MainWindow { DataContext = viewModel, Width = 1440, Height = 920 };
        window.Show();
        foreach (var vehicle in kinds)
        {
            await viewModel.SwitchVehicleAsync(vehicle);
            Assert.Null(viewModel.Notice);
            Assert.Equal(vehicle.Id, viewModel.State.Vehicle.Id);
            await viewModel.State.EnsureSimulatorAsync();
            foreach (var page in viewModel.Pages.ToList())
            {
                viewModel.SelectedPage = page;
                Ui.Pump();
            }

            // Jeder angebotene Testfehler passt zum Motor.
            foreach (var trigger in viewModel.Faults.FaultTriggers)
            {
                viewModel.Faults.TriggerFaultCommand.Execute(trigger);
                Ui.Pump();
            }
        }

        await viewModel.State.DisconnectAsync();
        window.Close();
        Assert.False(File.Exists(Path.Combine(Data, AppFolders.Logs, CrashGuard.FileName)));
        Assert.DoesNotContain("FEHLER", File.Exists(AppLog.FilePath) ? File.ReadAllText(AppLog.FilePath) : string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void Abgebrochener_Start_schaltet_auf_Software_Darstellung()
    {
        Assert.False(StartMarker.Begin("1.0"));
        StartMarker.Succeeded();
        Assert.False(StartMarker.Begin("1.0"));
        Assert.Null(StartMarker.Note);

        // Kein Succeeded: Der Prozess ist vor dem Fenster gestorben. Das bleibt so bis zur nächsten Version.
        Assert.True(StartMarker.Begin("1.0"));
        Assert.NotNull(StartMarker.Note);
        StartMarker.Succeeded();
        Assert.True(StartMarker.Begin("1.0"));
        Assert.Null(StartMarker.Note);
        Assert.False(StartMarker.Begin("1.1"));
    }

    [Fact]
    public void Absturzprotokoll_wird_auch_bei_gesperrten_Dokumenten_geschrieben()
    {
        var normal = CrashGuard.Write("Test", new InvalidOperationException("Ursache A"));
        Assert.Equal(Path.Combine(Data, AppFolders.Logs, CrashGuard.FileName), normal);
        CrashGuard.Write("Test", new InvalidOperationException("Ursache B"));
        var text = File.ReadAllText(normal!);
        Assert.Contains("Ursache A", text, StringComparison.Ordinal);
        Assert.Contains("Ursache B", text, StringComparison.Ordinal);

        Directory.Delete(Data, recursive: true);
        File.WriteAllText(Data, "kein Ordner");
        AppFolders.ResetMigration();
        var diverted = CrashGuard.Write("Test", new InvalidOperationException("Ursache C"));
        Assert.StartsWith(Path.Combine(_pc, "Lokal"), diverted, StringComparison.Ordinal);
        Assert.Contains("Ursache C", File.ReadAllText(diverted!), StringComparison.Ordinal);
    }

    private string OldData => Path.Combine(_pc, "Dokumente", "Fluxbolt");

    private static void Write(string content, params string[] path)
    {
        var file = Path.Combine(path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine(path));

    [AvaloniaFact]
    public void Erster_Start_uebernimmt_Einstellungen_Logs_und_Backups_aus_Fluxbolt()
    {
        Write("""{"id":"e90-335i","year":2008}""", OldData, AppFolders.Settings, "fahrzeug.json");
        Write("altes Protokoll", OldData, AppFolders.Logs, "fluxbolt.log");
        Write("{}", OldData, AppFolders.CodingBackups, "codierung_alt.json");
        Write("eigene Datei", OldData, "Notizen", "setup.txt");

        var viewModel = Start();
        Assert.Equal(("e90-335i", 2008), (viewModel.State.Vehicle.Id, viewModel.State.Vehicle.Year));
        Assert.Equal(Data, AppFolders.Root);
        Assert.Equal("altes Protokoll", Read(Data, AppFolders.Logs, "fluxbolt.log"));
        Assert.Equal("{}", Read(Data, AppFolders.CodingBackups, "codierung_alt.json"));
        Assert.Equal("eigene Datei", Read(Data, "Notizen", "setup.txt"));
        Assert.False(Directory.Exists(OldData));
        Assert.Contains(Data, viewModel.Notice, StringComparison.Ordinal);

        // Beim zweiten Start ist es wieder still.
        AppFolders.ResetMigration();
        Assert.Null(Start().Notice);
    }

    [Fact]
    public void Gibt_es_beide_Ordner_werden_nur_fehlende_Dateien_kopiert_und_das_nur_einmal()
    {
        Write("alt", OldData, AppFolders.Settings, "tacho.json");
        Write("alt", OldData, AppFolders.Settings, "nur-alt.json");
        Write("neu", Data, AppFolders.Settings, "tacho.json");

        Assert.Equal(Data, AppFolders.Root);
        Assert.Equal("neu", Read(Data, AppFolders.Settings, "tacho.json"));
        Assert.Equal("alt", Read(Data, AppFolders.Settings, "nur-alt.json"));
        Assert.Equal("alt", Read(OldData, AppFolders.Settings, "tacho.json"));
        Assert.Contains("1 Dateien", AppFolders.MigrationNote, StringComparison.Ordinal);

        // In TrackCore gelöscht heißt gelöscht: Der alte Ordner bringt die Datei nicht zurück.
        File.Delete(Path.Combine(Data, AppFolders.Settings, "nur-alt.json"));
        AppFolders.ResetMigration();
        Assert.Equal(Data, AppFolders.Root);
        Assert.False(File.Exists(Path.Combine(Data, AppFolders.Settings, "nur-alt.json")));
        Assert.Null(AppFolders.MigrationNote);
    }

    [Fact]
    public void Unvollstaendige_Uebernahme_wird_beim_naechsten_Start_nachgeholt()
    {
        Write("alt", OldData, AppFolders.CodingBackups, "a.json");
        Write("alt", OldData, AppFolders.Settings, "tacho.json");
        Write("Datei statt Ordner", Data, AppFolders.CodingBackups);

        Assert.Equal(Data, AppFolders.Root);
        Assert.Equal("alt", Read(Data, AppFolders.Settings, "tacho.json"));
        Assert.Contains("nicht alle Dateien", AppFolders.MigrationNote, StringComparison.Ordinal);

        File.Delete(Path.Combine(Data, AppFolders.CodingBackups));
        AppFolders.ResetMigration();
        Assert.Equal(Data, AppFolders.Root);
        Assert.Equal("alt", Read(Data, AppFolders.CodingBackups, "a.json"));
        Assert.Equal("alt", Read(OldData, AppFolders.CodingBackups, "a.json"));
    }

    [Fact]
    public void Daten_aus_E46Toolkit_kommen_nur_ohne_Fluxbolt_Ordner()
    {
        Write("0.1", _pc, "Dokumente", "E46Toolkit", AppFolders.Settings, "tacho.json");
        Assert.Equal(Data, AppFolders.Root);
        Assert.Equal("0.1", Read(Data, AppFolders.Settings, "tacho.json"));

        Directory.Delete(Data, recursive: true);
        Write("0.1", _pc, "Dokumente", "E46Toolkit", AppFolders.Settings, "tacho.json");
        Write("0.6", OldData, AppFolders.Settings, "tacho.json");
        AppFolders.ResetMigration();
        Assert.Equal(Data, AppFolders.Root);
        Assert.Equal("0.6", Read(Data, AppFolders.Settings, "tacho.json"));
    }

    [Fact]
    public void Gesperrte_Dokumente_Daten_kommen_in_den_Ausweichordner()
    {
        File.WriteAllText(Data, "kein Ordner");
        Write("aus Dokumente", OldData, AppFolders.Settings, "tacho.json");
        var fallback = Path.Combine(_pc, "Lokal", "TrackCore", "Daten");
        Assert.Equal(fallback, AppFolders.Root);
        Assert.Equal("aus Dokumente", Read(fallback, AppFolders.Settings, "tacho.json"));
        Assert.Equal("aus Dokumente", Read(OldData, AppFolders.Settings, "tacho.json"));
        Assert.NotNull(AppFolders.StorageNote);
    }

    [Fact]
    public void Alter_Ausweichordner_wird_uebernommen()
    {
        File.WriteAllText(Data, "kein Ordner");
        Write("ausgewichen", _pc, "Lokal", "Fluxbolt", "Daten", AppFolders.Settings, "tacho.json");
        Assert.Equal(Path.Combine(_pc, "Lokal", "TrackCore", "Daten"), AppFolders.Root);
        Assert.Equal("ausgewichen", Read(AppFolders.Root, AppFolders.Settings, "tacho.json"));
        Assert.False(Directory.Exists(Path.Combine(_pc, "Lokal", "Fluxbolt", "Daten")));
    }

    [Fact]
    public void Alte_Programmdatei_fordert_zum_zweiten_Update_auf()
    {
        Assert.Contains("UPDATE.bat noch einmal", App.RenameNote(Path.Combine(_pc, "Fluxbolt.exe")), StringComparison.Ordinal);
        Assert.Null(App.RenameNote(Path.Combine(_pc, "TrackCore.exe")));
    }

    [Theory]
    [InlineData(2560, 1392, 1.0, true)]
    [InlineData(1920, 1032, 1.0, true)]
    [InlineData(1920, 1020, 1.25, false)]
    [InlineData(1920, 1008, 1.5, false)]
    [InlineData(1366, 720, 1.0, false)]
    public void Fenster_wird_maximiert_wenn_es_nicht_auf_den_Bildschirm_passt(int width, int height, double scaling, bool fits) =>
        Assert.Equal(fits, MainWindow.Fits(new Size(1440, 920), new PixelSize(width, height), scaling));
}
