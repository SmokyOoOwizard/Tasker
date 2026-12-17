using System.Text;

namespace Tasker.Desktop.Services;

public sealed record ServerSentEvent(string Event, string Data);

/// <summary>
/// Incremental Server-Sent Events parser matching the macOS ServerSentEventParser:
/// CR/LF/CRLF line endings, comments, event/data fields and multi-line data.
/// </summary>
public sealed class ServerSentEventParser
{
    private readonly StringBuilder _line = new();
    private readonly StringBuilder _data = new();
    private string _event = string.Empty;
    private bool _hasData;
    private bool _lastWasCarriageReturn;

    public IReadOnlyList<ServerSentEvent> Feed(ReadOnlySpan<char> chunk)
    {
        var events = new List<ServerSentEvent>();
        foreach (var character in chunk)
        {
            if (character == '\n' && _lastWasCarriageReturn)
            {
                _lastWasCarriageReturn = false;
                continue;
            }

            _lastWasCarriageReturn = character == '\r';
            if (character == '\n' || character == '\r')
            {
                var line = _line.ToString();
                _line.Clear();
                if (Process(line) is { } parsed)
                {
                    events.Add(parsed);
                }
            }
            else
            {
                _line.Append(character);
            }
        }

        return events;
    }

    public void Reset()
    {
        _line.Clear();
        _data.Clear();
        _event = string.Empty;
        _hasData = false;
        _lastWasCarriageReturn = false;
    }

    private ServerSentEvent? Process(string line)
    {
        if (line.Length == 0)
        {
            var hasContent = _hasData || _event.Length > 0;
            var result = hasContent
                ? new ServerSentEvent(_event.Length == 0 ? "message" : _event, _data.ToString())
                : null;
            _event = string.Empty;
            _data.Clear();
            _hasData = false;
            return result;
        }

        if (line[0] == ':')
        {
            return null;
        }

        string field;
        string value;
        var colon = line.IndexOf(':');
        if (colon >= 0)
        {
            field = line[..colon];
            value = line[(colon + 1)..];
            if (value.StartsWith(' '))
            {
                value = value[1..];
            }
        }
        else
        {
            field = line;
            value = string.Empty;
        }

        switch (field)
        {
            case "event":
                _event = value;
                break;
            case "data":
                if (_hasData)
                {
                    _data.Append('\n');
                }

                _data.Append(value);
                _hasData = true;
                break;
        }

        return null;
    }
}
