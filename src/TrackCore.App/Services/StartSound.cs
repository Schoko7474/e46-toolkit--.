using System.Runtime.InteropServices;

namespace TrackCore.App.Services;

/// <summary>Blitz und Donner zum Start-Intro. start.wav steckt im Programm und entsteht mit tools/make_sound.py.</summary>
internal static class StartSound
{
    public const string Resource = "start.wav";

    private static string MutedFile => Path.Combine(AppFolders.Get(AppFolders.Settings), "start-sound-aus.txt");

    /// <summary>Schalter in den Einstellungen. Solange der Merker im Ordner „Einstellungen“ liegt, bleibt der Start stumm.</summary>
    public static bool Enabled
    {
        get => !File.Exists(MutedFile);
        set
        {
            try
            {
                if (value)
                {
                    File.Delete(MutedFile);
                }
                else
                {
                    File.WriteAllText(MutedFile, "Der Start-Sound ist in den Einstellungen von TrackCore ausgeschaltet.");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Error("Start-Sound umschalten", ex);
            }
        }
    }

    /// <summary>Lädt den Ton. Die zurückgegebene Aktion startet ihn; sie wartet nicht und darf aus jedem Thread kommen.</summary>
    public static Action Prepare()
    {
        if (!OperatingSystem.IsWindows() || !Enabled)
        {
            return () => { };
        }

        var start = new ManualResetEventSlim();
        new Thread(() => Play(start)) { IsBackground = true, Name = "Start-Sound" }.Start();
        return start.Set;
    }

    private static void Play(ManualResetEventSlim start)
    {
        try
        {
            using var stream = typeof(StartSound).Assembly.GetManifestResourceStream(Resource)!;
            var sound = new byte[stream.Length];
            stream.ReadExactly(sound);
            var outputs = waveOutGetNumDevs(); // lädt nebenbei die Audiotreiber, sonst käme der Knall zu spät
            start.Wait();

            const uint memory = 0x4, noDefault = 0x2;
            if (outputs == 0 || !PlaySoundW(sound, 0, memory | noDefault))
            {
                AppLog.Info($"Start-Sound nicht abgespielt ({outputs} Audiogeräte)");
            }
        }
        catch (Exception ex)
        {
            // Ein Fehler in diesem Thread würde sonst die ganze App beenden.
            AppLog.Error("Start-Sound", ex);
        }
    }

    [DllImport("winmm.dll", ExactSpelling = true)]
    private static extern uint waveOutGetNumDevs();

    [DllImport("winmm.dll", ExactSpelling = true)]
    private static extern bool PlaySoundW(byte[] sound, nint module, uint flags);
}
