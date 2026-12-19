using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

namespace Tasker.Desktop.Models;

/// <summary>
/// Inline parser behind <see cref="MarkdownParser.ParseInline"/>.
/// The emphasis pass mirrors the CommonMark delimiter-run algorithm (left/right flanking rules,
/// rule of three, delimiter stack) instead of matching delimiters with regular expressions.
/// Links and images are parsed as isolated subjects, as in cmark: emphasis cannot span a link
/// boundary and links cannot contain other links. The tilde run is Tasker's GFM-style
/// <c>~~strike~~</c> extension on top of the same delimiter rules.
/// </summary>
internal static class MarkdownInlineParser
{
    private const string EscapablePunctuation = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";

    private static readonly Regex EmailAutoLinkRegex = new(
        @"\A[a-zA-Z0-9.!#$%&'*+/=?^_`{|}~-]+@[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)*\z",
        RegexOptions.Compiled);

    private static readonly Regex UriSchemeRegex = new(
        @"\A[A-Za-z][A-Za-z0-9+.\-]{1,31}:",
        RegexOptions.Compiled);

    private enum NodeKind
    {
        Text,
        Delimiter,
        Code,
        AutoLink,
        Emphasis,
        Strong,
        Strike,
        Link,
        Image,
    }

    private sealed class Node
    {
        public NodeKind Kind;
        public string Text = string.Empty;
        public Node? Previous;
        public Node? Next;
        public Node? FirstChild;
        public Node? LastChild;
        public char DelimiterChar;
        public int DelimiterLength;
        public bool CanOpen;
        public bool CanClose;
        public string? Url;

        public bool IsContainer =>
            Kind is NodeKind.Emphasis or NodeKind.Strong or NodeKind.Strike or NodeKind.Link or NodeKind.Image;
    }

    private sealed class Delimiter
    {
        public required Node Node { get; init; }
        public Delimiter? Previous;
        public Delimiter? Next;
        public char Character => Node.DelimiterChar;
        public int Length => Node.DelimiterLength;
        public bool CanOpen => Node.CanOpen;
        public bool CanClose => Node.CanClose;
    }

    public static IReadOnlyList<MarkdownInlineSegment> Parse(string text)
    {
        var state = new State(text, 0, text.Length);
        state.Run();
        state.TrimTrailingTextSpaces();
        var result = new List<MarkdownInlineSegment>();
        Flatten(state.Head, bold: false, italic: false, code: false, strike: false, link: false, url: null, result);
        return result;
    }

    private sealed class State
    {
        private readonly string _text;
        private readonly int _start;
        private readonly int _end;
        private Node? _head;
        private Node? _tail;
        private Delimiter? _lastDelimiter;

        public State(string text, int start, int end)
        {
            _text = text;
            _start = start;
            _end = end;
        }

        public Node? Head => _head;

        public void Run()
        {
            Tokenize();
            ProcessEmphasis();
        }

        private void Tokenize()
        {
            var index = _start;
            while (index < _end)
            {
                var character = _text[index];

                if (character == '\\' && index + 1 < _end)
                {
                    var next = _text[index + 1];
                    if (next is '\r' or '\n')
                    {
                        index += 1 + NewlineLength(index + 1);
                        AppendText("\n");
                        index = SkipLineIndent(index);
                        continue;
                    }

                    if (IsAsciiPunctuation(next))
                    {
                        AppendText(next.ToString());
                        index += 2;
                        continue;
                    }

                    AppendText("\\");
                    index++;
                    continue;
                }

                if (character is '\r' or '\n')
                {
                    TrimTrailingSpaces();
                    AppendText("\n");
                    index = SkipLineIndent(index + NewlineLength(index));
                    continue;
                }

                if (character == '`')
                {
                    var run = CountRun(index, '`');
                    var close = FindCodeSpanClose(index + run, run);
                    if (close >= 0)
                    {
                        var raw = _text[(index + run)..close].Replace("\r\n", "\n").Replace('\r', '\n').Replace('\n', ' ');
                        if (raw.Length >= 2 && raw[0] == ' ' && raw[^1] == ' ' && raw.Any(c => c != ' '))
                        {
                            raw = raw[1..^1];
                        }

                        Append(NodeKind.Code).Text = raw;
                        index = close + run;
                        continue;
                    }

                    AppendText(new string('`', run));
                    index += run;
                    continue;
                }

                if (character == '<' &&
                    TryAutoLink(_text, index, _end, out var linkText, out var linkEnd, out var linkUrl))
                {
                    var autoLink = Append(NodeKind.AutoLink);
                    autoLink.Text = linkText;
                    autoLink.Url = linkUrl;
                    index = linkEnd;
                    continue;
                }

                if (character == '!' && index + 1 < _end && _text[index + 1] == '[' &&
                    TryParseLink(_text, index + 1, _end, out var imageLabelEnd, out var imageEnd, out var imageUrl))
                {
                    var (first, last, _) = ParseFragment(index + 2, imageLabelEnd);
                    var image = Append(NodeKind.Image);
                    image.FirstChild = first;
                    image.LastChild = last;
                    image.Url = imageUrl;
                    index = imageEnd;
                    continue;
                }

                if (character == '[' &&
                    TryParseLink(_text, index, _end, out var labelEnd, out var linkEndIndex, out var url))
                {
                    var (first, last, hasLink) = ParseFragment(index + 1, labelEnd);
                    if (!hasLink)
                    {
                        var link = Append(NodeKind.Link);
                        link.FirstChild = first;
                        link.LastChild = last;
                        link.Url = url;
                        index = linkEndIndex;
                        continue;
                    }
                }

                if (character is '*' or '_' or '~')
                {
                    var run = CountRun(index, character);
                    if (character == '~' && run < 2)
                    {
                        AppendText(new string(character, run));
                        index += run;
                        continue;
                    }

                    AppendDelimiter(index, run, character);
                    index += run;
                    continue;
                }

                if (character == '&' &&
                    TryDecodeEntity(_text, index, _end, out var decoded, out var entityEnd))
                {
                    AppendText(decoded);
                    index = entityEnd;
                    continue;
                }

                var runStart = index;
                index++;
                while (index < _end && !IsSpecial(_text[index]))
                {
                    index++;
                }

                AppendText(_text[runStart..index]);
            }
        }

