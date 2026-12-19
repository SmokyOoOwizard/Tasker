using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Tasker.Desktop.Models;

public sealed record BoardEditorStatusInfo(Guid Id, string Name, string ColorHex, IReadOnlyList<Guid> SetIds);

public sealed record BoardEditorSetInfo(Guid Id, string Name);

public sealed class BoardEditorSetOption : INotifyPropertyChanged
{
    private readonly Action<Guid, bool> _changed;
    private bool _isSelected;

    public BoardEditorSetOption(Guid id, string name, bool isSelected, Action<Guid, bool> changed)
    {
        Id = id;
        Name = name;
        _isSelected = isSelected;
        _changed = changed;
    }

    public Guid Id { get; }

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
            _changed(Id, value);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public sealed class BoardEditorStatusOption : INotifyPropertyChanged
{
    private readonly Action<Guid, bool> _changed;
    private bool _isSelected;

    public BoardEditorStatusOption(
        Guid id,
        string name,
        string colorHex,
        bool isSelected,
        Action<Guid, bool> changed)
    {
        Id = id;
        Name = name;
        ColorHex = colorHex;
        _isSelected = isSelected;
        _changed = changed;
    }

    public Guid Id { get; }

    public string Name { get; }

    public string ColorHex { get; }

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
            _changed(Id, value);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public sealed record BoardEditorDropChoice(Guid? StatusId, string Label);

/// <summary>One "status on drop for this set" picker of a board editor column.</summary>
public sealed class BoardEditorDropRule : INotifyPropertyChanged
{
    private readonly Action<Guid, Guid?> _changed;
    private BoardEditorDropChoice _selectedChoice;

    public BoardEditorDropRule(
        Guid setId,
        string setName,
        IReadOnlyList<BoardEditorDropChoice> choices,
        Guid? selectedStatusId,
        Action<Guid, Guid?> changed)
    {
        SetId = setId;
        SetName = setName;
        Choices = choices;
        _selectedChoice = choices.FirstOrDefault(choice => choice.StatusId == selectedStatusId) ?? choices[0];
        _changed = changed;
    }

    public Guid SetId { get; }

    public string SetName { get; }

    public IReadOnlyList<BoardEditorDropChoice> Choices { get; }

    public BoardEditorDropChoice SelectedChoice
    {
        get => _selectedChoice;
        set
        {
            if (value is null || ReferenceEquals(_selectedChoice, value) ||
                _selectedChoice.StatusId == value.StatusId)
            {
                return;
            }

            _selectedChoice = value;
            OnPropertyChanged();
            _changed(SetId, value.StatusId);
        }
    }

    public Guid? SelectedStatusId => _selectedChoice.StatusId;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

/// <summary>Draft of one board column in the editor dialog.</summary>
public sealed class BoardEditorColumnItem : INotifyPropertyChanged
{
    private readonly HashSet<Guid> _selectedStatusIds;
    private readonly Dictionary<Guid, Guid?> _dropBySet;
    private readonly Action _changed;
    private string _name;
    private string _query;
    private bool _canMoveUp;
    private bool _canMoveDown;

    public BoardEditorColumnItem(
        Guid? serverId,
        string name,
        string query,
        IEnumerable<Guid> statusIds,
        IReadOnlyDictionary<Guid, Guid> dropStatuses,
        ICommand moveUpCommand,
        ICommand moveDownCommand,
        ICommand removeCommand,
        Action changed)
    {
        ServerId = serverId;
        _name = name;
        _query = query;
        _selectedStatusIds = statusIds.ToHashSet();
        _dropBySet = dropStatuses.ToDictionary(pair => pair.Key, pair => (Guid?)pair.Value);
        MoveUpCommand = moveUpCommand;
        MoveDownCommand = moveDownCommand;
        RemoveCommand = removeCommand;
        _changed = changed;
    }

    public Guid? ServerId { get; }

    public ICommand MoveUpCommand { get; }

    public ICommand MoveDownCommand { get; }

    public ICommand RemoveCommand { get; }

    public string NameLabel { get; init; } = string.Empty;

    public string QueryLabel { get; init; } = string.Empty;

    public string QueryHint { get; init; } = string.Empty;

    public string StatusesLabel { get; init; } = string.Empty;

    public string NoStatusesLabel { get; init; } = string.Empty;

    public string DropLabel { get; init; } = string.Empty;

    public string MoveUpHelp { get; init; } = string.Empty;

    public string MoveDownHelp { get; init; } = string.Empty;

    public string RemoveHelp { get; init; } = string.Empty;

    public ObservableCollection<BoardEditorStatusOption> StatusOptions { get; } = [];

    public ObservableCollection<BoardEditorDropRule> DropRules { get; } = [];

    public bool HasStatusOptions => StatusOptions.Count > 0;

    public bool HasDropRules => DropRules.Count > 0;

    public bool HasNoStatusOptions => StatusOptions.Count == 0;

    public string Name
    {
        get => _name;
        set
        {
            if (_name == value)
            {
                return;
            }

            _name = value;
            OnPropertyChanged();
            _changed();
        }
    }

    public string Query
    {
        get => _query;
        set
        {
            if (_query == value)
            {
                return;
            }

            _query = value;
            OnPropertyChanged();
            _changed();
        }
    }

    public bool CanMoveUp
    {
        get => _canMoveUp;
        set
        {
            if (_canMoveUp == value)
            {
                return;
            }

            _canMoveUp = value;
            OnPropertyChanged();
        }
    }

    public bool CanMoveDown
    {
        get => _canMoveDown;
        set
        {
            if (_canMoveDown == value)
            {
                return;
            }

            _canMoveDown = value;
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<Guid> SelectedStatusIds => _selectedStatusIds.ToArray();

    public IReadOnlyDictionary<Guid, Guid> SelectedDropStatuses =>
        _dropBySet.Where(pair => pair.Value is Guid).ToDictionary(pair => pair.Key, pair => pair.Value!.Value);

    public void ApplyCatalog(
        IReadOnlyList<BoardEditorStatusInfo> allowedStatuses,
        IReadOnlyList<BoardEditorSetInfo> selectedSets,
        string autoLabel)
    {
        var allowedIds = allowedStatuses.Select(status => status.Id).ToHashSet();
        _selectedStatusIds.RemoveWhere(statusId => !allowedIds.Contains(statusId));
        var selectedSetIds = selectedSets.Select(set => set.Id).ToHashSet();
        foreach (var setId in _dropBySet.Keys.Where(setId => !selectedSetIds.Contains(setId)).ToArray())
        {
            _dropBySet.Remove(setId);
        }

        StatusOptions.Clear();
        foreach (var status in allowedStatuses)
        {
            StatusOptions.Add(new BoardEditorStatusOption(
                status.Id,
                status.Name,
                status.ColorHex,
                _selectedStatusIds.Contains(status.Id),
                ToggleStatus));
        }

        RebuildDropRules(allowedStatuses, selectedSets, autoLabel);
        OnPropertyChanged(nameof(StatusOptions));
        OnPropertyChanged(nameof(HasStatusOptions));
        OnPropertyChanged(nameof(HasNoStatusOptions));
    }

    private void ToggleStatus(Guid statusId, bool selected)
    {
        if (selected)
        {
            _selectedStatusIds.Add(statusId);
        }
        else
        {
            _selectedStatusIds.Remove(statusId);
        }

        RebuildDropRules(
            _lastAllowedStatuses ?? [],
            _lastSets ?? [],
            _lastAutoLabel ?? string.Empty);
        _changed();
    }

    private IReadOnlyList<BoardEditorStatusInfo>? _lastAllowedStatuses;
    private IReadOnlyList<BoardEditorSetInfo>? _lastSets;
    private string? _lastAutoLabel;

    private void RebuildDropRules(
        IReadOnlyList<BoardEditorStatusInfo> allowedStatuses,
        IReadOnlyList<BoardEditorSetInfo> selectedSets,
        string autoLabel)
    {
        _lastAllowedStatuses = allowedStatuses;
        _lastSets = selectedSets;
        _lastAutoLabel = autoLabel;
        DropRules.Clear();
        foreach (var set in selectedSets)
        {
            var choices = new List<BoardEditorDropChoice>
            {
                new(null, autoLabel),
            };
            choices.AddRange(allowedStatuses
                .Where(status => status.SetIds.Contains(set.Id) && _selectedStatusIds.Contains(status.Id))
                .Select(status => new BoardEditorDropChoice(status.Id, status.Name)));
            var selected = _dropBySet.TryGetValue(set.Id, out var previous) && previous is Guid previousId &&
                           choices.Any(choice => choice.StatusId == previousId)
                ? previous
                : null;
            _dropBySet[set.Id] = selected;
            var rule = new BoardEditorDropRule(
                set.Id,
                set.Name,
                choices,
                selected,
                (setId, statusId) => _dropBySet[setId] = statusId);
            DropRules.Add(rule);
        }

        OnPropertyChanged(nameof(DropRules));
        OnPropertyChanged(nameof(HasDropRules));
        OnPropertyChanged(nameof(SelectedDropStatuses));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
