using CommunityToolkit.Mvvm.ComponentModel;
using Tasker.Desktop.Controls;

namespace Tasker.Desktop.Models;

/// <summary>
/// One row of the command palette: a command, a section/project/board shortcut or a task hit.
/// The palette is a single flat, keyboard-navigable list; <see cref="IsSelected"/> is owned by
/// the view model so the row template can highlight the keyboard cursor without a ListBox.
/// </summary>
public sealed partial class PaletteEntry : ObservableObject
{
    public required string Id { get; init; }

    public required string Title { get; init; }

    public string? Reference { get; init; }

    public string? Detail { get; init; }

    public MockupIconKind Icon { get; init; } = MockupIconKind.Search;

    public string Keywords { get; init; } = string.Empty;

    public string? Snippet { get; init; }

    public string? Shortcut { get; init; }

    public bool IsEnabled { get; init; } = true;

    public Action? Run { get; init; }

    [ObservableProperty]
    private bool _isSelected;

    public bool HasReference => !string.IsNullOrEmpty(Reference);

    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    public bool HasSnippet => !string.IsNullOrEmpty(Snippet);

    public bool HasShortcut => !string.IsNullOrEmpty(Shortcut);
}
