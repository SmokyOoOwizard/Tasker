using Avalonia;
using Avalonia.Media;
using System.Globalization;

namespace Tasker.Desktop.Models;

/// <summary>
/// Status glyph description matching the macOS StatusGlyph: a named icon from the design
/// tokens or a positional progress pie.
/// </summary>
public sealed record TaskStatusGlyph(string? NamedIcon, double Fraction)
{
    public static TaskStatusGlyph Named(string name) => new(name, double.NaN);

    public static TaskStatusGlyph Positional(int index, int count)
    {
        if (index <= 0)
        {
            return Named("dashed");
        }

        var last = count - 1;
        if (last > 0 && index >= last)
        {
            return Named("done");
        }

        return new TaskStatusGlyph(null, last > 0 ? (double)index / last : 0);
    }
}

public sealed record TaskListRow(
    bool IsGroup,
    bool IsTask,
    double Height,
    double DividerOpacity,
    string Title,
    string Reference,
    string DateText,
    string CountText,
    string StatusColorHex,
    TaskStatusGlyph Glyph,
    Guid? TaskId = null,
    Guid? StatusId = null,
    string? GroupKey = null,
    bool IsExpanded = true,
    IReadOnlyList<TaskListChip>? Chips = null,
    int Depth = 0,
    bool HasTreeChildren = false,
    bool IsRepeated = false)
{
    public bool IsCollapsed => !IsExpanded;

    public bool HasChips => Chips is { Count: > 0 };

    public IReadOnlyList<TaskListChip> ChipItems => Chips ?? [];

    public Thickness RowMargin => new(20 + Depth * 18, 0, 20, 0);

    public bool IsTreeIndented => Depth > 0;

    public bool ShowTreeExpanded => HasTreeChildren && IsExpanded;

    public bool ShowTreeCollapsed => HasTreeChildren && !IsExpanded;
}

public enum TaskListSortMode
{
    Default,
    Title,
    Created,
    Updated,
    Status,
    Type,
    Reference,
}

public enum TaskListGroupMode
{
    Status,
    Series,
    Date,
    None,
    Tree,
}

/// <summary>One multi-key sort term; <see cref="Term"/> is the server sort syntax (minus = descending).</summary>
public sealed record TaskListSortKey(string Key, bool Descending)
{
    public string Term => (Descending ? "-" : "") + Key;
}

public sealed record TaskListSortPillItem(string Key, string Name, bool Descending)
{
    public string Arrow => Descending ? "↓" : "↑";

    public string Label => Arrow + " " + Name;
}

public sealed record TaskListSortFieldOption(
    string Key,
    string Name,
    bool IsActive,
    bool Descending,
    int Rank)
{
    public string Arrow => !IsActive ? string.Empty : Descending ? "↓" : "↑";

    public bool HasArrow => IsActive;

    public bool IsRankVisible => IsActive && Rank > 0;

    public string RankText => IsRankVisible ? Rank.ToString(CultureInfo.InvariantCulture) : string.Empty;
}

public sealed record TaskListChip(
    string Text,
    string ColorHex = "",
    bool IsField = false)
{
    private IBrush? _dotBrush;

    public bool HasDot => !string.IsNullOrWhiteSpace(ColorHex);

    public IBrush? DotBrush
    {
        get
        {
            if (!HasDot)
            {
                return null;
            }

            return _dotBrush ??= new SolidColorBrush(Color.Parse(ColorHex));
        }
    }
}

public sealed record TaskListSortOption(
    TaskListSortMode Mode,
    string Name,
    bool IsCurrent);

public sealed record TaskListGroupOption(
    TaskListGroupMode Mode,
    string Name,
    bool IsCurrent);

public sealed record TaskListFilterOption(
    Guid? Id,
    string Name,
    bool IsCurrent);
