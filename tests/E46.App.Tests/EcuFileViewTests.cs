using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using E46.App.Controls;
using E46.App.Services;
using E46.App.ViewModels;
using E46.App.Views;
using E46.Core.Vehicles;
using E46.Tests;
using E46.Tuning.EcuFiles;

namespace E46.App.Tests;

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

        // Grenzüberschreitung sperrt nichts: Die Prüfsummen lassen sich trotzdem korrigieren.
        Assert.True(page.CanCorrect);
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
        Assert.Same(vm.Workshop, vm.SelectedPage);
        Assert.Contains(vm.Workshop.Findings, f => f.IsWarning && f.Text.Contains("MEVD17", StringComparison.Ordinal));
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
    public async Task Vorlage_ist_beim_320cd_gewaehlt_und_Schritt_4_legt_Datei_und_Bericht_ab()
    {
        var (window, vm) = Ui.OpenMainWindow();
        var page = vm.Workshop;
        window.Navigate(page);
        Ui.Pump();
        var view = Ui.FindView<EcuFileView>(window);
        Assert.True(page.IsTemplate);
        Assert.False(view.FindControl<Button>("TemplateButton")!.IsVisible);
        Assert.False(view.FindControl<Button>("ExportButton")!.IsEffectivelyEnabled);

        // Vor dem Vergleich speichert der Knopf die Vorlage als Beispiel; sie lässt sich wieder laden.
        page.SaveAddressListCommand.Execute(null);
        var maps = AppFolders.Get(AppFolders.Maps);
        var example = MapDefinitionReader.Read(await File.ReadAllTextAsync(Path.Combine(maps, "EDC16C1-Beispiel.csv"), TestContext.Current.CancellationToken), "b.csv");
        Assert.Equal(5, example.Patterns.Count);

        var original = SyntheticEcuFile.Build();
        var own = (byte[])original.Clone();
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.BoostData, 192, 1.06);
        await page.LoadOriginalAsync("320cd_original.bin", original, "/tmp/320cd_original.bin");
        await page.LoadOwnAsync("320cd Stage 1.bin", own);
        Ui.Pump();
        Assert.Equal(["Ladedruck", "Raildruck", "Begrenzer", "Fahrerwunsch"], page.Guard.Select(g => g.Subject));
        Assert.Equal("in Ordnung, Adresse vermutet", page.Guard[0].StatusText);
        Assert.False(page.Guard[0].IsOk);
        Assert.True(page.Guard[3].IsOpen);
        Assert.Contains("nicht gefunden: Fahrerwunsch-Drehmoment", page.DefinitionText, StringComparison.Ordinal);
        Assert.False(page.HasExportConcerns);
        Ui.Screenshot(window, "31_flash_export.png");

        Assert.True(view.FindControl<Button>("ExportButton")!.IsEffectivelyEnabled);
        await page.ExportCommand.ExecuteAsync(null);
        await page.ExportCommand.ExecuteAsync(null);
        Ui.Pump();
        var folder = AppFolders.Get(AppFolders.ReadyToFlash);
        Assert.Equal(2, Directory.GetFiles(folder, "*.bin").Length); // nichts überschrieben
        Assert.Equal(2, Directory.GetFiles(folder, "*_Pruefbericht.txt").Length);
        var written = await File.ReadAllBytesAsync(page.ExportPath!, TestContext.Current.CancellationToken);
        Assert.True(EcuWorkshop.Compare(original, written, null, vm.State.Vehicle).ChecksumsOk);
        Assert.Contains(page.ExportPath!, view.FindControl<TextBlock>("ExportInfo")!.Text, StringComparison.Ordinal);
        Assert.Contains("320cd Stage 1.bin", await File.ReadAllTextAsync(page.ExportPath![..^4] + "_Pruefbericht.txt", TestContext.Current.CancellationToken), StringComparison.Ordinal);

        // Nach dem Vergleich enthält die Liste die gefundenen Adressen.
        page.SaveAddressListCommand.Execute(null);
        Assert.Contains("0x4103C", await File.ReadAllTextAsync(Path.Combine(maps, "Adressliste_SW1037372345.csv"), TestContext.Current.CancellationToken), StringComparison.Ordinal);

        // Überschrittene Grenze: Hinweis neben dem Knopf, aber keine Sperre.
        SyntheticEcuFile.Scale(own, SyntheticEcuFile.BoostData, 192, 1.4);
        await page.LoadOwnAsync("320cd Stage 3.bin", own);
        Ui.Pump();
        Assert.True(view.FindControl<Border>("ExportWarning")!.IsVisible);
        Assert.Equal("Trotzdem exportieren", page.ExportLabel);
        Assert.True(page.CanExport);
        Assert.DoesNotContain("Gespeichert", page.ExportText, StringComparison.Ordinal);

        // Abgewählt bleibt abgewählt, auch nach einem Fahrzeugwechsel.
        await page.RemoveDefinitionCommand.ExecuteAsync(null);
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
        AppFolders.RootOverride = Path.Combine(Path.GetTempPath(), "e46-app-tests", Guid.NewGuid().ToString("N"));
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
