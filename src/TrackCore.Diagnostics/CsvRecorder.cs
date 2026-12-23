using System.Globalization;
using System.Text;
using TrackCore.Core.Profiles;

namespace TrackCore.Diagnostics;

/// <summary>CSV-Format. Standard: Semikolon und Dezimalkomma (öffnet direkt in deutschem Excel).</summary>
public sealed record CsvFormat(char Separator, CultureInfo Culture)
{
    public static CsvFormat GermanExcel { get; } = new(';', CultureInfo.GetCultureInfo("de-DE"));

    public static CsvFormat International { get; } = new(',', CultureInfo.InvariantCulture);
}

/// <summary>Schreibt Live-Daten zeilenweise in eine CSV-Datei.</summary>
public sealed class CsvRecorder : IDisposable
{
    private readonly StreamWriter _writer;
    private readonly IReadOnlyList<MeasurementDefinition> _columns;
    private readonly CsvFormat _format;

    public CsvRecorder(string path, IReadOnlyList<MeasurementDefinition> columns, CsvFormat? format = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _columns = columns ?? throw new ArgumentNullException(nameof(columns));
        _format = format ?? CsvFormat.GermanExcel;
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // UTF-8 mit BOM, damit Excel Umlaute und °C korrekt anzeigt.
        _writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        FilePath = path;
        var header = new List<string> { "Zeit [s]", "Uhrzeit" };
        header.AddRange(_columns.Select(c => Escape(c.Label)));
        _writer.WriteLine(string.Join(_format.Separator, header));
    }

    public string FilePath { get; }

    public long Rows { get; private set; }

    public void Write(LiveSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        var cells = new List<string>(_columns.Count + 2)
        {
            sample.Seconds.ToString("0.000", _format.Culture),
            sample.Time.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
        };
        foreach (var column in _columns)
        {
            cells.Add(sample.Values.TryGetValue(column.Id, out var value)
                ? value.ToString("F" + Math.Max(column.Decimals, 1).ToString(CultureInfo.InvariantCulture), _format.Culture)
                : string.Empty);
        }

        _writer.WriteLine(string.Join(_format.Separator, cells));
        Rows++;
        if (Rows % 20 == 0)
        {
            _writer.Flush();
        }
    }

    public void Dispose()
    {
        _writer.Flush();
        _writer.Dispose();
    }

    private string Escape(string text) =>
        text.Contains(_format.Separator, StringComparison.Ordinal) || text.Contains('"', StringComparison.Ordinal)
            ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : text;
}
