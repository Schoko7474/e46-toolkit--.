using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;
using TrackCore.Core.Profiles;
using TrackCore.Core.Transport;
using TrackCore.Core.Vehicles;
using TrackCore.Protocols.Gateway;
using TrackCore.Simulator;
using TrackCore.Transport;

namespace TrackCore.App.Tests;

/// <summary>Hardware-Assistent, Nur-Lesen-Schutz und Raw-Trace mit einem nachgebildeten echten Kabel.</summary>
public sealed class HardwareTests
{
    private static readonly SimulatorOptions Fast = new() { SimulateWireTiming = false };
    private static readonly SerialPortInfo Ftdi16 = new("COM5", "FTDI-Kabel", true, 16);
    private static readonly SerialPortInfo Ftdi1 = Ftdi16 with { LatencyTimerMs = 1 };
    private static readonly SerialPortInfo Onboard = new("COM1", "Serieller Anschluss", false, null);

    [Fact]
    public void Kabelpruefung_unterscheidet_fehlend_falsch_und_ftdi()
    {
        Assert.Equal(SetupState.Open, HardwareAssistant.CheckCable([], null).State);
        var wrong = HardwareAssistant.CheckCable([Ftdi1, Onboard], Onboard);
        Assert.Equal(SetupState.Warning, wrong.State);
        Assert.Contains(wrong.Instructions, i => i.Contains("COM5", StringComparison.Ordinal));
        var ok = HardwareAssistant.CheckCable([Ftdi1, Onboard], Ftdi1);
        Assert.Equal(SetupState.Ok, ok.State);
        Assert.Contains("COM5", ok.Status, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(16, SetupState.Warning)]
    [InlineData(3, SetupState.Warning)]
    [InlineData(2, SetupState.Ok)]
    [InlineData(1, SetupState.Ok)]
    [InlineData(null, SetupState.Warning)]
    public void Latenz_ueber_2_ms_oder_unbekannt_warnt_mit_Anleitung(int? latency, SetupState expected)
    {
        var check = HardwareAssistant.CheckLatency(Ftdi16 with { LatencyTimerMs = latency });
        Assert.Equal(expected, check.State);
        Assert.Equal(expected == SetupState.Warning, check.Instructions.Any(i => i.Contains("Wartezeit (ms)", StringComparison.Ordinal)));
        Assert.Equal(SetupState.Open, HardwareAssistant.CheckLatency(Onboard).State);
    }

    [Fact]
    public void Schalterstellung_folgt_dem_Fahrzeug()
    {
        // K-Line mit Brücke für E36, E39, E46, X3 E83, X5 E53 und die VW-Modelle mit K-Line-Diagnose, sonst D-CAN ohne Brücke.
        foreach (var vehicle in VehicleCatalog.All)
        {
            var status = HardwareAssistant.CheckSwitch(vehicle, false).Status;
            var bridged = vehicle.GenerationId is "e36" or "e39" or "e46" or "e83" or "e53" || vehicle.Generation.Links.Contains(LiveLink.VagKwp1281);
            Assert.Contains(bridged ? "K-Line (Pin 7+8 gebrückt)" : "D-CAN (Pin 7+8 nicht gebrückt)", status, StringComparison.Ordinal);
        }
    }

    [AvaloniaFact]
    public void Assistent_erkennt_das_Kabel_warnt_bei_16_ms_und_wird_fertig()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        var connection = vm.Connection;
        IReadOnlyList<SerialPortInfo> ports = [];
        connection.PortSource = () => ports;
        connection.UseSimulator = false;
        connection.RefreshPorts();
        Ui.Pump();
        Assert.True(connection.ShowAssistant);
        Assert.Equal(SetupState.Open, connection.SetupSteps[0].State);

        // „Automatisch“ sucht auch ohne COM-Port (ENET-Kabel); mit fest gewähltem K+DCAN-Kabel braucht es einen.
        Assert.True(connection.ConnectCommand.CanExecute(null));
        connection.SelectedAdapter = connection.Adapters.Single(a => a.Kind == AdapterKind.KdcanCable);
        Assert.False(connection.ConnectCommand.CanExecute(null));
        connection.SelectedAdapter = connection.Adapters[0];

        // Erst nur ein fremder Anschluss, dann wird das Kabel eingesteckt: Es hat Vorrang.
        ports = [Onboard];
        connection.RefreshPorts();
        Assert.Equal(Onboard, connection.SelectedPort);
        Assert.Equal(SetupState.Warning, connection.SetupSteps[0].State);
        ports = [Ftdi16, Onboard];
        connection.RefreshPorts();
        Assert.Equal(Ftdi16, connection.SelectedPort);
        Assert.Equal(SetupState.Ok, connection.SetupSteps[0].State);
        Assert.Equal(SetupState.Warning, connection.SetupSteps[1].State);
        Assert.Contains("16 ms", connection.SetupSteps[1].Status, StringComparison.Ordinal);
        Assert.True(connection.ConnectCommand.CanExecute(null));
        window.Height = 1500;
        Ui.Pump();
        Ui.Screenshot(window, "19_hardware_assistent.png");

        // Nach dem Umstellen liest der Assistent den neuen Wert, die Auswahl bleibt.
        ports = [Ftdi1, Onboard];
        connection.RefreshPorts();
        Assert.Equal(Ftdi1, connection.SelectedPort);
        Assert.Equal(SetupState.Ok, connection.SetupSteps[1].State);
        connection.SetupSteps[2].IsConfirmed = true;
        connection.SetupSteps[3].IsConfirmed = true;
        Assert.True(connection.SetupComplete, connection.SetupSummary);
    }

