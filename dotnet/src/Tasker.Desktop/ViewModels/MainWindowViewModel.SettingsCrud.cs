using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.ViewModels;

public partial class MainWindowViewModel
{
    private bool _isSettingsEditorOpen;
    private SettingsCatalog _settingsEditorKind;
    private Guid? _settingsEditingId;
    private string _settingsEditingVersion = string.Empty;
    private bool _isSettingsSaving;
    private string _settingsEditorError = string.Empty;
    private string _settingsActionMessage = string.Empty;

    private bool _settingsDeleteOpen;
    private SettingsCatalog _settingsDeleteKind;
    private Guid _settingsDeleteId;
    private string _settingsDeleteVersion = string.Empty;
    private string _settingsDeleteTitle = string.Empty;
    private string _settingsDeleteMessage = string.Empty;
    private string _settingsDeleteError = string.Empty;
    private bool _isSettingsDeleting;

    private string _settingsNameDraft = string.Empty;
    private string _settingsDescriptionDraft = string.Empty;
    private string _settingsColorDraft = "#2684FF";
    private SettingsStatusIconOption? _settingsSelectedIconOption;
    private IReadOnlyList<SettingsStatusIconOption> _settingsStatusIconOptions = [];
    private string _settingsPrefixDraft = string.Empty;
    private TaskFieldTypeOption? _settingsSelectedFieldTypeOption;
    private IReadOnlyList<TaskFieldTypeOption> _settingsFieldTypeOptions = [];
    private TaskFieldEnumOption? _settingsSelectedFieldEnumOption;
    private IReadOnlyList<TaskFieldEnumOption> _settingsFieldEnumOptions = [];
    private bool _settingsFieldMultipleDraft;
    private SettingsOptionItem? _settingsSelectedStatusSetOption;
    private IReadOnlyList<SettingsOptionItem> _settingsStatusSetOptions = [];
    private string _settingsLinkOutwardDraft = string.Empty;
    private string _settingsLinkInwardDraft = string.Empty;
    private bool _settingsLinkAllowCyclesDraft = true;
    private bool _settingsLinkHierarchicalDraft;
    private string _settingsEnumNewValueDraft = string.Empty;

    private readonly List<Guid> _settingsStatusSetSelectedIds = [];
    private IReadOnlyList<SettingsPickItem> _settingsStatusSetSelected = [];
    private IReadOnlyList<SettingsPickItem> _settingsStatusSetAvailable = [];
    private readonly List<SettingsTypeFieldDraft> _settingsTypeFieldDrafts = [];
    private IReadOnlyList<SettingsTypeFieldDraftItem> _settingsTypeFieldSelected = [];
    private IReadOnlyList<SettingsTypeAvailableFieldItem> _settingsTypeFieldAvailable = [];
    private readonly List<SettingsEnumValueDraft> _settingsEnumValues = [];

    private sealed record SettingsTypeFieldDraft(Guid FieldId, bool Required);

    public bool IsSettingsEditorOpen => _isSettingsEditorOpen;

    public SettingsCatalog? SettingsEditorKind => _isSettingsEditorOpen ? _settingsEditorKind : null;

    public bool IsSettingsEditorStatuses => _isSettingsEditorOpen && _settingsEditorKind == SettingsCatalog.Statuses;

    public bool IsSettingsEditorStatusSets => _isSettingsEditorOpen && _settingsEditorKind == SettingsCatalog.StatusSets;

    public bool IsSettingsEditorTaskTypes => _isSettingsEditorOpen && _settingsEditorKind == SettingsCatalog.TaskTypes;

    public bool IsSettingsEditorSeries => _isSettingsEditorOpen && _settingsEditorKind == SettingsCatalog.Series;

    public bool IsSettingsEditorFields => _isSettingsEditorOpen && _settingsEditorKind == SettingsCatalog.Fields;

    public bool IsSettingsEditorEnums => _isSettingsEditorOpen && _settingsEditorKind == SettingsCatalog.Enums;

    public bool IsSettingsEditorLinkTypes => _isSettingsEditorOpen && _settingsEditorKind == SettingsCatalog.LinkTypes;

    public string SettingsEditorTitle => _settingsEditorKind switch
    {
        SettingsCatalog.Statuses => T(_settingsEditingId is null ? L10nKeys.SettingsStatusNewTitle : L10nKeys.SettingsStatusEditTitle),
        SettingsCatalog.StatusSets => T(_settingsEditingId is null ? L10nKeys.SettingsStatusSetNewTitle : L10nKeys.SettingsStatusSetEditTitle),
        SettingsCatalog.TaskTypes => T(_settingsEditingId is null ? L10nKeys.SettingsTypeNewTitle : L10nKeys.SettingsTypeEditTitle),
        SettingsCatalog.Series => T(_settingsEditingId is null ? L10nKeys.SettingsSeriesNewTitle : L10nKeys.SettingsPageSeries),
        SettingsCatalog.Fields => T(_settingsEditingId is null ? L10nKeys.SettingsFieldNewTitle : L10nKeys.SettingsFieldEditTitle),
        SettingsCatalog.Enums => T(_settingsEditingId is null ? L10nKeys.SettingsEnumNewTitle : L10nKeys.SettingsEnumEditTitle),
        SettingsCatalog.LinkTypes => T(_settingsEditingId is null ? L10nKeys.SettingsLinkTypeNewTitle : L10nKeys.SettingsLinkTypeEditTitle),
        _ => string.Empty,
    };

    public string SettingsEditorLead => _settingsEditorKind switch
    {
        SettingsCatalog.Statuses => T(L10nKeys.SettingsStatusesLead),
        SettingsCatalog.StatusSets => T(L10nKeys.SettingsStatusSetsLead),
        SettingsCatalog.TaskTypes => T(L10nKeys.SettingsTypesLead),
        SettingsCatalog.Series => T(L10nKeys.SettingsSeriesLead),
        SettingsCatalog.Fields => T(L10nKeys.SettingsFieldsLead),
        SettingsCatalog.Enums => T(L10nKeys.SettingsEnumsLead),
        SettingsCatalog.LinkTypes => T(L10nKeys.SettingsLinkTypesLead),
        _ => string.Empty,
    };

    public string SettingsEditorSaveLabel => T(_settingsEditingId is null ? L10nKeys.CommonCreate : L10nKeys.CommonSave);

    public string SettingsEditorCancelLabel => T(L10nKeys.CommonCancel);

    public string SettingsNameLabel => _settingsEditorKind switch
    {
        SettingsCatalog.Statuses => T(L10nKeys.SettingsStatusName),
        SettingsCatalog.StatusSets => T(L10nKeys.SettingsStatusSetName),
        SettingsCatalog.TaskTypes => T(L10nKeys.SettingsTypeName),
        SettingsCatalog.Series => T(L10nKeys.SettingsSeriesName),
        SettingsCatalog.Fields => T(L10nKeys.SettingsFieldName),
        SettingsCatalog.Enums => T(L10nKeys.SettingsEnumName),
        SettingsCatalog.LinkTypes => T(L10nKeys.SettingsLinkName),
        _ => string.Empty,
    };

    public string SettingsDescriptionLabel => _settingsEditorKind == SettingsCatalog.Statuses
        ? T(L10nKeys.SettingsStatusDescription)
        : T(L10nKeys.SettingsTypeDescription);

    public string SettingsStatusColorLabel => T(L10nKeys.SettingsStatusColor);

    public string SettingsStatusIconLabel => T(L10nKeys.SettingsStatusIcon);

    public string SettingsStatusIconAutoHelp => T(L10nKeys.SettingsStatusIconAutoHelp);

    public string SettingsStatusSetPathLabel => T(L10nKeys.SettingsStatusSetPath);

    public string SettingsStatusSetOrderLabel => T(L10nKeys.SettingsStatusSetOrder);

    public string SettingsStatusSetEmptyText => T(L10nKeys.SettingsStatusSetPathEmpty);

    public string SettingsStatusSetAddLabel => T(L10nKeys.SettingsStatusSetAdd);

    public string SettingsStatusSetRemoveLabel => T(L10nKeys.SettingsStatusSetRemove);

    public string SettingsTypeStatusSetLabel => T(L10nKeys.SettingsTypeStatusSet);

    public string SettingsTypeFieldsLabel => T(L10nKeys.SettingsTypeFields);

    public string SettingsTypeNoFieldsText => T(L10nKeys.SettingsTypeNoFields);

    public string SettingsTypeAddFieldLabel => T(L10nKeys.SettingsTypeAddField);

    public string SettingsTypeRemoveLabel => T(L10nKeys.SettingsTypeRemoveField);

    public string SettingsTypeRequiredLabel => T(L10nKeys.SettingsTypeRequired);

    public string SettingsTypeNoStatusSetsText => T(L10nKeys.SettingsTypeNeedSet);

