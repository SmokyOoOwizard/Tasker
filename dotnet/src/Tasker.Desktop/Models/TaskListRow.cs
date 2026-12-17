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
    Guid? StatusId = null);
