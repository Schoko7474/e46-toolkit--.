namespace TrackCore.Core.Profiles;

/// <summary>
/// Umrechnung der VAG-Messwertblöcke: Jeder Wert steht als drei Byte in der Antwort – Formelnummer, a, b.
/// Die Nummern und Formeln sind durch freie Diagnoseprogramme breit dokumentiert (Community-Wissen);
/// ob ein bestimmtes Steuergerät sie so liefert, muss am Fahrzeug bestätigt werden.
/// </summary>
public static class VagFormula
{
    /// <summary>Drei Byte je Messwert: Formel, a, b.</summary>
    public const int Size = 3;

    private sealed record Formula(Func<int, int, double> Decode, double Zero, Func<int, double> StepPerB);

    // value = StepPerB(a) · (b − Zero)
    private static readonly Dictionary<int, Formula> Formulas = new()
    {
        [1] = Linear(0, a => 0.2 * a),            // 1/min
        [2] = Linear(0, a => 0.002 * a),          // %
        [3] = Linear(0, a => 0.002 * a),          // °
        [5] = Linear(100, a => 0.1 * a),          // °C
        [6] = Linear(0, a => 0.001 * a),          // V
        [7] = Linear(0, a => 0.01 * a),           // km/h
        [14] = Linear(0, a => 0.005 * a),         // bar
        [15] = Linear(0, a => 0.01 * a),          // ms
        [18] = Linear(0, a => 0.04 * a),          // mbar
        [21] = Linear(0, a => 0.001 * a),         // V
        [27] = Linear(128, a => 0.01 * a),        // °KW (vor/nach OT)
        [33] = new((a, b) => a == 0 ? 100.0 * b : 100.0 * b / a, 0, a => a == 0 ? 100 : 100.0 / a), // %
        [49] = Linear(0, a => a / 40.0),          // mg/Hub Luft
        [51] = Linear(128, a => a / 255.0),       // mg/Hub Mengenabweichung
        [52] = new((a, b) => (b * 0.02 * a) - a, 50, a => 0.02 * a), // Nm
        [54] = new((a, b) => (a * 256.0) + b, 0, _ => 1), // Zähler
    };

    public static bool IsKnown(int formula) => Formulas.ContainsKey(formula);

    /// <summary>Physikalischer Wert aus Formelnummer und den beiden Datenbytes.</summary>
    public static double Decode(byte formula, byte a, byte b) =>
        Formulas.TryGetValue(formula, out var f)
            ? f.Decode(a, b)
            : throw new NotSupportedException($"VAG-Messwertformel {formula} ist nicht bekannt.");

    /// <summary>
    /// Sucht das Bytepaar, das einen Wert am genauesten darstellt (für den Simulator). Werte außerhalb des
    /// darstellbaren Bereichs werden begrenzt.
    /// </summary>
    public static (byte A, byte B) Encode(int formula, double value)
    {
        if (!Formulas.TryGetValue(formula, out var f))
        {
            throw new NotSupportedException($"VAG-Messwertformel {formula} ist nicht bekannt.");
        }

        if (formula == 54)
        {
            var count = (int)Math.Clamp(Math.Round(value), 0, ushort.MaxValue);
            return ((byte)(count >> 8), (byte)count);
        }

        var best = ((byte)1, (byte)Math.Clamp(f.Zero, 0, 255));
        var bestError = double.MaxValue;
        for (var a = 1; a <= 255; a++)
        {
            var b = (int)Math.Clamp(Math.Round(f.Zero + (value / f.StepPerB(a))), 0, 255);
            var error = Math.Abs(f.Decode(a, b) - value);
            if (error < bestError - 1e-9)
            {
                bestError = error;
                best = ((byte)a, (byte)b);
                if (error < 1e-6)
                {
                    break;
                }
            }
        }

        return best;
    }

    private static Formula Linear(double zero, Func<int, double> step) =>
        new((a, b) => step(a) * (b - zero), zero, step);
}
