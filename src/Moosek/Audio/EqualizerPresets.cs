using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Moosek.Audio
{
    /// <summary>Le curve pronte, e il modo di scriverne una nelle impostazioni.</summary>
    internal static class EqualizerPresets
    {
        public static readonly IReadOnlyList<(string Name, double[] Gains)> All = new[]
        {
            ("Piatto", new double[10]),
            ("Più bassi", new double[] { 5, 5, 4, 2, 0, 0, 0, 0, 0, 0 }),
            ("Meno bassi", new double[] { -6, -5, -4, -2, 0, 0, 0, 0, 0, 0 }),
            ("Più acuti", new double[] { 0, 0, 0, 0, 0, 0, 1, 3, 4, 5 }),
            ("Voce", new double[] { -4, -3, -1, 0, 1, 3, 3, 2, 0, -1 }),
            ("Rock", new double[] { 4, 3, 2, 0, -1, -1, 1, 2, 3, 3 }),
            ("Elettronica", new double[] { 5, 4, 2, 0, -2, 0, 1, 2, 3, 4 }),
            ("Acustica", new double[] { 2, 2, 1, 1, 0, 0, 1, 2, 2, 1 }),
            ("Volume basso", new double[] { 6, 5, 3, 1, 0, 0, 0, 1, 3, 4 }) // piano, l'orecchio perde i bassi e gli acuti
        };

        /// <summary>Il nome della curva, se è una di quelle pronte.</summary>
        public static string? NameOf(IReadOnlyList<double> gains) => All.Where(p => p.Gains.Zip(gains, (a, b) => Math.Abs(a - b) < 0.05).All(same => same)).Select(p => p.Name).FirstOrDefault();

        /// <summary>Dieci numeri separati da spazi. Ciò che non si capisce vale zero.</summary>
        public static double[] Parse(string text)
        {
            var parts = text.Split(' ');
            return Enumerable.Range(0, Equalizer.Frequencies.Count).Select(i =>
                i < parts.Length && double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double gain) && !double.IsNaN(gain) ? Math.Max(-Equalizer.MaxGain, Math.Min(Equalizer.MaxGain, gain)) : 0).ToArray();
        }

        public static string Write(IEnumerable<double> gains) => string.Join(" ", gains.Select(g => Math.Round(g, 1).ToString(CultureInfo.InvariantCulture)));
    }
}
