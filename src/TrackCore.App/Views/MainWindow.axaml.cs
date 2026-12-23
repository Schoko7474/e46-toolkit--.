using Avalonia;
using Avalonia.Controls;

namespace TrackCore.App.Views;

public sealed partial class MainWindow : Window
{
    /// <summary>Größe beim Start, ohne Titelleiste.</summary>
    internal static readonly Size DefaultSize = new(1440, 920);

    public MainWindow()
    {
        InitializeComponent();
        (Width, Height) = DefaultSize;
        WindowState = StartState(Screens);
    }

    /// <summary>Notebook oder hohe Skalierung: maximiert, sonst lägen Titelleiste und Ränder außerhalb des Bildschirms.</summary>
    internal static WindowState StartState(Screens screens) =>
        screens.Primary is { } screen && !Fits(DefaultSize, screen.WorkingArea.Size, screen.Scaling) ? WindowState.Maximized : WindowState.Normal;

    /// <summary>Passt das Fenster samt Titelleiste (rund 40 Einheiten) auf den freien Teil des Bildschirms?</summary>
    internal static bool Fits(Size window, PixelSize workingArea, double scaling) =>
        window.Width * scaling <= workingArea.Width && (window.Height + 40) * scaling <= workingArea.Height;
}
