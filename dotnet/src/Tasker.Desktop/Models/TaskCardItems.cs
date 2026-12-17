namespace Tasker.Desktop.Models;

public sealed record TaskCardFieldItem(string Name, string Value);

public sealed record TaskCardLinkItem(string Name, string Reference, string Title);

public sealed record TaskStatusOption(
    Guid Id,
    string Name,
    string ColorHex,
    TaskStatusGlyph Glyph,
    bool IsCurrent);
