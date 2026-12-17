using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Tasker.Desktop.Design;

namespace Tasker.Desktop.Models;

public sealed record TaskCardFieldItem(string Name, string Value);

public sealed record TaskCardLinkItem(string Name, string Reference, string Title);

public sealed record TaskStatusOption(
    Guid Id,
    string Name,
    string ColorHex,
    TaskStatusGlyph Glyph,
    bool IsCurrent);

public sealed record TaskTypeOption(Guid Id, string Name, bool IsCurrent);

public sealed record TaskTypeStatusChoice(
    Guid Id,
    string Name,
    string ColorHex,
    TaskStatusGlyph Glyph,
    ICommand? ChooseCommand = null);

/// <summary>A property row in the task card side panel. Clicking the row opens the field editor.</summary>
public sealed class TaskCardFieldEditorItem
{
    public Guid FieldId { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Label { get; init; } = string.Empty;

    public string Value { get; init; } = string.Empty;

    public string Type { get; init; } = string.Empty;

    public bool Required { get; init; }

    public bool IsEmpty { get; init; }

    public bool CanEdit { get; init; }

    public bool IsSelected { get; init; }

    public ICommand? EditCommand { get; init; }
}

public sealed record TaskFieldEditEnumOption(string Value, string Name)
{
    public override string ToString() => Name;
}

public sealed class TaskFieldEnumChoice : INotifyPropertyChanged
{
    private bool _isSelected;

    public TaskFieldEnumChoice(string value, string name, bool isSelected)
    {
        Value = value;
        Name = name;
        _isSelected = isSelected;
    }

    public string Value { get; }

    public string Name { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

/// <summary>A ready-to-bind row of the task comment tree (flattened in server order, with depth).</summary>
public sealed class TaskCardCommentItem
{
    public Guid Id { get; init; }

    public Guid? ParentId { get; init; }

    public int Depth { get; init; }

    public double IndentWidth => Math.Min(Math.Max(Depth, 0), 6) * DesignLayout.TreeIndent;

    public string AuthorName { get; init; } = string.Empty;

    public string AuthorInitials { get; init; } = string.Empty;

    public bool HasAuthor { get; init; }

    public bool IsAgent { get; init; }

    public bool IsMine { get; init; }

    public bool IsDeleted { get; init; }

    /// <summary>The author header, body and actions are shown (live, not being edited elsewhere).</summary>
    public bool ShowContent { get; init; }

    public bool CanEdit => IsMine && !IsDeleted;

    public bool CanDelete => IsMine && !IsDeleted;

    public string Body { get; init; } = string.Empty;

    public string TimeText { get; init; } = string.Empty;

    public bool IsEdited { get; init; }

    public string EditedText { get; init; } = string.Empty;

    public string AgentTagText { get; init; } = string.Empty;

    public string YouTagText { get; init; } = string.Empty;

    public string DeletedText { get; init; } = string.Empty;

    public string ReplyLabel { get; init; } = string.Empty;

    public string EditLabel { get; init; } = string.Empty;

    public string DeleteLabel { get; init; } = string.Empty;

    public IReadOnlyList<string>? Prefixes { get; init; }

    public ICommand? ReplyCommand { get; init; }

    public ICommand? EditCommand { get; init; }

    public ICommand? DeleteCommand { get; init; }

    public ICommand? OpenReferenceCommand { get; init; }
}