    public string SettingsSeriesPrefixLabel => T(L10nKeys.SettingsSeriesPrefix);

    public string SettingsFieldTypeLabel => T(L10nKeys.SettingsFieldType);

    public string SettingsFieldEnumLabel => T(L10nKeys.SettingsFieldEnum);

    public string SettingsFieldMultipleLabel => T(L10nKeys.SettingsFieldMultiple);

    public string SettingsFieldEnumRequiredText => T(L10nKeys.SettingsFieldEnumRequired);

    public string SettingsEnumValuesLabel => T(L10nKeys.SettingsEnumValues);

    public string SettingsEnumAddLabel => T(L10nKeys.SettingsEnumAdd);

    public string SettingsEnumNewValuePlaceholder => T(L10nKeys.SettingsEnumAddPlaceholder);

    public string SettingsEnumValueRemoveLabel => T(L10nKeys.SettingsEnumRemove);

    public string SettingsEnumValueUpLabel => T(L10nKeys.SettingsEnumUp);

    public string SettingsEnumValueDownLabel => T(L10nKeys.SettingsEnumDown);

    public string SettingsLinkNameLabel => T(L10nKeys.SettingsLinkName);

    public string SettingsLinkOutwardLabel => T(L10nKeys.SettingsLinkOutward);

    public string SettingsLinkInwardLabel => T(L10nKeys.SettingsLinkInward);

    public string SettingsLinkOutwardPlaceholder => T(L10nKeys.SettingsLinkOutwardHint);

    public string SettingsLinkInwardPlaceholder => T(L10nKeys.SettingsLinkInwardHint);

    public string SettingsLinkAllowCyclesLabel => T(L10nKeys.SettingsLinkAllowCycles);

    public string SettingsLinkHierarchicalLabel => T(L10nKeys.SettingsLinkHierarchicalLabel);

    public bool SettingsLinkAllowCyclesEnabled => !_settingsLinkHierarchicalDraft;

    public string SettingsEditorError => _settingsEditorError;

    public bool HasSettingsEditorError => _settingsEditorError.Length > 0;

    public bool IsSettingsSaving => _isSettingsSaving;

    public bool CanSaveSettingsEditor => _isSettingsEditorOpen && !_isSettingsSaving;

    public bool CanCancelSettingsEditor => _isSettingsEditorOpen && !_isSettingsSaving;

    public bool CanEditSettings =>
        IsSettingsReady &&
        _settingsEditorSource is not null &&
        !_isSettingsSaving &&
        !_isSettingsDeleting &&
        !_isSettingsEditorOpen &&
        !_settingsDeleteOpen;

    public string SettingsActionMessage => _settingsActionMessage;

    public bool HasSettingsActionMessage => _settingsActionMessage.Length > 0;

    public string SettingsEditLabel => T(L10nKeys.SettingsEdit);

    public string SettingsDeleteLabel => T(L10nKeys.SettingsDelete);

    public IReadOnlyList<SettingsStatusIconOption> SettingsStatusIconOptions => _settingsStatusIconOptions;

    public IReadOnlyList<TaskFieldTypeOption> SettingsFieldTypeOptions => _settingsFieldTypeOptions;

    public IReadOnlyList<TaskFieldEnumOption> SettingsFieldEnumOptions => _settingsFieldEnumOptions;

    public IReadOnlyList<SettingsOptionItem> SettingsStatusSetOptions => _settingsStatusSetOptions;

    public IReadOnlyList<SettingsPickItem> SettingsStatusSetSelected => _settingsStatusSetSelected;

    public IReadOnlyList<SettingsPickItem> SettingsStatusSetAvailable => _settingsStatusSetAvailable;

    public bool HasSettingsStatusSetSelected => _settingsStatusSetSelected.Count > 0;

    public bool HasSettingsStatusSetAvailable => _settingsStatusSetAvailable.Count > 0;

    public bool SettingsStatusSetSelectedEmpty => _settingsStatusSetSelected.Count == 0;

    public IReadOnlyList<SettingsTypeFieldDraftItem> SettingsTypeFieldSelected => _settingsTypeFieldSelected;

    public IReadOnlyList<SettingsTypeAvailableFieldItem> SettingsTypeFieldAvailable => _settingsTypeFieldAvailable;

    public bool HasSettingsTypeFieldSelected => _settingsTypeFieldSelected.Count > 0;

    public bool HasSettingsTypeFieldAvailable => _settingsTypeFieldAvailable.Count > 0;

    public bool SettingsTypeFieldsEmpty => _settingsTypeFieldSelected.Count == 0;

    public bool SettingsTypeFieldAvailableEmpty => _settingsTypeFieldAvailable.Count == 0;

    public string SettingsTypeFieldAvailableEmptyText => T(L10nKeys.SettingsTypeAllFieldsAdded);

    public bool ShowSettingsTypeNoStatusSets => _settingsEditorKind == SettingsCatalog.TaskTypes && _settingsStatusSetOptions.Count == 0;

    public IReadOnlyList<SettingsEnumValueDraft> SettingsEnumValues => _settingsEnumValues;

    public bool HasSettingsEnumValues => _settingsEnumValues.Count > 0;

    public bool SettingsEnumValuesEmpty => _settingsEnumValues.Count == 0;

    public string SettingsEnumEmptyText => T(L10nKeys.SettingsEnumEmpty);

    public string SettingsFieldEnumOptionsEmptyText => T(L10nKeys.SettingsFieldEnumRequired);

    public bool IsSettingsFieldEnum => _settingsSelectedFieldTypeOption?.Value == "enum";

    public string SettingsNameDraft
    {
        get => _settingsNameDraft;
        set
        {
            if (SetProperty(ref _settingsNameDraft, value))
            {
                ClearSettingsEditorError();
            }
        }
    }

    public string SettingsDescriptionDraft
    {
        get => _settingsDescriptionDraft;
        set
        {
            if (SetProperty(ref _settingsDescriptionDraft, value))
            {
                ClearSettingsEditorError();
            }
        }
    }

    public string SettingsColorDraft
    {
        get => _settingsColorDraft;
        set
        {
            if (SetProperty(ref _settingsColorDraft, value))
            {
                ClearSettingsEditorError();
            }
        }
    }

    public SettingsStatusIconOption? SettingsSelectedIconOption
    {
        get => _settingsSelectedIconOption;
        set
        {
            if (value is null || SetProperty(ref _settingsSelectedIconOption, value))
            {
                ClearSettingsEditorError();
            }
        }
    }

    public string SettingsPrefixDraft
    {
        get => _settingsPrefixDraft;
        set
        {
            if (SetProperty(ref _settingsPrefixDraft, value))
            {
                ClearSettingsEditorError();
            }
        }
    }

    public TaskFieldTypeOption? SettingsSelectedFieldTypeOption
    {
        get => _settingsSelectedFieldTypeOption;
        set
        {
            if (value is null || !SetProperty(ref _settingsSelectedFieldTypeOption, value))
            {
                return;
            }

            ClearSettingsEditorError();
            OnPropertyChanged(nameof(IsSettingsFieldEnum));
        }
    }

    public bool SettingsFieldMultipleDraft
    {
        get => _settingsFieldMultipleDraft;
        set
        {
            if (SetProperty(ref _settingsFieldMultipleDraft, value))
            {
                ClearSettingsEditorError();
            }
        }
    }

    public TaskFieldEnumOption? SettingsSelectedFieldEnumOption
    {
        get => _settingsSelectedFieldEnumOption;
        set
        {
            if (value is null || SetProperty(ref _settingsSelectedFieldEnumOption, value))
            {
                ClearSettingsEditorError();
            }
        }
    }

    public SettingsOptionItem? SettingsSelectedStatusSetOption
    {
        get => _settingsSelectedStatusSetOption;
        set
        {
            if (value is null || SetProperty(ref _settingsSelectedStatusSetOption, value))
            {
                ClearSettingsEditorError();
            }
        }
    }

    public string SettingsLinkOutwardDraft
    {
        get => _settingsLinkOutwardDraft;
        set
        {
            if (SetProperty(ref _settingsLinkOutwardDraft, value))
            {
                ClearSettingsEditorError();
            }
        }
    }

    public string SettingsLinkInwardDraft
    {
        get => _settingsLinkInwardDraft;
        set
        {
            if (SetProperty(ref _settingsLinkInwardDraft, value))
            {
                ClearSettingsEditorError();
            }
        }
    }

    public bool SettingsLinkAllowCyclesDraft
    {
        get => _settingsLinkAllowCyclesDraft;
        set
        {
            if (SetProperty(ref _settingsLinkAllowCyclesDraft, value))
            {
                ClearSettingsEditorError();
            }
        }
    }

