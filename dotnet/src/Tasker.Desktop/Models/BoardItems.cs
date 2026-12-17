using System.Windows.Input;

namespace Tasker.Desktop.Models;

public sealed record BoardChoiceItem(
    Guid Id,
    string Name,
    bool IsSelected,
    ICommand? SelectCommand = null);

public sealed record BoardStatusItem(
    Guid Id,
    string Name,
    string ColorHex,
    TaskStatusGlyph Glyph);

public sealed class BoardCardItem
{
    public Guid TaskId { get; init; }

    public string Reference { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string DateText { get; init; } = string.Empty;

    public string StatusColorHex { get; init; } = "#8B8F99";

    public TaskStatusGlyph? StatusGlyph { get; init; }

    public ICommand? OpenCommand { get; init; }
}

public sealed class BoardColumnItem
{
    public Guid Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string CountText { get; init; } = "0";

    public IReadOnlyList<BoardStatusItem> Statuses { get; init; } = [];

    public bool HasStatuses => Statuses.Count > 0;

    public string Query { get; init; } = string.Empty;

    public bool HasQuery => !string.IsNullOrWhiteSpace(Query);

    public IReadOnlyList<BoardCardItem> Cards { get; init; } = [];

    public bool HasCards => Cards.Count > 0;

    public bool IsEmpty => Cards.Count == 0;
}
