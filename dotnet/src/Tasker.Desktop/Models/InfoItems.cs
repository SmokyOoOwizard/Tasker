namespace Tasker.Desktop.Models;

/// <summary>A read-only block of the project settings or admin panel.</summary>
public sealed class InfoSectionItem
{
    public string Title { get; init; } = string.Empty;

    public string CountText { get; init; } = string.Empty;

    public string EmptyText { get; init; } = "—";

    public string SettingsKind { get; init; } = string.Empty;

    public string NewLabel { get; init; } = string.Empty;

    public IReadOnlyList<InfoRowItem> Rows { get; init; } = [];

    public bool HasRows => Rows.Count > 0;

    public bool IsEmpty => Rows.Count == 0;

    public bool HasNewAction => NewLabel.Length > 0 && SettingsKind.Length > 0;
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

    public bool HasGlyph => Glyph is not null;

    public bool HasSubtitle => Subtitle.Length > 0;

    public bool HasMeta => Meta.Length > 0;

    public bool HasSettingsActions => SettingsKind.Length > 0 && SettingsId != Guid.Empty;
}