    public bool SettingsLinkHierarchicalDraft
    {
        get => _settingsLinkHierarchicalDraft;
        set
        {
            if (!SetProperty(ref _settingsLinkHierarchicalDraft, value))
            {
                return;
            }

            if (value && _settingsLinkAllowCyclesDraft)
            {
                _settingsLinkAllowCyclesDraft = false;
                OnPropertyChanged(nameof(SettingsLinkAllowCyclesDraft));
            }

            OnPropertyChanged(nameof(SettingsLinkAllowCyclesEnabled));
            ClearSettingsEditorError();
        }
    }

    public string SettingsEnumNewValueDraft
    {
        get => _settingsEnumNewValueDraft;
        set
        {
            if (SetProperty(ref _settingsEnumNewValueDraft, value))
            {
                ClearSettingsEditorError();
            }
        }
    }

    public bool IsSettingsDeleteOpen => _settingsDeleteOpen;

    public string SettingsDeleteTitle => _settingsDeleteTitle;

    public string SettingsDeleteMessage => _settingsDeleteMessage;

    public string SettingsDeleteError => _settingsDeleteError;

    public bool HasSettingsDeleteError => _settingsDeleteError.Length > 0;

    public string SettingsDeleteConfirmLabel => T(L10nKeys.SettingsDelete);

    public string SettingsDeleteCancelLabel => T(L10nKeys.CommonCancel);

    public bool IsSettingsDeleting => _isSettingsDeleting;

    public bool CanConfirmSettingsDelete => _settingsDeleteOpen && !_isSettingsDeleting;

    public bool CanCancelSettingsDelete => _settingsDeleteOpen && !_isSettingsDeleting;

    [RelayCommand]
    private void BeginCreateSettings(string? kind)
    {
        if (!CanEditSettings || !TryParseSettingsKind(kind, out var catalog))
        {
            return;
        }

        OpenSettingsEditor(catalog, null);
    }

    [RelayCommand]
    private void EditSettingsRow(InfoRowItem? row)
    {
        if (!CanEditSettings || row is null || !TryParseSettingsKind(row.SettingsKind, out var catalog))
        {
            return;
        }

        OpenSettingsEditor(catalog, row.SettingsId);
    }

    [RelayCommand]
    private void CloseSettingsEditor()
    {
        if (_isSettingsSaving)
        {
            return;
        }

        CloseSettingsEditorState();
        NotifySettingsEditorOpenChanged();
    }

    private bool OpenSettingsEditor(SettingsCatalog catalog, Guid? id)
    {
        if (_settingsData is not { } data || !CanEditSettings)
        {
            return false;
        }

        ResetSettingsCascadeState(clearPendingChoices: true);
        var version = string.Empty;
        var name = string.Empty;
        var description = string.Empty;
        var color = "#2684FF";
        var icon = string.Empty;
        var prefix = string.Empty;
        var fieldType = "string";
        var fieldMultiple = false;
        Guid? fieldEnumId = null;
        Guid? statusSetId = null;
        var linkOutward = string.Empty;
        var linkInward = string.Empty;
        var linkAllowCycles = true;
        var linkHierarchical = false;
        var editing = id is Guid entityId;

        _settingsStatusSetSelectedIds.Clear();
        _settingsTypeFieldDrafts.Clear();
        _settingsEnumValues.Clear();
        _settingsEnumNewValueDraft = string.Empty;
        _settingsStatusIconOptions = BuildSettingsStatusIconOptions();
        _settingsFieldTypeOptions = BuildSettingsFieldTypeOptions();
        _settingsFieldEnumOptions = data.Enums
            .Select(item => new TaskFieldEnumOption(item.Id, item.Name))
            .ToArray();
        _settingsStatusSetOptions = data.StatusSets
            .Select(item => new SettingsOptionItem(item.Id, item.Name))
            .ToArray();

        if (editing)
        {
            switch (catalog)
            {
                case SettingsCatalog.Statuses:
                    var status = data.Statuses.FirstOrDefault(item => item.Id == id);
                    if (status is null) return false;
                    name = status.Name;
                    description = status.Description;
                    color = status.Color;
                    icon = status.Icon;
                    version = status.Version;
                    break;
                case SettingsCatalog.StatusSets:
                    var set = data.StatusSets.FirstOrDefault(item => item.Id == id);
                    if (set is null) return false;
                    name = set.Name;
                    version = set.Version;
                    _settingsStatusSetSelectedIds.AddRange(set.StatusIds.Where(statusId =>
                        data.Statuses.Any(statusItem => statusItem.Id == statusId)));
                    break;
                case SettingsCatalog.TaskTypes:
                    var type = data.TaskTypes.FirstOrDefault(item => item.Id == id);
                    if (type is null) return false;
                    name = type.Name;
                    description = type.Description;
                    statusSetId = type.StatusSetId;
                    version = type.Version;
                    _settingsTypeFieldDrafts.AddRange(type.Fields.Select(item =>
                        new SettingsTypeFieldDraft(item.FieldId, item.Required)));
                    break;
                case SettingsCatalog.Series:
                    var series = data.Series.FirstOrDefault(item => item.Id == id);
                    if (series is null) return false;
                    name = series.Name;
                    prefix = series.Prefix;
                    version = series.Version;
                    break;
                case SettingsCatalog.Fields:
                    var fieldItem = data.Fields.FirstOrDefault(item => item.Id == id);
                    if (fieldItem is null) return false;
                    name = fieldItem.Name;
                    fieldType = fieldItem.Type;
                    fieldMultiple = fieldItem.Multiple;
                    fieldEnumId = fieldItem.EnumId;
                    version = fieldItem.Version;
                    break;
                case SettingsCatalog.Enums:
                    var enumeration = data.Enums.FirstOrDefault(item => item.Id == id);
                    if (enumeration is null) return false;
                    name = enumeration.Name;
                    version = enumeration.Version;
                    _settingsEnumValues.AddRange(enumeration.Values.Select((item, index) =>
                        new SettingsEnumValueDraft(
                            item.Id,
                            item.Name,
                            index > 0,
                            index < enumeration.Values.Count - 1)));
                    break;
                case SettingsCatalog.LinkTypes:
                    var link = data.LinkTypes.FirstOrDefault(item => item.Id == id);
                    if (link is null) return false;
                    name = link.Name;
                    linkOutward = link.OutwardName;
                    linkInward = link.InwardName;
                    linkAllowCycles = link.AllowCycles;
                    linkHierarchical = link.Hierarchical;
                    version = link.Version;
                    break;
            }
        }

        _settingsEditorKind = catalog;
        _settingsEditingId = id;
        _settingsEditingVersion = version;
        _settingsEditorError = string.Empty;
        _settingsActionMessage = string.Empty;
        _settingsNameDraft = name;
        _settingsDescriptionDraft = description;
        _settingsColorDraft = color;
        _settingsSelectedIconOption = _settingsStatusIconOptions.FirstOrDefault(option =>
            string.Equals(option.Value, icon, StringComparison.OrdinalIgnoreCase))
            ?? _settingsStatusIconOptions[0];
        _settingsPrefixDraft = prefix;
        _settingsSelectedFieldTypeOption = _settingsFieldTypeOptions.FirstOrDefault(option =>
            string.Equals(option.Value, fieldType, StringComparison.OrdinalIgnoreCase))
            ?? _settingsFieldTypeOptions.FirstOrDefault(option => option.Value == "string");
        _settingsFieldMultipleDraft = fieldMultiple;
        _settingsSelectedFieldEnumOption = fieldEnumId is Guid enumId
            ? _settingsFieldEnumOptions.FirstOrDefault(option => option.Id == enumId)
            : null;
        _settingsSelectedStatusSetOption = statusSetId is Guid setId
            ? _settingsStatusSetOptions.FirstOrDefault(option => option.Id == setId)
            : null;
        _settingsLinkOutwardDraft = linkOutward;
        _settingsLinkInwardDraft = linkInward;
        _settingsLinkAllowCyclesDraft = linkAllowCycles;
        _settingsLinkHierarchicalDraft = linkHierarchical;

        if (catalog == SettingsCatalog.StatusSets)
        {
            RebuildSettingsStatusSetChoices(data);
        }
        else
        {
            _settingsStatusSetSelected = [];
            _settingsStatusSetAvailable = [];
        }

        if (catalog == SettingsCatalog.TaskTypes)
        {
            RebuildSettingsTypeFieldLists(data);
        }
        else
        {
            _settingsTypeFieldSelected = [];
            _settingsTypeFieldAvailable = [];
        }

        if (catalog == SettingsCatalog.Enums)
        {
            RefreshSettingsEnumValueItems();
        }

        _isSettingsEditorOpen = true;
        NotifySettingsEditorOpenChanged();
        return true;
    }

