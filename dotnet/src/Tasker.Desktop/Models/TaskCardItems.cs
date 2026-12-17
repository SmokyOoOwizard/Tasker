namespace Tasker.Desktop.Models;

public sealed record TaskCardFieldItem(string Name, string Value);

public sealed record TaskCardLinkItem(string Name, string Reference, string Title);