    [AvaloniaFact]
    public async Task Fahrzeug_mit_VAG_CAN_warnt_am_KDcan_Kabel_und_nennt_den_passenden_Adapter()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        await vm.SwitchVehicleAsync(VehicleCatalog.Get("golf6-gti-cczb"));
        var connection = vm.Connection;
        connection.PortSource = () => [Ftdi1];
        connection.UseSimulator = false;
        connection.RefreshPorts();
        Ui.Pump();
        Assert.True(connection.ShowAdapterMismatch);
        Assert.Contains("CAN-Adapter", connection.AdapterHint, StringComparison.Ordinal);
        Assert.Equal(SetupState.Warning, connection.SetupSteps[0].State);
        Assert.Contains("Entfällt", connection.SetupSteps[1].Status, StringComparison.Ordinal);
        Assert.Contains("Entfällt", connection.SetupSteps[2].Status, StringComparison.Ordinal);
        Assert.DoesNotContain("DS2", connection.IdentDescription, StringComparison.Ordinal);
        connection.SetupSteps[3].IsConfirmed = true;
        Assert.False(connection.SetupComplete);
        Ui.Pump();
        Ui.Screenshot(window, "20_hardware_golf6.png");

        // CAN-Adapter mit eigenem FTDI-Chip: fest gewählt ist alles in Ordnung.
        connection.SelectedAdapter = connection.Adapters.Single(a => a.Kind == AdapterKind.CanAdapter);
        Assert.False(connection.ShowAdapterMismatch);
        Assert.Equal(SetupState.Ok, connection.SetupSteps[0].State);
        Assert.True(connection.SetupComplete, connection.SetupSummary);
        connection.UseSimulator = true;
        Assert.True(connection.ConnectCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Nur_Lesen_Schutz_sperrt_das_Loeschen_am_echten_Kabel_bis_zur_Bestaetigung()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        CableTransport? cable = null;
        var profile = vm.State.Profile;
        vm.State.TransportFactory = (_, _) => cable = new CableTransport(SimulatedVehicle.Create(profile, Fast));
        vm.State.EnetDiscovery = _ => Task.FromResult<IReadOnlyList<EnetVehicle>>([]);
        var connection = vm.Connection;
        connection.PortSource = () => [Ftdi1];
        connection.UseSimulator = false;
        connection.RefreshPorts();
        Assert.False(connection.SaveTraceCommand.CanExecute(null));
        await connection.ConnectCommand.ExecuteAsync(null);

        // Ein Klick: Das Fahrzeug ist erkannt, die Seiten sind neu aufgebaut, die Verbindung steht.
        Assert.Null(connection.ErrorMessage);
        connection = vm.Connection;
        connection.PortSource = () => [Ftdi1];
        connection.RefreshPorts();
        Assert.True(vm.State.IsLiveVehicle, connection.ErrorMessage);

        // Am echten Fahrzeug startet kein Update: Der Neustart bräche die Verbindung ab.
        await vm.Update.UpdateCommand.ExecuteAsync(null);
        Assert.StartsWith("Trenne zuerst die Verbindung", vm.Notice, StringComparison.Ordinal);
        vm.Notice = null;
        Assert.Equal(profile.Id, vm.State.Profile.Id);
        Assert.True(connection.HasDetection);
        Assert.Equal(VehicleCatalog.Default.SimulatorVin, connection.DetectionVin);
        Assert.True(connection.CanConfirmVehicle);
        Assert.Equal(typeof(ConnectionViewModel), vm.SelectedPage!.GetType());
        Ui.Pump();
        Ui.Screenshot(window, "23_fahrzeug_erkannt.png");
        connection.ConfirmVehicleCommand.Execute(null);
        Assert.False(connection.CanConfirmVehicle);
        Assert.Equal("Bestätigt", connection.DetectionConfidence);
        Assert.True(vm.State.Bus!.SafeRead);
        cable!.Inner.Engine.SetFault(SimFault.GlowPlugCylinder2, true);
        cable.Inner.Engine.Advance(TimeSpan.FromSeconds(30));

        // Lesen geht: Identifikation und Fehlerspeicher.
        await connection.ScanCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => connection.Results.Count == vm.State.Profile.Ecus.Count, TimeSpan.FromSeconds(10), "Suche");
        Assert.Contains(connection.Results.Single(r => r.Id == "DDE").Ident, i => i.Name.StartsWith("Bosch", StringComparison.Ordinal));
        window.Navigate(vm.Scan);
        Ui.Pump();
        await vm.Scan.ScanCommand.ExecuteAsync(null);
        var dde = vm.Scan.Modules.Single(m => m.EcuId == "DDE");
        Assert.True(dde.HasEntries);
        Assert.False(vm.Scan.Simulator.CanTriggerFaults);

