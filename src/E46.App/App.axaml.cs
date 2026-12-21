using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using E46.App.Rendering;
using E46.App.Services;
using E46.App.ViewModels;
using E46.App.Views;

namespace E46.App;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        ModelImporter.DecodeImage = TextureDecoder.Decode;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var viewModel = new MainWindowViewModel();
            _ = viewModel.State.CarModels.LoadSavedAsync();
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            desktop.ShutdownRequested += async (_, _) => await viewModel.State.DisconnectAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