        public void TrimTrailingTextSpaces() => TrimTrailingSpaces();

        private int SkipLineIndent(int index)
        {
            while (index < _end && _text[index] is ' ' or '\t')
            {
                index++;
            }

            return index;
        }

        private static bool IsSpecial(char character) =>
            character is '\\' or '`' or '<' or '!' or '[' or '*' or '_' or '~' or '&' or '\n' or '\r';

        private void AppendDelimiter(int index, int run, char character)
        {
            var before = RuneBefore(index);
            var after = RuneAfter(index + run);
            var beforeWhitespace = before is null || Rune.IsWhiteSpace(before.Value);
            var afterWhitespace = after is null || Rune.IsWhiteSpace(after.Value);
            var beforePunctuation = before is not null && IsUnicodePunctuation(before.Value);
            var afterPunctuation = after is not null && IsUnicodePunctuation(after.Value);
            var leftFlanking = !afterWhitespace && (!afterPunctuation || beforeWhitespace || beforePunctuation);
            var rightFlanking = !beforeWhitespace && (!beforePunctuation || afterWhitespace || afterPunctuation);

            bool canOpen;
            bool canClose;
            if (character == '_')
            {
                canOpen = leftFlanking && (!rightFlanking || beforePunctuation);
                canClose = rightFlanking && (!leftFlanking || afterPunctuation);
            }
            else
            {
                canOpen = leftFlanking;
                canClose = rightFlanking;
            }

            var node = Append(NodeKind.Delimiter);
            node.DelimiterChar = character;
            node.DelimiterLength = run;
            node.CanOpen = canOpen;
            node.CanClose = canClose;
            var delimiter = new Delimiter { Node = node, Previous = _lastDelimiter };
            if (_lastDelimiter is not null)
            {
                _lastDelimiter.Next = delimiter;
            }

            _lastDelimiter = delimiter;
        }

        private static bool IsUnicodePunctuation(Rune rune) => Rune.IsPunctuation(rune) || Rune.IsSymbol(rune);

        private Rune? RuneBefore(int index)
        {
            if (index <= _start)
            {
                return null;
            }

            var previous = index - 1;
            if (char.IsLowSurrogate(_text[previous]) &&
                previous - 1 >= _start &&
                char.IsHighSurrogate(_text[previous - 1]))
            {
                return Rune.DecodeLastFromUtf16(_text.AsSpan(_start, index - _start), out var rune, out _) ==
                       OperationStatus.Done
                    ? rune
                    : null;
            }

            return char.IsSurrogate(_text[previous]) ? null : new Rune(_text[previous]);
        }

        private Rune? RuneAfter(int index)
        {
            if (index >= _end)
            {
                return null;
            }

            if (char.IsHighSurrogate(_text[index]) &&
                index + 1 < _end &&
                char.IsLowSurrogate(_text[index + 1]))
            {
                return Rune.DecodeFromUtf16(_text.AsSpan(index, _end - index), out var rune, out _) ==
                       OperationStatus.Done
                    ? rune
                    : null;
            }

            return char.IsSurrogate(_text[index]) ? null : new Rune(_text[index]);
        }

