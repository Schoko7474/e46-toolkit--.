using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using TrackCore.App.ViewModels;
using TrackCore.App.Views;

namespace TrackCore.App;

/// <summary>
/// Ordnet ViewModels ihre Ansicht zu – ohne Reflection. Ansichten werden pro ViewModel
/// wiederverwendet, damit z. B. die Diagramme beim Seitenwechsel ihre Daten behalten.
/// </summary>
public sealed class ViewLocator : IDataTemplate
{
    private readonly ConditionalWeakTable<object, Control> _cache = [];

    public Control? Build(object? param)
    {
        if (param is null)
        {
            return null;
        }

        if (_cache.TryGetValue(param, out var cached))
        {
            return cached;
        }

        Control view = param switch
        {
            ConnectionViewModel => new ConnectionView(),
            DashboardViewModel => new DashboardView(),
            LiveDataViewModel => new LiveDataView(),
            FaultMemoryViewModel => new FaultMemoryView(),
            CodingViewModel => new CodingView(),
            ServiceViewModel => new ServiceView(),
            DynoViewModel => new DynoView(),
            PerformanceViewModel => new PerformanceView(),
            TraceViewModel => new TraceView(),
            EcuFileViewModel => new EcuFileView(),
            StageCheckViewModel => new StageCheckView(),
            VehicleScanViewModel => new VehicleScanView(),
            GuideViewModel => new GuideView(),
            ActuatorViewModel => new ActuatorView(),
            LogViewerViewModel => new LogViewerView(),
            TuningLockedViewModel => new TuningLockedView(),
            _ => new TextBlock { Text = "Keine Ansicht für " + param.GetType().Name },
        };
        _cache.AddOrUpdate(param, view);
        return view;
    }

    public bool Match(object? data) => data is PageViewModel;
}
