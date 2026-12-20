namespace Tasker.Desktop.Models;

public sealed record TaskListFieldFilterFieldOption(
    Guid Id,
    string Name,
    string Type,
    Guid? EnumId = null,
    bool IsOwn = false,
    string? Label = null)
{
    public string Key => IsOwn
        ? $"own:{Name.ToLowerInvariant()}:{Type}:{EnumId?.ToString("N") ?? string.Empty}"
        : $"catalog:{Id:D}";

    public string DisplayLabel => Label ?? Name;
}

public sealed record TaskListFieldFilterOperatorOption(string Value, string Label);

public sealed record TaskListFieldFilterValueOption(string Value, string Label);

public sealed record TaskListFieldFilterItem(string Expression, string Text);

public sealed record TaskListQuerySuggestionItem(
    string Kind,
    string Label,
    string Insert,
    int Start,
    int End,
    int Caret,
    string? Detail);
