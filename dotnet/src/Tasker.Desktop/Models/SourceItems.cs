using System.Windows.Input;
using Avalonia.Media;
using Tasker.Desktop.Controls;

namespace Tasker.Desktop.Models;

/// <summary>Display item of one open source tab in the tab strip.</summary>
public sealed class SourceTabItem
{
    public string Id { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public bool IsActive { get; init; }

    public bool IsServer { get; init; }

    public bool IsLocal => !IsServer;

    public bool HasStatus { get; init; }

    public IBrush? StatusBrush { get; init; }

    public MockupIconKind IconKind { get; init; } = MockupIconKind.Folder;

    public ICommand? ActivateCommand { get; init; }

    public ICommand? CloseCommand { get; init; }

    public string AutomationName { get; init; } = string.Empty;

    public string CloseAutomationName { get; init; } = string.Empty;
}

/// <summary>One row of the «Серверы» screen.</summary>
public sealed class ServerListItem
{
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Url { get; init; } = string.Empty;

    public string StatusText { get; init; } = string.Empty;

    public IBrush? StatusBrush { get; init; }

    public string UserText { get; init; } = string.Empty;

    public bool HasUser { get; init; }

    public bool IsSignedIn { get; init; }

    public bool ShowLogin { get; init; }

    public bool ShowLogout { get; init; }

    public bool ShowRetry { get; init; }

    public ICommand? OpenCommand { get; init; }

    public ICommand? LoginCommand { get; init; }

    public ICommand? LogoutCommand { get; init; }

    public ICommand? EditCommand { get; init; }

    public ICommand? DeleteCommand { get; init; }

    public ICommand? RetryCommand { get; init; }

    public string OpenLabel { get; init; } = string.Empty;

    public string LoginLabel { get; init; } = string.Empty;

    public string LogoutLabel { get; init; } = string.Empty;

    public string EditLabel { get; init; } = string.Empty;

    public string DeleteLabel { get; init; } = string.Empty;

    public string RetryLabel { get; init; } = string.Empty;

    public string AutomationName { get; init; } = string.Empty;
}
