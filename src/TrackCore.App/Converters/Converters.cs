using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using TrackCore.Core.Tracing;

namespace TrackCore.App.Converters;

/// <summary>Holt eine Icon-Geometrie anhand ihres Ressourcen-Schlüssels (z. B. "Icon.Plug").</summary>
public sealed class IconKeyConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string key && Application.Current is { } app &&
            app.TryGetResource(key, app.ActualThemeVariant, out var resource) && resource is Geometry geometry)
        {
            return geometry;
        }

        return null;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Farbe einer Trace-Zeile je nach Art (gesendet, empfangen, Fehler …).</summary>
public sealed class TraceKindBrushConverter : IValueConverter
{
    private static readonly IBrush Tx = new SolidColorBrush(Color.Parse("#6AABF1"));
    private static readonly IBrush Rx = new SolidColorBrush(Color.Parse("#4FD18B"));
    private static readonly IBrush Warning = new SolidColorBrush(Color.Parse("#F5A524"));
    private static readonly IBrush Error = new SolidColorBrush(Color.Parse("#F07074"));
    private static readonly IBrush Special = new SolidColorBrush(Color.Parse("#C4B5FD"));
    private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#98A1AD"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            TraceKind.Tx => Tx,
            TraceKind.Rx => Rx,
            TraceKind.Warning or TraceKind.Echo => Warning,
            TraceKind.Error => Error,
            TraceKind.Wakeup or TraceKind.Line => Special,
            _ => Muted,
        };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