        private (Node? First, Node? Last, bool HasLink) ParseFragment(int start, int end)
        {
            var fragment = new State(_text, start, end);
            fragment.Run();
            return (fragment._head, fragment._tail, ContainsLink(fragment._head));
        }

        private static bool ContainsLink(Node? first)
        {
            for (var node = first; node is not null; node = node.Next)
            {
                if (node.Kind is NodeKind.Link or NodeKind.AutoLink)
                {
                    return true;
                }

                if (node.IsContainer && ContainsLink(node.FirstChild))
                {
                    return true;
                }
            }

            return false;
        }

        private Node Append(NodeKind kind)
        {
            var node = new Node { Kind = kind };
            if (_tail is not null)
            {
                _tail.Next = node;
                node.Previous = _tail;
            }
            else
            {
                _head = node;
            }

            _tail = node;
            return node;
        }

        private void AppendText(string text)
        {
            if (text.Length == 0)
            {
                return;
            }

            if (_tail is { Kind: NodeKind.Text })
            {
                _tail.Text += text;
                return;
            }

            Append(NodeKind.Text).Text = text;
        }

        private void TrimTrailingSpaces()
        {
            if (_tail is { Kind: NodeKind.Text })
            {
                _tail.Text = _tail.Text.TrimEnd(' ', '\t');
            }
        }

        private int NewlineLength(int index) =>
            _text[index] == '\r' && index + 1 < _end && _text[index + 1] == '\n' ? 2 : 1;

        private int CountRun(int index, char character)
        {
            var end = index;
            while (end < _end && _text[end] == character)
            {
                end++;
            }

            return end - index;
        }

        private int FindCodeSpanClose(int start, int runLength)
        {
            var index = start;
            while (index < _end)
            {
                if (_text[index] != '`')
                {
                    index++;
                    continue;
                }

                var run = CountRun(index, '`');
                if (run == runLength)
                {
                    return index;
                }

                index += run;
            }

            return -1;
        }

        private void ProcessEmphasis()
        {
            var closer = _lastDelimiter;
            while (closer is not null && closer.Previous is not null)
            {
                closer = closer.Previous;
            }

            // Indexed by (closer length % 3) + (closer can open ? 3 : 0), as in cmark-gfm.
            var openersBottom = new Delimiter?[6];
            while (closer is not null)
            {
                if (!closer.CanClose)
                {
                    closer = closer.Next;
                    continue;
                }

                var bottomIndex = (closer.Length % 3) + (closer.CanOpen ? 3 : 0);
                var opener = closer.Previous;
                var openerFound = false;
                while (opener is not null && !ReferenceEquals(opener, openersBottom[bottomIndex]))
                {
                    if (opener.CanOpen && opener.Character == closer.Character && CanMatchDelimiterRuns(opener, closer))
                    {
                        openerFound = true;
                        break;
                    }

                    opener = opener.Previous;
                }

                var oldCloser = closer;
                if (openerFound)
                {
                    closer = InsertEmphasis(opener!, closer);
                }
                else
                {
                    closer = closer.Next;
                }

                if (!openerFound)
                {
                    openersBottom[bottomIndex] = oldCloser.Previous;
                    if (!oldCloser.CanOpen)
                    {
                        RemoveDelimiter(oldCloser);
                    }
                }
            }

            while (_lastDelimiter is not null)
            {
                RemoveDelimiter(_lastDelimiter);
            }
        }

        private static bool CanMatchDelimiterRuns(Delimiter opener, Delimiter closer)
        {
            if (closer.Character == '~')
            {
                return opener.Length >= 2 && closer.Length >= 2;
            }

            // Rule of three: if either run can both open and close, runs whose lengths are not
            // multiples of three must not add up to a multiple of three.
            var oddMatch = (closer.CanOpen || opener.CanClose) &&
                           closer.Length % 3 != 0 &&
                           opener.Length % 3 != 0 &&
                           (closer.Length + opener.Length) % 3 == 0;
            return !oddMatch;
        }

