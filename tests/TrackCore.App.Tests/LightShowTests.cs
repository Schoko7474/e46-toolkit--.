using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using TrackCore.App.Controls;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Core.Lighting;
using TrackCore.Simulator;

namespace TrackCore.App.Tests;

/// <summary>Lichtspiel-Editor („BimmerLights“-Modus) und Suche in der Codierliste.</summary>
public sealed class LightShowTests
{
    private static readonly SimulatorOptions Fast = new() { SimulateWireTiming = false };

    [AvaloniaFact]
    public async Task Lichtspiel_laeuft_live_am_3D_Modell_und_laesst_sich_speichern()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        var coding = vm.Coding;
        vm.SelectedPage = coding;
        Ui.Pump();
        var view = Ui.FindView<CodingView>(window);
        await Ui.WaitUntilAsync(() => coding.Snapshot is not null, TimeSpan.FromSeconds(10), "Simulator läuft");

        var card = view.FindControl<Border>("LightShowCard")!;
        Assert.True(card.IsVisible);
        var show = coding.LightShow;
        Assert.Equal(LightShow.Channels.Count, show.Steps[0].Cells.Count);
        var viewport = view.FindControl<CarViewport>("Vehicle3D")!;

        // Vorlage wählen, Kombi-Ansicht aktiv → Abspielen schaltet auf das 3D-Fahrzeug.
        coding.TogglePreviewCommand.Execute(null);
        Assert.True(coding.PreviewCluster);
        var preset = show.Presets.Single(p => p.Name == "Wechselblinken");
        show.ApplyPresetCommand.Execute(preset);
        Assert.Equal(preset.Steps.Count, show.Steps.Count);
        Assert.Equal(preset.Steps, show.Current.Steps);
        show.StepMs = 100;
        show.TogglePlayCommand.Execute(null);
        Ui.Pump();
        Assert.True(show.IsPlaying);
        Assert.Equal("Stopp", show.PlayText);
        Assert.False(coding.PreviewCluster);
        Assert.True(viewport.IsVisible);
        Assert.NotNull(viewport.LightsOverride);

        // Takt läuft: linker und rechter Blinker wechseln sich ab.
        await Ui.WaitUntilAsync(() => viewport.LightsOverride is { IndicatorLeft: true, IndicatorRight: false }, TimeSpan.FromSeconds(10), "Blinker links");
        await Ui.WaitUntilAsync(() => viewport.LightsOverride is { IndicatorLeft: false, IndicatorRight: true }, TimeSpan.FromSeconds(10), "Blinker rechts");
        Assert.Contains(show.Steps, s => s.IsCurrent);
        card.BringIntoView();
        viewport.RenderNow(0.5);
        Ui.Pump();
        Ui.Screenshot(window, "13_lichtspiel.png");

        // Stopp: Vorschau zeigt wieder die normale Fahrzeugbeleuchtung.
        show.TogglePlayCommand.Execute(null);
        Ui.Pump();
        Assert.False(show.IsPlaying);
        Assert.Null(viewport.LightsOverride);
        Assert.DoesNotContain(show.Steps, s => s.IsCurrent);

        // Eigenes Muster: Zelle anklicken → Schritt wird am Modell gezeigt.
        show.ClearCommand.Execute(null);
        var fog = show.Steps[2].Cells.Single(c => c.Channel.Channel == LightChannels.Fog);
        fog.IsOn = true;
        Ui.Pump();
        Assert.Equal(LightChannels.Fog, show.Steps[2].Value);
        Assert.Equal(LightChannels.Fog, show.Current.Steps[2]);
        Assert.True(viewport.LightsOverride is { Fog: true, LowBeamLeft: false });
        show.AddStepCommand.Execute(null);
        Assert.Equal(preset.Steps.Count + 1, show.Steps.Count);
        Assert.Equal("9 Schritte", show.StepCountText);

        // Speichern und wieder laden.
        show.Name = "Track Day";
        show.SaveCommand.Execute(null);
        Assert.Contains("Track Day", show.SavedShows);
        Assert.True(File.Exists(Path.Combine(show.Folder, "Track Day.json")), show.Message);
        show.ApplyPresetCommand.Execute(show.Presets[0]);
        show.SelectedSaved = "Track Day";
        show.LoadSavedCommand.Execute(null);
        Assert.Equal("Track Day", show.Name);
        Assert.Equal(9, show.Steps.Count);
        Assert.Equal(LightChannels.Fog, show.Steps[2].Value);
        Assert.Equal(100, show.Current.StepMs);

