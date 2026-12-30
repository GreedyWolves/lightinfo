// ModUi 0.1.0 - shared settings window library (https://github.com/GreedyWolves/modui).
// This file is a copy: change it in the modui repository, not in the mod.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Vintagestory.API.Client;

namespace GreedyWolves.ModUi
{
    public static class TextUtil
    {
        const string Ellipsis = "…";

        public static double Width(CairoFont font, string text)
        {
            font.SetupContext(CairoFont.FontMeasuringContext);
            return Width(text);
        }

        // With the font already set up: setting it up takes most of the time of measuring a text,
        // so methods that measure many pieces of one text do it once.
        static double Width(string text) => CairoFont.FontMeasuringContext.TextExtents(text).XAdvance;

        // Lower case without accents, so "swiatlo" finds "światło".
        public static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var result = new StringBuilder(text.Length);
            foreach (char c in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                // The stroke of this letter is not a separate accent in Unicode.
                result.Append(c == 'ł' ? 'l' : c);
            }
            return result.ToString();
        }

        // Every word of the query must occur somewhere in the text.
        public static bool Matches(string text, string query)
        {
            string normalized = Normalize(text);
            foreach (string word in Normalize(query).Split(' '))
            {
                if (word.Length > 0 && normalized.IndexOf(word, StringComparison.Ordinal) < 0) return false;
            }
            return true;
        }

        // Cuts text that is wider than width (pixels) and ends it with an ellipsis.
        public static string Shorten(CairoFont font, string text, double width)
        {
            if (string.IsNullOrEmpty(text)) return "";
            font.SetupContext(CairoFont.FontMeasuringContext);
            return Shorten(text, width);
        }

        static string Shorten(string text, double width)
        {
            if (Width(text) <= width) return text;
            int low = 0, high = text.Length - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (Width(text.Substring(0, middle).TrimEnd() + Ellipsis) <= width) low = middle;
                else high = middle - 1;
            }
            // Not between the two halves of a character outside the basic plane.
            if (low > 0 && char.IsHighSurrogate(text[low - 1])) low--;
            return text.Substring(0, low).TrimEnd() + Ellipsis;
        }

        // Breaks text at spaces into at most maxLines lines; the last one is shortened when needed.
        public static string[] Wrap(CairoFont font, string text, double width, int maxLines)
        {
            if (string.IsNullOrEmpty(text)) return new string[0];
            font.SetupContext(CairoFont.FontMeasuringContext);
            var lines = new List<string>();
            string rest = text.Trim();
            while (rest.Length > 0)
            {
                if (lines.Count == maxLines - 1 || Width(rest) <= width)
                {
                    lines.Add(Shorten(rest, width));
                    break;
                }
                int cut = -1;
                for (int i = rest.IndexOf(' '); i > 0; i = rest.IndexOf(' ', i + 1))
                {
                    if (Width(rest.Substring(0, i)) > width) break;
                    cut = i;
                }
                if (cut < 0)
                {
                    // One word wider than the line.
                    int space = rest.IndexOf(' ');
                    cut = space < 0 ? rest.Length : space;
                }
                lines.Add(Shorten(rest.Substring(0, cut), width));
                rest = rest.Substring(cut).Trim();
            }
            return lines.ToArray();
        }
    }
}
