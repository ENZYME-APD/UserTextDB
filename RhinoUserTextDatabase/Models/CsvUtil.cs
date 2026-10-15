using System.Collections.Generic;
using System.Text;

namespace RhinoUserTextDatabase.Models
{
    /// <summary>
    /// CSV helpers that survive a round trip through Excel: BOM-marked UTF-8 output, the locale's
    /// list separator (";" in Spanish/European Excel), separator auto-detection on import, quoted
    /// fields containing separators, quotes or line breaks, and ANSI/UTF-16 files saved by Excel.
    /// </summary>
    public static class CsvUtil
    {
        private static readonly char[] QuoteTriggers = { '"', '\n', '\r' };

        public static char ExcelSeparator()
        {
            var listSeparator = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ListSeparator;
            return listSeparator == ";" ? ';' : ',';
        }

        public static string Escape(string? field, char separator)
        {
            if (string.IsNullOrEmpty(field)) return "";
            bool needsQuotes = field.IndexOf(separator) >= 0
                || field.IndexOfAny(QuoteTriggers) >= 0
                || char.IsWhiteSpace(field[0])
                || char.IsWhiteSpace(field[field.Length - 1]);
            return needsQuotes ? "\"" + field.Replace("\"", "\"\"") + "\"" : field;
        }

        /// <summary>Reads UTF-8 (with or without BOM), UTF-16, or falls back to Latin-1 for Excel "CSV (ANSI)" files.</summary>
        public static string ReadAllText(string path)
        {
            var bytes = System.IO.File.ReadAllBytes(path);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

            int offset = (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) ? 3 : 0;
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes, offset, bytes.Length - offset);
            }
            catch (DecoderFallbackException)
            {
                return Encoding.GetEncoding(28591).GetString(bytes); // Latin-1
            }
        }

        /// <summary>Picks the separator used most often in the header line (outside quotes).</summary>
        public static char DetectSeparator(string text)
        {
            int comma = 0, semicolon = 0, tab = 0;
            bool inQuotes = false;
            foreach (char c in text)
            {
                if (c == '"') { inQuotes = !inQuotes; continue; }
                if (inQuotes) continue;
                if (c == '\n') break;
                if (c == ',') comma++;
                else if (c == ';') semicolon++;
                else if (c == '\t') tab++;
            }
            if (tab > comma && tab > semicolon) return '\t';
            return semicolon > comma ? ';' : ',';
        }

        /// <summary>Parses the whole file, so quoted fields may span several lines.</summary>
        public static List<List<string>> Parse(string text, char separator)
        {
            var rows = new List<List<string>>();
            var row = new List<string>();
            var field = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else field.Append(c);
                }
                else if (c == '"') inQuotes = true;
                else if (c == separator) { row.Add(field.ToString()); field.Clear(); }
                else if (c == '\r') { }
                else if (c == '\n')
                {
                    row.Add(field.ToString());
                    field.Clear();
                    rows.Add(row);
                    row = new List<string>();
                }
                else field.Append(c);
            }
            if (field.Length > 0 || row.Count > 0)
            {
                row.Add(field.ToString());
                rows.Add(row);
            }
            if (rows.Count > 0 && rows[0].Count > 0) rows[0][0] = rows[0][0].TrimStart('﻿');
            return rows;
        }
    }
}
