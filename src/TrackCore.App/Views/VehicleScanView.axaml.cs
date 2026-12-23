using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using TrackCore.App.Controls;
using TrackCore.App.ViewModels;

namespace TrackCore.App.Views;

public sealed partial class VehicleScanView : UserControl
{
    public VehicleScanView() => InitializeComponent();

    /// <summary>Kachel angeklickt: Der Befehl klappt die Fehler des Steuergeräts auf, danach zum ersten springen.</summary>
    private void OnModuleClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ModuleTileViewModel tile } && DataContext is VehicleScanViewModel page)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (page.Faults.FirstOrDefault(f => f.EcuId == tile.EcuId) is { } fault)
                {
                    FaultList.Reveal(fault);
                }
            });
        }
    }
}
