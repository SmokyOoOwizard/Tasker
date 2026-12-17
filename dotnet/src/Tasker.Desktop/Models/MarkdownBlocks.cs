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
        var segments = new List<MarkdownInlineSegment>();
        ParseInlineRange(source ?? string.Empty, 0, (source ?? string.Empty).Length, segments);
        var allowedPrefixes = prefixes is { Count: > 0 }
            ? new HashSet<string>(prefixes, StringComparer.Ordinal)
            : null;
        return SplitTaskReferences(segments, allowedPrefixes);
    }

    private static List<MarkdownInlineSegment> SplitTaskReferences(
        List<MarkdownInlineSegment> segments,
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

    private static void ParseInlineRange(string text, int start, int end, List<MarkdownInlineSegment> result)
    {
        var buffer = new StringBuilder();
        void Flush()
        {
            if (buffer.Length > 0)
            {
                result.Add(new MarkdownInlineSegment(buffer.ToString()));
                buffer.Clear();
            }
        }

        var index = start;
        while (index < end)
        {
            var character = text[index];
            if (character == '\\' && index + 1 < end)
            {
                var next = text[index + 1];
                if (next == '\n')
                {
                    buffer.Append('\n');
                    index += 2;
                    continue;
                }

                if (EscapablePunctuation.Contains(next))
                {
                    buffer.Append(next);
                    index += 2;
                    continue;
                }

                buffer.Append('\\');
                index++;
                continue;
            }

            if (character == '`')
            {
                var run = CountRun(text, index, end, '`');
                var close = FindCodeSpanClose(text, index + run, end, run);
                if (close >= 0)
                {
                    Flush();
                    var raw = text[(index + run)..close].Replace("\r\n", "\n").Replace('\n', ' ');
                    if (raw.Length >= 2 && raw[0] == ' ' && raw[^1] == ' ' &&
                        raw.Any(character => character != ' '))
                    {
                        raw = raw[1..^1];
                    }

                    result.Add(new MarkdownInlineSegment(raw, Code: true));
                    index = close + run;
                    continue;
                }

                buffer.Append('`', run);
                index += run;
                continue;
            }

            if (character == '<' && TryAutoLink(text, index, end, out var linkText, out var linkEnd, out var linkUrl))
            {
                Flush();
                result.Add(new MarkdownInlineSegment(linkText, Link: true, LinkUrl: linkUrl));
                index = linkEnd;
                continue;
            }

            if (character == '!' && index + 1 < end && text[index + 1] == '[' &&
                TryLink(text, index + 1, end, out var imageLabelEnd, out var imageUrlEnd, out _))
            {
                Flush();
                var imageText = new List<MarkdownInlineSegment>();
                ParseInlineRange(text, index + 2, imageLabelEnd, imageText);
                // Alt text is not a link destination: keep the Link flag, but never make it clickable.
                result.AddRange(imageText.Select(segment => segment with { Link = true }));
                index = imageUrlEnd;
                continue;
            }

            if (TryDelimiter(text, ref index, end, "***", out var strongEmphasisClose))
            {
                Flush();
                var nested = new List<MarkdownInlineSegment>();
                ParseInlineRange(text, index + 3, strongEmphasisClose, nested);
                result.AddRange(nested.Select(segment => segment with { Bold = true, Italic = true }));
                index = strongEmphasisClose + 3;
                continue;
            }

            if (TryDelimiter(text, ref index, end, "___", out var strongEmphasisUnderscoreClose))
            {
                Flush();
                var nested = new List<MarkdownInlineSegment>();
                ParseInlineRange(text, index + 3, strongEmphasisUnderscoreClose, nested);
                result.AddRange(nested.Select(segment => segment with { Bold = true, Italic = true }));
                index = strongEmphasisUnderscoreClose + 3;
                continue;
            }

            if (TryDelimiter(text, ref index, end, "**", out var boldClose))
            {
                Flush();
                var nested = new List<MarkdownInlineSegment>();
                ParseInlineRange(text, index + 2, boldClose, nested);
                result.AddRange(nested.Select(segment => segment with { Bold = true }));
                index = boldClose + 2;
                continue;
            }

            if (TryDelimiter(text, ref index, end, "__", out var strongClose))
            {
                Flush();
                var nested = new List<MarkdownInlineSegment>();
                ParseInlineRange(text, index + 2, strongClose, nested);
                result.AddRange(nested.Select(segment => segment with { Bold = true }));
                index = strongClose + 2;
                continue;
            }

            if (TryDelimiter(text, ref index, end, "~~", out var strikeClose))
            {
                Flush();
                var nested = new List<MarkdownInlineSegment>();
                ParseInlineRange(text, index + 2, strikeClose, nested);
                result.AddRange(nested.Select(segment => segment with { Strike = true }));
                index = strikeClose + 2;
                continue;
            }

            if (TryDelimiter(text, ref index, end, "*", out var italicClose))
            {
                Flush();
                var nested = new List<MarkdownInlineSegment>();
                ParseInlineRange(text, index + 1, italicClose, nested);
                result.AddRange(nested.Select(segment => segment with { Italic = true }));
                index = italicClose + 1;
                continue;
            }

            if (TryDelimiter(text, ref index, end, "_", out var underscoreClose))
            {
                Flush();
                var nested = new List<MarkdownInlineSegment>();
                ParseInlineRange(text, index + 1, underscoreClose, nested);
                result.AddRange(nested.Select(segment => segment with { Italic = true }));
                index = underscoreClose + 1;
                continue;
            }

            if (character == '[' && TryLink(text, index, end, out var labelEnd, out var urlEnd, out var url))
            {
                Flush();
                var nested = new List<MarkdownInlineSegment>();
                ParseInlineRange(text, index + 1, labelEnd, nested);
                result.AddRange(nested.Select(segment => segment with { Link = true, LinkUrl = url }));
                index = urlEnd;
                continue;
            }

            buffer.Append(character);
            index++;
        }

        Flush();
    }

    private static bool TryDelimiter(string text, ref int index, int end, string delimiter, out int close)
    {
        close = -1;
        if (index + delimiter.Length > end ||
            string.CompareOrdinal(text, index, delimiter, 0, delimiter.Length) != 0)
        {
            return false;
        }

        if (delimiter.Length == 1 && index + 1 < end && text[index + 1] == delimiter[0])
        {
            return false;
        }

        var afterOpen = index + delimiter.Length;
        if (afterOpen >= end || char.IsWhiteSpace(text[afterOpen]))
        {
            return false;
        }

        if (delimiter[0] == '_' && index > 0 && IsWordCharacter(text[index - 1]))
        {
            return false;
        }

        for (var candidate = afterOpen; candidate + delimiter.Length <= end; candidate++)
        {
            if (text[candidate] == '\\')
            {
                candidate++;
                continue;
            }

            if (text[candidate] == '`')
            {
                var run = CountRun(text, candidate, end, '`');
                var codeClose = FindCodeSpanClose(text, candidate + run, end, run);
                if (codeClose >= 0)
                {
                    candidate = codeClose + run - 1;
                    continue;
                }

                candidate += run - 1;
                continue;
            }

            if (candidate + delimiter.Length > end ||
                string.CompareOrdinal(text, candidate, delimiter, 0, delimiter.Length) != 0 ||
                candidate == index ||
                char.IsWhiteSpace(text[candidate - 1]))
            {
                continue;
            }

            if (delimiter[0] == '_' &&
                candidate + delimiter.Length < end &&
                IsWordCharacter(text[candidate + delimiter.Length]))
            {
                continue;
            }

            close = candidate;
            return true;
        }

        return false;
    }

    private const string EscapablePunctuation = "\\`*_{}[]()#+-.!|~<>";

    private static bool IsWordCharacter(char character) =>
        char.IsLetterOrDigit(character) || character == '_';

    private static int CountRun(string text, int start, int end, char character)
    {
        var index = start;
        while (index < end && text[index] == character)
        {
            index++;
        }

        return index - start;
    }

    private static int FindCodeSpanClose(string text, int start, int end, int runLength)
    {
        var index = start;
        while (index < end)
        {
            if (text[index] != '`')
            {
                index++;
                continue;
            }

            var run = CountRun(text, index, end, '`');
            if (run == runLength)
            {
                return index;
            }

            index += run;
        }

        return -1;
    }

    private static bool TryAutoLink(
        string text,
        int start,
        int end,
        out string linkText,
        out int linkEnd,
        out string linkUrl)
    {
        linkText = string.Empty;
        linkEnd = -1;
        linkUrl = string.Empty;
        var close = text.IndexOf('>', start + 1);
        if (close < 0 || close >= end)
        {
            return false;
        }

        var inner = text[(start + 1)..close];
        if (inner.Length == 0 || inner.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var isUri = inner.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            inner.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            inner.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
        var isEmail = inner.Contains('@') && inner.Contains('.') && !inner.Contains(':');
        if (!isUri && !isEmail)
        {
            return false;
        }

        linkText = inner;
        linkEnd = close + 1;
        linkUrl = isUri ? inner : "mailto:" + inner;
        return true;
    }

    private static bool TryLink(
        string text,
        int start,
        int end,
        out int labelEnd,
        out int urlEnd,
        out string url)
    {
        labelEnd = -1;
        urlEnd = -1;
        url = string.Empty;
        if (start >= end || text[start] != '[')
        {
            return false;
        }

        var depth = 1;
        var index = start + 1;
        while (index < end)
        {
            var character = text[index];
            if (character == '\\' && index + 1 < end)
            {
                index += 2;
                continue;
            }

            if (character == '[')
            {
                depth++;
            }
            else if (character == ']')
            {
                depth--;
                if (depth == 0)
                {
                    break;
                }
            }

            index++;
        }

        if (index >= end || depth != 0)
        {
            return false;
        }

        var closeLabel = index;
        if (closeLabel + 1 >= end || text[closeLabel + 1] != '(')
        {
            return false;
        }

        if (!TryLinkDestination(text, closeLabel + 2, end, out var destination, out var afterLink))
        {
            return false;
        }

        labelEnd = closeLabel;
        urlEnd = afterLink;
        url = destination;
        return true;
    }

    private static bool TryLinkDestination(
        string text,
        int start,
        int end,
        out string destination,
        out int next)
    {
        destination = string.Empty;
        next = -1;
        var index = SkipLinkWhitespace(text, start, end);
        if (index >= end)
        {
            return false;
        }

        string url;
        if (text[index] == '<')
        {
            var builder = new StringBuilder();
            index++;
            var closed = false;
            while (index < end)
            {
                var character = text[index];
                if (character == '\n' || character == '\r' || character == '<')
                {
                    return false;
                }

                if (character == '\\' && index + 1 < end &&
                    EscapablePunctuation.Contains(text[index + 1]))
                {
                    builder.Append(text[index + 1]);
                    index += 2;
                    continue;
                }

                if (character == '>')
                {
                    closed = true;
                    index++;
                    break;
                }

                builder.Append(character);
                index++;
            }

            if (!closed)
            {
                return false;
            }

            url = builder.ToString();
        }
        else
        {
            var builder = new StringBuilder();
            var depth = 0;
            while (index < end)
            {
                var character = text[index];
                if (char.IsWhiteSpace(character) || char.IsControl(character))
                {
                    break;
                }

                if (character == '\\' && index + 1 < end &&
                    EscapablePunctuation.Contains(text[index + 1]))
                {
                    builder.Append(text[index + 1]);
                    index += 2;
                    continue;
                }

                if (character == '(')
                {
                    depth++;
                }
                else if (character == ')')
                {
                    if (depth == 0)
                    {
                        break;
                    }

                    depth--;
                }

                builder.Append(character);
                index++;
            }

            if (depth != 0)
            {
                return false;
            }

            url = builder.ToString();
        }

        var afterUrl = index;
        index = SkipLinkWhitespace(text, index, end);
        if (index >= end)
        {
            return false;
        }

        if (text[index] == ')')
        {
            destination = url;
            next = index + 1;
            return true;
        }

        // An optional title must be separated from the destination by whitespace.
        if (index == afterUrl)
        {
            return false;
        }

        var opener = text[index];
        var closer = opener switch
        {
            '"' => '"',
            '\'' => '\'',
            '(' => ')',
            _ => '\0',
        };
        if (closer == '\0')
        {
            return false;
        }

        index++;
        var titleClosed = false;
        while (index < end)
        {
            var character = text[index];
            if (character == '\\' && index + 1 < end)
            {
                index += 2;
                continue;
            }

            if (opener == '(' && character == '(')
            {
                return false;
            }

            if (character == closer)
            {
                titleClosed = true;
                index++;
                break;
            }

            index++;
        }

        if (!titleClosed)
        {
            return false;
        }

        index = SkipLinkWhitespace(text, index, end);
        if (index >= end || text[index] != ')')
        {
            return false;
        }

        destination = url;
        next = index + 1;
        return true;
    }

    private static int SkipLinkWhitespace(string text, int index, int end)
    {
        while (index < end && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        return index;
    }
}
