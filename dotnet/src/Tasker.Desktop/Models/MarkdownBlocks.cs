using System.Text;
using System.Text.RegularExpressions;

namespace Tasker.Desktop.Models;

public enum MarkdownColumnAlignment
{
    Leading,
    Center,
    Trailing,
}

public abstract record MarkdownBlock;

public sealed record MarkdownHeading(int Level, string Text) : MarkdownBlock;

public sealed record MarkdownParagraph(string Text) : MarkdownBlock;

public sealed record MarkdownListItem(string Marker, int Level, string Text) : MarkdownBlock;

public sealed record MarkdownQuote(string Text) : MarkdownBlock;

public sealed record MarkdownCode(string Text) : MarkdownBlock;

public sealed record MarkdownRule : MarkdownBlock;

public sealed record MarkdownTable(
    IReadOnlyList<string> Header,
    IReadOnlyList<MarkdownColumnAlignment> Alignments,
    IReadOnlyList<IReadOnlyList<string>> Rows) : MarkdownBlock;

public sealed record MarkdownInlineSegment(
    string Text,
    bool Bold = false,
    bool Italic = false,
    bool Code = false,
    bool Strike = false,
    bool Link = false,
    bool TaskReference = false,
    string? LinkUrl = null);

/// <summary>
/// Port of macos/Sources/Tasker/TaskDetail/MarkdownBlocks.swift.
/// </summary>
public static class MarkdownParser
{
    public static IReadOnlyList<MarkdownBlock> Parse(string? source)
    {
        var lines = (source ?? string.Empty).Replace("\r\n", "\n").Split('\n');
        var blocks = new List<MarkdownBlock>();
        var paragraph = new List<string>();
        var quote = new List<string>();
        var index = 0;

        void FlushParagraph()
        {
            if (paragraph.Count > 0)
            {
                blocks.Add(new MarkdownParagraph(string.Join("\n", paragraph)));
            }

            paragraph.Clear();
        }

        void FlushQuote()
        {
            if (quote.Count > 0)
            {
                blocks.Add(new MarkdownQuote(string.Join("\n", quote)));
            }

            quote.Clear();
        }

        while (index < lines.Length)
        {
            var line = lines[index];
            var trimmed = line.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) ||
                trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                FlushParagraph();
                FlushQuote();
                var fence = trimmed[..3];
                var code = new List<string>();
                index++;
                while (index < lines.Length && !lines[index].Trim().StartsWith(fence, StringComparison.Ordinal))
                {
                    code.Add(lines[index]);
                    index++;
                }

                blocks.Add(new MarkdownCode(string.Join("\n", code)));
                index++;
                continue;
            }

            if (trimmed.Length == 0)
            {
                FlushParagraph();
                FlushQuote();
            }
            else if (index + 1 < lines.Length &&
                     Table(trimmed, lines[index + 1].Trim(), lines, index + 2) is { } table)
            {
                FlushParagraph();
                FlushQuote();
                blocks.Add(table.Block);
                index = table.Next;
                continue;
            }
            else if (Heading(trimmed) is { } heading)
            {
                FlushParagraph();
                FlushQuote();
                blocks.Add(heading);
            }
            else if (IsRule(trimmed))
            {
                FlushParagraph();
                FlushQuote();
                blocks.Add(new MarkdownRule());
            }
            else if (trimmed.StartsWith('>'))
            {
                FlushParagraph();
                quote.Add(trimmed[1..].Trim());
            }
            else if (ListItem(line) is { } item)
            {
                FlushParagraph();
                FlushQuote();
                blocks.Add(item);
            }
            else
            {
                FlushQuote();
                paragraph.Add(trimmed);
            }