        private Delimiter? InsertEmphasis(Delimiter opener, Delimiter closer)
        {
            var use = closer.Character == '~' || (closer.Length >= 2 && opener.Length >= 2) ? 2 : 1;
            var kind = closer.Character == '~'
                ? NodeKind.Strike
                : use == 2 ? NodeKind.Strong : NodeKind.Emphasis;

            var openerNode = opener.Node;
            var closerNode = closer.Node;
            var emphasis = new Node { Kind = kind };

            // Everything between the delimiter nodes becomes the emphasis content. Save the range
            // before relinking the siblings.
            var firstChild = openerNode.Next;
            var lastChild = closerNode.Previous;
            if (firstChild is not null && !ReferenceEquals(firstChild, closerNode))
            {
                emphasis.FirstChild = firstChild;
                emphasis.LastChild = lastChild;
                firstChild.Previous = null;
                lastChild!.Next = null;
            }

            emphasis.Previous = openerNode;
            emphasis.Next = closerNode;
            openerNode.Next = emphasis;
            closerNode.Previous = emphasis;

            openerNode.DelimiterLength -= use;
            closerNode.DelimiterLength -= use;

            // Delimiters left inside the new emphasis node can no longer match delimiters
            // outside of it (cmark removes them from the delimiter stack here as well).
            var intermediate = opener.Next;
            while (intermediate is not null && !ReferenceEquals(intermediate, closer))
            {
                var nextIntermediate = intermediate.Next;
                RemoveDelimiter(intermediate);
                intermediate = nextIntermediate;
            }

            if (openerNode.DelimiterLength == 0)
            {
                RemoveDelimiter(opener);
                Unlink(openerNode);
            }

            if (closerNode.DelimiterLength == 0)
            {
                var next = closer.Next;
                RemoveDelimiter(closer);
                Unlink(closerNode);
                return next;
            }

            return closer;
        }

        private void RemoveDelimiter(Delimiter delimiter)
        {
            if (delimiter.Previous is not null)
            {
                delimiter.Previous.Next = delimiter.Next;
            }

            if (delimiter.Next is not null)
            {
                delimiter.Next.Previous = delimiter.Previous;
            }
            else if (ReferenceEquals(_lastDelimiter, delimiter))
            {
                _lastDelimiter = delimiter.Previous;
            }

            delimiter.Previous = null;
            delimiter.Next = null;
        }

        private void Unlink(Node node)
        {
            if (node.Previous is not null)
            {
                node.Previous.Next = node.Next;
            }
            else if (ReferenceEquals(_head, node))
            {
                _head = node.Next;
            }

            if (node.Next is not null)
            {
                node.Next.Previous = node.Previous;
            }
            else if (ReferenceEquals(_tail, node))
            {
                _tail = node.Previous;
            }

            node.Previous = null;
            node.Next = null;
        }
    }

    private static void Flatten(
        Node? first,
        bool bold,
        bool italic,
        bool code,
        bool strike,
        bool link,
        string? url,
        List<MarkdownInlineSegment> output)
    {
        var buffer = new StringBuilder();
        void Flush()
        {
            if (buffer.Length == 0)
            {
                return;
            }

            output.Add(new MarkdownInlineSegment(buffer.ToString(), bold, italic, code, strike, link, false, url));
            buffer.Clear();
        }

        for (var node = first; node is not null; node = node.Next)
        {
            switch (node.Kind)
            {
                case NodeKind.Text:
                    buffer.Append(node.Text);
                    break;
                case NodeKind.Delimiter:
                    buffer.Append(node.DelimiterChar, node.DelimiterLength);
                    break;
                case NodeKind.Code:
                    Flush();
                    output.Add(new MarkdownInlineSegment(node.Text, bold, italic, true, strike, link, false, url));
                    break;
                case NodeKind.AutoLink:
                    Flush();
                    output.Add(new MarkdownInlineSegment(node.Text, bold, italic, code, strike, true, false, node.Url));
                    break;
                case NodeKind.Emphasis:
                    Flush();
                    Flatten(node.FirstChild, bold, true, code, strike, link, url, output);
                    break;
                case NodeKind.Strong:
                    Flush();
                    Flatten(node.FirstChild, true, italic, code, strike, link, url, output);
                    break;
                case NodeKind.Strike:
                    Flush();
                    Flatten(node.FirstChild, bold, italic, code, true, link, url, output);
                    break;
                case NodeKind.Link:
                    Flush();
                    Flatten(node.FirstChild, bold, italic, code, strike, true, node.Url, output);
                    break;
                case NodeKind.Image:
                    Flush();
                    Flatten(node.FirstChild, bold, italic, code, strike, true, url, output);
                    break;
            }
        }

        Flush();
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
        if (start >= end || text[start] != '<')
        {
            return false;
        }

        var close = text.IndexOf('>', start + 1);
        if (close < 0 || close >= end)
        {
            return false;
        }

        var inner = text[(start + 1)..close];
        if (inner.Length == 0)
        {
            return false;
        }

        foreach (var character in inner)
        {
            // CommonMark forbids ASCII control characters, space, '<' and '>' inside a URI autolink.
            // Non-ASCII characters (including NBSP) are allowed and are normalized by ExternalLinkPolicy.
            if (character <= ' ' || character == '\u007f' || character == '<')
            {
                return false;
            }
        }

        if (UriSchemeRegex.IsMatch(inner))
        {
            var colon = inner.IndexOf(':');
            var scheme = inner[..colon];
            // TSK-279/282: only URL schemes that ExternalLinkPolicy can open are links in Tasker.
            var allowed = scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
                          scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ||
                          scheme.Equals("mailto", StringComparison.OrdinalIgnoreCase);
            if (!allowed)
            {
                return false;
            }

            linkText = inner;
            linkEnd = close + 1;
            linkUrl = inner;
            return true;
        }

        if (!EmailAutoLinkRegex.IsMatch(inner))
        {
            return false;
        }

        linkText = inner;
        linkEnd = close + 1;
        linkUrl = "mailto:" + inner;
        return true;
    }

