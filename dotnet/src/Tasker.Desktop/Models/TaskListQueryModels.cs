namespace Tasker.Desktop.Models;

public sealed record TaskListFieldFilterFieldOption(Guid Id, string Name, string Type, Guid? EnumId = null);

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
