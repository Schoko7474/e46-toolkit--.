using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TrackCore.App.Services;

namespace TrackCore.App.Tests;

/// <summary>Update-Knopf: suchen, laden, prüfen, austauschen. Den Neustart der fertigen EXE prüft die Windows-CI.</summary>
public sealed class UpdateTests : IDisposable
{
    private readonly string _pc = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "trackcore-app-tests", Guid.NewGuid().ToString("N"))).FullName;

    public UpdateTests() => AppFolders.LocalOverride = Path.Combine(_pc, "Lokal");

    private string Program => Path.Combine(_pc, "Programm", "TrackCore.exe");

    private static string UpdateFolder => Path.Combine(AppFolders.Local, "Update");

    public void Dispose() => AppFolders.LocalOverride = null;

    [AvaloniaFact]
    public async Task Ein_Klick_laedt_die_neue_Version_und_startet_neu()
    {
        var github = new FakeGitHub("v99.1.0", Package("neue Version"));
        var (window, vm) = Ui.OpenMainWindow();
        vm.Update.Updater = new AppUpdater(github, Installed("alte Version"));
        string? started = null;
        var during = string.Empty;
        vm.Update.Restart = (_, program) => (started, during) = (File.ReadAllText(program), vm.Update.Text);
        var button = window.FindControl<Button>("UpdateButton")!;
        Assert.Equal("Nach Updates suchen", window.FindControl<TextBlock>("UpdateText")!.Text);
        Ui.Screenshot(window, "01a_update_knopf.png");

        // Kleinstes Fenster: Der Knopf und die Abzeichen daneben bleiben ganz sichtbar.
        window.Width = window.MinWidth;
        Ui.Screenshot(window, "01b_update_knopf_schmal.png");
        foreach (var control in new Control[] { button, window.FindControl<Border>("ModeBadge")! })
        {
            var corner = control.TranslatePoint(new Point(control.Bounds.Width, 0), window)!.Value;
            Assert.True(corner.X <= window.MinWidth, $"{control.Name} endet bei {corner.X:0}");
        }

        await vm.Update.UpdateCommand.ExecuteAsync(null);
        Ui.Pump();
        Assert.Equal("neue Version", started);
        Assert.StartsWith("Version 99.1.0 wird geladen.", vm.Notice, StringComparison.Ordinal);
        Assert.Equal("Update lädt … 100 %", during);
        Assert.Equal("Nach Updates suchen", vm.Update.Text);
        Assert.Equal("alte Version", await File.ReadAllTextAsync(Program, TestContext.Current.CancellationToken));

        // Der Punkt am Ende des Repository-Namens bleibt in der Adresse, und GitHub verlangt einen Absender.
        Assert.Equal("https://api.github.com/repos/Schoko7474/e46-toolkit--./releases/latest", github.Requests[0].RequestUri!.AbsoluteUri);
        Assert.Equal("TrackCore", github.Requests[0].Headers.UserAgent.ToString());
    }

    [AvaloniaFact]
    public async Task Was_nicht_geht_steht_verstaendlich_in_der_Hinweisleiste()
    {
        var (_, vm) = Ui.OpenMainWindow();
        vm.Update.Restart = (_, _) => Assert.Fail("Neustart trotz Hindernis");
        async Task<string?> Click(AppUpdater updater)
        {
            vm.Notice = null;
            vm.Update.Updater = updater;
            await vm.Update.UpdateCommand.ExecuteAsync(null);
            Assert.Equal("Nach Updates suchen", vm.Update.Text);
            return vm.Notice;
        }

        var program = Installed("alte Version");
        var package = Package("neue Version");
        Assert.StartsWith("Diese Kopie läuft aus dem Quellcode", await Click(new AppUpdater()), StringComparison.Ordinal);
        Assert.StartsWith("Du hast die neueste Version", await Click(new AppUpdater(new FakeGitHub($"v{AppUpdater.Current}", package), program)), StringComparison.Ordinal);
        Assert.StartsWith("Du hast die neueste Version", await Click(new AppUpdater(new FakeGitHub("v0.1.0", package), program)), StringComparison.Ordinal);
        Assert.Contains("noch nicht vollständig", await Click(new AppUpdater(new FakeGitHub("v99.0.0", package) { Asset = "Quelltext.zip" }, program)), StringComparison.Ordinal);
        Assert.Contains("unerwartet geantwortet", await Click(new AppUpdater(new FakeGitHub("aktuell", package), program)), StringComparison.Ordinal);
        Assert.Contains("Prüfsumme passt nicht", await Click(new AppUpdater(new FakeGitHub("v99.0.0", package) { Digest = "sha256:00" }, program)), StringComparison.Ordinal);
        Assert.Contains("Im Paket fehlt TrackCore.exe", await Click(new AppUpdater(new FakeGitHub("v99.0.0", Package("x", "Anderes.exe")), program)), StringComparison.Ordinal);
        Assert.Contains("in einer Stunde", await Click(new AppUpdater(new FakeGitHub(HttpStatusCode.Forbidden), program)), StringComparison.Ordinal);
        Assert.Contains("keine Version", await Click(new AppUpdater(new FakeGitHub(HttpStatusCode.NotFound), program)), StringComparison.Ordinal);
        Assert.Contains("Fehler 502", await Click(new AppUpdater(new FakeGitHub(HttpStatusCode.BadGateway), program)), StringComparison.Ordinal);
        Assert.Contains("im Internet?", await Click(new AppUpdater(new FakeGitHub(null), program)), StringComparison.Ordinal);
        Assert.Equal("alte Version", await File.ReadAllTextAsync(program, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Austausch_ersetzt_die_EXE_und_der_naechste_Start_raeumt_auf()
    {
        Installed("alte Version");
        Directory.CreateDirectory(UpdateFolder);
        var fresh = Path.Combine(UpdateFolder, "TrackCore.exe");
        File.WriteAllText(fresh, "neue Version");

        AppUpdater.Replace(fresh, Program);
        Assert.Equal("neue Version", File.ReadAllText(Program));
        Assert.Equal("alte Version", File.ReadAllText(Program + ".alt"));

        AppUpdater.CleanUp(Program);
        Assert.False(Directory.Exists(UpdateFolder));
        Assert.Equal([Program], Directory.GetFiles(Path.GetDirectoryName(Program)!));
    }

    [Fact]
    public void Hinweis_nach_dem_Neustart()
    {
        Assert.StartsWith($"TrackCore ist jetzt auf Version {AppUpdater.Current}", AppUpdater.StartNote(["--aktualisiert"]), StringComparison.Ordinal);
        Assert.StartsWith("Das Update ließ sich nicht einspielen", AppUpdater.StartNote(["--update-fehlgeschlagen"]), StringComparison.Ordinal);
        Assert.Null(AppUpdater.StartNote([]));
        Assert.Null(AppUpdater.StartNote(null));
    }

    private string Installed(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Program)!);
        File.WriteAllText(Program, content);
        return Program;
    }

    private static byte[] Package(string content, string file = "TrackCore.exe")
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(archive.CreateEntry(file).Open()))
        {
            writer.Write(content);
        }

        return stream.ToArray();
    }

    /// <summary>Antwortet wie GitHub: ein Release mit einem Paket, oder ein Fehler (null = keine Verbindung).</summary>
    private sealed class FakeGitHub : HttpMessageHandler
    {
        private readonly HttpStatusCode? _status;
        private readonly string _tag;
        private readonly byte[] _package;

        public FakeGitHub(string tag, byte[] package) => (_status, _tag, _package) = (HttpStatusCode.OK, tag, package);

        public FakeGitHub(HttpStatusCode? error) => (_status, _tag, _package) = (error, string.Empty, []);

        public string Asset { get; init; } = AppUpdater.PackageName;

        public string? Digest { get; init; }

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (_status is not { } status)
            {
                throw new HttpRequestException("Kein Netz");
            }

            // Wie im Netz: Die Antwort kommt erst, wenn die Oberfläche längst wieder bedienbar ist.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            var digest = Digest ?? $"sha256:{Convert.ToHexString(SHA256.HashData(_package)).ToLowerInvariant()}";
            HttpContent content = request.RequestUri!.Host == "download.test"
                ? new ByteArrayContent(_package)
                : new StringContent($$"""{"tag_name":"{{_tag}}","assets":[{"name":"{{Asset}}","size":{{_package.Length}},"digest":"{{digest}}","browser_download_url":"https://download.test/paket.zip"}]}""", Encoding.UTF8, "application/json");
            return new HttpResponseMessage(status) { Content = content };
        }
    }
}
