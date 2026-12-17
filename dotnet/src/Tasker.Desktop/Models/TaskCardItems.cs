using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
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

    public string Source { get; init; } = string.Empty;

    public bool CanEditDefinition { get; init; }

    public bool CanRemove { get; init; }

    public string EditDefinitionLabel { get; init; } = string.Empty;

    public string RemoveLabel { get; init; } = string.Empty;

    public ICommand? EditDefinitionCommand { get; init; }

    public ICommand? RemoveCommand { get; init; }
}

public sealed record TaskFieldCatalogOption(Guid Id, string Name, string TypeLabel)
{
    public string MenuLabel => $"{Name} · {TypeLabel}";
}

public sealed record TaskFieldTypeOption(string Value, string Name);

public sealed record TaskFieldEnumOption(Guid Id, string Name);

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

public sealed class TaskFieldEditDraftItem : INotifyPropertyChanged
{
    private string _value = string.Empty;
    private DateTime? _dateValue;

    public bool IsDate { get; init; }

    public string Placeholder { get; init; } = string.Empty;

    public ICommand? RemoveCommand { get; init; }

    public Action? Changed { get; set; }

    public string Value
    {
        get => _value;
        set
        {
            var text = value ?? string.Empty;
            if (_value == text)
            {
                return;
            }

            _value = text;
            OnPropertyChanged();
            Changed?.Invoke();
        }
    }

    public DateTime? DateValue
    {
        get => _dateValue;
        set
        {
            if (_dateValue == value)
            {
                return;
            }

            _dateValue = value;
            _value = value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
            OnPropertyChanged(nameof(DateValue));
            OnPropertyChanged(nameof(Value));
            Changed?.Invoke();
        }
    }

    public void InitializeValue(string value)
    {
        _value = value ?? string.Empty;
        _dateValue = DateTime.TryParseExact(
            _value,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date)
            ? date
            : null;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

/// <summary>The view-model surface used by inline reply/edit composers inside the comment tree.</summary>
public interface ITaskCardCommentEditorHost
{
    string CommentReplyDraft { get; set; }

    string CommentEditDraft { get; set; }

    string CommentReplyPlaceholder { get; }

    string CommentReplyHeading { get; }

    string CommentReplySendLabel { get; }

    string CommentReplyCancelHelp { get; }

    string CommentCancelLabel { get; }

    string CommentHintSend { get; }

    string CommentHintSave { get; }

    string CommentSaveLabel { get; }

    bool CanEditComments { get; }

    bool CanSubmitCommentReply { get; }

    bool CanSubmitCommentEdit { get; }

    bool CanBeginCommentAction { get; }

    IRelayCommand CancelCommentReplyCommand { get; }

    IAsyncRelayCommand SendCommentReplyCommand { get; }

    IRelayCommand CancelCommentEditCommand { get; }

    IAsyncRelayCommand SaveCommentEditCommand { get; }
}

/// <summary>A ready-to-bind row of the task comment tree (flattened in server order, with depth).</summary>
public sealed class TaskCardCommentItem
{
    public Guid Id { get; init; }

    public Guid? ParentId { get; init; }

    public int Depth { get; init; }

    public double IndentWidth => Math.Min(Math.Max(Depth, 0), 6) * DesignLayout.TreeIndent;

    /// <summary>The reply composer row sits one level under its target, like the macOS comment tree.</summary>
    public bool IsReplyComposer { get; init; }

    public Guid? ReplyTargetId { get; init; }

    public ITaskCardCommentEditorHost? Host { get; init; }

    public bool IsComment => !IsReplyComposer;

    public double RowIndentWidth => IsReplyComposer
        ? IndentWidth + DesignLayout.TwistyWidth
        : IndentWidth;

    public string AuthorName { get; init; } = string.Empty;

    public string AuthorInitials { get; init; } = string.Empty;

    public bool HasAuthor { get; init; }

    public bool IsAgent { get; init; }

    public bool IsMine { get; init; }

    public bool IsDeleted { get; init; }

    /// <summary>The author header, body and actions are shown (live, not being edited elsewhere).</summary>
    public bool ShowContent { get; init; }

    /// <summary>This own comment is replaced in place by the inline edit composer.</summary>
    public bool IsEditing { get; init; }

    public bool ShowBody => ShowContent && !IsEditing;

    public bool ShowActions => IsComment && ShowContent && !IsEditing;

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