        // Der Tacho mit dem virtuellen Fahrpedal steht am echten Fahrzeug nicht im Menü.
        Assert.DoesNotContain(vm.Dashboard, vm.NavGroups.SelectMany(g => g.Pages));

        // Alle Steuergeräte antworten: Schalter und Zündung gelten als geprüft.
        Assert.True(connection.SetupComplete, connection.SetupSummary);

        // Löschen: Die Seite fragt gar nicht erst, und der Bus blockiert auch eine direkte Anfrage mit Freigabe.
        vm.Scan.ClearModuleCommand.Execute(dde);
        Assert.False(vm.Scan.HasPendingConfirmation);
        Assert.Contains("Nur-Lesen-Schutz", vm.Scan.Message, StringComparison.Ordinal);
        var written = cable.Written;
        var ecu = vm.State.Profile.Ecus.Single(e => e.Id == "DDE");
        await Assert.ThrowsAsync<TrackCore.Protocols.RequestBlockedException>(() => vm.State.Bus!.RequestAsync(
            ecu, new byte[] { 0x14, 0xFF, 0x00 }, TestContext.Current.CancellationToken, elevation: TrackCore.Protocols.Bus.RequestPolicy.FaultClear));
        Assert.Equal(1, vm.State.Bus!.Statistics.Blocked);
        Assert.DoesNotContain(cable.Frames.Skip(written), f => f.Contains((byte)0x14) && f.Length > 5);

