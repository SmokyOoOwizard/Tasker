using System.Windows.Input;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.Models;

public sealed class ProjectMemberItem
{
    public Guid UserId { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Email { get; init; }

    public bool IsAgent { get; init; }

    public bool IsAdmin { get; init; }

    public Guid? OwnerId { get; init; }

    public TaskerUserRights? Rights { get; init; }

    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();

    public string RoleText { get; init; } = string.Empty;

    public string DetailText { get; init; } = string.Empty;

    public string RightsText { get; init; } = string.Empty;

    public bool ShowsRights => IsAgent && Rights is not null;

    public bool CanEditRights => IsAgent;

    public ICommand? EditRightsCommand { get; init; }

    public ICommand? RemoveCommand { get; init; }
}

public sealed class ProjectMemberCandidateItem
{
    public Guid UserId { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Email { get; init; }

    public bool IsAgent { get; init; }

    public bool IsAdmin { get; init; }

    public Guid? OwnerId { get; init; }

    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();

    public string DetailText { get; init; } = string.Empty;

    public ICommand? AddCommand { get; init; }
}