        // Seite verlassen stoppt das Lichtspiel.
        show.Play();
        vm.SelectedPage = vm.Faults;
        Ui.Pump();
        Assert.False(show.IsPlaying);
    }

    [AvaloniaFact]
    public async Task Led_Schalter_im_LSZ_stoppen_das_Flackern_und_gelten_fuer_NCS_Expert()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        var coding = vm.Coding;
        vm.SelectedPage = coding;
        Ui.Pump();
        var view = Ui.FindView<CodingView>(window);
        await Ui.WaitUntilAsync(() => coding.HasImage && !coding.IsBusy, TimeSpan.FromSeconds(5), "Codierung gelesen");

        view.FindControl<ToggleSwitch>("LedRetrofitSwitch")!.IsChecked = true;
        view.FindControl<ToggleSwitch>("ReverseGearSwitch")!.IsChecked = true;
        await Ui.WaitUntilAsync(() => coding.Snapshot is { ReverseLight: false }, TimeSpan.FromSeconds(3), "Rückfahrlicht setzt aus");
        await Ui.WaitUntilAsync(() => coding.Snapshot is { ReverseLight: true }, TimeSpan.FromSeconds(3), "Rückfahrlicht an");

        const string trace = "KALTUEBERWACHUNG_SL\n\taktiv\nWARMUEBERWACHUNG_SL\n\taktiv\n";
        Assert.False(coding.ReadyForNcsTrace());

        // Suche nach dem Namen aus NCS Expert, ein Klick je Schalter, dann schreiben.
        coding.Filter = "UEBERWACHUNG_RFS";
        var reverse = coding.Ecus.SelectMany(e => e.Parameters).Where(p => p.IsVisible).ToList();
        Assert.Equal(["Kaltüberwachung Rückfahrscheinwerfer", "Warmüberwachung Rückfahrscheinwerfer"], reverse.Select(p => p.Name));
        reverse.ForEach(p => p.Desired = false);
        view.FindControl<Expander>("NcsBox")!.IsExpanded = true;
        Ui.Pump();
        view.FindControl<CarViewport>("Vehicle3D")!.RenderNow(0.5);
        Ui.Screenshot(window, "28a_led_schalter.png");
        await coding.WriteCommand.ExecuteAsync(null);
        Assert.StartsWith("Codiert und geprüft.", coding.Message, StringComparison.Ordinal);
        for (var i = 0; i < 20; i++)
        {
            await Ui.WaitAsync(TimeSpan.FromMilliseconds(50));
            Assert.True(coding.Snapshot is { ReverseLight: true });
        }

        // Auszug vom eigenen Auto: Steht der Eintrag nicht drin, bleibt die Datei unverändert.
        Assert.True(coding.ReadyForNcsTrace());
        Assert.Null(coding.ApplyToNcsTrace(trace));
        Assert.Contains("Dein LSZ hat keinen Eintrag für: Kaltüberwachung Rückfahrscheinwerfer", coding.NcsMessage, StringComparison.Ordinal);
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
        coding.Filter = string.Empty;
        coding.Ecus.SelectMany(e => e.Parameters).Single(p => p.Parameter.Id == "KALTUEBERWACHUNG_SL").Desired = false;
        Assert.Equal(trace.Replace("ACHUNG_SL\n\taktiv\nWARM", "ACHUNG_SL\n\tnicht_aktiv\nWARM", StringComparison.Ordinal), coding.ApplyToNcsTrace(trace));
    }

    [AvaloniaFact]
    public async Task Codierliste_ist_gruppiert_und_durchsuchbar()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.Connection.ConnectCommand.ExecuteAsync(null);
        var coding = vm.Coding;
        vm.SelectedPage = coding;
        Ui.Pump();
        Ui.FindView<CodingView>(window);
        await Ui.WaitUntilAsync(() => coding.HasImage && !coding.IsBusy, TimeSpan.FromSeconds(5), "Codierung gelesen");

        Assert.Equal(["GM5", "LSZ", "KOMBI", "IHKA", "PDC"], coding.Ecus.Select(e => e.Ecu.Id));
        Assert.True(coding.ParameterCount >= 40);
        Assert.Contains(coding.Ecus.Single(e => e.Ecu.Id == "GM5").Categories, c => c.Name == "Zentralverriegelung");
        Assert.Equal($"{coding.ParameterCount} Funktionen in 5 Steuergeräten", coding.FilterResult);

        coding.Filter = "heimleuchten";
        var visible = coding.Ecus.SelectMany(e => e.Parameters).Where(p => p.IsVisible).ToList();
        var home = Assert.Single(visible);
        Assert.Equal("LSZ", home.Parameter.EcuId);
        Assert.Equal($"1 von {coding.ParameterCount} Funktionen", coding.FilterResult);
        Assert.False(coding.Ecus.Single(e => e.Ecu.Id == "GM5").IsVisible);

        coding.Filter = "xyz-gibt-es-nicht";
        Assert.Equal("Keine Funktion passt zur Suche.", coding.FilterResult);
        coding.Filter = string.Empty;
        Assert.All(coding.Ecus, e => Assert.True(e.IsVisible));

        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }
}
