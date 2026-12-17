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

public sealed record BoardStatusItem(
    Guid Id,
    string Name,
    string ColorHex,
    TaskStatusGlyph Glyph);

public sealed class BoardCardItem : INotifyPropertyChanged
{
    private bool _isDragging;
    private bool _isMoving;

    public Guid TaskId { get; init; }

    public Guid StatusId { get; set; }

    public Guid TypeId { get; init; }

    public Guid? StatusSetId { get; init; }

    public string Version { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; }

    public string Reference { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string DateText { get; init; } = string.Empty;

    public string StatusColorHex { get; set; } = "#8B8F99";

    public TaskStatusGlyph? StatusGlyph { get; set; }

    public ICommand? OpenCommand { get; init; }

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

    public Guid Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string CountText { get; init; } = "0";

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
