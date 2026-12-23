using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace TrackCore.App.Controls;

/// <summary>
/// Hex-Vergleich zweier gleich großer Dateien nebeneinander: links das Original, rechts die eigene Datei.
/// Abweichende Bytes sind auf beiden Seiten hinterlegt.
/// </summary>
public sealed class HexDiffView : Control
{
    public const int BytesPerRow = 16;
    public const int RowCount = 20;
    public const int PageBytes = BytesPerRow * RowCount;

    private const double TextSize = 12;
    private const double RowHeight = 18;
    private const int AddressChars = 10;
    private const int CellChars = 3;
    private const int GapChars = 3;

    public static readonly StyledProperty<byte[]?> OriginalProperty = AvaloniaProperty.Register<HexDiffView, byte[]?>(nameof(Original));
    public static readonly StyledProperty<byte[]?> OwnProperty = AvaloniaProperty.Register<HexDiffView, byte[]?>(nameof(Own));
    public static readonly StyledProperty<int> AddressProperty = AvaloniaProperty.Register<HexDiffView, int>(nameof(Address));

    private static readonly SolidColorBrush MutedInk = new(Color.Parse("#9AA7B6"));
    private static readonly SolidColorBrush Ink = new(Color.Parse("#EEF2F6"));
    private static readonly SolidColorBrush ChangedInk = new(Color.Parse("#FFFFFF"));
    private static readonly SolidColorBrush BeforeFill = new(Color.Parse("#66FF5A5F"));
    private static readonly SolidColorBrush AfterFill = new(Color.Parse("#663DCB80"));

    private readonly Typeface _typeface;
    private readonly double _charWidth;

    static HexDiffView() => AffectsRender<HexDiffView>(OriginalProperty, OwnProperty, AddressProperty);

    public HexDiffView()
    {
        var family = Application.Current?.TryGetResource("MonoFont", null, out var font) == true && font is FontFamily mono ? mono : FontFamily.Default;
        _typeface = new Typeface(family);
        _charWidth = Text(new string('0', 100), Ink).Width / 100;
    }

    public byte[]? Original
    {
        get => GetValue(OriginalProperty);
        set => SetValue(OriginalProperty, value);
    }

    public byte[]? Own
    {
        get => GetValue(OwnProperty);
        set => SetValue(OwnProperty, value);
    }

    public int Address
    {
        get => GetValue(AddressProperty);
        set => SetValue(AddressProperty, value);
    }

    /// <summary>Zahl der hinterlegten Bytes im sichtbaren Ausschnitt (für Tests).</summary>
    internal int VisibleChanges
    {
        get
        {
            if (Original is not { } original || Own is not { } own)
            {
                return 0;
            }

            var count = 0;
            for (var i = Math.Max(0, Address); i < Math.Min(Address + PageBytes, Math.Min(original.Length, own.Length)); i++)
            {
                count += original[i] != own[i] ? 1 : 0;
            }

            return count;
        }
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(Math.Ceiling((AddressChars + (2 * BytesPerRow * CellChars) + GapChars) * _charWidth), (RowCount + 1) * RowHeight);

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        base.Render(context);
        var left = AddressChars * _charWidth;
        var right = left + (((BytesPerRow * CellChars) + GapChars) * _charWidth);
        context.DrawText(Text("Adresse", MutedInk), new Point(0, 0));
        context.DrawText(Text("Original", MutedInk), new Point(left, 0));
        context.DrawText(Text("Eigene Datei", MutedInk), new Point(right, 0));
        if (Original is not { } original || Own is not { } own)
        {
            return;
        }

        var length = Math.Min(original.Length, own.Length);
        for (var row = 0; row < RowCount; row++)
        {
            var start = Address + (row * BytesPerRow);
            if (start < 0 || start >= length)
            {
                break;
            }

            var y = (row + 1) * RowHeight;
            var count = Math.Min(BytesPerRow, length - start);
            context.DrawText(Text(start.ToString("X6", CultureInfo.InvariantCulture), MutedInk), new Point(0, y));
            DrawBytes(context, original, own, start, count, left, y, BeforeFill);
            DrawBytes(context, own, original, start, count, right, y, AfterFill);
        }
    }

    private void DrawBytes(DrawingContext context, byte[] data, byte[] other, int start, int count, double x, double y, IBrush fill)
    {
        var line = new StringBuilder(count * CellChars);
        for (var i = 0; i < count; i++)
        {
            line.Append(data[start + i].ToString("X2", CultureInfo.InvariantCulture)).Append(' ');
        }

        var text = Text(line.ToString(), Ink);
        for (var i = 0; i < count; i++)
        {
            if (data[start + i] == other[start + i])
            {
                continue;
            }

            // Benachbarte Änderungen bilden eine durchgehende Markierung.
            var joined = i + 1 < count && data[start + i + 1] != other[start + i + 1];
            context.FillRectangle(fill, new Rect(x + (i * CellChars * _charWidth) - 1, y, ((joined ? CellChars : 2) * _charWidth) + 2, RowHeight - 1));
            text.SetForegroundBrush(ChangedInk, i * CellChars, 2);
            text.SetFontWeight(FontWeight.Bold, i * CellChars, 2);
        }

        context.DrawText(text, new Point(x, y));
    }

    private FormattedText Text(string text, IBrush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, TextSize, brush);
}
