using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.ViewModels;

public partial class MainWindowViewModel
{
    private TaskerSettingsFieldChangeChoice? _pendingSettingsFieldChoice;
    private string? _pendingSettingsTaskTypeRemovedFields;
    private TaskerSettingsEnumRemoval? _pendingSettingsEnumRemoval;

    private bool _settingsCascadeOpen;
    private SettingsCascadeKind _settingsCascadeKind;
    private string _settingsCascadeTitle = string.Empty;
    private string _settingsCascadeMessage = string.Empty;
    private string _settingsCascadeError = string.Empty;
    private string _settingsCascadeModeValue = "clear";
    private SettingsCascadeModeOption? _settingsCascadeSelectedMode;
    private IReadOnlyList<SettingsCascadeModeOption> _settingsCascadeModeOptions = [];
    private IReadOnlyList<SettingsFieldMappingDraft> _settingsFieldMappingDrafts = [];
    private IReadOnlyList<SettingsOptionItem> _settingsEnumRemovalTargetOptions = [];
    private SettingsOptionItem? _settingsSelectedEnumRemovalTarget;
    private TaskerSettingsField? _settingsFieldCascadeOriginal;

    public bool IsSettingsCascadeOpen => _settingsCascadeOpen;

    public bool IsSettingsCascadeFieldConversion => _settingsCascadeOpen && _settingsCascadeKind == SettingsCascadeKind.FieldConversion;

    public bool IsSettingsCascadeTaskTypeRemoval => _settingsCascadeOpen && _settingsCascadeKind == SettingsCascadeKind.TaskTypeFieldRemoval;

    public bool IsSettingsCascadeEnumValueRemoval => _settingsCascadeOpen && _settingsCascadeKind == SettingsCascadeKind.EnumValueRemoval;

    public string SettingsCascadeTitle => _settingsCascadeTitle;

    public string SettingsCascadeMessage => _settingsCascadeMessage;

    public string SettingsCascadeError => _settingsCascadeError;

    public bool HasSettingsCascadeError => _settingsCascadeError.Length > 0;

    public IReadOnlyList<SettingsCascadeModeOption> SettingsCascadeModeOptions => _settingsCascadeModeOptions;

    public SettingsCascadeModeOption? SettingsCascadeSelectedMode
    {
        get => _settingsCascadeSelectedMode;
        set
        {
            if (value is null || ReferenceEquals(_settingsCascadeSelectedMode, value))
            {
                return;
            }

            _settingsCascadeSelectedMode = value;
            _settingsCascadeModeValue = value.Value;
            OnPropertyChanged();
            ClearSettingsCascadeError();
            NotifySettingsCascadeStateChanged();
        }
    }

    public bool IsSettingsCascadeMappingVisible =>
        IsSettingsCascadeFieldConversion && _settingsCascadeModeValue == "map";

    public string SettingsCascadeMappingHint => T(L10nKeys.SettingsChangeMapHint);

    public IReadOnlyList<SettingsFieldMappingDraft> SettingsFieldMappingDrafts => _settingsFieldMappingDrafts;

    public bool HasSettingsFieldMappingDrafts => _settingsFieldMappingDrafts.Count > 0;

    public bool IsSettingsEnumRemovalReassign =>
        IsSettingsCascadeEnumValueRemoval && _settingsCascadeModeValue == "reassign";

    public string SettingsEnumRemovalReplaceLabel => T(L10nKeys.SettingsRemovalReplace);

    public IReadOnlyList<SettingsOptionItem> SettingsEnumRemovalTargetOptions => _settingsEnumRemovalTargetOptions;

    public SettingsOptionItem? SettingsSelectedEnumRemovalTarget
    {
        get => _settingsSelectedEnumRemovalTarget;
        set
        {
            if (value is null || ReferenceEquals(_settingsSelectedEnumRemovalTarget, value))
            {
                return;
            }

            _settingsSelectedEnumRemovalTarget = value;
            OnPropertyChanged();
            ClearSettingsCascadeError();
            NotifySettingsCascadeStateChanged();
        }
    }

    public bool ShowSettingsEnumRemovalNoTarget =>
        IsSettingsEnumRemovalReassign && _settingsEnumRemovalTargetOptions.Count == 0;

    public string SettingsEnumRemovalNoTargetText => T(L10nKeys.SettingsRemovalNoTarget);

    public string SettingsCascadeApplyLabel => T(L10nKeys.SettingsChangeApply);

    public string SettingsCascadeCancelLabel => T(L10nKeys.CommonCancel);

