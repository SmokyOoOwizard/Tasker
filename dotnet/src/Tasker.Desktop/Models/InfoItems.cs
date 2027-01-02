using System.Windows.Input;

namespace Tasker.Desktop.Models;

/// <summary>A read-only block of the project settings or admin panel.</summary>
public sealed class InfoSectionItem
{
    public string Title { get; init; } = string.Empty;

    public string CountText { get; init; } = string.Empty;

    public string EmptyText { get; init; } = "—";

    /// <summary>Optional explanatory line shown under the section title.</summary>
    public string Hint { get; init; } = string.Empty;

    public bool HasHint => Hint.Length > 0;

    public string SettingsKind { get; init; } = string.Empty;

    public string NewLabel { get; init; } = string.Empty;

    public IReadOnlyList<InfoRowItem> Rows { get; init; } = [];

    public IReadOnlyList<InfoRowActionItem> Actions { get; init; } = [];

    public bool HasRows => Rows.Count > 0;

    public bool IsEmpty => Rows.Count == 0;

    public bool HasNewAction => NewLabel.Length > 0 && SettingsKind.Length > 0;

    public bool HasActions => Actions.Count > 0;
}

public sealed class InfoRowItem
{
    public string Title { get; init; } = string.Empty;

    public string Subtitle { get; init; } = string.Empty;

    public string Meta { get; init; } = string.Empty;

    public string ColorHex { get; init; } = "#8B8F99";

    public TaskStatusGlyph? Glyph { get; init; }

    public string SettingsKind { get; init; } = string.Empty;

    public Guid SettingsId { get; init; }

    public IReadOnlyList<InfoRowActionItem> Actions { get; init; } = [];

    public bool HasGlyph => Glyph is not null;

    public bool HasSubtitle => Subtitle.Length > 0;

    public bool HasMeta => Meta.Length > 0;

    public bool HasSettingsActions => SettingsKind.Length > 0 && SettingsId != Guid.Empty;

    public bool HasActions => Actions.Count > 0;
}

/// <summary>A compact action button shown on a settings/admin section or row.</summary>
public sealed class InfoRowActionItem
{
    public string Label { get; init; } = string.Empty;

    /// <summary>Full accessible name; falls back to <see cref="Label"/> when empty.</summary>
    public string AutomationName { get; init; } = string.Empty;

    public ICommand? Command { get; init; }

    public object? CommandParameter { get; init; }

    public bool IsEnabled { get; init; } = true;

    public bool IsDestructive { get; init; }

    public bool IsPrimary { get; init; }
}
