using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Tasker.Desktop.Models;

public enum SettingsCatalog
{
    Statuses,
    StatusSets,
    TaskTypes,
    Series,
    Fields,
    Enums,
    LinkTypes,
}

public sealed record SettingsPickItem(Guid Id, string Name, bool CanMoveUp = false, bool CanMoveDown = false);

public sealed record SettingsTypeAvailableFieldItem(Guid FieldId, string Name, string TypeLabel);

public sealed record SettingsStatusIconOption(string Value, string Name);

public sealed record SettingsOptionItem(Guid Id, string Name);

public sealed class SettingsTypeFieldDraftItem : INotifyPropertyChanged
{
    private bool _required;
    private readonly Action<Guid, bool>? _requiredChanged;

    public SettingsTypeFieldDraftItem(
        Guid fieldId,
        string name,
        string typeLabel,
        bool required,
        bool canMoveUp,
        bool canMoveDown,
        Action<Guid, bool>? requiredChanged = null)
    {
        FieldId = fieldId;
        Name = name;
        TypeLabel = typeLabel;
        _required = required;
        CanMoveUp = canMoveUp;
        CanMoveDown = canMoveDown;
        _requiredChanged = requiredChanged;
    }

    public Guid FieldId { get; }

    public string Name { get; }

    public string TypeLabel { get; }

    public bool Required
    {
        get => _required;
        set
        {
            if (_required == value)
            {
                return;
            }

            _required = value;
            _requiredChanged?.Invoke(FieldId, value);
            OnPropertyChanged();
        }
    }

    public bool CanMoveUp { get; }

    public bool CanMoveDown { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class SettingsEnumValueDraft : INotifyPropertyChanged
{
    private string _name;

    public SettingsEnumValueDraft(Guid? id, string name, bool canMoveUp, bool canMoveDown)
    {
        Id = id;
        _name = name;
        CanMoveUp = canMoveUp;
        CanMoveDown = canMoveDown;
    }

    public Guid? Id { get; }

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
        }
    }

    public bool CanMoveUp { get; }

    public bool CanMoveDown { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
