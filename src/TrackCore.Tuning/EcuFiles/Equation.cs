using System.Globalization;

namespace TrackCore.Tuning.EcuFiles;

/// <summary>
/// Umrechnungsformeln aus Definitionsdateien: Zahlen, X, Klammern und die vier Grundrechenarten.
/// Alles andere ergibt null – ein falsch umgerechneter Ladedruck wäre schlimmer als gar keiner.
/// </summary>
public static class Equation
{
    /// <summary>Längere Formeln gibt es nicht; die Grenze schützt vor beliebig tief verschachtelten Klammern (Stapelüberlauf).</summary>
    private const int MaxLength = 500;

    public static Func<double, double>? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength)
        {
            return null;
        }

        var position = 0;
        var result = Sum(text, ref position);
        Skip(text, ref position);
        return position == text.Length ? result : null;
    }

    private static Func<double, double>? Sum(string text, ref int position)
    {
        var left = Product(text, ref position);
        while (left is not null && Next(text, ref position, '+', '-') is { } sign)
        {
            var (a, b) = (left, Product(text, ref position));
            left = b is null ? null : sign == '+' ? x => a(x) + b(x) : x => a(x) - b(x);
        }

        return left;
    }

    private static Func<double, double>? Product(string text, ref int position)
    {
        var left = Factor(text, ref position);
        while (left is not null && Next(text, ref position, '*', '/') is { } sign)
        {
            var (a, b) = (left, Factor(text, ref position));
            left = b is null ? null : sign == '*' ? x => a(x) * b(x) : x => a(x) / b(x);
        }

        return left;
    }

    private static Func<double, double>? Factor(string text, ref int position)
    {
        if (Next(text, ref position, '-', '+') is { } sign)
        {
            var inner = Factor(text, ref position);
            return inner is null || sign == '+' ? inner : x => -inner(x);
        }

        if (Next(text, ref position, '(', '(') is not null)
        {
            var inner = Sum(text, ref position);
            return Next(text, ref position, ')', ')') is null ? null : inner;
        }

        if (Next(text, ref position, 'X', 'x') is not null)
        {
            return x => x;
        }

        var start = position;
        while (position < text.Length && (char.IsAsciiDigit(text[position]) || text[position] == '.' ||
               (position > start && text[position] is 'e' or 'E') || (position > start && text[position] is '-' or '+' && text[position - 1] is 'e' or 'E')))
        {
            position++;
        }

        return double.TryParse(text.AsSpan(start, position - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? _ => number : null;
    }

    private static char? Next(string text, ref int position, char first, char second)
    {
        Skip(text, ref position);
        return position < text.Length && (text[position] == first || text[position] == second) ? text[position++] : null;
    }

    private static void Skip(string text, ref int position)
    {
        while (position < text.Length && char.IsWhiteSpace(text[position]))
        {
            position++;
        }
    }
}
