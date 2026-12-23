using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.SceneGraph;
using TrackCore.App.Rendering;
using TrackCore.App.Services;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;

namespace TrackCore.App.Tests;

/// <summary>Start-Intro: Blitz, Lichtblitz, Logo und Name, dazu der Ton und der Übergang zum Hauptfenster.</summary>
public sealed class IntroTests
{
    private const int Width = 1440;
    private const int Height = 951;

    public IntroTests() =>
        AppFolders.RootOverride = Path.Combine(Path.GetTempPath(), "trackcore-app-tests", Guid.NewGuid().ToString("N"));

    [AvaloniaFact]
    public void Der_Blitz_kommt_von_oben_blendet_kurz_auf_und_hinterlaesst_Logo_und_Name()
    {
        var scene = new IntroScene(new Size(Width, Height), 1, Application.Current!);
        var top = new PixelRect(0, 0, Width, Height / 4);
        var bottom = new PixelRect(0, Height * 3 / 4, Width, Height / 4);
        var name = new PixelRect(500, 610, 440, 90);
        var tagline = new PixelRect(440, 705, 560, 40);

        Color[] Draw(double time, PixelRect area) => Pixels(Render(scene, time), area);

        // Dunkel, dann schießt der Blitz herab: Oben ist er schon hell, unten noch nicht zu sehen.
        Assert.InRange(Draw(0.25, new PixelRect(0, 0, Width, Height)).Average(Light), 0, 12);
        Assert.InRange(Draw(IntroScene.Strike - 0.05, top).Max(Light), 180, 255);
        Assert.InRange(Draw(IntroScene.Strike - 0.05, bottom).Max(Light), 0, 12);

        // Ein einziger Lichtblitz: hell im Einschlag, eine Zehntelsekunde später vorbei.
        Assert.InRange(Draw(IntroScene.Strike, top).Average(Light), 190, 255);
        Assert.InRange(Draw(IntroScene.Strike + 0.1, top).Average(Light), 0, 110);

        // Der Name erscheint erst nach dem Logo; am Ende steht beides auf dem Hintergrund des Hauptfensters.
        Assert.InRange(Draw(IntroScene.Strike + 0.3, name).Max(Light), 0, 215);
        Assert.InRange(Draw(IntroScene.Settled, name).Count(c => Light(c) > 220), 2_000, 20_000);
        Assert.InRange(Draw(IntroScene.Settled, tagline).Count(c => c.B > 200 && c.R < 90), 300, 5_000);
        Assert.InRange(Draw(IntroScene.Settled, new PixelRect(640, 280, 160, 240)).Count(c => c.B > 200 && c.R < 110), 4_000, 40_000);
        Assert.All(Draw(IntroScene.Settled, new PixelRect(0, 0, 40, 40)), c => Assert.Equal(Color.Parse("#121820"), c));

        Render(scene, IntroScene.Strike + 0.2).Save(Path.Combine(Ui.ScreenshotDir, "00_start_blitz.png"), new PngBitmapEncoderOptions());
        Render(scene, IntroScene.Settled).Save(Path.Combine(Ui.ScreenshotDir, "00_start_logo.png"), new PngBitmapEncoderOptions());
    }

