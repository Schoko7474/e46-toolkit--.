using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using TrackCore.App.Controls;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Core.Vehicles;
using TrackCore.Tests;
using TrackCore.Core.Tuning;
using TrackCore.Tuning;
using TrackCore.Tuning.EcuFiles;

namespace TrackCore.App.Tests;

/// <summary>Kennfeld-Werkstatt: laden, vergleichen, Prüfsummen korrigieren – mit nachgebauten Dateien.</summary>
public sealed class EcuFileViewTests
{
    private const string Definition = """
        name;art;adresse;zeilen;spalten;typ;faktor;offset;einheit
        Ladedruck-Soll;ladedruck;0x4103C;12;16;u16be;1;0;hPa
        Raildruck-Soll;raildruck;0x42038;10;16;u16be;0,1;0;bar
        Mengenbegrenzer;begrenzer;0x4301E;1;14;u16be;0,01;0;mg/Hub
        """;

    [AvaloniaFact]
    public async Task Vergleich_zeigt_Bereiche_Motorschutz_und_korrigiert_die_Pruefsummen()
    {
        var (window, vm) = Ui.OpenMainWindow();
        await vm.SwitchVehicleAsync(VehicleCatalog.Get("e60-530d"));
        Ui.Pump();
        var page = vm.Workshop;
        window.Navigate(page);
        Ui.Pump();
        var view = Ui.FindView<EcuFileView>(window);
        Assert.False(page.HasReport);
        Assert.Contains("nicht eingebaut", view.FindControl<TextBlock>("TransferText")!.Text, StringComparison.Ordinal);

        var original = SyntheticEcuFile.Build();
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.BoostData, 192, 1.06);
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.RailData, 160, 1.09);
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.LimiterData, 14, 1.12);
        await page.LoadOriginalAsync("530d_original.bin", original, "/tmp/530d_original.bin");
        await page.LoadOwnAsync("530d_rennstrecke.bin", own);
        Ui.Pump();

        // Ohne Definition: Bereiche ja, Motorschutz ausdrücklich offen.
        Assert.True(page.IsComparable);
        Assert.Equal(3, page.Areas.Count);
        Assert.All(page.Guard, g => Assert.True(g.IsOpen));
        await page.LoadDefinitionAsync("adressen.csv", Definition);
        Ui.Pump();
        Assert.Equal([true, false, true], page.Guard.Select(g => g.IsOk));
        Assert.True(page.Guard[1].IsExceeded);
        Assert.Equal(["Ladedruck-Soll", "Raildruck-Soll", "Mengenbegrenzer"], page.Areas.Select(a => a.Title));

        // Auswahl springt im Hex-Vergleich zur Änderung.
        var hex = view.FindControl<HexDiffView>("HexView")!;
        page.SelectedArea = page.Areas[1];
        Ui.Pump();
        Assert.InRange(SyntheticEcuFile.RailData - hex.Address, 1, 2 * HexDiffView.BytesPerRow);
        Assert.True(hex.VisibleChanges > 100);
        Assert.Same(original, hex.Original);
        page.AddressInput = "0x00000";
        page.GoToAddressCommand.Execute(null);
        Assert.Equal((0, 0), (hex.Address, hex.VisibleChanges));
        page.AddressInput = "xyz";
        page.GoToAddressCommand.Execute(null);
        Assert.True(page.MessageIsError);
        page.SelectedArea = page.Areas[0];
        await page.LoadOwnAsync("530d_rennstrecke.bin", own); // Auswahl bleibt nach dem Neuladen
        Assert.Equal("Ladedruck-Soll", page.SelectedArea!.Title);
        Ui.Pump();
        Ui.Screenshot(window, "29_kennfeld_werkstatt.png");

        // Über der Grenze ist gesperrt: weder exportieren noch „nur die Prüfsummen korrigieren“.
        Assert.False(page.CanUseStages);
        Assert.True(page.IsLocked);
        Assert.False(page.CanExport);
        Assert.False(page.CanCorrect);
        Assert.False(view.FindControl<Button>("CorrectButton")!.IsEnabled);
        Assert.Equal("Gesperrt, siehe Schritt 4.", view.FindControl<TextBlock>("CorrectInfo")!.Text);
        Assert.Null(page.BuildCorrected());

        SyntheticEcuFile.Scale(own, SyntheticEcuFile.RailData, 160, 1.02 / 1.09);
        await page.LoadOwnAsync("530d_rennstrecke.bin", own);
        Ui.Pump();
        Assert.False(page.IsLocked, string.Join("\n", page.Locks));
        Assert.True(page.CanCorrect, string.Join("\n", page.Cautions));
        Assert.True(view.FindControl<Button>("CorrectButton")!.IsEnabled);
        var corrected = page.BuildCorrected()!;
        await page.ReportSavedAsync(page.SuggestedFileName, corrected);
        Ui.Pump();
        Assert.Equal("530d_rennstrecke_geprueft.bin", page.OwnName);
        Assert.True(page.Report!.ChecksumsOk);
        Assert.False(page.CanCorrect);
        Assert.False(page.MessageIsError);
        view.GetVisualDescendants().OfType<ScrollViewer>().First().Offset = new Avalonia.Vector(0, 420);
        Ui.Pump();
        Ui.Screenshot(window, "30_hex_vergleich.png");

        // Das Original liegt als schreibgeschützte Kopie bereit und wird nie als Speicherziel angenommen.
        var copy = Assert.Single(Directory.GetFiles(AppFolders.Get(AppFolders.EcuBackups), "*_530d_original.bin"));
        Assert.True(File.GetAttributes(copy).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal(original, await File.ReadAllBytesAsync(copy, TestContext.Current.CancellationToken));
        Assert.True(page.IsOriginal("/tmp/530d_original.bin"));
        Assert.True(page.IsOriginal(copy));
        Assert.False(page.IsOriginal("/tmp/anders.bin"));

        // Anderes Fahrzeug: Dateien bleiben geladen und werden neu bewertet.
        await vm.SwitchVehicleAsync(VehicleCatalog.Get("f30-335i"));
        await Ui.WaitUntilAsync(() => vm.Workshop.HasReport, TimeSpan.FromSeconds(5), "Neubewertung");
        Assert.NotSame(page, vm.Workshop);
        Assert.True(vm.Workshop.IsLocked);
        Assert.Same(vm.Workshop, vm.SelectedPage);
        Assert.Contains(vm.Workshop.Findings, f => f.IsError && f.Text.Contains("MEVD17", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Ungeeignete_Dateien_ergeben_eine_Meldung_statt_eines_Absturzes()
    {
        var page = new EcuFileViewModel(new AppState());
        await page.LoadOwnAsync("leer.bin", []);
        Assert.True(page.MessageIsError);
        Assert.Null(page.OwnName);
        await page.LoadDefinitionAsync("bild.xdf", "<html>");
        Assert.True(page.MessageIsError);
        Assert.True(page.IsTemplate); // eine unlesbare Datei verdrängt die Vorlage nicht

        var original = SyntheticEcuFile.Build(checksums: false);
        await page.LoadOriginalAsync("a.bin", original);
        await page.LoadOwnAsync("b.bin", original[..0x40000]);
        Assert.True(page.HasReport);
        Assert.False(page.IsComparable);
        Assert.Null(page.OwnBytes);
        Assert.Contains(page.Findings, f => f.IsError);

        // Kein nachweisbares Verfahren: keine Korrektur, klare Aussage.
        await page.LoadOwnAsync("b.bin", original);
        Assert.False(page.CanCorrect);
        Assert.Contains("kein Verfahren", page.ChecksumSummary, StringComparison.Ordinal);
        Assert.Null(page.BuildCorrected());
        Assert.Contains(AppFolders.EcuBackups, page.BackupText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Stage_1_auf_dem_eigenen_Original_und_Export_fuer_MPPS()
    {
        var (window, vm) = Ui.OpenMainWindow();
        var page = vm.Workshop;
        window.Navigate(page);
        Ui.Pump();
        var view = Ui.FindView<EcuFileView>(window);
        Assert.True(page.IsTemplate);
        Assert.False(view.FindControl<Button>("TemplateButton")!.IsVisible);
        Assert.False(view.FindControl<Button>("ExportButton")!.IsEffectivelyEnabled);
        Assert.Equal(["TrackCore Stage 1", "Stage 2 Sport"], page.Stages.Select(s => s.Name));
        Assert.False(page.CanApplyStage); // erst das Original

        // Die Adressliste liegt schon bereit, eine bearbeitete wird nicht überschrieben.
        var maps = AppFolders.Get(AppFolders.Maps);
        var list = Path.Combine(maps, EcuTemplates.Edc16C1FileName);
        Assert.Equal(5, MapDefinitionReader.Read(await File.ReadAllTextAsync(list, TestContext.Current.CancellationToken), "b.csv").Patterns.Count);
        await File.WriteAllTextAsync(list, "bearbeitet", TestContext.Current.CancellationToken);
        page.SaveAddressListCommand.Execute(null);
        Assert.Contains(list, page.Message, StringComparison.Ordinal);
        Assert.Equal("bearbeitet", await File.ReadAllTextAsync(list, TestContext.Current.CancellationToken));

        var original = SyntheticM47File.Build();
        await page.LoadOriginalAsync("320cd_original.bin", original, "/tmp/320cd_original.bin");
        Ui.Pump();
        Assert.Contains(AppFolders.EcuBackups, view.FindControl<TextBlock>("BackupInfo")!.Text, StringComparison.Ordinal);
        var button = view.FindControl<ItemsControl>("StageList")!.GetVisualDescendants().OfType<Button>().First();
        Assert.True(button.IsEffectivelyEnabled);
        button.Command!.Execute(button.CommandParameter);
        await Ui.WaitUntilAsync(() => page.HasReport && !page.IsBusy, TimeSpan.FromSeconds(20), "Stufe angewendet");
        Ui.Pump();
        Assert.True(page.Stages[0].IsApplied);
        Assert.False(page.Stages[1].IsApplied);
        Assert.True(page.HasStageSteps);
        Assert.Equal(["Ladedruck", "Raildruck", "Begrenzer", "Fahrerwunsch", "Abgastemperatur (Modell)"], page.Guard.Select(g => g.Subject));
        Assert.Equal("in Ordnung, Adresse vermutet", page.Guard[0].StatusText);
        Assert.False(page.Guard[0].IsOk);

        // Nicht gesperrt, aber die vermuteten Adressen sind erst zu bestätigen.
        Assert.False(page.IsLocked, string.Join("\n", page.Locks));
        Assert.True(view.FindControl<Border>("CautionBox")!.IsVisible);
        Assert.False(view.FindControl<Button>("ExportButton")!.IsEffectivelyEnabled);
        Assert.Equal("Zuerst die Punkte in Schritt 4 bestätigen.", page.CorrectNote);
        await page.ExportCommand.ExecuteAsync(null);
        var folder = AppFolders.Get(AppFolders.ReadyToFlash);
        Assert.Empty(Directory.GetFiles(folder));
        window.Height = 1300;
        view.FindControl<CheckBox>("ConfirmBox")!.IsChecked = true;
        Ui.Pump();
        Assert.True(page.IsConfirmed);
        Assert.True(view.FindControl<StackPanel>("ChecklistBox")!.IsVisible);
        Assert.Contains(EcuFileViewModel.Checklist, c => c.Contains("13,0 V", StringComparison.Ordinal));
        Assert.Contains(EcuFileViewModel.Checklist, c => c.Contains("Stufe 2", StringComparison.Ordinal));
        Ui.Screenshot(window, "31_flash_export.png");

        Assert.Equal("Für MPPS V18 exportieren", view.FindControl<Button>("ExportButton")!.Content);
        Assert.True(view.FindControl<Button>("ExportButton")!.IsEffectivelyEnabled);
        await page.ExportCommand.ExecuteAsync(null);
        await page.ExportCommand.ExecuteAsync(null);
        Ui.Pump();
        Assert.Equal(2, Directory.GetFiles(folder, "*.bin").Length); // nichts überschrieben
        Assert.Equal(2, Directory.GetFiles(folder, "*_Pruefbericht.txt").Length);
        var written = await File.ReadAllBytesAsync(page.ExportPath!, TestContext.Current.CancellationToken);
        var check = EcuWorkshop.Compare(original, written, EcuTemplates.Edc16C1(), vm.State.Vehicle);
        Assert.True(check.ChecksumsOk);
        Assert.Equal(check.Original.SoftwareNumbers, check.Own.SoftwareNumbers);
        Assert.Contains(page.ExportPath!, view.FindControl<TextBlock>("ExportInfo")!.Text, StringComparison.Ordinal);
        Assert.Contains("TrackCore Stage 1", await File.ReadAllTextAsync(page.ExportPath![..^4] + "_Pruefbericht.txt", TestContext.Current.CancellationToken), StringComparison.Ordinal);

        // Nach dem Vergleich enthält die Liste die gefundenen Adressen.
        page.SaveAddressListCommand.Execute(null);
        Assert.Contains($"0x{SyntheticM47File.BoostData:X5}", await File.ReadAllTextAsync(Path.Combine(maps, "Adressliste_SW1037399001.csv"), TestContext.Current.CancellationToken), StringComparison.Ordinal);

        // Die andere Stufe ersetzt die erste und will neu bestätigt werden.
        await page.ApplyStageCommand.ExecuteAsync(StageProfiles.Stage2);
        Assert.True(page.Stages[1].IsApplied);
        Assert.False(page.IsConfirmed);
        Assert.Contains(page.Cautions, c => c.Contains("verstärkte Kupplung", StringComparison.Ordinal));

        // Ein neues Original verwirft die Stufe; auf ein schon getuntes kommt keine.
        await page.LoadOriginalAsync("getunt.bin", written);
        Assert.False(page.HasReport);
        Assert.Null(page.OwnName);
        await page.ApplyStageCommand.ExecuteAsync(StageProfiles.Stage1);
        Ui.Pump();
        Assert.True(view.FindControl<Border>("StageProblemBox")!.IsVisible);
        Assert.Contains("nicht mehr Serie", page.StageProblems, StringComparison.Ordinal);
        Assert.Null(page.OwnName);
        Assert.False(page.CanExport);
    }

    [AvaloniaFact]
    public async Task Datei_ueber_den_Schutzgrenzen_laesst_sich_nicht_exportieren()
    {
        var (window, vm) = Ui.OpenMainWindow();
        var page = vm.Workshop;
        window.Navigate(page);
        Ui.Pump();
        var view = Ui.FindView<EcuFileView>(window);
        var original = SyntheticM47File.Build();
        var own = (byte[])original.Clone();
        for (var i = 0; i < 3; i++)
        {
            SyntheticEcuFile.Scale(own, SyntheticM47File.BoostData + (i * SyntheticM47File.BoostStep), 256, 1.25);
        }

        await page.LoadOriginalAsync("320cd_original.bin", original);
        await page.LoadOwnAsync("Stage 3 aus dem Netz.bin", own);
        Ui.Pump();
        Assert.True(view.FindControl<Border>("LockBox")!.IsVisible);
        Assert.False(view.FindControl<Border>("CautionBox")!.IsVisible);
        Assert.False(view.FindControl<StackPanel>("ChecklistBox")!.IsVisible);
        Assert.Contains(page.Locks, l => l.StartsWith("Ladedruck über der Grenze", StringComparison.Ordinal));
        window.Height = 1300;
        Ui.Pump();
        Ui.Screenshot(window, "36_motorschutz_sperre.png");

        // Auch eine gesetzte Bestätigung öffnet die Sperre nicht.
        page.IsConfirmed = true;
        Assert.False(page.CanExport);
        Assert.False(view.FindControl<Button>("ExportButton")!.IsEffectivelyEnabled);
        await page.ExportCommand.ExecuteAsync(null);
        Assert.Null(page.BuildCorrected());
        Assert.Empty(Directory.GetFiles(AppFolders.Get(AppFolders.ReadyToFlash)));

        // Das Motorschaden-File des Prüfstands: gegen das Original wie gegen sich selbst gesperrt.
        var overbred = TestMaps.For(vm.State.Vehicle).Single(m => ReferenceEquals(m.Tune, TunePresets.Overbred)).BuildBin();
        await page.LoadOwnAsync("Motorschaden.bin", overbred);
        Assert.False(page.CanExport);
        await page.LoadOriginalAsync("Motorschaden.bin", overbred);
        Assert.True(page.IsLocked);

        // Was auf dem virtuellen Prüfstand den Motor zerstört hat, bleibt gesperrt, auch wenn die Grenzen eingehalten sind.
        var harmless = (byte[])original.Clone();
        SyntheticEcuFile.Scale(harmless, SyntheticM47File.BoostData, 256, 1.01);
        await page.LoadOriginalAsync("320cd_original.bin", original);
        await page.LoadOwnAsync("b.bin", harmless);
        Assert.False(page.IsLocked, string.Join("\n", page.Locks));
        var damage = new DamageEvent(new DamageLimit("egt", "egt", "Abgastemperatur", "°C", 850, DamageSeverity.Damage, "Turbolader", "Test"), 900, 3000, 5);
        vm.State.Approvals.Block(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(harmless)), "b.bin", [damage], "Test");
        await page.LoadOwnAsync("b.bin", harmless);
        Assert.Contains("virtuellen Prüfstand", Assert.Single(page.Locks), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Abgewaehlte_Vorlage_bleibt_abgewaehlt()
    {
        var (_, vm) = Ui.OpenMainWindow();
        await vm.Workshop.RemoveDefinitionCommand.ExecuteAsync(null);
        await vm.SwitchVehicleAsync(VehicleCatalog.Get("e60-530d"));
        await vm.SwitchVehicleAsync(VehicleCatalog.Get("e46-320cd"));
        Assert.False(vm.Workshop.HasDefinitions);
        Assert.True(vm.Workshop.CanUseTemplate);
        await vm.Workshop.UseTemplateCommand.ExecuteAsync(null);
        Assert.True(vm.Workshop.IsTemplate);
    }

    [AvaloniaFact]
    public async Task Backup_wird_nie_ueberschrieben_und_alte_Kopien_ziehen_um()
    {
        AppFolders.RootOverride = Path.Combine(Path.GetTempPath(), "trackcore-app-tests", Guid.NewGuid().ToString("N"));
        var legacy = Path.Combine(AppFolders.Root, "Original-Dateien");
        Directory.CreateDirectory(legacy);
        await File.WriteAllTextAsync(Path.Combine(legacy, "alt.bin"), "alt", TestContext.Current.CancellationToken);

        var page = new EcuFileViewModel(new AppState());
        var original = SyntheticEcuFile.Build();
        await page.LoadOriginalAsync("a.bin", original);
        var folder = AppFolders.Get(AppFolders.EcuBackups);
        Assert.False(Directory.Exists(legacy));
        Assert.True(File.GetAttributes(Path.Combine(folder, "alt.bin")).HasFlag(FileAttributes.ReadOnly));
        var copy = Assert.Single(Directory.GetFiles(folder, "*_a.bin"));

        // Aus dem Backup-Ordner geladen entsteht keine Kopie der Kopie.
        await page.LoadOriginalAsync(Path.GetFileName(copy), original, copy);
        Assert.Equal(2, Directory.GetFiles(folder).Length);

        // Eine beschädigte Kopie bleibt liegen, das gute Backup kommt daneben.
        File.SetAttributes(copy, FileAttributes.Normal);
        await File.WriteAllTextAsync(copy, "kaputt", TestContext.Current.CancellationToken);
        await page.LoadOriginalAsync("a.bin", original);
        Assert.Equal(3, Directory.GetFiles(folder).Length);
        Assert.Contains("_a_2.bin", page.BackupText, StringComparison.Ordinal);
        Assert.Equal("kaputt", await File.ReadAllTextAsync(copy, TestContext.Current.CancellationToken));
    }
}
