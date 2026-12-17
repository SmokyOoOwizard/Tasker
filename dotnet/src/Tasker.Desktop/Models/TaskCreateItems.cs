using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Tasker.Desktop.Models;

public sealed record TaskCreateTypeOption(Guid Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record TaskCreateStatusOption(
    Guid Id,
    string Name,
    string ColorHex,
    TaskStatusGlyph Glyph)
{
    public override string ToString() => Name;
}

public sealed record TaskCreateTaskReference(
    Guid TaskId,
    string Reference,
    string Title)
{
    public string DisplayText => $"{Reference} — {Title}";

    public override string ToString() => DisplayText;
}

public sealed record TaskCreateLinkOption(
    Guid LinkTypeId,
    string LinkName,
    bool Outward)
{
    public string Label => Outward ? $"{LinkName} →" : $"← {LinkName}";

    public override string ToString() => Label;
}

public sealed record TaskCreateLinkItem(
    Guid LinkTypeId,
    string LinkName,
    bool Outward,
    TaskCreateTaskReference Target,
    ICommand? RemoveCommand = null)
{
    public string DirectionGlyph => Outward ? "→" : "←";

    public string DisplayText => $"{LinkName}: {Target.Reference} — {Target.Title}";
}

public sealed class TaskCreateSeriesItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public Guid Id { get; init; }

    public string Name { get; init; } = string.Empty;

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

/// <summary>An editable field row of the create-task sheet.</summary>
public sealed class TaskCreateFieldItem : INotifyPropertyChanged
{
    private string _value = string.Empty;
    private bool _boolValue;
    private bool _boolTouched;
    private TaskFieldEditEnumOption? _selectedEnumOption;

    public Guid FieldId { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Label { get; init; } = string.Empty;

    public string PropertyLabel => IsBool ? string.Empty : Label;

    public bool ShowsPropertyLabel => !IsBool;

    public string Type { get; init; } = string.Empty;

    public bool Multiple { get; init; }

    public bool Required { get; init; }

    public Guid? EnumId { get; init; }

    public string TypeLabel { get; init; } = string.Empty;

    public string Placeholder { get; init; } = string.Empty;

    public bool IsBool => Type == "bool" && !Multiple;

    public bool IsSingleEnum => Type == "enum" && !Multiple;

    public bool IsMultipleEnum => Type == "enum" && Multiple;

    public bool UsesTextInput => !IsBool && !IsSingleEnum && !IsMultipleEnum;

    public bool AcceptsReturn => UsesTextInput && (Multiple || Type == "string");

    public IReadOnlyList<TaskFieldEditEnumOption> EnumOptions { get; init; } = [];

    public IReadOnlyList<TaskFieldEnumChoice> EnumChoices { get; init; } = [];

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
        }
    }

    public bool BoolValue
    {
        get => _boolValue;
        set
        {
            if (_boolValue == value)
            {
                return;
            }

            _boolValue = value;
            _boolTouched = true;
            OnPropertyChanged();
        }
    }

    public bool BoolTouched => _boolTouched;

    public TaskFieldEditEnumOption? SelectedEnumOption
    {
        get => _selectedEnumOption;
        set
        {
            if (ReferenceEquals(_selectedEnumOption, value))
            {
                return;
            }

            _selectedEnumOption = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
