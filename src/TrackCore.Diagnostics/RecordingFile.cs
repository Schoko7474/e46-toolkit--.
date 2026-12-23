using System.Globalization;
using System.Text;

namespace TrackCore.Diagnostics;

/// <summary>Eine Messreihe aus einer Aufzeichnung. Lücken sind <see cref="double.NaN"/>.</summary>
public sealed record RecordingSeries(string Name, string Unit, IReadOnlyList<double> Values)
{
    public string Label => Unit.Length == 0 ? Name : $"{Name} [{Unit}]";

    public double Min { get; } = Values.Where(double.IsFinite).DefaultIfEmpty(0).Min();

    public double Max { get; } = Values.Where(double.IsFinite).DefaultIfEmpty(0).Max();
}

/// <summary>Aufgezeichnete Messfahrt, wie sie <see cref="CsvRecorder"/> schreibt (beide Formate).</summary>
public sealed record RecordingFile(string Path, IReadOnlyList<double> Seconds, IReadOnlyList<RecordingSeries> Series)
{
    private const int MaxRows = 500_000;

    public double Duration => Seconds.Count == 0 ? 0 : Seconds[^1] - Seconds[0];

    /// <exception cref="FormatException">Keine Aufzeichnung oder keine auswertbaren Zeilen.</exception>
    public static RecordingFile Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // Freigabe zum Schreiben: Auch eine Aufzeichnung, die gerade läuft, lässt sich ansehen.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(path, reader);
    }

    public static RecordingFile Parse(string path, TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var header = reader.ReadLine() ?? throw new FormatException("Die Datei ist leer.");
        var format = header.Contains(CsvFormat.GermanExcel.Separator, StringComparison.Ordinal) ? CsvFormat.GermanExcel : CsvFormat.International;
        var columns = Split(header, format.Separator);
        if (columns.Count < 2 || !columns[0].StartsWith("Zeit", StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatException("Das ist keine Aufzeichnung von TrackCore: Die erste Spalte muss „Zeit [s]“ heißen.");
        }

        var first = columns.Count > 1 && columns[1] == "Uhrzeit" ? 2 : 1;
        var seconds = new List<double>();
        var values = columns.Skip(first).Select(_ => new List<double>()).ToList();
        while (reader.ReadLine() is { } line && seconds.Count < MaxRows)
        {
            var cells = Split(line, format.Separator);

            // Die letzte Zeile kann nach einem Abbruch unvollständig sein, Zeit rückwärts gibt es nicht.
            if (cells.Count != columns.Count || !TryNumber(cells[0], format, out var time) || (seconds.Count > 0 && time < seconds[^1]))
            {
                continue;
            }

            seconds.Add(time);
            for (var i = 0; i < values.Count; i++)
            {
                values[i].Add(TryNumber(cells[first + i], format, out var value) ? value : double.NaN);
            }
        }

        if (seconds.Count == 0)
        {
            throw new FormatException("Die Datei enthält keine auswertbaren Messwerte.");
        }

        var series = new List<RecordingSeries>();
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i].Exists(double.IsFinite))
            {
                var label = columns[first + i];
                var open = label.EndsWith(']') ? label.LastIndexOf('[') : -1;
                series.Add(open < 0 ? new(label, string.Empty, values[i]) : new(label[..open].Trim(), label[(open + 1)..^1], values[i]));
            }
        }

        return new RecordingFile(path, seconds, series);
    }

    /// <summary>Index der Messzeile, die einem Zeitpunkt am nächsten liegt.</summary>
    public int NearestRow(double time)
    {
        var index = (Seconds as List<double> ?? [.. Seconds]).BinarySearch(time);
        if (index >= 0)
        {
            return index;
        }

        index = Math.Clamp(~index, 0, Seconds.Count - 1);
        return index > 0 && time - Seconds[index - 1] < Seconds[index] - time ? index - 1 : index;
    }

    private static bool TryNumber(string text, CsvFormat format, out double value) =>
        double.TryParse(text, NumberStyles.Float, format.Culture, out value) && double.IsFinite(value);

    private static List<string> Split(string line, char separator)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (c == separator && !quoted)
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else
            {
                cell.Append(c);
            }
        }

        cells.Add(cell.ToString());
        return cells;
    }
}
