namespace Tasker.Desktop.Models;

public sealed record DesktopSettings
{
    public AppTheme Theme { get; init; } = AppTheme.System;

    public AppLanguage Language { get; init; } = AppLanguage.System;

    public AppSection Section { get; init; } = AppSection.Tasks;

    public bool SidebarVisible { get; init; } = true;

    public string? WorkspacePath { get; init; }

    public Guid? ProjectId { get; init; }

    /// <summary>Per-project task list view state (grouping, sorting, search, filters, collapsed groups).</summary>
    public Dictionary<string, TaskListState>? TaskListStates { get; init; }

    public bool NotificationsEnabled { get; init; } = true;

    /// <summary>Added servers (names/addresses/accounts). Refresh tokens are stored separately.</summary>
    public IReadOnlyList<ServerProfile>? Servers { get; init; }

    /// <summary>Open source tabs: local folders and servers. Older settings have none and migrate to a local tab.</summary>
    public IReadOnlyList<SourceTabState>? SourceTabs { get; init; }

    public string? ActiveSourceTabId { get; init; }
}

/// <summary>The persisted task list controls of one project.</summary>
public sealed record TaskListState
{
    public TaskListGroupMode GroupMode { get; init; } = TaskListGroupMode.Status;

    public TaskListSortMode SortMode { get; init; } = TaskListSortMode.Default;

    public bool SortDescending { get; init; }

    /// <summary>Multi-key sort (macOS TaskSortKey[]); empty means default order.</summary>
    public IReadOnlyList<TaskListSortKey> SortKeys { get; init; } = [];

    public Guid? StatusFilterId { get; init; }

    public Guid? TypeFilterId { get; init; }

    public string SearchQuery { get; init; } = string.Empty;

    public string TaskQuery { get; init; } = string.Empty;

    public IReadOnlyList<string> FieldFilters { get; init; } = [];

    public IReadOnlyList<string> CollapsedGroups { get; init; } = [];

    /// <summary>Task ids explicitly expanded in the Tree view (macOS TaskListPreferences.expanded).</summary>
    public IReadOnlyList<Guid> ExpandedTreeNodes { get; init; } = [];
}