    private static bool TryParseLink(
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

            if (character == '`')
            {
                var run = CountRun(text, index, end, '`');
                var close = FindCodeSpanClose(text, index + run, end, run);
                index = close >= 0 ? close + run : index + run;
                continue;
            }

            if (character == '<' && TryAutoLink(text, index, end, out _, out var autoLinkEnd, out _))
            {
                index = autoLinkEnd;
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
                if (character is '\n' or '\r' or '<')
                {
                    return false;
                }

                if (character == '\\' && index + 1 < end && IsAsciiPunctuation(text[index + 1]))
                {
                    builder.Append(text[index + 1]);
                    index += 2;
                    continue;
                }

                if (character == '&' && TryDecodeEntity(text, index, end, out var decoded, out var afterEntity))
                {
                    builder.Append(decoded);
                    index = afterEntity;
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
                if (IsLinkWhitespace(character) || char.IsControl(character))
                {
                    break;
                }

                if (character == '\\' && index + 1 < end && IsAsciiPunctuation(text[index + 1]))
                {
                    builder.Append(text[index + 1]);
                    index += 2;
                    continue;
                }

                if (character == '&' && TryDecodeEntity(text, index, end, out var decoded, out var afterEntity))
                {
                    builder.Append(decoded);
                    index = afterEntity;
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

    private static bool IsLinkWhitespace(char character) =>
        character is ' ' or '\t' or '\n' or '\r' or '\f';

    private static int SkipLinkWhitespace(string text, int index, int end)
    {
        while (index < end && IsLinkWhitespace(text[index]))
        {
            index++;
        }

        return index;
    }

    private static bool TryDecodeEntity(string text, int index, int end, out string decoded, out int next)
    {
        decoded = string.Empty;
        next = index;
        if (index + 1 >= end || text[index] != '&')
        {
            return false;
        }

        if (text[index + 1] == '#')
        {
            var cursor = index + 2;
            var hexadecimal = cursor < end && text[cursor] is 'x' or 'X';
            if (hexadecimal)
            {
                cursor++;
            }

            var digitsStart = cursor;
            var limit = hexadecimal ? 6 : 7;
            while (cursor < end &&
                   cursor - digitsStart < limit &&
                   (hexadecimal ? Uri.IsHexDigit(text[cursor]) : char.IsAsciiDigit(text[cursor])))
            {
                cursor++;
            }

            if (cursor == digitsStart || cursor >= end || text[cursor] != ';')
            {
                return false;
            }

            var value = Convert.ToInt32(text[digitsStart..cursor], hexadecimal ? 16 : 10);
            decoded = value == 0 || value > 0x10FFFF || value is >= 0xD800 and <= 0xDFFF
                ? "\uFFFD"
                : char.ConvertFromUtf32(value);
            next = cursor + 1;
            return true;
        }

        var nameStart = index + 1;
        var position = nameStart;
        if (position >= end || !char.IsAsciiLetter(text[position]))
        {
            return false;
        }

        while (position < end &&
               position - nameStart < 32 &&
               char.IsAsciiLetterOrDigit(text[position]))
        {
            position++;
        }

        if (position - nameStart < 2 || position >= end || text[position] != ';')
        {
            return false;
        }

        var candidate = text[index..(position + 1)];
        if (!HtmlEntities.TryGet(candidate, out var valueDecoded))
        {
            return false;
        }

        decoded = valueDecoded;
        next = position + 1;
        return true;
    }

    private static bool IsAsciiPunctuation(char character) =>
        character is (>= '!' and <= '/') or (>= ':' and <= '@') or (>= '[' and <= '`') or (>= '{' and <= '~');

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
}