    private void CloseSettingsEditorState()
    {
        _isSettingsEditorOpen = false;
        _isSettingsSaving = false;
        _settingsEditorError = string.Empty;
        _settingsEditorKind = SettingsCatalog.Statuses;
        _settingsEditingId = null;
        _settingsEditingVersion = string.Empty;
        _settingsStatusSetSelectedIds.Clear();
        _settingsTypeFieldDrafts.Clear();
        _settingsEnumValues.Clear();
        _settingsStatusSetSelected = [];
        _settingsStatusSetAvailable = [];
        _settingsTypeFieldSelected = [];
        _settingsTypeFieldAvailable = [];
        ResetSettingsCascadeState(clearPendingChoices: true);
    }

    private void ClearSettingsEditorError()
    {
        if (_settingsEditorError.Length == 0)
        {
            return;
        }

        _settingsEditorError = string.Empty;
        OnPropertyChanged(nameof(SettingsEditorError));
        OnPropertyChanged(nameof(HasSettingsEditorError));
    }

    private bool FailSettingsEditor(string message)
    {
        _settingsEditorError = message;
        OnPropertyChanged(nameof(SettingsEditorError));
        OnPropertyChanged(nameof(HasSettingsEditorError));
        return false;
    }

    private void NotifySettingsEditorOpenChanged()
    {
        NotifySettingsCrudChanged();
    }

    private void NotifySettingsEditorChanged()
    {
        NotifySettingsCrudChanged();
    }

    private void NotifySettingsCrudChanged()
    {
        foreach (var propertyName in SettingsCrudPropertyNames)
        {
            OnPropertyChanged(propertyName);
        }

        NotifySettingsCascadeProperties();
    }

    private static readonly string[] SettingsCrudPropertyNames =
    [
        nameof(IsSettingsEditorOpen), nameof(SettingsEditorKind), nameof(IsSettingsEditorStatuses),
        nameof(IsSettingsEditorStatusSets), nameof(IsSettingsEditorTaskTypes), nameof(IsSettingsEditorSeries),
        nameof(IsSettingsEditorFields), nameof(IsSettingsEditorEnums), nameof(IsSettingsEditorLinkTypes),
        nameof(SettingsEditorTitle), nameof(SettingsEditorLead), nameof(SettingsEditorSaveLabel),
        nameof(SettingsEditorCancelLabel), nameof(SettingsNameLabel), nameof(SettingsDescriptionLabel),
        nameof(SettingsStatusColorLabel), nameof(SettingsStatusIconLabel), nameof(SettingsStatusIconAutoHelp),
        nameof(SettingsStatusSetPathLabel), nameof(SettingsStatusSetOrderLabel), nameof(SettingsStatusSetEmptyText),
        nameof(SettingsStatusSetAddLabel), nameof(SettingsStatusSetRemoveLabel), nameof(SettingsTypeStatusSetLabel),
        nameof(SettingsTypeFieldsLabel), nameof(SettingsTypeNoFieldsText), nameof(SettingsTypeAddFieldLabel),
        nameof(SettingsTypeRemoveLabel), nameof(SettingsTypeRequiredLabel), nameof(SettingsTypeNoStatusSetsText),
        nameof(SettingsSeriesPrefixLabel), nameof(SettingsFieldTypeLabel), nameof(SettingsFieldEnumLabel),
        nameof(SettingsFieldMultipleLabel), nameof(SettingsFieldEnumRequiredText), nameof(SettingsEnumValuesLabel),
        nameof(SettingsEnumAddLabel), nameof(SettingsEnumNewValuePlaceholder), nameof(SettingsEnumValueRemoveLabel),
        nameof(SettingsEnumValueUpLabel), nameof(SettingsEnumValueDownLabel), nameof(SettingsLinkNameLabel),
        nameof(SettingsLinkOutwardLabel), nameof(SettingsLinkInwardLabel), nameof(SettingsLinkOutwardPlaceholder),
        nameof(SettingsLinkInwardPlaceholder), nameof(SettingsLinkAllowCyclesLabel),
        nameof(SettingsLinkHierarchicalLabel), nameof(SettingsLinkAllowCyclesEnabled), nameof(SettingsEditorError),
        nameof(HasSettingsEditorError), nameof(IsSettingsSaving), nameof(CanSaveSettingsEditor),
        nameof(CanCancelSettingsEditor), nameof(CanEditSettings), nameof(SettingsActionMessage),
        nameof(HasSettingsActionMessage), nameof(SettingsEditLabel), nameof(SettingsDeleteLabel),
        nameof(SettingsStatusIconOptions), nameof(SettingsFieldTypeOptions), nameof(SettingsFieldEnumOptions),
        nameof(SettingsStatusSetOptions), nameof(SettingsStatusSetSelected), nameof(SettingsStatusSetAvailable),
        nameof(HasSettingsStatusSetSelected), nameof(HasSettingsStatusSetAvailable),
        nameof(SettingsStatusSetSelectedEmpty), nameof(SettingsTypeFieldSelected),
        nameof(SettingsTypeFieldAvailable), nameof(HasSettingsTypeFieldSelected),
        nameof(HasSettingsTypeFieldAvailable), nameof(SettingsTypeFieldsEmpty),
        nameof(SettingsTypeFieldAvailableEmpty), nameof(SettingsTypeFieldAvailableEmptyText),
        nameof(ShowSettingsTypeNoStatusSets), nameof(SettingsEnumValues), nameof(HasSettingsEnumValues),
        nameof(SettingsEnumValuesEmpty), nameof(SettingsEnumEmptyText), nameof(SettingsFieldEnumOptionsEmptyText),
        nameof(IsSettingsFieldEnum), nameof(SettingsNameDraft), nameof(SettingsDescriptionDraft),
        nameof(SettingsColorDraft), nameof(SettingsSelectedIconOption), nameof(SettingsPrefixDraft),
        nameof(SettingsSelectedFieldTypeOption), nameof(SettingsFieldMultipleDraft),
        nameof(SettingsSelectedFieldEnumOption), nameof(SettingsSelectedStatusSetOption),
        nameof(SettingsLinkOutwardDraft), nameof(SettingsLinkInwardDraft), nameof(SettingsLinkAllowCyclesDraft),
        nameof(SettingsLinkHierarchicalDraft), nameof(SettingsEnumNewValueDraft), nameof(IsSettingsDeleteOpen),
        nameof(SettingsDeleteTitle), nameof(SettingsDeleteMessage), nameof(SettingsDeleteError),
        nameof(HasSettingsDeleteError), nameof(SettingsDeleteConfirmLabel), nameof(SettingsDeleteCancelLabel),
        nameof(IsSettingsDeleting), nameof(CanConfirmSettingsDelete), nameof(CanCancelSettingsDelete),
        nameof(CanRefreshSettings),
    ];

    private static bool TryParseSettingsKind(string? kind, out SettingsCatalog catalog) =>
        Enum.TryParse(kind, ignoreCase: true, out catalog) &&
        Enum.IsDefined(catalog);

    private IReadOnlyList<SettingsStatusIconOption> BuildSettingsStatusIconOptions() =>
    [
        new("", T(L10nKeys.SettingsStatusIconAuto)),
        new("dashed", T(L10nKeys.SettingsStatusIconNameDashed)),
        new("empty", T(L10nKeys.SettingsStatusIconNameEmpty)),
        new("quarter", T(L10nKeys.SettingsStatusIconNameQuarter)),
        new("half", T(L10nKeys.SettingsStatusIconNameHalf)),
        new("three", T(L10nKeys.SettingsStatusIconNameThree)),
        new("review", T(L10nKeys.SettingsStatusIconNameReview)),
        new("pause", T(L10nKeys.SettingsStatusIconNamePause)),
        new("blocked", T(L10nKeys.SettingsStatusIconNameBlocked)),
        new("done", T(L10nKeys.SettingsStatusIconNameDone)),
        new("cancel", T(L10nKeys.SettingsStatusIconNameCancel)),
        new("flag", T(L10nKeys.SettingsStatusIconNameFlag)),
        new("star", T(L10nKeys.SettingsStatusIconNameStar)),
    ];

    private IReadOnlyList<TaskFieldTypeOption> BuildSettingsFieldTypeOptions() =>
    [
        new("string", T(L10nKeys.TaskDetailTypeString)),
        new("int", T(L10nKeys.TaskDetailTypeInt)),
        new("float", T(L10nKeys.TaskDetailTypeFloat)),
        new("bool", T(L10nKeys.TaskDetailTypeBool)),
        new("date", T(L10nKeys.TaskDetailTypeDate)),
        new("enum", T(L10nKeys.TaskDetailTypeEnum)),
    ];