        // Der Schalter springt zurück, bis die Rückfrage bestätigt ist.
        window.Navigate(connection);
        Ui.Pump();
        var toggle = window.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.Name == "SafeReadToggle");
        Assert.True(toggle.IsChecked);
        toggle.IsChecked = false;
        Ui.Pump();
        Assert.True(vm.State.SafeRead);
        Assert.True(toggle.IsChecked);
        Assert.True(connection.ConfirmSafeReadOff);
        Ui.Screenshot(window, "21_nur_lesen_rueckfrage.png");
        connection.KeepSafeReadCommand.Execute(null);
        Assert.True(vm.State.SafeRead);

        toggle.IsChecked = false;
        Ui.Pump();
        connection.TurnSafeReadOffCommand.Execute(null);
        Ui.Pump();
        Assert.False(toggle.IsChecked);
        Assert.False(vm.State.Bus.SafeRead);
        Assert.Equal("Nur-Lesen-Schutz aus", vm.PolicyText);

        // Jetzt ist Löschen nach der gewohnten Bestätigung möglich, Codieren bleibt gesperrt.
        vm.Scan.ClearModuleCommand.Execute(dde);
        Assert.True(vm.Scan.HasPendingConfirmation);
        vm.Scan.CancelConfirmCommand.Execute(null);
        await Assert.ThrowsAsync<TrackCore.Protocols.RequestBlockedException>(() => vm.State.Bus.RequestAsync(
            vm.State.Profile.Ecus.Single(e => e.Id == "LSZ"), new byte[] { 0x09, 0x00 }, TestContext.Current.CancellationToken, elevation: TrackCore.Protocols.Bus.RequestPolicy.SimulatedCoding));

        // Trace mit Kopf, nach dem Trennen ist der Schutz wieder an und der Trace noch speicherbar.
        await connection.DisconnectCommand.ExecuteAsync(null);
        Assert.True(vm.State.SafeRead);

        // Ohne Verbindung bleibt der Befund des echten Fahrzeugs stehen: Ein neuer Scan läuft nicht heimlich im Simulator.
        await vm.Scan.ScanCommand.ExecuteAsync(null);
        Assert.Contains("getrennt", vm.Scan.Message, StringComparison.Ordinal);
        Assert.False(vm.State.IsConnected);
        Assert.True(dde.HasEntries);
        Assert.True(connection.SaveTraceCommand.CanExecute(null));
        await connection.SaveTraceCommand.ExecuteAsync(null);
        var file = Assert.Single(Directory.GetFiles(Path.Combine(AppFolders.Root, "Traces")));
        Assert.Contains(file, connection.TraceMessage, StringComparison.Ordinal);
        var text = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken);
        Assert.Contains("# Verbindung: echtes Fahrzeug, COM5 (Test)", text, StringComparison.Ordinal);
        Assert.Contains("Latenz-Timer 1 ms", text, StringComparison.Ordinal);
        Assert.Contains("1A 80", text, StringComparison.Ordinal);
        Assert.Contains("vom Benutzer ausgeschaltet", text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Stage_Check_am_echten_Kabel_liest_nur_und_speichert_das_Log()
    {
        var (window, vm) = Ui.OpenMainWindow(Fast);
        CableTransport? cable = null;
        var profile = vm.State.Profile;
        vm.State.TransportFactory = (_, _) => cable = new CableTransport(SimulatedVehicle.Create(profile, Fast));
        vm.State.EnetDiscovery = _ => Task.FromResult<IReadOnlyList<EnetVehicle>>([]);
        var connection = vm.Connection;
        connection.PortSource = () => [Ftdi1];
        connection.UseSimulator = false;
        connection.RefreshPorts();
        await connection.ConnectCommand.ExecuteAsync(null);
        Assert.True(vm.State.IsLiveVehicle, vm.Connection.ErrorMessage);
        Ui.Pump();
        window.Navigate(vm.StageCheck);
        Ui.Pump();
        var page = vm.StageCheck;
        Assert.True(page.ShowLiveStart);
        Assert.False(page.ShowDemoStart || page.ShowConnect);
        Assert.False(page.HasCoverageNote, page.CoverageNote);
        var before = cable!.Written;
        await page.StartCommand.ExecuteAsync(null);
        await Ui.WaitUntilAsync(() => page.Points.Count >= 5, TimeSpan.FromSeconds(20), "Messwerte über das Kabel");
        Assert.All(page.PairTiles, t => Assert.NotEqual("–", t.SetText));
        Assert.NotEqual("–", page.CoolantText);
        await page.StopCommand.ExecuteAsync(null);
        Assert.Equal("Zu wenig Volllast für ein Urteil", page.Headline);
        Assert.Contains("Kein neuer Eintrag", page.FaultNote, StringComparison.Ordinal);
        Assert.StartsWith("stagecheck_fzg_", Path.GetFileName(page.LogPath), StringComparison.Ordinal);
        Assert.Contains("COM5", await File.ReadAllTextAsync(page.ReportPath!, TestContext.Current.CancellationToken), StringComparison.Ordinal);

        // Auf der Leitung: nur Sitzung, Messwerte (2C 10, 21) und Fehlercodes (18, 17), nichts Schreibendes.
        byte[] reading = [0x81, 0x82, 0x3E, 0x10, 0x1A, 0x21, 0x2C, 0x18, 0x17];
        var services = cable.Frames.Skip(before).Select(f => f[(f[0] & 0x3F) == 0 ? 4 : 3]).Distinct().ToList();
        Assert.Contains((byte)0x2C, services);
        Assert.All(services, s => Assert.Contains(s, reading));
        await vm.Connection.DisconnectCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public void Alter_Trace_Ordner_wird_umbenannt()
    {
        AppFolders.RootOverride = Path.Combine(Path.GetTempPath(), "trackcore-app-tests", Guid.NewGuid().ToString("N"));
        var old = Path.Combine(AppFolders.Root, "Mitschnitte");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "trace_alt.txt"), "alt");
        var path = AppFolders.Get(AppFolders.Traces);
        Assert.Equal("Traces", Path.GetFileName(path));
        Assert.Equal("alt", File.ReadAllText(Path.Combine(path, "trace_alt.txt")));

        // Gibt es beide Ordner, bleibt der alte unangetastet.
        Directory.CreateDirectory(old);
        AppFolders.Get(AppFolders.Traces);
        Assert.True(Directory.Exists(old));
    }

    /// <summary>Simulator, der sich als echtes Kabel ausgibt (<see cref="IsSimulated"/> = false).</summary>
    private sealed class CableTransport(VirtualKLineBus inner) : IKLineTransport
    {
        private readonly Lock _gate = new();
        private readonly List<byte[]> _frames = [];

        public VirtualKLineBus Inner { get; } = inner;

        public IReadOnlyList<byte[]> Frames
        {
            get
            {
                lock (_gate)
                {
                    return [.. _frames];
                }
            }
        }

        public int Written => Frames.Count;

        public string Name => "COM5 (Test)";

        public bool IsSimulated => false;

        public bool IsOpen => Inner.IsOpen;

        public LineSettings? CurrentSettings => Inner.CurrentSettings;

        public Task OpenAsync(LineSettings settings, CancellationToken cancellationToken) => Inner.OpenAsync(settings, cancellationToken);

        public Task ConfigureAsync(LineSettings settings, CancellationToken cancellationToken) => Inner.ConfigureAsync(settings, cancellationToken);

        public Task CloseAsync() => Inner.CloseAsync();

        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _frames.Add(data.ToArray());
            }

            return Inner.WriteAsync(data, cancellationToken);
        }

        public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken) => Inner.ReadAsync(buffer, timeout, cancellationToken);

        public Task SendWakeupAsync(TimeSpan low, TimeSpan high, CancellationToken cancellationToken) => Inner.SendWakeupAsync(low, high, cancellationToken);

        public void DiscardInput() => Inner.DiscardInput();

        public ValueTask DisposeAsync() => Inner.DisposeAsync();
    }
}
