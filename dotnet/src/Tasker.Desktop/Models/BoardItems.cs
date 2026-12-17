using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.Models;

public sealed record BoardChoiceItem(
    Guid Id,
    string Name,
    bool IsSelected,
    ICommand? SelectCommand = null);

/// <summary>
/// One entry of the keyboard/accessibility move menu of a board card. Disabled entries
/// explain why a card cannot be moved instead of leaving the menu empty.
/// </summary>
public sealed record BoardMoveTargetItem(
    Guid TaskId,
    Guid ColumnId,
    string Label,
    ICommand? Command = null,
    bool IsEnabled = true);

public sealed record BoardStatusItem(
    Guid Id,
    string Name,
    string ColorHex,
    TaskStatusGlyph Glyph);

public sealed class BoardCardItem : INotifyPropertyChanged
{
    private bool _isDragging;
    private bool _isMoving;
    private bool _isMoveEnabled;
    private IReadOnlyList<BoardMoveTargetItem> _moveTargets = [];

    public Guid TaskId { get; init; }

    public Guid StatusId { get; set; }

    public Guid TypeId { get; init; }

    public Guid? StatusSetId { get; init; }

    public string Version { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; }

    public string Reference { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string DateText { get; init; } = string.Empty;

    /// <summary>Accessible name and tooltip of the "move card" button.</summary>
    public string MoveLabel { get; init; } = string.Empty;

    public string StatusColorHex { get; set; } = "#8B8F99";

    public TaskStatusGlyph? StatusGlyph { get; set; }

    public ICommand? OpenCommand { get; init; }

    /// <summary>
    /// Target columns for the move menu, computed from the same drop rules the pointer
    /// drag uses. When no column accepts the card the list contains one disabled entry
    /// with the explanation.
    /// </summary>
    public IReadOnlyList<BoardMoveTargetItem> MoveTargets
    {
        get => _moveTargets;
        set
        {
            if (ReferenceEquals(_moveTargets, value))
            {
                return;
            }

            _moveTargets = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasMoveTargets));
        }
    }

    public bool HasMoveTargets => _moveTargets.Any(target => target.IsEnabled);

    /// <summary>False while a move is in flight or when the drop rules allow no target.</summary>
    public bool IsMoveEnabled
    {
        get => _isMoveEnabled;
        set
        {
            if (_isMoveEnabled == value)
            {
                return;
            }

            _isMoveEnabled = value;
            OnPropertyChanged();
        }
    }

    public bool IsDragging
    {
        get => _isDragging;
        set
        {
            if (_isDragging == value)
            {
                return;
            }

            _isDragging = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsDimmed));
        }
    }

    public bool IsMoving
    {
        get => _isMoving;
        set
        {
            if (_isMoving == value)
            {
                return;
            }

            _isMoving = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsDimmed));
        }
    }

    public bool IsDimmed => IsDragging || IsMoving;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public sealed class BoardColumnItem : INotifyPropertyChanged
{
    private bool _isDropTarget;
    private bool _isLoadingMore;

    public Guid Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string CountText { get; init; } = "0";

    /// <summary>All cards in the column (server total), not just the loaded page.</summary>
    public int TotalCount { get; init; }

    public int HiddenCount => Math.Max(0, TotalCount - Cards.Count);

    public bool HasMoreCards => HiddenCount > 0;

    public string ShowAllLabel { get; init; } = string.Empty;

    public ICommand? LoadMoreCommand { get; init; }

    public bool IsLoadingMore
    {
        get => _isLoadingMore;
        set
        {
            if (_isLoadingMore == value)
            {
                return;
            }

            _isLoadingMore = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanLoadMoreCards));
        }
    }

    public bool CanLoadMoreCards => HasMoreCards && !IsLoadingMore;

    public IReadOnlyList<Guid> StatusIds { get; init; } = [];

    public IReadOnlyList<BoardStatusItem> Statuses { get; init; } = [];

    public bool HasStatuses => Statuses.Count > 0;

    public IReadOnlyList<TaskerBoardDropStatus> DropStatuses { get; init; } = [];

    public string Query { get; init; } = string.Empty;

    public bool HasQuery => !string.IsNullOrWhiteSpace(Query);

    public IReadOnlyList<BoardCardItem> Cards { get; init; } = [];

    public bool HasCards => Cards.Count > 0;

    public bool IsEmpty => Cards.Count == 0;

    public bool IsDropTarget
    {
        get => _isDropTarget;
        set
        {
            if (_isDropTarget == value)
            {
                return;
            }

            _isDropTarget = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