    private void RebuildSettingsStatusSetChoices(TaskerProjectSettings data)
    {
        var byId = data.Statuses.ToDictionary(item => item.Id);
        var selectedIds = _settingsStatusSetSelectedIds
            .Where(byId.ContainsKey)
            .ToArray();
        _settingsStatusSetSelected = selectedIds
            .Select((statusId, index) => new SettingsPickItem(
                statusId,
                byId[statusId].Name,
                index > 0,
                index < selectedIds.Length - 1))
            .ToArray();
        var selected = _settingsStatusSetSelectedIds.ToHashSet();
        _settingsStatusSetAvailable = data.Statuses
            .Where(status => !selected.Contains(status.Id))
            .Select(status => new SettingsPickItem(status.Id, status.Name))
            .ToArray();
    }

    private void RebuildSettingsTypeFieldLists(TaskerProjectSettings data)
    {
        var fieldsById = data.Fields.ToDictionary(item => item.Id);
        var selected = new List<SettingsTypeFieldDraftItem>(_settingsTypeFieldDrafts.Count);
        for (var index = 0; index < _settingsTypeFieldDrafts.Count; index++)
        {
            var draft = _settingsTypeFieldDrafts[index];
            var name = fieldsById.TryGetValue(draft.FieldId, out var definition)
                ? definition.Name
                : draft.FieldId.ToString("N")[..8];
            var typeLabel = fieldsById.TryGetValue(draft.FieldId, out definition)
                ? FieldTypeLabel(definition.Type, definition.Multiple)
                : string.Empty;
            selected.Add(new SettingsTypeFieldDraftItem(
                draft.FieldId,
                name,
                typeLabel,
                draft.Required,
                index > 0,
                index < _settingsTypeFieldDrafts.Count - 1,
                UpdateSettingsTypeFieldRequired));
        }

        _settingsTypeFieldSelected = selected;
        var selectedIds = _settingsTypeFieldDrafts.Select(item => item.FieldId).ToHashSet();
        _settingsTypeFieldAvailable = data.Fields
            .Where(item => !selectedIds.Contains(item.Id))
            .Select(item => new SettingsTypeAvailableFieldItem(
                item.Id,
                item.Name,
                FieldTypeLabel(item.Type, item.Multiple)))
            .ToArray();
    }

    private void UpdateSettingsTypeFieldRequired(Guid fieldId, bool required)
    {
        var index = _settingsTypeFieldDrafts.FindIndex(item => item.FieldId == fieldId);
        if (index >= 0)
        {
            _settingsTypeFieldDrafts[index] = _settingsTypeFieldDrafts[index] with { Required = required };
        }
    }

    private void RefreshSettingsEnumValueItems()
    {
        var snapshot = _settingsEnumValues
            .Select(item => (item.Id, item.Name))
            .ToArray();
        _settingsEnumValues.Clear();
        for (var index = 0; index < snapshot.Length; index++)
        {
            _settingsEnumValues.Add(new SettingsEnumValueDraft(
                snapshot[index].Id,
                snapshot[index].Name,
                index > 0,
                index < snapshot.Length - 1));
        }
    }

    [RelayCommand]
    private void AddSettingsStatusSetStatus(SettingsPickItem? item)
    {
        if (!CanCancelSettingsEditor || item is null || _settingsData is not { } data)
        {
            return;
        }

        if (!_settingsStatusSetSelectedIds.Contains(item.Id))
        {
            _settingsStatusSetSelectedIds.Add(item.Id);
        }

        RebuildSettingsStatusSetChoices(data);
        ClearSettingsEditorError();
        NotifySettingsEditorChanged();
    }

    [RelayCommand]
    private void RemoveSettingsStatusSetStatus(SettingsPickItem? item)
    {
        if (!CanCancelSettingsEditor || item is null || _settingsData is not { } data)
        {
            return;
        }

        _settingsStatusSetSelectedIds.Remove(item.Id);
        RebuildSettingsStatusSetChoices(data);
        ClearSettingsEditorError();
        NotifySettingsEditorChanged();
    }

    [RelayCommand]
    private void MoveSettingsStatusSetStatusUp(SettingsPickItem? item) =>
        MoveSettingsStatusSetStatus(item, -1);

    [RelayCommand]
    private void MoveSettingsStatusSetStatusDown(SettingsPickItem? item) =>
        MoveSettingsStatusSetStatus(item, 1);

    private void MoveSettingsStatusSetStatus(SettingsPickItem? item, int delta)
    {
        if (!CanCancelSettingsEditor || item is null || _settingsData is not { } data)
        {
            return;
        }

        var index = _settingsStatusSetSelectedIds.IndexOf(item.Id);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _settingsStatusSetSelectedIds.Count)
        {
            return;
        }