    public bool CanCancelSettingsCascade => _settingsCascadeOpen && !_isSettingsSaving;

    public bool CanApplySettingsCascade
    {
        get
        {
            if (!_settingsCascadeOpen || _isSettingsSaving)
            {
                return false;
            }

            if (_settingsCascadeKind != SettingsCascadeKind.EnumValueRemoval ||
                _settingsCascadeModeValue != "reassign")
            {
                return true;
            }

            return _settingsSelectedEnumRemovalTarget is not null &&
                _settingsEnumRemovalTargetOptions.Count > 0;
        }
    }

    private static readonly string[] SettingsCascadePropertyNames =
    [
        nameof(IsSettingsCascadeOpen), nameof(IsSettingsCascadeFieldConversion),
        nameof(IsSettingsCascadeTaskTypeRemoval), nameof(IsSettingsCascadeEnumValueRemoval),
        nameof(SettingsCascadeTitle), nameof(SettingsCascadeMessage), nameof(SettingsCascadeError),
        nameof(HasSettingsCascadeError), nameof(SettingsCascadeModeOptions),
        nameof(SettingsCascadeSelectedMode), nameof(IsSettingsCascadeMappingVisible),
        nameof(SettingsCascadeMappingHint), nameof(SettingsFieldMappingDrafts),
        nameof(HasSettingsFieldMappingDrafts), nameof(IsSettingsEnumRemovalReassign),
        nameof(SettingsEnumRemovalReplaceLabel), nameof(SettingsEnumRemovalTargetOptions),
        nameof(SettingsSelectedEnumRemovalTarget), nameof(ShowSettingsEnumRemovalNoTarget),
        nameof(SettingsEnumRemovalNoTargetText), nameof(SettingsCascadeApplyLabel),
        nameof(SettingsCascadeCancelLabel), nameof(CanCancelSettingsCascade),
        nameof(CanApplySettingsCascade),
    ];

    private void NotifySettingsCascadeStateChanged()
    {
        foreach (var propertyName in SettingsCascadePropertyNames)
        {
            OnPropertyChanged(propertyName);
        }
    }

    private void NotifySettingsCascadeProperties() => NotifySettingsCascadeStateChanged();

    private void ClearSettingsCascadeError()
    {
        if (_settingsCascadeError.Length == 0)
        {
            return;
        }

        _settingsCascadeError = string.Empty;
        OnPropertyChanged(nameof(SettingsCascadeError));
        OnPropertyChanged(nameof(HasSettingsCascadeError));
    }

    private void FailSettingsCascade(string message)
    {
        _settingsCascadeError = message;
        OnPropertyChanged(nameof(SettingsCascadeError));
        OnPropertyChanged(nameof(HasSettingsCascadeError));
    }

    private void ResetSettingsCascadeState(bool clearPendingChoices)
    {
        _settingsCascadeOpen = false;
        _settingsCascadeKind = SettingsCascadeKind.None;
        _settingsCascadeTitle = string.Empty;
        _settingsCascadeMessage = string.Empty;
        _settingsCascadeError = string.Empty;
        _settingsCascadeModeValue = "clear";
        _settingsCascadeSelectedMode = null;
        _settingsCascadeModeOptions = [];
        _settingsFieldMappingDrafts = [];
        _settingsEnumRemovalTargetOptions = [];
        _settingsSelectedEnumRemovalTarget = null;
        _settingsFieldCascadeOriginal = null;
        if (clearPendingChoices)
        {
            _pendingSettingsFieldChoice = null;
            _pendingSettingsTaskTypeRemovedFields = null;
            _pendingSettingsEnumRemoval = null;
        }
    }

    private void CloseSettingsCascadeState(bool clearPendingChoices)
    {
        ResetSettingsCascadeState(clearPendingChoices);
        NotifySettingsCascadeStateChanged();
    }

