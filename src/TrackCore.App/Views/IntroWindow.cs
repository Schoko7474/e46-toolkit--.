using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using TrackCore.App.Rendering;
using TrackCore.App.Services;

namespace TrackCore.App.Views;

/// <summary>
/// Start-Intro vor dem Hauptfenster: rund zweieinhalb Sekunden Blitz, Donner und Logo. Avalonia zeichnet es im
/// Render-Thread; so läuft es flüssig weiter, während der UI-Thread das Hauptfenster aufbaut.
/// </summary>
internal sealed class IntroWindow : Window
{
    /// <summary>Danach blendet das Intro aus. Braucht das Hauptfenster länger, bleibt das Logo stehen.</summary>
    internal static readonly TimeSpan Length = TimeSpan.FromSeconds(2.1);

    private static readonly TimeSpan FadeOut = TimeSpan.FromSeconds(0.25);

    public IntroWindow()
    {
        Title = Branding.Name;
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        TransparencyBackgroundFallback = this.FindResource("BgBrush") as IBrush ?? Brushes.Black;

        // Der Platz des Hauptfensters samt Titelleiste, damit beim Übergang nichts springt.
        (Width, Height) = (MainWindow.DefaultSize.Width, MainWindow.DefaultSize.Height + 31);
        WindowState = MainWindow.StartState(Screens);
    }

    /// <summary>
    /// Spielt das Intro ab. Währenddessen baut <paramref name="create"/> das nächste Fenster auf; es öffnet sich hinter
    /// dem Intro, das dann ausblendet. Gelingt das Intro nicht, öffnet sich das Fenster sofort.
    /// </summary>
    public async Task PlayAsync(Func<Window> create)
    {
        CompositionCustomVisual? picture = null;
        try
        {
            var sound = StartSound.Prepare();
            var scene = new IntroScene(ClientSize, RenderScaling, this);
            picture = ElementComposition.GetElementVisual(this)!.Compositor.CreateCustomVisual(new Player(scene, sound));
            picture.Size = new Vector(ClientSize.Width, ClientSize.Height);
            ElementComposition.SetElementChildVisual(this, picture);
            picture.SendHandlerMessage(Player.Start);
        }
        catch (Exception ex)
        {
            // Das Intro ist nur Zierde und darf den Start nie verhindern.
            AppLog.Error("Start-Intro", ex);
        }

        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background); // zuerst das erste Bild abschicken
        var clock = Stopwatch.StartNew();
        var clockStart = Stopwatch.GetTimestamp();
        Task UntilAsync(TimeSpan time) =>
            picture is not null && time - clock.Elapsed is { Ticks: > 0 } rest ? Task.Delay(rest) : Task.CompletedTask;

        var window = create();
        var built = clock.Elapsed.TotalMilliseconds;
        await UntilAsync(TimeSpan.FromSeconds(IntroScene.Settled)); // Dann steht das Bild still, und der Ruckler beim Öffnen fällt nicht auf.
        Topmost = IsActive; // verdeckt das neue Fenster, bis es gezeichnet ist (nicht, wenn gerade ein anderes Programm vorn ist)
        window.Position = Position; // auf demselben Bildschirm
        var showing = Stopwatch.GetTimestamp();
        window.Show();
        var shown = Stopwatch.GetTimestamp();
        try
        {
            await NextFrameAsync(window);
            await NextFrameAsync(window);
            await UntilAsync(Length);
            if (picture is not null)
            {
                picture.SendHandlerMessage(Player.End);
                await Task.Delay(FadeOut);
            }
        }
        finally
        {
            Close();
            var now = Stopwatch.GetTimestamp();
            var f = Player.Frames.ToArray();
            double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;
            var gaps = f.Zip(f.Skip(1), (a, b) => (At: Ms(f[0], b), Gap: Ms(a, b))).ToArray();
            var process = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
            var c = System.Globalization.CultureInfo.InvariantCulture;
            AppLog.Info(string.Create(c, $"Messung: erstes Bild {process - Ms(f[0], now):0} ms nach Prozessstart; ab dem ersten Bild: UI-Uhr {Ms(f[0], clockStart):0} ms, Fenster gebaut {Ms(f[0], clockStart) + built:0} ms, öffnen {Ms(f[0], showing):0}-{Ms(f[0], shown):0} ms, Ausblenden {Ms(f[0], Player.EndAt):0} ms, Schluss {Ms(f[0], now):0} ms; {f.Length} Bilder, Lücken über 40 ms: {string.Join(", ", gaps.Where(g => g.Gap > 40).Select(g => $"{g.Gap:0}@{g.At:0}"))}"));
        }
    }

    /// <summary>Wartet, bis das Fenster gezeichnet ist, höchstens drei Sekunden: Das Intro darf nie stehen bleiben.</summary>
    private static Task NextFrameAsync(TopLevel window)
    {
        var frame = new TaskCompletionSource();
        window.RequestAnimationFrame(_ => frame.SetResult());
        return Task.WhenAny(frame.Task, Task.Delay(TimeSpan.FromSeconds(3)));
    }

    /// <summary>Läuft im Render-Thread. Die Uhr beginnt mit dem ersten Bild, im selben Moment startet der Ton.</summary>
    private sealed class Player(IntroScene scene, Action playSound) : CompositionCustomVisualHandler
    {
        public static readonly object Start = new();
        public static readonly object End = new();

        private readonly Stopwatch _clock = new(); // CompositionNow geht beim ersten Bild rund 0,1 s nach, der Blitz käme vor dem Knall
        private TimeSpan? _end;
        public static readonly List<long> Frames = [];
        public static long EndAt;

        public override void OnMessage(object message)
        {
            if (message == End)
            {
                _end = _clock.Elapsed;
                EndAt = Stopwatch.GetTimestamp();
            }

            RegisterForNextAnimationFrameUpdate();
        }

        public override void OnAnimationFrameUpdate()
        {
            Invalidate();
            RegisterForNextAnimationFrameUpdate();
        }

        public override void OnRender(ImmediateDrawingContext drawingContext)
        {
            Frames.Add(Stopwatch.GetTimestamp());
            if (!_clock.IsRunning)
            {
                _clock.Start();
                playSound();
            }

            var now = _clock.Elapsed;
            var opacity = _end is { } end ? 1 - ((now - end) / FadeOut) : 1;
            if (opacity > 0)
            {
                using (drawingContext.PushOpacity(opacity, new Rect(new Size(EffectiveSize.X, EffectiveSize.Y))))
                {
                    scene.Draw(drawingContext, now.TotalSeconds);
                }
            }
        }
    }
}
