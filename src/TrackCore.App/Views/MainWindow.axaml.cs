using Avalonia;
using Avalonia.Controls;

namespace TrackCore.App.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        if (Screens.Primary is { } screen && !Fits(new Size(Width, Height), screen.WorkingArea.Size, screen.Scaling))
        {
            // Notebook oder hohe Skalierung: Sonst lägen Titelleiste und Ränder außerhalb des Bildschirms.
            WindowState = WindowState.Maximized;
        }
    }

    /// <summary>Passt das Fenster samt Titelleiste (rund 40 Einheiten) auf den freien Teil des Bildschirms?</summary>
    internal static bool Fits(Size window, PixelSize workingArea, double scaling) =>
        window.Width * scaling <= workingArea.Width && (window.Height + 40) * scaling <= workingArea.Height;
}
