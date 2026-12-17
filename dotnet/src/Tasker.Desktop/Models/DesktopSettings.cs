namespace Tasker.Desktop.Models;

public sealed record DesktopSettings
{
    public AppTheme Theme { get; init; } = AppTheme.System;

    public AppLanguage Language { get; init; } = AppLanguage.System;

    public AppSection Section { get; init; } = AppSection.Tasks;

    public bool SidebarVisible { get; init; } = true;

    public string? WorkspacePath { get; init; }

    public Guid? ProjectId { get; init; }

    public bool NotificationsEnabled { get; init; } = true;
}
