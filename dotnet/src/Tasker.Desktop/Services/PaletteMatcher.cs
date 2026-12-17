using System.Globalization;
using System.Text;
using Tasker.Desktop.Models;

namespace Tasker.Desktop.Services;

/// <summary>
/// Port of the macOS <c>PaletteMatcher</c>: every whitespace-separated token must match either
/// as a substring (better at the start of a word) or as a subsequence, case- and
/// diacritic-insensitively. An empty query matches everything.
/// </summary>
public static class PaletteMatcher
{
    public static string Normalize(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(char.ToLowerInvariant(character));
        }

        return builder.ToString();
    }

    public static int Score(string query, string text)
    {
        var tokens = Normalize(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            return 1;
        }

        var haystack = Normalize(text);
        var total = 0;
        foreach (var token in tokens)
        {
            var value = TokenScore(token, haystack);
            if (value == 0)
            {
                return 0;
            }

            total += value;
        }

        return total / tokens.Length;
    }

    public static IReadOnlyList<PaletteEntry> Rank(IReadOnlyList<PaletteEntry> entries, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return entries;
        }

        var scored = new List<(int Index, int Score)>(entries.Count);
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            var value = Score(query, SearchText(entry));
            if (value > 0)
            {
                scored.Add((index, value));
            }
        }

        return scored
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Index)
            .Select(item => entries[item.Index])
            .ToArray();
    }

    public static string SearchText(PaletteEntry entry)
    {
        return entry.Title + " " + (entry.Reference ?? string.Empty) + " " + entry.Keywords;
    }

    private static int TokenScore(string token, string haystack)
    {
        var position = haystack.IndexOf(token, StringComparison.Ordinal);
        if (position >= 0)
        {
            var wordStart = position == 0 || !char.IsLetterOrDigit(haystack[position - 1]);
            return 100 - Math.Min(position, 60) + (wordStart ? 40 : 0);
        }

        var from = 0;
        foreach (var character in token)
        {
            var found = haystack.IndexOf(character, from);
            if (found < 0)
            {
                return 0;
            }

            from = found + 1;
        }

        return 10;
    }
}