    private void OpenFieldConversionCascade(TaskerSettingsField original, string serverMessage)
    {
        _pendingSettingsFieldChoice = null;
        _pendingSettingsTaskTypeRemovedFields = null;
        _pendingSettingsEnumRemoval = null;
        _settingsCascadeKind = SettingsCascadeKind.FieldConversion;
        _settingsFieldCascadeOriginal = original;
        _settingsCascadeTitle = string.Format(T(L10nKeys.SettingsChangeTitle), original.Name);
        _settingsCascadeMessage = T(L10nKeys.SettingsChangePrompt) + "\n" + serverMessage;
        _settingsCascadeError = string.Empty;

        var multipleToSingle = original.Multiple && !_settingsFieldMultipleDraft;
        var toEnum = _settingsSelectedFieldTypeOption?.Value == "enum";
        var modes = new List<SettingsCascadeModeOption>();
        modes.Add(multipleToSingle
            ? new SettingsCascadeModeOption("clear", T(L10nKeys.SettingsChangeSeveralClear))
            : new SettingsCascadeModeOption("clear", T(L10nKeys.SettingsChangeClear)));
        if (multipleToSingle)
        {
            modes.Add(new SettingsCascadeModeOption("keepFirst", T(L10nKeys.SettingsChangeFirst)));
        }

        if (toEnum)
        {
            modes.Add(new SettingsCascadeModeOption("map", T(L10nKeys.SettingsChangeMap)));
        }

        _settingsCascadeModeOptions = modes;
        _settingsCascadeSelectedMode = modes[0];
        _settingsCascadeModeValue = modes[0].Value;
        _settingsFieldMappingDrafts = BuildFieldMappingDrafts(original);
        _settingsEnumRemovalTargetOptions = [];
        _settingsSelectedEnumRemovalTarget = null;
        _settingsCascadeOpen = true;
        NotifySettingsCascadeStateChanged();
    }