        (_settingsStatusSetSelectedIds[index], _settingsStatusSetSelectedIds[target]) =
            (_settingsStatusSetSelectedIds[target], _settingsStatusSetSelectedIds[index]);
        RebuildSettingsStatusSetChoices(data);
        ClearSettingsEditorError();
        NotifySettingsEditorChanged();
    }

    [RelayCommand]
    private void AddSettingsTypeField(SettingsTypeAvailableFieldItem? item)
    {
        if (!CanCancelSettingsEditor || item is null || _settingsData is not { } data)
        {
            return;
        }

        if (_settingsTypeFieldDrafts.All(draft => draft.FieldId != item.FieldId))
        {
            _settingsTypeFieldDrafts.Add(new SettingsTypeFieldDraft(item.FieldId, false));
        }

        RebuildSettingsTypeFieldLists(data);
        ClearSettingsEditorError();
        NotifySettingsEditorChanged();
    }

    [RelayCommand]
    private void RemoveSettingsTypeField(SettingsTypeFieldDraftItem? item)
    {
        if (!CanCancelSettingsEditor || item is null || _settingsData is not { } data)
        {
            return;
        }

        _settingsTypeFieldDrafts.RemoveAll(draft => draft.FieldId == item.FieldId);
        RebuildSettingsTypeFieldLists(data);
        ClearSettingsEditorError();
        NotifySettingsEditorChanged();
    }

    [RelayCommand]
    private void MoveSettingsTypeFieldUp(SettingsTypeFieldDraftItem? item) =>
        MoveSettingsTypeField(item, -1);

    [RelayCommand]
    private void MoveSettingsTypeFieldDown(SettingsTypeFieldDraftItem? item) =>
        MoveSettingsTypeField(item, 1);

    private void MoveSettingsTypeField(SettingsTypeFieldDraftItem? item, int delta)
    {
        if (!CanCancelSettingsEditor || item is null || _settingsData is not { } data)
        {
            return;
        }

        var index = _settingsTypeFieldDrafts.FindIndex(draft => draft.FieldId == item.FieldId);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _settingsTypeFieldDrafts.Count)
        {
            return;
        }

        (_settingsTypeFieldDrafts[index], _settingsTypeFieldDrafts[target]) =
            (_settingsTypeFieldDrafts[target], _settingsTypeFieldDrafts[index]);
        RebuildSettingsTypeFieldLists(data);
        ClearSettingsEditorError();
        NotifySettingsEditorChanged();
    }

    [RelayCommand]
    private void AddSettingsEnumValue()
    {
        if (!CanCancelSettingsEditor)
        {
            return;
        }

        var input = _settingsEnumNewValueDraft;
        var parts = input
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Trim())
            .Where(part => part.Length > 0)
            .ToArray();
        if (parts.Length == 0)
        {
            FailSettingsEditor(T(L10nKeys.SettingsEnumValueEmpty));
            return;
        }

        foreach (var part in parts)
        {
            _settingsEnumValues.Add(new SettingsEnumValueDraft(null, part, false, false));
        }

        _settingsEnumNewValueDraft = string.Empty;
        RefreshSettingsEnumValueItems();
        ClearSettingsEditorError();
        NotifySettingsEditorChanged();
    }

    [RelayCommand]
    private void RemoveSettingsEnumValue(SettingsEnumValueDraft? item)
    {
        if (!CanCancelSettingsEditor || item is null)
        {
            return;
        }

        _settingsEnumValues.Remove(item);
        RefreshSettingsEnumValueItems();
        ClearSettingsEditorError();
        NotifySettingsEditorChanged();
    }

    [RelayCommand]
    private void MoveSettingsEnumValueUp(SettingsEnumValueDraft? item) =>
        MoveSettingsEnumValue(item, -1);

    [RelayCommand]
    private void MoveSettingsEnumValueDown(SettingsEnumValueDraft? item) =>
        MoveSettingsEnumValue(item, 1);

    private void MoveSettingsEnumValue(SettingsEnumValueDraft? item, int delta)
    {
        if (!CanCancelSettingsEditor || item is null)
        {
            return;
        }

        var index = _settingsEnumValues.IndexOf(item);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _settingsEnumValues.Count)
        {
            return;
        }

        (_settingsEnumValues[index], _settingsEnumValues[target]) =
            (_settingsEnumValues[target], _settingsEnumValues[index]);
        RefreshSettingsEnumValueItems();
        ClearSettingsEditorError();
        NotifySettingsEditorChanged();
    }

    [RelayCommand]
    private async Task SaveSettingsEditorAsync()
    {
        if (!CanSaveSettingsEditor ||
            _settingsEditorSource is not { } source ||
            _settingsWorkspaceKey is not { } workspaceKey ||
            _settingsProjectId is not Guid projectId ||
            _settingsData is null)
        {
            return;
        }

        if (!ValidateSettingsEditorDraft())
        {
            return;
        }

        _settingsEditorError = string.Empty;
        _isSettingsSaving = true;
        NotifySettingsEditorChanged();
        try
        {
            var catalog = _settingsEditorKind;
            var name = _settingsNameDraft.Trim();
            var description = _settingsDescriptionDraft;
            var editingId = _settingsEditingId;
            switch (catalog)
            {
                case SettingsCatalog.Statuses:
                    var statusInput = new TaskerSettingsStatusEdit(
                        name,
                        _settingsColorDraft.Trim(),
                        description,
                        _settingsSelectedIconOption?.Value ?? string.Empty);
                    if (editingId is Guid statusId)
                    {
                        await source.UpdateStatusAsync(
                            workspaceKey, projectId, statusId, statusInput, _settingsEditingVersion);
                    }
                    else
                    {
                        await source.CreateStatusAsync(workspaceKey, projectId, statusInput);
                    }

                    break;
                case SettingsCatalog.StatusSets:
                    var setInput = new TaskerSettingsStatusSetEdit(
                        name,
                        _settingsStatusSetSelectedIds.ToArray());
                    if (editingId is Guid setId)
                    {
                        await source.UpdateStatusSetAsync(
                            workspaceKey, projectId, setId, setInput, _settingsEditingVersion);
                    }
                    else
                    {
                        await source.CreateStatusSetAsync(workspaceKey, projectId, setInput);
                    }

                    break;
                case SettingsCatalog.TaskTypes:
                    var typeInput = new TaskerSettingsTaskTypeEdit(
                        name,
                        description,
                        _settingsSelectedStatusSetOption!.Id,
                        _settingsTypeFieldDrafts
                            .Select(draft => new TaskerSettingsTaskTypeField(draft.FieldId, draft.Required))
                            .ToArray(),
                        _pendingSettingsTaskTypeRemovedFields);
                    if (editingId is Guid typeId)
                    {
                        await source.UpdateTaskTypeAsync(
                            workspaceKey, projectId, typeId, typeInput, _settingsEditingVersion);
                    }
                    else
                    {
                        await source.CreateTaskTypeAsync(workspaceKey, projectId, typeInput);
                    }

                    break;
                case SettingsCatalog.Series:
                    var seriesInput = new TaskerSettingsSeriesEdit(name, _settingsPrefixDraft.Trim());
                    if (editingId is Guid seriesId)
                    {
                        await source.UpdateSeriesAsync(
                            workspaceKey, projectId, seriesId, seriesInput, _settingsEditingVersion);
                    }
                    else
                    {
                        await source.CreateSeriesAsync(workspaceKey, projectId, seriesInput);
                    }

                    break;
                case SettingsCatalog.Fields:
                    var selectedType = _settingsSelectedFieldTypeOption?.Value ?? "string";
                    var fieldInput = new TaskerSettingsFieldEdit(
                        name,
                        selectedType,
                        _settingsFieldMultipleDraft,
                        selectedType == "enum" ? _settingsSelectedFieldEnumOption?.Id : null,
                        _pendingSettingsFieldChoice);
                    if (editingId is Guid fieldId)
                    {
                        await source.UpdateFieldAsync(
                            workspaceKey, projectId, fieldId, fieldInput, _settingsEditingVersion);
                    }
                    else
                    {
                        await source.CreateFieldAsync(workspaceKey, projectId, fieldInput);
                    }

                    break;
                case SettingsCatalog.Enums:
                    var enumInput = new TaskerSettingsEnumEdit(
                        name,
                        _settingsEnumValues
                            .Select(item => new TaskerSettingsEnumValueEdit(item.Id, item.Name.Trim()))
                            .ToArray(),
                        _pendingSettingsEnumRemoval);
                    if (editingId is Guid enumId)
                    {
                        await source.UpdateEnumAsync(
                            workspaceKey, projectId, enumId, enumInput, _settingsEditingVersion);
                    }
                    else
                    {
                        await source.CreateEnumAsync(workspaceKey, projectId, enumInput);
                    }

                    break;
                case SettingsCatalog.LinkTypes:
                    var hierarchical = _settingsLinkHierarchicalDraft;
                    var linkInward = _settingsLinkInwardDraft.Trim();
                    if (linkInward.Length == 0)
                    {
                        linkInward = _settingsLinkOutwardDraft.Trim();
                    }

                    var linkInput = new TaskerSettingsLinkTypeEdit(
                        name,
                        _settingsLinkOutwardDraft.Trim(),
                        linkInward,
                        !hierarchical && _settingsLinkAllowCyclesDraft,
                        hierarchical);
                    if (editingId is Guid linkId)
                    {
                        await source.UpdateLinkTypeAsync(
                            workspaceKey, projectId, linkId, linkInput, _settingsEditingVersion);
                    }
                    else
                    {
                        await source.CreateLinkTypeAsync(workspaceKey, projectId, linkInput);
                    }

                    break;
            }

            _isSettingsSaving = false;
            _isSettingsEditorOpen = false;
            _settingsEditorError = string.Empty;
            _settingsEditorKind = SettingsCatalog.Statuses;
            _settingsEditingId = null;
            _settingsEditingVersion = string.Empty;
            _settingsStatusSetSelectedIds.Clear();
            _settingsTypeFieldDrafts.Clear();
            _settingsEnumValues.Clear();
            _settingsStatusSetSelected = [];
            _settingsStatusSetAvailable = [];
            _settingsTypeFieldSelected = [];
            _settingsTypeFieldAvailable = [];
            ResetSettingsCascadeState(clearPendingChoices: true);
            _settingsActionMessage = SettingsSavedMessage(catalog);
            OnPropertyChanged(nameof(IsSettingsEditorOpen));
            OnPropertyChanged(nameof(SettingsEditorKind));
            NotifySettingsCrudChanged();
            await ReloadProjectSettingsAfterMutationAsync();
            NotifySettingsEditorChanged();
        }
        catch (TaskerApiException exception)
        {
            await HandleSettingsEditorApiErrorAsync(exception);
        }
        catch (Exception exception)
        {
            _settingsEditorError = string.Format(T(L10nKeys.SettingsFailed), exception.Message);
        }
        finally
        {
            _isSettingsSaving = false;
            OnPropertyChanged(nameof(IsSettingsSaving));
            OnPropertyChanged(nameof(CanSaveSettingsEditor));
            OnPropertyChanged(nameof(CanCancelSettingsEditor));
            OnPropertyChanged(nameof(CanEditSettings));
            OnPropertyChanged(nameof(SettingsEditorError));
            OnPropertyChanged(nameof(HasSettingsEditorError));
            OnPropertyChanged(nameof(IsSettingsEditorOpen));
            OnPropertyChanged(nameof(SettingsEditorKind));
            OnPropertyChanged(nameof(CanRefreshSettings));
            NotifySettingsCrudChanged();
        }
    }

    private async Task HandleSettingsEditorApiErrorAsync(TaskerApiException exception)
    {
        var cascadeKind = exception.Code switch
        {
            "field.conversionBlocked" when _settingsEditorKind == SettingsCatalog.Fields =>
                SettingsCascadeKind.FieldConversion,
            "taskType.fieldsHaveValues" when _settingsEditorKind == SettingsCatalog.TaskTypes =>
                SettingsCascadeKind.TaskTypeFieldRemoval,
            "enum.valuesInUse" when _settingsEditorKind == SettingsCatalog.Enums =>
                SettingsCascadeKind.EnumValueRemoval,
            _ => SettingsCascadeKind.None,
        };
        if (cascadeKind != SettingsCascadeKind.None && _settingsEditingId is Guid cascadeId)
        {
            await ReloadProjectSettingsAfterMutationAsync();
            if (TryGetSettingsEntityVersion(_settingsEditorKind, cascadeId, out var freshVersion))
            {
                _settingsEditingVersion = freshVersion;
            }

            switch (cascadeKind)
            {
                case SettingsCascadeKind.FieldConversion
                    when _settingsData?.Fields.FirstOrDefault(item => item.Id == cascadeId) is { } originalField:
                    OpenFieldConversionCascade(originalField, exception.Message);
                    break;
                case SettingsCascadeKind.TaskTypeFieldRemoval
                    when _settingsData?.TaskTypes.FirstOrDefault(item => item.Id == cascadeId) is { } originalType:
                    OpenTaskTypeRemovalCascade(originalType, exception.Message);
                    break;
                case SettingsCascadeKind.EnumValueRemoval
                    when _settingsData?.Enums.FirstOrDefault(item => item.Id == cascadeId) is { } originalEnum:
                    OpenEnumRemovalCascade(originalEnum, exception.Message);
                    break;
                default:
                    cascadeKind = SettingsCascadeKind.None;
                    break;
            }

            if (cascadeKind != SettingsCascadeKind.None)
            {
                _settingsEditorError = string.Format(T(L10nKeys.SettingsFailed), exception.Message);
                NotifySettingsEditorChanged();
                return;
            }
        }

        if (exception.StatusCode == 409 || exception.Code == "entity.modified")
        {
            await ReloadProjectSettingsAfterMutationAsync();
            if (_settingsEditingId is Guid id &&
                TryGetSettingsEntityVersion(_settingsEditorKind, id, out var version))
            {
                _settingsEditingVersion = version;
            }

            _settingsEditorError = exception.Code == "entity.modified"
                ? T(L10nKeys.SettingsConflictRetry)
                : string.Format(T(L10nKeys.SettingsFailed), exception.Message);
        }
        else
        {
            if (exception.StatusCode == 404 || exception.Code == "entity.notFound")
            {
                await ReloadProjectSettingsAfterMutationAsync();
            }

            _settingsEditorError = string.Format(T(L10nKeys.SettingsFailed), exception.Message);
        }

        NotifySettingsEditorChanged();
    }

    private bool ValidateSettingsEditorDraft()
    {
        if (_settingsData is not { } data)
        {
            return FailSettingsEditor(T(L10nKeys.SettingsEmpty));
        }

        var name = _settingsNameDraft.Trim();
        var editingId = _settingsEditingId;
        switch (_settingsEditorKind)
        {
            case SettingsCatalog.Statuses:
                if (name.Length == 0)
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsStatusNameRequired));
                }

                if (data.Statuses.Any(item => item.Id != editingId && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsStatusNameTaken));
                }

                if (!Regex.IsMatch(_settingsColorDraft.Trim(), "^#[0-9A-Fa-f]{6}$"))
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsStatusColorInvalid));
                }

                break;
            case SettingsCatalog.StatusSets:
                if (name.Length == 0)
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsStatusSetNameRequired));
                }

                if (data.StatusSets.Any(item => item.Id != editingId && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsStatusSetNameTaken));
                }

                if (_settingsStatusSetSelectedIds.Count == 0)
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsStatusSetNeedStatus));
                }

                break;
            case SettingsCatalog.TaskTypes:
                if (name.Length == 0)
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsTypeNameRequired));
                }

                if (data.TaskTypes.Any(item => item.Id != editingId && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsTypeNameTaken));
                }

                if (_settingsSelectedStatusSetOption is null ||
                    data.StatusSets.All(item => item.Id != _settingsSelectedStatusSetOption.Id))
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsTypeNeedSet));
                }

                break;
            case SettingsCatalog.Series:
                if (name.Length == 0)
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsSeriesNameRequired));
                }

                var prefix = _settingsPrefixDraft.Trim();
                if (prefix.Length is 0 or > 20 || !prefix.All(char.IsAsciiLetterOrDigit))
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsSeriesPrefixInvalid));
                }

                if (data.Series.Any(item => item.Id != editingId && string.Equals(item.Prefix, prefix, StringComparison.Ordinal)))
                {
                    return FailSettingsEditor(string.Format(T(L10nKeys.SettingsSeriesPrefixTaken), prefix));
                }

                break;
            case SettingsCatalog.Fields:
                if (name.Length == 0 ||
                    !name.All(c => char.IsLetterOrDigit(c) ||
                        char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark))
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsFieldNameInvalid));
                }

                if (data.Fields.Any(item => item.Id != editingId && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsFieldNameTaken));
                }

                var fieldType = _settingsSelectedFieldTypeOption?.Value;
                if (fieldType is not ("string" or "int" or "float" or "bool" or "date" or "enum"))
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsFieldNameInvalid));
                }

                if (fieldType == "enum" &&
                    (_settingsSelectedFieldEnumOption is null ||
                     data.Enums.All(item => item.Id != _settingsSelectedFieldEnumOption.Id)))
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsFieldEnumRequired));
                }

                break;
            case SettingsCatalog.Enums:
                if (name.Length == 0)
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsEnumNameRequired));
                }

                if (data.Enums.Any(item => item.Id != editingId && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsEnumNameTaken));
                }

                if (_settingsEnumValues.Count == 0)
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsEnumNeedValue));
                }

                var seenValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var value in _settingsEnumValues)
                {
                    var valueName = value.Name.Trim();
                    if (valueName.Length == 0)
                    {
                        return FailSettingsEditor(T(L10nKeys.SettingsEnumValueEmpty));
                    }

                    if (!seenValues.Add(valueName))
                    {
                        return FailSettingsEditor(string.Format(T(L10nKeys.SettingsEnumValueRepeats), valueName));
                    }
                }

                break;
            case SettingsCatalog.LinkTypes:
                var outward = _settingsLinkOutwardDraft.Trim();
                var inward = _settingsLinkInwardDraft.Trim();
                if (name.Length == 0 || outward.Length == 0)
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsLinkRequired));
                }

                if (data.LinkTypes.Any(item => item.Id != editingId && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsLinkNameTaken));
                }

                if (_settingsLinkHierarchicalDraft &&
                    (inward.Length == 0 || string.Equals(inward, outward, StringComparison.OrdinalIgnoreCase)))
                {
                    return FailSettingsEditor(T(L10nKeys.SettingsLinkHierarchicalSides));
                }

                break;
        }

        return true;
    }

    [RelayCommand]
    private void RequestDeleteSettingsRow(InfoRowItem? row)
    {
        if (!CanEditSettings || row is null || !TryParseSettingsKind(row.SettingsKind, out var catalog) ||
            !TryGetSettingsEntityVersion(catalog, row.SettingsId, out var version))
        {
            return;
        }

        _settingsDeleteKind = catalog;
        _settingsDeleteId = row.SettingsId;
        _settingsDeleteVersion = version;
        _settingsDeleteError = string.Empty;
        _settingsActionMessage = string.Empty;
        _settingsDeleteTitle = catalog switch
        {
            SettingsCatalog.Statuses => T(L10nKeys.SettingsStatusDeleteTitle),
            SettingsCatalog.StatusSets => T(L10nKeys.SettingsStatusSetDeleteTitle),
            SettingsCatalog.TaskTypes => T(L10nKeys.SettingsTypeDeleteTitle),
            SettingsCatalog.Series => T(L10nKeys.SettingsSeriesDeleteTitle),
            SettingsCatalog.Fields => T(L10nKeys.SettingsFieldDeleteTitle),
            SettingsCatalog.Enums => T(L10nKeys.SettingsEnumDeleteTitle),
            SettingsCatalog.LinkTypes => T(L10nKeys.SettingsLinkTypeDeleteTitle),
            _ => string.Empty,
        };
        _settingsDeleteMessage = catalog switch
        {
            SettingsCatalog.Statuses => string.Format(T(L10nKeys.SettingsStatusDeleteBody), row.Title),
            SettingsCatalog.StatusSets => string.Format(T(L10nKeys.SettingsStatusSetDeleteBody), row.Title),
            SettingsCatalog.TaskTypes => string.Format(T(L10nKeys.SettingsTypeDeleteBody), row.Title),
            SettingsCatalog.Series => string.Format(
                T(L10nKeys.SettingsSeriesDeleteSimpleBody),
                string.IsNullOrWhiteSpace(row.Subtitle) ? row.Title : row.Subtitle),
            SettingsCatalog.Fields => string.Format(T(L10nKeys.SettingsFieldDeleteBody), row.Title),
            SettingsCatalog.Enums => string.Format(T(L10nKeys.SettingsEnumDeleteBody), row.Title),
            SettingsCatalog.LinkTypes => string.Format(T(L10nKeys.SettingsLinkTypeDeleteBody), row.Title),
            _ => string.Empty,
        };
        _settingsDeleteOpen = true;
        NotifySettingsDeleteStateChanged();
    }

    [RelayCommand]
    private void CancelSettingsDelete()
    {
        if (_isSettingsDeleting)
        {
            return;
        }

        _settingsDeleteOpen = false;
        _settingsDeleteError = string.Empty;
        NotifySettingsDeleteStateChanged();
    }

    [RelayCommand]
    private async Task ConfirmSettingsDeleteAsync()
    {
        if (!CanConfirmSettingsDelete ||
            _settingsEditorSource is not { } source ||
            _settingsWorkspaceKey is not { } workspaceKey ||
            _settingsProjectId is not Guid projectId)
        {
            return;
        }

        _isSettingsDeleting = true;
        _settingsDeleteError = string.Empty;
        NotifySettingsDeleteStateChanged();
        try
        {
            var catalog = _settingsDeleteKind;
            switch (catalog)
            {
                case SettingsCatalog.Statuses:
                    await source.DeleteStatusAsync(workspaceKey, projectId, _settingsDeleteId, _settingsDeleteVersion);
                    break;
                case SettingsCatalog.StatusSets:
                    await source.DeleteStatusSetAsync(workspaceKey, projectId, _settingsDeleteId, _settingsDeleteVersion);
                    break;
                case SettingsCatalog.TaskTypes:
                    await source.DeleteTaskTypeAsync(workspaceKey, projectId, _settingsDeleteId, _settingsDeleteVersion);
                    break;
                case SettingsCatalog.Series:
                    await source.DeleteSeriesAsync(workspaceKey, projectId, _settingsDeleteId, _settingsDeleteVersion);
                    break;
                case SettingsCatalog.Fields:
                    await source.DeleteFieldAsync(workspaceKey, projectId, _settingsDeleteId, _settingsDeleteVersion);
                    break;
                case SettingsCatalog.Enums:
                    await source.DeleteEnumAsync(workspaceKey, projectId, _settingsDeleteId, _settingsDeleteVersion);
                    break;
                case SettingsCatalog.LinkTypes:
                    await source.DeleteLinkTypeAsync(workspaceKey, projectId, _settingsDeleteId, _settingsDeleteVersion);
                    break;
            }

            _isSettingsDeleting = false;
            _settingsDeleteOpen = false;
            _settingsActionMessage = SettingsDeletedMessage(catalog);
            OnPropertyChanged(nameof(IsSettingsDeleteOpen));
            NotifySettingsCrudChanged();
            await ReloadProjectSettingsAfterMutationAsync();
            NotifySettingsDeleteStateChanged();
        }
        catch (TaskerApiException exception)
        {
            if (exception.StatusCode == 409 || exception.Code == "entity.modified")
            {
                await ReloadProjectSettingsAfterMutationAsync();
                if (TryGetSettingsEntityVersion(_settingsDeleteKind, _settingsDeleteId, out var freshVersion))
                {
                    _settingsDeleteVersion = freshVersion;
                }

                _settingsDeleteError = exception.Code == "entity.modified"
                    ? T(L10nKeys.SettingsConflictRetry)
                    : string.Format(T(L10nKeys.SettingsFailed), exception.Message);
            }
            else
            {
                if (exception.StatusCode == 404 || exception.Code == "entity.notFound")
                {
                    await ReloadProjectSettingsAfterMutationAsync();
                }

                _settingsDeleteError = string.Format(T(L10nKeys.SettingsFailed), exception.Message);
            }
        }
        catch (Exception exception)
        {
            _settingsDeleteError = string.Format(T(L10nKeys.SettingsFailed), exception.Message);
        }
        finally
        {
            _isSettingsDeleting = false;
            NotifySettingsDeleteStateChanged();
        }
    }

    private void NotifySettingsDeleteStateChanged()
    {
        NotifySettingsCrudChanged();
    }

    private bool TryGetSettingsEntityVersion(SettingsCatalog catalog, Guid id, out string version)
    {
        if (_settingsData is { } data)
        {
            switch (catalog)
            {
                case SettingsCatalog.Statuses when data.Statuses.FirstOrDefault(item => item.Id == id) is { } status:
                    version = status.Version;
                    return true;
                case SettingsCatalog.StatusSets when data.StatusSets.FirstOrDefault(item => item.Id == id) is { } set:
                    version = set.Version;
                    return true;
                case SettingsCatalog.TaskTypes when data.TaskTypes.FirstOrDefault(item => item.Id == id) is { } type:
                    version = type.Version;
                    return true;
                case SettingsCatalog.Series when data.Series.FirstOrDefault(item => item.Id == id) is { } series:
                    version = series.Version;
                    return true;
                case SettingsCatalog.Fields when data.Fields.FirstOrDefault(item => item.Id == id) is { } fieldItem:
                    version = fieldItem.Version;
                    return true;
                case SettingsCatalog.Enums when data.Enums.FirstOrDefault(item => item.Id == id) is { } enumeration:
                    version = enumeration.Version;
                    return true;
                case SettingsCatalog.LinkTypes when data.LinkTypes.FirstOrDefault(item => item.Id == id) is { } link:
                    version = link.Version;
                    return true;
            }
        }

        version = string.Empty;
        return false;
    }

    private string SettingsSavedMessage(SettingsCatalog catalog) => catalog switch
    {
        SettingsCatalog.Statuses => T(L10nKeys.SettingsStatusSaved),
        SettingsCatalog.StatusSets => T(L10nKeys.SettingsStatusSetSaved),
        SettingsCatalog.TaskTypes => T(L10nKeys.SettingsTypeSaved),
        SettingsCatalog.Series => T(L10nKeys.SettingsSeriesSaved),
        SettingsCatalog.Fields => T(L10nKeys.SettingsFieldSaved),
        SettingsCatalog.Enums => T(L10nKeys.SettingsEnumSaved),
        SettingsCatalog.LinkTypes => T(L10nKeys.SettingsLinkTypeSaved),
        _ => string.Empty,
    };

    private string SettingsDeletedMessage(SettingsCatalog catalog) => catalog switch
    {
        SettingsCatalog.Statuses => T(L10nKeys.SettingsStatusDeleted),
        SettingsCatalog.StatusSets => T(L10nKeys.SettingsStatusSetDeleted),
        SettingsCatalog.TaskTypes => T(L10nKeys.SettingsTypeDeleted),
        SettingsCatalog.Series => T(L10nKeys.SettingsSeriesDeleted),
        SettingsCatalog.Fields => T(L10nKeys.SettingsFieldDeleted),
        SettingsCatalog.Enums => T(L10nKeys.SettingsEnumDeleted),
        SettingsCatalog.LinkTypes => T(L10nKeys.SettingsLinkTypeDeleted),
        _ => string.Empty,
    };

    private async Task<bool> ReloadProjectSettingsAfterMutationAsync()
    {
        if (_administrationSource is null ||
            _settingsWorkspaceKey is not { } workspaceKey ||
            _settingsProjectId is not Guid projectId)
        {
            return false;
        }

        try
        {
            var data = await _administrationSource.GetProjectSettingsAsync(workspaceKey, projectId);
            if (data is null)
            {
                return false;
            }

            _settingsData = data;
            _settingsSections = BuildSettingsSections(data);
            _settingsError = string.Empty;
            _settingsPhase = AdministrationPhase.Ready;
            RefreshSettingsEditorReferencesFromData(data);
            NotifyAdministrationChanged();
            NotifySettingsEditorChanged();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void RefreshSettingsEditorReferencesFromData(TaskerProjectSettings data)
    {
        _settingsFieldEnumOptions = data.Enums
            .Select(item => new TaskFieldEnumOption(item.Id, item.Name))
            .ToArray();
        _settingsStatusSetOptions = data.StatusSets
            .Select(item => new SettingsOptionItem(item.Id, item.Name))
            .ToArray();

        if (!_isSettingsEditorOpen)
        {
            return;
        }

        switch (_settingsEditorKind)
        {
            case SettingsCatalog.StatusSets:
                _settingsStatusSetSelectedIds.RemoveAll(id => data.Statuses.All(item => item.Id != id));
                RebuildSettingsStatusSetChoices(data);
                break;
            case SettingsCatalog.TaskTypes:
                var selectedSetId = _settingsSelectedStatusSetOption?.Id;
                _settingsSelectedStatusSetOption = selectedSetId is Guid setId
                    ? _settingsStatusSetOptions.FirstOrDefault(item => item.Id == setId)
                    : null;
                RebuildSettingsTypeFieldLists(data);
                break;
            case SettingsCatalog.Fields:
                var selectedEnumId = _settingsSelectedFieldEnumOption?.Id;
                _settingsSelectedFieldEnumOption = selectedEnumId is Guid enumId
                    ? _settingsFieldEnumOptions.FirstOrDefault(item => item.Id == enumId)
                    : null;
                break;
        }
    }

    private void ResetSettingsCrudSession()
    {
        _isSettingsEditorOpen = false;
        _isSettingsSaving = false;
        _settingsEditorError = string.Empty;
        _settingsDeleteOpen = false;
        _isSettingsDeleting = false;
        _settingsDeleteError = string.Empty;
        _settingsActionMessage = string.Empty;
        _settingsStatusSetSelectedIds.Clear();
        _settingsTypeFieldDrafts.Clear();
        _settingsEnumValues.Clear();
        _settingsStatusSetSelected = [];
        _settingsStatusSetAvailable = [];
        _settingsTypeFieldSelected = [];
        _settingsTypeFieldAvailable = [];
        _settingsEnumNewValueDraft = string.Empty;
        ResetSettingsCascadeState(clearPendingChoices: true);
        NotifySettingsCrudChanged();
    }
}