    [Fact]
    public void Der_Donner_sitzt_auf_dem_Einschlag()
    {
        using var stream = typeof(IntroScene).Assembly.GetManifestResourceStream(StartSound.Resource)!;
        var file = new byte[stream.Length];
        stream.ReadExactly(file);
        int Number(int at, int bytes) => bytes == 2 ? BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(at)) : BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at));

        // Windows spielt aus dem Speicher nur einfache PCM-Dateien: 44 Byte Kopf, dann 16-Bit-Werte in Stereo.
        Assert.Equal("RIFF", Encoding.ASCII.GetString(file, 0, 4));
        Assert.Equal("data", Encoding.ASCII.GetString(file, 36, 4));
        Assert.Equal((1, 2, 44100, 16), (Number(20, 2), Number(22, 2), Number(24, 4), Number(34, 2)));
        var samples = MemoryMarshal.Cast<byte, short>(file.AsSpan(44)).ToArray();
        Assert.InRange(samples.Length / 2 / 44100.0, 2.5, 3.5);
        Assert.InRange(samples.Max(s => Math.Abs((int)s)), 28_000, 32_000);

        // Bis der Ton am Lautsprecher ankommt, vergehen rund 0,05 s; so viel früher liegt der Knall in der Datei.
        var strike = Array.FindIndex(samples, s => Math.Abs((int)s) > 13_000) / 2 / 44100.0;
        Assert.InRange(strike, IntroScene.Strike - 0.06, IntroScene.Strike - 0.04);
    }

    [AvaloniaFact]
    public async Task Nach_dem_Intro_oeffnet_sich_das_Hauptfenster()
    {
        // Schon fertig, denn hier zeichnet derselbe Thread, der es sonst während des Intros aufbaut.
        var main = new MainWindow { DataContext = new MainWindowViewModel(new AppState()) };
        var intro = new IntroWindow();
        intro.Show();
        var play = intro.PlayAsync(() => main);
        var clock = Stopwatch.StartNew();
        (TimeSpan Time, bool Covered)? opened = null;
        main.Opened += (_, _) => opened = (clock.Elapsed, intro.IsVisible);

        await Ui.WaitUntilAsync(() => clock.Elapsed.TotalSeconds > IntroScene.Settled && ShowsLogo(intro), TimeSpan.FromSeconds(15), "Logo steht");
        await Ui.WaitUntilAsync(() => play.IsCompleted, TimeSpan.FromSeconds(15), "Intro blendet aus");
        await play;
        Assert.True(clock.Elapsed >= IntroWindow.Length, $"Intro zu kurz: {clock.Elapsed}");
        Assert.True(opened!.Value.Time.TotalSeconds >= IntroScene.Settled, $"Hauptfenster zu früh: {opened}");
        Assert.True(opened.Value.Covered, "Das Intro deckt das Hauptfenster ab, bis es gezeichnet ist.");
        Assert.False(intro.IsVisible);
        Assert.True(main.IsVisible);
        main.Close();
    }

    private static bool ShowsLogo(Window intro)
    {
        using var frame = intro.CaptureRenderedFrame()!;
        return Pixels(frame, new PixelRect(PixelPoint.Origin, frame.PixelSize)).Count(c => Light(c) > 220) is >= 2_000 and <= 40_000;
    }

    [AvaloniaFact]
    public async Task Ein_Fehler_beim_Laden_wird_gemeldet_statt_mit_dem_Intro_zu_verschwinden()
    {
        var intro = new IntroWindow();
        intro.Show();
        var play = intro.PlayAsync(() => throw new InvalidOperationException("Testfehler"));
        await Ui.WaitUntilAsync(() => play.IsCompleted, TimeSpan.FromSeconds(5), "Fehler");
        await Assert.ThrowsAsync<InvalidOperationException>(() => play);
        Assert.True(intro.IsVisible, "Ohne offenes Fenster würde sich die App still beenden, bevor die Meldung erscheint.");
        intro.Close();
    }

    [AvaloniaFact]
    public void Schalter_in_den_Einstellungen_macht_den_Start_stumm()
    {
        var (window, viewModel) = Ui.OpenMainWindow();
        Assert.True(viewModel.StartSoundOn);

        var button = window.FindControl<Button>("SettingsButton")!;
        Assert.Equal("Einstellungen", AutomationProperties.GetName(button));
        button.Flyout!.ShowAt(button);
        Ui.Screenshot(window, "22_einstellungen.png");
        var toggle = window.FindControl<ToggleSwitch>("StartSoundSwitch")!;
        Assert.True(toggle.IsChecked);

        toggle.IsChecked = false;
        Assert.False(StartSound.Enabled);
        window.Close();

        // Die Wahl gilt auch nach dem Neustart.
        Assert.False(new MainWindowViewModel(new AppState()).StartSoundOn);
        StartSound.Enabled = true;
        Assert.True(viewModel.StartSoundOn);
    }

    private static double Light(Color c) => (0.2126 * c.R) + (0.7152 * c.G) + (0.0722 * c.B);

    private static RenderTargetBitmap Render(IntroScene scene, double time)
    {
        var target = new RenderTargetBitmap(new PixelSize(Width, Height), new Vector(96, 96));
        using var context = target.CreateDrawingContext();
        context.Custom(new Frame(scene, time));
        return target;
    }

    private static Color[] Pixels(Bitmap image, PixelRect area)
    {
        var pixels = new uint[area.Width * area.Height];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            image.CopyPixels(area, pin.AddrOfPinnedObject(), pixels.Length * 4, area.Width * 4);
        }
        finally
        {
            pin.Free();
        }

        return image.Format == Avalonia.Platform.PixelFormat.Rgba8888
            ? [.. pixels.Select(p => Color.FromUInt32((p & 0xFF00FF00) | ((p & 0xFF) << 16) | ((p >> 16) & 0xFF)))]
            : [.. pixels.Select(Color.FromUInt32)];
    }

    private sealed class Frame(IntroScene scene, double time) : ICustomDrawOperation
    {
        public Rect Bounds => new(0, 0, Width, Height);

        public void Render(ImmediateDrawingContext context) => scene.Draw(context, time);

        public bool HitTest(Point p) => false;

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Dispose()
        {
        }
    }
}