            index++;
        }

        FlushParagraph();
        FlushQuote();
        return blocks;
    }

    private static string[] SplitRow(string line)
    {
        var text = line.Trim();
        if (text.StartsWith('|'))
        {
            text = text[1..];
        }

        if (text.EndsWith('|') && !text.EndsWith("\\|", StringComparison.Ordinal))
        {
            text = text[..^1];
        }

        var cells = new List<string>();
        var current = new StringBuilder();
        var escaped = false;
        foreach (var character in text)
        {
            if (escaped)
            {
                if (character != '|')
                {
                    current.Append('\\');
                }

                current.Append(character);
                escaped = false;
            }
            else if (character == '\\')
            {
                escaped = true;
            }
            else if (character == '|')
            {
                cells.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(character);
            }
        }

        if (escaped)
        {
            current.Append('\\');
        }

        cells.Add(current.ToString().Trim());
        return cells.ToArray();
    }

    private static (MarkdownBlock Block, int Next)? Table(
        string header,
        string delimiter,
        string[] lines,
        int start)
    {
        if (!header.Contains('|') || !delimiter.Contains('-'))
        {
            return null;
        }

        var delimiterCells = SplitRow(delimiter);
        var alignments = new List<MarkdownColumnAlignment>();
        foreach (var cell in delimiterCells)
        {
            var core = cell.Trim(':');
            if (core.Length == 0 || core.Any(character => character != '-') ||
                cell.Count(character => character == ':') > 2)
            {
                return null;
            }

            var left = cell.StartsWith(':');
            var right = cell.EndsWith(':');
            alignments.Add(left && right
                ? MarkdownColumnAlignment.Center
                : right ? MarkdownColumnAlignment.Trailing : MarkdownColumnAlignment.Leading);
        }

        var headerCells = SplitRow(header);
        if (headerCells.Length != alignments.Count)
        {
            return null;
        }

        var rows = new List<IReadOnlyList<string>>();
        var index = start;
        while (index < lines.Length)
        {
            var row = lines[index].Trim();
            if (row.Length == 0 || !row.Contains('|'))
            {
                break;
            }

            var cells = SplitRow(row).ToList();
            if (cells.Count > alignments.Count)
            {
                cells = cells.GetRange(0, alignments.Count);
            }

            while (cells.Count < alignments.Count)
            {
                cells.Add(string.Empty);
            }

            rows.Add(cells);
            index++;
        }

        return (new MarkdownTable(headerCells, alignments, rows), index);
    }

    private static MarkdownHeading? Heading(string line)
    {
        var hashes = line.TakeWhile(character => character == '#').Count();
        if (hashes is < 1 or > 6 || hashes >= line.Length || line[hashes] != ' ')
        {
            return null;
        }

        return new MarkdownHeading(hashes, line[hashes..].Trim());
    }

    private static bool IsRule(string line)
    {
        var stripped = line.Replace(" ", string.Empty);
        if (stripped.Length < 3 || " -*_".IndexOf(stripped[0]) < 0)
        {
            return false;
        }

        return stripped.All(character => character == stripped[0]);
    }

    private static MarkdownListItem? ListItem(string line)
    {
        var spaces = 0;
        foreach (var character in line)
        {
            if (character == ' ')
            {
                spaces++;
            }
            else if (character == '\t')
            {
                spaces += 4;
            }
            else
            {
                break;
            }
        }

        var rest = line.Trim();
        var level = Math.Min(spaces / 2, 4);
        foreach (var bullet in new[] { "- ", "* ", "+ " })
        {
            if (!rest.StartsWith(bullet, StringComparison.Ordinal))
            {
                continue;
            }

            var text = rest[2..];
            if (text.StartsWith("[ ] ", StringComparison.Ordinal))
            {
                return new MarkdownListItem("☐", level, text[4..]);
            }

            if (text.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase))
            {
                return new MarkdownListItem("☑", level, text[4..]);
            }

            return new MarkdownListItem("•", level, text.Trim());
        }

        var digits = rest.TakeWhile(char.IsDigit).Count();
        if (digits is > 0 and <= 9)
        {
            var tail = rest[digits..];
            if (tail.StartsWith(". ", StringComparison.Ordinal) || tail.StartsWith(") ", StringComparison.Ordinal))
            {
                return new MarkdownListItem($"{rest[..digits]}.", level, tail[2..].Trim());
            }
        }

        return null;
    }

    private static readonly Regex TaskReferenceRegex = new(
        "(?<![A-Za-z0-9_-])([A-Z][A-Z0-9]*)-([0-9]+)(?![A-Za-z0-9_-])",
        RegexOptions.Compiled);

    public static IReadOnlyList<MarkdownInlineSegment> ParseInline(
        string? source,
        IReadOnlyList<string>? prefixes = null)
    {
        var segments = MarkdownInlineParser.Parse(source ?? string.Empty);
        var allowedPrefixes = prefixes is { Count: > 0 }
            ? new HashSet<string>(prefixes, StringComparer.Ordinal)
            : null;
        return SplitTaskReferences(segments, allowedPrefixes);
    }

    private static List<MarkdownInlineSegment> SplitTaskReferences(
        IReadOnlyList<MarkdownInlineSegment> segments,
        HashSet<string>? allowedPrefixes)
    {
        var result = new List<MarkdownInlineSegment>();
        foreach (var segment in segments)
        {
            if (segment.Code || segment.Link || segment.TaskReference || allowedPrefixes is null)
            {
                result.Add(segment);
                continue;
            }

            var position = 0;
            foreach (Match match in TaskReferenceRegex.Matches(segment.Text))
            {
                if (!allowedPrefixes.Contains(match.Groups[1].Value))
                {
                    continue;
                }

                if (match.Index > position)
                {
                    result.Add(segment with { Text = segment.Text[position..match.Index] });
                }

                result.Add(segment with { Text = match.Value, TaskReference = true });
                position = match.Index + match.Length;
            }

            if (position < segment.Text.Length)
            {
                result.Add(segment with { Text = segment.Text[position..] });
            }
        }

        return result;
    }
}
