using System;
using System.Collections.Generic;
using System.Globalization;

namespace RhinoUserTextDatabase.Models
{
    /// <summary>Number parsing/formatting for user text values, and a natural sort order.</summary>
    public static class NumberUtil
    {
        /// <summary>
        /// Parses "12.5", "12,5" (a single comma is read as a decimal comma) or "-3". Thousands
        /// separators and units are not accepted, so text like "Phase 2" or "120 m2" is never
        /// mistaken for a number.
        /// </summary>
        public static bool TryParse(string? text, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var s = text!.Trim();
            const NumberStyles style = NumberStyles.Float;
            if (double.TryParse(s, style, CultureInfo.InvariantCulture, out value)) return true;
            if (s.IndexOf(',') >= 0 && s.IndexOf('.') < 0 && s.IndexOf(',') == s.LastIndexOf(','))
                return double.TryParse(s.Replace(',', '.'), style, CultureInfo.InvariantCulture, out value);
            return false;
        }

        /// <summary>Formats with the user's decimal separator and thousands grouping, up to 3 decimals.</summary>
        public static string Format(double value) =>
            Math.Abs(value) >= 1e15 || (value != 0 && Math.Abs(value) < 1e-3)
                ? value.ToString("G6", CultureInfo.CurrentCulture)
                : value.ToString("#,0.###", CultureInfo.CurrentCulture);

        /// <summary>
        /// Natural order: numbers compare as numbers ("9" before "10"), text containing numbers compares
        /// digit runs numerically ("Level 2" before "Level 10"), otherwise case-insensitive text.
        /// Empty values sort last.
        /// </summary>
        public sealed class NaturalComparer : IComparer<string?>
        {
            public static readonly NaturalComparer Instance = new NaturalComparer();

            public int Compare(string? x, string? y)
            {
                bool xEmpty = string.IsNullOrEmpty(x), yEmpty = string.IsNullOrEmpty(y);
                if (xEmpty || yEmpty) return xEmpty == yEmpty ? 0 : (xEmpty ? 1 : -1);

                bool xNum = TryParse(x, out var dx), yNum = TryParse(y, out var dy);
                if (xNum && yNum) return dx.CompareTo(dy);
                if (xNum != yNum) return xNum ? -1 : 1; // numbers before text

                return CompareChunks(x!, y!);
            }

            private static int CompareChunks(string a, string b)
            {
                int i = 0, j = 0;
                while (i < a.Length && j < b.Length)
                {
                    if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                    {
                        int si = i, sj = j;
                        while (i < a.Length && char.IsDigit(a[i])) i++;
                        while (j < b.Length && char.IsDigit(b[j])) j++;
                        var na = a.Substring(si, i - si).TrimStart('0');
                        var nb = b.Substring(sj, j - sj).TrimStart('0');
                        if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                        int c = string.CompareOrdinal(na, nb);
                        if (c != 0) return c;
                    }
                    else
                    {
                        int c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                        if (c != 0) return c;
                        i++; j++;
                    }
                }
                return (a.Length - i).CompareTo(b.Length - j);
            }
        }
    }
}