    private IReadOnlyList<SettingsFieldMappingDraft> BuildFieldMappingDrafts(TaskerSettingsField original)
    {
        var newEnumId = _settingsSelectedFieldTypeOption?.Value == "enum"
            ? _settingsSelectedFieldEnumOption?.Id
            : null;
        var newEnum = newEnumId is Guid newId
            ? _settingsData?.Enums.FirstOrDefault(item => item.Id == newId)
            : null;
        var targets = new List<SettingsMappingTargetOption>
        {
            new(string.Empty, T(L10nKeys.SettingsChangeByName)),
        };
        if (newEnum is not null)
        {
            targets.AddRange(newEnum.Values.Select(value =>
                new SettingsMappingTargetOption(value.Id.ToString("D"), value.Name)));
        }

        var rows = new List<SettingsFieldMappingDraft>();
        var oldEnum = original.Type == "enum" && original.EnumId is Guid oldEnumId
            ? _settingsData?.Enums.FirstOrDefault(item => item.Id == oldEnumId)
            : null;
        if (oldEnum is not null)
        {
            foreach (var value in oldEnum.Values)
            {
                rows.Add(new SettingsFieldMappingDraft(
                    value.Id.ToString("D"),
                    value.Name,
                    targets,
                    targets[0]));
            }
        }
        else
        {
            var tasks = _snapshot?.TaskList?.Tasks ?? [];
            var values = tasks
                .SelectMany(task => task.Fields?
                    .Where(item => item.FieldId == original.Id)
                    .SelectMany(item => item.Values) ?? [])
                .Where(value => value.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .Take(100)
                .ToArray();
            foreach (var value in values)
            {
                rows.Add(new SettingsFieldMappingDraft(value, value, targets, targets[0]));
            }
        }

        return rows;
    }

    private void OpenTaskTypeRemovalCascade(TaskerSettingsTaskType original, string serverMessage)
    {
        _pendingSettingsFieldChoice = null;
        _pendingSettingsTaskTypeRemovedFields = null;
        _pendingSettingsEnumRemoval = null;
        _settingsCascadeKind = SettingsCascadeKind.TaskTypeFieldRemoval;
        _settingsCascadeTitle = T(L10nKeys.SettingsTypeRemovalTitle);
        var fieldsById = _settingsData?.Fields.ToDictionary(item => item.Id) ?? [];
        var removedNames = original.Fields
            .Where(field => _settingsTypeFieldDrafts.All(draft => draft.FieldId != field.FieldId))
            .Select(field =>
            {
                if (fieldsById.TryGetValue(field.FieldId, out var definition))
                {
                    return definition.Name;
                }

                return field.FieldId.ToString("N")[..8];
            })
            .ToArray();
        _settingsCascadeMessage = string.Format(
            T(L10nKeys.SettingsTypeRemovalBody),
            original.Name,
            removedNames.Length == 0 ? "—" : string.Join(", ", removedNames)) + "\n" + serverMessage;
        _settingsCascadeError = string.Empty;
        _settingsCascadeModeOptions =
        [
            new SettingsCascadeModeOption("keep", T(L10nKeys.SettingsTypeRemovalKeep)),
            new SettingsCascadeModeOption("clear", T(L10nKeys.SettingsTypeRemovalClear)),
        ];
        _settingsCascadeSelectedMode = _settingsCascadeModeOptions[0];
        _settingsCascadeModeValue = _settingsCascadeModeOptions[0].Value;
        _settingsFieldMappingDrafts = [];
        _settingsEnumRemovalTargetOptions = [];
        _settingsSelectedEnumRemovalTarget = null;
        _settingsCascadeOpen = true;
        NotifySettingsCascadeStateChanged();
    }

    private void OpenEnumRemovalCascade(TaskerSettingsEnum original, string serverMessage)
    {
        _pendingSettingsFieldChoice = null;
        _pendingSettingsTaskTypeRemovedFields = null;
        _pendingSettingsEnumRemoval = null;
        _settingsCascadeKind = SettingsCascadeKind.EnumValueRemoval;
        _settingsCascadeTitle = T(L10nKeys.SettingsRemovalTitle);
        _settingsCascadeMessage = serverMessage;
        _settingsCascadeError = string.Empty;
        _settingsCascadeModeOptions =
        [
            new SettingsCascadeModeOption("clear", T(L10nKeys.SettingsRemovalClear)),
            new SettingsCascadeModeOption("reassign", T(L10nKeys.SettingsRemovalReplace)),
        ];
        _settingsCascadeSelectedMode = _settingsCascadeModeOptions[0];
        _settingsCascadeModeValue = _settingsCascadeModeOptions[0].Value;
        var originalValues = original.Values.ToDictionary(value => value.Id);
        _settingsEnumRemovalTargetOptions = _settingsEnumValues
            .Where(value => value.Id is Guid id && originalValues.ContainsKey(id))
            .Select(value => new SettingsOptionItem(
                value.Id!.Value,
                string.IsNullOrWhiteSpace(value.Name)
                    ? originalValues[value.Id!.Value].Name
                    : value.Name.Trim()))
            .ToArray();
        _settingsSelectedEnumRemovalTarget = _settingsEnumRemovalTargetOptions.FirstOrDefault();
        _settingsFieldMappingDrafts = [];
        _settingsCascadeOpen = true;
        NotifySettingsCascadeStateChanged();
    }

    [RelayCommand]
    private void CancelSettingsCascade()
    {
        if (_isSettingsSaving)
        {
            return;
        }

        CloseSettingsCascadeState(clearPendingChoices: true);
        NotifySettingsCrudChanged();
    }

    [RelayCommand]
    private async Task ApplySettingsCascadeAsync()
    {
        if (!CanApplySettingsCascade)
        {
            return;
        }

        switch (_settingsCascadeKind)
        {
            case SettingsCascadeKind.FieldConversion:
                if (_settingsFieldCascadeOriginal is not { } original)
                {
                    return;
                }

                var multipleToSingle = original.Multiple && !_settingsFieldMultipleDraft;
                TaskerSettingsFieldChangeChoice choice;
                if (_settingsCascadeModeValue == "keepFirst")
                {
                    choice = new TaskerSettingsFieldChangeChoice(true, "keepFirst");
                }
                else if (_settingsCascadeModeValue == "map")
                {
                    var mapping = _settingsFieldMappingDrafts
                        .Where(row => row.SelectedTarget.Value.Length > 0)
                        .Select(row => new TaskerSettingsFieldMapping(row.From, row.SelectedTarget.Value))
                        .ToArray();
                    choice = new TaskerSettingsFieldChangeChoice(
                        true,
                        multipleToSingle ? "clear" : null,
                        mapping.Length == 0 ? null : mapping);
                }
                else
                {
                    choice = new TaskerSettingsFieldChangeChoice(
                        true,
                        multipleToSingle ? "clear" : null);
                }

                _pendingSettingsFieldChoice = choice;
                break;
            case SettingsCascadeKind.TaskTypeFieldRemoval:
                _pendingSettingsTaskTypeRemovedFields = _settingsCascadeModeValue;
                break;
            case SettingsCascadeKind.EnumValueRemoval:
                if (_settingsCascadeModeValue == "reassign")
                {
                    if (_settingsSelectedEnumRemovalTarget is not { } target)
                    {
                        FailSettingsCascade(T(L10nKeys.SettingsRemovalNoTarget));
                        return;
                    }

                    _pendingSettingsEnumRemoval = new TaskerSettingsEnumRemoval(false, target.Id);
                }
                else
                {
                    _pendingSettingsEnumRemoval = new TaskerSettingsEnumRemoval(true);
                }

                break;
            default:
                return;
        }

        ResetSettingsCascadeState(clearPendingChoices: false);
        NotifySettingsCascadeStateChanged();
        await SaveSettingsEditorAsync();
    }
}
