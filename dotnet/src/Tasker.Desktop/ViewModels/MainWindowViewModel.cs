using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.ViewModels;

public partial class MainWindowViewModel : ObservableObject, ITaskCardCommentEditorHost
{
    private readonly DesktopSettingsStore _store;
    private readonly LocalizationService _localization;
    private readonly ITaskerWorkspaceSource? _workspaceSource;
    private readonly ITaskerTaskDetailSource? _taskDetailSource;
    private readonly ITaskerBoardSource? _boardSource;
    private readonly ITaskerAdministrationSource? _administrationSource;
    private readonly ITaskerProjectMembersSource? _projectMembersSource;
    private readonly ITaskerSettingsCatalogEditor? _settingsEditorSource;
    private readonly ITaskerLiveSource? _liveSource;
    private readonly ITaskerTaskListPager? _taskListPager;
    private readonly ITaskerTaskTreeSource? _taskTreeSource;
    private readonly ITaskerProjectMetadataSource? _projectMetadataSource;
    private readonly IExternalLinkOpener _externalLinkOpener;
    private readonly TimeSpan _taskSearchDebounce;
    private readonly TimeSpan _liveRefreshDebounce;
    private readonly string? _systemCulture;
    private readonly TimeSpan _pollInterval;
    private string? _fixedRequestedWorkspacePath;
    private string? _selectedWorkspacePath;
    private string? _workspaceName;
    private string? _dismissedWorkspacePath;
    private Guid? _preferredProjectId;
    private TaskerWorkspaceSnapshot? _snapshot;
    private TaskerTaskListData? _rowsSource;
    private Language? _rowsLanguage;
    private IReadOnlyList<TaskListRow> _taskListRows = [];
    private CancellationTokenSource? _taskSearchCts;
    private string _taskListSearchQuery = string.Empty;
    private string _appliedTaskListSearchQuery = string.Empty;
    private TaskListSortMode _taskListSortMode = TaskListSortMode.Default;
    private bool _taskListSortDescending;
    private List<TaskListSortKey> _taskListSortKeys = [];
    private IReadOnlyList<TaskListSortPillItem> _taskListSortPills = [];
    private IReadOnlyList<TaskListSortFieldOption> _taskListSortFieldOptions = [];
    private IReadOnlyList<TaskListSortFieldOption> _filteredTaskListSortFieldOptions = [];
    private string _taskListSortSearch = string.Empty;
    private bool _isTaskListSortPopoverOpen;
    private TaskListGroupMode _taskListGroupMode = TaskListGroupMode.Status;
    private IReadOnlyList<TaskerTaskTreeItem>? _taskListTreeItems;
    private string? _taskListTreeKey;
    private int _taskListTreeGeneration;
    private int _taskListTreeTotal;
    private bool _taskListTreeLoading;
    private bool _isTaskListFiltersPopoverOpen;
    private readonly HashSet<Guid> _expandedTreeNodes = [];
    private Guid? _taskListStatusFilterId;
    private Guid? _taskListTypeFilterId;
    private readonly HashSet<string> _collapsedTaskGroups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TaskListState> _taskListStates = new(StringComparer.Ordinal);
    private IReadOnlyList<TaskListSortOption> _taskListSortOptions = [];
    private IReadOnlyList<TaskListGroupOption> _taskListGroupOptions = [];
    private IReadOnlyList<TaskListFilterOption> _taskStatusFilterOptions = [];
    private IReadOnlyList<TaskListFilterOption> _taskTypeFilterOptions = [];
    private TaskerTaskVocabulary? _listVocabulary;
    private string? _listVocabularyKey;
    private CancellationTokenSource? _listVocabularyCts;
    private Guid? _taskListProjectId;
    private string? _taskListWorkspaceKey;
    private int _taskListMatchedTaskCount;
    private Guid? _selectedTaskId;
    private Guid? _taskCardProjectId;
    private AppSection _taskCardOriginSection = AppSection.Tasks;
    private readonly List<Guid> _taskHistory = [];
    private TaskerTaskDetails? _selectedTask;
    private CancellationTokenSource? _taskCardCts;
    private bool _taskCardLoading;
    private string? _taskCardError;
    private IReadOnlyList<TaskCardFieldItem> _taskCardFields = [];
    private IReadOnlyList<TaskCardLinkItem> _taskCardLinks = [];
    private IReadOnlyList<string> _taskCardSeries = [];
    private string _taskCardReference = string.Empty;
    private string _taskCardStatusName = string.Empty;
    private string _taskCardStatusColorHex = "#8B8F99";
    private TaskStatusGlyph? _taskCardStatusGlyph;
    private string _taskCardCreatedText = string.Empty;
    private string _taskCardUpdatedText = string.Empty;
    private bool _isTaskStatusUpdating;
    private string _taskCardActionMessage = string.Empty;
    private IReadOnlyList<TaskStatusOption> _taskStatusOptions = [];
    private bool _isEditingTaskCard;
    private bool _isTaskContentSaving;
    private string _taskTitleDraft = string.Empty;
    private string _taskDescriptionDraft = string.Empty;
    private string? _taskCardWorkspaceKey;
    private IReadOnlyList<TaskerTaskComment> _taskCommentModels = [];
    private IReadOnlyList<TaskCardCommentItem> _taskComments = [];
    private bool _commentsLoading;
    private bool _commentsLoaded;
    private string? _commentsError;
    private bool _isCommentMutating;
    private Guid? _commentReplyTargetId;
    private Guid? _commentEditTargetId;
    private Guid? _commentDeleteTargetId;
    private string _newCommentDraft = string.Empty;
    private string _commentReplyDraft = string.Empty;
    private string _commentEditDraft = string.Empty;
    private readonly Dictionary<string, string> _commentDrafts = new(StringComparer.Ordinal);
    private CancellationTokenSource? _commentsCts;
    private CancellationTokenSource? _boardCts;
    private string? _boardWorkspaceKey;
    private Guid? _boardProjectId;
    private Guid? _selectedBoardId;
    private IReadOnlyList<BoardChoiceItem> _boardChoices = [];
    private IReadOnlyList<BoardColumnItem> _boardColumns = [];
    private TaskerBoardData? _boardData;
    private string _boardName = string.Empty;
    private string _boardCardsCountText = string.Empty;
    private string _boardError = string.Empty;
    private BoardPhase _boardPhase = BoardPhase.Idle;
    private TaskerTaskVocabulary? _boardVocabulary;
    private Guid? _draggingBoardTaskId;
    private bool _isBoardMoveInProgress;
    private string _boardMoveMessage = string.Empty;
    private bool _isBoardMoveError;
    private const int BoardColumnFirstPageSize = 50;
    private const int BoardColumnLoadMorePageSize = 200;
    private static readonly TimeSpan BoardCacheTtl = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan BoardPollRefreshInterval = TimeSpan.FromSeconds(10);
    private DateTimeOffset _boardFetchedAt;
    private string? _boardVocabularyKey;
    private readonly HashSet<Guid> _boardExpandedColumnIds = [];
    private readonly HashSet<Guid> _boardDirtyTaskIds = [];
    private bool _boardPendingScanAll;
    private bool _boardPendingFullRefresh;
    private string _boardQuery = string.Empty;
    private string _boardQueryDraft = string.Empty;
    private int _boardOutsideCount;
    private bool _isBoardOutsideOpen;
    private bool _isBoardOutsideLoading;
    private string _boardOutsideError = string.Empty;
    private IReadOnlyList<BoardOutsideTaskItem> _boardOutsideTasks = [];
    private bool _isBoardEditorOpen;
    private bool _isBoardEditorNew;
    private Guid? _boardEditorBoardId;
    private string _boardEditorVersion = string.Empty;
    private string _boardEditorName = string.Empty;
    private string _boardEditorError = string.Empty;
    private bool _isBoardEditorBusy;
    private bool _isBoardDeleteConfirmOpen;
    private IReadOnlyList<BoardEditorSetOption> _boardEditorSets = [];
    private List<BoardEditorColumnItem> _boardEditorColumns = [];
    private TaskerTaskVocabulary? _taskVocabulary;
    private IReadOnlyList<TaskCardFieldEditorItem> _taskCardFieldEditors = [];
    private IReadOnlyList<TaskTypeOption> _taskTypeOptions = [];
    private IReadOnlyList<TaskTypeStatusChoice> _taskTypeStatusChoices = [];
    private string _taskCardTypeName = string.Empty;
    private Guid? _pendingTaskTypeId;
    private bool _isTaskTypeUpdating;
    private Guid? _editingFieldId;
    private string _fieldEditDraft = string.Empty;
    private bool _fieldEditBoolDraft;
    private bool _fieldEditIsBool;
    private bool _fieldEditUsesTextInput;
    private bool _fieldEditIsSingleEnum;
    private bool _fieldEditIsMultipleEnum;
    private bool _fieldEditIsSingleDate;
    private bool _fieldEditIsMultipleDraft;
    private IReadOnlyList<TaskFieldEditDraftItem> _fieldEditDrafts = [];
    private DateTime? _fieldEditDate;
    private bool _syncingFieldEditDate;
    private bool _syncingFieldEditDrafts;
    private bool _fieldEditAcceptsReturn;
    private IReadOnlyList<TaskFieldEditEnumOption> _fieldEditEnumOptions = [];
    private IReadOnlyList<TaskFieldEnumChoice> _fieldEditEnumChoices = [];
    private TaskFieldEditEnumOption? _fieldEditSelectedEnumOption;
    private string _taskFieldValidationMessage = string.Empty;
    private bool _isTaskFieldSaving;
    private bool _isTaskFieldStructureSaving;
    private Guid? _taskFieldDeleteTargetId;
    private IReadOnlyList<TaskFieldCatalogOption> _addableTaskFields = [];
    private bool _isEditingOwnField;
    private Guid? _editingOwnFieldId;
    private string _ownFieldNameDraft = string.Empty;
    private string _ownFieldType = "string";
    private bool _ownFieldMultipleDraft;
    private bool _ownFieldRequiredDraft;
    private Guid? _ownFieldEnumId;
    private string _ownFieldValueDraft = string.Empty;
    private bool _ownFieldBoolDraft;
    private IReadOnlyList<TaskFieldTypeOption> _ownFieldTypeOptions = [];
    private TaskFieldTypeOption? _ownFieldSelectedTypeOption;
    private IReadOnlyList<TaskFieldEnumOption> _ownFieldEnumOptions = [];
    private TaskFieldEnumOption? _ownFieldSelectedEnumOption;
    private IReadOnlyList<TaskFieldEditEnumOption> _ownFieldEnumValueOptions = [];
    private TaskFieldEditEnumOption? _ownFieldSelectedEnumValueOption;
    private IReadOnlyList<TaskFieldEnumChoice> _ownFieldEnumValueChoices = [];
    private string _ownFieldValidationMessage = string.Empty;
    private bool _isOwnFieldSaving;
    private bool _isConfirmingTaskDelete;
    private bool _isTaskDeleting;
    private bool _isCreateTaskOpen;
    private bool _isCreateTaskDiscardConfirmOpen;
    private bool _isCreateTaskLoading;
    private string _createTaskLoadError = string.Empty;
    private bool _isCreateTaskSubmitting;
    private string _createTaskError = string.Empty;
    private bool _createTaskAttempted;
    private TaskerTaskVocabulary _createTaskVocabulary = TaskerTaskVocabulary.Empty;
    private IReadOnlyList<TaskCreateTypeOption> _createTaskTypes = [];
    private IReadOnlyList<TaskCreateStatusOption> _createTaskStatuses = [];
    private TaskCreateTypeOption? _selectedCreateTaskType;
    private TaskCreateStatusOption? _selectedCreateTaskStatus;
    private IReadOnlyList<TaskCreateFieldItem> _createTaskFields = [];
    private IReadOnlyList<TaskCreateSeriesItem> _createTaskSeriesOptions = [];
    private Guid? _createTaskDefaultSeriesId;
    private string _createTaskTitle = string.Empty;
    private string _createTaskDescription = string.Empty;
    private TaskerLinkTypeSummary? _createTaskParentLinkType;
    private TaskCreateTaskReference? _createTaskParent;
    private string _createTaskParentQuery = string.Empty;
    private string _createTaskParentError = string.Empty;
    private bool _createTaskParentResolving;
    private IReadOnlyList<TaskCreateLinkOption> _createTaskLinkOptions = [];
    private TaskCreateLinkOption? _selectedCreateTaskLinkOption;
    private string _createTaskLinkQuery = string.Empty;
    private string _createTaskLinkError = string.Empty;
    private bool _createTaskLinkResolving;
    private IReadOnlyList<TaskCreateLinkItem> _createTaskLinks = [];
    private Guid? _createTaskTypeId;
    private Guid? _createTaskStatusId;
    private CancellationTokenSource? _createTaskCts;
    private CancellationTokenSource? _createTaskReferenceCts;
    private string? _createTaskWorkspaceKey;
    private Guid? _createTaskProjectId;
    private CancellationTokenSource? _settingsCts;
    private string? _settingsWorkspaceKey;
    private Guid? _settingsProjectId;
    private AdministrationPhase _settingsPhase = AdministrationPhase.Idle;
    private string _settingsError = string.Empty;
    private TaskerProjectSettings? _settingsData;
    private IReadOnlyList<InfoSectionItem> _settingsSections = [];
    private CancellationTokenSource? _membersCts;
    private CancellationTokenSource? _memberCandidatesCts;
    private MembersPhase _membersPhase = MembersPhase.Idle;
    private string _membersError = string.Empty;
    private IReadOnlyList<TaskerAdminUser> _settingsMembersRaw = [];
    private IReadOnlyList<ProjectMemberItem> _settingsMembers = [];
    private string _membersMessage = string.Empty;
    private bool _isMembersMessageError;
    private bool _isMembersAddOpen;
    private IReadOnlyList<TaskerAdminUser> _memberCandidatesRaw = [];
    private IReadOnlyList<ProjectMemberCandidateItem> _visibleMemberCandidates = [];
    private string _memberSearchQuery = string.Empty;
    private bool _isMemberCandidatesLoading;
    private string _memberCandidatesError = string.Empty;
    private bool _isMembersMutating;
    private Guid? _memberRightsEditingId;
    private string _memberRightsTargetName = string.Empty;
    private bool _memberRightsEditTasks;
    private bool _memberRightsDeleteTasks;
    private bool _memberRightsConfigureProject;
    private bool _memberRightsManageSeries;
    private Guid? _memberRemoveConfirmId;
    private string _memberRemoveTargetName = string.Empty;
    private CancellationTokenSource? _adminCts;
    private string? _adminWorkspaceKey;
    private AdministrationPhase _adminPhase = AdministrationPhase.Idle;
    private string _adminError = string.Empty;
    private TaskerAdminData? _adminData;
    private IReadOnlyList<InfoSectionItem> _adminSections = [];
    private readonly ILocalProfileStore _localProfile;
    private bool _isAdminBusy;
    private string _adminActionMessage = string.Empty;
    private bool _isAdminActionError;
    private string _adminDialogError = string.Empty;
    private AdminAgentEditorMode _adminAgentEditorMode;
    private Guid? _adminAgentEditorId;
    private string _adminAgentEditorOriginalName = string.Empty;
    private string _adminAgentNameDraft = string.Empty;
    private bool _isAdminRightsDialogOpen;
    private Guid? _adminRightsAgentId;
    private string _adminRightsAgentName = string.Empty;
    private bool _adminRightsEditTasksDraft;
    private bool _adminRightsDeleteTasksDraft;
    private bool _adminRightsConfigureProjectDraft;
    private bool _adminRightsManageSeriesDraft;
    private bool _isAdminDeleteDialogOpen;
    private Guid? _adminDeleteAgentId;
    private string _adminDeleteAgentName = string.Empty;
    private bool _isAdminTokenDialogOpen;
    private Guid? _adminTokenAgentId;
    private string _adminTokenAgentName = string.Empty;
    private string _adminTokenNameDraft = string.Empty;
    private IReadOnlyList<AdminTokenLifetimeOption> _adminTokenLifetimes = [];
    private AdminTokenLifetimeOption? _selectedAdminTokenLifetime;
    private bool _isAdminRevokeDialogOpen;
    private Guid? _adminRevokeAgentId;
    private Guid? _adminRevokeTokenId;
    private string _adminRevokeTokenName = string.Empty;
    private bool _hasAdminIssuedToken;
    private string _adminIssuedTokenName = string.Empty;
    private string _adminIssuedTokenValue = string.Empty;
    private string _adminProfileName = string.Empty;
    private string _adminProfileMessage = string.Empty;
    private bool _isAdminProfileError;
    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;
    private CancellationTokenSource? _liveCts;
    private Task? _liveTask;
    private string? _liveWorkspaceKey;
    private CancellationTokenSource? _liveRefreshCts;
    private bool _liveRefreshInProgress;
    private bool _liveRefreshPending;
    private bool _isLiveConnected;
    private bool _liveStreamFailed;
    private bool _liveVocabularyInvalidated;
    private bool _liveFullRefreshRequired;
    private bool _liveTaskListStale;
    private int _livePatchRetryAttempts;
    private const int LivePatchMaxRetryAttempts = 2;
    private readonly Dictionary<Guid, TaskerTaskSummary> _taskListEntities = [];
    private readonly List<TaskerWorkspaceChange> _pendingLiveChanges = [];
    private bool _isLoadingMoreTasks;
    private string _taskListLoadMoreError = string.Empty;
    private CancellationTokenSource? _taskListLoadMoreCts;
    private string _toastMessage = string.Empty;
    private bool _toastIsFailure;
    private CancellationTokenSource? _toastCts;

    private const string NewCommentSlot = "new";
    private static readonly TimeSpan ToastDuration = TimeSpan.FromMilliseconds(2600);

    private static readonly string[] TaskCardPropertyNames =
    [
        nameof(IsTaskCardOpen),
        nameof(TaskCardTaskId),
        nameof(IsTaskCardVisible),
        nameof(IsTaskCardReady),
        nameof(IsTaskCardLoadingVisible),
        nameof(IsTaskListVisible),
        nameof(TaskCardMessage),
        nameof(HasTaskCardMessage),
        nameof(TaskCardTitle),
        nameof(TaskCardDescription),
        nameof(HasTaskCardDescription),
        nameof(TaskCardFields),
        nameof(HasTaskCardFields),
        nameof(TaskCardLinks),
        nameof(HasTaskCardLinks),
        nameof(TaskCardSeries),
        nameof(HasTaskCardSeries),
        nameof(TaskCardReference),
        nameof(TaskCardStatusName),
        nameof(TaskCardStatusColorHex),
        nameof(TaskCardStatusGlyph),
        nameof(TaskCardCreatedText),
        nameof(TaskCardUpdatedText),
        nameof(TaskCardBackLabel),
        nameof(TaskCardStatusTitle),
        nameof(TaskCardSeriesTitle),
        nameof(TaskCardCreatedTitle),
        nameof(TaskCardUpdatedTitle),
        nameof(TaskCardFieldsTitle),
        nameof(TaskCardLinksTitle),
        nameof(IsTaskStatusUpdating),
        nameof(CanChangeTaskStatus),
        nameof(TaskCardActionMessage),
        nameof(HasTaskCardActionMessage),
        nameof(IsBoardScreenVisible),
        nameof(TaskStatusOptions),
        nameof(TaskCardRetryLabel),
        nameof(CanRetryTask),
        nameof(IsEditingTaskCard),
        nameof(IsTaskCardViewMode),
        nameof(IsTaskCardDescriptionVisible),
        nameof(IsTaskContentSaving),
        nameof(IsTaskTitleEditable),
        nameof(IsTaskDescriptionPlaceholderVisible),
        nameof(TaskDescriptionPlaceholder),
        nameof(TaskCardSeriesPrefixes),
        nameof(CanBeginEditingTask),
        nameof(CanSaveTaskContent),
        nameof(CanCancelTaskEdit),
        nameof(TaskTitleDraft),
        nameof(TaskDescriptionDraft),
        nameof(TaskCardEditLabel),
        nameof(TaskCardSaveLabel),
        nameof(TaskCardCancelLabel),
        nameof(ContentMessage),
        nameof(HasContentMessage),
        nameof(TaskComments),
        nameof(HasTaskComments),
        nameof(AreTaskCommentsLoading),
        nameof(AreTaskCommentsLoaded),
        nameof(HasTaskCommentsError),
        nameof(TaskCommentsError),
        nameof(ShowTaskCommentsEmpty),
        nameof(TaskCommentsTitle),
        nameof(TaskCommentsCountText),
        nameof(HasTaskCommentsCount),
        nameof(TaskCommentsLoadingText),
        nameof(TaskCommentsEmptyText),
        nameof(TaskCommentsRetryLabel),
        nameof(NewCommentPlaceholder),
        nameof(CommentSendLabel),
        nameof(CommentReplySendLabel),
        nameof(CommentSaveLabel),
        nameof(CommentCancelLabel),
        nameof(CommentHintSend),
        nameof(CommentHintSave),
        nameof(CommentReplyPlaceholder),
        nameof(CommentReplyCancelHelp),
        nameof(CommentEditHeading),
        nameof(CommentDeleteTitle),
        nameof(CommentDeleteActionLabel),
        nameof(HasCommentReplyTarget),
        nameof(IsEditingComment),
        nameof(CommentReplyHeading),
        nameof(CommentEditAuthor),
        nameof(HasPendingCommentDelete),
        nameof(CommentDeleteMessage),
        nameof(CanEditComments),
        nameof(CanSubmitNewComment),
        nameof(CanSubmitCommentReply),
        nameof(CanSubmitCommentEdit),
        nameof(CanBeginCommentAction),
        nameof(IsCommentMutationInProgress),
        nameof(NewCommentDraft),
        nameof(CommentReplyDraft),
        nameof(CommentEditDraft),
        nameof(TaskCardFieldEditors),
        nameof(HasTaskCardFieldEditors),
        nameof(TaskCardTypeTitle),
        nameof(TaskCardTypeName),
        nameof(TaskTypeOptions),
        nameof(CanChangeTaskType),
        nameof(IsTaskTypeUpdating),
        nameof(HasPendingTaskTypeChange),
        nameof(TaskTypeChangeTitle),
        nameof(TaskTypeChangeHint),
        nameof(TaskTypeStatusChoices),
        nameof(TaskTypeCancelLabel),
        nameof(IsEditingTaskField),
        nameof(FieldEditHeading),
        nameof(FieldEditTypeLabel),
        nameof(FieldEditPlaceholder),
        nameof(FieldEditIsBool),
        nameof(FieldEditIsSingleEnum),
        nameof(FieldEditIsMultipleEnum),
        nameof(FieldEditIsSingleDate),
        nameof(FieldEditIsMultipleDraft),
        nameof(FieldEditDrafts),
        nameof(FieldEditDate),
        nameof(FieldEditAddValueLabel),
        nameof(FieldEditRemoveValueLabel),
        nameof(FieldEditUsesTextInput),
        nameof(FieldEditAcceptsReturn),
        nameof(FieldEditDraft),
        nameof(FieldEditBoolDraft),
        nameof(FieldEditBoolDisplay),
        nameof(FieldEditEnumOptions),
        nameof(FieldEditSelectedEnumOption),
        nameof(FieldEditEnumChoices),
        nameof(TaskFieldValidationMessage),
        nameof(HasTaskFieldValidationMessage),
        nameof(IsTaskFieldSaving),
        nameof(CanEditTaskFieldValue),
        nameof(CanSaveTaskField),
        nameof(CanClearTaskField),
        nameof(CanCancelTaskFieldEdit),
        nameof(TaskFieldSaveLabel),
        nameof(TaskFieldClearLabel),
        nameof(TaskFieldCancelLabel),
        nameof(ShowTaskCardFieldsSection),
        nameof(TaskFieldsEmptyText),
        nameof(ShowTaskFieldsEmpty),
        nameof(AddTaskFieldLabel),
        nameof(CreateOwnFieldLabel),
        nameof(AddTaskFieldEmptyText),
        nameof(AddableTaskFields),
        nameof(CanManageTaskFields),
        nameof(CanAddTaskField),
        nameof(CanCreateOwnField),
        nameof(HasPendingTaskFieldDelete),
        nameof(TaskFieldDeleteTitle),
        nameof(TaskFieldDeleteMessage),
        nameof(TaskFieldDeleteConfirmLabel),
        nameof(TaskFieldDeleteCancelLabel),
        nameof(CanConfirmTaskFieldDelete),
        nameof(CanCancelTaskFieldDelete),
        nameof(IsTaskFieldStructureSaving),
        nameof(IsEditingOwnField),
        nameof(IsOwnFieldSaving),
        nameof(OwnFieldEditHeading),
        nameof(OwnFieldEditingExisting),
        nameof(OwnFieldReplaceHint),
        nameof(ShowOwnFieldReplaceHint),
        nameof(OwnFieldNameLabel),
        nameof(OwnFieldNameDraft),
        nameof(OwnFieldTypeLabel),
        nameof(OwnFieldTypeOptions),
        nameof(OwnFieldSelectedTypeOption),
        nameof(OwnFieldEnumLabel),
        nameof(OwnFieldEnumOptions),
        nameof(OwnFieldSelectedEnumOption),
        nameof(OwnFieldShowNoEnums),
        nameof(OwnFieldEnumRequiredText),
        nameof(OwnFieldMultipleLabel),
        nameof(OwnFieldMultipleDraft),
        nameof(OwnFieldRequiredLabel),
        nameof(OwnFieldRequiredDraft),
        nameof(OwnFieldValueLabel),
        nameof(OwnFieldValueDraft),
        nameof(OwnFieldBoolDraft),
        nameof(OwnFieldBoolDisplay),
        nameof(OwnFieldIsEnum),
        nameof(OwnFieldIsBool),
        nameof(OwnFieldIsSingleEnum),
        nameof(OwnFieldIsMultipleEnum),
        nameof(OwnFieldUsesValueText),
        nameof(OwnFieldValueAcceptsReturn),
        nameof(OwnFieldValuePlaceholder),
        nameof(OwnFieldEnumValueOptions),
        nameof(OwnFieldSelectedEnumValueOption),
        nameof(OwnFieldEnumValueChoices),
        nameof(OwnFieldValidationMessage),
        nameof(HasOwnFieldValidationMessage),
        nameof(CanSaveOwnField),
        nameof(CanCancelOwnFieldEdit),
        nameof(OwnFieldSaveLabel),
        nameof(OwnFieldCancelLabel),
        nameof(TaskDetailYesLabel),
        nameof(TaskDetailNoLabel),
        nameof(IsTaskDeleting),
        nameof(IsTaskDeleteConfirmVisible),
        nameof(CanStartTaskDelete),
        nameof(CanConfirmTaskDelete),
        nameof(CanCancelTaskDelete),
        nameof(TaskCardActionsTitle),
        nameof(TaskDeleteActionLabel),
        nameof(TaskDeleteConfirmLabel),
        nameof(TaskDeleteCancelLabel),
        nameof(TaskDeleteTitle),
        nameof(TaskDeleteMessage),
        nameof(TaskDeleteBusyText),
        nameof(HasPendingExternalTaskCardChange),
        nameof(HasTaskCardExternalChangeNotice),
        nameof(TaskCardExternalChangeTitle),
        nameof(TaskCardExternalChangeBody),
        nameof(TaskCardExternalChangeReloadLabel),
        nameof(TaskCardExternalChangeKeepLabel),
        nameof(CanReloadTaskCardFromExternalChange),
        nameof(CanKeepTaskCardDraftFromExternalChange),
    ];

    private static readonly string[] BoardPropertyNames =
    [
        nameof(BoardChoices),
        nameof(HasBoardChoices),
        nameof(SelectedBoardId),
        nameof(BoardName),
        nameof(BoardColumns),
        nameof(BoardCardsCountText),
        nameof(BoardLoadingText),
        nameof(BoardEmptyText),
        nameof(BoardRetryLabel),
        nameof(IsBoardLoading),
        nameof(IsBoardReady),
        nameof(IsBoardEmpty),
        nameof(IsBoardError),
        nameof(BoardErrorText),
        nameof(IsBoardScreenVisible),
        nameof(HasBoards),
        nameof(DraggingBoardTaskId),
        nameof(IsBoardDragActive),
        nameof(IsBoardMoveInProgress),
        nameof(IsBoardDropInteractionActive),
        nameof(BoardMoveMessage),
        nameof(HasBoardMoveMessage),
        nameof(IsBoardMoveError),
        nameof(BoardMoveBusyText),
        nameof(BoardQueryLabel),
        nameof(BoardQueryPlaceholder),
        nameof(BoardQueryApplyLabel),
        nameof(BoardQueryClearLabel),
        nameof(BoardEditButtonLabel),
        nameof(BoardEditButtonTooltip),
        nameof(BoardNewButtonLabel),
        nameof(SidebarNewBoardLabel),
        nameof(HasBoardQueryDraft),
        nameof(HasBoardQuery),
        nameof(CanApplyBoardQuery),
        nameof(BoardOutsideText),
        nameof(HasBoardOutside),
        nameof(BoardOutsideShowLabel),
        nameof(BoardOutsideTitle),
        nameof(BoardOutsideBody),
        nameof(BoardOutsideCloseLabel),
        nameof(BoardOutsideEmptyText),
        nameof(BoardOutsideLoadingLabel),
        nameof(IsBoardOutsideOpen),
        nameof(IsBoardOutsideLoading),
        nameof(BoardOutsideError),
        nameof(HasBoardOutsideError),
        nameof(BoardOutsideTasks),
        nameof(HasBoardOutsideTasks),
        nameof(IsBoardOutsideEmpty),
        nameof(IsBoardEditorOpen),
        nameof(IsBoardDialogOpen),
        nameof(IsBoardEditorNew),
        nameof(BoardEditorTitle),
        nameof(BoardEditorNameLabel),
        nameof(BoardEditorNamePlaceholder),
        nameof(BoardEditorSetsLabel),
        nameof(BoardEditorColumnsLabel),
        nameof(BoardEditorAddColumnLabel),
        nameof(BoardEditorColumnNamePlaceholder),
        nameof(BoardEditorQueryLabel),
        nameof(BoardEditorQueryHint),
        nameof(BoardEditorDropLabel),
        nameof(BoardEditorColumnStatusesLabel),
        nameof(BoardEditorNoStatusesLabel),
        nameof(BoardEditorNoSetsLabel),
        nameof(BoardEditorAutoLabel),
        nameof(BoardEditorSaveLabel),
        nameof(BoardEditorCancelLabel),
        nameof(BoardEditorCloseLabel),
        nameof(BoardEditorDeleteLabel),
        nameof(BoardEditorDeleteTitle),
        nameof(BoardEditorDeleteBody),
        nameof(IsBoardDeleteConfirmOpen),
        nameof(HasBoardEditorError),
        nameof(BoardEditorError),
        nameof(IsBoardEditorBusy),
        nameof(CanEditBoardEditor),
        nameof(CanCancelBoardEditor),
        nameof(CanSaveBoardEditor),
        nameof(CanDeleteBoardEditor),
        nameof(CanCancelBoardDelete),
        nameof(CanConfirmBoardDelete),
        nameof(BoardEditorName),
        nameof(BoardEditorSets),
        nameof(BoardEditorColumns),
        nameof(HasBoardEditorSets),
        nameof(HasBoardEditorNoSets),
        nameof(HasBoardEditorColumns),
        nameof(HasBoardEditorDeleteButton),
    ];

    private static readonly string[] CreateTaskPropertyNames =
    [
        nameof(IsCreateTaskOpen),
        nameof(IsCreateTaskLoading),
        nameof(IsCreateTaskReady),
        nameof(IsCreateTaskLoadError),
        nameof(CreateTaskLoadError),
        nameof(CreateTaskLoadingText),
        nameof(CreateTaskRetryLabel),
        nameof(CreateTaskHeaderTitle),
        nameof(CreateTaskActionLabel),
        nameof(CreateTaskSubmitLabel),
        nameof(CreateTaskCancelLabel),
        nameof(CreateTaskSubmitShortcut),
        nameof(CreateTaskShortcut),
        nameof(CreateTaskTooltip),
        nameof(CreateTaskTitlePlaceholder),
        nameof(CreateTaskDescriptionPlaceholder),
        nameof(CreateTaskStatusLabel),
        nameof(CreateTaskTypeLabel),
        nameof(CreateTaskParentTitle),
        nameof(CreateTaskReferencePlaceholder),
        nameof(CreateTaskAddLabel),
        nameof(CreateTaskRemoveLabel),
        nameof(CreateTaskLinksTitle),
        nameof(CreateTaskLinkTypeLabel),
        nameof(CreateTaskLinkTargetLabel),
        nameof(CreateTaskNoHierarchicalTypeText),
        nameof(CreateTaskNoLinkTypesText),
        nameof(CreateTaskSeriesTitle),
        nameof(CreateTaskFieldsTitle),
        nameof(CreateTaskNoSeriesText),
        nameof(CreateTaskTypes),
        nameof(SelectedCreateTaskType),
        nameof(CreateTaskStatuses),
        nameof(SelectedCreateTaskStatus),
        nameof(CreateTaskFields),
        nameof(HasCreateTaskFields),
        nameof(CreateTaskSeriesOptions),
        nameof(HasCreateTaskSeriesOptions),
        nameof(ShowCreateTaskNoSeries),
        nameof(CreateTaskLinkOptions),
        nameof(HasCreateTaskLinkOptions),
        nameof(ShowCreateTaskNoLinkTypes),
        nameof(SelectedCreateTaskLinkOption),
        nameof(CreateTaskLinkQuery),
        nameof(CreateTaskLinks),
        nameof(HasCreateTaskLinks),
        nameof(CreateTaskParent),
        nameof(HasCreateTaskParent),
        nameof(CreateTaskParentText),
        nameof(CreateTaskParentQuery),
        nameof(CreateTaskParentError),
        nameof(HasCreateTaskParentError),
        nameof(CreateTaskLinkError),
        nameof(HasCreateTaskLinkError),
        nameof(IsCreateTaskParentResolving),
        nameof(IsCreateTaskLinkResolving),
        nameof(CanAddCreateTaskParent),
        nameof(CanAddCreateTaskLink),
        nameof(HasCreateTaskHierarchy),
        nameof(ShowCreateTaskNoHierarchy),
        nameof(CreateTaskTitle),
        nameof(CreateTaskDescription),
        nameof(CreateTaskTypeId),
        nameof(CreateTaskStatusId),
        nameof(IsCreateTaskSubmitting),
        nameof(CanSubmitCreateTask),
        nameof(CanEditCreateTask),
        nameof(CanCloseCreateTask),
        nameof(CanOpenCreateTask),
        nameof(CreateTaskMessage),
        nameof(HasCreateTaskMessage),
        nameof(IsCreateTaskDiscardConfirmOpen),
        nameof(HasCreateTaskDraft),
        nameof(CreateTaskDiscardTitle),
        nameof(CreateTaskDiscardMessage),
        nameof(CreateTaskDiscardConfirmLabel),
        nameof(CreateTaskKeepEditingLabel),
        nameof(CanKeepEditingCreateTask),
        nameof(CanConfirmDiscardCreateTask),
    ];

    private static readonly string[] ToastPropertyNames =
    [
        nameof(ToastMessage),
        nameof(HasToastMessage),
        nameof(IsToastFailure),
        nameof(IsToastSuccess),
    ];

    private static readonly string[] AdministrationPropertyNames =
    [
        nameof(IsSettingsScreenVisible),
        nameof(IsSettingsLoading),
        nameof(IsSettingsError),
        nameof(IsSettingsReady),
        nameof(IsSettingsEmpty),
        nameof(IsSettingsContentVisible),
        nameof(SettingsErrorText),
        nameof(SettingsLoadingText),
        nameof(SettingsEmptyText),
        nameof(SettingsScreenTitle),
        nameof(SettingsProjectName),
        nameof(SettingsReadOnlyHint),
        nameof(RefreshLabel),
        nameof(CanRefreshSettings),
        nameof(SettingsSections),
        nameof(SettingsMembersTitle),
        nameof(SettingsMembersLead),
        nameof(SettingsMembersAddLabel),
        nameof(SettingsMembersRemoveLabel),
        nameof(SettingsMembersEditRightsLabel),
        nameof(SettingsMembersSaveLabel),
        nameof(SettingsMembersCancelLabel),
        nameof(SettingsMembersLoadingText),
        nameof(SettingsMembersServerOnlyText),
        nameof(SettingsMembersEmptyText),
        nameof(SettingsMembersErrorText),
        nameof(HasSettingsMembersError),
        nameof(SettingsMembersBusyText),
        nameof(SettingsMembersMessage),
        nameof(HasSettingsMembersMessage),
        nameof(IsMembersMessageError),
        nameof(SettingsMembersAddTitle),
        nameof(SettingsMembersFilterPlaceholder),
        nameof(SettingsMembersAgentHintText),
        nameof(SettingsMembersNoCandidatesText),
        nameof(SettingsMembersCountText),
        nameof(IsMembersLoading),
        nameof(IsMembersReady),
        nameof(IsMembersServerOnly),
        nameof(IsMembersError),
        nameof(IsMembersEmpty),
        nameof(IsMembersBusy),
        nameof(CanRefreshMembers),
        nameof(CanAddProjectMember),
        nameof(SettingsMembers),
        nameof(HasSettingsMembers),
        nameof(IsMembersAddOpen),
        nameof(CanCloseMembersAdd),
        nameof(MemberSearchQuery),
        nameof(VisibleMemberCandidates),
        nameof(HasVisibleMemberCandidates),
        nameof(ShowNoMemberCandidates),
        nameof(IsMemberCandidatesLoading),
        nameof(MemberCandidatesErrorText),
        nameof(HasMemberCandidatesError),
        nameof(IsMemberRightsOpen),
        nameof(MemberRightsTitle),
        nameof(MemberRightsScopeText),
        nameof(MemberRightsEditTasksLabel),
        nameof(MemberRightsDeleteTasksLabel),
        nameof(MemberRightsConfigureProjectLabel),
        nameof(MemberRightsManageSeriesLabel),
        nameof(MemberRightsEditTasks),
        nameof(MemberRightsDeleteTasks),
        nameof(MemberRightsConfigureProject),
        nameof(MemberRightsManageSeries),
        nameof(CanSaveMemberRights),
        nameof(CanModifyMembers),
        nameof(IsMemberRemoveConfirmOpen),
        nameof(MemberRemoveConfirmTitle),
        nameof(MemberRemoveConfirmText),
        nameof(CanConfirmMemberRemove),
        nameof(IsAdminScreenVisible),
        nameof(IsAdminLoading),
        nameof(IsAdminError),
        nameof(IsAdminReady),
        nameof(AdminErrorText),
        nameof(AdminLoadingText),
        nameof(AdminScreenTitle),
        nameof(AdminHint),
        nameof(CanRefreshAdmin),
        nameof(AdminSections),
        nameof(IsAdminBusy),
        nameof(AdminActionMessage),
        nameof(HasAdminActionMessage),
        nameof(IsAdminActionError),
        nameof(AdminDialogError),
        nameof(HasAdminDialogError),
        nameof(IsAdminAgentEditorOpen),
        nameof(AdminAgentDialogTitle),
        nameof(AdminAgentNameLabel),
        nameof(AdminAgentNameDraft),
        nameof(CanSaveAdminAgent),
        nameof(IsAdminRightsDialogOpen),
        nameof(AdminRightsTitle),
        nameof(AdminRightsLead),
        nameof(AdminRightsScope),
        nameof(AdminRightsEditTasksLabel),
        nameof(AdminRightsEditTasksHint),
        nameof(AdminRightsDeleteTasksLabel),
        nameof(AdminRightsDeleteTasksHint),
        nameof(AdminRightsConfigureProjectLabel),
        nameof(AdminRightsConfigureProjectHint),
        nameof(AdminRightsManageSeriesLabel),
        nameof(AdminRightsManageSeriesHint),
        nameof(AdminRightsAllowAllLabel),
        nameof(AdminRightsDenyAllLabel),
        nameof(AdminRightsEditTasksDraft),
        nameof(AdminRightsDeleteTasksDraft),
        nameof(AdminRightsConfigureProjectDraft),
        nameof(AdminRightsManageSeriesDraft),
        nameof(IsAdminDeleteDialogOpen),
        nameof(AdminDeleteTitle),
        nameof(AdminDeleteBody),
        nameof(IsAdminTokenDialogOpen),
        nameof(AdminTokenDialogTitle),
        nameof(AdminTokenNameLabel),
        nameof(AdminTokenNamePlaceholder),
        nameof(AdminTokenLifetimeLabel),
        nameof(AdminTokenNameDraft),
        nameof(AdminTokenLifetimes),
        nameof(SelectedAdminTokenLifetime),
        nameof(IsAdminRevokeDialogOpen),
        nameof(AdminRevokeBody),
        nameof(HasAdminIssuedToken),
        nameof(AdminIssuedTokenTitle),
        nameof(AdminIssuedTokenValue),
        nameof(AdminIssuedTokenCopyNowHint),
        nameof(AdminIssuedTokenCopyLabel),
        nameof(AdminIssuedTokenDoneLabel),
        nameof(IsAdminDialogOpen),
        nameof(AdminDialogTitle),
        nameof(CanCancelAdminDialog),
        nameof(CanEditAdminDialog),
        nameof(CanSubmitAdminDialog),
        nameof(AdminDialogSubmitLabel),
        nameof(IsAdminDialogDestructive),
        nameof(AdminDialogCancelLabel),
        nameof(IsAdminLocalProfileVisible),
        nameof(AdminProfileTitle),
        nameof(AdminProfileLead),
        nameof(AdminProfileNameLabel),
        nameof(AdminProfileName),
        nameof(AdminProfileHint),
        nameof(AdminProfileResetLabel),
        nameof(AdminProfileSaveLabel),
        nameof(AdminProfileServerOnlyNote),
        nameof(CanSaveAdminProfile),
        nameof(CanResetAdminProfile),
        nameof(AdminProfileMessage),
        nameof(HasAdminProfileMessage),
        nameof(IsAdminProfileError),
    ];

    private enum BoardPhase
    {
        Idle,
        Loading,
        Ready,
        Empty,
        Error,
    }

    private enum AdministrationPhase
    {
        Idle,
        Loading,
        Ready,
        Error,
    }

    private enum MembersPhase
    {
        Idle,
        Loading,
        Ready,
        Error,
        ServerOnly,
    }

    private enum AdminAgentEditorMode
    {
        None,
        Create,
        Rename,
    }

    [ObservableProperty]
    private AppSection _selectedSection;

    [ObservableProperty]
    private AppTheme _selectedTheme;

    [ObservableProperty]
    private AppLanguage _selectedLanguage;

    [ObservableProperty]
    private bool _sidebarVisible;

    public MainWindowViewModel(
        DesktopSettings settings,
        DesktopSettingsStore store,
        string? workspaceName = null,
        string? systemCulture = null,
        ITaskerWorkspaceSource? workspaceSource = null,
        string? requestedWorkspacePath = null,
        TimeSpan? pollInterval = null,
        ITaskerTaskDetailSource? taskDetailSource = null,
        IExternalLinkOpener? externalLinkOpener = null,
        ITaskerBoardSource? boardSource = null,
        TimeSpan? taskSearchDebounce = null,
        ITaskerAdministrationSource? administrationSource = null,
        ITaskerLiveSource? liveSource = null,
        ITaskerTaskListPager? taskListPager = null,
        TimeSpan? liveRefreshDebounce = null,
        ITaskerProjectMembersSource? projectMembersSource = null,
        ILocalProfileStore? localProfile = null,
        PlatformServices? platform = null,
        IWorkspaceRegistrar? workspaceRegistrar = null,
        ITaskerTaskSearchSource? taskSearchSource = null,
        TimeSpan? taskQueryDebounce = null,
        IAppUpdateService? appUpdates = null,
        ServerHub? serverHub = null)
    {
        _store = store;
        _workspaceName = workspaceName;
        _systemCulture = systemCulture;
        _workspaceSource = workspaceSource;
        _taskDetailSource = taskDetailSource;
        _boardSource = boardSource ??
            taskDetailSource as ITaskerBoardSource ??
            workspaceSource as ITaskerBoardSource;
        _administrationSource = administrationSource ??
            taskDetailSource as ITaskerAdministrationSource ??
            workspaceSource as ITaskerAdministrationSource;
        _projectMembersSource = projectMembersSource ??
            _administrationSource as ITaskerProjectMembersSource ??
            workspaceSource as ITaskerProjectMembersSource;
        _settingsEditorSource = _administrationSource as ITaskerSettingsCatalogEditor;
        _liveSource = liveSource ?? workspaceSource as ITaskerLiveSource;
        _taskListPager = taskListPager ?? workspaceSource as ITaskerTaskListPager;
        _taskListQuerySource = workspaceSource as ITaskerTaskListQuerySource ??
            taskDetailSource as ITaskerTaskListQuerySource;
        _taskTreeSource = workspaceSource as ITaskerTaskTreeSource ??
            taskDetailSource as ITaskerTaskTreeSource ??
            _taskListQuerySource as ITaskerTaskTreeSource;
        _projectMetadataSource = workspaceSource as ITaskerProjectMetadataSource ??
            taskDetailSource as ITaskerProjectMetadataSource;
        _externalLinkOpener = externalLinkOpener ?? SystemExternalLinkOpener.Instance;
        _fixedRequestedWorkspacePath = string.IsNullOrWhiteSpace(requestedWorkspacePath)
            ? null
            : requestedWorkspacePath;
        _selectedWorkspacePath = settings.WorkspacePath;
        _preferredProjectId = settings.ProjectId;
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(2);
        _taskSearchDebounce = taskSearchDebounce ?? TimeSpan.FromMilliseconds(250);
        _taskListQueryDebounce = taskQueryDebounce ?? TimeSpan.FromMilliseconds(250);
        _liveRefreshDebounce = liveRefreshDebounce ?? TimeSpan.FromMilliseconds(300);
        _localProfile = localProfile ?? new LocalProfileStore();
        _platform = platform ?? PlatformServices.Stubs;
        _appUpdates = appUpdates ?? UnsupportedAppUpdateService.Instance;
        _appUpdateStatus = _appUpdates.Status;
        _workspaceRegistrar = workspaceRegistrar;
        _taskSearchSource = taskSearchSource ??
            taskDetailSource as ITaskerTaskSearchSource ??
            workspaceSource as ITaskerTaskSearchSource;
        _notificationsEnabled = settings.NotificationsEnabled;
        _serverHub = serverHub;
        _localization = new LocalizationService(settings.Language, systemCulture);
        _selectedSection = settings.Section;
        _selectedTheme = settings.Theme;
        _selectedLanguage = settings.Language;
        _sidebarVisible = settings.SidebarVisible;
        if (settings.TaskListStates is { Count: > 0 } savedTaskListStates)
        {
            foreach (var pair in savedTaskListStates)
            {
                _taskListStates[pair.Key] = pair.Value;
            }
        }

        if (_serverHub is not null)
        {
            InitializeSources(settings, workspaceName, requestedWorkspacePath);
        }
    }

    public event EventHandler<AppTheme>? ThemeChanged;

    /// <summary>
    /// Raised after an accessible (menu/keyboard) card move finished and the board was
    /// refreshed, so the view can put keyboard focus back on the moved card.
    /// </summary>
    public event Action<Guid>? BoardCardFocusRequested;

    /// <summary>Raised when an admin action asks the view to put text on the clipboard.</summary>
    public event Action<string>? CopyTextRequested;

    public Language CurrentLanguage => _localization.Language;

    public string LanguageLabel => _localization.LanguageCode;

    public bool HasWorkspace => _workspaceName is not null;

    public string WindowTitle => _workspaceName ?? AppName;

    public string WorkspaceTabTitle => _workspaceName ?? string.Empty;

    public string AppName => T(L10nKeys.AppName);

    public IReadOnlyList<TaskerProjectSummary> Projects => _snapshot?.Projects ?? [];

    public IReadOnlyList<TaskerBoardSummary> Boards => _snapshot?.SelectedProject?.Boards ?? [];

    public bool HasBoards => Boards.Count > 0;

    public IReadOnlyList<BoardChoiceItem> BoardChoices => _boardChoices;

    public bool HasBoardChoices => _boardChoices.Count > 0;

    public Guid? SelectedBoardId => _selectedBoardId;

    public string BoardName => _boardName;

    public IReadOnlyList<BoardColumnItem> BoardColumns => _boardColumns;

    public string BoardCardsCountText => _boardCardsCountText;

    public bool IsBoardLoading => _boardPhase == BoardPhase.Loading;

    public bool IsBoardReady => _boardPhase == BoardPhase.Ready;

    public bool IsBoardEmpty => _boardPhase == BoardPhase.Empty;

    public bool IsBoardError => _boardPhase == BoardPhase.Error;

    public string BoardErrorText => _boardError;

    public string BoardLoadingText => T(L10nKeys.BoardLoading);

    public string BoardEmptyText => T(L10nKeys.BoardNoBoards);

    public string BoardRetryLabel => T(L10nKeys.TaskListRetry);

    public string BoardQueryLabel => T(L10nKeys.QueryLabel);

    public string BoardQueryPlaceholder => T(L10nKeys.QueryPlaceholder);

    public string BoardQueryApplyLabel => T(L10nKeys.SettingsChangeApply);

    public string BoardQueryClearLabel => T(L10nKeys.QueryClear);

    public string BoardEditButtonLabel => T(L10nKeys.BoardEdit);

    public string BoardEditButtonTooltip => T(L10nKeys.BoardEditHelp);

    public string BoardNewButtonLabel => T(L10nKeys.PaletteNewBoard);

    public string SidebarNewBoardLabel => T(L10nKeys.BoardTitleNew);

    public string BoardQueryDraft
    {
        get => _boardQueryDraft;
        set
        {
            var value2 = value ?? string.Empty;
            if (_boardQueryDraft == value2)
            {
                return;
            }

            _boardQueryDraft = value2;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasBoardQueryDraft));
            OnPropertyChanged(nameof(CanApplyBoardQuery));
        }
    }

    public bool HasBoardQueryDraft => !string.IsNullOrWhiteSpace(_boardQueryDraft);

    public bool HasBoardQuery => !string.IsNullOrWhiteSpace(_boardQuery);

    public bool CanApplyBoardQuery =>
        IsBoardScreenVisible &&
        !IsBoardDropInteractionActive &&
        !_isBoardMoveInProgress &&
        !IsBoardDialogOpen &&
        !string.Equals(_boardQueryDraft.Trim(), _boardQuery.Trim(), StringComparison.Ordinal);

    public string BoardOutsideText =>
        string.Format(T(L10nKeys.BoardOutsideCount), _boardOutsideCount);

    public int BoardOutsideCount => _boardOutsideCount;

    public bool HasBoardOutside =>
        IsBoardReady && EffectiveBoardQuery is null && _boardOutsideCount > 0;

    public string BoardOutsideShowLabel => T(L10nKeys.BoardOutsideShow);

    public string BoardOutsideTitle => T(L10nKeys.BoardOutsideTitle);

    public string BoardOutsideBody => T(L10nKeys.BoardOutsideBody);

    public string BoardOutsideCloseLabel => T(L10nKeys.BoardClose);

    public string BoardOutsideEmptyText => T(L10nKeys.BoardOutsideEmpty);

    public string BoardOutsideLoadingLabel => T(L10nKeys.BoardOutsideLoading);

    public bool IsBoardOutsideOpen => _isBoardOutsideOpen;

    public bool IsBoardOutsideLoading => _isBoardOutsideLoading;

    public string BoardOutsideError => _boardOutsideError;

    public bool HasBoardOutsideError => _boardOutsideError.Length > 0;

    public IReadOnlyList<BoardOutsideTaskItem> BoardOutsideTasks => _boardOutsideTasks;

    public bool HasBoardOutsideTasks => _boardOutsideTasks.Count > 0;

    public bool IsBoardOutsideEmpty =>
        _isBoardOutsideOpen && !_isBoardOutsideLoading && !HasBoardOutsideError && _boardOutsideTasks.Count == 0;

    public bool IsBoardEditorOpen => _isBoardEditorOpen;

    public bool IsBoardDialogOpen => _isBoardEditorOpen;

    public bool IsBoardEditorNew => _isBoardEditorNew;

    public string BoardEditorTitle =>
        T(_isBoardEditorNew ? L10nKeys.BoardTitleNew : L10nKeys.BoardTitleEdit);

    public string BoardEditorNameLabel => T(L10nKeys.BoardName);

    public string BoardEditorNamePlaceholder => T(L10nKeys.BoardNamePlaceholder);

    public string BoardEditorSetsLabel => T(L10nKeys.BoardSets);

    public string BoardEditorColumnsLabel => T(L10nKeys.BoardColumns);

    public string BoardEditorAddColumnLabel => T(L10nKeys.BoardAddColumnButton);

    public string BoardEditorColumnNamePlaceholder => T(L10nKeys.BoardColumnName);

    public string BoardEditorQueryLabel => T(L10nKeys.BoardQuery);

    public string BoardEditorQueryHint => T(L10nKeys.BoardQueryHint);

    public string BoardEditorDropLabel => T(L10nKeys.BoardDrop);

    public string BoardEditorColumnStatusesLabel => T(L10nKeys.BoardColumnStatuses);

    public string BoardEditorNoStatusesLabel => T(L10nKeys.BoardNoStatuses);

    public string BoardEditorNoSetsLabel => T(L10nKeys.BoardNoSets);

    public string BoardEditorAutoLabel => T(L10nKeys.BoardDropAuto);

    public string BoardEditorSaveLabel => T(L10nKeys.CommonSave);

    public string BoardEditorCancelLabel => T(L10nKeys.CommonCancel);

    public string BoardEditorCloseLabel => T(L10nKeys.BoardClose);

    public string BoardEditorDeleteLabel => T(L10nKeys.BoardDelete);

    public string BoardEditorDeleteTitle => T(L10nKeys.BoardDeleteTitle);

    public string BoardEditorDeleteBody =>
        string.Format(T(L10nKeys.BoardDeleteBody), _boardEditorName);

    public bool IsBoardDeleteConfirmOpen => _isBoardDeleteConfirmOpen;

    public bool HasBoardEditorError => _boardEditorError.Length > 0;

    public string BoardEditorError => _boardEditorError;

    public bool IsBoardEditorBusy => _isBoardEditorBusy;

    public bool CanEditBoardEditor => _isBoardEditorOpen && !_isBoardEditorBusy && !_isBoardDeleteConfirmOpen;

    public bool CanCancelBoardEditor => _isBoardEditorOpen && !_isBoardEditorBusy;

    public bool CanSaveBoardEditor => _isBoardEditorOpen && !_isBoardEditorBusy && !_isBoardDeleteConfirmOpen;

    public bool CanDeleteBoardEditor =>
        _isBoardEditorOpen && !_isBoardEditorNew && !_isBoardEditorBusy && !_isBoardDeleteConfirmOpen;

    public bool CanCancelBoardDelete => _isBoardDeleteConfirmOpen && !_isBoardEditorBusy;

    public bool CanConfirmBoardDelete => _isBoardDeleteConfirmOpen && !_isBoardEditorBusy;

    public string BoardEditorName
    {
        get => _boardEditorName;
        set
        {
            if (_boardEditorName == value)
            {
                return;
            }

            _boardEditorName = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(BoardEditorDeleteBody));
            ClearBoardEditorError();
        }
    }

    public IReadOnlyList<BoardEditorSetOption> BoardEditorSets => _boardEditorSets;

    public IReadOnlyList<BoardEditorColumnItem> BoardEditorColumns => _boardEditorColumns;

    public bool HasBoardEditorSets => _boardEditorSets.Count > 0;

    public bool HasBoardEditorNoSets => _boardEditorSets.Count == 0;

    public bool HasBoardEditorColumns => _boardEditorColumns.Count > 0;

    public bool HasBoardEditorDeleteButton => !_isBoardEditorNew && _isBoardEditorOpen;

    public bool IsBoardScreenVisible =>
        SelectedSection == AppSection.Boards &&
        !IsTaskCardOpen &&
        _snapshot is
        {
            State: TaskerDaemonState.Running,
            WorkspaceKey: not null,
            SelectedProject: not null,
        } snapshot &&
        string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase);

    public Guid? DraggingBoardTaskId => _draggingBoardTaskId;

    public bool IsBoardDragActive => _draggingBoardTaskId is not null;

    public bool IsBoardMoveInProgress => _isBoardMoveInProgress;

    public bool IsBoardDropInteractionActive => _draggingBoardTaskId is not null || _isBoardMoveInProgress;

    public string BoardMoveMessage => _boardMoveMessage;

    public bool HasBoardMoveMessage => _boardMoveMessage.Length > 0;

    public bool IsBoardMoveError => _isBoardMoveError;

    public string BoardMoveBusyText => T(L10nKeys.BoardDropHint);

    public bool HasProjects => Projects.Count > 0;

    public IReadOnlyList<TaskListRow> TaskListRows => _taskListRows;

    public bool IsTaskListVisible =>
        SelectedSection == AppSection.Tasks && !IsTaskCardOpen &&
        ((_snapshot?.TaskList?.Tasks.Count ?? 0) > 0 || HasActiveTaskListControls);

    public string TaskListSearchQuery
    {
        get => _taskListSearchQuery;
        set
        {
            var text = value ?? string.Empty;
            if (!SetProperty(ref _taskListSearchQuery, text))
            {
                return;
            }

            OnPropertyChanged(nameof(HasTaskListSearchText));
            ScheduleTaskListSearch(text);
        }
    }

    public bool HasTaskListSearchText => _taskListSearchQuery.Length > 0;

    public string TaskListSearchPlaceholder => T(L10nKeys.TaskListSearchPlaceholder);

    public string TaskListSearchClearHelp => T(L10nKeys.TaskListSearchClear);

    public string SidebarSearchLabel => T(L10nKeys.SidebarSearch);

    public string SidebarSearchShortcutText =>
        OperatingSystem.IsMacOS() ? T(L10nKeys.SidebarSearchShortcut) : "Ctrl+K";

    public string TaskListSortButtonLabel => T(L10nKeys.TaskListSort);

    public bool HasActiveTaskListSort => _taskListSortKeys.Count > 0;

    public bool ShowTaskListSortPill => HasActiveTaskListSort && !_taskListQueryHasSort;

    public string TaskListActiveSortLabel
    {
        get
        {
            if (_taskListSortKeys.Count == 0)
            {
                return T(L10nKeys.TaskListSortDefault);
            }

            var first = _taskListSortKeys[0];
            return (first.Descending ? "↓ " : "↑ ") + TaskListSortKeyName(first.Key);
        }
    }

    public string TaskListSortToggleHelp => T(L10nKeys.TaskListSortToggle);

    public string TaskListSortRemoveHelp => T(L10nKeys.TaskListSortRemove);

    public IReadOnlyList<TaskListSortPillItem> TaskListSortPills => _taskListSortPills;

    public bool IsTaskListSortPopoverOpen => _isTaskListSortPopoverOpen;

    public string TaskListSortSearch
    {
        get => _taskListSortSearch;
        set
        {
            var text = value ?? string.Empty;
            if (string.Equals(_taskListSortSearch, text, StringComparison.Ordinal))
            {
                return;
            }

            _taskListSortSearch = text;
            OnPropertyChanged();
            RebuildFilteredTaskListSortFields();
        }
    }

    public IReadOnlyList<TaskListSortFieldOption> TaskListSortFieldOptions => _filteredTaskListSortFieldOptions;

    public bool HasTaskListSortFieldOptions => _filteredTaskListSortFieldOptions.Count > 0;

    public string TaskListSortHintText => T(L10nKeys.TaskListSortHint);

    public string TaskListSortSearchPlaceholder => T(L10nKeys.TaskListSortSearch);

    public string TaskListSortResetLabel => T(L10nKeys.TaskListSortReset);

    public string TaskListSortEmptyText => T(L10nKeys.TaskListSortEmpty);

    public string TaskListViewTitle => T(L10nKeys.TaskListView);

    public string TaskListViewGroupsLabel => T(L10nKeys.TaskListViewGroups);

    public string TaskListViewFlatLabel => T(L10nKeys.TaskListViewFlat);

    public string TaskListViewTreeLabel => T(L10nKeys.TaskListViewTree);

    public bool IsTaskListGroupedByStatus => _taskListGroupMode == TaskListGroupMode.Status;

    public bool IsTaskListFlat => _taskListGroupMode == TaskListGroupMode.None;

    public bool IsTaskListTree => _taskListGroupMode == TaskListGroupMode.Tree;

    public bool CanUseTaskListTree => _taskTreeSource is not null;

    public bool IsTaskListTreeLoading => _taskListTreeLoading;

    public bool IsTaskListFiltersPopoverOpen => _isTaskListFiltersPopoverOpen;

    public string TaskListFiltersButtonLabel =>
        HasActiveTaskListFilters
            ? string.Format(
                T(L10nKeys.TaskListFilterActive),
                (_taskListStatusFilterId is null ? 0 : 1) +
                (_taskListTypeFilterId is null ? 0 : 1) +
                _taskListFieldFilters.Count)
            : T(L10nKeys.TaskListFilter);

    public string TaskListFiltersTitle => T(L10nKeys.TaskListFilter);

    public string TaskListFiltersCloseLabel => T(L10nKeys.BoardClose);

    public bool HasActiveTaskListFilters =>
        _taskListStatusFilterId is not null ||
        _taskListTypeFilterId is not null ||
        _taskListFieldFilters.Count > 0;

    public bool ShowTaskListFiltersButton =>
        HasActiveTaskListFilters || IsTaskListFiltersPopoverOpen;

    public bool HasActiveTaskListControls =>
        _appliedTaskListSearchQuery.Length > 0 ||
        _appliedTaskListTaskQuery.Length > 0 ||
        HasActiveTaskListFilters;

    public bool ShowTaskListEmptyResult =>
        IsTaskListVisible && _taskListRows.Count == 0 &&
        _snapshot?.TaskList is not null && HasActiveTaskListControls;

    public string TaskListEmptyResultText => T(L10nKeys.TaskListEmpty);

    public string TaskListLoadingLabel => T(L10nKeys.TaskListLoading);

    public string TaskListFoundText =>
        string.Format(T(L10nKeys.TaskListFound), _taskListMatchedTaskCount);

    public bool HasTaskListFoundText => IsTaskListVisible;

    public IReadOnlyList<TaskListSortOption> TaskListSortOptions => _taskListSortOptions;

    public IReadOnlyList<TaskListGroupOption> TaskListGroupOptions => _taskListGroupOptions;

    public IReadOnlyList<TaskListFilterOption> TaskListStatusFilterOptions => _taskStatusFilterOptions;

    public IReadOnlyList<TaskListFilterOption> TaskListTypeFilterOptions => _taskTypeFilterOptions;

    public string TaskListSortLabel
    {
        get
        {
            if (_taskListSortKeys.Count == 0)
            {
                return $"{T(L10nKeys.TaskListSort)}: {T(L10nKeys.TaskListSortDefault)}";
            }

            var first = _taskListSortKeys[0];
            return $"{T(L10nKeys.TaskListSort)}: {TaskListSortKeyName(first.Key)}{(first.Descending ? " ↓" : " ↑")}";
        }
    }

    public string TaskListGroupLabel
    {
        get
        {
            var current = _taskListGroupOptions.FirstOrDefault(option => option.IsCurrent)?.Name
                          ?? T(L10nKeys.TaskListGroup);
            return $"{T(L10nKeys.TaskListGroup)}: {current}";
        }
    }

    public string TaskListStatusFilterLabel
    {
        get
        {
            var name = _taskListStatusFilterId is Guid statusId
                ? _snapshot?.TaskList?.Statuses.FirstOrDefault(status => status.Id == statusId)?.Name
                : null;
            return name is null
                ? T(L10nKeys.TaskListFilterStatus)
                : $"{T(L10nKeys.TaskListFilterStatus)}: {name}";
        }
    }

    public string TaskListTypeFilterLabel
    {
        get
        {
            var name = _taskListTypeFilterId is Guid typeId
                ? _listVocabulary?.TaskTypes.FirstOrDefault(type => type.Id == typeId)?.Name
                : null;
            return name is null
                ? T(L10nKeys.TaskListFilterType)
                : $"{T(L10nKeys.TaskListFilterType)}: {name}";
        }
    }

    public string TaskListFilterCountText =>
        string.Format(
            T(L10nKeys.TaskListFilterActive),
            (_taskListStatusFilterId is null ? 0 : 1) +
            (_taskListTypeFilterId is null ? 0 : 1) +
            _taskListFieldFilters.Count);

    public string TaskListClearFiltersLabel => T(L10nKeys.TaskListFilterClear);

    public int TaskListLoadedCount => _snapshot?.TaskList?.Tasks.Count ?? 0;

    public int TaskListTotalCount => _snapshot?.TaskList?.TotalTasks ?? 0;

    public bool HasMoreTaskListTasks =>
        _taskListQuerySource is not null && HasActiveServerTaskListCriteria
            ? _taskListServerResultApplied &&
              _appliedServerTaskListQuery is not null &&
              _snapshot?.TaskList?.HasMoreTasks == true
            : _snapshot?.TaskList?.HasMoreTasks == true && _taskListPager is not null;

    public bool IsLoadingMoreTasks => _isLoadingMoreTasks;

    public bool CanLoadMoreTaskList =>
        HasMoreTaskListTasks && !_isLoadingMoreTasks && !_isTaskListServerQueryLoading;

    public bool ShowTaskListPagination => IsTaskListVisible && TaskListTotalCount > 0;

    public string TaskListPaginationText =>
        string.Format(T(L10nKeys.TaskListPaginationLoaded), TaskListLoadedCount, TaskListTotalCount);

    public string TaskListLoadMoreLabel =>
        _isLoadingMoreTasks ? T(L10nKeys.TaskListLoading) : T(L10nKeys.TaskListPaginationLoadMore);

    public string TaskListLoadMoreError => _taskListLoadMoreError;

    public bool HasTaskListLoadMoreError => _taskListLoadMoreError.Length > 0;

    public bool IsLiveConnected => _isLiveConnected;

    /// <summary>The last pointwise live patch failed and its changes are queued for a retry.</summary>
    public bool HasStaleTaskList => _liveTaskListStale;

    /// <summary>
    /// SSE is not connected while the daemon is reachable: polling is the active fallback
    /// (or the stream is still connecting / reconnecting after a failure).
    /// </summary>
    public bool IsLiveFallback => !_isLiveConnected && !IsLiveOffline;

    /// <summary>The daemon is stopped or errored: nothing can be live.</summary>
    public bool IsLiveOffline => _snapshot is { State: TaskerDaemonState.Stopped or TaskerDaemonState.Error };

    public string LiveStatusText => T(CurrentLiveStatusKeys().Text);

    public string LiveStatusTooltip => T(CurrentLiveStatusKeys().Help);

    private bool IsLiveWorkspaceEligible =>
        _snapshot is { State: TaskerDaemonState.Running, WorkspaceKey: not null } snapshot &&
        string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase);

    private (string Text, string Help) CurrentLiveStatusKeys()
    {
        if (_isLiveConnected)
        {
            return (L10nKeys.LiveConnected, L10nKeys.LiveConnectedHelp);
        }

        if (_snapshot is null || _snapshot.State == TaskerDaemonState.Starting)
        {
            return (L10nKeys.LiveConnecting, L10nKeys.LiveConnectingHelp);
        }

        if (IsLiveOffline)
        {
            return (L10nKeys.LiveOffline, L10nKeys.LiveOfflineHelp);
        }

        if (_liveSource is null || !IsLiveWorkspaceEligible)
        {
            return (L10nKeys.LivePolling, L10nKeys.LivePollingHelp);
        }

        return _liveStreamFailed
            ? (L10nKeys.LiveReconnecting, L10nKeys.LiveReconnectingHelp)
            : (L10nKeys.LiveConnecting, L10nKeys.LiveConnectingHelp);
    }

    private void NotifyLiveStatusChanged()
    {
        OnPropertyChanged(nameof(IsLiveConnected));
        OnPropertyChanged(nameof(IsLiveFallback));
        OnPropertyChanged(nameof(IsLiveOffline));
        OnPropertyChanged(nameof(LiveStatusText));
        OnPropertyChanged(nameof(LiveStatusTooltip));
    }

    public bool IsTaskCardOpen => _selectedTaskId is not null;

    /// <summary>The task id whose card is open; the view resets scroll only when this changes.</summary>
    public Guid? TaskCardTaskId => _selectedTaskId;

    public bool IsTaskCardVisible =>
        SelectedSection == _taskCardOriginSection && IsTaskCardOpen;

    public bool IsTaskCardReady =>
        IsTaskCardVisible && !_taskCardLoading && _taskCardError is null && _selectedTask is not null;

    public bool IsTaskCardLoadingVisible => IsTaskCardVisible && _taskCardLoading;

    public bool IsTaskStatusUpdating => _isTaskStatusUpdating;

    public bool CanChangeTaskStatus =>
        IsTaskCardReady && !_isTaskStatusUpdating && !IsEditingTaskCard && !_isTaskContentSaving &&
        !_isTaskFieldSaving && !_isTaskTypeUpdating && !_isTaskDeleting &&
        _taskDetailSource is not null && _taskStatusOptions.Count > 1;

    public string TaskCardActionMessage => _taskCardActionMessage;

    public bool HasTaskCardActionMessage => !string.IsNullOrWhiteSpace(_taskCardActionMessage);

    public string ToastMessage => _toastMessage;

    public bool HasToastMessage => _toastMessage.Length > 0;

    public bool IsToastFailure => HasToastMessage && _toastIsFailure;

    public bool IsToastSuccess => HasToastMessage && !_toastIsFailure;

    public IReadOnlyList<TaskStatusOption> TaskStatusOptions => _taskStatusOptions;

    public string TaskCardRetryLabel => T(L10nKeys.TaskListRetry);

    public bool CanRetryTask => IsTaskCardVisible && !_taskCardLoading && _taskCardError is not null;

    public bool IsEditingTaskCard => IsTaskCardReady && _isEditingTaskCard;

    public bool IsTaskCardViewMode => IsTaskCardReady && !_isEditingTaskCard;

    public bool IsTaskCardDescriptionVisible => IsTaskCardViewMode && HasTaskCardDescription;

    public bool IsTaskDescriptionPlaceholderVisible => IsTaskCardViewMode && !HasTaskCardDescription;

    public string TaskDescriptionPlaceholder => T(L10nKeys.TaskDetailDescriptionPlaceholder);

    public bool IsTaskContentSaving => _isTaskContentSaving;

    public bool IsTaskTitleEditable => IsTaskCardReady && !_isTaskContentSaving;

    public bool CanBeginEditingTask => IsTaskCardViewMode && !_isTaskContentSaving && _taskDetailSource is not null;

    public bool CanSaveTaskContent => IsEditingTaskCard && !_isTaskContentSaving;

    public bool CanCancelTaskEdit => IsEditingTaskCard && !_isTaskContentSaving;

    public string TaskTitleDraft
    {
        get => _taskTitleDraft;
        set => SetProperty(ref _taskTitleDraft, value);
    }

    public string TaskDescriptionDraft
    {
        get => _taskDescriptionDraft;
        set => SetProperty(ref _taskDescriptionDraft, value);
    }

    public string TaskCardEditLabel => T(L10nKeys.TaskDetailCommentEdit);

    public string TaskCardSaveLabel => T(L10nKeys.CommonSave);

    public string TaskCardCancelLabel => T(L10nKeys.CommonCancel);

    public string TaskCardMessage
    {
        get
        {
            if (!IsTaskCardVisible)
            {
                return string.Empty;
            }

            if (_taskCardLoading)
            {
                return T(L10nKeys.TaskListLoading);
            }

            if (_taskCardError is not null)
            {
                return _taskCardError;
            }

            return _selectedTask is null ? T(L10nKeys.TaskDetailMissing) : string.Empty;
        }
    }

    public bool HasTaskCardMessage => TaskCardMessage.Length > 0;

    public string TaskCardTitle => _selectedTask?.Title ?? string.Empty;

    public string TaskCardDescription => _selectedTask?.Description ?? string.Empty;

    public bool HasTaskCardDescription => !string.IsNullOrWhiteSpace(TaskCardDescription);

    public IReadOnlyList<TaskCardFieldItem> TaskCardFields => _taskCardFields;

    public bool HasTaskCardFields => _taskCardFields.Count > 0;

    public IReadOnlyList<TaskCardLinkItem> TaskCardLinks => _taskCardLinks;

    public bool HasTaskCardLinks => _taskCardLinks.Count > 0;

    public IReadOnlyList<string> TaskCardSeries => _taskCardSeries;

    public bool HasTaskCardSeries => _taskCardSeries.Count > 0;

    public IReadOnlyList<string> TaskCardSeriesPrefixes =>
        _snapshot?.TaskList?.Series.Select(series => series.Prefix).ToArray() ?? [];

    public string TaskCardReference => _taskCardReference;

    public string TaskCardStatusName => _taskCardStatusName;

    public string TaskCardStatusColorHex => _taskCardStatusColorHex;

    public TaskStatusGlyph? TaskCardStatusGlyph => _taskCardStatusGlyph;

    public string TaskCardCreatedText => _taskCardCreatedText;

    public string TaskCardUpdatedText => _taskCardUpdatedText;

    public string TaskCardBackLabel => T(L10nKeys.TaskDetailBack);

    public string TaskCardStatusTitle => T(L10nKeys.TaskDetailStatus);

    public string TaskCardSeriesTitle => T(L10nKeys.TaskDetailSeries);

    public string TaskCardCreatedTitle => T(L10nKeys.TaskDetailCreated);

    public string TaskCardUpdatedTitle => T(L10nKeys.TaskDetailUpdated);

    public string TaskCardFieldsTitle => T(L10nKeys.TaskListColumnFields);

    public string TaskCardLinksTitle => T(L10nKeys.TaskDetailLinks);

    public IReadOnlyList<TaskCardCommentItem> TaskComments => _taskComments;

    public bool HasTaskComments => _taskComments.Count > 0;

    public bool AreTaskCommentsLoading => _commentsLoading;

    public bool AreTaskCommentsLoaded => _commentsLoaded;

    public bool HasTaskCommentsError => _commentsError is not null;

    public string TaskCommentsError => _commentsError ?? string.Empty;

    public bool ShowTaskCommentsEmpty =>
        IsTaskCardReady && _commentsLoaded && !_commentsLoading && _taskComments.Count == 0;

    public string TaskCommentsTitle => T(L10nKeys.TaskDetailComments).ToUpperInvariant();

    public string TaskCommentsCountText =>
        _taskCommentModels.Count(comment => !comment.Deleted).ToString(CultureInfo.InvariantCulture);

    public bool HasTaskCommentsCount => _taskCommentModels.Any(comment => !comment.Deleted);

    public string TaskCommentsLoadingText => T(L10nKeys.TaskListLoading);

    public string TaskCommentsEmptyText => T(L10nKeys.TaskDetailCommentsEmpty);

    public string TaskCommentsRetryLabel => T(L10nKeys.TaskListRetry);

    public string NewCommentPlaceholder => T(L10nKeys.TaskDetailCommentPlaceholder);

    public string CommentSendLabel => T(L10nKeys.TaskDetailCommentSend);

    public string CommentReplySendLabel => T(L10nKeys.TaskDetailCommentReply);

    public string CommentSaveLabel => T(L10nKeys.TaskDetailCommentSave);

    public string CommentCancelLabel => T(L10nKeys.CommonCancel);

    public string CommentHintSend => T(L10nKeys.TaskDetailCommentHintSend);

    public string CommentHintSave => T(L10nKeys.TaskDetailCommentHintSave);

    public string CommentReplyPlaceholder => T(L10nKeys.TaskDetailCommentReplyPlaceholder);

    public string CommentReplyCancelHelp => T(L10nKeys.TaskDetailCommentReplyCancel);

    public string CommentEditHeading => T(L10nKeys.TaskDetailCommentEdit);

    public string CommentDeleteTitle => T(L10nKeys.TaskDetailCommentDeleteTitle);

    public string CommentDeleteActionLabel => T(L10nKeys.TaskDetailCommentDelete);

    public bool HasCommentReplyTarget => _commentReplyTargetId is not null;

    public bool IsEditingComment => _commentEditTargetId is not null;

    public string CommentReplyHeading =>
        _commentReplyTargetId is Guid replyId &&
        _taskCommentModels.FirstOrDefault(comment => comment.Id == replyId) is { } replyTarget
            ? string.Format(
                T(L10nKeys.TaskDetailCommentReplyTo),
                replyTarget.Author?.Name ?? T(L10nKeys.TaskDetailCommentDeleted))
            : string.Empty;

    public string CommentEditAuthor =>
        _commentEditTargetId is Guid editId &&
        _taskCommentModels.FirstOrDefault(comment => comment.Id == editId) is { } editTarget
            ? editTarget.Author?.Name ?? string.Empty
            : string.Empty;

    public bool HasPendingCommentDelete => _commentDeleteTargetId is not null;

    public string CommentDeleteMessage =>
        _commentDeleteTargetId is Guid deleteId && _taskCommentModels.Any(comment => comment.ParentId == deleteId)
            ? T(L10nKeys.TaskDetailCommentDeleteKeeps)
            : T(L10nKeys.TaskDetailCommentDeleteGone);

    public bool CanEditComments => IsTaskCardReady && !_isCommentMutating;

    public bool CanSubmitNewComment => CanEditComments && _newCommentDraft.Trim().Length > 0;

    public bool CanSubmitCommentReply =>
        CanEditComments && HasCommentReplyTarget && _commentReplyDraft.Trim().Length > 0;

    public bool CanSubmitCommentEdit =>
        CanEditComments && IsEditingComment && _commentEditDraft.Trim().Length > 0;

    public bool CanBeginCommentAction => IsTaskCardReady && !_isCommentMutating;

    public bool IsCommentMutationInProgress => _isCommentMutating;

    public string NewCommentDraft
    {
        get => _newCommentDraft;
        set
        {
            var text = value ?? string.Empty;
            if (!SetProperty(ref _newCommentDraft, text))
            {
                return;
            }

            StoreCommentDraft(NewCommentSlot, text);
            OnPropertyChanged(nameof(CanSubmitNewComment));
        }
    }

    public string CommentReplyDraft
    {
        get => _commentReplyDraft;
        set
        {
            var text = value ?? string.Empty;
            if (!SetProperty(ref _commentReplyDraft, text))
            {
                return;
            }

            if (_commentReplyTargetId is Guid replyId)
            {
                StoreCommentDraft(ReplyCommentSlot(replyId), text);
            }

            OnPropertyChanged(nameof(CanSubmitCommentReply));
        }
    }

    public string CommentEditDraft
    {
        get => _commentEditDraft;
        set
        {
            var text = value ?? string.Empty;
            if (!SetProperty(ref _commentEditDraft, text))
            {
                return;
            }

            if (_commentEditTargetId is Guid editId)
            {
                StoreCommentDraft(EditCommentSlot(editId), text);
            }

            OnPropertyChanged(nameof(CanSubmitCommentEdit));
        }
    }

    public IReadOnlyList<TaskCardFieldEditorItem> TaskCardFieldEditors => _taskCardFieldEditors;

    public bool HasTaskCardFieldEditors => _taskCardFieldEditors.Count > 0;

    public string TaskCardTypeTitle => T(L10nKeys.TaskDetailType);

    public string TaskCardTypeName =>
        string.IsNullOrWhiteSpace(_taskCardTypeName) ? "—" : _taskCardTypeName;

    public IReadOnlyList<TaskTypeOption> TaskTypeOptions => _taskTypeOptions;

    public bool CanChangeTaskType =>
        IsTaskCardReady && !IsTaskCardMutating && _taskDetailSource is not null && _taskTypeOptions.Count > 1;

    public bool IsTaskTypeUpdating => _isTaskTypeUpdating;

    public bool HasPendingTaskTypeChange => IsTaskCardReady && _pendingTaskTypeId is not null;

    public string TaskTypeChangeTitle
    {
        get
        {
            if (_pendingTaskTypeId is not Guid typeId)
            {
                return string.Empty;
            }

            var name = _taskVocabulary?.TaskTypes.FirstOrDefault(type => type.Id == typeId)?.Name
                       ?? _taskTypeOptions.FirstOrDefault(type => type.Id == typeId)?.Name
                       ?? string.Empty;
            return string.Format(T(L10nKeys.TaskDetailTypeChange), name);
        }
    }

    public string TaskTypeChangeHint => T(L10nKeys.TaskDetailTypeChangeHint);

    public IReadOnlyList<TaskTypeStatusChoice> TaskTypeStatusChoices => _taskTypeStatusChoices;

    public string TaskTypeCancelLabel => T(L10nKeys.CommonCancel);

    private TaskerTaskFieldView? EditingTaskField =>
        _editingFieldId is Guid fieldId
            ? _selectedTask?.FieldViews.FirstOrDefault(candidate => candidate.FieldId == fieldId)
            : null;

    public bool IsEditingTaskField => IsTaskCardReady && EditingTaskField is not null;

    public string FieldEditHeading
    {
        get
        {
            var taskField = EditingTaskField;
            return taskField is null
                ? string.Empty
                : taskField.Required ? taskField.Name + " *" : taskField.Name;
        }
    }

    public string FieldEditTypeLabel
    {
        get
        {
            var taskField = EditingTaskField;
            if (taskField is null)
            {
                return string.Empty;
            }

            var key = taskField.Type switch
            {
                "string" => L10nKeys.TaskDetailTypeString,
                "int" => L10nKeys.TaskDetailTypeInt,
                "float" => L10nKeys.TaskDetailTypeFloat,
                "bool" => L10nKeys.TaskDetailTypeBool,
                "date" => L10nKeys.TaskDetailTypeDate,
                "enum" => L10nKeys.TaskDetailTypeEnum,
                _ => string.Empty,
            };
            var label = key.Length == 0 ? taskField.Type : T(key);
            return taskField.Multiple ? $"{label} · {T(L10nKeys.TaskDetailMultiple)}" : label;
        }
    }

    public string FieldEditPlaceholder =>
        EditingTaskField?.Type == "date" ? "yyyy-MM-dd" : T(L10nKeys.TaskDetailValue);

    public bool FieldEditIsBool => _fieldEditIsBool;

    public bool FieldEditIsSingleEnum => _fieldEditIsSingleEnum;

    public bool FieldEditIsMultipleEnum => _fieldEditIsMultipleEnum;

    public bool FieldEditIsSingleDate => _fieldEditIsSingleDate;

    public bool FieldEditIsMultipleDraft => _fieldEditIsMultipleDraft;

    public IReadOnlyList<TaskFieldEditDraftItem> FieldEditDrafts => _fieldEditDrafts;

    public string FieldEditAddValueLabel => T(L10nKeys.TaskDetailAddValue);

    public string FieldEditRemoveValueLabel => T(L10nKeys.TaskDetailRemove);

    public DateTime? FieldEditDate
    {
        get => _fieldEditDate;
        set
        {
            if (!SetProperty(ref _fieldEditDate, value))
            {
                return;
            }

            if (!_syncingFieldEditDate)
            {
                _syncingFieldEditDate = true;
                _fieldEditDraft = value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
                _syncingFieldEditDate = false;
                OnPropertyChanged(nameof(FieldEditDraft));
            }

            ClearTaskFieldValidation();
        }
    }

    public bool FieldEditUsesTextInput => _fieldEditUsesTextInput;

    public bool FieldEditAcceptsReturn => _fieldEditAcceptsReturn;

    public string FieldEditDraft
    {
        get => _fieldEditDraft;
        set
        {
            var text = value ?? string.Empty;
            if (!SetProperty(ref _fieldEditDraft, text))
            {
                return;
            }

            if (!_syncingFieldEditDate && _fieldEditIsSingleDate)
            {
                _syncingFieldEditDate = true;
                _fieldEditDate = TryParseFieldDate(text);
                _syncingFieldEditDate = false;
                OnPropertyChanged(nameof(FieldEditDate));
            }

            if (!_syncingFieldEditDrafts && _fieldEditIsMultipleDraft)
            {
                RebuildFieldEditDraftsFromDraftText(text);
            }

            ClearTaskFieldValidation();
        }
    }

    public bool FieldEditBoolDraft
    {
        get => _fieldEditBoolDraft;
        set
        {
            if (!SetProperty(ref _fieldEditBoolDraft, value))
            {
                return;
            }

            OnPropertyChanged(nameof(FieldEditBoolDisplay));
            ClearTaskFieldValidation();
        }
    }

    public string FieldEditBoolDisplay =>
        _fieldEditBoolDraft ? T(L10nKeys.TaskDetailYes) : T(L10nKeys.TaskDetailNo);

    public IReadOnlyList<TaskFieldEditEnumOption> FieldEditEnumOptions => _fieldEditEnumOptions;

    public TaskFieldEditEnumOption? FieldEditSelectedEnumOption
    {
        get => _fieldEditSelectedEnumOption;
        set
        {
            if (!SetProperty(ref _fieldEditSelectedEnumOption, value))
            {
                return;
            }

            ClearTaskFieldValidation();
        }
    }

    public IReadOnlyList<TaskFieldEnumChoice> FieldEditEnumChoices => _fieldEditEnumChoices;

    public string TaskFieldValidationMessage => _taskFieldValidationMessage;

    public bool HasTaskFieldValidationMessage => _taskFieldValidationMessage.Length > 0;

    public bool IsTaskFieldSaving => _isTaskFieldSaving;

    public bool CanEditTaskFieldValue => IsEditingTaskField && !_isTaskFieldSaving;

    public bool CanSaveTaskField => IsEditingTaskField && !_isTaskFieldSaving;

    public bool CanClearTaskField =>
        IsEditingTaskField && !_isTaskFieldSaving && EditingTaskField is { Required: false };

    public bool CanCancelTaskFieldEdit => IsEditingTaskField && !_isTaskFieldSaving;

    public string TaskFieldSaveLabel => T(L10nKeys.CommonSave);

    public string TaskFieldClearLabel => T(L10nKeys.TaskDetailClear);

    public string TaskFieldCancelLabel => T(L10nKeys.CommonCancel);

    public string AddTaskFieldLabel => T(L10nKeys.TaskDetailAddField);

    public string CreateOwnFieldLabel => T(L10nKeys.TaskDetailOwnField);

    public string AddTaskFieldEmptyText => T(L10nKeys.TaskDetailAddFieldEmpty);

    public string TaskFieldsEmptyText => T(L10nKeys.TaskDetailFieldsEmpty);

    public IReadOnlyList<TaskFieldCatalogOption> AddableTaskFields => _addableTaskFields;

    public bool ShowTaskCardFieldsSection => IsTaskCardReady;

    public bool ShowTaskFieldsEmpty => IsTaskCardReady && _taskCardFieldEditors.Count == 0;

    public bool IsTaskFieldStructureSaving => _isTaskFieldStructureSaving;

    public bool CanManageTaskFields =>
        IsTaskCardReady &&
        !IsTaskCardMutating &&
        _taskDetailSource is not null &&
        _taskVocabulary is not null &&
        !IsEditingTaskField &&
        !IsEditingOwnField &&
        _taskFieldDeleteTargetId is null &&
        !IsTaskDeleteConfirmVisible &&
        !HasPendingTaskTypeChange;

    public bool CanAddTaskField => CanManageTaskFields;

    public bool CanCreateOwnField => CanManageTaskFields;

    public bool HasPendingTaskFieldDelete =>
        IsTaskCardReady && _taskFieldDeleteTargetId is Guid deleteId &&
        _selectedTask?.FieldViews.Any(candidate => candidate.FieldId == deleteId &&
            !string.Equals(candidate.Source, "type", StringComparison.OrdinalIgnoreCase)) == true;

    public bool CanConfirmTaskFieldDelete => HasPendingTaskFieldDelete && !IsTaskCardMutating;

    public bool CanCancelTaskFieldDelete => HasPendingTaskFieldDelete && !IsTaskCardMutating;

    public string TaskFieldDeleteTitle => T(L10nKeys.TaskDetailFieldDeleteTitle);

    public string TaskFieldDeleteMessage
    {
        get
        {
            var taskField = _taskFieldDeleteTargetId is Guid id
                ? _selectedTask?.FieldViews.FirstOrDefault(candidate => candidate.FieldId == id)
                : null;
            return taskField is null
                ? string.Empty
                : string.Format(T(L10nKeys.TaskDetailFieldDeleteMessage), taskField.Name);
        }
    }

    public string TaskFieldDeleteConfirmLabel => T(L10nKeys.TaskDetailRemove);

    public string TaskFieldDeleteCancelLabel => T(L10nKeys.CommonCancel);

    public bool IsEditingOwnField => IsTaskCardReady && _isEditingOwnField;

    public bool IsOwnFieldSaving => _isOwnFieldSaving;

    public bool OwnFieldEditingExisting => IsEditingOwnField && _editingOwnFieldId is not null;

    public string OwnFieldEditHeading =>
        _editingOwnFieldId is null ? T(L10nKeys.TaskDetailOwnFieldTitle) : T(L10nKeys.TaskDetailOwnFieldEditTitle);

    public string OwnFieldReplaceHint => T(L10nKeys.TaskDetailOwnFieldReplaceHint);

    public bool ShowOwnFieldReplaceHint => OwnFieldEditingExisting;

    public string OwnFieldNameLabel => T(L10nKeys.TaskDetailFieldName);

    public string OwnFieldTypeLabel => T(L10nKeys.TaskDetailFieldType);

    public string OwnFieldEnumLabel => T(L10nKeys.TaskDetailEnumPick);

    public string OwnFieldValueLabel => T(L10nKeys.TaskDetailValue);

    public string OwnFieldMultipleLabel => T(L10nKeys.SettingsFieldMultiple);

    public string OwnFieldRequiredLabel => T(L10nKeys.TaskDetailRequired);

    public string OwnFieldEnumRequiredText => T(L10nKeys.SettingsFieldEnumRequired);

    public string OwnFieldSaveLabel => T(L10nKeys.CommonSave);

    public string OwnFieldCancelLabel => T(L10nKeys.CommonCancel);

    public string OwnFieldNameDraft
    {
        get => _ownFieldNameDraft;
        set
        {
            if (SetProperty(ref _ownFieldNameDraft, value ?? string.Empty))
            {
                ClearOwnFieldValidation();
            }
        }
    }

    public IReadOnlyList<TaskFieldTypeOption> OwnFieldTypeOptions => _ownFieldTypeOptions;

    public TaskFieldTypeOption? OwnFieldSelectedTypeOption
    {
        get => _ownFieldSelectedTypeOption;
        set
        {
            if (!SetProperty(ref _ownFieldSelectedTypeOption, value) || value is null)
            {
                return;
            }

            if (string.Equals(_ownFieldType, value.Value, StringComparison.Ordinal))
            {
                return;
            }

            _ownFieldType = value.Value;
            ResetOwnFieldValueInputs();
            if (_ownFieldType == "enum")
            {
                RefreshOwnFieldEnumValueInputs();
            }

            ClearOwnFieldValidation();
            NotifyTaskCardChanged();
        }
    }

    public IReadOnlyList<TaskFieldEnumOption> OwnFieldEnumOptions => _ownFieldEnumOptions;

    public TaskFieldEnumOption? OwnFieldSelectedEnumOption
    {
        get => _ownFieldSelectedEnumOption;
        set
        {
            if (!SetProperty(ref _ownFieldSelectedEnumOption, value))
            {
                return;
            }

            if (value is null || _ownFieldEnumId == value.Id)
            {
                return;
            }

            _ownFieldEnumId = value.Id;
            RefreshOwnFieldEnumValueInputs();
            ClearOwnFieldValidation();
            NotifyTaskCardChanged();
        }
    }

    public bool OwnFieldShowNoEnums => IsEditingOwnField && OwnFieldIsEnum && _ownFieldEnumOptions.Count == 0;

    public bool OwnFieldMultipleDraft
    {
        get => _ownFieldMultipleDraft;
        set
        {
            if (!SetProperty(ref _ownFieldMultipleDraft, value))
            {
                return;
            }

            ResetOwnFieldValueInputs();
            if (_ownFieldType == "enum")
            {
                RefreshOwnFieldEnumValueInputs();
            }

            ClearOwnFieldValidation();
            NotifyTaskCardChanged();
        }
    }

    public bool OwnFieldRequiredDraft
    {
        get => _ownFieldRequiredDraft;
        set
        {
            if (SetProperty(ref _ownFieldRequiredDraft, value))
            {
                ClearOwnFieldValidation();
            }
        }
    }

    public bool OwnFieldIsEnum => _ownFieldType == "enum";

    public bool OwnFieldIsBool => _ownFieldType == "bool" && !_ownFieldMultipleDraft;

    public bool OwnFieldIsSingleEnum => OwnFieldIsEnum && !_ownFieldMultipleDraft;

    public bool OwnFieldIsMultipleEnum => OwnFieldIsEnum && _ownFieldMultipleDraft;

    public bool OwnFieldUsesValueText => OwnFieldIsEnum
        ? false
        : _ownFieldType != "bool" || _ownFieldMultipleDraft;

    public bool OwnFieldValueAcceptsReturn => _ownFieldMultipleDraft || _ownFieldType == "string";

    public string OwnFieldValuePlaceholder => _ownFieldType switch
    {
        "date" => "yyyy-MM-dd",
        "bool" => "true / false",
        _ => T(L10nKeys.TaskDetailValue),
    };

    public string OwnFieldValueDraft
    {
        get => _ownFieldValueDraft;
        set
        {
            if (SetProperty(ref _ownFieldValueDraft, value ?? string.Empty))
            {
                ClearOwnFieldValidation();
            }
        }
    }

    public bool OwnFieldBoolDraft
    {
        get => _ownFieldBoolDraft;
        set
        {
            if (SetProperty(ref _ownFieldBoolDraft, value))
            {
                OnPropertyChanged(nameof(OwnFieldBoolDisplay));
                ClearOwnFieldValidation();
            }
        }
    }

    public string OwnFieldBoolDisplay => _ownFieldBoolDraft ? T(L10nKeys.TaskDetailYes) : T(L10nKeys.TaskDetailNo);

    public IReadOnlyList<TaskFieldEditEnumOption> OwnFieldEnumValueOptions => _ownFieldEnumValueOptions;

    public TaskFieldEditEnumOption? OwnFieldSelectedEnumValueOption
    {
        get => _ownFieldSelectedEnumValueOption;
        set
        {
            if (SetProperty(ref _ownFieldSelectedEnumValueOption, value))
            {
                ClearOwnFieldValidation();
            }
        }
    }

    public IReadOnlyList<TaskFieldEnumChoice> OwnFieldEnumValueChoices => _ownFieldEnumValueChoices;

    public string OwnFieldValidationMessage => _ownFieldValidationMessage;

    public bool HasOwnFieldValidationMessage => _ownFieldValidationMessage.Length > 0;

    public bool CanSaveOwnField => IsEditingOwnField && !_isOwnFieldSaving;

    public bool CanCancelOwnFieldEdit => IsEditingOwnField && !_isOwnFieldSaving;

    public string TaskDetailYesLabel => T(L10nKeys.TaskDetailYes);

    public string TaskDetailNoLabel => T(L10nKeys.TaskDetailNo);

    public bool IsTaskDeleting => _isTaskDeleting;

    public bool IsTaskDeleteConfirmVisible => IsTaskCardReady && _isConfirmingTaskDelete;

    public bool CanStartTaskDelete =>
        IsTaskCardReady && !IsTaskCardMutating && !_isConfirmingTaskDelete && _taskDetailSource is not null;

    public bool CanConfirmTaskDelete =>
        IsTaskDeleteConfirmVisible && !_isTaskDeleting && !_isTaskFieldSaving && !_isTaskTypeUpdating &&
        !_isTaskStatusUpdating && !_isTaskContentSaving;

    public bool CanCancelTaskDelete => IsTaskDeleteConfirmVisible && !_isTaskDeleting;

    public string TaskCardActionsTitle => T(L10nKeys.TaskDetailActions);

    public string TaskDeleteActionLabel => T(L10nKeys.TaskDetailDeleteAction);

    public string TaskDeleteConfirmLabel => T(L10nKeys.TaskDetailDelete);

    public string TaskDeleteCancelLabel => T(L10nKeys.CommonCancel);

    public string TaskDeleteTitle => string.Format(
        T(L10nKeys.TaskDetailDeleteTitle),
        string.IsNullOrWhiteSpace(TaskCardReference) ? TaskCardTitle : TaskCardReference);

    public string TaskDeleteMessage => string.Format(T(L10nKeys.TaskDetailDeleteMessage), TaskCardTitle);

    public string TaskDeleteBusyText => T(L10nKeys.TaskListLoading);

    private bool IsTaskCardMutating =>
        _isTaskStatusUpdating || _isTaskContentSaving || _isTaskFieldSaving || _isTaskTypeUpdating || _isTaskDeleting ||
        _isTaskFieldStructureSaving || _isOwnFieldSaving;

    public bool IsCreateTaskOpen => _isCreateTaskOpen;

    public bool IsCreateTaskLoading => _isCreateTaskOpen && _isCreateTaskLoading;

    public bool IsCreateTaskLoadError =>
        _isCreateTaskOpen && !_isCreateTaskLoading && _createTaskLoadError.Length > 0;

    public bool IsCreateTaskReady =>
        _isCreateTaskOpen && !_isCreateTaskLoading && _createTaskLoadError.Length == 0 &&
        _createTaskTypes.Count > 0;

    public string CreateTaskLoadError => _createTaskLoadError;

    public string CreateTaskLoadingText => T(L10nKeys.TaskListLoading);

    public string CreateTaskRetryLabel => T(L10nKeys.TaskListRetry);

    public string CreateTaskHeaderTitle => T(L10nKeys.TaskCreateTitle);

    public string CreateTaskActionLabel => T(L10nKeys.TaskCreateAction);

    public string CreateTaskSubmitLabel => T(L10nKeys.CommonCreate);

    public string CreateTaskCancelLabel => T(L10nKeys.CommonCancel);

    public string CreateTaskSubmitShortcut => OperatingSystem.IsMacOS() ? "⌘↵" : "Ctrl+Enter";

    public string CreateTaskShortcut => OperatingSystem.IsMacOS() ? "⌘N" : "Ctrl+N";

    public string CreateTaskTooltip => $"{CreateTaskActionLabel} ({CreateTaskShortcut})";

    public string CreateTaskTitlePlaceholder => T(L10nKeys.TaskDetailTitlePlaceholder);

    public string CreateTaskDescriptionPlaceholder => T(L10nKeys.TaskDetailDescriptionPlaceholder);

    public string CreateTaskStatusLabel => T(L10nKeys.TaskDetailStatus);

    public string CreateTaskTypeLabel => T(L10nKeys.TaskDetailType);

    public string CreateTaskSeriesTitle => T(L10nKeys.TaskDetailSeries);

    public string CreateTaskFieldsTitle => T(L10nKeys.TaskListColumnFields);

    public string CreateTaskNoSeriesText => T(L10nKeys.TaskCreateNoSeries);

    public string CreateTaskParentTitle => T(L10nKeys.TaskDetailParent);

    public string CreateTaskReferencePlaceholder => T(L10nKeys.TaskCreateReferencePlaceholder);

    public string CreateTaskAddLabel => T(L10nKeys.TaskCreateAdd);

    public string CreateTaskRemoveLabel => T(L10nKeys.TaskDetailRemove);

    public string CreateTaskLinksTitle => T(L10nKeys.TaskDetailLinks);

    public string CreateTaskLinkTypeLabel => T(L10nKeys.TaskDetailLinkType);

    public string CreateTaskLinkTargetLabel => T(L10nKeys.TaskCreateLinkTarget);

    public string CreateTaskNoHierarchicalTypeText => T(L10nKeys.TaskCreateNoHierarchicalType);

    public string CreateTaskNoLinkTypesText => T(L10nKeys.TaskCreateNoLinkTypes);

    public IReadOnlyList<TaskCreateTypeOption> CreateTaskTypes => _createTaskTypes;

    public TaskCreateTypeOption? SelectedCreateTaskType
    {
        get => _selectedCreateTaskType;
        set
        {
            if (value is null || _selectedCreateTaskType == value)
            {
                return;
            }

            _selectedCreateTaskType = value;
            OnPropertyChanged();
            if (_createTaskTypeId != value.Id)
            {
                ApplyCreateTaskType(value.Id, preserveStatus: true);
            }
        }
    }

    public IReadOnlyList<TaskCreateStatusOption> CreateTaskStatuses => _createTaskStatuses;

    public TaskCreateStatusOption? SelectedCreateTaskStatus
    {
        get => _selectedCreateTaskStatus;
        set
        {
            if (value is null || _selectedCreateTaskStatus == value)
            {
                return;
            }

            _selectedCreateTaskStatus = value;
            _createTaskStatusId = value.Id;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CreateTaskStatusId));
        }
    }

    public IReadOnlyList<TaskCreateFieldItem> CreateTaskFields => _createTaskFields;

    public bool HasCreateTaskFields => _createTaskFields.Count > 0;

    public IReadOnlyList<TaskCreateSeriesItem> CreateTaskSeriesOptions => _createTaskSeriesOptions;

    public bool HasCreateTaskSeriesOptions => _createTaskSeriesOptions.Count > 0;

    public bool ShowCreateTaskNoSeries => !HasCreateTaskSeriesOptions;

    public bool HasCreateTaskHierarchy => _createTaskParentLinkType is not null;

    public bool ShowCreateTaskNoHierarchy => !HasCreateTaskHierarchy;

    public IReadOnlyList<TaskCreateLinkOption> CreateTaskLinkOptions => _createTaskLinkOptions;

    public bool HasCreateTaskLinkOptions => _createTaskLinkOptions.Count > 0;

    public bool ShowCreateTaskNoLinkTypes => !HasCreateTaskLinkOptions;

    public TaskCreateLinkOption? SelectedCreateTaskLinkOption
    {
        get => _selectedCreateTaskLinkOption;
        set
        {
            if (value is null || ReferenceEquals(_selectedCreateTaskLinkOption, value))
            {
                return;
            }

            _selectedCreateTaskLinkOption = value;
            _createTaskLinkError = string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CreateTaskLinkError));
            OnPropertyChanged(nameof(HasCreateTaskLinkError));
            OnPropertyChanged(nameof(CanAddCreateTaskLink));
            NotifyCreateTaskMessageChanged();
        }
    }

    public string CreateTaskLinkQuery
    {
        get => _createTaskLinkQuery;
        set
        {
            var text = value ?? string.Empty;
            if (!SetProperty(ref _createTaskLinkQuery, text))
            {
                return;
            }

            _createTaskLinkError = string.Empty;
            OnPropertyChanged(nameof(CreateTaskLinkError));
            OnPropertyChanged(nameof(HasCreateTaskLinkError));
            OnPropertyChanged(nameof(CanAddCreateTaskLink));
        }
    }

    public IReadOnlyList<TaskCreateLinkItem> CreateTaskLinks => _createTaskLinks;

    public bool HasCreateTaskLinks => _createTaskLinks.Count > 0;

    public TaskCreateTaskReference? CreateTaskParent => _createTaskParent;

    public bool HasCreateTaskParent => _createTaskParent is not null;

    public string CreateTaskParentText => _createTaskParent?.DisplayText ?? string.Empty;

    public string CreateTaskParentQuery
    {
        get => _createTaskParentQuery;
        set
        {
            var text = value ?? string.Empty;
            if (!SetProperty(ref _createTaskParentQuery, text))
            {
                return;
            }

            _createTaskParentError = string.Empty;
            OnPropertyChanged(nameof(CreateTaskParentError));
            OnPropertyChanged(nameof(HasCreateTaskParentError));
            OnPropertyChanged(nameof(CanAddCreateTaskParent));
        }
    }

    public string CreateTaskParentError => _createTaskParentError;

    public bool HasCreateTaskParentError => _createTaskParentError.Length > 0;

    public string CreateTaskLinkError => _createTaskLinkError;

    public bool HasCreateTaskLinkError => _createTaskLinkError.Length > 0;

    public bool IsCreateTaskParentResolving => _createTaskParentResolving;

    public bool IsCreateTaskLinkResolving => _createTaskLinkResolving;

    public bool CanAddCreateTaskParent =>
        IsCreateTaskReady &&
        !_isCreateTaskSubmitting &&
        !_createTaskParentResolving &&
        !_createTaskLinkResolving &&
        _createTaskParentLinkType is not null &&
        !string.IsNullOrWhiteSpace(_createTaskParentQuery);

    public bool CanAddCreateTaskLink =>
        IsCreateTaskReady &&
        !_isCreateTaskSubmitting &&
        !_createTaskParentResolving &&
        !_createTaskLinkResolving &&
        _selectedCreateTaskLinkOption is not null &&
        !string.IsNullOrWhiteSpace(_createTaskLinkQuery);

    public string CreateTaskTitle
    {
        get => _createTaskTitle;
        set
        {
            var text = value ?? string.Empty;
            if (!SetProperty(ref _createTaskTitle, text))
            {
                return;
            }

            NotifyCreateTaskMessageChanged();
        }
    }

    public string CreateTaskDescription
    {
        get => _createTaskDescription;
        set => SetProperty(ref _createTaskDescription, value ?? string.Empty);
    }

    public Guid? CreateTaskTypeId => _createTaskTypeId;

    public Guid? CreateTaskStatusId => _createTaskStatusId;

    public bool IsCreateTaskSubmitting => _isCreateTaskSubmitting;

    public bool CanSubmitCreateTask =>
        IsCreateTaskReady && !_isCreateTaskSubmitting && !_createTaskParentResolving && !_createTaskLinkResolving &&
        !_isCreateTaskDiscardConfirmOpen;

    public bool CanEditCreateTask =>
        IsCreateTaskReady && !_isCreateTaskSubmitting && !_createTaskParentResolving && !_createTaskLinkResolving &&
        !_isCreateTaskDiscardConfirmOpen;

    public bool CanCloseCreateTask => _isCreateTaskOpen && !_isCreateTaskSubmitting;

    public bool CanOpenCreateTask =>
        !_isCreateTaskOpen && _snapshot?.SelectedProject is not null && _taskDetailSource is not null;

    public bool IsCreateTaskDiscardConfirmOpen => _isCreateTaskDiscardConfirmOpen;

    public bool HasCreateTaskDraft => HasCreateTaskDraftChanges();

    public string CreateTaskDiscardTitle => T(L10nKeys.TaskCreateDiscardTitle);

    public string CreateTaskDiscardMessage => T(L10nKeys.TaskCreateDiscardMessage);

    public string CreateTaskDiscardConfirmLabel => T(L10nKeys.TaskCreateDiscard);

    public string CreateTaskKeepEditingLabel => T(L10nKeys.TaskCreateKeepEditing);

    public bool CanKeepEditingCreateTask =>
        _isCreateTaskOpen && _isCreateTaskDiscardConfirmOpen && !_isCreateTaskSubmitting;

    public bool CanConfirmDiscardCreateTask =>
        _isCreateTaskOpen && _isCreateTaskDiscardConfirmOpen && !_isCreateTaskSubmitting;

    public string CreateTaskMessage => ComputeCreateTaskMessage();

    public bool HasCreateTaskMessage => CreateTaskMessage.Length > 0;

    public bool IsSettingsScreenVisible =>
        SelectedSection == AppSection.Settings && IsAdministrationSnapshotValid;

    public bool IsSettingsLoading => _settingsPhase == AdministrationPhase.Loading;

    public bool IsSettingsError => _settingsPhase == AdministrationPhase.Error;

    public bool IsSettingsReady => _settingsPhase == AdministrationPhase.Ready;

    public bool IsSettingsEmpty =>
        IsSettingsReady &&
        _settingsSections.All(section => section.Rows.Count == 0) &&
        _settingsMembers.Count == 0;

    public bool IsSettingsContentVisible => IsSettingsReady && !IsSettingsEmpty;

    public string SettingsErrorText => _settingsError;

    public string SettingsLoadingText => T(L10nKeys.SettingsLoading);

    public string SettingsEmptyText => T(L10nKeys.SettingsEmpty);

    public string SettingsScreenTitle => T(L10nKeys.SectionSettings);

    public string SettingsProjectName => _settingsData?.Project.Name ?? _snapshot?.SelectedProject?.Name ?? string.Empty;

    public string SettingsReadOnlyHint => _settingsEditorSource is null
        ? T(L10nKeys.SettingsReadOnlyHint)
        : T(L10nKeys.SettingsCatalogHint);

    public string RefreshLabel => T(L10nKeys.CommonRefresh);

    public bool CanRefreshSettings =>
        IsSettingsScreenVisible &&
        _settingsPhase != AdministrationPhase.Loading &&
        !_isSettingsEditorOpen &&
        !_settingsDeleteOpen &&
        !_isSettingsSaving &&
        !_isSettingsDeleting;

    public IReadOnlyList<InfoSectionItem> SettingsSections => _settingsSections;

    public string SettingsMembersTitle => T(L10nKeys.SettingsPageMembers);

    public string SettingsMembersLead => T(L10nKeys.SettingsMembersLead);

    public string SettingsMembersAddLabel => T(L10nKeys.SettingsMemberAdd);

    public string SettingsMembersRemoveLabel => T(L10nKeys.SettingsMemberRemove);

    public string SettingsMembersEditRightsLabel => T(L10nKeys.AdminRightsEdit);

    public string SettingsMembersSaveLabel => T(L10nKeys.CommonSave);

    public string SettingsMembersCancelLabel => T(L10nKeys.CommonCancel);

    public string SettingsMembersLoadingText => T(L10nKeys.SettingsMembersLoading);

    public string SettingsMembersServerOnlyText => T(L10nKeys.SettingsMembersServerOnly);

    public string SettingsMembersEmptyText => T(L10nKeys.SettingsMembersEmpty);

    public string SettingsMembersErrorText => _membersError;

    public bool HasSettingsMembersError => _membersError.Length > 0;

    public string SettingsMembersBusyText => T(L10nKeys.SettingsMembersBusy);

    public string SettingsMembersMessage => _membersMessage;

    public bool HasSettingsMembersMessage => _membersMessage.Length > 0;

    public bool IsMembersMessageError => _isMembersMessageError;

    public string SettingsMembersAddTitle => T(L10nKeys.SettingsMemberAddTitle);

    public string SettingsMembersFilterPlaceholder => T(L10nKeys.SettingsMembersFilterPlaceholder);

    public string SettingsMembersAgentHintText => T(L10nKeys.SettingsMembersAgentHint);

    public string SettingsMembersNoCandidatesText => T(L10nKeys.SettingsMemberAllIn);

    public string SettingsMembersCountText => _settingsMembers.Count.ToString(CultureInfo.InvariantCulture);

    public bool IsMembersLoading => _membersPhase == MembersPhase.Loading;

    public bool IsMembersReady => _membersPhase == MembersPhase.Ready;

    public bool IsMembersServerOnly => _membersPhase == MembersPhase.ServerOnly;

    public bool IsMembersError => _membersPhase == MembersPhase.Error;

    public bool IsMembersEmpty => IsMembersReady && _settingsMembers.Count == 0;

    public bool IsMembersBusy => _isMembersMutating;

    public bool CanRefreshMembers => IsSettingsScreenVisible && _membersPhase != MembersPhase.Loading;

    public bool CanAddProjectMember =>
        IsSettingsScreenVisible && _membersPhase == MembersPhase.Ready && !_isMembersMutating;

    public IReadOnlyList<ProjectMemberItem> SettingsMembers => _settingsMembers;

    public bool HasSettingsMembers => _settingsMembers.Count > 0;

    public bool IsMembersAddOpen => _isMembersAddOpen;

    public bool CanCloseMembersAdd => _isMembersAddOpen && !_isMembersMutating;

    public string MemberSearchQuery
    {
        get => _memberSearchQuery;
        set
        {
            if (!SetProperty(ref _memberSearchQuery, value ?? string.Empty))
            {
                return;
            }

            RebuildMemberCandidates();
            NotifyMemberCandidatesChanged();
        }
    }

    public IReadOnlyList<ProjectMemberCandidateItem> VisibleMemberCandidates => _visibleMemberCandidates;

    public bool HasVisibleMemberCandidates => _visibleMemberCandidates.Count > 0;

    public bool ShowNoMemberCandidates =>
        _isMembersAddOpen &&
        !_isMemberCandidatesLoading &&
        _memberCandidatesError.Length == 0 &&
        _visibleMemberCandidates.Count == 0;

    public bool IsMemberCandidatesLoading => _isMemberCandidatesLoading;

    public string MemberCandidatesErrorText => _memberCandidatesError;

    public bool HasMemberCandidatesError => _memberCandidatesError.Length > 0;

    public bool IsMemberRightsOpen => _memberRightsEditingId is not null;

    public string MemberRightsTitle =>
        string.Format(T(L10nKeys.AdminRightsTitle), _memberRightsTargetName);

    public string MemberRightsScopeText => T(L10nKeys.AdminRightsScopeProject);

    public string MemberRightsEditTasksLabel => T(L10nKeys.AdminRightsEditTasks);

    public string MemberRightsDeleteTasksLabel => T(L10nKeys.AdminRightsDeleteTasks);

    public string MemberRightsConfigureProjectLabel => T(L10nKeys.AdminRightsConfigureProject);

    public string MemberRightsManageSeriesLabel => T(L10nKeys.AdminRightsManageSeries);

    public bool MemberRightsEditTasks
    {
        get => _memberRightsEditTasks;
        set => SetProperty(ref _memberRightsEditTasks, value);
    }

    public bool MemberRightsDeleteTasks
    {
        get => _memberRightsDeleteTasks;
        set => SetProperty(ref _memberRightsDeleteTasks, value);
    }

    public bool MemberRightsConfigureProject
    {
        get => _memberRightsConfigureProject;
        set => SetProperty(ref _memberRightsConfigureProject, value);
    }

    public bool MemberRightsManageSeries
    {
        get => _memberRightsManageSeries;
        set => SetProperty(ref _memberRightsManageSeries, value);
    }

    public bool CanSaveMemberRights => IsMemberRightsOpen && !_isMembersMutating;

    public bool CanModifyMembers =>
        IsSettingsScreenVisible && _membersPhase == MembersPhase.Ready && !_isMembersMutating;

    public bool IsMemberRemoveConfirmOpen => _memberRemoveConfirmId is not null;

    public string MemberRemoveConfirmTitle => T(L10nKeys.SettingsMemberRemoveTitle);

    public string MemberRemoveConfirmText =>
        string.Format(T(L10nKeys.SettingsMemberRemoveBody), _memberRemoveTargetName);

    public bool CanConfirmMemberRemove => IsMemberRemoveConfirmOpen && !_isMembersMutating;

    public bool IsAdminScreenVisible =>
        SelectedSection == AppSection.Admin && IsAdministrationSnapshotValid;

    public bool IsAdminLoading => _adminPhase == AdministrationPhase.Loading;

    public bool IsAdminError => _adminPhase == AdministrationPhase.Error;

    public bool IsAdminReady => _adminPhase == AdministrationPhase.Ready;

    public string AdminErrorText => _adminError;

    public string AdminLoadingText => T(L10nKeys.AdminLoading);

    public string AdminScreenTitle => T(L10nKeys.SectionAdmin);

    public string AdminHint => T(L10nKeys.AdminActionsHint);

    public bool CanRefreshAdmin =>
        IsAdminScreenVisible &&
        _adminPhase != AdministrationPhase.Loading &&
        !_isAdminBusy &&
        !IsAdminDialogOpen;

    public IReadOnlyList<InfoSectionItem> AdminSections => _adminSections;

    public bool IsAdminBusy => _isAdminBusy;

    public string AdminActionMessage => _adminActionMessage;

    public bool HasAdminActionMessage => _adminActionMessage.Length > 0;

    public bool IsAdminActionError => _isAdminActionError;

    public string AdminDialogError => _adminDialogError;

    public bool HasAdminDialogError => _adminDialogError.Length > 0;

    public bool IsAdminAgentEditorOpen => _adminAgentEditorMode != AdminAgentEditorMode.None;

    public string AdminAgentDialogTitle =>
        _adminAgentEditorMode == AdminAgentEditorMode.Rename
            ? T(L10nKeys.AdminAgentRename)
            : T(L10nKeys.AdminAgentCreate);

    public string AdminAgentNameLabel => T(L10nKeys.AdminAgentName);

    public string AdminAgentNameDraft
    {
        get => _adminAgentNameDraft;
        set
        {
            if (_adminAgentNameDraft == value)
            {
                return;
            }

            _adminAgentNameDraft = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanSubmitAdminDialog));
        }
    }

    public bool CanSaveAdminAgent
    {
        get
        {
            var trimmed = _adminAgentNameDraft.Trim();
            if (trimmed.Length == 0)
            {
                return false;
            }

            return _adminAgentEditorMode switch
            {
                AdminAgentEditorMode.Create => true,
                AdminAgentEditorMode.Rename => !string.Equals(
                    trimmed,
                    _adminAgentEditorOriginalName,
                    StringComparison.Ordinal),
                _ => false,
            };
        }
    }

    public bool IsAdminRightsDialogOpen => _isAdminRightsDialogOpen;

    public string AdminRightsTitle =>
        string.Format(T(L10nKeys.AdminRightsTitle), _adminRightsAgentName);

    public string AdminRightsLead => T(L10nKeys.AdminRightsLead);

    public string AdminRightsScope => T(
        _adminData?.Me is null
            ? L10nKeys.AdminRightsScopeFolder
            : L10nKeys.AdminRightsScopeProject);

    public string AdminRightsEditTasksLabel => T(L10nKeys.AdminRightsEditTasks);

    public string AdminRightsEditTasksHint => T(L10nKeys.AdminRightsEditTasksHint);

    public string AdminRightsDeleteTasksLabel => T(L10nKeys.AdminRightsDeleteTasks);

    public string AdminRightsDeleteTasksHint => T(L10nKeys.AdminRightsDeleteTasksHint);

    public string AdminRightsConfigureProjectLabel => T(L10nKeys.AdminRightsConfigureProject);

    public string AdminRightsConfigureProjectHint => T(L10nKeys.AdminRightsConfigureProjectHint);

    public string AdminRightsManageSeriesLabel => T(L10nKeys.AdminRightsManageSeries);

    public string AdminRightsManageSeriesHint => T(L10nKeys.AdminRightsManageSeriesHint);

    public string AdminRightsAllowAllLabel => T(L10nKeys.AdminRightsAllowAll);

    public string AdminRightsDenyAllLabel => T(L10nKeys.AdminRightsDenyAll);

    public bool AdminRightsEditTasksDraft
    {
        get => _adminRightsEditTasksDraft;
        set => SetAdminRightsDraft(ref _adminRightsEditTasksDraft, value);
    }

    public bool AdminRightsDeleteTasksDraft
    {
        get => _adminRightsDeleteTasksDraft;
        set => SetAdminRightsDraft(ref _adminRightsDeleteTasksDraft, value);
    }

    public bool AdminRightsConfigureProjectDraft
    {
        get => _adminRightsConfigureProjectDraft;
        set => SetAdminRightsDraft(ref _adminRightsConfigureProjectDraft, value);
    }

    public bool AdminRightsManageSeriesDraft
    {
        get => _adminRightsManageSeriesDraft;
        set => SetAdminRightsDraft(ref _adminRightsManageSeriesDraft, value);
    }

    public bool IsAdminDeleteDialogOpen => _isAdminDeleteDialogOpen;

    public string AdminDeleteTitle => T(L10nKeys.AdminAgentDeleteTitle);

    public string AdminDeleteBody =>
        string.Format(T(L10nKeys.AdminAgentDeleteBody), _adminDeleteAgentName);

    public bool IsAdminTokenDialogOpen => _isAdminTokenDialogOpen;

    public string AdminTokenDialogTitle =>
        string.Format(T(L10nKeys.AdminTokenIssueTitle), _adminTokenAgentName);

    public string AdminTokenNameLabel => T(L10nKeys.AdminTokenNameLabel);

    public string AdminTokenNamePlaceholder => T(L10nKeys.WebAgentsTokenNamePlaceholder);

    public string AdminTokenLifetimeLabel => T(L10nKeys.WebAgentsLifetimeLabel);

    public string AdminTokenNameDraft
    {
        get => _adminTokenNameDraft;
        set
        {
            if (_adminTokenNameDraft == value)
            {
                return;
            }

            _adminTokenNameDraft = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanSubmitAdminDialog));
        }
    }

    public IReadOnlyList<AdminTokenLifetimeOption> AdminTokenLifetimes => _adminTokenLifetimes;

    public AdminTokenLifetimeOption? SelectedAdminTokenLifetime
    {
        get => _selectedAdminTokenLifetime;
        set
        {
            if (ReferenceEquals(_selectedAdminTokenLifetime, value))
            {
                return;
            }

            _selectedAdminTokenLifetime = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanSubmitAdminDialog));
        }
    }

    public bool IsAdminRevokeDialogOpen => _isAdminRevokeDialogOpen;

    public string AdminRevokeBody =>
        string.Format(T(L10nKeys.WebAgentsConfirmRevoke), _adminRevokeTokenName);

    public bool HasAdminIssuedToken => _hasAdminIssuedToken;

    public string AdminIssuedTokenTitle =>
        string.Format(T(L10nKeys.WebAgentsTokenIssuedTitle), _adminIssuedTokenName);

    public string AdminIssuedTokenValue => _adminIssuedTokenValue;

    public string AdminIssuedTokenCopyNowHint => T(L10nKeys.WebAgentsTokenCopyNow);

    public string AdminIssuedTokenCopyLabel => T(L10nKeys.WebAgentsCopy);

    public string AdminIssuedTokenDoneLabel => T(L10nKeys.WebAgentsDoneCopied);

    public bool IsAdminDialogOpen =>
        IsAdminAgentEditorOpen ||
        _isAdminRightsDialogOpen ||
        _isAdminDeleteDialogOpen ||
        _isAdminTokenDialogOpen ||
        _isAdminRevokeDialogOpen;

    public string AdminDialogTitle
    {
        get
        {
            if (IsAdminAgentEditorOpen)
            {
                return AdminAgentDialogTitle;
            }

            if (_isAdminRightsDialogOpen)
            {
                return AdminRightsTitle;
            }

            if (_isAdminDeleteDialogOpen)
            {
                return AdminDeleteTitle;
            }

            if (_isAdminTokenDialogOpen)
            {
                return AdminTokenDialogTitle;
            }

            return _isAdminRevokeDialogOpen ? T(L10nKeys.WebAgentsRevokeToken) : string.Empty;
        }
    }

    public bool CanCancelAdminDialog => IsAdminDialogOpen && !_isAdminBusy;

    public bool CanEditAdminDialog => IsAdminDialogOpen && !_isAdminBusy;

    public bool CanSubmitAdminDialog
    {
        get
        {
            if (!IsAdminDialogOpen || _isAdminBusy)
            {
                return false;
            }

            if (IsAdminAgentEditorOpen)
            {
                return CanSaveAdminAgent;
            }

            if (_isAdminTokenDialogOpen)
            {
                return !string.IsNullOrWhiteSpace(_adminTokenNameDraft) &&
                    _selectedAdminTokenLifetime is not null;
            }

            return true;
        }
    }

    public string AdminDialogSubmitLabel
    {
        get
        {
            if (IsAdminAgentEditorOpen)
            {
                return _adminAgentEditorMode == AdminAgentEditorMode.Create
                    ? T(L10nKeys.AdminAgentCreate)
                    : T(L10nKeys.CommonSave);
            }

            if (_isAdminRightsDialogOpen)
            {
                return T(L10nKeys.CommonSave);
            }

            if (_isAdminDeleteDialogOpen)
            {
                return T(L10nKeys.AdminAgentDelete);
            }

            if (_isAdminTokenDialogOpen)
            {
                return T(L10nKeys.WebAgentsIssueToken);
            }

            return _isAdminRevokeDialogOpen ? T(L10nKeys.WebAgentsRevokeToken) : string.Empty;
        }
    }

    public bool IsAdminDialogDestructive =>
        _isAdminDeleteDialogOpen || _isAdminRevokeDialogOpen;

    public string AdminDialogCancelLabel => T(L10nKeys.CommonCancel);

    public bool IsAdminLocalProfileVisible => IsAdminReady && _adminData is { Me: null };

    public string AdminProfileTitle => T(L10nKeys.AdminPageProfile);

    public string AdminProfileLead => T(L10nKeys.AdminProfileLead);

    public string AdminProfileNameLabel => T(L10nKeys.AdminProfileName);

    public string AdminProfileName
    {
        get => _adminProfileName;
        set
        {
            if (_adminProfileName == value)
            {
                return;
            }

            _adminProfileName = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanSaveAdminProfile));
        }
    }

    public string AdminProfileHint =>
        string.Format(T(L10nKeys.AdminProfileHint), _localProfile.SystemName);

    public string AdminProfileResetLabel => T(L10nKeys.AdminProfileReset);

    public string AdminProfileSaveLabel => T(L10nKeys.CommonSave);

    public string AdminProfileServerOnlyNote => T(L10nKeys.AdminProfileServerOnly);

    public bool CanSaveAdminProfile =>
        IsAdminLocalProfileVisible &&
        !_isAdminBusy &&
        !IsAdminDialogOpen &&
        !string.Equals(
            _adminProfileName.Trim(),
            _localProfile.EffectiveName,
            StringComparison.Ordinal);

    public bool CanResetAdminProfile =>
        IsAdminLocalProfileVisible &&
        !_isAdminBusy &&
        !IsAdminDialogOpen &&
        _localProfile.ConfiguredName is not null;

    public string AdminProfileMessage => _adminProfileMessage;

    public bool HasAdminProfileMessage => _adminProfileMessage.Length > 0;

    public bool IsAdminProfileError => _isAdminProfileError;

    public string ProjectName => _snapshot?.SelectedProject?.Name ?? T(L10nKeys.ProjectNone);

    public string LogoLetter
    {
        get
        {
            var name = _snapshot?.SelectedProject?.Name;
            return string.IsNullOrWhiteSpace(name)
                ? T(L10nKeys.AppLogoLetter).ToUpperInvariant()
                : name[..1].ToUpperInvariant();
        }
    }

    public string TaskCountText =>
        _snapshot?.SelectedProject?.Stats.Tasks.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    public string SidebarProjectTooltip => T(L10nKeys.SidebarProject);

    public string SearchLabel => T(L10nKeys.SidebarSearch);

    public string SearchShortcut => T(L10nKeys.SidebarSearchShortcut);

    public string SectionTasks => T(L10nKeys.SectionTasks);

    public string SectionBoards => T(L10nKeys.SectionBoards);

    public string SectionSettings => T(L10nKeys.SectionSettings);

    public string SectionAdmin => T(L10nKeys.SectionAdmin);

    public string TaskListTitle => T(L10nKeys.TaskListTitle);

    public string SidebarProfile => T(L10nKeys.SidebarProfile);

    public string SidebarLanguageTooltip => T(L10nKeys.SidebarLanguage);

    public string ThemeMenuLabel => T(L10nKeys.AppSettingsTheme);

    public string SidebarShowLabel => T(L10nKeys.SidebarShow);

    public string WorkspaceOpenLabel => T(L10nKeys.WorkspaceOpen);

    public string TabCloseHelp => T(L10nKeys.WorkspaceCloseTab);

    public string DaemonTitle => IsServerSource
        ? ServerText("Сервер", "Server")
        : T(L10nKeys.DaemonTitle);

    public TaskerDaemonState DaemonState => _snapshot?.State ?? TaskerDaemonState.Starting;

    public string DaemonStatusText => IsServerSource
        ? ServerSourceStatusText
        : DaemonState switch
        {
            TaskerDaemonState.Running => T(L10nKeys.DaemonRunning),
            TaskerDaemonState.Starting => T(L10nKeys.DaemonStarting),
            _ => T(L10nKeys.DaemonStopped),
        };

    public bool IsDaemonRunning => IsServerSource
        ? ActiveServerSessionState == ServerSessionState.Ready
        : DaemonState == TaskerDaemonState.Running;

    public bool IsDaemonStarting => IsServerSource
        ? ActiveServerSessionState is ServerSessionState.SignedOut or ServerSessionState.Expired
        : DaemonState == TaskerDaemonState.Starting;

    public bool IsDaemonStopped => IsServerSource
        ? ActiveServerSessionState is null or ServerSessionState.Offline
        : DaemonState is TaskerDaemonState.Stopped or TaskerDaemonState.Error;

    public string ContentMessage
    {
        get
        {
            if (_workspaceSource is null)
            {
                return T(L10nKeys.OverviewNoWorkspace);
            }

            if (_serverHub is not null && _snapshot is null && _sourceTabs.Count == 0)
            {
                return T(L10nKeys.OverviewNoWorkspace);
            }

            var snapshot = _snapshot;
            if (snapshot is null)
            {
                return T(L10nKeys.LiveConnecting);
            }

            if (snapshot.ServerGate != TaskerServerGate.None)
            {
                // The gate screen is rendered by its own overlay.
                return string.Empty;
            }

            return snapshot.State switch
            {
                TaskerDaemonState.Starting => T(L10nKeys.LiveConnecting),
                TaskerDaemonState.Stopped => T(L10nKeys.DaemonStopped),
                TaskerDaemonState.Error => T(L10nKeys.OverviewLoadFailed),
                _ when snapshot.WorkspacePath is null => T(L10nKeys.OverviewNoWorkspace),
                _ when !string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase) =>
                    string.Equals(snapshot.WorkspaceState, "opening", StringComparison.OrdinalIgnoreCase)
                        ? T(L10nKeys.WorkspaceOpening)
                        : T(L10nKeys.WorkspaceFailed),
                _ when snapshot.SelectedProject is null => T(L10nKeys.OverviewNoProjects),
                _ when SelectedSection == AppSection.Tasks && IsTaskCardOpen => string.Empty,
                _ when SelectedSection == AppSection.Tasks && snapshot.TaskList is { Tasks.Count: 0 } &&
                       !HasActiveTaskListControls =>
                    T(L10nKeys.TaskListEmptyProject),
                _ => string.Empty,
            };
        }
    }

    public bool HasContentMessage => ContentMessage.Length > 0;

    public string BreadcrumbSeparator => T(L10nKeys.BreadcrumbSeparator);

    public string LanguageSystemLabel => T(L10nKeys.LanguageSystem);

    public string LanguageRuLabel => T(L10nKeys.LanguageRu);

    public string LanguageEnLabel => T(L10nKeys.LanguageEn);

    public string ThemeSystemLabel => T(L10nKeys.ThemeSystem);

    public string ThemeLightLabel => T(L10nKeys.ThemeLight);

    public string ThemeDarkLabel => T(L10nKeys.ThemeDark);

    public bool IsTasksSelected => SelectedSection == AppSection.Tasks;

    public bool IsBoardsSelected => SelectedSection == AppSection.Boards;

    public bool IsSettingsSelected => SelectedSection == AppSection.Settings;

    public bool IsAdminSelected => SelectedSection == AppSection.Admin;

    public bool IsSidebarHidden => !SidebarVisible;

    public string SidebarToggleHelp => T(SidebarVisible ? L10nKeys.SidebarHide : L10nKeys.SidebarShow);

    public string CurrentBreadcrumbTitle => SelectedSection switch
    {
        AppSection.Tasks => TaskListTitle,
        AppSection.Boards => SectionBoards,
        AppSection.Settings => SectionSettings,
        AppSection.Admin => SectionAdmin,
        _ => AppName,
    };

    public bool IsThemeSystem => SelectedTheme == AppTheme.System;

    public bool IsThemeLight => SelectedTheme == AppTheme.Light;

    public bool IsThemeDark => SelectedTheme == AppTheme.Dark;

    public bool IsLanguageSystem => SelectedLanguage == AppLanguage.System;

    public bool IsLanguageRu => SelectedLanguage == AppLanguage.Ru;

    public bool IsLanguageEn => SelectedLanguage == AppLanguage.En;

    public void Start()
    {
        if (_workspaceSource is null || _pollTask is not null)
        {
            return;
        }

        _pollCts = new CancellationTokenSource();
        _pollTask = PollAsync(_pollCts.Token);
    }

    public async Task RefreshNowAsync(
        CancellationToken cancellationToken = default,
        bool refreshBoard = false,
        bool keepBoardVisible = false,
        bool boardIncremental = false)
    {
        if (_workspaceSource is null)
        {
            return;
        }

        if (_serverHub is not null && ActiveSourceTab is null)
        {
            return;
        }

        var sourceTabId = _activeSourceTabId;
        try
        {
            var previousSnapshot = _snapshot;
            var snapshot = await _workspaceSource.RefreshAsync(
                _fixedRequestedWorkspacePath ?? _selectedWorkspacePath,
                _preferredProjectId,
                cancellationToken);
            if (!string.Equals(sourceTabId, _activeSourceTabId, StringComparison.Ordinal))
            {
                // The user switched source tabs while this refresh was in flight; the snapshot
                // belongs to the previous source and must not be applied to the new tab.
                return;
            }

            if (_taskListQuerySource is null || !HasActiveServerTaskListCriteria)
            {
                snapshot = await PreserveLoadedTaskListPagesAsync(previousSnapshot, snapshot, cancellationToken);
            }

            ApplySnapshot(snapshot);
            await RunServerTaskListQueryAfterSnapshotAsync(cancellationToken);
            // Polling refreshes the task list continuously; the board can take seconds
            // to load (one request per column page). Re-reading it on every tick reset
            // the screen to Loading and cancelled the previous in-flight read. Initial
            // load, errors and explicit mutations still refresh it below.
            if (refreshBoard || _boardPhase is not (BoardPhase.Ready or BoardPhase.Loading))
            {
                if (IsBoardDropInteractionActive)
                {
                    _liveRefreshPending = true;
                    if (refreshBoard && !boardIncremental)
                    {
                        _boardPendingFullRefresh = true;
                    }
                }
                else if (boardIncremental &&
                         _boardPhase == BoardPhase.Ready &&
                         SelectedSection == AppSection.Boards &&
                         _boardData is not null &&
                         !_boardPendingFullRefresh)
                {
                    await RefreshBoardIncrementallyAsync(cancellationToken);
                }
                else
                {
                    _boardPendingFullRefresh = false;
                    await RefreshBoardForCurrentProjectAsync(cancellationToken, keepBoardVisible);
                }
            }
            else if (SelectedSection == AppSection.Boards &&
                     _boardPhase == BoardPhase.Ready &&
                     _boardData is not null &&
                     !IsBoardDropInteractionActive &&
                     DateTimeOffset.UtcNow - _boardFetchedAt >= BoardPollRefreshInterval)
            {
                // Polling fallback (no live stream): refresh the board metadata and the first
                // page of each column only; the full column pages stay cached.
                await RefreshBoardIncrementallyAsync(cancellationToken, scanAllColumns: true);
            }

            await RefreshAdministrationIfNeededAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            ApplySnapshot(new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Error,
                null,
                null,
                _snapshot?.WorkspaceKey,
                _snapshot?.WorkspacePath,
                _snapshot?.WorkspaceState,
                _snapshot?.WorkspaceError,
                _snapshot?.Projects ?? [],
                null,
                exception.Message));
        }
    }

    /// <summary>
    /// A refresh (live event, polling tick or TTL expiry of the daemon-client cache) returns only
    /// the first page of the task list. When more pages were already loaded for the same project,
    /// re-read them before the snapshot is applied, so the loaded count, local search matches and
    /// the list position survive the invalidation.
    /// </summary>
    private async Task<TaskerWorkspaceSnapshot> PreserveLoadedTaskListPagesAsync(
        TaskerWorkspaceSnapshot? previous,
        TaskerWorkspaceSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var incoming = snapshot.TaskList;
        var loadedBefore = previous?.TaskList?.Tasks.Count ?? 0;
        if (incoming is null ||
            previous is null ||
            loadedBefore <= incoming.Tasks.Count ||
            !incoming.HasMoreTasks ||
            _taskListPager is null ||
            snapshot.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject?.Id is not { } projectId ||
            !string.Equals(previous.WorkspaceKey, workspaceKey, StringComparison.Ordinal) ||
            previous.SelectedProject?.Id != projectId)
        {
            return snapshot;
        }

        var merged = incoming;
        while (merged.Tasks.Count < loadedBefore && merged.HasMoreTasks)
        {
            TaskerTaskListData? next;
            try
            {
                next = await _taskListPager.LoadMoreTasksAsync(workspaceKey, projectId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                break;
            }

            if (next is null || next.Tasks.Count <= merged.Tasks.Count)
            {
                break;
            }

            merged = next;
        }

        return merged.Tasks.Count == incoming.Tasks.Count
            ? snapshot
            : snapshot with { TaskList = merged };
    }

    /// <summary>Rebuilds the normalized id → summary cache from the loaded task list.</summary>
    private void SyncTaskListEntities(IReadOnlyList<TaskerTaskSummary> tasks)
    {
        _taskListEntities.Clear();
        foreach (var task in tasks)
        {
            _taskListEntities[task.Id] = task;
        }
    }

    /// <summary>Outcome of a targeted live patch; null means the snapshot-refresh fallback is needed.</summary>
    private sealed record LivePatchOutcome(
        Dictionary<Guid, TaskerTaskDetails?>? TaskDetails,
        bool RefreshBoard,
        bool RefreshAdministration);

    /// <summary>A live patch request failed; the caller keeps the loaded rows and retries the batch.</summary>
    private sealed class LivePatchTransientException(string layer, Exception? inner = null)
        : Exception("Live patch request failed: " + layer, inner);

    private void SetLiveTaskListStale(bool value)
    {
        if (_liveTaskListStale == value)
        {
            return;
        }

        _liveTaskListStale = value;
        OnPropertyChanged(nameof(HasStaleTaskList));
    }

    private static readonly string[] TaskListTaskVocabularyEntities = ["field", "enum", "tasktype", "linktype"];
    private static readonly string[] TaskListMetadataEntities = ["status", "statusset", "series"];

    /// <summary>
    /// Applies a batch of live changes without reloading the snapshot or every loaded list page:
    /// `task` events are patched pointwise (one GetTaskAsync per task; in server-query mode only
    /// when membership and sort order stay the same); `comment` events do not change list rows;
    /// vocabulary events re-read only the affected vocabulary/metadata; `project` and `board`
    /// events refresh the project list/details (which include the board choices) without the
    /// task list, and the visible board is refreshed incrementally; `user` events only touch the
    /// administration screens. Anything that cannot be applied pointwise (unknown, changed
    /// membership/order in a server query, missing sources) returns null → the caller does the
    /// existing snapshot refresh. Request errors throw <see cref="LivePatchTransientException"/>.
    /// </summary>
    private async Task<LivePatchOutcome?> TryApplyTargetedLiveChangesAsync(
        IReadOnlyList<TaskerWorkspaceChange> changes,
        bool vocabularyWasInvalidated,
        CancellationToken cancellationToken)
    {
        if (_snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: { } workspaceKey,
                SelectedProject: { } project,
            })
        {
            return null;
        }

        if (_taskListProjectId != project.Id ||
            !string.Equals(_taskListWorkspaceKey, workspaceKey, StringComparison.Ordinal))
        {
            return null;
        }

        var projectId = project.Id;
        var taskChanges = new List<TaskerWorkspaceChange>();
        var taskWithoutIdChanges = new List<TaskerWorkspaceChange>();
        var vocabulary = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var boardChanges = new List<TaskerWorkspaceChange>();
        var hasComment = false;
        var hasProject = false;
        var hasUser = false;
        foreach (var change in changes)
        {
            var entity = change.Entity.ToLowerInvariant();
            if (entity == "task")
            {
                if (change.ProjectId is Guid changedProjectId && changedProjectId != projectId)
                {
                    return null;
                }

                if (change.Id is Guid)
                {
                    taskChanges.Add(change);
                }
                else
                {
                    taskWithoutIdChanges.Add(change);
                }
            }
            else if (entity == "comment")
            {
                // A comment lives in its own file and does not change the task file, the task
                // list rows or board cards; only the open card's comment thread is affected.
                if (change.ProjectId != projectId)
                {
                    return null;
                }

                hasComment = true;
            }
            else if (entity == "board")
            {
                if (change.ProjectId != projectId)
                {
                    return null;
                }

                boardChanges.Add(change);
            }
            else if (entity == "project")
            {
                // The project file holds the name/version only; the projects list and the
                // selected project's details can be re-read without the task list.
                if (change.ProjectId is not Guid)
                {
                    return null;
                }

                hasProject = true;
            }
            else if (entity == "user")
            {
                // Users do not change tasks, boards, the list vocabulary or the project file.
                hasUser = true;
            }
            else if (IsLiveVocabularyChange(entity) && change.ProjectId == projectId)
            {
                vocabulary.Add(entity);
            }
            else
            {
                return null;
            }
        }

        var hasTasks = taskChanges.Count > 0 || taskWithoutIdChanges.Count > 0;
        var hasVocabulary = vocabulary.Count > 0 || vocabularyWasInvalidated;
        var hasBoard = boardChanges.Count > 0;
        if (!hasTasks && !hasComment && !hasBoard && !hasVocabulary && !hasProject && !hasUser)
        {
            return null;
        }

        // Project/board metadata changes come first: they replace the snapshot's project list
        // and selected-project details (including the board choices), keeping the loaded list.
        if (hasProject || hasBoard)
        {
            if (!await RefreshProjectMetadataForLiveChangeAsync(workspaceKey, projectId, cancellationToken))
            {
                return null;
            }
        }

        Dictionary<Guid, TaskerTaskDetails?>? patchedDetails = null;
        if (taskWithoutIdChanges.Count > 0)
        {
            // tasks/ folder-level change: the task id is unknown, so refresh only the loaded
            // window (chunks of up to 200 tasks) instead of the snapshot and every 100-row page.
            if (_taskListQuerySource is not null && HasActiveServerTaskListCriteria)
            {
                if (!_taskListQueryValid || !_taskListServerResultApplied)
                {
                    return null;
                }

                if (!await RunServerTaskListQueryAsync(preserveLoadedPages: true, cancellationToken))
                {
                    throw new LivePatchTransientException("query");
                }
            }
            else if (!await ReloadTaskListWindowFromServerAsync(workspaceKey, projectId, cancellationToken))
            {
                return null;
            }
        }
        else if (taskChanges.Count > 0)
        {
            if (_taskListQuerySource is not null && HasActiveServerTaskListCriteria)
            {
                if (!_taskListQueryValid || !_taskListServerResultApplied)
                {
                    return null;
                }

                patchedDetails = await TryPatchServerQueryTaskListLocalAsync(
                    taskChanges, workspaceKey, projectId, cancellationToken);
                if (patchedDetails is null)
                {
                    // The change can alter the server-side membership or sort order: re-run
                    // only the active server query for the already loaded count.
                    if (!await RunServerTaskListQueryAsync(preserveLoadedPages: true, cancellationToken))
                    {
                        throw new LivePatchTransientException("query");
                    }
                }
            }
            else
            {
                patchedDetails = await TryPatchTaskListEntitiesAsync(taskChanges, cancellationToken);
                if (patchedDetails is null)
                {
                    return null;
                }
            }
        }

        if (hasVocabulary &&
            !await RefreshTaskListVocabularyForLiveChangesAsync(vocabulary, workspaceKey, projectId, cancellationToken))
        {
            return null;
        }

        // The visible board is refreshed incrementally when it is ready; a board event for
        // another board (or while the board is not loaded yet) only needs the project metadata
        // (board choices) above — a not-ready visible board is loaded as a whole as before.
        var boardEventTargetsVisibleBoard = hasBoard &&
            SelectedSection == AppSection.Boards &&
            (_boardPhase != BoardPhase.Ready ||
             _boardData is not { } visibleBoard ||
             boardChanges.All(change => change.Id is not Guid boardId || boardId == visibleBoard.Id));
        var boardRefresh = hasTasks || hasVocabulary || boardEventTargetsVisibleBoard;
        return new LivePatchOutcome(
            patchedDetails,
            boardRefresh,
            boardRefresh || hasProject || hasUser || hasBoard);
    }

    /// <summary>
    /// Re-reads only the vocabulary affected by a live event: the task-type/field/enum/link-type
    /// contract via taskVocabulary (one request), plus for status/statusSet/series events the
    /// list metadata (statuses, status sets, series) via a limit-1 list query. Task summaries
    /// and loaded pages stay as they are; rows and filter options are rebuilt.
    /// </summary>
    private async Task<bool> RefreshTaskListVocabularyForLiveChangesAsync(
        IReadOnlySet<string> entities,
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        if (_snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: { } snapshotWorkspace,
                SelectedProject: { } snapshotProject,
            } snapshot ||
            !string.Equals(snapshotWorkspace, workspaceKey, StringComparison.Ordinal) ||
            snapshotProject.Id != projectId ||
            _taskListProjectId != projectId ||
            !string.Equals(_taskListWorkspaceKey, workspaceKey, StringComparison.Ordinal) ||
            snapshot.TaskList is not { } taskList)
        {
            return false;
        }

        var refreshTaskVocabulary = entities.Count == 0 || entities.Overlaps(TaskListTaskVocabularyEntities);
        var refreshMetadata = entities.Count == 0 || entities.Overlaps(TaskListMetadataEntities);
        if (!refreshTaskVocabulary && !refreshMetadata)
        {
            return false;
        }

        if (refreshTaskVocabulary)
        {
            if (_taskDetailSource is not { } detailSource)
            {
                return false;
            }

            TaskerTaskVocabulary? vocabulary;
            try
            {
                vocabulary = await detailSource.GetTaskVocabularyAsync(workspaceKey, projectId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new LivePatchTransientException("vocabulary", exception);
            }

            if (vocabulary is null)
            {
                throw new LivePatchTransientException("vocabulary");
            }

            if (!ReferenceEquals(_snapshot, snapshot) ||
                _taskListProjectId != projectId ||
                !string.Equals(_taskListWorkspaceKey, workspaceKey, StringComparison.Ordinal))
            {
                return false;
            }

            CancelListVocabularyRequest();
            _listVocabulary = vocabulary;
            _listVocabularyKey = workspaceKey + ":" + projectId.ToString("N");
            _boardVocabulary = null;
            _boardVocabularyKey = null;
        }

        if (refreshMetadata)
        {
            if (_taskListQuerySource is not { } querySource)
            {
                return false;
            }

            TaskerTaskListData? metadata;
            try
            {
                var query = HasActiveServerTaskListCriteria && _taskListQueryValid
                    ? BuildCurrentServerTaskListQuery()
                    : new TaskerTaskListQuery();
                metadata = await querySource.QueryTaskListAsync(workspaceKey, projectId, query, 1, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new LivePatchTransientException("vocabulary", exception);
            }

            if (metadata is null)
            {
                throw new LivePatchTransientException("vocabulary");
            }

            if (!ReferenceEquals(_snapshot, snapshot) ||
                _taskListProjectId != projectId ||
                !string.Equals(_taskListWorkspaceKey, workspaceKey, StringComparison.Ordinal))
            {
                return false;
            }

            var merged = MergeTaskListMetadata(taskList, metadata);
            _snapshot = snapshot with { TaskList = merged };
            if (ReferenceEquals(_taskListUnfilteredData, taskList))
            {
                _taskListUnfilteredData = merged;
            }
            else if (_taskListUnfilteredData is { } unfiltered)
            {
                _taskListUnfilteredData = MergeTaskListMetadata(unfiltered, metadata);
            }

            if (_serverTaskListData is { } serverData)
            {
                _serverTaskListData = MergeTaskListMetadata(serverData, metadata);
            }
        }

        if (!ReferenceEquals(_snapshot, snapshot) && !refreshMetadata)
        {
            return false;
        }

        RebuildTaskListControlOptions();
        RebuildTaskListRows(force: true);
        NotifyTaskListChanged();
        OnPropertyChanged(nameof(IsTaskListVisible));
        return true;
    }

    /// <summary>
    /// Pointwise `project`/`board` metadata refresh: the project list and the selected project's
    /// details (name, version, stats, board choices) are re-read in two requests; the task list,
    /// its pages and the list vocabulary stay untouched. Returns false when a snapshot refresh is
    /// still required (no metadata source, project disappeared, board selection changed).
    /// </summary>
    private async Task<bool> RefreshProjectMetadataForLiveChangeAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        if (_projectMetadataSource is not { } metadataSource)
        {
            return false;
        }

        if (_snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: { } snapshotWorkspace,
                SelectedProject: { } snapshotProject,
            } snapshot ||
            !string.Equals(snapshotWorkspace, workspaceKey, StringComparison.Ordinal) ||
            snapshotProject.Id != projectId ||
            _taskListProjectId != projectId ||
            !string.Equals(_taskListWorkspaceKey, workspaceKey, StringComparison.Ordinal))
        {
            return false;
        }

        TaskerProjectMetadata? metadata;
        try
        {
            metadata = await metadataSource.GetProjectMetadataAsync(workspaceKey, projectId, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new LivePatchTransientException("project", exception);
        }

        if (metadata is null || metadata.Details.Id != projectId)
        {
            return false;
        }

        if (!ReferenceEquals(_snapshot, snapshot) ||
            _taskListProjectId != projectId ||
            !string.Equals(_taskListWorkspaceKey, workspaceKey, StringComparison.Ordinal))
        {
            return false;
        }

        _snapshot = snapshot with
        {
            Projects = metadata.Projects,
            SelectedProject = metadata.Details,
        };
        var boardSelectionChanged = RebuildBoardChoices();
        OnPropertyChanged(nameof(Projects));
        OnPropertyChanged(nameof(Boards));
        OnPropertyChanged(nameof(HasBoards));
        OnPropertyChanged(nameof(HasProjects));
        OnPropertyChanged(nameof(ProjectName));
        OnPropertyChanged(nameof(LogoLetter));
        OnPropertyChanged(nameof(TaskCountText));
        OnPropertyChanged(nameof(TaskCardSeriesPrefixes));
        NotifyBoardChanged();
        NotifyCreateTaskChanged();
        NotifyAdministrationChanged();
        return !boardSelectionChanged;
    }

    /// <summary>
    /// A tasks/ folder-level live change has no task id. Instead of re-reading the snapshot and
    /// every 100-row page, reload only the currently loaded window through the list query in
    /// chunks of up to 200 tasks (the server returns TotalCount and metadata with it) and apply
    /// it in place: controls, local search/sort/grouping and the loaded count survive.
    /// </summary>
    private async Task<bool> ReloadTaskListWindowFromServerAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        if (_taskListQuerySource is not { } querySource ||
            _snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: { } snapshotWorkspace,
                SelectedProject: { } snapshotProject,
            } snapshot ||
            snapshot.TaskList is not { } taskList ||
            !string.Equals(snapshotWorkspace, workspaceKey, StringComparison.Ordinal) ||
            snapshotProject.Id != projectId ||
            _taskListProjectId != projectId ||
            !string.Equals(_taskListWorkspaceKey, workspaceKey, StringComparison.Ordinal))
        {
            return false;
        }

        var target = Math.Max(1, taskList.Tasks.Count);
        var query = new TaskerTaskListQuery();
        TaskerTaskListData? data;
        try
        {
            data = await querySource.QueryTaskListAsync(
                workspaceKey, projectId, query, Math.Min(200, target), cancellationToken);
            while (data is not null && data.Tasks.Count < target && data.HasMoreTasks)
            {
                var remaining = target - data.Tasks.Count;
                var page = await querySource.QueryTaskListPageAsync(
                    workspaceKey,
                    projectId,
                    query,
                    data.Tasks.Count,
                    Math.Clamp(remaining, 1, 200),
                    cancellationToken);
                if (page is null || page.Tasks.Count == 0)
                {
                    break;
                }

                var known = data.Tasks.Select(task => task.Id).ToHashSet();
                data = data with
                {
                    Tasks = data.Tasks.Concat(page.Tasks.Where(task => known.Add(task.Id))).ToArray(),
                    TotalCount = Math.Max(data.TotalTasks, page.TotalCount),
                };
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new LivePatchTransientException("task-window", exception);
        }

        if (data is null)
        {
            throw new LivePatchTransientException("task-window");
        }

        if (!ReferenceEquals(_snapshot, snapshot) ||
            _taskListProjectId != projectId ||
            !string.Equals(_taskListWorkspaceKey, workspaceKey, StringComparison.Ordinal))
        {
            return false;
        }

        _snapshot = snapshot with
        {
            TaskList = data,
            SelectedProject = snapshotProject with
            {
                Stats = snapshotProject.Stats with { Tasks = data.TotalTasks },
            },
        };
        if (ReferenceEquals(_taskListUnfilteredData, taskList))
        {
            _taskListUnfilteredData = data;
        }
        else if (_taskListUnfilteredData is { } unfiltered)
        {
            _taskListUnfilteredData = MergeTaskListMetadata(unfiltered, data);
        }

        if (_serverTaskListData is { } serverData)
        {
            _serverTaskListData = MergeTaskListMetadata(serverData, data);
        }

        SyncTaskListEntities(data.Tasks);
        RebuildTaskListControlOptions();
        RebuildTaskListRows(force: true);
        NotifyTaskListChanged();
        OnPropertyChanged(nameof(IsTaskListVisible));
        OnPropertyChanged(nameof(TaskCountText));
        _taskListPager?.SyncLoadedTaskList(workspaceKey, projectId, data);
        return true;
    }

    /// <summary>
    /// Local patch of a server-query result when the change cannot alter the query membership
    /// or the sort position of the changed tasks. Supported exactly: status/type/series filters
    /// and the title/created/updated/status/type/series/server-default sort keys. Search, field
    /// filters, TaskQuery text, new/deleted tasks and any change that flips membership or the
    /// sort key return null → the caller re-runs only the active server query.
    /// </summary>
    private async Task<Dictionary<Guid, TaskerTaskDetails?>?> TryPatchServerQueryTaskListLocalAsync(
        IReadOnlyList<TaskerWorkspaceChange> changes,
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        if (_snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: { } snapshotWorkspace,
                SelectedProject: { } snapshotProject,
            } snapshot ||
            snapshot.TaskList is not { } taskList ||
            _taskDetailSource is not { } detailSource ||
            _appliedServerTaskListQuery is not { } query ||
            !string.Equals(snapshotWorkspace, workspaceKey, StringComparison.Ordinal) ||
            snapshotProject.Id != projectId ||
            _taskListProjectId != projectId ||
            !string.Equals(_taskListWorkspaceKey, workspaceKey, StringComparison.Ordinal))
        {
            return null;
        }

        // Search, field filters and TaskQuery text need the server evaluator: re-run the query.
        if (query.Search is { Length: > 0 } ||
            query.FieldFilters is { Count: > 0 } ||
            query.Query is { Length: > 0 } ||
            _taskListQueryHasSort)
        {
            return null;
        }

        var sortKey = NormalizeServerSortKey(query.Sort);
        if (sortKey is null)
        {
            // Unknown sort syntax: let the server decide.
            return null;
        }

        var changedIds = new HashSet<Guid>();
        foreach (var change in changes)
        {
            if (!string.Equals(change.Entity, "task", StringComparison.OrdinalIgnoreCase) ||
                change.Id is not Guid changedId ||
                (change.ProjectId is Guid changedProjectId && changedProjectId != projectId))
            {
                return null;
            }

            changedIds.Add(changedId);
        }

        var loadedIds = taskList.Tasks.Select(task => task.Id).ToHashSet();
        var detailsById = new Dictionary<Guid, TaskerTaskDetails?>();
        foreach (var id in changedIds)
        {
            // Only loaded rows can be patched in place; new or not-loaded tasks may enter the
            // query result at any position → re-run the query.
            if (!loadedIds.Contains(id))
            {
                return null;
            }

            TaskerTaskDetails? details;
            try
            {
                details = await detailSource.GetTaskAsync(workspaceKey, projectId, id, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new LivePatchTransientException("task", exception);
            }

            // A deleted task leaves a hole in a server-query page: the server must refill it.
            if (details is null || details.ProjectId != projectId)
            {
                return null;
            }

            detailsById[id] = details;
        }

        if (!ReferenceEquals(_snapshot, snapshot))
        {
            return null;
        }

        var entities = new Dictionary<Guid, TaskerTaskSummary>();
        foreach (var (id, details) in detailsById)
        {
            var old = taskList.Tasks.First(task => task.Id == id);
            var updated = ToTaskListSummary(details);
            if (!ServerQueryMembershipUnchanged(query, old, updated) ||
                !ServerQuerySortKeyUnchanged(sortKey, old, updated))
            {
                return null;
            }

            entities[id] = updated;
        }

        foreach (var (id, entity) in entities)
        {
            _taskListEntities[id] = entity;
        }

        var updatedTasks = taskList.Tasks
            .Select(task => _taskListEntities.TryGetValue(task.Id, out var entity) ? entity : task)
            .ToArray();
        var updatedList = taskList with { Tasks = updatedTasks };
        _snapshot = snapshot with { TaskList = updatedList };
        _serverTaskListData = updatedList;
        RebuildTaskListControlOptions();
        RebuildTaskListRows(force: true);
        NotifyTaskListChanged();
        OnPropertyChanged(nameof(IsTaskListVisible));
        return detailsById;
    }

    private static string? NormalizeServerSortKey(string? sort)
    {
        if (string.IsNullOrWhiteSpace(sort))
        {
            return string.Empty;
        }

        var descending = sort[0] == '-';
        var key = (descending ? sort[1..] : sort).Trim().ToLowerInvariant();
        return key is "title" or "created" or "updated" or "status" or "type" or "series"
            ? (descending ? "-" : string.Empty) + key
            : null;
    }

    private static bool ServerQueryMembershipUnchanged(
        TaskerTaskListQuery query,
        TaskerTaskSummary before,
        TaskerTaskSummary after)
    {
        if (query.StatusIds is { Count: > 0 } statusIds &&
            statusIds.Contains(before.StatusId) != statusIds.Contains(after.StatusId))
        {
            return false;
        }

        if (query.TypeIds is { Count: > 0 } typeIds &&
            typeIds.Contains(before.TypeId) != typeIds.Contains(after.TypeId))
        {
            return false;
        }

        if (query.SeriesIds is { Count: > 0 } seriesIds)
        {
            var beforeIn = before.SeriesNumbers.Any(number => seriesIds.Contains(number.SeriesId));
            var afterIn = after.SeriesNumbers.Any(number => seriesIds.Contains(number.SeriesId));
            if (beforeIn != afterIn)
            {
                return false;
            }
        }

        return true;
    }

    private static bool ServerQuerySortKeyUnchanged(
        string sortKey,
        TaskerTaskSummary before,
        TaskerTaskSummary after)
    {
        return sortKey switch
        {
            "" or "created" or "-created" => TaskListCreatedAt(before) == TaskListCreatedAt(after),
            "updated" or "-updated" => before.UpdatedAt == after.UpdatedAt,
            "title" or "-title" => string.Equals(before.Title, after.Title, StringComparison.Ordinal),
            "status" or "-status" => before.StatusId == after.StatusId && before.TypeId == after.TypeId,
            "type" or "-type" => before.TypeId == after.TypeId,
            "series" or "-series" => SeriesNumberOf(before) == SeriesNumberOf(after),
            _ => false,
        };
    }

    private static string SeriesNumberOf(TaskerTaskSummary task) =>
        string.Join("\u001f", task.SeriesNumbers
            .OrderBy(number => number.SeriesId)
            .ThenBy(number => number.Number)
            .Select(number => number.SeriesId.ToString("N") + ":" + number.Number.ToString(CultureInfo.InvariantCulture)));

    private static TaskerTaskListData MergeTaskListMetadata(TaskerTaskListData target, TaskerTaskListData metadata) =>
        target with
        {
            Statuses = metadata.Statuses,
            StatusSets = metadata.StatusSets,
            Series = metadata.Series,
        };

    private static TaskerTaskSummary ToTaskListSummary(TaskerTaskDetails details) => new(
        details.Id,
        details.Title,
        details.StatusId,
        details.TypeId,
        details.SeriesNumbers,
        details.UpdatedAt,
        details.Description,
        details.FieldViews
            .Where(view => view.Values.Length > 0)
            .Select(view => new TaskerTaskFieldSummary(view.FieldId, view.Values))
            .ToArray(),
        details.Version,
        details.CreatedAt);

    private static int CompareTaskListDefaultOrder(TaskerTaskSummary left, TaskerTaskSummary right)
    {
        var byTime = TaskListCreatedAt(left).CompareTo(TaskListCreatedAt(right));
        return byTime != 0 ? byTime : left.Id.CompareTo(right.Id);
    }

    /// <summary>
    /// Applies a batch of live `task` changes to the loaded task list without reloading its pages:
    /// one GetTaskAsync per changed task updates the normalized entity cache, deleted tasks are
    /// removed and the counters adjusted. A new task is appended when all pages are loaded; with
    /// a partially loaded list one limit-1 probe supplies the authoritative totalCount. Returns
    /// null when a full snapshot refresh is needed instead; that refresh still preserves pages.
    /// </summary>
    private async Task<Dictionary<Guid, TaskerTaskDetails?>?> TryPatchTaskListEntitiesAsync(
        IReadOnlyList<TaskerWorkspaceChange> changes,
        CancellationToken cancellationToken)
    {
        if (_snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: { } workspaceKey,
                SelectedProject: { } project,
            } snapshot ||
            snapshot.TaskList is not { } taskList ||
            _taskListProjectId != project.Id ||
            !string.Equals(_taskListWorkspaceKey, workspaceKey, StringComparison.Ordinal) ||
            _taskDetailSource is not { } detailSource)
        {
            return null;
        }

        var projectId = project.Id;
        var changedIds = new HashSet<Guid>();
        foreach (var change in changes)
        {
            if (!string.Equals(change.Entity, "task", StringComparison.OrdinalIgnoreCase) ||
                change.Id is not Guid changedId ||
                (change.ProjectId is Guid changedProjectId && changedProjectId != projectId))
            {
                return null;
            }

            changedIds.Add(changedId);
        }

        if (changedIds.Count == 0)
        {
            return null;
        }

        var loadedIds = taskList.Tasks.Select(task => task.Id).ToHashSet();
        var detailsById = new Dictionary<Guid, TaskerTaskDetails?>();
        foreach (var id in changedIds)
        {
            TaskerTaskDetails? details;
            try
            {
                details = await detailSource.GetTaskAsync(workspaceKey, projectId, id, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new LivePatchTransientException("task", exception);
            }

            if (details is not null && details.ProjectId != projectId)
            {
                return null;
            }

            detailsById[id] = details;
        }

        if (!ReferenceEquals(_snapshot, snapshot))
        {
            return null;
        }

        var removedIds = new HashSet<Guid>();
        var newDetails = new List<TaskerTaskDetails>();
        var hasUnknownDeleted = false;
        foreach (var (id, details) in detailsById)
        {
            if (details is null)
            {
                if (loadedIds.Contains(id))
                {
                    removedIds.Add(id);
                }
                else
                {
                    hasUnknownDeleted = true;
                }

                continue;
            }

            if (!loadedIds.Contains(id))
            {
                newDetails.Add(details);
                continue;
            }

            _taskListEntities[id] = ToTaskListSummary(details);
        }

        foreach (var id in removedIds)
        {
            _taskListEntities.Remove(id);
        }

        var updatedTasks = taskList.Tasks
            .Where(task => !removedIds.Contains(task.Id))
            .Select(task => _taskListEntities.TryGetValue(task.Id, out var entity) ? entity : task)
            .ToList();
        var removedCount = taskList.Tasks.Count - updatedTasks.Count;
        TaskerTaskListData? metadata = null;
        if (newDetails.Count > 0 || hasUnknownDeleted)
        {
            if (taskList.Tasks.Count == taskList.TotalTasks)
            {
                // Every task is loaded: an unknown id with details is a newly created task
                // (server default order is CreatedAt ascending, then id, so new ones go last);
                // an unknown id without details is an already deleted/never seen id → no-op.
                foreach (var summary in newDetails
                             .Select(ToTaskListSummary)
                             .OrderBy(TaskListCreatedAt)
                             .ThenBy(task => task.Id))
                {
                    _taskListEntities[summary.Id] = summary;
                    var index = updatedTasks.Count;
                    while (index > 0 && CompareTaskListDefaultOrder(updatedTasks[index - 1], summary) > 0)
                    {
                        index--;
                    }

                    updatedTasks.Insert(index, summary);
                }
            }
            else
            {
                // Only a prefix is loaded: an id outside the window can be a new task or one
                // that simply lives on a page that is not loaded. The loaded prefix stays
                // untouched; one limit-1 first-page probe gives the authoritative totalCount
                // (and fresh statuses/status sets/series), so creations and deletions outside
                // the window still update the counter without reloading every page.
                if (_taskListQuerySource is not { } querySource)
                {
                    return null;
                }

                TaskerTaskListData? probe;
                try
                {
                    probe = await querySource.QueryTaskListAsync(
                        workspaceKey, projectId, new TaskerTaskListQuery(), 1, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    throw new LivePatchTransientException("task-count", exception);
                }

                if (probe is null)
                {
                    throw new LivePatchTransientException("task-count");
                }

                if (!ReferenceEquals(_snapshot, snapshot))
                {
                    return null;
                }

                metadata = probe;
            }
        }

        var total = metadata is null
            ? Math.Max(updatedTasks.Count, taskList.TotalTasks - removedCount)
            : Math.Max(updatedTasks.Count, metadata.TotalTasks);
        var updatedList = taskList with
        {
            Tasks = updatedTasks.ToArray(),
            TotalCount = total,
        };
        if (metadata is not null)
        {
            updatedList = MergeTaskListMetadata(updatedList, metadata);
        }

        _snapshot = snapshot with
        {
            TaskList = updatedList,
            SelectedProject = project with
            {
                Stats = project.Stats with { Tasks = updatedList.TotalTasks },
            },
        };
        if (ReferenceEquals(_taskListUnfilteredData, taskList))
        {
            _taskListUnfilteredData = updatedList;
        }
        else if (metadata is not null && _taskListUnfilteredData is { } unfiltered)
        {
            _taskListUnfilteredData = MergeTaskListMetadata(unfiltered, metadata);
        }

        RebuildTaskListControlOptions();
        RebuildTaskListRows(force: true);
        NotifyTaskListChanged();
        OnPropertyChanged(nameof(TaskCountText));
        // The live subscription invalidated the pager cache; hand it the patched list so the
        // next "load more" continues after the loaded tasks instead of refetching page one.
        _taskListPager?.SyncLoadedTaskList(workspaceKey, projectId, updatedList);

        return detailsById;
    }

    /// <summary>Board part of a targeted live task patch (mirrors the snapshot-refresh branch).</summary>
    private async Task RefreshBoardAfterLiveTaskPatchAsync(CancellationToken cancellationToken)
    {
        if (SelectedSection != AppSection.Boards)
        {
            return;
        }

        if (IsBoardDropInteractionActive)
        {
            _liveRefreshPending = true;
            return;
        }

        if (_boardPhase == BoardPhase.Ready &&
            _boardData is not null &&
            !_boardPendingFullRefresh)
        {
            await RefreshBoardIncrementallyAsync(cancellationToken);
        }
        else
        {
            _boardPendingFullRefresh = false;
            await RefreshBoardForCurrentProjectAsync(cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        CancelTaskCardRequest();
        CancelExternalTaskCardProbe();
        CancelBoardRequest();
        CancelCreateTaskRequest();
        CancelCreateTaskReferenceRequest();
        UnsubscribeCreateTaskFields();
        CancelToastTimer();
        CancelSettingsRequest();
        CancelAdminRequest();
        CancelMembersRequest();
        CancelMemberCandidatesRequest();
        if (_taskListProjectId is not null)
        {
            // Persist a query typed just before closing, even if its debounce is still pending.
            SaveTaskListState();
        }

        CancelTaskSearchDebounce();
        CancelListVocabularyRequest();
        CancelTaskListLoadMoreRequest();
        CancelTaskListQueryRequests();
        CancelLiveRefreshDebounce();
        _liveRefreshPending = false;
        _toastCts?.Cancel();
        _toastCts?.Dispose();
        _toastCts = null;
        var liveCts = _liveCts;
        var live = _liveTask;
        _liveCts = null;
        _liveTask = null;
        _liveWorkspaceKey = null;
        liveCts?.Cancel();
        _isLiveConnected = false;
        _liveStreamFailed = false;
        NotifyLiveStatusChanged();
        var cts = _pollCts;
        var poll = _pollTask;
        _pollCts = null;
        _pollTask = null;
        if (cts is not null)
        {
            cts.Cancel();
        }

        if (poll is not null)
        {
            try
            {
                await poll;
            }
            catch (OperationCanceledException)
            {
            }
        }

        if (live is not null)
        {
            try
            {
                await live;
            }
            catch (OperationCanceledException)
            {
            }
        }

        liveCts?.Dispose();
        cts?.Dispose();
        if (_workspaceSource is IAsyncDisposable disposable)
        {
            await disposable.DisposeAsync();
        }

        if (_serverHub is not null)
        {
            await _serverHub.DisposeAsync();
        }
    }

    [RelayCommand]
    private void SelectSection(AppSection section)
    {
        SelectedSection = section;
    }

    [RelayCommand]
    private void SetTheme(AppTheme theme)
    {
        SelectedTheme = theme;
    }

    [RelayCommand]
    private void SetLanguage(AppLanguage language)
    {
        SelectedLanguage = language;
    }

    [RelayCommand]
    private void ToggleSidebar()
    {
        SidebarVisible = !SidebarVisible;
    }

    [RelayCommand]
    private void CloseWorkspaceTab()
    {
        if (_serverHub is not null && _activeSourceTabId is not null)
        {
            _ = CloseSourceTabAsync(_activeSourceTabId);
            return;
        }

        _dismissedWorkspacePath = _selectedWorkspacePath;
        _workspaceName = null;
        OnPropertyChanged(nameof(HasWorkspace));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(WorkspaceTabTitle));
        OnPropertyChanged(nameof(ShowLegacyWorkspaceTab));
    }

    [RelayCommand]
    private async Task RefreshSettingsAsync()
    {
        await Task.WhenAll(LoadProjectSettingsAsync(), LoadProjectMembersAsync());
    }

    [RelayCommand]
    private async Task RefreshAdminAsync()
    {
        if (_isAdminBusy || IsAdminDialogOpen)
        {
            return;
        }

        await LoadAdminAsync();
    }

    [RelayCommand]
    private void BeginCreateAdminAgent()
    {
        if (_isAdminBusy || IsAdminDialogOpen || !IsAdminReady || _administrationSource is null)
        {
            return;
        }

        _adminAgentEditorMode = AdminAgentEditorMode.Create;
        _adminAgentEditorId = null;
        _adminAgentEditorOriginalName = string.Empty;
        _adminAgentNameDraft = string.Empty;
        _adminDialogError = string.Empty;
        _adminActionMessage = string.Empty;
        _isAdminActionError = false;
        NotifyAdministrationChanged();
    }

    [RelayCommand]
    private void BeginRenameAdminAgent(Guid agentId)
    {
        if (_isAdminBusy || IsAdminDialogOpen || !IsAdminReady || FindAdminAgent(agentId) is not { } agent)
        {
            return;
        }

        _adminAgentEditorMode = AdminAgentEditorMode.Rename;
        _adminAgentEditorId = agentId;
        _adminAgentEditorOriginalName = agent.Username;
        _adminAgentNameDraft = agent.Username;
        _adminDialogError = string.Empty;
        _adminActionMessage = string.Empty;
        _isAdminActionError = false;
        NotifyAdministrationChanged();
    }

    [RelayCommand]
    private void BeginAdminRights(Guid agentId)
    {
        if (_isAdminBusy || IsAdminDialogOpen || !IsAdminReady ||
            _adminData is not { Me: null } || FindAdminAgent(agentId) is not { } agent)
        {
            return;
        }

        var rights = agent.Rights ?? new TaskerUserRights(true, true, true, true);
        _adminRightsAgentId = agentId;
        _adminRightsAgentName = agent.Username;
        _adminRightsEditTasksDraft = rights.EditTasks;
        _adminRightsDeleteTasksDraft = rights.DeleteTasks;
        _adminRightsConfigureProjectDraft = rights.ConfigureProject;
        _adminRightsManageSeriesDraft = rights.ManageSeries;
        _adminDialogError = string.Empty;
        _isAdminRightsDialogOpen = true;
        NotifyAdministrationChanged();
    }

    [RelayCommand]
    private void BeginDeleteAdminAgent(Guid agentId)
    {
        if (_isAdminBusy || IsAdminDialogOpen || !IsAdminReady || FindAdminAgent(agentId) is not { } agent)
        {
            return;
        }

        _adminDeleteAgentId = agentId;
        _adminDeleteAgentName = agent.Username;
        _adminDialogError = string.Empty;
        _isAdminDeleteDialogOpen = true;
        NotifyAdministrationChanged();
    }

    [RelayCommand]
    private void BeginIssueAdminToken(Guid agentId)
    {
        if (_isAdminBusy || IsAdminDialogOpen || !IsAdminReady ||
            _adminData is not { TokensAvailable: true } || FindAdminAgent(agentId) is not { } agent)
        {
            return;
        }

        _adminTokenAgentId = agentId;
        _adminTokenAgentName = agent.Username;
        _adminTokenNameDraft = string.Empty;
        _selectedAdminTokenLifetime = null;
        RebuildAdminTokenLifetimeOptions();
        _adminDialogError = string.Empty;
        _isAdminTokenDialogOpen = true;
        NotifyAdministrationChanged();
    }

    [RelayCommand]
    private void BeginRevokeAdminToken(Guid tokenId)
    {
        if (_isAdminBusy || IsAdminDialogOpen || !IsAdminReady)
        {
            return;
        }

        foreach (var agent in _adminData?.Agents ?? [])
        {
            var token = agent.Tokens.FirstOrDefault(item => item.Id == tokenId);
            if (token is null)
            {
                continue;
            }

            if (!IsAdminTokenActive(token))
            {
                return;
            }

            _adminRevokeAgentId = agent.Id;
            _adminRevokeTokenId = token.Id;
            _adminRevokeTokenName = token.Name;
            _adminDialogError = string.Empty;
            _isAdminRevokeDialogOpen = true;
            NotifyAdministrationChanged();
            return;
        }
    }

    [RelayCommand]
    private void CloseAdminDialog()
    {
        if (_isAdminBusy)
        {
            return;
        }

        CloseAdminDialogCore();
        NotifyAdministrationChanged();
    }

    [RelayCommand]
    private async Task SubmitAdminDialogAsync()
    {
        if (_isAdminBusy || !IsAdminDialogOpen)
        {
            return;
        }

        if (IsAdminAgentEditorOpen)
        {
            await SubmitAdminAgentEditorAsync();
        }
        else if (_isAdminRightsDialogOpen)
        {
            await SubmitAdminRightsAsync();
        }
        else if (_isAdminDeleteDialogOpen)
        {
            await ConfirmAdminDeleteAgentAsync();
        }
        else if (_isAdminTokenDialogOpen)
        {
            await SubmitAdminTokenAsync();
        }
        else if (_isAdminRevokeDialogOpen)
        {
            await ConfirmAdminRevokeTokenAsync();
        }
    }

    [RelayCommand]
    private void AllowAllAdminRights()
    {
        if (!_isAdminRightsDialogOpen || _isAdminBusy)
        {
            return;
        }

        _adminRightsEditTasksDraft = true;
        _adminRightsDeleteTasksDraft = true;
        _adminRightsConfigureProjectDraft = true;
        _adminRightsManageSeriesDraft = true;
        NotifyAdminRightsDraftsChanged();
    }

    [RelayCommand]
    private void DenyAllAdminRights()
    {
        if (!_isAdminRightsDialogOpen || _isAdminBusy)
        {
            return;
        }

        _adminRightsEditTasksDraft = false;
        _adminRightsDeleteTasksDraft = false;
        _adminRightsConfigureProjectDraft = false;
        _adminRightsManageSeriesDraft = false;
        NotifyAdminRightsDraftsChanged();
    }

    [RelayCommand]
    private void SaveAdminProfile()
    {
        if (!IsAdminLocalProfileVisible || _isAdminBusy)
        {
            return;
        }

        var value = _adminProfileName.Trim();
        if (value.Length > LocalProfileStore.MaxNameLength)
        {
            _adminProfileMessage = string.Format(T(L10nKeys.AdminProfileTooLong), LocalProfileStore.MaxNameLength);
            _isAdminProfileError = true;
        }
        else
        {
            try
            {
                _localProfile.SetName(value.Length == 0 ? null : value);
                _adminProfileName = _localProfile.EffectiveName;
                _adminProfileMessage = string.Format(T(L10nKeys.AdminProfileSaved), _adminProfileName);
                _isAdminProfileError = false;
            }
            catch (Exception exception)
            {
                _adminProfileMessage = string.Format(T(L10nKeys.AdminProfileSaveFailed), exception.Message);
                _isAdminProfileError = true;
            }
        }

        NotifyAdministrationChanged();
    }

    [RelayCommand]
    private void ResetAdminProfile()
    {
        if (!CanResetAdminProfile)
        {
            return;
        }

        try
        {
            _localProfile.SetName(null);
            _adminProfileName = _localProfile.EffectiveName;
            _adminProfileMessage = string.Format(T(L10nKeys.AdminProfileSaved), _adminProfileName);
            _isAdminProfileError = false;
        }
        catch (Exception exception)
        {
            _adminProfileMessage = string.Format(T(L10nKeys.AdminProfileSaveFailed), exception.Message);
            _isAdminProfileError = true;
        }

        NotifyAdministrationChanged();
    }

    [RelayCommand]
    private void CopyAdminIssuedToken()
    {
        if (!_hasAdminIssuedToken || _adminIssuedTokenValue.Length == 0)
        {
            return;
        }

        CopyTextRequested?.Invoke(_adminIssuedTokenValue);
    }

    [RelayCommand]
    private void DismissAdminIssuedToken()
    {
        _hasAdminIssuedToken = false;
        _adminIssuedTokenName = string.Empty;
        _adminIssuedTokenValue = string.Empty;
        NotifyAdministrationChanged();
    }

    private async Task SubmitAdminAgentEditorAsync()
    {
        if (!CanSaveAdminAgent)
        {
            return;
        }

        var mode = _adminAgentEditorMode;
        var agentId = _adminAgentEditorId;
        var trimmed = _adminAgentNameDraft.Trim();
        await RunAdminMutationAsync(async (source, workspaceKey) =>
        {
            if (mode == AdminAgentEditorMode.Create)
            {
                var created = await source.CreateAgentAsync(workspaceKey, trimmed, CancellationToken.None);
                _adminActionMessage = string.Format(T(L10nKeys.AdminAgentCreated), created.Username);
            }
            else
            {
                if (agentId is not Guid id || FindAdminAgent(id) is not { } agent)
                {
                    throw new TaskerApiException("The agent was not found");
                }

                var updated = await source.UpdateAgentAsync(
                    workspaceKey,
                    id,
                    trimmed,
                    null,
                    agent.Version,
                    CancellationToken.None);
                _adminActionMessage = string.Format(T(L10nKeys.AdminAgentRenamed), updated.Username);
            }

            _isAdminActionError = false;
            CloseAdminDialogCore();
        });
    }

    private async Task SubmitAdminRightsAsync()
    {
        if (_adminRightsAgentId is not Guid id)
        {
            return;
        }

        var rights = new TaskerUserRights(
            _adminRightsEditTasksDraft,
            _adminRightsDeleteTasksDraft,
            _adminRightsConfigureProjectDraft,
            _adminRightsManageSeriesDraft);
        await RunAdminMutationAsync(async (source, workspaceKey) =>
        {
            if (FindAdminAgent(id) is not { } agent)
            {
                throw new TaskerApiException("The agent was not found");
            }

            var updated = await source.UpdateAgentAsync(
                workspaceKey,
                id,
                null,
                rights,
                agent.Version,
                CancellationToken.None);
            _adminActionMessage = string.Format(T(L10nKeys.AdminRightsSaved), updated.Username);
            _isAdminActionError = false;
            CloseAdminDialogCore();
        });
    }

    private async Task ConfirmAdminDeleteAgentAsync()
    {
        if (_adminDeleteAgentId is not Guid id)
        {
            return;
        }

        await RunAdminMutationAsync(async (source, workspaceKey) =>
        {
            if (FindAdminAgent(id) is not { } agent)
            {
                throw new TaskerApiException("The agent was not found");
            }

            await source.DeleteAgentAsync(workspaceKey, id, agent.Version, CancellationToken.None);
            _adminActionMessage = string.Format(T(L10nKeys.AdminAgentDeleted), agent.Username);
            _isAdminActionError = false;
            CloseAdminDialogCore();
        });
    }

    private async Task SubmitAdminTokenAsync()
    {
        if (_adminTokenAgentId is not Guid agentId ||
            _adminData is not { TokensAvailable: true } ||
            _selectedAdminTokenLifetime is not { } lifetime)
        {
            return;
        }

        var name = _adminTokenNameDraft.Trim();
        if (name.Length == 0)
        {
            return;
        }

        var expiresAt = lifetime.Days is int days
            ? DateTimeOffset.UtcNow.AddDays(days)
            : (DateTimeOffset?)null;
        await RunAdminMutationAsync(async (source, workspaceKey) =>
        {
            var issued = await source.CreateAgentTokenAsync(
                workspaceKey,
                agentId,
                name,
                expiresAt,
                CancellationToken.None);
            _adminIssuedTokenName = issued.Info.Name;
            _adminIssuedTokenValue = issued.Token;
            _hasAdminIssuedToken = true;
            _adminActionMessage = string.Empty;
            _isAdminActionError = false;
            CloseAdminDialogCore();
        });
    }

    private async Task ConfirmAdminRevokeTokenAsync()
    {
        if (_adminRevokeAgentId is not Guid agentId || _adminRevokeTokenId is not Guid tokenId)
        {
            return;
        }

        await RunAdminMutationAsync(async (source, workspaceKey) =>
        {
            await source.RevokeAgentTokenAsync(workspaceKey, agentId, tokenId, CancellationToken.None);
            _adminActionMessage = string.Format(
                T(L10nKeys.AdminTokenRevokedMessage),
                _adminRevokeTokenName);
            _isAdminActionError = false;
            CloseAdminDialogCore();
        });
    }

    private async Task RunAdminMutationAsync(
        Func<ITaskerAdministrationSource, string, Task> action)
    {
        if (_isAdminBusy ||
            !IsAdminReady ||
            _administrationSource is not { } source ||
            _snapshot is not { WorkspaceKey: { } workspaceKey })
        {
            return;
        }

        _isAdminBusy = true;
        _adminDialogError = string.Empty;
        _adminActionMessage = string.Empty;
        _isAdminActionError = false;
        RebuildAdminSections();
        NotifyAdministrationChanged();
        try
        {
            await action(source, workspaceKey);
            _adminDialogError = string.Empty;
            await RefreshAdminDataQuietAsync();
        }
        catch (TaskerApiException exception) when (IsTaskConflict(exception))
        {
            _adminDialogError = exception.Message;
            await RefreshAdminDataQuietAsync();
        }
        catch (Exception exception)
        {
            _adminDialogError = exception.Message;
        }
        finally
        {
            _isAdminBusy = false;
            RebuildAdminSections();
            NotifyAdministrationChanged();
        }
    }

    private async Task RefreshAdminDataQuietAsync()
    {
        if (_administrationSource is null || _snapshot?.WorkspaceKey is not { } workspaceKey)
        {
            return;
        }

        try
        {
            var data = await _administrationSource.GetAdminDataAsync(workspaceKey, CancellationToken.None);
            if (data is null || _snapshot?.WorkspaceKey != workspaceKey || SelectedSection != AppSection.Admin)
            {
                return;
            }

            ApplyAdminData(data, resetLocalProfileDraft: false);
            _adminPhase = AdministrationPhase.Ready;
            _adminError = string.Empty;
        }
        catch (Exception)
        {
            // Keep what is on screen: a failed quiet refresh must not hide the mutation result.
        }
    }

    private void ApplyAdminData(TaskerAdminData data, bool resetLocalProfileDraft)
    {
        _adminData = data;
        if (resetLocalProfileDraft)
        {
            _adminProfileName = _localProfile.EffectiveName;
            _adminProfileMessage = string.Empty;
            _isAdminProfileError = false;
        }

        RebuildAdminTokenLifetimeOptions();
        _adminSections = BuildAdminSections(data);
    }

    private void RebuildAdminTokenLifetimeOptions()
    {
        var previousDays = _selectedAdminTokenLifetime?.Days;
        _adminTokenLifetimes =
        [
            new AdminTokenLifetimeOption(T(L10nKeys.WebAgentsLifetimeNone), null),
            new AdminTokenLifetimeOption(T(L10nKeys.WebAgentsLifetime30), 30),
            new AdminTokenLifetimeOption(T(L10nKeys.WebAgentsLifetime90), 90),
            new AdminTokenLifetimeOption(T(L10nKeys.WebAgentsLifetimeYear), 365),
        ];
        _selectedAdminTokenLifetime =
            _adminTokenLifetimes.FirstOrDefault(option => option.Days == previousDays) ??
            _adminTokenLifetimes[0];
    }

    private void RebuildAdminSections()
    {
        if (_adminData is not null)
        {
            _adminSections = BuildAdminSections(_adminData);
        }
    }

    private TaskerAdminAgent? FindAdminAgent(Guid agentId)
    {
        return _adminData?.Agents.FirstOrDefault(agent => agent.Id == agentId);
    }

    private static bool IsAdminTokenActive(TaskerAgentToken token)
    {
        return token.RevokedAt is null &&
            (token.ExpiresAt is not DateTimeOffset expiresAt || expiresAt > DateTimeOffset.UtcNow);
    }

    private void NotifyAdminRightsDraftsChanged()
    {
        OnPropertyChanged(nameof(AdminRightsEditTasksDraft));
        OnPropertyChanged(nameof(AdminRightsDeleteTasksDraft));
        OnPropertyChanged(nameof(AdminRightsConfigureProjectDraft));
        OnPropertyChanged(nameof(AdminRightsManageSeriesDraft));
    }

    private void SetAdminRightsDraft(ref bool field, bool value)
    {
        if (field == value)
        {
            return;
        }

        field = value;
        NotifyAdminRightsDraftsChanged();
    }

    private void CloseAdminDialogCore()
    {
        _adminAgentEditorMode = AdminAgentEditorMode.None;
        _adminAgentEditorId = null;
        _adminAgentEditorOriginalName = string.Empty;
        _adminAgentNameDraft = string.Empty;
        _isAdminRightsDialogOpen = false;
        _adminRightsAgentId = null;
        _adminRightsAgentName = string.Empty;
        _isAdminDeleteDialogOpen = false;
        _adminDeleteAgentId = null;
        _adminDeleteAgentName = string.Empty;
        _isAdminTokenDialogOpen = false;
        _adminTokenAgentId = null;
        _adminTokenAgentName = string.Empty;
        _adminTokenNameDraft = string.Empty;
        _isAdminRevokeDialogOpen = false;
        _adminRevokeAgentId = null;
        _adminRevokeTokenId = null;
        _adminRevokeTokenName = string.Empty;
        _adminDialogError = string.Empty;
    }

    [RelayCommand]
    private async Task OpenCreateTaskAsync()
    {
        if (!CanOpenCreateTask || _snapshot is not { } snapshot ||
            snapshot.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject is not { } project ||
            _taskDetailSource is not { } source)
        {
            return;
        }

        SelectedSection = AppSection.Tasks;
        CancelCreateTaskRequest();
        UnsubscribeCreateTaskFields();
        var cts = new CancellationTokenSource();
        _createTaskCts = cts;
        _createTaskWorkspaceKey = workspaceKey;
        _createTaskProjectId = project.Id;
        _isCreateTaskOpen = true;
        _isCreateTaskLoading = true;
        _isCreateTaskSubmitting = false;
        _createTaskLoadError = string.Empty;
        ResetCreateTaskDraft();
        NotifyCreateTaskChanged();
        await LoadCreateTaskVocabularyAsync(workspaceKey, project.Id, source, cts);
    }

    [RelayCommand]
    private void CloseCreateTask()
    {
        if (!_isCreateTaskOpen || _isCreateTaskSubmitting)
        {
            return;
        }

        if (_isCreateTaskDiscardConfirmOpen)
        {
            return;
        }

        if (HasCreateTaskDraftChanges())
        {
            _isCreateTaskDiscardConfirmOpen = true;
            NotifyCreateTaskChanged();
            return;
        }

        CloseCreateTaskInternal();
    }

    [RelayCommand]
    private void KeepEditingCreateTask()
    {
        if (!_isCreateTaskOpen || !_isCreateTaskDiscardConfirmOpen)
        {
            return;
        }

        _isCreateTaskDiscardConfirmOpen = false;
        NotifyCreateTaskChanged();
    }

    [RelayCommand]
    private void DiscardCreateTask()
    {
        if (!_isCreateTaskOpen || !_isCreateTaskDiscardConfirmOpen || _isCreateTaskSubmitting)
        {
            return;
        }

        CloseCreateTaskInternal();
    }

    [RelayCommand]
    private async Task AddCreateTaskParentAsync()
    {
        if (!IsCreateTaskReady || _isCreateTaskSubmitting ||
            _createTaskParentResolving || _createTaskLinkResolving)
        {
            return;
        }

        if (_createTaskParentLinkType is not { } parentLinkType)
        {
            _createTaskParentError = T(L10nKeys.TaskCreateNoHierarchicalType);
            NotifyCreateTaskChanged();
            return;
        }

        var query = _createTaskParentQuery.Trim();
        if (query.Length == 0)
        {
            return;
        }

        if (_snapshot is not { } snapshot ||
            snapshot.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject is not { } project ||
            _taskDetailSource is not { } source ||
            _createTaskProjectId != project.Id ||
            !string.Equals(_createTaskWorkspaceKey, workspaceKey, StringComparison.Ordinal))
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _createTaskReferenceCts = cts;
        _createTaskParentResolving = true;
        _createTaskParentError = string.Empty;
        NotifyCreateTaskChanged();
        try
        {
            var task = await source.ResolveTaskReferenceAsync(workspaceKey, project.Id, query, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_createTaskReferenceCts, cts) || !_isCreateTaskOpen)
            {
                return;
            }

            if (task is null)
            {
                _createTaskParentError = string.Format(T(L10nKeys.TaskCreateTaskNotFound), query);
            }
            else
            {
                _createTaskParent = CreateTaskReference(task);
                _createTaskParentQuery = string.Empty;
                _createTaskParentError = string.Empty;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_createTaskReferenceCts, cts) || !_isCreateTaskOpen)
            {
                return;
            }

            _createTaskParentError = string.Format(T(L10nKeys.TaskCreateResolveFailed), exception.Message);
        }
        finally
        {
            if (ReferenceEquals(_createTaskReferenceCts, cts))
            {
                _createTaskReferenceCts = null;
                _createTaskParentResolving = false;
                cts.Dispose();
                NotifyCreateTaskChanged();
            }
        }
    }

    [RelayCommand]
    private void RemoveCreateTaskParent()
    {
        if (_isCreateTaskSubmitting || _createTaskParentResolving)
        {
            return;
        }

        _createTaskParent = null;
        _createTaskParentError = string.Empty;
        NotifyCreateTaskChanged();
    }

    [RelayCommand]
    private async Task AddCreateTaskLinkAsync()
    {
        if (!IsCreateTaskReady || _isCreateTaskSubmitting ||
            _createTaskParentResolving || _createTaskLinkResolving)
        {
            return;
        }

        if (_selectedCreateTaskLinkOption is not { } option)
        {
            _createTaskLinkError = T(L10nKeys.TaskCreateLinkSelectType);
            NotifyCreateTaskChanged();
            return;
        }

        var query = _createTaskLinkQuery.Trim();
        if (query.Length == 0)
        {
            _createTaskLinkError = T(L10nKeys.TaskCreateLinkNeedsTarget);
            NotifyCreateTaskChanged();
            return;
        }

        if (_snapshot is not { } snapshot ||
            snapshot.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject is not { } project ||
            _taskDetailSource is not { } source ||
            _createTaskProjectId != project.Id ||
            !string.Equals(_createTaskWorkspaceKey, workspaceKey, StringComparison.Ordinal))
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _createTaskReferenceCts = cts;
        _createTaskLinkResolving = true;
        _createTaskLinkError = string.Empty;
        NotifyCreateTaskChanged();
        try
        {
            var task = await source.ResolveTaskReferenceAsync(workspaceKey, project.Id, query, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_createTaskReferenceCts, cts) || !_isCreateTaskOpen)
            {
                return;
            }

            if (task is null)
            {
                _createTaskLinkError = string.Format(T(L10nKeys.TaskCreateTaskNotFound), query);
            }
            else if (_createTaskLinks.Any(link =>
                         link.LinkTypeId == option.LinkTypeId &&
                         link.Outward == option.Outward &&
                         link.Target.TaskId == task.Id))
            {
                _createTaskLinkError = T(L10nKeys.TaskCreateLinkExists);
            }
            else
            {
                var item = new TaskCreateLinkItem(
                    option.LinkTypeId,
                    option.LinkName,
                    option.Outward,
                    CreateTaskReference(task),
                    RemoveCreateTaskLinkCommand);
                _createTaskLinks = [.. _createTaskLinks, item];
                _createTaskLinkQuery = string.Empty;
                _createTaskLinkError = string.Empty;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_createTaskReferenceCts, cts) || !_isCreateTaskOpen)
            {
                return;
            }

            _createTaskLinkError = string.Format(T(L10nKeys.TaskCreateResolveFailed), exception.Message);
        }
        finally
        {
            if (ReferenceEquals(_createTaskReferenceCts, cts))
            {
                _createTaskReferenceCts = null;
                _createTaskLinkResolving = false;
                cts.Dispose();
                NotifyCreateTaskChanged();
            }
        }
    }

    [RelayCommand]
    private void RemoveCreateTaskLink(TaskCreateLinkItem? item)
    {
        if (item is null || _isCreateTaskSubmitting || _createTaskLinkResolving)
        {
            return;
        }

        _createTaskLinks = _createTaskLinks
            .Where(candidate => !ReferenceEquals(candidate, item))
            .ToArray();
        _createTaskLinkError = string.Empty;
        NotifyCreateTaskChanged();
    }

    [RelayCommand]
    private async Task RetryCreateTaskLoadAsync()
    {
        if (!_isCreateTaskOpen || _isCreateTaskLoading || _isCreateTaskSubmitting ||
            _snapshot is not { } snapshot ||
            snapshot.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject is not { } project ||
            _taskDetailSource is not { } source ||
            (_createTaskProjectId is Guid createProjectId && createProjectId != project.Id) ||
            (_createTaskWorkspaceKey is { } createWorkspaceKey &&
             !string.Equals(createWorkspaceKey, workspaceKey, StringComparison.Ordinal)))
        {
            return;
        }

        CancelCreateTaskRequest();
        UnsubscribeCreateTaskFields();
        var cts = new CancellationTokenSource();
        _createTaskCts = cts;
        _createTaskWorkspaceKey = workspaceKey;
        _createTaskProjectId = project.Id;
        _createTaskLoadError = string.Empty;
        _createTaskError = string.Empty;
        _isCreateTaskLoading = true;
        ResetCreateTaskDraft();
        NotifyCreateTaskChanged();
        await LoadCreateTaskVocabularyAsync(workspaceKey, project.Id, source, cts);
    }

    [RelayCommand]
    private async Task SubmitCreateTaskAsync()
    {
        if (!IsCreateTaskReady || _isCreateTaskSubmitting ||
            _createTaskParentResolving || _createTaskLinkResolving || _isCreateTaskDiscardConfirmOpen ||
            _createTaskTypeId is not Guid typeId)
        {
            return;
        }

        _createTaskAttempted = true;
        _createTaskError = string.Empty;
        if (!TryBuildCreateTaskRequest(typeId, out var request))
        {
            NotifyCreateTaskChanged();
            return;
        }

        if (_snapshot is not { } snapshot ||
            snapshot.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject is not { } project ||
            _taskDetailSource is not { } source)
        {
            return;
        }

        CancelCreateTaskRequest();
        var cts = new CancellationTokenSource();
        _createTaskCts = cts;
        _isCreateTaskSubmitting = true;
        NotifyCreateTaskChanged();
        try
        {
            var created = await source.CreateTaskAsync(workspaceKey, project.Id, request, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_createTaskCts, cts) || !_isCreateTaskOpen)
            {
                return;
            }

            CloseCreateTaskInternal();
            await RefreshNowAsync(refreshBoard: true);
            _taskCardOriginSection = AppSection.Tasks;
            _taskHistory.Clear();
            var reference = FormatReference(created.SeriesNumbers, created.Id, TaskSeriesPrefixes());
            ShowToast(string.Format(T(L10nKeys.TaskCreateCreated), reference));
            await LoadTaskCardAsync(created.Id);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_createTaskCts, cts) || !_isCreateTaskOpen)
            {
                return;
            }

            _createTaskError = string.Format(T(L10nKeys.TaskCreateFailed), exception.Message);
        }
        finally
        {
            if (ReferenceEquals(_createTaskCts, cts))
            {
                _isCreateTaskSubmitting = false;
                _createTaskCts = null;
                cts.Dispose();
                NotifyCreateTaskChanged();
            }
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task OpenTaskAsync(TaskListRow row)
    {
        if (row.TaskId is Guid taskId)
        {
            _taskCardOriginSection = SelectedSection == AppSection.Boards
                ? AppSection.Boards
                : AppSection.Tasks;
            _taskHistory.Clear();
            await LoadTaskCardAsync(taskId);
        }
    }

    [RelayCommand]
    private async Task SelectBoardAsync(Guid boardId)
    {
        if (IsBoardDropInteractionActive ||
            _snapshot?.SelectedProject?.Boards.Any(board => board.Id == boardId) != true)
        {
            return;
        }

        _selectedBoardId = boardId;
        _boardExpandedColumnIds.Clear();
        _boardFetchedAt = default;
        ClearBoardLiveDirtyState();
        ResetBoardFilterState();
        RebuildBoardChoices();
        NotifyBoardChanged();
        await RefreshBoardForCurrentProjectAsync();
    }

    [RelayCommand]
    private async Task RetryBoardAsync()
    {
        await RefreshBoardForCurrentProjectAsync();
    }

    [RelayCommand]
    private async Task ApplyBoardQueryAsync()
    {
        if (!CanApplyBoardQuery)
        {
            return;
        }

        var query = _boardQueryDraft.Trim();
        BoardQueryDraft = query;
        await SetBoardQueryAsync(query);
    }

    [RelayCommand]
    private async Task ClearBoardQueryAsync()
    {
        _boardQueryDraft = string.Empty;
        OnPropertyChanged(nameof(BoardQueryDraft));
        OnPropertyChanged(nameof(HasBoardQueryDraft));
        if (_boardQuery.Length == 0)
        {
            OnPropertyChanged(nameof(CanApplyBoardQuery));
            return;
        }

        await SetBoardQueryAsync(string.Empty);
    }

    private async Task SetBoardQueryAsync(string query)
    {
        if (string.Equals(_boardQuery, query, StringComparison.Ordinal))
        {
            OnPropertyChanged(nameof(CanApplyBoardQuery));
            return;
        }

        _boardQuery = query;
        _boardDirtyTaskIds.Clear();
        _boardPendingScanAll = false;
        _boardPendingFullRefresh = false;
        _boardExpandedColumnIds.Clear();
        _boardFetchedAt = default;
        _isBoardOutsideOpen = false;
        _boardOutsideCount = 0;
        _boardOutsideTasks = [];
        OnPropertyChanged(nameof(HasBoardQuery));
        OnPropertyChanged(nameof(HasBoardOutside));
        OnPropertyChanged(nameof(CanApplyBoardQuery));
        await RefreshBoardForCurrentProjectAsync();
    }

    [RelayCommand]
    private async Task ShowBoardOutsideAsync()
    {
        if (!IsBoardReady ||
            _boardData is null ||
            IsBoardDropInteractionActive ||
            _isBoardMoveInProgress)
        {
            return;
        }

        _isBoardOutsideOpen = true;
        _boardOutsideError = string.Empty;
        await LoadBoardOutsideTasksAsync();
    }

    [RelayCommand]
    private void CloseBoardOutside()
    {
        if (!_isBoardOutsideOpen)
        {
            return;
        }

        _isBoardOutsideOpen = false;
        NotifyBoardChanged();
    }

    private Guid[] BoardTaskTypeIds(TaskerBoardData board)
    {
        if (_boardVocabulary is null)
        {
            return [];
        }

        var setIds = board.StatusSetIds.ToHashSet();
        return _boardVocabulary.TaskTypes
            .Where(type => type.StatusSetId is Guid setId && setIds.Contains(setId))
            .Select(type => type.Id)
            .Distinct()
            .ToArray();
    }

    private async Task UpdateBoardOutsideCountAsync(CancellationToken cancellationToken)
    {
        if (_boardData is not { } board ||
            _boardSource is not { } source ||
            _snapshot is not { WorkspaceKey: { } workspaceKey, SelectedProject: { } project })
        {
            _boardOutsideCount = 0;
            return;
        }

        if (EffectiveBoardQuery is not null)
        {
            _boardOutsideCount = 0;
            return;
        }

        var typeIds = BoardTaskTypeIds(board);
        if (typeIds.Length == 0)
        {
            _boardOutsideCount = 0;
            return;
        }

        try
        {
            var total = await source.GetProjectTaskCountAsync(workspaceKey, project.Id, typeIds, cancellationToken);
            var inColumns = board.Columns.Sum(column =>
                column.TotalCount > 0 ? column.TotalCount : column.Tasks.Count);
            _boardOutsideCount = Math.Max(0, total - inColumns);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            _boardOutsideCount = 0;
        }
    }

    private async Task LoadBoardOutsideTasksAsync()
    {
        _isBoardOutsideLoading = true;
        _boardOutsideTasks = [];
        _boardOutsideError = string.Empty;
        NotifyBoardChanged();
        try
        {
            if (_boardData is not { } board ||
                _boardSource is not { } source ||
                _snapshot is not
                {
                    WorkspaceKey: { } workspaceKey,
                    SelectedProject: { } project,
                    TaskList: { } taskList,
                })
            {
                return;
            }

            var typeIds = BoardTaskTypeIds(board);
            var inColumns = new HashSet<Guid>();
            foreach (var column in board.Columns)
            {
                var offset = 0;
                while (true)
                {
                    var page = await source.GetBoardColumnTasksAsync(
                        workspaceKey,
                        project.Id,
                        board.Id,
                        column.Id,
                        null,
                        offset,
                        BoardColumnLoadMorePageSize,
                        CancellationToken.None);
                    foreach (var task in page.Tasks)
                    {
                        inColumns.Add(task.Id);
                    }

                    offset += page.Tasks.Count;
                    if (page.Tasks.Count == 0 || offset >= page.TotalCount)
                    {
                        break;
                    }
                }
            }

            var outside = new List<TaskerTaskSummary>();
            if (typeIds.Length > 0)
            {
                var offset = 0;
                while (true)
                {
                    var page = await source.GetProjectTasksByTypesAsync(
                        workspaceKey,
                        project.Id,
                        typeIds,
                        offset,
                        BoardColumnLoadMorePageSize,
                        CancellationToken.None);
                    outside.AddRange(page.Tasks.Where(task => !inColumns.Contains(task.Id)));
                    offset += page.Tasks.Count;
                    if (page.Tasks.Count == 0 || offset >= page.TotalCount)
                    {
                        break;
                    }
                }
            }

            var statusNames = taskList.Statuses.ToDictionary(status => status.Id, status => status.Name);
            var prefixes = taskList.Series.ToDictionary(series => series.Id, series => series.Prefix);
            _boardOutsideTasks = outside
                .Select(task => new BoardOutsideTaskItem(
                    task.Id,
                    FormatReference(task.SeriesNumbers, task.Id, prefixes),
                    task.Title,
                    statusNames.TryGetValue(task.StatusId, out var statusName) ? statusName : string.Empty,
                    OpenBoardTaskCommand))
                .ToArray();
        }
        catch (Exception exception)
        {
            _boardOutsideError = string.Format(T(L10nKeys.BoardLoadFailed), exception.Message);
        }
        finally
        {
            _isBoardOutsideLoading = false;
            NotifyBoardChanged();
        }
    }

    [RelayCommand]
    private void OpenBoardEditor()
    {
        if (!IsBoardReady ||
            _boardData is not { } data ||
            _isBoardEditorBusy ||
            _snapshot?.TaskList is not { })
        {
            return;
        }

        _isBoardEditorOpen = true;
        _isBoardEditorNew = false;
        _boardEditorBoardId = data.Id;
        _boardEditorVersion = data.Version;
        _boardEditorName = data.Name;
        _boardEditorError = string.Empty;
        _isBoardDeleteConfirmOpen = false;
        _boardEditorSets = BuildBoardEditorSets(data.StatusSetIds);
        var selectedSetIds = _boardEditorSets.Where(option => option.IsSelected).Select(option => option.Id).ToArray();
        var (allowedStatuses, selectedSets) = BoardEditorCatalog(selectedSetIds);
        _boardEditorColumns = data.Columns
            .Select(column => CreateBoardEditorColumn(
                column.Id,
                column.Name,
                column.Query ?? string.Empty,
                column.StatusIds,
                column.DropStatuses?.ToDictionary(
                    drop => drop.StatusSetId,
                    drop => drop.StatusId) ?? new Dictionary<Guid, Guid>(),
                allowedStatuses,
                selectedSets))
            .ToList();
        RefreshBoardEditorColumnAvailability();
        NotifyBoardChanged();
    }

    [RelayCommand]
    private void OpenNewBoardEditor()
    {
        if (_isBoardEditorBusy || !IsBoardScreenVisible || _snapshot?.TaskList is not { } taskList)
        {
            return;
        }

        _isBoardEditorOpen = true;
        _isBoardEditorNew = true;
        _boardEditorBoardId = null;
        _boardEditorVersion = string.Empty;
        _boardEditorName = string.Empty;
        _boardEditorError = string.Empty;
        _isBoardDeleteConfirmOpen = false;
        var firstSet = taskList.StatusSets.FirstOrDefault();
        _boardEditorSets = firstSet is null ? [] : BuildBoardEditorSets([firstSet.Id]);
        if (firstSet is null)
        {
            _boardEditorColumns = [];
        }
        else
        {
            var (allowedStatuses, selectedSets) = BoardEditorCatalog([firstSet.Id]);
            _boardEditorColumns = allowedStatuses
                .Where(status => status.SetIds.Contains(firstSet.Id))
                .Select(status => CreateBoardEditorColumn(
                    null,
                    status.Name,
                    string.Empty,
                    [status.Id],
                    new Dictionary<Guid, Guid>(),
                    allowedStatuses,
                    selectedSets))
                .ToList();
        }

        RefreshBoardEditorColumnAvailability();
        NotifyBoardChanged();
    }

    [RelayCommand]
    private void CloseBoardEditor()
    {
        if (_isBoardEditorBusy)
        {
            return;
        }

        CloseBoardEditorCore();
        NotifyBoardChanged();
    }

    [RelayCommand]
    private void AddBoardEditorColumn()
    {
        if (!CanEditBoardEditor)
        {
            return;
        }

        var selectedIds = _boardEditorSets.Where(option => option.IsSelected).Select(option => option.Id).ToArray();
        var (statuses, sets) = BoardEditorCatalog(selectedIds);
        _boardEditorColumns.Add(CreateBoardEditorColumn(
            null,
            T(L10nKeys.BoardNewColumn),
            string.Empty,
            [],
            new Dictionary<Guid, Guid>(),
            statuses,
            sets));
        RefreshBoardEditorColumnAvailability();
        ClearBoardEditorError();
        OnPropertyChanged(nameof(BoardEditorColumns));
        OnPropertyChanged(nameof(HasBoardEditorColumns));
    }

    [RelayCommand]
    private void RemoveBoardEditorColumn(BoardEditorColumnItem? column)
    {
        if (!CanEditBoardEditor || column is null || !_boardEditorColumns.Remove(column))
        {
            return;
        }

        RefreshBoardEditorColumnAvailability();
        ClearBoardEditorError();
        OnPropertyChanged(nameof(BoardEditorColumns));
        OnPropertyChanged(nameof(HasBoardEditorColumns));
    }

    [RelayCommand]
    private void MoveBoardEditorColumnUp(BoardEditorColumnItem? column)
    {
        if (!CanEditBoardEditor || column is null)
        {
            return;
        }

        var index = _boardEditorColumns.IndexOf(column);
        if (index <= 0)
        {
            return;
        }

        _boardEditorColumns.RemoveAt(index);
        _boardEditorColumns.Insert(index - 1, column);
        RefreshBoardEditorColumnAvailability();
        OnPropertyChanged(nameof(BoardEditorColumns));
    }

    [RelayCommand]
    private void MoveBoardEditorColumnDown(BoardEditorColumnItem? column)
    {
        if (!CanEditBoardEditor || column is null)
        {
            return;
        }

        var index = _boardEditorColumns.IndexOf(column);
        if (index < 0 || index >= _boardEditorColumns.Count - 1)
        {
            return;
        }

        _boardEditorColumns.RemoveAt(index);
        _boardEditorColumns.Insert(index + 1, column);
        RefreshBoardEditorColumnAvailability();
        OnPropertyChanged(nameof(BoardEditorColumns));
    }

    [RelayCommand]
    private void RequestDeleteBoard()
    {
        if (!CanDeleteBoardEditor)
        {
            return;
        }

        _isBoardDeleteConfirmOpen = true;
        NotifyBoardChanged();
    }

    [RelayCommand]
    private void CancelDeleteBoard()
    {
        if (!_isBoardDeleteConfirmOpen || _isBoardEditorBusy)
        {
            return;
        }

        _isBoardDeleteConfirmOpen = false;
        NotifyBoardChanged();
    }

    [RelayCommand]
    private async Task SaveBoardEditorAsync()
    {
        if (!CanSaveBoardEditor || _boardSource is not { } source ||
            _snapshot is not { WorkspaceKey: { } workspaceKey, SelectedProject: { } project })
        {
            return;
        }

        var validation = ValidateBoardEditor();
        if (validation is not null)
        {
            _boardEditorError = validation;
            NotifyBoardChanged();
            return;
        }

        var draft = new TaskerBoardDraft(
            _boardEditorName.Trim(),
            _boardEditorSets.Where(option => option.IsSelected).Select(option => option.Id).ToArray(),
            _boardEditorColumns
                .Select(column => new TaskerBoardColumnDraft(
                    column.ServerId,
                    column.Name.Trim(),
                    column.SelectedStatusIds,
                    column.SelectedDropStatuses,
                    string.IsNullOrWhiteSpace(column.Query) ? null : column.Query.Trim()))
                .ToArray());
        var isNew = _isBoardEditorNew;
        var boardId = _boardEditorBoardId;
        var version = _boardEditorVersion;
        _isBoardEditorBusy = true;
        _boardEditorError = string.Empty;
        NotifyBoardChanged();
        try
        {
            if (isNew)
            {
                var created = await source.CreateBoardAsync(workspaceKey, project.Id, draft, CancellationToken.None);
                CloseBoardEditorCore();
                ResetBoardFilterState();
                ResetBoardCacheForNewSelection();
                _selectedBoardId = created.Id;
                await RefreshNowAsync(refreshBoard: true);
                if (_selectedBoardId != created.Id &&
                    _snapshot?.SelectedProject?.Boards.Any(board => board.Id == created.Id) == true)
                {
                    _selectedBoardId = created.Id;
                    RebuildBoardChoices();
                    await RefreshBoardForCurrentProjectAsync();
                }

                _boardMoveMessage = string.Format(T(L10nKeys.BoardCreated), created.Name);
                _isBoardMoveError = false;
            }
            else if (boardId is Guid id)
            {
                await source.UpdateBoardAsync(workspaceKey, project.Id, id, draft, version, CancellationToken.None);
                CloseBoardEditorCore();
                await RefreshNowAsync(refreshBoard: true, keepBoardVisible: true);
                _boardMoveMessage = T(L10nKeys.BoardSaved);
                _isBoardMoveError = false;
            }
        }
        catch (TaskerApiException exception) when (IsTaskConflict(exception))
        {
            _boardEditorError = T(L10nKeys.BoardModified);
            if (!isNew && boardId is Guid conflictId)
            {
                try
                {
                    var info = await source.GetBoardInfoAsync(workspaceKey, project.Id, conflictId, CancellationToken.None);
                    if (info is not null)
                    {
                        _boardEditorVersion = info.Version;
                    }
                }
                catch (Exception)
                {
                }
            }
        }
        catch (Exception exception)
        {
            _boardEditorError = string.Format(T(L10nKeys.BoardSaveFailed), exception.Message);
        }
        finally
        {
            _isBoardEditorBusy = false;
            NotifyBoardChanged();
        }
    }

    [RelayCommand]
    private async Task ConfirmDeleteBoardAsync()
    {
        if (!_isBoardDeleteConfirmOpen ||
            _isBoardEditorBusy ||
            _isBoardEditorNew ||
            _boardEditorBoardId is not Guid boardId ||
            _boardSource is not { } source ||
            _snapshot is not { WorkspaceKey: { } workspaceKey, SelectedProject: { } project })
        {
            return;
        }

        var name = _boardEditorName;
        var version = _boardEditorVersion;
        _isBoardEditorBusy = true;
        _boardEditorError = string.Empty;
        NotifyBoardChanged();
        try
        {
            await source.DeleteBoardAsync(workspaceKey, project.Id, boardId, version, CancellationToken.None);
            CloseBoardEditorCore();
            ResetBoardFilterState();
            ResetBoardCacheForNewSelection();
            _selectedBoardId = null;
            await RefreshNowAsync(refreshBoard: true);
            _boardMoveMessage = string.Format(T(L10nKeys.BoardDeleted), name);
            _isBoardMoveError = false;
        }
        catch (TaskerApiException exception) when (IsTaskConflict(exception))
        {
            _boardEditorError = T(L10nKeys.BoardModified);
            try
            {
                var info = await source.GetBoardInfoAsync(workspaceKey, project.Id, boardId, CancellationToken.None);
                if (info is not null)
                {
                    _boardEditorVersion = info.Version;
                }
            }
            catch (Exception)
            {
            }
        }
        catch (Exception exception)
        {
            _boardEditorError = string.Format(T(L10nKeys.BoardDeleteFailed), exception.Message);
        }
        finally
        {
            _isBoardEditorBusy = false;
            NotifyBoardChanged();
        }
    }

    private string? ValidateBoardEditor()
    {
        if (string.IsNullOrWhiteSpace(_boardEditorName))
        {
            return T(L10nKeys.BoardNameRequired);
        }

        if (!_boardEditorSets.Any(option => option.IsSelected))
        {
            return T(L10nKeys.BoardSetRequired);
        }

        if (_boardEditorColumns.Count == 0)
        {
            return T(L10nKeys.BoardColumnRequired);
        }

        if (_boardEditorColumns.Any(column => string.IsNullOrWhiteSpace(column.Name)))
        {
            return T(L10nKeys.BoardColumnNameRequired);
        }

        return null;
    }

    private IReadOnlyList<BoardEditorSetOption> BuildBoardEditorSets(IReadOnlyCollection<Guid> selectedSetIds)
    {
        var taskList = _snapshot?.TaskList;
        if (taskList is null)
        {
            return [];
        }

        return taskList.StatusSets
            .Select(set => new BoardEditorSetOption(
                set.Id,
                set.Name,
                selectedSetIds.Contains(set.Id),
                OnBoardEditorSetToggled))
            .ToArray();
    }

    private (IReadOnlyList<BoardEditorStatusInfo> Statuses, IReadOnlyList<BoardEditorSetInfo> Sets)
        BoardEditorCatalog(IReadOnlyCollection<Guid> selectedSetIds)
    {
        var taskList = _snapshot?.TaskList;
        if (taskList is null)
        {
            return ([], []);
        }

        var selected = selectedSetIds.ToHashSet();
        var sets = new List<BoardEditorSetInfo>();
        foreach (var set in taskList.StatusSets.Where(set => selected.Contains(set.Id)))
        {
            sets.Add(new BoardEditorSetInfo(set.Id, set.Name));
        }

        var statusSetsById = new Dictionary<Guid, List<Guid>>();
        foreach (var set in taskList.StatusSets)
        {
            foreach (var statusId in set.StatusIds)
            {
                if (!statusSetsById.TryGetValue(statusId, out var list))
                {
                    list = [];
                    statusSetsById[statusId] = list;
                }

                list.Add(set.Id);
            }
        }

        var statuses = new List<BoardEditorStatusInfo>();
        foreach (var status in taskList.Statuses)
        {
            if (statusSetsById.TryGetValue(status.Id, out var statusSets) &&
                statusSets.Any(setId => selected.Contains(setId)))
            {
                statuses.Add(new BoardEditorStatusInfo(
                    status.Id,
                    status.Name,
                    status.Color,
                    statusSets.Where(setId => selected.Contains(setId)).ToArray()));
            }
        }

        return (statuses, sets);
    }

    private BoardEditorColumnItem CreateBoardEditorColumn(
        Guid? serverId,
        string name,
        string query,
        IReadOnlyList<Guid> statusIds,
        IReadOnlyDictionary<Guid, Guid> dropStatuses,
        IReadOnlyList<BoardEditorStatusInfo> allowedStatuses,
        IReadOnlyList<BoardEditorSetInfo> selectedSets)
    {
        var column = new BoardEditorColumnItem(
            serverId,
            name,
            query,
            statusIds,
            dropStatuses,
            MoveBoardEditorColumnUpCommand,
            MoveBoardEditorColumnDownCommand,
            RemoveBoardEditorColumnCommand,
            OnBoardEditorColumnChanged)
        {
            NameLabel = T(L10nKeys.BoardColumnName),
            QueryLabel = T(L10nKeys.BoardQuery),
            QueryHint = T(L10nKeys.BoardQueryHint),
            StatusesLabel = T(L10nKeys.BoardColumnStatuses),
            NoStatusesLabel = T(L10nKeys.BoardNoStatuses),
            DropLabel = T(L10nKeys.BoardDrop),
            MoveUpHelp = T(L10nKeys.BoardColumnMoveUp),
            MoveDownHelp = T(L10nKeys.BoardColumnMoveDown),
            RemoveHelp = T(L10nKeys.BoardColumnRemove),
        };
        column.ApplyCatalog(allowedStatuses, selectedSets, BoardEditorAutoLabel);
        return column;
    }

    private void OnBoardEditorSetToggled(Guid setId, bool selected)
    {
        if (!_isBoardEditorOpen || _isBoardEditorBusy)
        {
            return;
        }

        var selectedIds = _boardEditorSets.Where(option => option.IsSelected).Select(option => option.Id).ToArray();
        var (statuses, sets) = BoardEditorCatalog(selectedIds);
        foreach (var column in _boardEditorColumns)
        {
            column.ApplyCatalog(statuses, sets, BoardEditorAutoLabel);
        }

        ClearBoardEditorError();
    }

    private void OnBoardEditorColumnChanged()
    {
        ClearBoardEditorError();
    }

    private void ClearBoardEditorError()
    {
        if (_boardEditorError.Length == 0)
        {
            return;
        }

        _boardEditorError = string.Empty;
        OnPropertyChanged(nameof(BoardEditorError));
        OnPropertyChanged(nameof(HasBoardEditorError));
    }

    private void RefreshBoardEditorColumnAvailability()
    {
        for (var index = 0; index < _boardEditorColumns.Count; index++)
        {
            _boardEditorColumns[index].CanMoveUp = index > 0;
            _boardEditorColumns[index].CanMoveDown = index < _boardEditorColumns.Count - 1;
        }
    }

    private void CloseBoardEditorCore()
    {
        _isBoardEditorOpen = false;
        _isBoardEditorNew = false;
        _boardEditorBoardId = null;
        _boardEditorVersion = string.Empty;
        _boardEditorName = string.Empty;
        _boardEditorError = string.Empty;
        _isBoardDeleteConfirmOpen = false;
        _boardEditorSets = [];
        _boardEditorColumns = [];
    }

    private void ResetBoardFilterState()
    {
        _boardQuery = string.Empty;
        _boardQueryDraft = string.Empty;
        _isBoardOutsideOpen = false;
        _boardOutsideCount = 0;
        _boardOutsideTasks = [];
        _boardOutsideError = string.Empty;
        OnPropertyChanged(nameof(BoardQueryDraft));
        OnPropertyChanged(nameof(HasBoardQueryDraft));
        OnPropertyChanged(nameof(HasBoardQuery));
        OnPropertyChanged(nameof(CanApplyBoardQuery));
    }

    private void ResetBoardCacheForNewSelection()
    {
        _boardDirtyTaskIds.Clear();
        _boardPendingScanAll = false;
        _boardPendingFullRefresh = false;
        _boardExpandedColumnIds.Clear();
        _boardFetchedAt = default;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task OpenBoardTaskAsync(Guid taskId)
    {
        if (taskId == Guid.Empty)
        {
            return;
        }

        _taskCardOriginSection = AppSection.Boards;
        _taskHistory.Clear();
        await LoadTaskCardAsync(taskId);
    }

    public bool TryResolveBoardDropStatus(Guid taskId, Guid columnId, out Guid statusId)
    {
        statusId = default;
        if (FindBoardCard(taskId) is not { } location)
        {
            return false;
        }

        var column = _boardColumns.FirstOrDefault(candidate => candidate.Id == columnId);
        return column is not null &&
            TryResolveBoardDropStatus(location.Card, column, _boardData, out statusId);
    }

    private static bool TryResolveBoardDropStatus(
        BoardCardItem card,
        BoardColumnItem column,
        TaskerBoardData? boardData,
        out Guid statusId)
    {
        statusId = default;
        var rules = column.DropStatuses;
        if (card.StatusSetId is Guid statusSetId)
        {
            var rule = rules.FirstOrDefault(candidate => candidate.StatusSetId == statusSetId);
            if (rule is not null)
            {
                statusId = rule.StatusId;
                return true;
            }

            if (rules.Count > 0)
            {
                return false;
            }
        }
        else if (rules.Count > 0)
        {
            if (rules.Count == 1)
            {
                statusId = rules[0].StatusId;
                return true;
            }

            if (boardData is { StatusSetIds.Count: 1 })
            {
                var rule = rules.FirstOrDefault(candidate =>
                    candidate.StatusSetId == boardData.StatusSetIds[0]);
                if (rule is not null)
                {
                    statusId = rule.StatusId;
                    return true;
                }
            }

            return false;
        }

        // Older/simplified data may omit drop rules; a single-status column is unambiguous.
        if (rules.Count == 0 && column.StatusIds.Count == 1)
        {
            statusId = column.StatusIds[0];
            return true;
        }

        return false;
    }

    public bool CanDropBoardCard(Guid taskId, Guid columnId)
    {
        if (_isBoardMoveInProgress || FindBoardCard(taskId) is not { } location)
        {
            return false;
        }

        return location.Column.Id != columnId && TryResolveBoardDropStatus(taskId, columnId, out _);
    }

    [RelayCommand(CanExecute = nameof(CanMoveBoardCard))]
    private async Task MoveBoardCardAsync(BoardMoveTargetItem? target)
    {
        if (target is null || !target.IsEnabled || target.TaskId == Guid.Empty ||
            target.ColumnId == Guid.Empty)
        {
            return;
        }

        await DropBoardCardAsync(target.TaskId, target.ColumnId, restoreFocus: true);
    }

    private bool CanMoveBoardCard(BoardMoveTargetItem? target)
    {
        return target is { IsEnabled: true, ColumnId: var columnId } &&
            columnId != Guid.Empty &&
            !_isBoardMoveInProgress &&
            CanDropBoardCard(target.TaskId, columnId);
    }

    public void BeginBoardDrag(Guid taskId)
    {
        if (_isBoardMoveInProgress || FindBoardCard(taskId) is not { } location)
        {
            return;
        }

        if (_draggingBoardTaskId is Guid previous && previous != taskId &&
            FindBoardCard(previous) is { } previousLocation)
        {
            previousLocation.Card.IsDragging = false;
        }

        _draggingBoardTaskId = taskId;
        location.Card.IsDragging = true;
        foreach (var column in _boardColumns)
        {
            column.IsDropTarget = false;
        }

        _boardMoveMessage = string.Empty;
        _isBoardMoveError = false;
        NotifyBoardChanged();
    }

    public void UpdateBoardDropTarget(Guid? columnId)
    {
        if (_draggingBoardTaskId is not Guid taskId)
        {
            return;
        }

        Guid? target = null;
        if (columnId is Guid candidate && CanDropBoardCard(taskId, candidate))
        {
            target = candidate;
        }

        foreach (var column in _boardColumns)
        {
            column.IsDropTarget = column.Id == target;
        }
    }

    public void CancelBoardDrag()
    {
        if (_draggingBoardTaskId is null)
        {
            return;
        }

        ClearBoardDragState();
        NotifyBoardChanged();
        ResumeDeferredLiveRefresh();
    }

    public async Task DropBoardCardAsync(Guid taskId, Guid columnId, bool restoreFocus = false)
    {
        var moveAttempted = false;
        if (_isBoardMoveInProgress)
        {
            ClearBoardDragState();
            NotifyBoardChanged();
            ResumeDeferredLiveRefresh();
            return;
        }

        ClearBoardDragState();
        if (FindBoardCard(taskId) is not { } location)
        {
            NotifyBoardChanged();
            ResumeDeferredLiveRefresh();
            return;
        }

        var reference = location.Card.Reference;
        if (location.Column.Id == columnId)
        {
            NotifyBoardChanged();
            ResumeDeferredLiveRefresh();
            return;
        }

        if (_boardColumns.FirstOrDefault(column => column.Id == columnId) is null ||
            !TryResolveBoardDropStatus(taskId, columnId, out _))
        {
            _boardMoveMessage = string.Format(
                T(L10nKeys.BoardMoveFailed),
                reference,
                T(L10nKeys.BoardDropNoRule));
            _isBoardMoveError = true;
            NotifyBoardChanged();
            ResumeDeferredLiveRefresh();
            return;
        }

        var snapshot = _snapshot;
        if (snapshot?.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject is not { } project ||
            _boardSource is not { } boardSource ||
            _boardData is not { } boardData ||
            _selectedBoardId is not Guid boardId)
        {
            _boardMoveMessage = string.Format(
                T(L10nKeys.BoardMoveFailed),
                reference,
                T(L10nKeys.BoardMissing));
            _isBoardMoveError = true;
            NotifyBoardChanged();
            ResumeDeferredLiveRefresh();
            return;
        }

        _isBoardMoveInProgress = true;
        moveAttempted = true;
        location.Card.IsMoving = true;
        _boardMoveMessage = string.Empty;
        _isBoardMoveError = false;
        UpdateBoardMoveAvailability();
        NotifyBoardChanged();
        try
        {
            var version = string.IsNullOrEmpty(location.Card.Version) ? null : location.Card.Version;
            var moved = await boardSource.MoveTaskToBoardColumnAsync(
                workspaceKey,
                project.Id,
                boardId,
                columnId,
                taskId,
                version,
                CancellationToken.None);
            if (!ReferenceEquals(_boardData, boardData) ||
                _selectedBoardId != boardId ||
                _snapshot?.WorkspaceKey != workspaceKey ||
                _snapshot?.SelectedProject?.Id != project.Id)
            {
                return;
            }

            location.Card.IsMoving = false;
            ApplyBoardMoveLocally(taskId, columnId, moved.StatusId, moved.Version);
            var statusName = _snapshot?.TaskList?.Statuses
                .FirstOrDefault(status => status.Id == moved.StatusId)?.Name ?? string.Empty;
            _boardMoveMessage = string.Format(T(L10nKeys.BoardMoved), reference, statusName);
            _isBoardMoveError = false;
            _isBoardMoveInProgress = false;
            UpdateBoardMoveAvailability();
            NotifyBoardChanged();
            await RefreshNowAsync(refreshBoard: true, keepBoardVisible: true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (!ReferenceEquals(_boardData, boardData))
            {
                return;
            }

            location.Card.IsMoving = false;
            _isBoardMoveInProgress = false;
            _boardMoveMessage = string.Format(T(L10nKeys.BoardMoveFailed), reference, exception.Message);
            _isBoardMoveError = true;
            UpdateBoardMoveAvailability();
            NotifyBoardChanged();
            if (exception is TaskerApiException apiException && IsTaskConflict(apiException))
            {
                await RefreshNowAsync(refreshBoard: true, keepBoardVisible: true);
            }
        }
        finally
        {
            if (ReferenceEquals(_boardData, boardData))
            {
                location.Card.IsMoving = false;
                _isBoardMoveInProgress = false;
                _draggingBoardTaskId = null;
                UpdateBoardMoveAvailability();
                NotifyBoardChanged();
            }

            if (restoreFocus && moveAttempted && IsBoardReady)
            {
                BoardCardFocusRequested?.Invoke(taskId);
            }

            ResumeDeferredLiveRefresh();
        }
    }

    [RelayCommand]
    private async Task RetryTaskAsync()
    {
        if (_selectedTaskId is Guid taskId)
        {
            await LoadTaskCardAsync(taskId);
        }
    }

    [RelayCommand]
    private async Task CloseTaskAsync()
    {
        if (_taskHistory.Count > 0 && IsTaskCardOpen)
        {
            var previous = _taskHistory[^1];
            _taskHistory.RemoveAt(_taskHistory.Count - 1);
            await LoadTaskCardAsync(previous);
            return;
        }

        CloseTaskInternal();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task OpenTaskReferenceAsync(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference) ||
            _selectedTask is not { } current ||
            _snapshot?.WorkspaceKey is not { } workspaceKey ||
            _snapshot.SelectedProject?.Id is not { } projectId ||
            _taskDetailSource is not { } detailSource)
        {
            return;
        }

        var currentId = current.Id;
        try
        {
            var target = await detailSource.ResolveTaskReferenceAsync(
                workspaceKey,
                projectId,
                reference.Trim());
            if (_selectedTaskId != currentId || target is null || target.Id == currentId)
            {
                return;
            }

            _taskHistory.Add(currentId);
            await LoadTaskCardAsync(target.Id);
        }
        catch (Exception exception)
        {
            if (_selectedTaskId == currentId)
            {
                _taskCardActionMessage = string.Format(T(L10nKeys.TaskDetailLoadFailed), exception.Message);
                NotifyTaskCardChanged();
            }
        }
    }

    [RelayCommand]
    private void OpenExternalLink(string? url)
    {
        if (!ExternalLinkPolicy.TryCreateAllowedUri(url, out var uri))
        {
            return;
        }

        try
        {
            _externalLinkOpener.Open(uri);
            if (_taskCardActionMessage.Length > 0)
            {
                _taskCardActionMessage = string.Empty;
                NotifyTaskCardChanged();
            }
        }
        catch (Exception exception)
        {
            _taskCardActionMessage = string.Format(T(L10nKeys.TaskDetailOpenLinkFailed), exception.Message);
            NotifyTaskCardChanged();
        }
    }

    [RelayCommand]
    private async Task ChangeTaskStatusAsync(TaskStatusOption? option)
    {
        if (option is null || option.IsCurrent || IsTaskCardMutating)
        {
            return;
        }

        var details = _selectedTask;
        var snapshot = _snapshot;
        if (details is null ||
            snapshot?.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject?.Id is not { } projectId)
        {
            return;
        }

        var taskId = details.Id;
        _isTaskStatusUpdating = true;
        _taskCardActionMessage = string.Empty;
        NotifyTaskCardChanged();
        try
        {
            if (_taskDetailSource is null)
            {
                _taskCardActionMessage = string.Format(
                    T(L10nKeys.TaskDetailFailed),
                    "Task details are not available");
                return;
            }

            var updated = await _taskDetailSource.UpdateTaskStatusAsync(
                workspaceKey,
                projectId,
                taskId,
                option.Id,
                details.Version);
            if (_selectedTaskId != taskId)
            {
                return;
            }

            PopulateTaskCard(updated);
            await RefreshNowAsync(refreshBoard: true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (TaskerApiException exception) when (
            exception.Code == "entity.modified" || exception.StatusCode == 409)
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            await LoadTaskCardAsync(taskId);
            if (_selectedTaskId == taskId)
            {
                _taskCardActionMessage = T(L10nKeys.TaskDetailConflictTitle);
                NotifyTaskCardChanged();
            }
        }
        catch (Exception exception)
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            _taskCardActionMessage = string.Format(T(L10nKeys.TaskDetailFailed), exception.Message);
        }
        finally
        {
            if (_selectedTaskId == taskId)
            {
                _isTaskStatusUpdating = false;
                NotifyTaskCardChanged();
            }
        }
    }

    [RelayCommand]
    private void BeginEditTask()
    {
        if (!CanBeginEditingTask || _selectedTask is not { } details)
        {
            return;
        }

        _taskDescriptionDraft = details.Description ?? string.Empty;
        _isEditingTaskCard = true;
        _taskCardActionMessage = string.Empty;
        OnPropertyChanged(nameof(TaskTitleDraft));
        OnPropertyChanged(nameof(TaskDescriptionDraft));
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private void CancelEditTask()
    {
        if (!_isEditingTaskCard || _isTaskContentSaving)
        {
            return;
        }

        _isEditingTaskCard = false;
        _taskTitleDraft = _selectedTask?.Title ?? string.Empty;
        _taskDescriptionDraft = _selectedTask?.Description ?? string.Empty;
        _taskCardActionMessage = string.Empty;
        OnPropertyChanged(nameof(TaskTitleDraft));
        OnPropertyChanged(nameof(TaskDescriptionDraft));
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private async Task CommitTaskTitleAsync()
    {
        if (!IsTaskCardReady || _isTaskContentSaving || _selectedTask is not { } details)
        {
            return;
        }

        var title = TaskTitleDraft.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            TaskTitleDraft = details.Title;
            return;
        }

        if (title == details.Title)
        {
            return;
        }

        await PersistTaskContentAsync(title, details.Description ?? string.Empty);
    }

    [RelayCommand]
    private async Task CommitTaskDescriptionAsync()
    {
        if (!_isEditingTaskCard || _isTaskContentSaving || _selectedTask is not { } details)
        {
            return;
        }

        var description = TaskDescriptionDraft ?? string.Empty;
        if (description == (details.Description ?? string.Empty))
        {
            _isEditingTaskCard = false;
            NotifyTaskCardChanged();
            return;
        }

        await PersistTaskContentAsync(details.Title, description, finishDescriptionEditing: true);
    }

    private async Task PersistTaskContentAsync(
        string title,
        string description,
        bool finishDescriptionEditing = false)
    {
        var details = _selectedTask;
        var snapshot = _snapshot;
        if (details is null ||
            snapshot?.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject?.Id is not { } projectId)
        {
            return;
        }

        var taskId = details.Id;
        _isTaskContentSaving = true;
        _taskCardActionMessage = string.Empty;
        NotifyTaskCardChanged();
        try
        {
            if (_taskDetailSource is null)
            {
                _taskCardActionMessage = string.Format(
                    T(L10nKeys.TaskDetailFailed),
                    "Task details are not available");
                return;
            }

            var updated = await _taskDetailSource.UpdateTaskContentAsync(
                workspaceKey,
                projectId,
                taskId,
                title,
                description,
                details.Version);
            if (_selectedTaskId != taskId)
            {
                return;
            }

            PopulateTaskCard(updated);
            if (finishDescriptionEditing)
            {
                _isEditingTaskCard = false;
            }

            await RefreshNowAsync(refreshBoard: true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (TaskerApiException exception) when (
            exception.Code == "entity.modified" || exception.StatusCode == 409)
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            await LoadTaskCardAsync(taskId);
            if (_selectedTaskId == taskId)
            {
                _taskCardActionMessage = T(L10nKeys.TaskDetailConflictTitle);
            }
        }
        catch (Exception exception)
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            _taskCardActionMessage = string.Format(T(L10nKeys.TaskDetailFailed), exception.Message);
        }
        finally
        {
            if (_selectedTaskId == taskId)
            {
                _isTaskContentSaving = false;
                NotifyTaskCardChanged();
            }
        }
    }

    [RelayCommand]
    private async Task SaveTaskContentAsync()
    {
        if (!_isEditingTaskCard || _isTaskContentSaving || _selectedTask is not { } details)
        {
            return;
        }

        var title = TaskTitleDraft.Trim();
        var description = TaskDescriptionDraft ?? string.Empty;
        if (string.IsNullOrWhiteSpace(title))
        {
            _taskCardActionMessage = T(L10nKeys.TaskCreateTitleRequired);
            NotifyTaskCardChanged();
            return;
        }

        if (title == details.Title && description == (details.Description ?? string.Empty))
        {
            CancelEditTask();
            return;
        }

        var snapshot = _snapshot;
        if (snapshot?.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject?.Id is not { } projectId)
        {
            return;
        }

        var taskId = details.Id;
        _isTaskContentSaving = true;
        _taskCardActionMessage = string.Empty;
        NotifyTaskCardChanged();
        try
        {
            if (_taskDetailSource is null)
            {
                _taskCardActionMessage = string.Format(
                    T(L10nKeys.TaskDetailFailed),
                    "Task details are not available");
                return;
            }

            var updated = await _taskDetailSource.UpdateTaskContentAsync(
                workspaceKey,
                projectId,
                taskId,
                title,
                description,
                details.Version);
            if (_selectedTaskId != taskId)
            {
                return;
            }

            PopulateTaskCard(updated);
            _isEditingTaskCard = false;
            _taskTitleDraft = string.Empty;
            _taskDescriptionDraft = string.Empty;
            await RefreshNowAsync(refreshBoard: true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (TaskerApiException exception) when (
            exception.Code == "entity.modified" || exception.StatusCode == 409)
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            await LoadTaskCardAsync(taskId);
            if (_selectedTaskId == taskId)
            {
                _taskCardActionMessage = T(L10nKeys.TaskDetailConflictTitle);
            }
        }
        catch (Exception exception)
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            _taskCardActionMessage = string.Format(T(L10nKeys.TaskDetailFailed), exception.Message);
        }
        finally
        {
            if (_selectedTaskId == taskId)
            {
                _isTaskContentSaving = false;
                NotifyTaskCardChanged();
            }
        }
    }

    [RelayCommand]
    private async Task SendNewCommentAsync()
    {
        if (!IsTaskCardReady || _isCommentMutating)
        {
            return;
        }

        var body = NewCommentDraft.Trim();
        if (body.Length == 0)
        {
            _taskCardActionMessage = string.Format(
                T(L10nKeys.ErrorValidationRequired),
                T(L10nKeys.ErrorLabelCommentBody));
            NotifyTaskCardChanged();
            return;
        }

        await MutateCommentsAsync(
            (source, workspaceKey, projectId, taskId, token) =>
                source.AddTaskCommentAsync(workspaceKey, projectId, taskId, body, parentId: null, token),
            () =>
            {
                _newCommentDraft = string.Empty;
                _commentDrafts.Remove(NewCommentSlot);
                OnPropertyChanged(nameof(NewCommentDraft));
            });
    }

    [RelayCommand]
    private void BeginCommentReply(TaskCardCommentItem? item)
    {
        if (item is null || item.IsDeleted || !IsTaskCardReady || _isCommentMutating)
        {
            return;
        }

        var model = _taskCommentModels.FirstOrDefault(comment => comment.Id == item.Id);
        if (model is null || model.Deleted)
        {
            return;
        }

        SaveReplyDraft();
        SaveEditDraft();
        _commentEditTargetId = null;
        _commentEditDraft = string.Empty;
        _commentDeleteTargetId = null;
        _commentReplyTargetId = model.Id;
        _commentReplyDraft = _commentDrafts.TryGetValue(ReplyCommentSlot(model.Id), out var draft)
            ? draft
            : string.Empty;
        _taskCardActionMessage = string.Empty;
        RebuildCommentItems();
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private void CancelCommentReply()
    {
        if (_isCommentMutating)
        {
            return;
        }

        SaveReplyDraft();
        _commentReplyTargetId = null;
        _commentReplyDraft = string.Empty;
        RebuildCommentItems();
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private async Task SendCommentReplyAsync()
    {
        if (!IsTaskCardReady || _isCommentMutating)
        {
            return;
        }

        var body = CommentReplyDraft.Trim();
        if (body.Length == 0)
        {
            _taskCardActionMessage = string.Format(
                T(L10nKeys.ErrorValidationRequired),
                T(L10nKeys.ErrorLabelCommentBody));
            NotifyTaskCardChanged();
            return;
        }

        if (_commentReplyTargetId is not Guid parentId ||
            !_taskCommentModels.Any(comment => comment.Id == parentId && !comment.Deleted))
        {
            return;
        }

        await MutateCommentsAsync(
            (source, workspaceKey, projectId, taskId, token) =>
                source.AddTaskCommentAsync(workspaceKey, projectId, taskId, body, parentId, token),
            () =>
            {
                _commentDrafts.Remove(ReplyCommentSlot(parentId));
                _commentReplyTargetId = null;
                _commentReplyDraft = string.Empty;
                OnPropertyChanged(nameof(CommentReplyDraft));
                RebuildCommentItems();
            });
    }

    [RelayCommand]
    private void BeginCommentEdit(TaskCardCommentItem? item)
    {
        if (item is null || item.IsDeleted || !item.IsMine || !IsTaskCardReady || _isCommentMutating)
        {
            return;
        }

        var model = _taskCommentModels.FirstOrDefault(comment => comment.Id == item.Id);
        if (model is null || model.Deleted || !model.Mine)
        {
            return;
        }

        SaveReplyDraft();
        _commentReplyTargetId = null;
        _commentReplyDraft = string.Empty;
        SaveEditDraft();
        _commentDeleteTargetId = null;
        _commentEditTargetId = model.Id;
        _commentEditDraft = _commentDrafts.TryGetValue(EditCommentSlot(model.Id), out var draft)
            ? draft
            : model.Body;
        _taskCardActionMessage = string.Empty;
        RebuildCommentItems();
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private void CancelCommentEdit()
    {
        if (_isCommentMutating)
        {
            return;
        }

        SaveEditDraft();
        _commentEditTargetId = null;
        _commentEditDraft = string.Empty;
        RebuildCommentItems();
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private async Task SaveCommentEditAsync()
    {
        if (!IsTaskCardReady || _isCommentMutating || _commentEditTargetId is not Guid commentId)
        {
            return;
        }

        var body = CommentEditDraft.Trim();
        if (body.Length == 0)
        {
            _taskCardActionMessage = string.Format(
                T(L10nKeys.ErrorValidationRequired),
                T(L10nKeys.ErrorLabelCommentBody));
            NotifyTaskCardChanged();
            return;
        }

        var model = _taskCommentModels.FirstOrDefault(comment => comment.Id == commentId);
        if (model is null || model.Deleted || !model.Mine)
        {
            return;
        }

        if (string.Equals(body, model.Body, StringComparison.Ordinal))
        {
            _commentDrafts.Remove(EditCommentSlot(commentId));
            _commentEditTargetId = null;
            _commentEditDraft = string.Empty;
            RebuildCommentItems();
            NotifyTaskCardChanged();
            return;
        }

        var version = model.Version;
        await MutateCommentsAsync(
            (source, workspaceKey, projectId, taskId, token) =>
                source.UpdateTaskCommentAsync(workspaceKey, projectId, taskId, commentId, body, version, token),
            () =>
            {
                _commentDrafts.Remove(EditCommentSlot(commentId));
                _commentEditTargetId = null;
                _commentEditDraft = string.Empty;
                OnPropertyChanged(nameof(CommentEditDraft));
                RebuildCommentItems();
            });
    }

    [RelayCommand]
    private void RequestCommentDelete(TaskCardCommentItem? item)
    {
        if (item is null || item.IsDeleted || !item.IsMine || !IsTaskCardReady || _isCommentMutating)
        {
            return;
        }

        var model = _taskCommentModels.FirstOrDefault(comment => comment.Id == item.Id);
        if (model is null || model.Deleted || !model.Mine)
        {
            return;
        }

        _commentDeleteTargetId = model.Id;
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private void CancelCommentDelete()
    {
        if (_isCommentMutating)
        {
            return;
        }

        _commentDeleteTargetId = null;
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private async Task ConfirmCommentDeleteAsync()
    {
        if (!IsTaskCardReady || _isCommentMutating || _commentDeleteTargetId is not Guid commentId)
        {
            return;
        }

        _commentDeleteTargetId = null;
        var model = _taskCommentModels.FirstOrDefault(comment => comment.Id == commentId);
        if (model is null || model.Deleted || !model.Mine)
        {
            NotifyTaskCardChanged();
            return;
        }

        var version = model.Version;
        await MutateCommentsAsync(
            (source, workspaceKey, projectId, taskId, token) =>
                source.DeleteTaskCommentAsync(workspaceKey, projectId, taskId, commentId, version, token),
            () =>
            {
                _commentDrafts.Remove(EditCommentSlot(commentId));
                if (_commentEditTargetId == commentId)
                {
                    _commentEditTargetId = null;
                    _commentEditDraft = string.Empty;
                }

                if (_commentReplyTargetId == commentId)
                {
                    _commentDrafts.Remove(ReplyCommentSlot(commentId));
                    _commentReplyTargetId = null;
                    _commentReplyDraft = string.Empty;
                }

                RebuildCommentItems();
            });
    }

    [RelayCommand]
    private async Task RetryTaskCommentsAsync()
    {
        if (_selectedTaskId is not Guid taskId || _isCommentMutating || _selectedTask is null)
        {
            return;
        }

        var snapshot = _snapshot;
        if (snapshot?.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject?.Id is not { } projectId ||
            _taskCardProjectId != projectId)
        {
            return;
        }

        await LoadTaskCommentsForCardAsync(workspaceKey, projectId, taskId);
    }

    [RelayCommand]
    private void BeginTaskFieldEdit(TaskCardFieldEditorItem? item)
    {
        if (item is null ||
            !IsTaskCardReady ||
            IsTaskCardMutating ||
            _isEditingOwnField ||
            HasPendingTaskFieldDelete ||
            _selectedTask is not { } details)
        {
            return;
        }

        var field = details.FieldViews.FirstOrDefault(candidate => candidate.FieldId == item.FieldId);
        if (field is null || !CanEditTaskField(field))
        {
            return;
        }

        _pendingTaskTypeId = null;
        _taskTypeStatusChoices = [];
        _isConfirmingTaskDelete = false;
        _editingFieldId = field.FieldId;
        InitializeTaskFieldEditor(field);
        _taskFieldValidationMessage = string.Empty;
        _taskCardActionMessage = string.Empty;
        RebuildTaskCardVocabularyState();
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private void CancelTaskFieldEdit()
    {
        if (_isTaskFieldSaving)
        {
            return;
        }

        ClearTaskFieldEditState();
        RebuildTaskCardVocabularyState();
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private async Task SaveTaskFieldAsync()
    {
        if (!IsTaskCardReady || _isTaskFieldSaving || EditingTaskField is not { } field)
        {
            return;
        }

        if (!TryBuildTaskFieldValues(field, out var values, out var validation))
        {
            _taskFieldValidationMessage = validation;
            NotifyTaskCardChanged();
            return;
        }

        _taskFieldValidationMessage = string.Empty;
        if (FieldValuesEqual(field, values))
        {
            ClearTaskFieldEditState();
            RebuildTaskCardVocabularyState();
            NotifyTaskCardChanged();
            return;
        }

        await PersistTaskFieldValuesAsync(field, values);
    }

    [RelayCommand]
    private async Task ClearTaskFieldAsync()
    {
        if (!IsTaskCardReady || _isTaskFieldSaving || EditingTaskField is not { } field || field.Required)
        {
            return;
        }

        if (field.Values.Length == 0)
        {
            ClearTaskFieldEditState();
            RebuildTaskCardVocabularyState();
            NotifyTaskCardChanged();
            return;
        }

        await PersistTaskFieldValuesAsync(field, []);
    }

    [RelayCommand]
    private async Task AddTaskFieldAsync(TaskFieldCatalogOption? option)
    {
        if (option is null ||
            !CanManageTaskFields ||
            _selectedTask is not { } details ||
            details.FieldViews.Any(field => field.FieldId == option.Id) ||
            _snapshot?.WorkspaceKey is not { } workspaceKey ||
            _snapshot.SelectedProject?.Id is not { } projectId ||
            _taskDetailSource is not { } source)
        {
            return;
        }

        var taskId = details.Id;
        _isTaskFieldStructureSaving = true;
        _taskCardActionMessage = string.Empty;
        NotifyTaskCardChanged();
        try
        {
            var updated = await source.UpdateTaskFieldChangesAsync(
                workspaceKey,
                projectId,
                taskId,
                new TaskerTaskFieldChanges(AddFields: [option.Id]),
                details.Version);
            if (_selectedTaskId != taskId)
            {
                return;
            }

            _isTaskFieldStructureSaving = false;
            PopulateTaskCard(updated);
            await RefreshNowAsync(refreshBoard: true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (TaskerApiException exception) when (IsTaskConflict(exception))
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            await RefreshTaskCardAfterFieldConflictAsync(workspaceKey, projectId, taskId);
            if (_selectedTaskId == taskId)
            {
                _taskCardActionMessage = T(L10nKeys.TaskDetailConflictTitle);
            }
        }
        catch (Exception exception)
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            _taskCardActionMessage = string.Format(T(L10nKeys.TaskDetailFailed), exception.Message);
        }
        finally
        {
            _isTaskFieldStructureSaving = false;
            if (_selectedTaskId == taskId)
            {
                RebuildTaskCardVocabularyState();
                NotifyTaskCardChanged();
            }
        }
    }

    [RelayCommand]
    private void BeginCreateOwnField()
    {
        if (!CanManageTaskFields)
        {
            return;
        }

        BeginOwnFieldForm(editingField: null);
    }

    [RelayCommand]
    private void BeginEditOwnField(TaskCardFieldEditorItem? item)
    {
        if (item is null || !CanManageTaskFields || _selectedTask is not { } details)
        {
            return;
        }

        var field = details.FieldViews.FirstOrDefault(candidate => candidate.FieldId == item.FieldId);
        if (field is null || !string.Equals(field.Source, "own", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        BeginOwnFieldForm(field);
    }

    [RelayCommand]
    private void CancelOwnFieldEdit()
    {
        if (_isOwnFieldSaving)
        {
            return;
        }

        ClearOwnFieldFormState();
        RebuildTaskCardVocabularyState();
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private async Task SaveOwnFieldAsync()
    {
        if (!IsTaskCardReady ||
            !_isEditingOwnField ||
            _isOwnFieldSaving ||
            _selectedTask is not { } details)
        {
            return;
        }

        if (!TryBuildOwnField(out var newOwnField, out var validation))
        {
            _ownFieldValidationMessage = validation;
            NotifyTaskCardChanged();
            return;
        }

        if (_snapshot?.WorkspaceKey is not { } workspaceKey ||
            _snapshot.SelectedProject?.Id is not { } projectId ||
            _taskDetailSource is not { } source)
        {
            return;
        }

        _ownFieldValidationMessage = string.Empty;
        var taskId = details.Id;
        var editingId = _editingOwnFieldId;
        TaskerTaskFieldChanges changes;
        if (editingId is Guid oldId &&
            details.FieldViews.FirstOrDefault(field => field.FieldId == oldId) is { } existing &&
            string.Equals(existing.Source, "own", StringComparison.OrdinalIgnoreCase))
        {
            var oldValues = existing.Values;
            var newValues = newOwnField.Values ?? [];
            var definitionSame =
                string.Equals(existing.Name, newOwnField.Name, StringComparison.Ordinal) &&
                string.Equals(existing.Type, newOwnField.Type, StringComparison.Ordinal) &&
                existing.Multiple == newOwnField.Multiple &&
                existing.Required == newOwnField.Required &&
                existing.EnumId == newOwnField.EnumId;
            if (definitionSame)
            {
                var comparer = existing.Type == "enum" ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
                if (oldValues.SequenceEqual(newValues, comparer))
                {
                    ClearOwnFieldFormState();
                    RebuildTaskCardVocabularyState();
                    NotifyTaskCardChanged();
                    return;
                }

                changes = new TaskerTaskFieldChanges(
                    Values: [new TaskerTaskFieldChange(oldId, newValues)]);
            }
            else
            {
                changes = new TaskerTaskFieldChanges(
                    NewOwnFields: [newOwnField],
                    RemoveFields: [oldId]);
            }
        }
        else
        {
            changes = new TaskerTaskFieldChanges(NewOwnFields: [newOwnField]);
        }

        _isOwnFieldSaving = true;
        _taskCardActionMessage = string.Empty;
        NotifyTaskCardChanged();
        try
        {
            var updated = await source.UpdateTaskFieldChangesAsync(
                workspaceKey,
                projectId,
                taskId,
                changes,
                details.Version);
            if (_selectedTaskId != taskId)
            {
                return;
            }

            _isOwnFieldSaving = false;
            ClearOwnFieldFormState();
            PopulateTaskCard(updated);
            await RefreshNowAsync(refreshBoard: true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (TaskerApiException exception) when (IsTaskConflict(exception))
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            await RefreshTaskCardAfterFieldConflictAsync(workspaceKey, projectId, taskId);
            if (_selectedTaskId == taskId)
            {
                if (_editingOwnFieldId is Guid editingAfterConflict &&
                    _selectedTask?.FieldViews.FirstOrDefault(field =>
                        field.FieldId == editingAfterConflict &&
                        string.Equals(field.Source, "own", StringComparison.OrdinalIgnoreCase)) is null)
                {
                    _editingOwnFieldId = null;
                }

                _taskCardActionMessage = T(L10nKeys.TaskDetailConflictTitle);
            }
        }
        catch (Exception exception)
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            _taskCardActionMessage = string.Format(T(L10nKeys.TaskDetailFailed), exception.Message);
        }
        finally
        {
            _isOwnFieldSaving = false;
            if (_selectedTaskId == taskId)
            {
                RebuildTaskCardVocabularyState();
                NotifyTaskCardChanged();
            }
        }
    }

    [RelayCommand]
    private void RequestTaskFieldDelete(TaskCardFieldEditorItem? item)
    {
        if (item is null || !CanManageTaskFields || _selectedTask is not { } details)
        {
            return;
        }

        var field = details.FieldViews.FirstOrDefault(candidate => candidate.FieldId == item.FieldId);
        if (field is null || string.Equals(field.Source, "type", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _pendingTaskTypeId = null;
        _taskTypeStatusChoices = [];
        _taskFieldDeleteTargetId = field.FieldId;
        _taskCardActionMessage = string.Empty;
        RebuildTaskCardVocabularyState();
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private void CancelTaskFieldDelete()
    {
        if (_isTaskFieldStructureSaving)
        {
            return;
        }

        _taskFieldDeleteTargetId = null;
        RebuildTaskCardVocabularyState();
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private async Task ConfirmTaskFieldDeleteAsync()
    {
        if (!IsTaskCardReady ||
            IsTaskCardMutating ||
            _taskFieldDeleteTargetId is not Guid fieldId ||
            _selectedTask is not { } details ||
            _snapshot?.WorkspaceKey is not { } workspaceKey ||
            _snapshot.SelectedProject?.Id is not { } projectId ||
            _taskDetailSource is not { } source)
        {
            return;
        }

        var field = details.FieldViews.FirstOrDefault(candidate => candidate.FieldId == fieldId);
        if (field is null || string.Equals(field.Source, "type", StringComparison.OrdinalIgnoreCase))
        {
            _taskFieldDeleteTargetId = null;
            NotifyTaskCardChanged();
            return;
        }

        var taskId = details.Id;
        _isTaskFieldStructureSaving = true;
        _taskCardActionMessage = string.Empty;
        NotifyTaskCardChanged();
        try
        {
            var updated = await source.UpdateTaskFieldChangesAsync(
                workspaceKey,
                projectId,
                taskId,
                new TaskerTaskFieldChanges(RemoveFields: [fieldId]),
                details.Version);
            if (_selectedTaskId != taskId)
            {
                return;
            }

            _isTaskFieldStructureSaving = false;
            _taskFieldDeleteTargetId = null;
            PopulateTaskCard(updated);
            await RefreshNowAsync(refreshBoard: true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (TaskerApiException exception) when (IsTaskConflict(exception))
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            await RefreshTaskCardAfterFieldConflictAsync(workspaceKey, projectId, taskId);
            if (_selectedTaskId == taskId)
            {
                if (_selectedTask?.FieldViews.Any(candidate => candidate.FieldId == fieldId) != true)
                {
                    _taskFieldDeleteTargetId = null;
                }

                _taskCardActionMessage = T(L10nKeys.TaskDetailConflictTitle);
            }
        }
        catch (Exception exception)
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            _taskCardActionMessage = string.Format(T(L10nKeys.TaskDetailFailed), exception.Message);
        }
        finally
        {
            _isTaskFieldStructureSaving = false;
            if (_selectedTaskId == taskId)
            {
                RebuildTaskCardVocabularyState();
                NotifyTaskCardChanged();
            }
        }
    }

    [RelayCommand]
    private async Task ChangeTaskTypeAsync(TaskTypeOption? option)
    {
        if (option is null || option.IsCurrent || !IsTaskCardReady || IsTaskCardMutating ||
            _selectedTask is not { } details)
        {
            return;
        }

        if (_taskVocabulary?.TaskTypes.FirstOrDefault(type => type.Id == option.Id) is not { } target)
        {
            return;
        }

        ClearOwnFieldFormState();
        _taskFieldDeleteTargetId = null;
        RebuildTaskCardVocabularyState();
        var allowedStatuses = StatusesForType(target.Id);
        if (allowedStatuses.Any(status => status.Id == details.StatusId))
        {
            _pendingTaskTypeId = null;
            _taskTypeStatusChoices = [];
            await ApplyTaskTypeChangeAsync(target.Id, null);
            return;
        }

        if (allowedStatuses.Length == 0)
        {
            _taskCardActionMessage = string.Format(
                T(L10nKeys.TaskDetailFailed),
                "No statuses are available for the selected task type");
            NotifyTaskCardChanged();
            return;
        }

        _pendingTaskTypeId = target.Id;
        _taskTypeStatusChoices = allowedStatuses
            .Select((status, index) => new TaskTypeStatusChoice(
                status.Id,
                status.Name,
                status.Color,
                ResolveStatusGlyph(status, index, allowedStatuses.Length),
                ChooseTaskTypeStatusCommand))
            .ToArray();
        _isConfirmingTaskDelete = false;
        _taskCardActionMessage = string.Empty;
        _taskFieldValidationMessage = string.Empty;
        RebuildTaskCardVocabularyState();
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private async Task ChooseTaskTypeStatusAsync(TaskTypeStatusChoice? choice)
    {
        if (choice is null || _pendingTaskTypeId is not Guid typeId || !IsTaskCardReady || IsTaskCardMutating)
        {
            return;
        }

        await ApplyTaskTypeChangeAsync(typeId, choice.Id);
    }

    [RelayCommand]
    private void CancelTaskTypeChange()
    {
        if (_isTaskTypeUpdating)
        {
            return;
        }

        _pendingTaskTypeId = null;
        _taskTypeStatusChoices = [];
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private void RequestTaskDelete()
    {
        if (!CanStartTaskDelete)
        {
            return;
        }

        _pendingTaskTypeId = null;
        _taskTypeStatusChoices = [];
        ClearOwnFieldFormState();
        _taskFieldDeleteTargetId = null;
        _isConfirmingTaskDelete = true;
        _taskCardActionMessage = string.Empty;
        RebuildTaskCardVocabularyState();
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private void CancelTaskDelete()
    {
        if (_isTaskDeleting)
        {
            return;
        }

        _isConfirmingTaskDelete = false;
        NotifyTaskCardChanged();
    }

    [RelayCommand]
    private async Task ConfirmTaskDeleteAsync()
    {
        if (!CanConfirmTaskDelete || _selectedTask is not { } details)
        {
            return;
        }

        var snapshot = _snapshot;
        if (snapshot?.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject?.Id is not { } projectId ||
            _taskDetailSource is not { } source)
        {
            return;
        }

        var taskId = details.Id;
        _isTaskDeleting = true;
        _taskCardActionMessage = string.Empty;
        NotifyTaskCardChanged();
        try
        {
            await source.DeleteTaskAsync(workspaceKey, projectId, taskId, details.Version);
            if (_selectedTaskId != taskId)
            {
                return;
            }

            CloseTaskInternal();
            await RefreshNowAsync(refreshBoard: true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (TaskerApiException exception) when (IsTaskConflict(exception))
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            await LoadTaskCardAsync(taskId);
            if (_selectedTaskId == taskId)
            {
                _taskCardActionMessage = T(L10nKeys.TaskDetailConflictTitle);
                NotifyTaskCardChanged();
            }
        }
        catch (TaskerApiException exception) when (
            exception.StatusCode == 404 || exception.Code == "entity.notFound")
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            // The task is already gone: tell the user like macOS taskDetail.deleted, close the card
            // and re-read the list.
            var reference = string.IsNullOrEmpty(_taskCardReference)
                ? FormatReference(details.SeriesNumbers, details.Id, TaskSeriesPrefixes())
                : _taskCardReference;
            CloseTaskInternal();
            ShowToast(string.Format(T(L10nKeys.TaskDetailDeleted), reference));
            await RefreshNowAsync(refreshBoard: true);
        }
        catch (Exception exception)
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            _taskCardActionMessage = string.Format(T(L10nKeys.TaskDetailFailed), exception.Message);
        }
        finally
        {
            if (_selectedTaskId == taskId)
            {
                _isTaskDeleting = false;
                NotifyTaskCardChanged();
            }
        }
    }

    [RelayCommand]
    private void ToggleTaskGroup(TaskListRow? row)
    {
        if (row?.GroupKey is not { Length: > 0 } groupKey)
        {
            return;
        }

        if (!_collapsedTaskGroups.Remove(groupKey))
        {
            _collapsedTaskGroups.Add(groupKey);
        }

        ApplyTaskListViewChange();
    }

    [RelayCommand]
    private void ClearTaskSearch()
    {
        CancelTaskSearchDebounce();
        _taskListSearchQuery = string.Empty;
        _appliedTaskListSearchQuery = string.Empty;
        OnPropertyChanged(nameof(TaskListSearchQuery));
        OnPropertyChanged(nameof(HasTaskListSearchText));
        ApplyTaskListControlChange();
    }

    [RelayCommand]
    private void ApplyTaskListSearchNow()
    {
        CancelTaskSearchDebounce();
        ApplyTaskListSearch(_taskListSearchQuery);
    }

    [RelayCommand]
    private void SetTaskListSort(TaskListSortOption? option)
    {
        if (option is null)
        {
            return;
        }

        var key = TaskListSortKeyForMode(option.Mode);
        if (key is null)
        {
            _taskListSortKeys.Clear();
        }
        else if (_taskListSortKeys.Count == 1 &&
                 string.Equals(_taskListSortKeys[0].Key, key, StringComparison.OrdinalIgnoreCase))
        {
            _taskListSortKeys[0] = _taskListSortKeys[0] with { Descending = !_taskListSortKeys[0].Descending };
        }
        else
        {
            _taskListSortKeys = [new TaskListSortKey(key, false)];
        }

        SyncLegacyTaskListSort();
        ApplyTaskListControlChange();
    }

    private static string? TaskListSortKeyForMode(TaskListSortMode mode) => mode switch
    {
        TaskListSortMode.Title => "title",
        TaskListSortMode.Created => "created",
        TaskListSortMode.Updated => "updated",
        TaskListSortMode.Status => "status",
        TaskListSortMode.Type => "type",
        TaskListSortMode.Reference => "series",
        _ => null,
    };

    private static TaskListSortMode TaskListLegacySortModeFor(string key) => key.ToLowerInvariant() switch
    {
        "title" => TaskListSortMode.Title,
        "created" => TaskListSortMode.Created,
        "updated" => TaskListSortMode.Updated,
        "status" => TaskListSortMode.Status,
        "type" => TaskListSortMode.Type,
        "series" => TaskListSortMode.Reference,
        _ => TaskListSortMode.Default,
    };

    private string TaskListSortKeyName(string key) => key.ToLowerInvariant() switch
    {
        "status" => T(L10nKeys.TaskListSortStatus),
        "type" => T(L10nKeys.TaskListSortType),
        "title" => T(L10nKeys.TaskListSortTitle),
        "created" => T(L10nKeys.TaskListSortCreated),
        "updated" => T(L10nKeys.TaskListSortUpdated),
        "series" => T(L10nKeys.TaskListColumnKey),
        _ => _listVocabulary?.Fields
                 .FirstOrDefault(field => string.Equals(field.Name, key, StringComparison.OrdinalIgnoreCase))?.Name
             ?? key,
    };

    private void SyncLegacyTaskListSort()
    {
        var first = _taskListSortKeys.Count > 0 ? _taskListSortKeys[0] : null;
        _taskListSortMode = first is null ? TaskListSortMode.Default : TaskListLegacySortModeFor(first.Key);
        _taskListSortDescending = first?.Descending ?? false;
    }

    [RelayCommand]
    private void SetTaskListGrouping(TaskListGroupOption? option)
    {
        if (option is null || _taskListGroupMode == option.Mode)
        {
            return;
        }

        _taskListGroupMode = option.Mode;
        ApplyTaskListViewChange();
    }

    [RelayCommand]
    private void SetTaskListStatusFilter(TaskListFilterOption? option)
    {
        if (option is null)
        {
            return;
        }

        _taskListStatusFilterId = option.Id;
        ApplyTaskListControlChange();
    }

    [RelayCommand]
    private void SetTaskListTypeFilter(TaskListFilterOption? option)
    {
        if (option is null)
        {
            return;
        }

        _taskListTypeFilterId = option.Id;
        ApplyTaskListControlChange();
    }

    [RelayCommand]
    private void ClearTaskListFilters()
    {
        _taskListStatusFilterId = null;
        _taskListTypeFilterId = null;
        _taskListFieldFilters = [];
        RebuildTaskListFieldFilterItems();
        SetTaskListQueryError(string.Empty);
        ApplyTaskListControlChange();
    }

    [RelayCommand]
    private void ToggleTaskListSortDirection()
    {
        if (_taskListSortKeys.Count == 0)
        {
            return;
        }

        ToggleTaskListSortKeyDirection(_taskListSortKeys[0].Key);
    }

    [RelayCommand]
    private void ClearTaskListSort()
    {
        if (_taskListSortKeys.Count == 0)
        {
            return;
        }

        _taskListSortKeys.Clear();
        SyncLegacyTaskListSort();
        ApplyTaskListControlChange();
    }

    /// <summary>macOS TaskSort.cycled: a new key appends ascending, an active key goes ↑ → ↓ → removed.</summary>
    [RelayCommand]
    private void ToggleTaskListSortKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || !CanChangeTaskListSort)
        {
            return;
        }

        var index = _taskListSortKeys.FindIndex(item =>
            string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            if (_taskListSortKeys[index].Descending)
            {
                _taskListSortKeys.RemoveAt(index);
            }
            else
            {
                _taskListSortKeys[index] = _taskListSortKeys[index] with { Descending = true };
            }
        }
        else
        {
            _taskListSortKeys.Add(new TaskListSortKey(key, false));
        }

        SyncLegacyTaskListSort();
        ApplyTaskListControlChange();
    }

    [RelayCommand]
    private void ToggleTaskListSortKeyDirection(string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || !CanChangeTaskListSort)
        {
            return;
        }

        var index = _taskListSortKeys.FindIndex(item =>
            string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return;
        }

        _taskListSortKeys[index] = _taskListSortKeys[index] with
        {
            Descending = !_taskListSortKeys[index].Descending,
        };
        SyncLegacyTaskListSort();
        ApplyTaskListControlChange();
    }

    [RelayCommand]
    private void RemoveTaskListSortKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || !CanChangeTaskListSort)
        {
            return;
        }

        if (_taskListSortKeys.RemoveAll(item =>
                string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase)) == 0)
        {
            return;
        }

        SyncLegacyTaskListSort();
        ApplyTaskListControlChange();
    }

    [RelayCommand]
    private void ToggleTaskListSortPopover()
    {
        if (_isTaskListSortPopoverOpen)
        {
            CloseTaskListSortPopover();
            return;
        }

        if (!CanChangeTaskListSort)
        {
            return;
        }

        _isTaskListSortPopoverOpen = true;
        _taskListSortSearch = string.Empty;
        OnPropertyChanged(nameof(TaskListSortSearch));
        RebuildFilteredTaskListSortFields();
        if (_isTaskListFiltersPopoverOpen)
        {
            _isTaskListFiltersPopoverOpen = false;
            OnPropertyChanged(nameof(IsTaskListFiltersPopoverOpen));
            OnPropertyChanged(nameof(ShowTaskListFiltersButton));
        }

        OnPropertyChanged(nameof(IsTaskListSortPopoverOpen));
    }

    [RelayCommand]
    private void CloseTaskListSortPopover()
    {
        if (!_isTaskListSortPopoverOpen)
        {
            return;
        }

        _isTaskListSortPopoverOpen = false;
        OnPropertyChanged(nameof(IsTaskListSortPopoverOpen));
    }

    [RelayCommand]
    private void SetTaskListViewMode(string? mode)
    {
        var target = (mode ?? string.Empty).ToLowerInvariant() switch
        {
            "groups" or "status" => TaskListGroupMode.Status,
            "flat" or "none" => TaskListGroupMode.None,
            "tree" => TaskListGroupMode.Tree,
            _ => (TaskListGroupMode?)null,
        };
        if (target is not { } groupMode ||
            groupMode == _taskListGroupMode ||
            (groupMode == TaskListGroupMode.Tree && _taskTreeSource is null))
        {
            return;
        }

        _taskListGroupMode = groupMode;
        ApplyTaskListViewChange();
    }

    /// <summary>Toggles a Tree-mode parent node; its descendants are hidden/shown locally.</summary>
    [RelayCommand]
    private void ToggleTaskTreeNode(TaskListRow? row)
    {
        if (row is null ||
            _taskListGroupMode != TaskListGroupMode.Tree ||
            row.TaskId is not Guid taskId ||
            !row.HasTreeChildren)
        {
            return;
        }

        if (!_expandedTreeNodes.Remove(taskId))
        {
            _expandedTreeNodes.Add(taskId);
            if (_expandedTreeNodes.Count > 500)
            {
                _expandedTreeNodes.Remove(_expandedTreeNodes.First());
            }
        }

        RebuildTaskListRows(force: true, keepTreeCache: true);
        NotifyTaskListChanged();
        SaveTaskListState();
    }

    [RelayCommand]
    private void ToggleTaskListFiltersPopover()
    {
        if (_isTaskListFiltersPopoverOpen)
        {
            CloseTaskListFiltersPopover();
            return;
        }

        _isTaskListFiltersPopoverOpen = true;
        if (_isTaskListSortPopoverOpen)
        {
            _isTaskListSortPopoverOpen = false;
            OnPropertyChanged(nameof(IsTaskListSortPopoverOpen));
        }

        OnPropertyChanged(nameof(IsTaskListFiltersPopoverOpen));
        OnPropertyChanged(nameof(ShowTaskListFiltersButton));
    }

    [RelayCommand]
    private void CloseTaskListFiltersPopover()
    {
        if (!_isTaskListFiltersPopoverOpen)
        {
            return;
        }

        _isTaskListFiltersPopoverOpen = false;
        OnPropertyChanged(nameof(IsTaskListFiltersPopoverOpen));
        OnPropertyChanged(nameof(ShowTaskListFiltersButton));
    }

    [RelayCommand]
    private async Task LoadMoreTasksAsync()
    {
        if (_taskListQuerySource is not null && HasActiveServerTaskListCriteria)
        {
            await LoadMoreServerTaskListAsync();
            return;
        }

        if (!CanLoadMoreTaskList || _snapshot is not { } snapshot || _taskListPager is not { } pager ||
            snapshot.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject?.Id is not { } projectId)
        {
            return;
        }

        CancelTaskListLoadMoreRequest();
        var cts = new CancellationTokenSource();
        _taskListLoadMoreCts = cts;
        _isLoadingMoreTasks = true;
        _taskListLoadMoreError = string.Empty;
        NotifyTaskListChanged();
        try
        {
            var updated = await pager.LoadMoreTasksAsync(workspaceKey, projectId, cts.Token);
            if (cts.IsCancellationRequested ||
                !ReferenceEquals(_taskListLoadMoreCts, cts) ||
                !string.Equals(_snapshot?.WorkspaceKey, workspaceKey, StringComparison.Ordinal) ||
                _snapshot?.SelectedProject?.Id != projectId)
            {
                return;
            }

            if (updated is not null && _snapshot is { } currentSnapshot)
            {
                _snapshot = currentSnapshot with { TaskList = updated };
                SyncTaskListEntities(updated.Tasks);
                RebuildTaskListControlOptions();
                RebuildTaskListRows(force: true);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(_taskListLoadMoreCts, cts) &&
                string.Equals(_snapshot?.WorkspaceKey, workspaceKey, StringComparison.Ordinal) &&
                _snapshot?.SelectedProject?.Id == projectId)
            {
                _taskListLoadMoreError = string.Format(T(L10nKeys.TaskListLoadFailed), exception.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(_taskListLoadMoreCts, cts))
            {
                _taskListLoadMoreCts = null;
                _isLoadingMoreTasks = false;
                cts.Dispose();
                NotifyTaskListChanged();
            }
        }
    }

    [RelayCommand]
    private async Task SelectProjectAsync(TaskerProjectSummary project)
    {
        if (_preferredProjectId == project.Id)
        {
            return;
        }

        _preferredProjectId = project.Id;
        SaveSettings();
        await RefreshNowAsync(refreshBoard: true);
    }

    partial void OnSelectedSectionChanged(AppSection value)
    {
        if (IsTaskCardOpen && value != _taskCardOriginSection)
        {
            CloseTaskInternal();
        }

        if (value == AppSection.Boards)
        {
            _ = RefreshBoardForCurrentProjectAsync(
                keepBoardVisible: _boardPhase == BoardPhase.Ready,
                respectCache: true);
        }
        else
        {
            CancelBoardDrag();
            CancelBoardRequest();
            if (_boardPhase == BoardPhase.Loading)
            {
                _boardPhase = BoardPhase.Idle;
            }
        }

    if (value == AppSection.Settings)
    {
        _ = LoadProjectSettingsAsync();
        _ = LoadProjectMembersAsync();
    }
    else
    {
        CancelSettingsRequest();
        CancelMembersRequest();
        CloseMembersPanels();
        if (_settingsPhase == AdministrationPhase.Loading)
        {
            _settingsPhase = AdministrationPhase.Idle;
        }
        if (_membersPhase == MembersPhase.Loading)
        {
            _membersPhase = MembersPhase.Idle;
        }
    }

        if (value == AppSection.Admin)
        {
            _ = LoadAdminAsync();
        }
        else
        {
            CancelAdminRequest();
            if (_adminPhase == AdministrationPhase.Loading)
            {
                _adminPhase = AdministrationPhase.Idle;
            }
        }

        SaveSettings();
        OnPropertyChanged(nameof(IsTasksSelected));
        OnPropertyChanged(nameof(IsBoardsSelected));
        OnPropertyChanged(nameof(IsSettingsSelected));
        OnPropertyChanged(nameof(IsAdminSelected));
        OnPropertyChanged(nameof(CurrentBreadcrumbTitle));
        NotifyTaskListChanged();
        OnPropertyChanged(nameof(IsTaskCardVisible));
        OnPropertyChanged(nameof(ContentMessage));
        OnPropertyChanged(nameof(HasContentMessage));
        NotifyBoardChanged();
        NotifyAdministrationChanged();
    }

    partial void OnSelectedThemeChanged(AppTheme value)
    {
        SaveSettings();
        OnPropertyChanged(nameof(IsThemeSystem));
        OnPropertyChanged(nameof(IsThemeLight));
        OnPropertyChanged(nameof(IsThemeDark));
        ThemeChanged?.Invoke(this, value);
    }

    partial void OnSelectedLanguageChanged(AppLanguage value)
    {
        _localization.SetChoice(value, _systemCulture);
        SaveSettings();
        RefreshLocalization();
    }

    partial void OnSidebarVisibleChanged(bool value)
    {
        SaveSettings();
        OnPropertyChanged(nameof(IsSidebarHidden));
        OnPropertyChanged(nameof(SidebarToggleHelp));
    }

    private async Task PollAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RefreshNowAsync(cancellationToken);
            using var timer = new PeriodicTimer(_pollInterval);
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                // While SSE is alive the live events drive refreshes; the 2 s polling is
                // only a fallback for a missing or broken live stream.
                if (_isLiveConnected)
                {
                    continue;
                }

                await RefreshNowAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void UpdateLiveSubscription(TaskerWorkspaceSnapshot snapshot)
    {
        var key = snapshot.WorkspaceKey;
        var valid = snapshot.State == TaskerDaemonState.Running &&
                    key is not null &&
                    string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase);
        if (!valid)
        {
            StopLiveUpdates();
            return;
        }

        if (_liveSource is null)
        {
            return;
        }

        if (string.Equals(_liveWorkspaceKey, key, StringComparison.Ordinal))
        {
            return;
        }

        StartLiveUpdates(key!);
    }

    private void StartLiveUpdates(string workspaceKey)
    {
        StopLiveUpdates();
        var cts = new CancellationTokenSource();
        _liveCts = cts;
        _liveWorkspaceKey = workspaceKey;
        _liveStreamFailed = false;
        var task = RunLiveUpdatesAsync(workspaceKey, cts);
        _liveTask = task.IsCompleted ? null : task;
    }

    private void StopLiveUpdates()
    {
        CancelLiveRefreshDebounce();
        _liveRefreshPending = false;
        var cts = _liveCts;
        _liveCts = null;
        _liveTask = null;
        _liveWorkspaceKey = null;
        _liveStreamFailed = false;
        _liveFullRefreshRequired = false;
        _liveTaskListStale = false;
        _livePatchRetryAttempts = 0;
        _pendingLiveChanges.Clear();
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }

        _isLiveConnected = false;
        NotifyLiveStatusChanged();
    }

    private async Task RunLiveUpdatesAsync(string workspaceKey, CancellationTokenSource cts)
    {
        try
        {
            await foreach (var liveEvent in _liveSource!.WatchAsync(workspaceKey, cts.Token)
                               .WithCancellation(cts.Token))
            {
                if (cts.IsCancellationRequested)
                {
                    break;
                }

                switch (liveEvent.Kind)
                {
                    case TaskerLiveEventKind.Connected:
                        _isLiveConnected = true;
                        _liveStreamFailed = false;
                        NotifyLiveStatusChanged();

                        if (liveEvent.Reconnected)
                        {
                            _liveVocabularyInvalidated = true;
                            _liveFullRefreshRequired = true;
                            _boardPendingScanAll = true;
                        }

                        if (liveEvent.Reconnected || _liveVocabularyInvalidated)
                        {
                            ScheduleLiveRefresh();
                        }

                        break;
                    case TaskerLiveEventKind.Disconnected:
                        _isLiveConnected = false;
                        _liveStreamFailed = true;
                        NotifyLiveStatusChanged();

                        break;
                    case TaskerLiveEventKind.Change:
                        if (liveEvent.Change is { } change && IsLiveChangeRelevant(change))
                        {
                            NotifyLiveChange(change);
                            _pendingLiveChanges.Add(change);
                            _livePatchRetryAttempts = 0;
                            if (IsLiveVocabularyChange(change.Entity) &&
                                !string.Equals(change.Entity, "project", StringComparison.OrdinalIgnoreCase))
                            {
                                _liveVocabularyInvalidated = true;
                                _boardVocabulary = null;
                                _boardVocabularyKey = null;
                            }

                            if (string.Equals(change.Entity, "task", StringComparison.OrdinalIgnoreCase) &&
                                change.Id is Guid changedTaskId)
                            {
                                _boardDirtyTaskIds.Add(changedTaskId);
                            }
                            else if (!string.Equals(change.Entity, "comment", StringComparison.OrdinalIgnoreCase) &&
                                     !string.Equals(change.Entity, "project", StringComparison.OrdinalIgnoreCase) &&
                                     !string.Equals(change.Entity, "user", StringComparison.OrdinalIgnoreCase))
                            {
                                // Comments, project metadata and users do not change board cards.
                                _boardPendingScanAll = true;
                            }

                            ScheduleLiveRefresh();
                        }

                        break;
                }
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            // The live source is best effort; polling stays active as the fallback.
        }
        finally
        {
            if (ReferenceEquals(_liveCts, cts))
            {
                _liveCts = null;
                _liveTask = null;
                // Let the next snapshot refresh re-subscribe; until then polling covers the gap.
                _liveWorkspaceKey = null;
                _isLiveConnected = false;
                _liveStreamFailed = true;
                NotifyLiveStatusChanged();
            }
        }
    }

    private bool IsLiveChangeRelevant(TaskerWorkspaceChange change)
    {
        if (string.Equals(change.Entity, "lock", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(change.Entity, "project", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return change.ProjectId is not Guid projectId ||
               _snapshot?.SelectedProject?.Id == projectId;
    }

    private static bool IsLiveVocabularyChange(string entity)
    {
        return entity.ToLowerInvariant() is
            "status" or "statusset" or "tasktype" or "field" or "enum" or "series" or "linktype" or "project";
    }

    private void ScheduleLiveRefresh()
    {
        CancelLiveRefreshDebounce();
        var cts = new CancellationTokenSource();
        _liveRefreshCts = cts;
        _ = DebouncedLiveRefreshAsync(cts);
    }

    private async Task DebouncedLiveRefreshAsync(CancellationTokenSource cts)
    {
        try
        {
            if (_liveRefreshDebounce > TimeSpan.Zero)
            {
                await Task.Delay(_liveRefreshDebounce, cts.Token);
            }

            if (cts.IsCancellationRequested || !ReferenceEquals(_liveRefreshCts, cts))
            {
                return;
            }

            if (IsBoardDropInteractionActive)
            {
                _liveRefreshPending = true;
                return;
            }

            if (_liveRefreshInProgress)
            {
                _liveRefreshPending = true;
                return;
            }

            var fullRefreshRequired = _liveFullRefreshRequired;
            _liveFullRefreshRequired = false;
            var vocabularyWasInvalidated = _liveVocabularyInvalidated;
            _liveVocabularyInvalidated = false;

            _liveRefreshInProgress = true;
            try
            {
                var cardTaskId = IsTaskCardOpen ? _selectedTaskId : null;
                var pendingChanges = _pendingLiveChanges.ToArray();
                _pendingLiveChanges.Clear();
                LivePatchOutcome? patch = null;
                var transientFailure = false;
                if (!fullRefreshRequired && pendingChanges.Length > 0)
                {
                    try
                    {
                        patch = await TryApplyTargetedLiveChangesAsync(pendingChanges, vocabularyWasInvalidated, cts.Token);
                    }
                    catch (LivePatchTransientException)
                    {
                        transientFailure = true;
                    }
                }

                if (transientFailure)
                {
                    // Do not wipe the loaded rows with a full snapshot refresh on a failed
                    // pointwise request: keep them, mark the list stale and queue the same
                    // batch for a bounded retry (the next live event also retries it).
                    SetLiveTaskListStale(true);
                    _livePatchRetryAttempts++;
                    _pendingLiveChanges.InsertRange(0, pendingChanges);
                    if (_livePatchRetryAttempts <= LivePatchMaxRetryAttempts)
                    {
                        _liveRefreshPending = true;
                    }
                }
                else
                {
                    if (patch is not null)
                    {
                        SetLiveTaskListStale(false);
                        _livePatchRetryAttempts = 0;
                        if (patch.RefreshBoard)
                        {
                            await RefreshBoardAfterLiveTaskPatchAsync(cts.Token);
                        }

                        if (patch.RefreshAdministration)
                        {
                            await RefreshAdministrationIfNeededAsync(cts.Token);
                        }
                    }
                    else
                    {
                        SetLiveTaskListStale(false);
                        _livePatchRetryAttempts = 0;
                        if (vocabularyWasInvalidated)
                        {
                            CancelListVocabularyRequest();
                            _listVocabulary = null;
                            _listVocabularyKey = null;
                        }

                        await RefreshNowAsync(
                            refreshBoard: SelectedSection == AppSection.Boards,
                            boardIncremental: true);
                    }

                    var patchedDetails = patch?.TaskDetails;
                    if (cardTaskId is Guid taskId &&
                        _selectedTaskId == taskId &&
                        IsTaskCardOpen)
                    {
                        if (HasLocalTaskCardDraft())
                        {
                            TaskerTaskDetails? prefetched = null;
                            var hasPrefetched = patchedDetails is not null &&
                                                patchedDetails.TryGetValue(taskId, out prefetched);
                            await FetchExternalTaskCardUpdateAsync(taskId, hasPrefetched, prefetched);
                        }
                        else if (CanLiveReloadTaskCard())
                        {
                            ResetTaskCardExternalChangeState(cancelProbe: true);
                            NotifyTaskCardExternalChangeChanged();
                            await LoadTaskCardAsync(taskId);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
            }
            finally
            {
                _liveRefreshInProgress = false;
                if (_liveRefreshPending)
                {
                    _liveRefreshPending = false;
                    ScheduleLiveRefresh();
                }
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_liveRefreshCts, cts))
            {
                _liveRefreshCts = null;
                cts.Dispose();
            }
        }
    }

    private void CancelLiveRefreshDebounce()
    {
        var cts = _liveRefreshCts;
        _liveRefreshCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private bool CanLiveReloadTaskCard()
    {
        if (!IsTaskCardOpen || _selectedTask is not { } details)
        {
            return false;
        }

        if (_isEditingTaskCard ||
            _isTaskContentSaving ||
            _isTaskFieldSaving ||
            _isTaskTypeUpdating ||
            _isTaskDeleting ||
            _isTaskStatusUpdating ||
            _isCommentMutating ||
            _editingFieldId is not null ||
            _commentReplyTargetId is not null ||
            _commentEditTargetId is not null ||
            _commentDeleteTargetId is not null ||
            HasPendingTaskTypeChange ||
            IsTaskDeleteConfirmVisible)
        {
            return false;
        }

        if (_newCommentDraft.Length > 0 || _commentReplyDraft.Length > 0 || _commentEditDraft.Length > 0)
        {
            return false;
        }

        return string.Equals(_taskTitleDraft, details.Title, StringComparison.Ordinal) &&
               string.Equals(_taskDescriptionDraft, details.Description ?? string.Empty, StringComparison.Ordinal);
    }

    private void ApplySnapshot(TaskerWorkspaceSnapshot snapshot)
    {
        var previousWorkspacePath = _selectedWorkspacePath;
        var previousProjectId = _preferredProjectId;
        var previousWorkspaceName = _workspaceName;
        var incomingTaskList = snapshot.TaskList;

        _snapshot = snapshot;
        SyncTaskListEntities(snapshot.TaskList?.Tasks ?? []);
        if (snapshot.State == TaskerDaemonState.Running && _liveTaskListStale)
        {
            // A successful full snapshot refresh makes the list fresh again.
            SetLiveTaskListStale(false);
            _livePatchRetryAttempts = 0;
        }

        UpdateLiveSubscription(snapshot);
        if (IsTaskCardOpen &&
            (_taskCardProjectId != snapshot.SelectedProject?.Id ||
             (_taskCardWorkspaceKey is not null &&
              snapshot.WorkspaceKey is not null &&
              !string.Equals(_taskCardWorkspaceKey, snapshot.WorkspaceKey, StringComparison.Ordinal))))
        {
            CloseTaskInternal();
        }

        if (_isCreateTaskOpen &&
            (snapshot.State != TaskerDaemonState.Running ||
             snapshot.WorkspaceKey is null ||
             snapshot.SelectedProject?.Id != _createTaskProjectId ||
             !string.Equals(snapshot.WorkspaceKey, _createTaskWorkspaceKey, StringComparison.Ordinal)))
        {
            CloseCreateTaskInternal();
        }

        var listProjectId = snapshot.SelectedProject?.Id;
        var listWorkspaceKey = snapshot.WorkspaceKey;
        var listContextValid = snapshot.State == TaskerDaemonState.Running &&
            listProjectId is not null &&
            listWorkspaceKey is not null &&
            string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase);
        var listContextChanged = listContextValid &&
            (_taskListProjectId != listProjectId ||
             !string.Equals(_taskListWorkspaceKey, listWorkspaceKey, StringComparison.Ordinal));
        if (listContextChanged)
        {
            if (_taskListProjectId is Guid outgoingProjectId)
            {
                // Keep the controls of the project we are leaving before loading the next one.
                _taskListStates[TaskListStateKey(outgoingProjectId)] = CurrentTaskListState();
            }

            _taskListProjectId = listProjectId;
            _taskListWorkspaceKey = listWorkspaceKey;
            RestoreTaskListControls(listProjectId!.Value);
            OnPropertyChanged(nameof(TaskListSearchQuery));
            OnPropertyChanged(nameof(HasTaskListSearchText));
        }

        if (listContextValid)
        {
            EnsureTaskListVocabulary(listWorkspaceKey!, listProjectId!.Value);
        }
        else
        {
            CancelListVocabularyRequest();
            _listVocabulary = null;
            _listVocabularyKey = null;
        }

        _taskListUnfilteredData = incomingTaskList;
        if (!listContextValid)
        {
            ResetTaskListQueryContext();
        }
        else if (!listContextChanged &&
                 _taskListQuerySource is not null &&
                 HasActiveServerTaskListCriteria &&
                 _taskListQueryValid &&
                 _serverTaskListData is not null)
        {
            _snapshot = _snapshot with { TaskList = _serverTaskListData };
        }
        else if (_taskListQuerySource is not null && !HasActiveServerTaskListCriteria)
        {
            ResetTaskListServerQueryResultState();
        }

        var boardSnapshotValid = snapshot.State == TaskerDaemonState.Running &&
            snapshot.WorkspaceKey is not null &&
            snapshot.SelectedProject is not null &&
            string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase);
        if (!boardSnapshotValid)
        {
            CancelBoardRequest();
            _boardWorkspaceKey = null;
            _boardProjectId = null;
            _selectedBoardId = null;
            _boardChoices = [];
            _boardColumns = [];
            _boardData = null;
            _boardName = string.Empty;
            _boardCardsCountText = string.Empty;
            _boardError = string.Empty;
            _boardPhase = BoardPhase.Idle;
            ResetBoardMoveState();
            _boardVocabulary = null;
            _boardVocabularyKey = null;
            _boardFetchedAt = default;
            _boardExpandedColumnIds.Clear();
            ClearBoardLiveDirtyState();
            ResetBoardFilterState();
        }
        else
        {
            var boardProject = snapshot.SelectedProject!;
            var boardWorkspaceKey = snapshot.WorkspaceKey!;
            var boardContextChanged = _boardProjectId != boardProject.Id ||
                !string.Equals(_boardWorkspaceKey, boardWorkspaceKey, StringComparison.Ordinal);
            if (boardContextChanged)
            {
                CancelBoardRequest();
                _boardProjectId = boardProject.Id;
                _boardWorkspaceKey = boardWorkspaceKey;
                _selectedBoardId = null;
                _boardColumns = [];
                _boardData = null;
                _boardName = string.Empty;
                _boardCardsCountText = string.Empty;
                _boardError = string.Empty;
                _boardPhase = BoardPhase.Idle;
                ResetBoardMoveState();
                _boardVocabulary = null;
                _boardVocabularyKey = null;
                _boardFetchedAt = default;
                _boardExpandedColumnIds.Clear();
                ClearBoardLiveDirtyState();
                ResetBoardFilterState();
            }

            var boardSelectionChanged = RebuildBoardChoices();
            if (boardSelectionChanged)
            {
                CancelBoardRequest();
                _boardColumns = [];
                _boardData = null;
                _boardName = string.Empty;
                _boardCardsCountText = string.Empty;
                _boardError = string.Empty;
                _boardPhase = BoardPhase.Idle;
                ResetBoardMoveState();
                _boardFetchedAt = default;
                _boardExpandedColumnIds.Clear();
                ClearBoardLiveDirtyState();
                ResetBoardFilterState();
            }
        }

        if (!boardSnapshotValid)
        {
            CancelSettingsRequest();
            CancelAdminRequest();
            _settingsWorkspaceKey = null;
            _settingsProjectId = null;
            _settingsPhase = AdministrationPhase.Idle;
            _settingsError = string.Empty;
            _settingsData = null;
            _settingsSections = [];
            ResetProjectMembersState();
            _adminWorkspaceKey = null;
            _adminPhase = AdministrationPhase.Idle;
            _adminError = string.Empty;
            _adminData = null;
            _adminSections = [];
        }
        else
        {
            var settingsProject = snapshot.SelectedProject!;
            var settingsWorkspace = snapshot.WorkspaceKey!;
            if (_settingsProjectId != settingsProject.Id ||
                !string.Equals(_settingsWorkspaceKey, settingsWorkspace, StringComparison.Ordinal))
            {
                CancelSettingsRequest();
                _settingsWorkspaceKey = settingsWorkspace;
                _settingsProjectId = settingsProject.Id;
                _settingsPhase = AdministrationPhase.Idle;
                _settingsError = string.Empty;
                _settingsData = null;
                _settingsSections = [];
                ResetProjectMembersState();
            }

            if (!string.Equals(_adminWorkspaceKey, settingsWorkspace, StringComparison.Ordinal))
            {
                CancelAdminRequest();
                _adminWorkspaceKey = settingsWorkspace;
                _adminPhase = AdministrationPhase.Idle;
                _adminError = string.Empty;
                _adminData = null;
                _adminSections = [];
            }
        }

        RebuildTaskListControlOptions();
        var taskRowsChanged = RebuildTaskListRows(force: listContextChanged);
        var settingsChanged = false;
        if (snapshot.WorkspacePath is not null && !WorkspacePathEquals(snapshot.WorkspacePath, _selectedWorkspacePath))
        {
            _selectedWorkspacePath = snapshot.WorkspacePath;
            settingsChanged = true;
        }

        if (snapshot.SelectedProject is not null && _preferredProjectId != snapshot.SelectedProject.Id)
        {
            _preferredProjectId = snapshot.SelectedProject.Id;
            settingsChanged = true;
        }

        if (snapshot.WorkspacePath is not null &&
            !WorkspacePathEquals(snapshot.WorkspacePath, _dismissedWorkspacePath))
        {
            _dismissedWorkspacePath = null;
            if (ServerKeys.IsServerKey(snapshot.WorkspacePath))
            {
                // A server tab keeps the server's name; the synthetic key is not a folder path.
                if (ActiveSourceTab is { Kind: SourceTabKind.Server } activeServerTab)
                {
                    _workspaceName = FindServer(activeServerTab.ServerId!)?.Name ?? activeServerTab.Title;
                }
            }
            else
            {
                _workspaceName = WorkspaceNameFromPath(snapshot.WorkspacePath);
                SyncActiveLocalTabFromSnapshot(snapshot.WorkspacePath, _workspaceName);
            }
        }

        if (settingsChanged ||
            !WorkspacePathEquals(previousWorkspacePath, _selectedWorkspacePath) ||
            previousProjectId != _preferredProjectId)
        {
            SaveSettings();
        }

        OnPropertyChanged(nameof(Projects));
        OnPropertyChanged(nameof(Boards));
        OnPropertyChanged(nameof(HasBoards));
        OnPropertyChanged(nameof(HasProjects));
        OnPropertyChanged(nameof(TaskCardSeriesPrefixes));
        if (taskRowsChanged)
        {
            OnPropertyChanged(nameof(TaskListRows));
        }

        NotifyTaskListChanged();
        OnPropertyChanged(nameof(IsTaskListVisible));
        OnPropertyChanged(nameof(ProjectName));
        OnPropertyChanged(nameof(LogoLetter));
        OnPropertyChanged(nameof(TaskCountText));
        OnPropertyChanged(nameof(DaemonState));
        OnPropertyChanged(nameof(DaemonStatusText));
        OnPropertyChanged(nameof(IsDaemonRunning));
        OnPropertyChanged(nameof(IsDaemonStarting));
        OnPropertyChanged(nameof(IsDaemonStopped));
        NotifyLiveStatusChanged();
        OnPropertyChanged(nameof(ContentMessage));
        OnPropertyChanged(nameof(HasContentMessage));
        if (previousWorkspaceName != _workspaceName || !WorkspacePathEquals(previousWorkspacePath, _selectedWorkspacePath))
        {
            OnPropertyChanged(nameof(HasWorkspace));
            OnPropertyChanged(nameof(WindowTitle));
            OnPropertyChanged(nameof(WorkspaceTabTitle));
            OnPropertyChanged(nameof(ShowLegacyWorkspaceTab));
        }

        NotifyServerGateChanged();
        if (_isServersOverlayOpen)
        {
            RebuildServerItems();
        }

        NotifyBoardChanged();
        NotifyCreateTaskChanged();
        NotifyAdministrationChanged();
    }

    private bool CanRefreshBoard =>
        SelectedSection == AppSection.Boards &&
        _snapshot is
        {
            State: TaskerDaemonState.Running,
            WorkspaceKey: not null,
            SelectedProject: not null,
        } snapshot &&
        string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase);

    private bool RebuildBoardChoices()
    {
        var boards = Boards;
        var previousSelected = _selectedBoardId;
        if (boards.Count == 0)
        {
            _selectedBoardId = null;
        }
        else if (_selectedBoardId is not Guid selectedId ||
                 !boards.Any(board => board.Id == selectedId))
        {
            _selectedBoardId = boards[0].Id;
        }

        _boardChoices = boards
            .Select(board => new BoardChoiceItem(
                board.Id,
                board.Name,
                board.Id == _selectedBoardId,
                SelectBoardCommand))
            .ToArray();
        return previousSelected != _selectedBoardId;
    }

    private async Task RefreshBoardForCurrentProjectAsync(
        CancellationToken cancellationToken = default,
        bool keepBoardVisible = false,
        bool respectCache = false)
    {
        if (!CanRefreshBoard)
        {
            return;
        }

        if (IsBoardDropInteractionActive)
        {
            _liveRefreshPending = true;
            return;
        }

        if (Boards.Count == 0)
        {
            CancelBoardRequest();
            _selectedBoardId = null;
            _boardChoices = [];
            _boardColumns = [];
            _boardData = null;
            _boardName = string.Empty;
            _boardCardsCountText = string.Empty;
            _boardError = string.Empty;
            _boardPhase = BoardPhase.Empty;
            _boardFetchedAt = default;
            ClearBoardLiveDirtyState();
            ResetBoardMoveState();
            NotifyBoardChanged();
            return;
        }

        await LoadBoardAsync(cancellationToken, keepBoardVisible, respectCache);
    }

    private async Task LoadBoardAsync(
        CancellationToken cancellationToken = default,
        bool keepBoardVisible = false,
        bool respectCache = false)
    {
        if (!CanRefreshBoard)
        {
            return;
        }

        if (Boards.Count == 0)
        {
            await RefreshBoardForCurrentProjectAsync(cancellationToken);
            return;
        }

        var snapshot = _snapshot!;
        var project = snapshot.SelectedProject!;
        var workspaceKey = snapshot.WorkspaceKey!;
        if (_selectedBoardId is not Guid selectedId ||
            !Boards.Any(board => board.Id == selectedId))
        {
            _selectedBoardId = Boards[0].Id;
            RebuildBoardChoices();
        }

        var boardId = _selectedBoardId!.Value;
        if (respectCache &&
            _boardPhase == BoardPhase.Ready &&
            _boardData is { } cachedBoard &&
            cachedBoard.Id == boardId &&
            DateTimeOffset.UtcNow - _boardFetchedAt < BoardCacheTtl &&
            _boardDirtyTaskIds.Count == 0 &&
            !_boardPendingScanAll)
        {
            // Re-entering the section with a fresh cache: keep the columns and scroll
            // position, no network round trip until the TTL expires or a live change arrives.
            return;
        }

        CancelBoardRequest();
        var cts = cancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : new CancellationTokenSource();
        _boardCts = cts;
        var quiet = keepBoardVisible && _boardPhase == BoardPhase.Ready;
        if (!quiet)
        {
            _boardPhase = BoardPhase.Loading;
        }

        _boardError = string.Empty;
        NotifyBoardChanged();

        try
        {
            if (_boardSource is null)
            {
                throw new TaskerApiException("Board data is not available");
            }

            var data = await _boardSource.GetBoardPageAsync(
                workspaceKey,
                project.Id,
                boardId,
                BoardColumnFirstPageSize,
                EffectiveBoardQuery,
                cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_boardCts, cts))
            {
                return;
            }

            if (data is null)
            {
                _boardData = null;
                _boardColumns = [];
                _boardName = string.Empty;
                _boardCardsCountText = string.Empty;
                _boardError = string.Format(T(L10nKeys.BoardLoadFailed), T(L10nKeys.BoardMissing));
                _boardPhase = BoardPhase.Error;
                _boardVocabulary = null;
            }
            else
            {
                await LoadBoardVocabularyAsync(cts.Token);

                if (cts.IsCancellationRequested || !ReferenceEquals(_boardCts, cts))
                {
                    return;
                }

                _boardData = data;
                _selectedBoardId = data.Id;
                RebuildBoardChoices();
                ApplyBoardData(data, snapshot);
                _boardError = string.Empty;
                _boardPhase = BoardPhase.Ready;
                _boardFetchedAt = DateTimeOffset.UtcNow;
                ClearBoardLiveDirtyState();
                await UpdateBoardOutsideCountAsync(cts.Token);
                if (cts.IsCancellationRequested || !ReferenceEquals(_boardCts, cts))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (ReferenceEquals(_boardCts, cts))
            {
                _boardPhase = BoardPhase.Idle;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return;
        }
        catch (Exception exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_boardCts, cts))
            {
                return;
            }

            _boardData = null;
            _boardColumns = [];
            _boardName = string.Empty;
            _boardCardsCountText = string.Empty;
            _boardError = string.Format(T(L10nKeys.BoardLoadFailed), exception.Message);
            _boardPhase = BoardPhase.Error;
            _boardVocabulary = null;
        }
        finally
        {
            if (ReferenceEquals(_boardCts, cts))
            {
                _boardCts = null;
                cts.Dispose();
                NotifyBoardChanged();
            }
        }
    }

    private void ApplyBoardData(TaskerBoardData data, TaskerWorkspaceSnapshot snapshot)
    {
        var statusList = snapshot.TaskList is null
            ? Array.Empty<TaskerStatusSummary>()
            : OrderStatuses(snapshot.TaskList);
        var statusById = new Dictionary<Guid, (TaskerStatusSummary Status, int Index)>();
        for (var index = 0; index < statusList.Length; index++)
        {
            statusById[statusList[index].Id] = (statusList[index], index);
        }

        var prefixes = new Dictionary<Guid, string>();
        if (snapshot.TaskList is not null)
        {
            foreach (var series in snapshot.TaskList.Series)
            {
                prefixes[series.Id] = series.Prefix;
            }
        }

        var columns = new List<BoardColumnItem>(data.Columns.Count);
        var totalCards = 0;
        foreach (var column in data.Columns)
        {
            var statuses = CreateBoardStatuses(column, statusById, statusList);

            var cards = new List<BoardCardItem>(column.Tasks.Count);
            foreach (var task in column.Tasks)
            {
                cards.Add(CreateBoardCard(task, statusById, statusList, prefixes));
            }

            var totalCount = column.TotalCount > 0 ? column.TotalCount : cards.Count;
            columns.Add(new BoardColumnItem
            {
                Id = column.Id,
                Name = column.Name,
                CountText = totalCount.ToString(CultureInfo.InvariantCulture),
                TotalCount = totalCount,
                ShowAllLabel = string.Format(T(L10nKeys.BoardShowAll), totalCount),
                LoadMoreCommand = LoadMoreBoardColumnCommand,
                StatusIds = column.StatusIds ?? [],
                Statuses = statuses,
                DropStatuses = column.DropStatuses ?? [],
                Query = column.Query ?? string.Empty,
                Cards = cards,
            });
            totalCards += cards.Count;
        }

        _boardColumns = columns;
        RebuildBoardMoveTargets();
        UpdateBoardMoveAvailability();
        _boardName = data.Name;
        _boardCardsCountText = string.Format(T(L10nKeys.BoardCards), totalCards);
    }

    private BoardCardItem CreateBoardCard(
        TaskerTaskSummary task,
        Dictionary<Guid, (TaskerStatusSummary Status, int Index)> statusById,
        TaskerStatusSummary[] statusList,
        Dictionary<Guid, string> prefixes)
    {
        var hasStatus = statusById.TryGetValue(task.StatusId, out var status);
        var reference = FormatReference(task.SeriesNumbers, task.Id, prefixes);
        return new BoardCardItem
        {
            TaskId = task.Id,
            StatusId = task.StatusId,
            TypeId = task.TypeId,
            StatusSetId = _boardVocabulary?.TaskTypes
                .FirstOrDefault(type => type.Id == task.TypeId)?.StatusSetId,
            Version = task.Version ?? string.Empty,
            CreatedAt = task.CreatedAt ?? task.UpdatedAt,
            Reference = reference,
            Title = task.Title,
            DateText = FormatShortDate(task.UpdatedAt, CurrentLanguage),
            MoveLabel = string.Format(T(L10nKeys.BoardMoveCard), reference, task.Title),
            StatusColorHex = hasStatus ? status.Status.Color : "#8B8F99",
            StatusGlyph = hasStatus
                ? ResolveStatusGlyph(status.Status, status.Index, statusList.Length)
                : TaskStatusGlyph.Named("dashed"),
            OpenCommand = OpenBoardTaskCommand,
        };
    }

    private List<BoardStatusItem> CreateBoardStatuses(
        TaskerBoardColumnData column,
        Dictionary<Guid, (TaskerStatusSummary Status, int Index)> statusById,
        TaskerStatusSummary[] statusList)
    {
        var statuses = new List<BoardStatusItem>(column.StatusIds?.Count ?? 0);
        foreach (var statusId in column.StatusIds ?? [])
        {
            if (statusById.TryGetValue(statusId, out var status))
            {
                statuses.Add(new BoardStatusItem(
                    status.Status.Id,
                    status.Status.Name,
                    status.Status.Color,
                    ResolveStatusGlyph(status.Status, status.Index, statusList.Length)));
            }
            else
            {
                statuses.Add(new BoardStatusItem(
                    statusId,
                    "#" + statusId.ToString("N")[..8],
                    "#8B8F99",
                    TaskStatusGlyph.Named("dashed")));
            }
        }

        return statuses;
    }

    private string? EffectiveBoardQuery =>
        string.IsNullOrWhiteSpace(_boardQuery) ? null : _boardQuery.Trim();

    private static string BoardVocabularyKey(string workspaceKey, Guid projectId) =>
        workspaceKey + "|" + projectId.ToString("N");

    private async Task LoadBoardVocabularyAsync(CancellationToken cancellationToken)
    {
        if (_snapshot is not { WorkspaceKey: { } workspaceKey, SelectedProject: { } project })
        {
            return;
        }

        var key = BoardVocabularyKey(workspaceKey, project.Id);
        if (_boardVocabulary is not null && _boardVocabularyKey == key)
        {
            return;
        }

        TaskerTaskVocabulary? vocabulary = null;
        if (_taskDetailSource is not null)
        {
            try
            {
                vocabulary = await _taskDetailSource.GetTaskVocabularyAsync(workspaceKey, project.Id, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                vocabulary = null;
            }
        }

        _boardVocabulary = vocabulary;
        _boardVocabularyKey = vocabulary is null ? null : key;
    }

    private void ClearBoardLiveDirtyState()
    {
        _boardDirtyTaskIds.Clear();
        _boardPendingScanAll = false;
        _boardPendingFullRefresh = false;
    }

    private static bool BoardDropStatusesEqual(
        IReadOnlyList<TaskerBoardDropStatus>? left,
        IReadOnlyList<TaskerBoardDropStatus>? right)
    {
        var a = left ?? [];
        var b = right ?? [];
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var index = 0; index < a.Count; index++)
        {
            if (a[index] != b[index])
            {
                return false;
            }
        }

        return true;
    }

    [RelayCommand]
    private async Task LoadMoreBoardColumnAsync(Guid columnId)
    {
        if (_boardPhase != BoardPhase.Ready ||
            _boardData is not { } board ||
            _boardSource is not { } source ||
            _snapshot is not { WorkspaceKey: { } workspaceKey, SelectedProject: { } project } ||
            IsBoardDropInteractionActive ||
            _isBoardMoveInProgress)
        {
            return;
        }

        var index = -1;
        for (var i = 0; i < _boardColumns.Count; i++)
        {
            if (_boardColumns[i].Id == columnId)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            return;
        }

        var column = _boardColumns[index];
        if (!column.HasMoreCards || column.IsLoadingMore)
        {
            return;
        }

        var alreadyExpanded = _boardExpandedColumnIds.Contains(columnId);
        _boardExpandedColumnIds.Add(columnId);
        column.IsLoadingMore = true;
        NotifyBoardChanged();
        try
        {
            var dataColumn = board.Columns.FirstOrDefault(item => item.Id == columnId);
            var tasks = new List<TaskerTaskSummary>(dataColumn?.Tasks ?? []);
            var knownIds = tasks.Select(task => task.Id).ToHashSet();
            // Cards may have been appended locally after a page load; rebuild from tasks then
            // top up with the pages that are still missing.
            var statusList = _snapshot?.TaskList is null
                ? Array.Empty<TaskerStatusSummary>()
                : OrderStatuses(_snapshot.TaskList);
            var statusById = new Dictionary<Guid, (TaskerStatusSummary Status, int Index)>();
            for (var statusIndex = 0; statusIndex < statusList.Length; statusIndex++)
            {
                statusById[statusList[statusIndex].Id] = (statusList[statusIndex], statusIndex);
            }

            var prefixes = new Dictionary<Guid, string>();
            if (_snapshot?.TaskList is not null)
            {
                foreach (var series in _snapshot.TaskList.Series)
                {
                    prefixes[series.Id] = series.Prefix;
                }
            }

            var total = Math.Max(column.TotalCount, tasks.Count);
            while (tasks.Count < total)
            {
                var page = await source.GetBoardColumnTasksAsync(
                    workspaceKey,
                    project.Id,
                    board.Id,
                    columnId,
                    EffectiveBoardQuery,
                    tasks.Count,
                    BoardColumnLoadMorePageSize,
                    CancellationToken.None);
                total = page.TotalCount;
                if (page.Tasks.Count == 0)
                {
                    break;
                }

                foreach (var task in page.Tasks)
                {
                    if (knownIds.Add(task.Id))
                    {
                        tasks.Add(task);
                    }
                }

                if (page.Tasks.Count < BoardColumnLoadMorePageSize && tasks.Count < total && page.Offset + page.Tasks.Count >= total)
                {
                    break;
                }
            }

            if (!ReferenceEquals(_boardData, board) || _boardPhase != BoardPhase.Ready)
            {
                return;
            }

            var cards = tasks.Select(task => CreateBoardCard(task, statusById, statusList, prefixes)).ToArray();
            var updatedColumn = CloneBoardColumn(column, cards, Math.Max(total, cards.Length));
            var updated = new List<BoardColumnItem>(_boardColumns.Count);
            for (var i = 0; i < _boardColumns.Count; i++)
            {
                updated.Add(i == index ? updatedColumn : _boardColumns[i]);
            }

            _boardColumns = updated;
            _boardData = board with
            {
                Columns = board.Columns.Select(item => item.Id == columnId
                    ? item with { Tasks = tasks, TotalCount = Math.Max(total, tasks.Count) }
                    : item).ToArray(),
            };
            RebuildBoardMoveTargets();
            UpdateBoardMoveAvailability();
            _boardCardsCountText = string.Format(
                T(L10nKeys.BoardCards),
                _boardColumns.Sum(item => item.Cards.Count));
            _boardFetchedAt = DateTimeOffset.UtcNow;
            NotifyBoardChanged();
        }
        catch (Exception exception)
        {
            _boardMoveMessage = string.Format(T(L10nKeys.BoardLoadFailed), exception.Message);
            _isBoardMoveError = true;
            NotifyBoardChanged();
        }
        finally
        {
            if (ReferenceEquals(_boardData, board))
            {
                column.IsLoadingMore = false;
            }

            if (!alreadyExpanded && _boardExpandedColumnIds.Contains(columnId))
            {
                // Keep the expansion for incremental refreshes only while the board is open.
            }
        }
    }

    private async Task RefreshBoardIncrementallyAsync(
        CancellationToken cancellationToken = default,
        bool scanAllColumns = false)
    {
        if (!CanRefreshBoard ||
            IsBoardDropInteractionActive ||
            _boardPhase != BoardPhase.Ready ||
            _boardData is not { } cached ||
            _boardSource is not { } source ||
            _snapshot is not { WorkspaceKey: { } workspaceKey, SelectedProject: { } project })
        {
            return;
        }

        var boardId = cached.Id;
        var dirtyTaskIds = _boardDirtyTaskIds.ToArray();
        var scan = scanAllColumns || _boardPendingScanAll;
        _boardDirtyTaskIds.Clear();
        _boardPendingScanAll = false;

        CancelBoardRequest();
        var cts = cancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : new CancellationTokenSource();
        _boardCts = cts;
        try
        {
            var info = await source.GetBoardInfoAsync(workspaceKey, project.Id, boardId, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_boardCts, cts))
            {
                return;
            }

            if (info is null)
            {
                _boardData = null;
                _boardColumns = [];
                _boardName = string.Empty;
                _boardCardsCountText = string.Empty;
                _boardError = string.Format(T(L10nKeys.BoardLoadFailed), T(L10nKeys.BoardMissing));
                _boardPhase = BoardPhase.Error;
                _boardVocabulary = null;
                _boardVocabularyKey = null;
                NotifyBoardChanged();
                return;
            }

            var oldColumns = cached.Columns.ToDictionary(column => column.Id);
            var oldVmColumns = _boardColumns.ToDictionary(column => column.Id);
            var columnsToRefresh = new HashSet<Guid>();
            var structureChanged = cached.Name != info.Name ||
                !cached.StatusSetIds.SequenceEqual(info.StatusSetIds) ||
                cached.Columns.Count != info.Columns.Count ||
                info.Columns.Any(column => !oldColumns.ContainsKey(column.Id));
            if (scan || structureChanged)
            {
                columnsToRefresh.UnionWith(info.Columns.Select(column => column.Id));
            }

            foreach (var column in info.Columns)
            {
                if (!oldColumns.TryGetValue(column.Id, out var old) ||
                    old.Name != column.Name ||
                    old.Query != column.Query ||
                    !old.StatusIds.SequenceEqual(column.StatusIds) ||
                    !BoardDropStatusesEqual(old.DropStatuses, column.DropStatuses))
                {
                    columnsToRefresh.Add(column.Id);
                }
            }

            foreach (var taskId in dirtyTaskIds)
            {
                var owner = _boardColumns.FirstOrDefault(column => column.Cards.Any(card => card.TaskId == taskId));
                if (owner is not null)
                {
                    columnsToRefresh.Add(owner.Id);
                }
                else
                {
                    scan = true;
                }
            }

            if (scan)
            {
                columnsToRefresh.UnionWith(info.Columns.Select(column => column.Id));
            }

            var refreshed = new Dictionary<Guid, (List<TaskerTaskSummary> Tasks, int Total)>();
            foreach (var column in info.Columns)
            {
                if (!columnsToRefresh.Contains(column.Id))
                {
                    continue;
                }

                var previousLoaded = oldVmColumns.TryGetValue(column.Id, out var vmColumn)
                    ? vmColumn.Cards.Count
                    : 0;
                var limit = Math.Max(BoardColumnFirstPageSize, previousLoaded);
                var tasks = new List<TaskerTaskSummary>();
                var total = oldColumns.TryGetValue(column.Id, out var oldColumn) ? oldColumn.TotalCount : 0;
                while (tasks.Count < limit)
                {
                    var page = await source.GetBoardColumnTasksAsync(
                        workspaceKey,
                        project.Id,
                        boardId,
                        column.Id,
                        EffectiveBoardQuery,
                        tasks.Count,
                        Math.Min(BoardColumnLoadMorePageSize, limit - tasks.Count),
                        cts.Token);
                    if (cts.IsCancellationRequested || !ReferenceEquals(_boardCts, cts))
                    {
                        return;
                    }

                    total = page.TotalCount;
                    tasks.AddRange(page.Tasks);
                    if (page.Tasks.Count == 0 || tasks.Count >= total)
                    {
                        break;
                    }
                }

                refreshed[column.Id] = (tasks, total);
            }

            var updatedColumns = new List<TaskerBoardColumnData>(info.Columns.Count);
            foreach (var column in info.Columns)
            {
                if (refreshed.TryGetValue(column.Id, out var fresh))
                {
                    updatedColumns.Add(new TaskerBoardColumnData(
                        column.Id,
                        column.Name,
                        column.StatusIds,
                        column.Query,
                        fresh.Tasks,
                        column.DropStatuses ?? [],
                        fresh.Total));
                }
                else if (oldColumns.TryGetValue(column.Id, out var old))
                {
                    updatedColumns.Add(new TaskerBoardColumnData(
                        column.Id,
                        column.Name,
                        column.StatusIds,
                        column.Query,
                        old.Tasks,
                        column.DropStatuses ?? [],
                        old.TotalCount));
                }
                else
                {
                    updatedColumns.Add(new TaskerBoardColumnData(
                        column.Id,
                        column.Name,
                        column.StatusIds,
                        column.Query,
                        [],
                        column.DropStatuses ?? [],
                        0));
                }
            }

            var updated = new TaskerBoardData(
                info.Id,
                info.ProjectId,
                info.Name,
                info.StatusSetIds,
                updatedColumns,
                info.Version ?? string.Empty);
            _boardData = updated;
            _boardName = info.Name;
            RebuildBoardChoices();
            await LoadBoardVocabularyAsync(cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_boardCts, cts))
            {
                return;
            }

            ApplyBoardData(updated, _snapshot!);
            _boardError = string.Empty;
            _boardPhase = BoardPhase.Ready;
            _boardFetchedAt = DateTimeOffset.UtcNow;
            await UpdateBoardOutsideCountAsync(cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_boardCts, cts))
            {
                return;
            }

            NotifyBoardChanged();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            // A quiet refresh keeps the board that is already on screen; restore the dirty
            // hints so the next poll/live tick tries the changed columns again.
            foreach (var taskId in dirtyTaskIds)
            {
                _boardDirtyTaskIds.Add(taskId);
            }

            _boardPendingScanAll |= scan;
        }
        finally
        {
            if (ReferenceEquals(_boardCts, cts))
            {
                _boardCts = null;
                cts.Dispose();
            }
        }
    }

    /// <summary>
    /// Recomputes the move menu of every card from the current columns and drop rules.
    /// The menu, the keyboard command and the pointer drop all share the same status
    /// resolution, so an entry never promises a move the server-facing drop would reject.
    /// </summary>
    private void RebuildBoardMoveTargets()
    {
        IReadOnlyList<BoardColumnItem> columns = _boardColumns;
        foreach (var column in columns)
        {
            foreach (var card in column.Cards)
            {
                card.MoveTargets = BuildBoardMoveTargets(card, column, columns, _boardData);
            }
        }
    }

    private IReadOnlyList<BoardMoveTargetItem> BuildBoardMoveTargets(
        BoardCardItem card,
        BoardColumnItem sourceColumn,
        IReadOnlyList<BoardColumnItem> columns,
        TaskerBoardData? boardData)
    {
        var targets = new List<BoardMoveTargetItem>(columns.Count);
        for (var index = 0; index < columns.Count; index++)
        {
            var column = columns[index];
            if (column.Id == sourceColumn.Id ||
                !TryResolveBoardDropStatus(card, column, boardData, out _))
            {
                continue;
            }

            var label = column.Name;
            var namesakes = 0;
            foreach (var candidate in columns)
            {
                if (string.Equals(candidate.Name, column.Name, StringComparison.OrdinalIgnoreCase))
                {
                    namesakes++;
                }
            }

            if (namesakes > 1)
            {
                // Same-titled columns are told apart by their position on the board:
                // screen readers and the menu itself announce the same unambiguous text.
                label = string.Format(
                    T(L10nKeys.BoardMoveTargetDuplicate),
                    column.Name,
                    index + 1,
                    columns.Count);
            }

            targets.Add(new BoardMoveTargetItem(
                card.TaskId,
                column.Id,
                label,
                MoveBoardCardCommand,
                IsEnabled: true));
        }

        if (targets.Count == 0)
        {
            targets.Add(new BoardMoveTargetItem(
                card.TaskId,
                Guid.Empty,
                T(L10nKeys.BoardNoMoveTargets),
                Command: null,
                IsEnabled: false));
        }

        return targets;
    }

    private void UpdateBoardMoveAvailability()
    {
        foreach (var column in _boardColumns)
        {
            foreach (var card in column.Cards)
            {
                card.IsMoveEnabled = !_isBoardMoveInProgress && card.HasMoveTargets;
            }
        }

        MoveBoardCardCommand.NotifyCanExecuteChanged();
    }

    private void CancelBoardRequest()
    {
        var cts = _boardCts;
        _boardCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private (BoardColumnItem Column, BoardCardItem Card)? FindBoardCard(Guid taskId)
    {
        foreach (var column in _boardColumns)
        {
            foreach (var card in column.Cards)
            {
                if (card.TaskId == taskId)
                {
                    return (column, card);
                }
            }
        }

        return null;
    }

    private void ClearBoardDragState()
    {
        if (_draggingBoardTaskId is Guid taskId && FindBoardCard(taskId) is { } location)
        {
            location.Card.IsDragging = false;
        }

        _draggingBoardTaskId = null;
        foreach (var column in _boardColumns)
        {
            column.IsDropTarget = false;
        }
    }

    private void ResetBoardMoveState()
    {
        _isBoardMoveInProgress = false;
        _draggingBoardTaskId = null;
        _boardMoveMessage = string.Empty;
        _isBoardMoveError = false;
        foreach (var column in _boardColumns)
        {
            column.IsDropTarget = false;
            foreach (var card in column.Cards)
            {
                card.IsDragging = false;
                card.IsMoving = false;
            }
        }

        UpdateBoardMoveAvailability();
    }

    private void ResumeDeferredLiveRefresh()
    {
        if (IsBoardDropInteractionActive || _liveRefreshInProgress || !_liveRefreshPending)
        {
            return;
        }

        _liveRefreshPending = false;
        if (_liveSource is not null)
        {
            ScheduleLiveRefresh();
        }
        else if (SelectedSection == AppSection.Boards && CanRefreshBoard)
        {
            _ = RefreshBoardForCurrentProjectAsync();
        }
    }

    private void ApplyBoardMoveLocally(Guid taskId, Guid targetColumnId, Guid statusId, string version)
    {
        var sourceColumn = _boardColumns.FirstOrDefault(column =>
            column.Cards.Any(card => card.TaskId == taskId));
        var targetColumn = _boardColumns.FirstOrDefault(column => column.Id == targetColumnId);
        if (sourceColumn is null || targetColumn is null)
        {
            return;
        }

        var moved = sourceColumn.Cards.First(card => card.TaskId == taskId);
        moved.StatusId = statusId;
        moved.Version = version;
        if (_snapshot?.TaskList is { } taskList)
        {
            var ordered = OrderStatuses(taskList);
            var index = Array.FindIndex(ordered, status => status.Id == statusId);
            if (index >= 0)
            {
                moved.StatusColorHex = ordered[index].Color;
                moved.StatusGlyph = ResolveStatusGlyph(ordered[index], index, ordered.Length);
            }
        }

        var targetCards = targetColumn.Cards.Where(card => card.TaskId != taskId).ToList();
        var insertIndex = targetCards.FindIndex(card => card.CreatedAt > moved.CreatedAt);
        if (insertIndex < 0)
        {
            insertIndex = targetCards.Count;
        }

        targetCards.Insert(insertIndex, moved);
        var sourceCards = sourceColumn.Cards.Where(card => card.TaskId != taskId).ToArray();
        var updated = new List<BoardColumnItem>(_boardColumns.Count);
        foreach (var column in _boardColumns)
        {
            if (column.Id == sourceColumn.Id)
            {
                updated.Add(CloneBoardColumn(column, sourceCards, Math.Max(0, column.TotalCount - 1)));
            }
            else if (column.Id == targetColumn.Id)
            {
                updated.Add(CloneBoardColumn(column, targetCards.ToArray(), column.TotalCount + 1));
            }
            else
            {
                updated.Add(column);
            }
        }

        _boardColumns = updated;
        RebuildBoardMoveTargets();
        UpdateBoardMoveAvailability();
        _boardCardsCountText = string.Format(
            T(L10nKeys.BoardCards),
            _boardColumns.Sum(column => column.Cards.Count));
    }

    private BoardColumnItem CloneBoardColumn(
        BoardColumnItem column,
        IReadOnlyList<BoardCardItem> cards,
        int? totalCount = null)
    {
        var total = totalCount ?? Math.Max(column.TotalCount, cards.Count);
        return new BoardColumnItem
        {
            Id = column.Id,
            Name = column.Name,
            TotalCount = total,
            ShowAllLabel = string.Format(T(L10nKeys.BoardShowAll), total),
            LoadMoreCommand = LoadMoreBoardColumnCommand,
            StatusIds = column.StatusIds,
            Statuses = column.Statuses,
            DropStatuses = column.DropStatuses,
            Query = column.Query,
            Cards = cards,
            CountText = total.ToString(CultureInfo.InvariantCulture),
            IsDropTarget = false,
        };
    }

    private void NotifyBoardChanged()
    {
        foreach (var propertyName in BoardPropertyNames)
        {
            OnPropertyChanged(propertyName);
        }
    }

    /// <summary>
    /// Server sources use a synthetic srv:// key instead of a filesystem path, so they are
    /// compared verbatim and never passed through Path.GetFullPath.
    /// </summary>
    private static bool WorkspacePathEquals(string? first, string? second)
    {
        if (ServerKeys.IsServerKey(first) || ServerKeys.IsServerKey(second))
        {
            return string.Equals(first, second, StringComparison.Ordinal);
        }

        return PathEquals(first, second);
    }

    private static bool PathEquals(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second))
        {
            return string.IsNullOrWhiteSpace(first) && string.IsNullOrWhiteSpace(second);
        }

        try
        {
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            return string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)),
                comparison);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static string WorkspaceNameFromPath(string path) =>
        DesktopLaunchOptions.NameFromPath(path) ?? path.TrimEnd('/', '\\');

    private bool RebuildTaskListRows(bool force = false, bool keepTreeCache = false)
    {
        var data = _snapshot?.TaskList;
        var language = CurrentLanguage;
        if (!force && ReferenceEquals(data, _rowsSource) && _rowsLanguage == language)
        {
            return false;
        }

        _rowsSource = data;
        _rowsLanguage = language;
        if (_taskListGroupMode == TaskListGroupMode.Tree)
        {
            if (!keepTreeCache)
            {
                InvalidateTaskListTree();
            }

            if (_taskListTreeItems is null)
            {
                _ = EnsureTaskListTreeAsync();
            }
        }

        var rows = BuildTaskListRows(data, language, out var matchedTasks);
        _taskListMatchedTaskCount = matchedTasks;
        if (rows.Count == _taskListRows.Count && rows.SequenceEqual(_taskListRows))
        {
            return false;
        }

        _taskListRows = rows;
        return true;
    }

    private void InvalidateTaskListTree()
    {
        _taskListTreeItems = null;
        _taskListTreeKey = null;
        _taskListTreeTotal = 0;
        _taskListTreeLoading = false;
        _taskListTreeGeneration++;
    }

    private async Task EnsureTaskListTreeAsync()
    {
        if (_taskListGroupMode != TaskListGroupMode.Tree ||
            _taskListTreeLoading ||
            _taskTreeSource is not { } source ||
            _snapshot is not
            {
                WorkspaceKey: { } workspaceKey,
                SelectedProject: { } project,
            })
        {
            return;
        }

        var query = BuildCurrentServerTaskListQuery();
        var key = workspaceKey + "|" + project.Id.ToString("N") + "|" + ServerTaskListQueryKey(query);
        if (_taskListTreeKey == key && _taskListTreeItems is not null)
        {
            return;
        }

        var generation = _taskListTreeGeneration;
        _taskListTreeKey = key;
        _taskListTreeLoading = true;
        OnPropertyChanged(nameof(IsTaskListTreeLoading));
        try
        {
            const int pageSize = 500;
            var items = new List<TaskerTaskTreeItem>();
            var offset = 0;
            var total = 0;
            while (true)
            {
                var page = await source.GetTaskTreeAsync(
                    workspaceKey,
                    project.Id,
                    query,
                    offset,
                    pageSize,
                    CancellationToken.None);
                if (generation != _taskListTreeGeneration)
                {
                    return;
                }

                if (page is null)
                {
                    items = [];
                    total = 0;
                    break;
                }

                total = page.TotalCount;
                items.AddRange(page.Items);
                offset += pageSize;
                if (page.Items.Count == 0 || offset >= page.TopLevelCount)
                {
                    break;
                }
            }

            if (generation != _taskListTreeGeneration)
            {
                return;
            }

            _taskListTreeItems = items;
            _taskListTreeTotal = total;
            _taskListTreeKey = key;
        }
        catch (Exception)
        {
            if (generation == _taskListTreeGeneration)
            {
                _taskListTreeItems = [];
                _taskListTreeTotal = 0;
            }
        }
        finally
        {
            if (generation == _taskListTreeGeneration)
            {
                _taskListTreeLoading = false;
                RebuildTaskListRows(force: true, keepTreeCache: true);
                NotifyTaskListChanged();
            }
        }
    }

    private IReadOnlyList<TaskListRow> BuildTaskListRows(
        TaskerTaskListData? data,
        Language language,
        out int matchedTasks)
    {
        matchedTasks = 0;
        if (data is null || data.Statuses.Count == 0)
        {
            return [];
        }

        var orderedStatuses = OrderStatuses(data);
        var statusIndex = new Dictionary<Guid, int>();
        for (var index = 0; index < orderedStatuses.Length; index++)
        {
            statusIndex[orderedStatuses[index].Id] = index;
        }

        var statusById = orderedStatuses.ToDictionary(status => status.Id);

        var prefixes = new Dictionary<Guid, string>();
        foreach (var series in data.Series)
        {
            prefixes[series.Id] = series.Prefix;
        }

        var typeNames = new Dictionary<Guid, string>();
        var fieldDefinitions = new Dictionary<Guid, TaskerFieldDefinition>();
        var enumerations = new Dictionary<Guid, TaskerFieldEnum>();
        if (_listVocabulary is { } vocabulary)
        {
            foreach (var type in vocabulary.TaskTypes)
            {
                typeNames[type.Id] = type.Name;
            }

            foreach (var field in vocabulary.Fields)
            {
                fieldDefinitions[field.Id] = field;
            }

            foreach (var enumeration in vocabulary.Enums)
            {
                enumerations[enumeration.Id] = enumeration;
            }
        }

        var rows = new List<TaskListRow>();
        if (_taskListGroupMode == TaskListGroupMode.Tree)
        {
            if (_taskListTreeItems is not { } treeItems)
            {
                return [];
            }

            matchedTasks = _taskListTreeTotal;
            var ancestors = new List<(int Depth, Guid TaskId)>();
            int? hiddenAboveDepth = null;
            foreach (var item in treeItems)
            {
                if (hiddenAboveDepth is int hiddenDepth && item.Depth > hiddenDepth)
                {
                    continue;
                }

                hiddenAboveDepth = null;
                while (ancestors.Count > 0 && ancestors[^1].Depth >= item.Depth)
                {
                    ancestors.RemoveAt(ancestors.Count - 1);
                }

                var hasChildren = item.TreeChildCount > 0;
                var repeatsAncestor = hasChildren &&
                    ancestors.Any(ancestor => ancestor.TaskId == item.Task.Id);
                var expanded = hasChildren &&
                    _expandedTreeNodes.Contains(item.Task.Id) &&
                    !repeatsAncestor;
                var row = BuildTaskListTaskRow(
                    item.Task,
                    statusById,
                    statusIndex,
                    orderedStatuses.Length,
                    language,
                    prefixes,
                    typeNames,
                    fieldDefinitions,
                    enumerations);
                rows.Add(row with
                {
                    Depth = item.Depth,
                    HasTreeChildren = hasChildren,
                    IsRepeated = item.Repeated,
                    IsExpanded = expanded,
                });
                if (hasChildren)
                {
                    if (expanded)
                    {
                        ancestors.Add((item.Depth, item.Task.Id));
                    }
                    else
                    {
                        hiddenAboveDepth = item.Depth;
                    }
                }
            }

            return rows;
        }

        var filtered = data.Tasks
            .Where(task => MatchesTaskListFilters(task, prefixes, typeNames, fieldDefinitions, enumerations))
            .ToList();
        matchedTasks = _taskListServerResultApplied || !HasActiveTaskListControls
            ? data.TotalTasks
            : filtered.Count;
        if (filtered.Count == 0)
        {
            return [];
        }

        if (_taskListGroupMode == TaskListGroupMode.None)
        {
            foreach (var task in SortTaskListTasks(filtered, statusIndex, prefixes, typeNames))
            {
                rows.Add(BuildTaskListTaskRow(
                    task,
                    statusById,
                    statusIndex,
                    orderedStatuses.Length,
                    language,
                    prefixes,
                    typeNames,
                    fieldDefinitions,
                    enumerations));
            }

            return rows;
        }

        if (_taskListGroupMode == TaskListGroupMode.Status)
        {
            for (var orderedIndex = 0; orderedIndex < orderedStatuses.Length; orderedIndex++)
            {
                var status = orderedStatuses[orderedIndex];
                var groupTasks = filtered.Where(task => task.StatusId == status.Id).ToList();
                if (groupTasks.Count == 0)
                {
                    continue;
                }

                var glyph = ResolveStatusGlyph(status, orderedIndex, orderedStatuses.Length);
                var groupKey = "status:" + status.Id.ToString("N");
                var expanded = !_collapsedTaskGroups.Contains(groupKey);
                rows.Add(BuildTaskListGroupRow(groupKey, status.Name, groupTasks.Count, glyph, status.Color, expanded, status.Id));
                if (!expanded)
                {
                    continue;
                }

                foreach (var task in SortTaskListTasks(groupTasks, statusIndex, prefixes, typeNames))
                {
                    rows.Add(BuildTaskListTaskRow(
                        task,
                        status.Color,
                        glyph,
                        language,
                        prefixes,
                        typeNames,
                        fieldDefinitions,
                        enumerations));
                }
            }

            return rows;
        }

        if (_taskListGroupMode == TaskListGroupMode.Series)
        {
            // Like the macOS series filter, a task belongs to every series it is numbered in.
            // A task with several series is listed under each of its known series (never twice
            // in the same group); tasks without any known series go to the trailing "No series".
            var knownSeriesIds = data.Series.Select(series => series.Id).ToHashSet();
            var groups = new List<(TaskerSeriesSummary? Series, string Key, string Title)>();
            foreach (var series in data.Series)
            {
                groups.Add((series, "series:" + series.Id.ToString("N"), series.Prefix));
            }

            groups.Add((null, "series:none", T(L10nKeys.TaskListGroupNoSeries)));
            foreach (var group in groups)
            {
                var groupTasks = group.Series is { } series
                    ? filtered.Where(task => task.SeriesNumbers.Any(number => number.SeriesId == series.Id)).ToList()
                    : filtered.Where(task => !task.SeriesNumbers.Any(number => knownSeriesIds.Contains(number.SeriesId))).ToList();
                if (groupTasks.Count == 0)
                {
                    continue;
                }

                var expanded = !_collapsedTaskGroups.Contains(group.Key);
                rows.Add(BuildTaskListGroupRow(
                    group.Key,
                    group.Title,
                    groupTasks.Count,
                    TaskStatusGlyph.Named("dashed"),
                    "#8B8F99",
                    expanded));
                if (!expanded)
                {
                    continue;
                }

                foreach (var task in SortTaskListTasks(groupTasks, statusIndex, prefixes, typeNames))
                {
                    rows.Add(BuildTaskListTaskRow(
                        task,
                        statusById,
                        statusIndex,
                        orderedStatuses.Length,
                        language,
                        prefixes,
                        typeNames,
                        fieldDefinitions,
                        enumerations));
                }
            }

            return rows;
        }

        var dateGroups = filtered
            .GroupBy(task => DateOnly.FromDateTime(TaskListCreatedAt(task).ToLocalTime().Date))
            .OrderByDescending(group => group.Key);
        foreach (var dateGroup in dateGroups)
        {
            var groupTasks = dateGroup.ToList();
            var groupKey = "date:" + dateGroup.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var expanded = !_collapsedTaskGroups.Contains(groupKey);
            rows.Add(BuildTaskListGroupRow(
                groupKey,
                FormatTaskListGroupDate(dateGroup.Key.ToDateTime(TimeOnly.MinValue), language),
                groupTasks.Count,
                TaskStatusGlyph.Named("dashed"),
                "#8B8F99",
                expanded));
            if (!expanded)
            {
                continue;
            }

            foreach (var task in SortTaskListTasks(groupTasks, statusIndex, prefixes, typeNames))
            {
                rows.Add(BuildTaskListTaskRow(
                    task,
                    statusById,
                    statusIndex,
                    orderedStatuses.Length,
                    language,
                    prefixes,
                    typeNames,
                    fieldDefinitions,
                    enumerations));
            }
        }

        return rows;
    }

    private static TaskListRow BuildTaskListGroupRow(
        string groupKey,
        string title,
        int count,
        TaskStatusGlyph glyph,
        string colorHex,
        bool expanded,
        Guid? statusId = null)
    {
        return new TaskListRow(
            IsGroup: true,
            IsTask: false,
            Height: 34,
            DividerOpacity: 1,
            Title: title,
            Reference: string.Empty,
            DateText: string.Empty,
            CountText: count.ToString(CultureInfo.InvariantCulture),
            StatusColorHex: colorHex,
            Glyph: glyph,
            StatusId: statusId,
            GroupKey: groupKey,
            IsExpanded: expanded);
    }

    private TaskListRow BuildTaskListTaskRow(
        TaskerTaskSummary task,
        IReadOnlyDictionary<Guid, TaskerStatusSummary> statuses,
        IReadOnlyDictionary<Guid, int> statusIndex,
        int statusCount,
        Language language,
        IReadOnlyDictionary<Guid, string> prefixes,
        IReadOnlyDictionary<Guid, string> typeNames,
        IReadOnlyDictionary<Guid, TaskerFieldDefinition> fields,
        IReadOnlyDictionary<Guid, TaskerFieldEnum> enums)
    {
        if (statuses.TryGetValue(task.StatusId, out var status))
        {
            var index = statusIndex.TryGetValue(task.StatusId, out var found) ? found : 0;
            return BuildTaskListTaskRow(
                task,
                status.Color,
                ResolveStatusGlyph(status, index, statusCount),
                language,
                prefixes,
                typeNames,
                fields,
                enums);
        }

        return BuildTaskListTaskRow(
            task,
            "#8B8F99",
            TaskStatusGlyph.Named("dashed"),
            language,
            prefixes,
            typeNames,
            fields,
            enums);
    }

    private static TaskListRow BuildTaskListTaskRow(
        TaskerTaskSummary task,
        string statusColorHex,
        TaskStatusGlyph glyph,
        Language language,
        IReadOnlyDictionary<Guid, string> prefixes,
        IReadOnlyDictionary<Guid, string> typeNames,
        IReadOnlyDictionary<Guid, TaskerFieldDefinition> fields,
        IReadOnlyDictionary<Guid, TaskerFieldEnum> enums)
    {
        var chips = BuildTaskListChips(task, typeNames, fields, enums);
        return new TaskListRow(
            IsGroup: false,
            IsTask: true,
            Height: chips.Count > 0 ? 56 : 38,
            DividerOpacity: 0.55,
            Title: task.Title,
            Reference: FormatReference(task, prefixes),
            DateText: FormatShortDate(task.UpdatedAt, language),
            CountText: string.Empty,
            StatusColorHex: statusColorHex,
            Glyph: glyph,
            TaskId: task.Id,
            StatusId: task.StatusId,
            Chips: chips.Count > 0 ? chips : null);
    }

    private static readonly string[] TaskListTagPalette =
    [
        "#8993A4", "#2684FF", "#F5A623", "#DE350B",
        "#9B59B6", "#36B37E", "#E0568A", "#17A2B8",
    ];

    private static List<TaskListChip> BuildTaskListChips(
        TaskerTaskSummary task,
        IReadOnlyDictionary<Guid, string> typeNames,
        IReadOnlyDictionary<Guid, TaskerFieldDefinition> fields,
        IReadOnlyDictionary<Guid, TaskerFieldEnum> enums)
    {
        var chips = new List<TaskListChip>();
        // macOS TaskListColumns has the type column off by default: rows show the status glyph,
        // key, title and date, while field values stay as compact chips.
        if (task.Fields is not { Count: > 0 })
        {
            return chips;
        }

        var orderedFieldIds = new List<Guid>();
        foreach (var definition in fields.Values)
        {
            if (task.Fields.Any(field => field.FieldId == definition.Id))
            {
                orderedFieldIds.Add(definition.Id);
            }
        }

        foreach (var field in task.Fields)
        {
            if (!orderedFieldIds.Contains(field.FieldId))
            {
                orderedFieldIds.Add(field.FieldId);
            }
        }

        const int maxFieldChips = 3;
        var fieldChips = 0;
        foreach (var fieldId in orderedFieldIds)
        {
            if (fieldChips >= maxFieldChips)
            {
                break;
            }

            if (!fields.TryGetValue(fieldId, out var definition))
            {
                continue;
            }

            var value = task.Fields.FirstOrDefault(field => field.FieldId == fieldId);
            var values = value?.Values.Where(item => !string.IsNullOrWhiteSpace(item)).ToArray() ?? [];
            if (values.Length == 0)
            {
                continue;
            }

            if (definition.Type == "enum")
            {
                var enumeration = definition.EnumId is Guid enumId && enums.TryGetValue(enumId, out var found)
                    ? found
                    : null;
                foreach (var raw in values)
                {
                    if (fieldChips >= maxFieldChips)
                    {
                        break;
                    }

                    var index = -1;
                    var text = raw;
                    if (enumeration is not null)
                    {
                        for (var itemIndex = 0; itemIndex < enumeration.Values.Count; itemIndex++)
                        {
                            var item = enumeration.Values[itemIndex];
                            if (string.Equals(item.Id.ToString("D"), raw, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(item.Name, raw, StringComparison.OrdinalIgnoreCase))
                            {
                                index = itemIndex;
                                text = item.Name;
                                break;
                            }
                        }
                    }

                    chips.Add(new TaskListChip(
                        text,
                        TaskListTagPalette[(Math.Max(index, 0) + 1) % TaskListTagPalette.Length],
                        true));
                    fieldChips++;
                }
            }
            else if (definition.Type == "bool")
            {
                if (values.Any(item => string.Equals(item, "true", StringComparison.OrdinalIgnoreCase)))
                {
                    chips.Add(new TaskListChip(definition.Name, TaskListTagPalette[0], true));
                    fieldChips++;
                }
            }
            else
            {
                foreach (var raw in values)
                {
                    if (fieldChips >= maxFieldChips)
                    {
                        break;
                    }

                    var text = definition.Type is "int" or "float" ? $"{definition.Name} {raw}" : raw;
                    chips.Add(new TaskListChip(text, TaskListTagPalette[0], true));
                    fieldChips++;
                }
            }
        }

        return chips;
    }

    private bool MatchesTaskListFilters(
        TaskerTaskSummary task,
        IReadOnlyDictionary<Guid, string> prefixes,
        IReadOnlyDictionary<Guid, string> typeNames,
        IReadOnlyDictionary<Guid, TaskerFieldDefinition> fields,
        IReadOnlyDictionary<Guid, TaskerFieldEnum> enums)
    {
        if (_taskListServerResultApplied)
        {
            return true;
        }

        if (_taskListStatusFilterId is Guid statusId && task.StatusId != statusId)
        {
            return false;
        }

        if (_taskListTypeFilterId is Guid typeId && task.TypeId != typeId)
        {
            return false;
        }

        var query = _appliedTaskListSearchQuery;
        if (query.Length == 0)
        {
            return true;
        }

        if (task.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            FormatReference(task, prefixes).Contains(query, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrEmpty(task.Description) &&
             task.Description.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
            (typeNames.TryGetValue(task.TypeId, out var typeName) &&
             typeName.Contains(query, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (task.Fields is not { Count: > 0 })
        {
            return false;
        }

        foreach (var field in task.Fields)
        {
            fields.TryGetValue(field.FieldId, out var definition);
            if (definition is not null && definition.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            foreach (var value in field.Values)
            {
                if (value.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (definition?.EnumId is Guid enumId &&
                    enums.TryGetValue(enumId, out var enumeration) &&
                    enumeration.Values.Any(item =>
                        item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(item.Id.ToString("D"), value, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The list groups and sorts by creation time; payloads without it fall back to the update time.</summary>
    private static DateTimeOffset TaskListCreatedAt(TaskerTaskSummary task) =>
        task.CreatedAt ?? task.UpdatedAt;

    private IReadOnlyList<TaskerTaskSummary> SortTaskListTasks(
        IReadOnlyList<TaskerTaskSummary> tasks,
        IReadOnlyDictionary<Guid, int> statusIndex,
        IReadOnlyDictionary<Guid, string> prefixes,
        IReadOnlyDictionary<Guid, string> typeNames)
    {
        if (_taskListServerResultApplied || _taskListSortKeys.Count == 0)
        {
            return tasks;
        }

        var sorted = tasks.ToList();
        var keys = _taskListSortKeys.ToArray();
        var fields = _listVocabulary?.Fields ?? [];
        var enums = _listVocabulary?.Enums ?? [];
        sorted.Sort((left, right) =>
        {
            foreach (var sortKey in keys)
            {
                var key = sortKey.Key;
                if (IsBuiltInTaskListSortKey(key))
                {
                    var primary = CompareBuiltInTaskListSort(
                        left,
                        right,
                        key.ToLowerInvariant(),
                        statusIndex,
                        prefixes,
                        typeNames);
                    if (primary != 0)
                    {
                        return sortKey.Descending ? -primary : primary;
                    }

                    continue;
                }

                var leftHasValue = TryGetTaskListSortField(
                    left, key, fields, enums, out var leftValue, out var leftType, out var leftEnum);
                var rightHasValue = TryGetTaskListSortField(
                    right, key, fields, enums, out var rightValue, out var rightType, out var rightEnum);
                if (leftHasValue != rightHasValue)
                {
                    // A task without a value stays at the end regardless of the direction.
                    return leftHasValue ? -1 : 1;
                }

                if (!leftHasValue)
                {
                    continue;
                }

                var fieldComparison = CompareTaskListSortFieldValues(
                    leftValue!,
                    rightValue!,
                    leftType!,
                    leftEnum);
                if (fieldComparison != 0)
                {
                    return sortKey.Descending ? -fieldComparison : fieldComparison;
                }
            }

            var fallback = string.Compare(left.Title, right.Title, StringComparison.OrdinalIgnoreCase);
            return fallback != 0 ? fallback : left.Id.CompareTo(right.Id);
        });
        return sorted;
    }

    private static bool IsBuiltInTaskListSortKey(string key) =>
        key.ToLowerInvariant() is "status" or "type" or "title" or "created" or "updated" or "series";

    private static int CompareBuiltInTaskListSort(
        TaskerTaskSummary left,
        TaskerTaskSummary right,
        string key,
        IReadOnlyDictionary<Guid, int> statusIndex,
        IReadOnlyDictionary<Guid, string> prefixes,
        IReadOnlyDictionary<Guid, string> typeNames) => key switch
        {
            "title" => string.Compare(left.Title, right.Title, StringComparison.OrdinalIgnoreCase),
            "created" => TaskListCreatedAt(left).CompareTo(TaskListCreatedAt(right)),
            "updated" => left.UpdatedAt.CompareTo(right.UpdatedAt),
            "status" => (statusIndex.TryGetValue(left.StatusId, out var leftIndex) ? leftIndex : int.MaxValue)
                .CompareTo(statusIndex.TryGetValue(right.StatusId, out var rightIndex) ? rightIndex : int.MaxValue),
            "type" => string.Compare(
                typeNames.GetValueOrDefault(left.TypeId) ?? string.Empty,
                typeNames.GetValueOrDefault(right.TypeId) ?? string.Empty,
                StringComparison.OrdinalIgnoreCase),
            "series" => CompareTaskListReferences(
                FormatReference(left, prefixes),
                FormatReference(right, prefixes)),
            _ => 0,
        };

    private static bool TryGetTaskListSortField(
        TaskerTaskSummary task,
        string fieldName,
        IReadOnlyList<TaskerFieldDefinition> fields,
        IReadOnlyList<TaskerFieldEnum> enums,
        out string? value,
        out TaskerFieldDefinition? definition,
        out TaskerFieldEnum? enumeration)
    {
        definition = fields.FirstOrDefault(field =>
            string.Equals(field.Name, fieldName, StringComparison.OrdinalIgnoreCase));
        enumeration = definition?.EnumId is Guid enumId
            ? enums.FirstOrDefault(item => item.Id == enumId)
            : null;
        value = null;
        if (definition is null)
        {
            return false;
        }

        var resolvedDefinition = definition;
        var stored = task.Fields?.FirstOrDefault(field => field.FieldId == resolvedDefinition.Id);
        if (stored is null || stored.Values.Count == 0)
        {
            return false;
        }

        value = stored.Values[0];
        return true;
    }

    private static int CompareTaskListSortFieldValues(
        string left,
        string right,
        TaskerFieldDefinition definition,
        TaskerFieldEnum? enumeration)
    {
        var type = definition.Type.ToLowerInvariant();
        switch (type)
        {
            case "int":
                if (long.TryParse(left, NumberStyles.Integer, CultureInfo.InvariantCulture, out var leftInt) &&
                    long.TryParse(right, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rightInt))
                {
                    return leftInt.CompareTo(rightInt);
                }

                break;
            case "float":
                if (double.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out var leftFloat) &&
                    double.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out var rightFloat))
                {
                    return leftFloat.CompareTo(rightFloat);
                }

                break;
            case "date":
                if (DateTimeOffset.TryParse(left, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var leftDate) &&
                    DateTimeOffset.TryParse(right, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var rightDate))
                {
                    return leftDate.CompareTo(rightDate);
                }

                break;
            case "bool":
                if (bool.TryParse(left, out var leftBool) && bool.TryParse(right, out var rightBool))
                {
                    return leftBool.CompareTo(rightBool);
                }

                break;
            case "enum":
                if (enumeration is not null)
                {
                    int Index(string raw)
                    {
                        for (var i = 0; i < enumeration.Values.Count; i++)
                        {
                            var candidate = enumeration.Values[i];
                            if (string.Equals(candidate.Name, raw, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(candidate.Id.ToString("D"), raw, StringComparison.OrdinalIgnoreCase))
                            {
                                return i;
                            }
                        }

                        return int.MaxValue;
                    }

                    return Index(left).CompareTo(Index(right));
                }

                break;
        }

        return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static int CompareTaskListReferences(string left, string right)
    {
        var leftIndex = 0;
        var rightIndex = 0;
        while (leftIndex < left.Length && rightIndex < right.Length)
        {
            if (char.IsDigit(left[leftIndex]) && char.IsDigit(right[rightIndex]))
            {
                var leftStart = leftIndex;
                while (leftIndex < left.Length && char.IsDigit(left[leftIndex]))
                {
                    leftIndex++;
                }

                var rightStart = rightIndex;
                while (rightIndex < right.Length && char.IsDigit(right[rightIndex]))
                {
                    rightIndex++;
                }

                var leftNumber = left.AsSpan(leftStart, leftIndex - leftStart).TrimStart('0');
                var rightNumber = right.AsSpan(rightStart, rightIndex - rightStart).TrimStart('0');
                if (leftNumber.Length != rightNumber.Length)
                {
                    return leftNumber.Length.CompareTo(rightNumber.Length);
                }

                var digits = leftNumber.SequenceCompareTo(rightNumber);
                if (digits != 0)
                {
                    return digits;
                }
            }
            else
            {
                var comparison = char.ToUpperInvariant(left[leftIndex]).CompareTo(char.ToUpperInvariant(right[rightIndex]));
                if (comparison != 0)
                {
                    return comparison;
                }

                leftIndex++;
                rightIndex++;
            }
        }

        return (left.Length - leftIndex).CompareTo(right.Length - rightIndex);
    }

    private static string FormatTaskListGroupDate(DateTime date, Language language)
    {
        var culture = CultureInfo.GetCultureInfo(language == Language.Ru ? "ru-RU" : "en-US");
        return language == Language.Ru
            ? date.ToString("d MMM yyyy", culture)
            : date.ToString("MMM d, yyyy", culture);
    }

    private static readonly string[] TaskListPropertyNames =
    [
        nameof(TaskListRows),
        nameof(IsTaskListVisible),
        nameof(ContentMessage),
        nameof(HasContentMessage),
        nameof(TaskListSearchQuery),
        nameof(HasTaskListSearchText),
        nameof(HasActiveTaskListFilters),
        nameof(ShowTaskListFiltersButton),
        nameof(HasActiveTaskListControls),
        nameof(ShowTaskListEmptyResult),
        nameof(TaskListEmptyResultText),
        nameof(TaskListLoadingLabel),
        nameof(TaskListFoundText),
        nameof(HasTaskListFoundText),
        nameof(TaskListSortOptions),
        nameof(TaskListGroupOptions),
        nameof(TaskListStatusFilterOptions),
        nameof(TaskListTypeFilterOptions),
        nameof(TaskListSortLabel),
        nameof(TaskListGroupLabel),
        nameof(TaskListStatusFilterLabel),
        nameof(TaskListTypeFilterLabel),
        nameof(TaskListFilterCountText),
        nameof(TaskListClearFiltersLabel),
        nameof(TaskListSearchPlaceholder),
        nameof(TaskListSearchClearHelp),
        nameof(TaskListLoadedCount),
        nameof(TaskListTotalCount),
        nameof(HasMoreTaskListTasks),
        nameof(IsLoadingMoreTasks),
        nameof(CanLoadMoreTaskList),
        nameof(ShowTaskListPagination),
        nameof(TaskListPaginationText),
        nameof(TaskListLoadMoreLabel),
        nameof(TaskListLoadMoreError),
        nameof(HasTaskListLoadMoreError),
        nameof(IsLiveConnected),
        nameof(CanUseTaskListServerQuery),
        nameof(TaskListQueryLabel),
        nameof(TaskListQueryPlaceholder),
        nameof(TaskListQueryApplyLabel),
        nameof(TaskListQueryClearLabel),
        nameof(TaskListQueryText),
        nameof(HasTaskListQueryDraft),
        nameof(HasAppliedTaskListTaskQuery),
        nameof(HasTaskListQueryError),
        nameof(TaskListQueryError),
        nameof(HasTaskListQuerySort),
        nameof(HasActiveTaskListSort),
        nameof(ShowTaskListSortPill),
        nameof(TaskListActiveSortLabel),
        nameof(TaskListSortButtonLabel),
        nameof(TaskListSortToggleHelp),
        nameof(TaskListSortRemoveHelp),
        nameof(TaskListSortPills),
        nameof(IsTaskListSortPopoverOpen),
        nameof(TaskListSortSearch),
        nameof(TaskListSortFieldOptions),
        nameof(HasTaskListSortFieldOptions),
        nameof(TaskListSortHintText),
        nameof(TaskListSortSearchPlaceholder),
        nameof(TaskListSortResetLabel),
        nameof(TaskListSortEmptyText),
        nameof(TaskListViewTitle),
        nameof(TaskListViewGroupsLabel),
        nameof(TaskListViewFlatLabel),
        nameof(TaskListViewTreeLabel),
        nameof(IsTaskListGroupedByStatus),
        nameof(IsTaskListFlat),
        nameof(IsTaskListTree),
        nameof(CanUseTaskListTree),
        nameof(IsTaskListTreeLoading),
        nameof(IsTaskListFiltersPopoverOpen),
        nameof(TaskListFiltersButtonLabel),
        nameof(TaskListFiltersTitle),
        nameof(TaskListFiltersCloseLabel),
        nameof(SidebarSearchLabel),
        nameof(SidebarSearchShortcutText),
        nameof(CanChangeTaskListSort),
        nameof(TaskListSortLockedHint),
        nameof(CanApplyTaskListQuery),
        nameof(HasTaskListQueryClearable),
        nameof(IsTaskListServerQueryLoading),
        nameof(TaskListFieldFilters),
        nameof(HasTaskListFieldFilters),
        nameof(TaskListFieldFilterButtonLabel),
        nameof(TaskListFieldFilterTitle),
        nameof(TaskListFieldFilterFieldLabel),
        nameof(TaskListFieldFilterOperatorLabel),
        nameof(TaskListFieldFilterValueLabel),
        nameof(TaskListFieldFilterValuePlaceholder),
        nameof(TaskListFieldFilterAddLabel),
        nameof(TaskListFieldFilterRemoveLabel),
        nameof(TaskListFieldFilterNoFieldsText),
        nameof(TaskListFieldFilterPresenceHint),
        nameof(TaskListFieldFilterFieldOptions),
        nameof(SelectedTaskListFieldFilterField),
        nameof(TaskListFieldFilterOperatorOptions),
        nameof(SelectedTaskListFieldFilterOperator),
        nameof(TaskListFieldFilterValueDraft),
        nameof(TaskListFieldFilterError),
        nameof(HasTaskListFieldFilterError),
        nameof(IsTaskListFieldFilterValueVisible),
        nameof(CanAddTaskListFieldFilter),
        nameof(CanFilterTaskListByField),
        nameof(IsTaskListFieldFilterEditorOpen),
        nameof(TaskListQueryCursor),
        nameof(TaskListQuerySuggestions),
        nameof(IsTaskListQuerySuggestionOpen),
        nameof(SelectedTaskListQuerySuggestionIndex),
        nameof(TaskListQueryHintText),
        nameof(TaskListQueryErrors),
        nameof(TaskListFieldFilterValueOptions),
        nameof(SelectedTaskListFieldFilterValueOption),
        nameof(IsTaskListFieldFilterChoiceField),
        nameof(IsTaskListFieldFilterChoiceVisible),
        nameof(IsTaskListFieldFilterDateField),
        nameof(IsTaskListFieldFilterDateVisible),
        nameof(TaskListFieldFilterDateValue),
        nameof(IsTaskListFieldFilterTextValueVisible),
    ];

    private void ApplyTaskListControlChange()
    {
        RebuildTaskListControlOptions();
        if (_taskListQuerySource is not null)
        {
            NotifyTaskListChanged();
            SaveTaskListState();
            if (HasActiveServerTaskListCriteria)
            {
                TriggerTaskListServerQuery();
            }
            else
            {
                RestoreUnfilteredTaskListForServerQuery();
            }

            return;
        }

        RebuildTaskListRows(force: true);
        NotifyTaskListChanged();
        SaveTaskListState();
    }

    private void ApplyTaskListViewChange()
    {
        RebuildTaskListControlOptions();
        RebuildTaskListRows(force: true);
        NotifyTaskListChanged();
        SaveTaskListState();
    }

    private void NotifyTaskListChanged()
    {
        foreach (var propertyName in TaskListPropertyNames)
        {
            OnPropertyChanged(propertyName);
        }
    }

    private void ScheduleTaskListSearch(string text)
    {
        CancelTaskSearchDebounce();
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            ApplyTaskListSearch(string.Empty);
            return;
        }

        if (_taskSearchDebounce <= TimeSpan.Zero)
        {
            ApplyTaskListSearch(trimmed);
            return;
        }

        var cts = new CancellationTokenSource();
        _taskSearchCts = cts;
        _ = DebounceTaskListSearchAsync(trimmed, cts);
    }

    private async Task DebounceTaskListSearchAsync(string query, CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(_taskSearchDebounce, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_taskSearchCts, cts))
            {
                return;
            }

            ApplyTaskListSearch(query);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_taskSearchCts, cts))
            {
                _taskSearchCts = null;
                cts.Dispose();
            }
        }
    }

    private void ApplyTaskListSearch(string value)
    {
        var trimmed = value.Trim();
        if (string.Equals(_appliedTaskListSearchQuery, trimmed, StringComparison.Ordinal))
        {
            // The raw query text may still have changed (for example it was cleared to spaces).
            SaveTaskListState();
            return;
        }

        _appliedTaskListSearchQuery = trimmed;
        if (_taskListQuerySource is not null)
        {
            ApplyTaskListControlChange();
            return;
        }

        RebuildTaskListRows(force: true);
        NotifyTaskListChanged();
        SaveTaskListState();
    }

    private void CancelTaskSearchDebounce()
    {
        var cts = _taskSearchCts;
        _taskSearchCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void RebuildTaskListControlOptions()
    {
        bool ActiveSort(TaskListSortMode mode)
        {
            var key = TaskListSortKeyForMode(mode);
            return key is not null &&
                   _taskListSortKeys.Any(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
        }

        _taskListSortOptions =
        [
            new(TaskListSortMode.Default, T(L10nKeys.TaskListSortDefault), _taskListSortKeys.Count == 0),
            new(TaskListSortMode.Title, T(L10nKeys.TaskListSortTitle), ActiveSort(TaskListSortMode.Title)),
            new(TaskListSortMode.Created, T(L10nKeys.TaskListSortCreated), ActiveSort(TaskListSortMode.Created)),
            new(TaskListSortMode.Updated, T(L10nKeys.TaskListSortUpdated), ActiveSort(TaskListSortMode.Updated)),
            new(TaskListSortMode.Status, T(L10nKeys.TaskListSortStatus), ActiveSort(TaskListSortMode.Status)),
            new(TaskListSortMode.Type, T(L10nKeys.TaskListSortType), ActiveSort(TaskListSortMode.Type)),
            new(TaskListSortMode.Reference, T(L10nKeys.TaskListColumnKey), ActiveSort(TaskListSortMode.Reference)),
        ];
        _taskListGroupOptions =
        [
            new(TaskListGroupMode.Status, T(L10nKeys.TaskListGroupStatus), _taskListGroupMode == TaskListGroupMode.Status),
            new(TaskListGroupMode.Series, T(L10nKeys.TaskListGroupSeries), _taskListGroupMode == TaskListGroupMode.Series),
            new(TaskListGroupMode.Date, T(L10nKeys.TaskListGroupDate), _taskListGroupMode == TaskListGroupMode.Date),
            new(TaskListGroupMode.None, T(L10nKeys.TaskListGroupNone), _taskListGroupMode == TaskListGroupMode.None),
        ];

        var statuses = _snapshot?.TaskList is { } data ? OrderStatuses(data) : [];
        var statusOptions = new List<TaskListFilterOption>
        {
            new(null, T(L10nKeys.TaskListFilterAllStatuses), _taskListStatusFilterId is null),
        };
        statusOptions.AddRange(statuses.Select(status =>
            new TaskListFilterOption(status.Id, status.Name, _taskListStatusFilterId == status.Id)));
        _taskStatusFilterOptions = statusOptions;

        var typeOptions = new List<TaskListFilterOption>
        {
            new(null, T(L10nKeys.TaskListFilterAllTypes), _taskListTypeFilterId is null),
        };
        if (_listVocabulary is { } vocabulary)
        {
            typeOptions.AddRange(vocabulary.TaskTypes.Select(type =>
                new TaskListFilterOption(type.Id, type.Name, _taskListTypeFilterId == type.Id)));
        }

        _taskTypeFilterOptions = typeOptions;
        RebuildTaskListSortPills();
        RebuildTaskListSortFieldOptions();
        RebuildTaskListQueryControlOptions();
    }

    private void RebuildTaskListSortPills()
    {
        _taskListSortPills = _taskListSortKeys
            .Select(key => new TaskListSortPillItem(key.Key, TaskListSortKeyName(key.Key), key.Descending))
            .ToArray();
    }

    private void RebuildTaskListSortFieldOptions()
    {
        var builtIns = new (string Key, string Name)[]
        {
            ("status", T(L10nKeys.TaskListSortStatus)),
            ("type", T(L10nKeys.TaskListSortType)),
            ("title", T(L10nKeys.TaskListSortTitle)),
            ("created", T(L10nKeys.TaskListSortCreated)),
            ("updated", T(L10nKeys.TaskListSortUpdated)),
            ("series", T(L10nKeys.TaskListSortSeries)),
        };
        var options = new List<TaskListSortFieldOption>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddOption(string key, string name)
        {
            if (!seen.Add(key))
            {
                return;
            }

            var index = _taskListSortKeys.FindIndex(item =>
                string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
            options.Add(new TaskListSortFieldOption(
                key,
                name,
                index >= 0,
                index >= 0 && _taskListSortKeys[index].Descending,
                index >= 0 && _taskListSortKeys.Count > 1 ? index + 1 : 0));
        }

        foreach (var builtIn in builtIns)
        {
            AddOption(builtIn.Key, builtIn.Name);
        }

        if (_listVocabulary is { } vocabulary)
        {
            foreach (var field in vocabulary.Fields)
            {
                if (!string.IsNullOrEmpty(field.Name) &&
                    field.Name.All(char.IsLetterOrDigit))
                {
                    AddOption(field.Name, field.Name);
                }
            }
        }

        _taskListSortFieldOptions = options;
        RebuildFilteredTaskListSortFields();
    }

    private void RebuildFilteredTaskListSortFields()
    {
        var text = _taskListSortSearch.Trim();
        _filteredTaskListSortFieldOptions = text.Length == 0
            ? _taskListSortFieldOptions
            : _taskListSortFieldOptions
                .Where(option =>
                    option.Name.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                    option.Key.Contains(text, StringComparison.OrdinalIgnoreCase))
                .ToArray();
        OnPropertyChanged(nameof(TaskListSortFieldOptions));
        OnPropertyChanged(nameof(HasTaskListSortFieldOptions));
    }

    private static string TaskListStateKey(Guid projectId) => projectId.ToString("D");

    private TaskListState CurrentTaskListState() => new()
    {
        GroupMode = _taskListGroupMode,
        SortMode = _taskListSortMode,
        SortDescending = _taskListSortDescending,
        SortKeys = _taskListSortKeys.ToArray(),
        StatusFilterId = _taskListStatusFilterId,
        TypeFilterId = _taskListTypeFilterId,
        SearchQuery = _taskListSearchQuery,
        TaskQuery = _taskListTaskQuery,
        FieldFilters = _taskListFieldFilters.ToArray(),
        CollapsedGroups = _collapsedTaskGroups.OrderBy(key => key, StringComparer.Ordinal).ToArray(),
        ExpandedTreeNodes = _expandedTreeNodes.OrderBy(id => id).ToArray(),
    };

    /// <summary>Persists the list controls (search, sort, grouping, filters, collapsed groups) per project.</summary>
    private void SaveTaskListState()
    {
        var projectId = _taskListProjectId ?? _snapshot?.SelectedProject?.Id ?? _preferredProjectId;
        if (projectId is not Guid id)
        {
            return;
        }

        _taskListStates[TaskListStateKey(id)] = CurrentTaskListState();
        SaveSettings();
    }

    private void RestoreTaskListControls(Guid projectId)
    {
        CancelTaskSearchDebounce();
        CancelListVocabularyRequest();
        CancelTaskListLoadMoreRequest();
        _isLoadingMoreTasks = false;
        _taskListLoadMoreError = string.Empty;
        _listVocabulary = null;
        _listVocabularyKey = null;
        _liveVocabularyInvalidated = false;
        _liveFullRefreshRequired = false;
        _liveTaskListStale = false;
        _livePatchRetryAttempts = 0;
        _taskListMatchedTaskCount = 0;

        var state = _taskListStates.TryGetValue(TaskListStateKey(projectId), out var saved)
            ? saved
            : new TaskListState();
        _taskListSearchQuery = state.SearchQuery ?? string.Empty;
        _appliedTaskListSearchQuery = _taskListSearchQuery.Trim();
        _taskListSortKeys = [];
        if (state.SortKeys is { Count: > 0 })
        {
            var seenSortKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in state.SortKeys)
            {
                if (!string.IsNullOrWhiteSpace(key.Key) && seenSortKeys.Add(key.Key))
                {
                    _taskListSortKeys.Add(key);
                }
            }
        }
        else if (state.SortMode != TaskListSortMode.Default &&
                 TaskListSortKeyForMode(state.SortMode) is { } legacySortKey)
        {
            // Migration from the pre-TSK-317 single-key state.
            _taskListSortKeys.Add(new TaskListSortKey(legacySortKey, state.SortDescending));
        }

        SyncLegacyTaskListSort();
        _taskListGroupMode = state.GroupMode;
        _taskListStatusFilterId = state.StatusFilterId;
        _taskListTypeFilterId = state.TypeFilterId;
        _collapsedTaskGroups.Clear();
        foreach (var groupKey in state.CollapsedGroups ?? [])
        {
            _collapsedTaskGroups.Add(groupKey);
        }

        _expandedTreeNodes.Clear();
        foreach (var taskId in (state.ExpandedTreeNodes ?? []).Distinct().TakeLast(500))
        {
            _expandedTreeNodes.Add(taskId);
        }

        RestoreTaskListQueryControls(state);
    }

    private void EnsureTaskListVocabulary(string workspaceKey, Guid projectId)
    {
        if (_taskDetailSource is null)
        {
            return;
        }

        var key = workspaceKey + ":" + projectId.ToString("N");
        if (string.Equals(_listVocabularyKey, key, StringComparison.Ordinal))
        {
            return;
        }

        CancelListVocabularyRequest();
        _listVocabularyKey = key;
        var cts = new CancellationTokenSource();
        _listVocabularyCts = cts;
        _ = LoadTaskListVocabularyAsync(workspaceKey, projectId, cts);
    }

    private async Task LoadTaskListVocabularyAsync(
        string workspaceKey,
        Guid projectId,
        CancellationTokenSource cts)
    {
        try
        {
            var vocabulary = await _taskDetailSource!.GetTaskVocabularyAsync(workspaceKey, projectId, cts.Token);
            if (cts.IsCancellationRequested ||
                !ReferenceEquals(_listVocabularyCts, cts) ||
                _taskListProjectId != projectId)
            {
                return;
            }

            _listVocabulary = vocabulary ?? TaskerTaskVocabulary.Empty;
            RebuildTaskListControlOptions();
            RebuildTaskListRows(force: true);
            NotifyTaskListChanged();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
        }
        finally
        {
            if (ReferenceEquals(_listVocabularyCts, cts))
            {
                _listVocabularyCts = null;
                cts.Dispose();
            }
        }
    }

    private void CancelListVocabularyRequest()
    {
        var cts = _listVocabularyCts;
        _listVocabularyCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void CancelTaskListLoadMoreRequest()
    {
        var cts = _taskListLoadMoreCts;
        _taskListLoadMoreCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private static TaskerStatusSummary[] OrderStatuses(TaskerTaskListData data)
    {
        var statusPlace = new Dictionary<Guid, int>();
        foreach (var statusSet in data.StatusSets)
        {
            for (var index = 0; index < statusSet.StatusIds.Count; index++)
            {
                var statusId = statusSet.StatusIds[index];
                if (!statusPlace.TryGetValue(statusId, out var current) || index < current)
                {
                    statusPlace[statusId] = index;
                }
            }
        }

        return data.Statuses
            .Select((status, index) => (Status: status, Index: index))
            .OrderBy(item => statusPlace.TryGetValue(item.Status.Id, out var place) ? place : int.MaxValue)
            .ThenBy(item => item.Index)
            .Select(item => item.Status)
            .ToArray();
    }

    private static TaskStatusGlyph ResolveStatusGlyph(TaskerStatusSummary status, int index, int count)
    {
        if (!string.IsNullOrWhiteSpace(status.Icon) && IsNamedGlyph(status.Icon))
        {
            return TaskStatusGlyph.Named(status.Icon);
        }

        return TaskStatusGlyph.Positional(index, count);
    }

    private static bool IsNamedGlyph(string icon)
    {
        return icon is "dashed" or "empty" or "quarter" or "half" or "three" or "review"
            or "pause" or "blocked" or "done" or "cancel" or "flag" or "star";
    }

    private Dictionary<Guid, string> TaskSeriesPrefixes()
    {
        var prefixes = new Dictionary<Guid, string>();
        if (_snapshot?.TaskList is { } data)
        {
            foreach (var series in data.Series)
            {
                prefixes[series.Id] = series.Prefix;
            }
        }

        return prefixes;
    }

    private static string FormatReference(TaskerTaskSummary task, IReadOnlyDictionary<Guid, string> prefixes)
    {
        return FormatReference(task.SeriesNumbers, task.Id, prefixes);
    }

    private static string FormatReference(
        IReadOnlyList<TaskerSeriesNumber> seriesNumbers,
        Guid taskId,
        IReadOnlyDictionary<Guid, string> prefixes)
    {
        foreach (var number in seriesNumbers)
        {
            if (prefixes.TryGetValue(number.SeriesId, out var prefix))
            {
                return $"{prefix}-{number.Number}";
            }
        }

        return "#" + taskId.ToString("N")[..8];
    }

    private static string FormatShortDate(DateTimeOffset value, Language language)
    {
        var culture = CultureInfo.GetCultureInfo(language == Language.Ru ? "ru-RU" : "en-US");
        var local = value.ToLocalTime();
        return language == Language.Ru
            ? local.ToString("d MMM", culture)
            : local.ToString("MMM d", culture);
    }

    private static string FormatDateTime(DateTimeOffset value, Language language)
    {
        var culture = CultureInfo.GetCultureInfo(language == Language.Ru ? "ru-RU" : "en-US");
        var local = value.ToLocalTime();
        return language == Language.Ru
            ? local.ToString("d MMM yyyy, HH:mm", culture)
            : local.ToString("MMM d, yyyy, h:mm tt", culture);
    }

    private async Task LoadTaskCardAsync(Guid taskId)
    {
        var snapshot = _snapshot;
        if (snapshot?.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject?.Id is not { } projectId)
        {
            return;
        }

        CancelTaskCardRequest();
        var cts = new CancellationTokenSource();
        _taskCardCts = cts;
        _selectedTaskId = taskId;
        _taskCardProjectId = projectId;
        _taskCardWorkspaceKey = workspaceKey;
        _selectedTask = null;
        _taskCardLoading = true;
        _taskCardError = null;
        _taskCardActionMessage = string.Empty;
        _isEditingTaskCard = false;
        ResetTaskCardDerived();
        NotifyTaskCardChanged();

        try
        {
            if (_taskDetailSource is null)
            {
                _taskCardError = string.Format(
                    T(L10nKeys.TaskDetailLoadFailed),
                    "Task details are not available");
                return;
            }

            var detail = await _taskDetailSource.GetTaskAsync(workspaceKey, projectId, taskId, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_taskCardCts, cts))
            {
                return;
            }

            if (detail is null)
            {
                _taskCardError = T(L10nKeys.TaskDetailMissing);
            }
            else
            {
                PopulateTaskCard(detail);
                // The card is usable while its vocabulary and comments load; those sections update in place.
                _taskCardLoading = false;
                await LoadTaskVocabularyForCardAsync(workspaceKey, projectId, taskId, cts.Token);
                await LoadTaskCommentsForCardAsync(workspaceKey, projectId, taskId);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_taskCardCts, cts))
            {
                return;
            }

            _taskCardError = string.Format(T(L10nKeys.TaskDetailLoadFailed), exception.Message);
        }
        finally
        {
            if (ReferenceEquals(_taskCardCts, cts))
            {
                _taskCardLoading = false;
                _taskCardCts = null;
                cts.Dispose();
                NotifyTaskCardChanged();
            }
        }
    }

    private void PopulateTaskCard(TaskerTaskDetails detail)
    {
        _selectedTask = detail;
        _taskCardError = null;
        var prefixes = TaskSeriesPrefixes();

        _taskCardReference = FormatReference(detail.SeriesNumbers, detail.Id, prefixes);
        _taskCardSeries = detail.SeriesNumbers
            .Select(number => prefixes.TryGetValue(number.SeriesId, out var prefix)
                ? $"{prefix}-{number.Number}"
                : $"?-{number.Number}")
            .ToArray();
        _taskCardFields = detail.FieldViews
            .Select(field => new TaskCardFieldItem(
                field.Name,
                string.Join(", ", field.Texts.Where(text => !string.IsNullOrWhiteSpace(text)).DefaultIfEmpty(
                    string.Join(", ", field.Values.Where(value => !string.IsNullOrWhiteSpace(value)))))))
            .Where(field => !string.IsNullOrWhiteSpace(field.Value))
            .ToArray();
        _taskCardLinks = detail.LinkViews
            .Select(link => new TaskCardLinkItem(
                link.Name,
                FormatReference(link.Task.SeriesNumbers, link.Task.Id, prefixes),
                link.Task.Title))
            .ToArray();
        _taskCardCreatedText = FormatDateTime(detail.CreatedAt, CurrentLanguage);
        _taskCardUpdatedText = FormatDateTime(detail.UpdatedAt, CurrentLanguage);
        _taskTitleDraft = detail.Title;
        _taskDescriptionDraft = detail.Description ?? string.Empty;
        RebuildTaskCardVocabularyState();
        RebuildCommentItems();
    }

    private void CloseTaskInternal()
    {
        CancelTaskCardRequest();
        _taskHistory.Clear();
        _selectedTaskId = null;
        _taskCardProjectId = null;
        _taskCardWorkspaceKey = null;
        _selectedTask = null;
        _taskCardLoading = false;
        _taskCardError = null;
        _isTaskStatusUpdating = false;
        _isEditingTaskCard = false;
        _isTaskContentSaving = false;
        ResetTaskCardDerived();
        NotifyTaskCardChanged();
    }

    private void CancelTaskCardRequest()
    {
        CancelCommentsRequest();
        var cts = _taskCardCts;
        _taskCardCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void ResetTaskCardDerived()
    {
        _taskCardFields = [];
        _taskCardLinks = [];
        _taskCardSeries = [];
        _taskCardReference = string.Empty;
        _taskCardStatusName = string.Empty;
        _taskCardStatusColorHex = "#8B8F99";
        _taskCardStatusGlyph = null;
        _taskCardCreatedText = string.Empty;
        _taskCardUpdatedText = string.Empty;
        _taskCardActionMessage = string.Empty;
        _taskStatusOptions = [];
        _taskTitleDraft = string.Empty;
        _taskDescriptionDraft = string.Empty;
        _taskVocabulary = null;
        _taskCardFieldEditors = [];
        _taskTypeOptions = [];
        _taskTypeStatusChoices = [];
        _taskCardTypeName = string.Empty;
        _pendingTaskTypeId = null;
        _isTaskTypeUpdating = false;
        ClearTaskFieldEditState();
        _isTaskFieldSaving = false;
        ResetOwnFieldFormState();
        _isTaskFieldStructureSaving = false;
        _taskFieldDeleteTargetId = null;
        _addableTaskFields = [];
        _isConfirmingTaskDelete = false;
        _isTaskDeleting = false;
        ResetTaskCardExternalChangeState(cancelProbe: true);
        ResetTaskComments();
    }

    private static string ReplyCommentSlot(Guid commentId) => "reply:" + commentId.ToString("N");

    private static string EditCommentSlot(Guid commentId) => "edit:" + commentId.ToString("N");

    private void StoreCommentDraft(string slot, string text)
    {
        if (text.Length == 0)
        {
            _commentDrafts.Remove(slot);
        }
        else
        {
            _commentDrafts[slot] = text;
        }
    }

    private void SaveReplyDraft()
    {
        if (_commentReplyTargetId is Guid replyId)
        {
            StoreCommentDraft(ReplyCommentSlot(replyId), _commentReplyDraft);
        }
    }

    private void SaveEditDraft()
    {
        if (_commentEditTargetId is Guid editId)
        {
            StoreCommentDraft(EditCommentSlot(editId), _commentEditDraft);
        }
    }

    private void CancelCommentsRequest()
    {
        var cts = _commentsCts;
        _commentsCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private async Task LoadTaskCommentsForCardAsync(string workspaceKey, Guid projectId, Guid taskId)
    {
        if (_selectedTaskId != taskId || _taskDetailSource is null)
        {
            return;
        }

        CancelCommentsRequest();
        var cts = new CancellationTokenSource();
        _commentsCts = cts;
        _commentsLoading = true;
        _commentsError = null;
        NotifyTaskCardChanged();
        try
        {
            await FetchTaskCommentsAsync(workspaceKey, projectId, taskId, cts);
        }
        finally
        {
            if (ReferenceEquals(_commentsCts, cts))
            {
                _commentsCts = null;
                _commentsLoading = false;
                cts.Dispose();
                NotifyTaskCardChanged();
            }
        }
    }

    private async Task FetchTaskCommentsAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        CancellationTokenSource cts)
    {
        try
        {
            var comments = _taskDetailSource is null
                ? null
                : await _taskDetailSource.GetTaskCommentsAsync(workspaceKey, projectId, taskId, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_commentsCts, cts) || _selectedTaskId != taskId)
            {
                return;
            }

            _taskCommentModels = comments ?? [];
            _commentsLoaded = true;
            _commentsError = null;
            ReconcileCommentState();
            RebuildCommentItems();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_commentsCts, cts) || _selectedTaskId != taskId)
            {
                return;
            }

            _commentsError = string.Format(T(L10nKeys.TaskDetailLoadFailed), exception.Message);
        }
        finally
        {
            if (ReferenceEquals(_commentsCts, cts) && _selectedTaskId == taskId)
            {
                _commentsLoading = false;
                NotifyTaskCardChanged();
            }
        }
    }

    private async Task MutateCommentsAsync(
        Func<ITaskerTaskDetailSource, string, Guid, Guid, CancellationToken, Task> mutation,
        Action onSuccess)
    {
        if (!IsTaskCardReady || _selectedTaskId is not Guid taskId || _isCommentMutating)
        {
            return;
        }

        var snapshot = _snapshot;
        if (snapshot?.WorkspaceKey is not { } workspaceKey || snapshot.SelectedProject?.Id is not { } projectId)
        {
            return;
        }

        if (_taskDetailSource is not { } source)
        {
            _taskCardActionMessage = string.Format(
                T(L10nKeys.TaskDetailFailed),
                "Task details are not available");
            NotifyTaskCardChanged();
            return;
        }

        CancelCommentsRequest();
        var cts = new CancellationTokenSource();
        _commentsCts = cts;
        _isCommentMutating = true;
        _taskCardActionMessage = string.Empty;
        NotifyTaskCardChanged();
        try
        {
            await mutation(source, workspaceKey, projectId, taskId, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_commentsCts, cts) || _selectedTaskId != taskId)
            {
                return;
            }

            onSuccess();
            _commentsError = null;
            _commentsLoading = true;
            NotifyTaskCardChanged();
            await FetchTaskCommentsAsync(workspaceKey, projectId, taskId, cts);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_commentsCts, cts) || _selectedTaskId != taskId)
            {
                return;
            }

            _taskCardActionMessage = DescribeCommentError(exception);
            // Re-read the tree so the next attempt uses fresh comment versions, but keep every draft and target.
            _commentsLoading = true;
            NotifyTaskCardChanged();
            await FetchTaskCommentsAsync(workspaceKey, projectId, taskId, cts);
        }
        finally
        {
            if (ReferenceEquals(_commentsCts, cts))
            {
                _commentsCts = null;
                _isCommentMutating = false;
                _commentsLoading = false;
                cts.Dispose();
                NotifyTaskCardChanged();
            }
        }
    }

    private void ReconcileCommentState()
    {
        if (_commentReplyTargetId is Guid replyId &&
            !_taskCommentModels.Any(comment => comment.Id == replyId && !comment.Deleted))
        {
            _commentDrafts.Remove(ReplyCommentSlot(replyId));
            _commentReplyTargetId = null;
            _commentReplyDraft = string.Empty;
        }

        if (_commentEditTargetId is Guid editId &&
            !_taskCommentModels.Any(comment => comment.Id == editId && !comment.Deleted && comment.Mine))
        {
            _commentDrafts.Remove(EditCommentSlot(editId));
            _commentEditTargetId = null;
            _commentEditDraft = string.Empty;
        }

        if (_commentDeleteTargetId is Guid deleteId &&
            !_taskCommentModels.Any(comment => comment.Id == deleteId && !comment.Deleted && comment.Mine))
        {
            _commentDeleteTargetId = null;
        }
    }

    private void RebuildCommentItems()
    {
        var prefixes = TaskCardSeriesPrefixes;
        var replyLabel = T(L10nKeys.TaskDetailCommentReply);
        var editLabel = T(L10nKeys.TaskDetailCommentEdit);
        var deleteLabel = T(L10nKeys.TaskDetailCommentDelete);
        var agentTag = T(L10nKeys.TaskDetailCommentAgent);
        var youTag = T(L10nKeys.TaskDetailCommentYou);
        var editedText = T(L10nKeys.TaskDetailCommentEdited);
        var deletedText = T(L10nKeys.TaskDetailCommentDeleted);
        var items = new List<TaskCardCommentItem>(_taskCommentModels.Count);
        foreach (var comment in _taskCommentModels)
        {
            var isDeleted = comment.Deleted;
            var isMine = comment.Mine && !isDeleted;
            var author = comment.Author?.Name ?? string.Empty;
            items.Add(new TaskCardCommentItem
            {
                Id = comment.Id,
                ParentId = comment.ParentId,
                Depth = Math.Max(0, comment.Depth),
                AuthorName = author,
                AuthorInitials = CommentInitials(author),
                HasAuthor = !isDeleted && author.Length > 0,
                IsAgent = !isDeleted &&
                          string.Equals(comment.Author?.Kind, "agent", StringComparison.OrdinalIgnoreCase),
                IsMine = isMine,
                IsDeleted = isDeleted,
                IsEditing = !isDeleted && isMine && _commentEditTargetId == comment.Id,
                Host = this,
                ShowContent = !isDeleted,
                Body = comment.Body,
                TimeText = FormatCommentTime(comment.CreatedAt, CurrentLanguage),
                IsEdited = !isDeleted && comment.EditedAt is not null,
                EditedText = editedText,
                AgentTagText = agentTag,
                YouTagText = youTag,
                DeletedText = deletedText,
                ReplyLabel = replyLabel,
                EditLabel = editLabel,
                DeleteLabel = deleteLabel,
                Prefixes = prefixes,
                ReplyCommand = BeginCommentReplyCommand,
                EditCommand = BeginCommentEditCommand,
                DeleteCommand = RequestCommentDeleteCommand,
                OpenReferenceCommand = OpenTaskReferenceCommand,
            });
            if (!isDeleted && _commentReplyTargetId == comment.Id)
            {
                items.Add(new TaskCardCommentItem
                {
                    Id = Guid.Empty,
                    ParentId = comment.Id,
                    Depth = Math.Max(0, comment.Depth) + 1,
                    IsReplyComposer = true,
                    ReplyTargetId = comment.Id,
                    Host = this,
                    ShowContent = false,
                });
            }
        }

        _taskComments = items;
    }

    private void ResetTaskComments()
    {
        _taskCommentModels = [];
        _taskComments = [];
        _commentsLoading = false;
        _commentsLoaded = false;
        _commentsError = null;
        _isCommentMutating = false;
        _commentReplyTargetId = null;
        _commentEditTargetId = null;
        _commentDeleteTargetId = null;
        _newCommentDraft = string.Empty;
        _commentReplyDraft = string.Empty;
        _commentEditDraft = string.Empty;
        _commentDrafts.Clear();
    }

    private string DescribeCommentError(Exception exception)
    {
        if (exception is TaskerApiException api)
        {
            if (api.Code == "comment.notAuthor")
            {
                return T(L10nKeys.ErrorCommentNotAuthor);
            }

            if (api.Code == "comment.parentDeleted")
            {
                return T(L10nKeys.ErrorCommentParentDeleted);
            }

            if (api.Code == "comment.parentNotFound")
            {
                return T(L10nKeys.ErrorCommentParentNotFound);
            }

            if (api.Code == "entity.modified" || api.StatusCode == 409)
            {
                return string.Format(T(L10nKeys.ErrorEntityModified), T(L10nKeys.TaskDetailCommentAdd));
            }

            if (api.StatusCode == 403)
            {
                return string.Format(T(L10nKeys.TaskDetailForbidden), T(L10nKeys.ErrorCommentNotAuthor));
            }
        }

        return string.Format(T(L10nKeys.TaskDetailFailed), exception.Message);
    }

    private static string CommentInitials(string? name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2)
        {
            return string.Concat(parts[0][..1], parts[1][..1]).ToUpperInvariant();
        }

        return trimmed.Length >= 2 ? trimmed[..2].ToUpperInvariant() : trimmed.ToUpperInvariant();
    }

    private static string FormatCommentTime(DateTimeOffset value, Language language)
    {
        var culture = CultureInfo.GetCultureInfo(language == Language.Ru ? "ru-RU" : "en-US");
        var local = value.ToLocalTime();
        var sameYear = local.Year == DateTimeOffset.Now.Year;
        if (language == Language.Ru)
        {
            return sameYear ? local.ToString("d MMM, HH:mm", culture) : local.ToString("d MMM yyyy, HH:mm", culture);
        }

        return sameYear ? local.ToString("MMM d, h:mm tt", culture) : local.ToString("MMM d, yyyy, h:mm tt", culture);
    }

    private async Task LoadTaskVocabularyForCardAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken)
    {
        if (_taskDetailSource is null || _selectedTaskId != taskId)
        {
            return;
        }

        try
        {
            var vocabulary = await _taskDetailSource.GetTaskVocabularyAsync(workspaceKey, projectId, cancellationToken);
            if (cancellationToken.IsCancellationRequested || _selectedTaskId != taskId)
            {
                return;
            }

            _taskVocabulary = vocabulary ?? TaskerTaskVocabulary.Empty;
            RebuildTaskCardVocabularyState();
            NotifyTaskCardChanged();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (!cancellationToken.IsCancellationRequested && _selectedTaskId == taskId)
            {
                // Simple field types stay editable; enum fields and the type menu remain read-only without the vocabulary.
                _taskVocabulary = null;
                RebuildTaskCardVocabularyState();
                NotifyTaskCardChanged();
            }
        }
    }

    private TaskerStatusSummary[] StatusesForType(Guid typeId) => StatusesForType(typeId, _taskVocabulary);

    private TaskerStatusSummary[] StatusesForType(Guid typeId, TaskerTaskVocabulary? vocabulary)
    {
        var data = _snapshot?.TaskList;
        if (data is null)
        {
            return [];
        }

        var ordered = OrderStatuses(data);
        var type = vocabulary?.TaskTypes.FirstOrDefault(item => item.Id == typeId);
        if (type is null)
        {
            return ordered;
        }

        var statusSet = data.StatusSets.FirstOrDefault(item => item.Id == type.StatusSetId);
        if (statusSet is null)
        {
            return ordered;
        }

        var allowed = statusSet.StatusIds
            .Select(id => ordered.FirstOrDefault(status => status.Id == id))
            .Where(status => status is not null)
            .Cast<TaskerStatusSummary>()
            .ToArray();
        return allowed.Length > 0 ? allowed : ordered;
    }

    private void RebuildTaskCardVocabularyState()
    {
        var detail = _selectedTask;
        if (detail is null)
        {
            _taskStatusOptions = [];
            _taskTypeOptions = [];
            _taskCardTypeName = string.Empty;
            _taskCardFieldEditors = [];
            return;
        }

        var data = _snapshot?.TaskList;
        var allStatuses = data is null ? [] : OrderStatuses(data);
        var statuses = StatusesForType(detail.TypeId);
        _taskStatusOptions = statuses
            .Select((status, index) => new TaskStatusOption(
                status.Id,
                status.Name,
                status.Color,
                ResolveStatusGlyph(status, index, statuses.Length),
                status.Id == detail.StatusId))
            .ToArray();
        var statusIndex = Array.FindIndex(statuses, status => status.Id == detail.StatusId);
        if (statusIndex >= 0)
        {
            var status = statuses[statusIndex];
            _taskCardStatusName = status.Name;
            _taskCardStatusColorHex = status.Color;
            _taskCardStatusGlyph = ResolveStatusGlyph(status, statusIndex, statuses.Length);
        }
        else
        {
            var fallbackIndex = Array.FindIndex(allStatuses, status => status.Id == detail.StatusId);
            if (fallbackIndex >= 0)
            {
                var status = allStatuses[fallbackIndex];
                _taskCardStatusName = status.Name;
                _taskCardStatusColorHex = status.Color;
                _taskCardStatusGlyph = ResolveStatusGlyph(status, fallbackIndex, allStatuses.Length);
            }
            else
            {
                _taskCardStatusName = string.Empty;
                _taskCardStatusColorHex = "#8B8F99";
                _taskCardStatusGlyph = TaskStatusGlyph.Named("dashed");
            }
        }

        var types = _taskVocabulary?.TaskTypes ?? [];
        _taskTypeOptions = types
            .Select(type => new TaskTypeOption(type.Id, type.Name, type.Id == detail.TypeId))
            .ToArray();
        _taskCardTypeName = types.FirstOrDefault(type => type.Id == detail.TypeId)?.Name ?? string.Empty;

        if (_pendingTaskTypeId is Guid pendingTypeId)
        {
            var pendingStatuses = StatusesForType(pendingTypeId);
            if (pendingStatuses.Length > 0)
            {
                _taskTypeStatusChoices = pendingStatuses
                    .Select((status, index) => new TaskTypeStatusChoice(
                        status.Id,
                        status.Name,
                        status.Color,
                        ResolveStatusGlyph(status, index, pendingStatuses.Length),
                        ChooseTaskTypeStatusCommand))
                    .ToArray();
            }
            else
            {
                _pendingTaskTypeId = null;
                _taskTypeStatusChoices = [];
            }
        }

        _taskCardFieldEditors = detail.FieldViews.Select(BuildTaskFieldEditorItem).ToArray();

        if (_editingFieldId is Guid editingId)
        {
            var editingField = detail.FieldViews.FirstOrDefault(field => field.FieldId == editingId);
            if (editingField is null || !CanEditTaskField(editingField))
            {
                ClearTaskFieldEditState();
            }
            else if (editingField.Type == "enum")
            {
                var hasCurrentSelection = _fieldEditEnumOptions.Count > 0 ||
                                          _fieldEditEnumChoices.Count > 0 ||
                                          _fieldEditSelectedEnumOption is not null;
                RefreshTaskFieldEditEnumOptions(initializeFromField: !hasCurrentSelection);
            }
        }

        RebuildTaskFieldManagementOptions(detail);
    }

    private TaskCardFieldEditorItem BuildTaskFieldEditorItem(TaskerTaskFieldView field)
    {
        var canEdit = CanEditTaskField(field) &&
                      !_isEditingOwnField &&
                      !HasPendingTaskFieldDelete &&
                      !HasPendingTaskTypeChange;
        var canManage = CanManageTaskFields;
        var isOwn = string.Equals(field.Source, "own", StringComparison.OrdinalIgnoreCase);
        return new TaskCardFieldEditorItem
        {
            FieldId = field.FieldId,
            Name = field.Name,
            Label = field.Required ? field.Name + " *" : field.Name,
            Value = FormatTaskFieldValue(field),
            Type = field.Type,
            Required = field.Required,
            IsEmpty = field.Values.Length == 0 || field.Values.All(string.IsNullOrWhiteSpace),
            CanEdit = canEdit,
            IsSelected = _editingFieldId == field.FieldId,
            EditCommand = canEdit ? BeginTaskFieldEditCommand : null,
            Source = field.Source,
            CanEditDefinition = canManage && isOwn,
            CanRemove = canManage && !string.Equals(field.Source, "type", StringComparison.OrdinalIgnoreCase),
            EditDefinitionLabel = T(L10nKeys.TaskDetailOwnFieldEdit),
            RemoveLabel = T(L10nKeys.TaskDetailFieldRemove),
            EditDefinitionCommand = BeginEditOwnFieldCommand,
            RemoveCommand = RequestTaskFieldDeleteCommand,
        };
    }

    private bool CanEditTaskField(TaskerTaskFieldView field)
    {
        if (_taskDetailSource is null)
        {
            return false;
        }

        if (field.Type is "string" or "int" or "float" or "bool" or "date")
        {
            return true;
        }

        return field.Type == "enum" &&
               field.EnumId is Guid enumId &&
               _taskVocabulary?.Enums.FirstOrDefault(item => item.Id == enumId) is { Values.Count: > 0 };
    }

    private string FormatTaskFieldValue(TaskerTaskFieldView field)
    {
        if (field.Values.Length == 0)
        {
            return T(L10nKeys.TaskDetailNotSet);
        }

        if (field.Type == "bool")
        {
            return string.Join(", ", field.Values.Select(value =>
                value == "true" ? T(L10nKeys.TaskDetailYes)
                : value == "false" ? T(L10nKeys.TaskDetailNo)
                : value));
        }

        var texts = field.Texts.Where(text => !string.IsNullOrWhiteSpace(text)).ToArray();
        return texts.Length > 0 ? string.Join(", ", texts) : string.Join(", ", field.Values);
    }

    private void InitializeTaskFieldEditor(TaskerTaskFieldView field)
    {
        _fieldEditDraft = field.Type == "enum" ? string.Empty : string.Join("\n", field.Values);
        _fieldEditBoolDraft = field.Values.Any(value =>
            string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));
        _fieldEditIsBool = field.Type == "bool" && !field.Multiple;
        _fieldEditUsesTextInput = !field.Multiple && field.Type is "string" or "int" or "float";
        _fieldEditIsSingleEnum = field.Type == "enum" && !field.Multiple;
        _fieldEditIsMultipleEnum = field.Type == "enum" && field.Multiple;
        _fieldEditIsSingleDate = field.Type == "date" && !field.Multiple;
        _fieldEditIsMultipleDraft = field.Multiple && field.Type != "enum";
        _fieldEditDate = _fieldEditIsSingleDate ? TryParseFieldDate(field.Values.FirstOrDefault()) : null;
        _fieldEditDrafts = _fieldEditIsMultipleDraft
            ? field.Values.Select(CreateFieldEditDraft).ToArray()
            : [];
        _fieldEditAcceptsReturn = field.Multiple || field.Type == "string";
        _fieldEditEnumOptions = [];
        _fieldEditEnumChoices = [];
        _fieldEditSelectedEnumOption = null;
        RefreshTaskFieldEditEnumOptions(initializeFromField: true);
    }

    private void RefreshTaskFieldEditEnumOptions(bool initializeFromField)
    {
        var field = EditingTaskField;
        if (field is null || field.Type != "enum")
        {
            return;
        }

        var enumValues = field.EnumId is Guid enumId
            ? _taskVocabulary?.Enums.FirstOrDefault(item => item.Id == enumId)?.Values ?? []
            : [];
        if (enumValues.Count == 0)
        {
            _fieldEditEnumOptions = [];
            _fieldEditEnumChoices = [];
            _fieldEditSelectedEnumOption = null;
            return;
        }

        if (field.Multiple)
        {
            var selected = initializeFromField
                ? field.Values.ToHashSet(StringComparer.OrdinalIgnoreCase)
                : _fieldEditEnumChoices
                    .Where(choice => choice.IsSelected)
                    .Select(choice => choice.Value)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
            _fieldEditEnumChoices = enumValues.Select(value =>
            {
                var raw = value.Id.ToString("D");
                return new TaskFieldEnumChoice(raw, value.Name, selected.Contains(raw));
            }).ToArray();
            return;
        }

        var selectedValue = initializeFromField ? field.Values.FirstOrDefault() : _fieldEditSelectedEnumOption?.Value;
        var options = new List<TaskFieldEditEnumOption>();
        if (!field.Required)
        {
            options.Add(new TaskFieldEditEnumOption(string.Empty, T(L10nKeys.TaskDetailClear)));
        }

        options.AddRange(enumValues.Select(value =>
            new TaskFieldEditEnumOption(value.Id.ToString("D"), value.Name)));
        _fieldEditEnumOptions = options;
        _fieldEditSelectedEnumOption =
            options.FirstOrDefault(option => option.Value.Length > 0 &&
                string.Equals(option.Value, selectedValue, StringComparison.OrdinalIgnoreCase)) ??
            (field.Required ? null : options.FirstOrDefault(option => option.Value.Length == 0));
    }

    private static DateTime? TryParseFieldDate(string? text)
    {
        return DateTime.TryParseExact(
            (text ?? string.Empty).Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date)
            ? date
            : null;
    }

    private TaskFieldEditDraftItem CreateFieldEditDraft(string value)
    {
        var isDate = EditingTaskField?.Type == "date";
        var item = new TaskFieldEditDraftItem
        {
            IsDate = isDate,
            Placeholder = isDate ? "yyyy-MM-dd" : T(L10nKeys.TaskDetailValue),
            RemoveCommand = RemoveTaskFieldDraftCommand,
            Changed = OnFieldEditDraftChanged,
        };
        item.InitializeValue(value);
        return item;
    }

    private void RebuildFieldEditDraftsFromDraftText(string text)
    {
        _syncingFieldEditDrafts = true;
        _fieldEditDrafts = text.Length == 0
            ? []
            : text
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Split('\n')
                .Select(CreateFieldEditDraft)
                .ToArray();
        _syncingFieldEditDrafts = false;
        OnPropertyChanged(nameof(FieldEditDrafts));
    }

    private void OnFieldEditDraftChanged()
    {
        if (_syncingFieldEditDrafts || !_fieldEditIsMultipleDraft)
        {
            return;
        }

        _syncingFieldEditDrafts = true;
        _fieldEditDraft = string.Join("\n", _fieldEditDrafts.Select(item => item.Value));
        _syncingFieldEditDrafts = false;
        OnPropertyChanged(nameof(FieldEditDraft));
        ClearTaskFieldValidation();
    }

    [RelayCommand]
    private void AddTaskFieldDraft()
    {
        if (!IsEditingTaskField || _isTaskFieldSaving || !_fieldEditIsMultipleDraft)
        {
            return;
        }

        _fieldEditDrafts = [.. _fieldEditDrafts, CreateFieldEditDraft(string.Empty)];
        OnPropertyChanged(nameof(FieldEditDrafts));
        OnFieldEditDraftChanged();
    }

    [RelayCommand]
    private void RemoveTaskFieldDraft(TaskFieldEditDraftItem? item)
    {
        if (item is null || !IsEditingTaskField || _isTaskFieldSaving || !_fieldEditIsMultipleDraft)
        {
            return;
        }

        _fieldEditDrafts = _fieldEditDrafts
            .Where(candidate => !ReferenceEquals(candidate, item))
            .ToArray();
        OnPropertyChanged(nameof(FieldEditDrafts));
        OnFieldEditDraftChanged();
    }

    private void ClearTaskFieldEditState()
    {
        _editingFieldId = null;
        _fieldEditDraft = string.Empty;
        _fieldEditBoolDraft = false;
        _fieldEditIsBool = false;
        _fieldEditUsesTextInput = false;
        _fieldEditIsSingleEnum = false;
        _fieldEditIsMultipleEnum = false;
        _fieldEditIsSingleDate = false;
        _fieldEditIsMultipleDraft = false;
        _fieldEditDrafts = [];
        _fieldEditDate = null;
        _fieldEditAcceptsReturn = false;
        _fieldEditEnumOptions = [];
        _fieldEditEnumChoices = [];
        _fieldEditSelectedEnumOption = null;
        _taskFieldValidationMessage = string.Empty;
    }

    private void ClearTaskFieldValidation()
    {
        if (_taskFieldValidationMessage.Length == 0)
        {
            return;
        }

        _taskFieldValidationMessage = string.Empty;
        OnPropertyChanged(nameof(TaskFieldValidationMessage));
        OnPropertyChanged(nameof(HasTaskFieldValidationMessage));
    }

    private void BeginOwnFieldForm(TaskerTaskFieldView? editingField)
    {
        _pendingTaskTypeId = null;
        _taskTypeStatusChoices = [];
        _isConfirmingTaskDelete = false;
        _taskFieldDeleteTargetId = null;
        ClearTaskFieldEditState();
        _isEditingOwnField = true;
        _editingOwnFieldId = editingField?.FieldId;
        _ownFieldValidationMessage = string.Empty;
        _taskCardActionMessage = string.Empty;
        _ownFieldNameDraft = editingField?.Name ?? string.Empty;
        _ownFieldType = editingField?.Type ?? "string";
        _ownFieldMultipleDraft = editingField?.Multiple ?? false;
        _ownFieldRequiredDraft = editingField?.Required ?? false;
        _ownFieldEnumId = editingField?.EnumId;
        ResetOwnFieldValueInputs();
        RebuildTaskCardVocabularyState();
        if (editingField is not null)
        {
            if (editingField.Type == "enum")
            {
                RefreshOwnFieldEnumValueInputs(editingField.Values);
            }
            else if (editingField.Type == "bool" && !editingField.Multiple)
            {
                _ownFieldBoolDraft = editingField.Values.Any(value =>
                    string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                _ownFieldValueDraft = string.Join("\n", editingField.Values);
            }
        }

        NotifyTaskCardChanged();
    }

    private void ClearOwnFieldFormState()
    {
        _isEditingOwnField = false;
        _editingOwnFieldId = null;
        _ownFieldNameDraft = string.Empty;
        _ownFieldType = "string";
        _ownFieldMultipleDraft = false;
        _ownFieldRequiredDraft = false;
        _ownFieldEnumId = null;
        _ownFieldValidationMessage = string.Empty;
        ResetOwnFieldValueInputs();
    }

    private void ResetOwnFieldFormState()
    {
        ClearOwnFieldFormState();
        _isOwnFieldSaving = false;
        _ownFieldSelectedTypeOption = null;
        _ownFieldSelectedEnumOption = null;
        _ownFieldTypeOptions = [];
        _ownFieldEnumOptions = [];
    }

    private void ResetOwnFieldValueInputs()
    {
        _ownFieldValueDraft = string.Empty;
        _ownFieldBoolDraft = false;
        _ownFieldEnumValueOptions = [];
        _ownFieldSelectedEnumValueOption = null;
        _ownFieldEnumValueChoices = [];
    }

    private void ClearOwnFieldValidation()
    {
        if (_ownFieldValidationMessage.Length == 0)
        {
            return;
        }

        _ownFieldValidationMessage = string.Empty;
        OnPropertyChanged(nameof(OwnFieldValidationMessage));
        OnPropertyChanged(nameof(HasOwnFieldValidationMessage));
    }

    private void RebuildOwnFieldOptions()
    {
        _ownFieldTypeOptions =
        [
            new TaskFieldTypeOption("string", FieldTypeLabel("string", false)),
            new TaskFieldTypeOption("int", FieldTypeLabel("int", false)),
            new TaskFieldTypeOption("float", FieldTypeLabel("float", false)),
            new TaskFieldTypeOption("bool", FieldTypeLabel("bool", false)),
            new TaskFieldTypeOption("date", FieldTypeLabel("date", false)),
            new TaskFieldTypeOption("enum", FieldTypeLabel("enum", false)),
        ];
        var selectedType = _ownFieldTypeOptions.FirstOrDefault(option => option.Value == _ownFieldType) ??
                           _ownFieldTypeOptions[0];
        _ownFieldType = selectedType.Value;
        _ownFieldSelectedTypeOption = selectedType;
        _ownFieldEnumOptions = (_taskVocabulary?.Enums ?? [])
            .Select(definition => new TaskFieldEnumOption(definition.Id, definition.Name))
            .ToArray();
        _ownFieldSelectedEnumOption = _ownFieldEnumOptions.FirstOrDefault(option => option.Id == _ownFieldEnumId);
        if (_ownFieldType == "enum")
        {
            RefreshOwnFieldEnumValueInputs();
        }
    }

    private void RefreshOwnFieldEnumValueInputs(IReadOnlyList<string>? initialValues = null)
    {
        if (_ownFieldType != "enum" ||
            _ownFieldEnumId is not Guid enumId ||
            _taskVocabulary?.Enums.FirstOrDefault(definition => definition.Id == enumId) is not { } enumeration ||
            enumeration.Values.Count == 0)
        {
            _ownFieldEnumValueOptions = [];
            _ownFieldSelectedEnumValueOption = null;
            _ownFieldEnumValueChoices = [];
            return;
        }

        if (_ownFieldMultipleDraft)
        {
            var selected = initialValues is not null
                ? initialValues.ToHashSet(StringComparer.OrdinalIgnoreCase)
                : _ownFieldEnumValueChoices
                    .Where(choice => choice.IsSelected)
                    .Select(choice => choice.Value)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
            _ownFieldEnumValueChoices = enumeration.Values
                .Select(value => new TaskFieldEnumChoice(
                    value.Id.ToString("D"),
                    value.Name,
                    selected.Contains(value.Id.ToString("D"))))
                .ToArray();
            _ownFieldEnumValueOptions = [];
            _ownFieldSelectedEnumValueOption = null;
        }
        else
        {
            var current = initialValues is not null
                ? initialValues.FirstOrDefault()
                : _ownFieldSelectedEnumValueOption?.Value;
            var options = new List<TaskFieldEditEnumOption>
            {
                new(string.Empty, T(L10nKeys.TaskDetailClear)),
            };
            options.AddRange(enumeration.Values.Select(value =>
                new TaskFieldEditEnumOption(value.Id.ToString("D"), value.Name)));
            _ownFieldEnumValueOptions = options;
            _ownFieldSelectedEnumValueOption = options.FirstOrDefault(option =>
                string.Equals(option.Value, current, StringComparison.OrdinalIgnoreCase)) ?? options[0];
            _ownFieldEnumValueChoices = [];
        }
    }

    private bool TryBuildOwnField(out TaskerNewOwnField draft, out string validation)
    {
        draft = null!;
        validation = string.Empty;
        var name = _ownFieldNameDraft.Trim();
        if (name.Length == 0)
        {
            validation = string.Format(
                T(L10nKeys.ErrorValidationRequired),
                T(L10nKeys.ErrorLabelFieldName));
            return false;
        }

        if (name.Length > 100 ||
            !name.All(c => char.IsLetterOrDigit(c) ||
                           char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark))
        {
            validation = T(L10nKeys.SettingsFieldNameInvalid);
            return false;
        }

        if (_ownFieldType is not ("string" or "int" or "float" or "bool" or "date" or "enum"))
        {
            validation = T(L10nKeys.TaskDetailInvalid);
            return false;
        }

        if (_selectedTask?.FieldViews.Any(field =>
                field.FieldId != _editingOwnFieldId &&
                string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase)) == true)
        {
            validation = T(L10nKeys.SettingsFieldNameTaken);
            return false;
        }

        Guid? enumId = null;
        if (_ownFieldType == "enum")
        {
            if (_ownFieldEnumId is not Guid selectedEnumId ||
                _taskVocabulary?.Enums.FirstOrDefault(definition => definition.Id == selectedEnumId) is null)
            {
                validation = T(L10nKeys.SettingsFieldEnumRequired);
                return false;
            }

            enumId = selectedEnumId;
        }

        if (!TryBuildOwnFieldValues(
                _ownFieldType,
                _ownFieldMultipleDraft,
                _ownFieldRequiredDraft,
                out var values,
                out validation))
        {
            return false;
        }

        draft = new TaskerNewOwnField(
            name,
            _ownFieldType,
            values,
            _ownFieldRequiredDraft,
            _ownFieldMultipleDraft,
            enumId);
        return true;
    }

    private bool TryBuildOwnFieldValues(
        string type,
        bool multiple,
        bool required,
        out string[] values,
        out string validation)
    {
        validation = string.Empty;
        values = [];
        if (type == "enum")
        {
            if (multiple)
            {
                values = _ownFieldEnumValueChoices
                    .Where(choice => choice.IsSelected)
                    .Select(choice => choice.Value)
                    .ToArray();
            }
            else
            {
                var selected = _ownFieldSelectedEnumValueOption?.Value ?? string.Empty;
                values = selected.Length == 0 ? [] : [selected];
            }
        }
        else if (type == "bool" && !multiple)
        {
            values = [_ownFieldBoolDraft ? "true" : "false"];
        }
        else
        {
            var raw = _ownFieldValueDraft ?? string.Empty;
            if (multiple)
            {
                var result = new List<string>();
                foreach (var line in raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                {
                    var text = line.Trim();
                    if (text.Length == 0)
                    {
                        continue;
                    }

                    if (!TryNormalizeFieldValue(type, text, out var normalized))
                    {
                        validation = T(L10nKeys.TaskDetailInvalid);
                        return false;
                    }

                    result.Add(normalized);
                }

                values = result.ToArray();
            }
            else
            {
                var single = raw.Trim();
                if (single.Length == 0)
                {
                    values = [];
                }
                else if (!TryNormalizeFieldValue(type, single, out var normalized))
                {
                    validation = T(L10nKeys.TaskDetailInvalid);
                    return false;
                }
                else
                {
                    values = [normalized];
                }
            }
        }

        if (required && values.Length == 0)
        {
            validation = T(L10nKeys.TaskDetailRequired);
            values = [];
            return false;
        }

        return true;
    }

    private void RebuildTaskFieldManagementOptions(TaskerTaskDetails detail)
    {
        _addableTaskFields = (_taskVocabulary?.Fields ?? [])
            .Where(definition =>
                detail.FieldViews.All(field => field.FieldId != definition.Id) &&
                detail.FieldViews.All(field => !string.Equals(field.Name, definition.Name, StringComparison.OrdinalIgnoreCase)))
            .Select(definition => new TaskFieldCatalogOption(
                definition.Id,
                definition.Name,
                FieldTypeLabel(definition.Type, definition.Multiple)))
            .ToArray();
        RebuildOwnFieldOptions();
    }

    private async Task RefreshTaskCardAfterFieldConflictAsync(string workspaceKey, Guid projectId, Guid taskId)
    {
        if (_taskDetailSource is not { } source || _selectedTaskId != taskId)
        {
            return;
        }

        try
        {
            var refreshed = await source.GetTaskAsync(workspaceKey, projectId, taskId, CancellationToken.None);
            if (refreshed is not null && _selectedTaskId == taskId && _taskCardProjectId == projectId)
            {
                PopulateTaskCard(refreshed);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
        }
    }

    private bool TryBuildTaskFieldValues(
        TaskerTaskFieldView field,
        out IReadOnlyList<string> values,
        out string validation)
    {
        validation = string.Empty;
        if (field.Type == "enum")
        {
            if (field.Multiple)
            {
                values = _fieldEditEnumChoices
                    .Where(choice => choice.IsSelected)
                    .Select(choice => choice.Value)
                    .ToArray();
            }
            else
            {
                var selected = _fieldEditSelectedEnumOption?.Value ?? string.Empty;
                values = selected.Length == 0 ? [] : [selected];
            }

            if (field.Required && values.Count == 0)
            {
                validation = T(L10nKeys.TaskDetailRequired);
                return false;
            }

            return true;
        }

        if (field.Type == "bool" && !field.Multiple)
        {
            values = [_fieldEditBoolDraft ? "true" : "false"];
            return true;
        }

        var raw = _fieldEditDraft ?? string.Empty;
        if (field.Multiple)
        {
            var result = new List<string>();
            foreach (var draft in _fieldEditDrafts)
            {
                if (draft.Value.Contains('\n') || draft.Value.Contains('\r'))
                {
                    validation = T(L10nKeys.TaskDetailNoLineBreaks);
                    values = [];
                    return false;
                }

                var text = draft.Value.Trim();
                if (text.Length == 0)
                {
                    continue;
                }

                if (!TryNormalizeFieldValue(field.Type, text, out var normalized))
                {
                    validation = T(L10nKeys.TaskDetailInvalid);
                    values = [];
                    return false;
                }

                result.Add(normalized);
            }

            if (field.Required && result.Count == 0)
            {
                validation = T(L10nKeys.TaskDetailRequired);
                values = [];
                return false;
            }

            values = result.ToArray();
            return true;
        }

        var single = raw.Trim();
        if (single.Length == 0)
        {
            if (field.Required)
            {
                validation = T(L10nKeys.TaskDetailRequired);
                values = [];
                return false;
            }

            values = [];
            return true;
        }

        if (!TryNormalizeFieldValue(field.Type, single, out var value))
        {
            validation = T(L10nKeys.TaskDetailInvalid);
            values = [];
            return false;
        }

        values = [value];
        return true;
    }

    private static bool TryNormalizeFieldValue(string type, string text, out string value)
    {
        value = string.Empty;
        switch (type)
        {
            case "string":
                if (text.Length > 2000)
                {
                    return false;
                }

                value = text;
                return true;
            case "int":
                if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer))
                {
                    return false;
                }

                value = integer.ToString(CultureInfo.InvariantCulture);
                return true;
            case "float":
                var canonical = text.Replace(',', '.');
                if (!double.TryParse(canonical, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
                    !double.IsFinite(number))
                {
                    return false;
                }

                value = number.ToString("R", CultureInfo.InvariantCulture);
                return true;
            case "bool":
                var lower = text.ToLowerInvariant();
                if (lower is not ("true" or "false"))
                {
                    return false;
                }

                value = lower;
                return true;
            case "date":
                if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    return false;
                }

                value = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return true;
            default:
                return false;
        }
    }

    private async Task LoadCreateTaskVocabularyAsync(
        string workspaceKey,
        Guid projectId,
        ITaskerTaskDetailSource source,
        CancellationTokenSource cts)
    {
        try
        {
            var vocabulary = await source.GetTaskVocabularyAsync(workspaceKey, projectId, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_createTaskCts, cts) || !_isCreateTaskOpen)
            {
                return;
            }

            if (vocabulary is null || vocabulary.TaskTypes.Count == 0)
            {
                _createTaskVocabulary = TaskerTaskVocabulary.Empty;
                _createTaskLoadError = string.Format(
                    T(L10nKeys.TaskDetailLoadFailed),
                    "No task types in the project");
            }
            else
            {
                _createTaskVocabulary = vocabulary;
                PrepareCreateTaskDefaults();
                _createTaskLoadError = string.Empty;
            }

            _isCreateTaskLoading = false;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_createTaskCts, cts) || !_isCreateTaskOpen)
            {
                return;
            }

            _isCreateTaskLoading = false;
            _createTaskLoadError = string.Format(T(L10nKeys.TaskDetailLoadFailed), exception.Message);
        }
        finally
        {
            if (ReferenceEquals(_createTaskCts, cts))
            {
                _createTaskCts = null;
                cts.Dispose();
                NotifyCreateTaskChanged();
            }
        }
    }

    private void PrepareCreateTaskDefaults()
    {
        _createTaskTypes = _createTaskVocabulary.TaskTypes
            .Select(type => new TaskCreateTypeOption(type.Id, type.Name))
            .ToArray();
        var seriesItems = _snapshot?.TaskList?.Series ?? [];
        _createTaskDefaultSeriesId = seriesItems.Count > 0 ? seriesItems[0].Id : null;
        _createTaskSeriesOptions = seriesItems
            .Select((series, index) => new TaskCreateSeriesItem
            {
                Id = series.Id,
                Name = string.IsNullOrWhiteSpace(series.Prefix) ? series.Name : series.Prefix,
                IsSelected = index == 0,
            })
            .ToArray();
        var linkTypes = _createTaskVocabulary.AllLinkTypes;
        _createTaskParentLinkType = linkTypes.FirstOrDefault(type => type.Hierarchical && !type.IsSymmetric);
        var linkOptions = new List<TaskCreateLinkOption>();
        foreach (var linkType in linkTypes.Where(type => !type.Hierarchical))
        {
            var outwardName = string.IsNullOrWhiteSpace(linkType.OutwardName)
                ? linkType.Name
                : linkType.OutwardName;
            linkOptions.Add(new TaskCreateLinkOption(linkType.Id, outwardName, true));
            var sameSides = linkType.IsSymmetric ||
                string.Equals(linkType.OutwardName, linkType.InwardName, StringComparison.Ordinal);
            if (!sameSides && !string.IsNullOrWhiteSpace(linkType.InwardName))
            {
                linkOptions.Add(new TaskCreateLinkOption(linkType.Id, linkType.InwardName, false));
            }
        }

        _createTaskLinkOptions = linkOptions;
        _selectedCreateTaskLinkOption = linkOptions.FirstOrDefault();
        _createTaskLinks = [];
        _createTaskParent = null;
        _createTaskParentQuery = string.Empty;
        _createTaskParentError = string.Empty;
        _createTaskLinkQuery = string.Empty;
        _createTaskLinkError = string.Empty;
        _createTaskParentResolving = false;
        _createTaskLinkResolving = false;
        if (_createTaskTypes.Count > 0)
        {
            ApplyCreateTaskType(_createTaskTypes[0].Id, preserveStatus: false);
        }
        else
        {
            NotifyCreateTaskChanged();
        }
    }

    private void ApplyCreateTaskType(Guid typeId, bool preserveStatus)
    {
        UnsubscribeCreateTaskFields();
        var type = _createTaskVocabulary.TaskTypes.FirstOrDefault(candidate => candidate.Id == typeId);
        _createTaskTypeId = type?.Id;
        _selectedCreateTaskType = _createTaskTypes.FirstOrDefault(option => option.Id == typeId);

        var previousStatusId = _createTaskStatusId;
        var statuses = type is null ? [] : StatusesForType(typeId, _createTaskVocabulary);
        _createTaskStatuses = statuses
            .Select((status, index) => new TaskCreateStatusOption(
                status.Id,
                status.Name,
                status.Color,
                ResolveStatusGlyph(status, index, statuses.Length)))
            .ToArray();
        _selectedCreateTaskStatus = (preserveStatus
                ? _createTaskStatuses.FirstOrDefault(status => status.Id == previousStatusId)
                : null) ??
            _createTaskStatuses.FirstOrDefault();
        _createTaskStatusId = _selectedCreateTaskStatus?.Id;
        _createTaskFields = type is null ? [] : BuildCreateTaskFields(type, _createTaskVocabulary);
        foreach (var field in _createTaskFields)
        {
            field.PropertyChanged += OnCreateTaskFieldPropertyChanged;
        }

        _createTaskError = string.Empty;
        NotifyCreateTaskChanged();
    }

    private IReadOnlyList<TaskCreateFieldItem> BuildCreateTaskFields(
        TaskerTaskTypeSummary type,
        TaskerTaskVocabulary vocabulary)
    {
        var definitions = new Dictionary<Guid, TaskerFieldDefinition>();
        foreach (var definition in vocabulary.Fields)
        {
            definitions[definition.Id] = definition;
        }

        var fields = new List<TaskCreateFieldItem>();
        foreach (var fieldId in type.FieldIds)
        {
            if (!definitions.TryGetValue(fieldId, out var definition))
            {
                continue;
            }

            var required = type.IsFieldRequired(fieldId);
            var enumOptions = Array.Empty<TaskFieldEditEnumOption>();
            var enumChoices = Array.Empty<TaskFieldEnumChoice>();
            TaskFieldEditEnumOption? selectedEnumOption = null;
            if (definition.Type == "enum")
            {
                var enumDefinition = vocabulary.Enums.FirstOrDefault(item => item.Id == definition.EnumId);
                if (definition.Multiple)
                {
                    enumChoices = enumDefinition?.Values
                        .Select(value => new TaskFieldEnumChoice(value.Id.ToString("D"), value.Name, false))
                        .ToArray() ?? [];
                }
                else
                {
                    var options = new List<TaskFieldEditEnumOption>
                    {
                        new(string.Empty, T(L10nKeys.TaskDetailClear)),
                    };
                    if (enumDefinition is not null)
                    {
                        options.AddRange(enumDefinition.Values.Select(value =>
                            new TaskFieldEditEnumOption(value.Id.ToString("D"), value.Name)));
                    }

                    enumOptions = options.ToArray();
                    selectedEnumOption = enumOptions[0];
                }
            }

            fields.Add(new TaskCreateFieldItem
            {
                FieldId = definition.Id,
                Name = definition.Name,
                Label = required ? definition.Name + " *" : definition.Name,
                Type = definition.Type,
                Multiple = definition.Multiple,
                Required = required,
                EnumId = definition.EnumId,
                TypeLabel = FieldTypeLabel(definition.Type, definition.Multiple),
                Placeholder = definition.Type == "date" ? "yyyy-MM-dd" : T(L10nKeys.TaskDetailValue),
                EnumOptions = enumOptions,
                EnumChoices = enumChoices,
                SelectedEnumOption = selectedEnumOption,
            });
        }

        return fields;
    }

    private string FieldTypeLabel(string type, bool multiple)
    {
        var key = type switch
        {
            "string" => L10nKeys.TaskDetailTypeString,
            "int" => L10nKeys.TaskDetailTypeInt,
            "float" => L10nKeys.TaskDetailTypeFloat,
            "bool" => L10nKeys.TaskDetailTypeBool,
            "date" => L10nKeys.TaskDetailTypeDate,
            "enum" => L10nKeys.TaskDetailTypeEnum,
            _ => string.Empty,
        };
        var label = key.Length == 0 ? type : T(key);
        return multiple ? $"{label} · {T(L10nKeys.TaskDetailMultiple)}" : label;
    }

    private string ComputeCreateTaskMessage()
    {
        var problem = ComputeCreateTaskProblem();
        return problem.Length > 0 ? problem : _createTaskError;
    }

    private string ComputeCreateTaskProblem()
    {
        if (!_createTaskAttempted)
        {
            return string.Empty;
        }

        if (string.IsNullOrWhiteSpace(_createTaskTitle))
        {
            return T(L10nKeys.TaskCreateTitleRequired);
        }

        var missing = new List<string>();
        var invalid = new List<string>();
        foreach (var field in _createTaskFields)
        {
            if (IsCreateTaskFieldEmpty(field))
            {
                if (field.Required)
                {
                    missing.Add(field.Name);
                }

                continue;
            }

            if (!TryBuildCreateTaskFieldValues(field, out _, out var validation))
            {
                invalid.Add($"{field.Name}: {validation}");
            }
        }

        if (missing.Count > 0)
        {
            return string.Format(T(L10nKeys.TaskCreateMissingFields), string.Join(", ", missing));
        }

        if (invalid.Count > 0)
        {
            return invalid[0];
        }

        return _createTaskTypeId is null ? T(L10nKeys.TaskDetailInvalid) : string.Empty;
    }

    private static bool IsCreateTaskFieldEmpty(TaskCreateFieldItem field)
    {
        if (field.IsBool)
        {
            return !field.BoolTouched;
        }

        if (field.IsSingleEnum)
        {
            return string.IsNullOrEmpty(field.SelectedEnumOption?.Value);
        }

        if (field.IsMultipleEnum)
        {
            return !field.EnumChoices.Any(choice => choice.IsSelected);
        }

        return string.IsNullOrWhiteSpace(field.Value);
    }

    private bool TryBuildCreateTaskFieldValues(
        TaskCreateFieldItem field,
        out IReadOnlyList<string> values,
        out string validation)
    {
        validation = string.Empty;
        if (field.IsBool)
        {
            values = field.BoolTouched ? [field.BoolValue ? "true" : "false"] : [];
            if (field.Required && values.Count == 0)
            {
                validation = T(L10nKeys.TaskDetailRequired);
                return false;
            }

            return true;
        }

        if (field.IsSingleEnum)
        {
            var selected = field.SelectedEnumOption?.Value ?? string.Empty;
            values = selected.Length == 0 ? [] : [selected];
            if (field.Required && values.Count == 0)
            {
                validation = T(L10nKeys.TaskDetailRequired);
                return false;
            }

            return true;
        }

        if (field.IsMultipleEnum)
        {
            values = field.EnumChoices
                .Where(choice => choice.IsSelected)
                .Select(choice => choice.Value)
                .ToArray();
            if (field.Required && values.Count == 0)
            {
                validation = T(L10nKeys.TaskDetailRequired);
                return false;
            }

            return true;
        }

        var raw = field.Value ?? string.Empty;
        if (field.Multiple)
        {
            var result = new List<string>();
            foreach (var line in raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                var text = line.Trim();
                if (text.Length == 0)
                {
                    continue;
                }

                if (!TryNormalizeFieldValue(field.Type, text, out var normalized))
                {
                    validation = T(L10nKeys.TaskDetailInvalid);
                    values = [];
                    return false;
                }

                result.Add(normalized);
            }

            if (field.Required && result.Count == 0)
            {
                validation = T(L10nKeys.TaskDetailRequired);
                values = [];
                return false;
            }

            values = result.ToArray();
            return true;
        }

        var single = raw.Trim();
        if (single.Length == 0)
        {
            values = [];
            if (field.Required)
            {
                validation = T(L10nKeys.TaskDetailRequired);
                return false;
            }

            return true;
        }

        if (!TryNormalizeFieldValue(field.Type, single, out var value))
        {
            validation = T(L10nKeys.TaskDetailInvalid);
            values = [];
            return false;
        }

        values = [value];
        return true;
    }

    private TaskCreateTaskReference CreateTaskReference(TaskerTaskSummary task)
    {
        return new TaskCreateTaskReference(task.Id, FormatReference(task, TaskSeriesPrefixes()), task.Title);
    }

    private bool TryBuildCreateTaskRequest(Guid typeId, out TaskerCreateTaskRequest request)
    {
        request = null!;
        if (ComputeCreateTaskProblem().Length > 0)
        {
            return false;
        }

        var changes = new List<TaskerTaskFieldChange>();
        foreach (var field in _createTaskFields)
        {
            if (IsCreateTaskFieldEmpty(field))
            {
                continue;
            }

            if (!TryBuildCreateTaskFieldValues(field, out var values, out _))
            {
                return false;
            }

            changes.Add(new TaskerTaskFieldChange(field.FieldId, values));
        }

        var seriesIds = _createTaskSeriesOptions
            .Where(series => series.IsSelected)
            .Select(series => series.Id)
            .ToArray();
        var links = new List<TaskerNewTaskLink>();
        if (_createTaskParent is { } parent && _createTaskParentLinkType is { } parentLinkType)
        {
            // Like macOS TaskCreateModel: the existing task is the outward side of the
            // hierarchical link, so the newly created task is its child (inward).
            links.Add(new TaskerNewTaskLink(parentLinkType.Id, parent.TaskId, Outward: false));
        }

        links.AddRange(_createTaskLinks.Select(link =>
            new TaskerNewTaskLink(link.LinkTypeId, link.Target.TaskId, link.Outward)));
        request = new TaskerCreateTaskRequest(
            _createTaskTitle.Trim(),
            string.IsNullOrEmpty(_createTaskDescription) ? null : _createTaskDescription,
            typeId,
            _createTaskStatusId,
            seriesIds.Length > 0 ? seriesIds : null,
            changes.Count > 0 ? changes : null,
            links.Count > 0 ? links : null);
        return true;
    }

    private void OnCreateTaskFieldPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        NotifyCreateTaskMessageChanged();
    }

    private void NotifyCreateTaskMessageChanged()
    {
        OnPropertyChanged(nameof(CreateTaskMessage));
        OnPropertyChanged(nameof(HasCreateTaskMessage));
    }

    private void UnsubscribeCreateTaskFields()
    {
        foreach (var field in _createTaskFields)
        {
            field.PropertyChanged -= OnCreateTaskFieldPropertyChanged;
        }
    }

    private bool HasCreateTaskDraftChanges()
    {
        if (!string.IsNullOrWhiteSpace(_createTaskTitle) ||
            !string.IsNullOrWhiteSpace(_createTaskDescription))
        {
            return true;
        }

        if (_createTaskFields.Any(field => !IsCreateTaskFieldEmpty(field)))
        {
            return true;
        }

        if (_createTaskParent is not null || _createTaskLinks.Count > 0)
        {
            return true;
        }

        foreach (var series in _createTaskSeriesOptions)
        {
            // The first series is selected by default; only a change from that baseline is a draft.
            if (series.IsSelected != (series.Id == _createTaskDefaultSeriesId))
            {
                return true;
            }
        }

        return false;
    }

    private void ResetCreateTaskDraft()
    {
        CancelCreateTaskReferenceRequest();
        UnsubscribeCreateTaskFields();
        _isCreateTaskDiscardConfirmOpen = false;
        _createTaskDefaultSeriesId = null;
        _createTaskTitle = string.Empty;
        _createTaskDescription = string.Empty;
        _createTaskError = string.Empty;
        _createTaskAttempted = false;
        _createTaskVocabulary = TaskerTaskVocabulary.Empty;
        _createTaskTypes = [];
        _createTaskStatuses = [];
        _selectedCreateTaskType = null;
        _selectedCreateTaskStatus = null;
        _createTaskFields = [];
        _createTaskSeriesOptions = [];
        _createTaskTypeId = null;
        _createTaskStatusId = null;
        _createTaskParentLinkType = null;
        _createTaskParent = null;
        _createTaskParentQuery = string.Empty;
        _createTaskParentError = string.Empty;
        _createTaskParentResolving = false;
        _createTaskLinkOptions = [];
        _selectedCreateTaskLinkOption = null;
        _createTaskLinkQuery = string.Empty;
        _createTaskLinkError = string.Empty;
        _createTaskLinkResolving = false;
        _createTaskLinks = [];
    }

    private void CancelCreateTaskRequest()
    {
        var cts = _createTaskCts;
        _createTaskCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void CancelCreateTaskReferenceRequest()
    {
        var cts = _createTaskReferenceCts;
        _createTaskReferenceCts = null;
        _createTaskParentResolving = false;
        _createTaskLinkResolving = false;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void CloseCreateTaskInternal()
    {
        CancelCreateTaskRequest();
        UnsubscribeCreateTaskFields();
        var wasOpen = _isCreateTaskOpen;
        _isCreateTaskOpen = false;
        _isCreateTaskLoading = false;
        _isCreateTaskSubmitting = false;
        _createTaskWorkspaceKey = null;
        _createTaskProjectId = null;
        _createTaskLoadError = string.Empty;
        ResetCreateTaskDraft();
        if (wasOpen)
        {
            NotifyCreateTaskChanged();
        }
    }

    private void NotifyCreateTaskChanged()
    {
        foreach (var propertyName in CreateTaskPropertyNames)
        {
            OnPropertyChanged(propertyName);
        }
    }

    private void ShowToast(string message, bool isFailure = false)
    {
        CancelToastTimer();
        _toastMessage = message;
        _toastIsFailure = isFailure;
        NotifyToastChanged();
        if (message.Length == 0)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _toastCts = cts;
        _ = DismissToastAfterDelayAsync(cts);
    }

    [RelayCommand]
    private void DismissToast()
    {
        CancelToastTimer();
        if (_toastMessage.Length == 0)
        {
            return;
        }

        _toastMessage = string.Empty;
        _toastIsFailure = false;
        NotifyToastChanged();
    }

    private async Task DismissToastAfterDelayAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(ToastDuration, cts.Token);
            if (!ReferenceEquals(_toastCts, cts))
            {
                return;
            }

            _toastCts = null;
            _toastMessage = string.Empty;
            _toastIsFailure = false;
            NotifyToastChanged();
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            cts.Dispose();
        }
    }

    private void CancelToastTimer()
    {
        var cts = _toastCts;
        _toastCts = null;
        if (cts is not null)
        {
            cts.Cancel();
        }
    }

    private void NotifyToastChanged()
    {
        foreach (var propertyName in ToastPropertyNames)
        {
            OnPropertyChanged(propertyName);
        }
    }

    private static bool FieldValuesEqual(TaskerTaskFieldView field, IReadOnlyList<string> values)
    {
        if (field.Values.Length != values.Count)
        {
            return false;
        }

        var comparison = field.Type == "enum" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        for (var index = 0; index < values.Count; index++)
        {
            if (!string.Equals(field.Values[index], values[index], comparison))
            {
                return false;
            }
        }

        return true;
    }

    private async Task PersistTaskFieldValuesAsync(TaskerTaskFieldView field, IReadOnlyList<string> values)
    {
        if (!IsTaskCardReady || _isTaskFieldSaving || _selectedTask is not { } details)
        {
            return;
        }

        var snapshot = _snapshot;
        if (snapshot?.WorkspaceKey is not { } workspaceKey || snapshot.SelectedProject?.Id is not { } projectId)
        {
            return;
        }

        if (_taskDetailSource is not { } source)
        {
            _taskCardActionMessage = string.Format(
                T(L10nKeys.TaskDetailFailed),
                "Task details are not available");
            NotifyTaskCardChanged();
            return;
        }

        var taskId = details.Id;
        _isTaskFieldSaving = true;
        _taskCardActionMessage = string.Empty;
        _taskFieldValidationMessage = string.Empty;
        NotifyTaskCardChanged();
        try
        {
            var updated = await source.UpdateTaskFieldsAsync(
                workspaceKey,
                projectId,
                taskId,
                [new TaskerTaskFieldChange(field.FieldId, values)],
                details.Version);
            if (_selectedTaskId != taskId)
            {
                return;
            }

            ClearTaskFieldEditState();
            PopulateTaskCard(updated);
            await RefreshNowAsync(refreshBoard: true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (TaskerApiException exception) when (IsTaskConflict(exception))
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            await LoadTaskCardAsync(taskId);
            if (_selectedTaskId == taskId)
            {
                _taskCardActionMessage = T(L10nKeys.TaskDetailConflictTitle);
                NotifyTaskCardChanged();
            }
        }
        catch (Exception exception)
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            _taskCardActionMessage = string.Format(T(L10nKeys.TaskDetailFailed), exception.Message);
        }
        finally
        {
            if (_selectedTaskId == taskId)
            {
                _isTaskFieldSaving = false;
                RebuildTaskCardVocabularyState();
                NotifyTaskCardChanged();
            }
        }
    }

    private async Task ApplyTaskTypeChangeAsync(Guid typeId, Guid? statusId)
    {
        if (!IsTaskCardReady || _isTaskTypeUpdating || _selectedTask is not { } details)
        {
            return;
        }

        var snapshot = _snapshot;
        if (snapshot?.WorkspaceKey is not { } workspaceKey || snapshot.SelectedProject?.Id is not { } projectId)
        {
            return;
        }

        if (_taskDetailSource is not { } source)
        {
            _taskCardActionMessage = string.Format(
                T(L10nKeys.TaskDetailFailed),
                "Task details are not available");
            NotifyTaskCardChanged();
            return;
        }

        var taskId = details.Id;
        _isTaskTypeUpdating = true;
        _taskCardActionMessage = string.Empty;
        _taskFieldValidationMessage = string.Empty;
        NotifyTaskCardChanged();
        try
        {
            var updated = await source.UpdateTaskTypeAsync(
                workspaceKey,
                projectId,
                taskId,
                typeId,
                statusId,
                details.Version);
            if (_selectedTaskId != taskId)
            {
                return;
            }

            _pendingTaskTypeId = null;
            _taskTypeStatusChoices = [];
            PopulateTaskCard(updated);
            await RefreshNowAsync(refreshBoard: true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (TaskerApiException exception) when (IsTaskConflict(exception))
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            await LoadTaskCardAsync(taskId);
            if (_selectedTaskId == taskId)
            {
                _taskCardActionMessage = T(L10nKeys.TaskDetailConflictTitle);
                NotifyTaskCardChanged();
            }
        }
        catch (TaskerApiException exception) when (
            exception.StatusCode == 404 || exception.Code == "entity.notFound")
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            await LoadTaskCardAsync(taskId);
        }
        catch (Exception exception)
        {
            if (_selectedTaskId != taskId)
            {
                return;
            }

            _taskCardActionMessage = string.Format(T(L10nKeys.TaskDetailFailed), exception.Message);
        }
        finally
        {
            if (_selectedTaskId == taskId)
            {
                _isTaskTypeUpdating = false;
                NotifyTaskCardChanged();
            }
        }
    }

    private static bool IsTaskConflict(TaskerApiException exception)
    {
        return exception.Code == "entity.modified" || exception.StatusCode == 409;
    }

    private bool IsAdministrationSnapshotValid =>
        _snapshot is
        {
            State: TaskerDaemonState.Running,
            WorkspaceKey: not null,
            SelectedProject: not null,
        } snapshot &&
        string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase);

    private async Task RefreshAdministrationIfNeededAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedSection == AppSection.Settings &&
            _settingsPhase is AdministrationPhase.Idle or AdministrationPhase.Error)
        {
            await LoadProjectSettingsAsync(cancellationToken);
        }
        if (SelectedSection == AppSection.Settings &&
            _membersPhase is MembersPhase.Idle or MembersPhase.Error)
        {
            await LoadProjectMembersAsync(cancellationToken);
        }
        else if (SelectedSection == AppSection.Admin &&
                 _adminPhase is AdministrationPhase.Idle or AdministrationPhase.Error)
        {
            await LoadAdminAsync(cancellationToken);
        }
    }

    private async Task LoadProjectSettingsAsync(CancellationToken cancellationToken = default)
    {
        if (_snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: not null,
                SelectedProject: not null,
            } snapshot ||
            !string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var workspaceKey = snapshot.WorkspaceKey;
        var projectId = snapshot.SelectedProject.Id;
        CancelSettingsRequest();
        _settingsWorkspaceKey = workspaceKey;
        _settingsProjectId = projectId;
        ResetSettingsCrudSession();
        var cts = cancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : new CancellationTokenSource();
        _settingsCts = cts;
        _settingsPhase = AdministrationPhase.Loading;
        _settingsError = string.Empty;
        NotifyAdministrationChanged();
        try
        {
            if (_administrationSource is null)
            {
                throw new TaskerApiException("Project settings are not available");
            }

            var data = await _administrationSource.GetProjectSettingsAsync(workspaceKey, projectId, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_settingsCts, cts))
            {
                return;
            }

            if (data is null)
            {
                _settingsData = null;
                _settingsSections = [];
                _settingsError = string.Format(T(L10nKeys.SettingsLoadFailed), "The project was not found");
                _settingsPhase = AdministrationPhase.Error;
            }
            else
            {
                _settingsData = data;
                _settingsSections = BuildSettingsSections(data);
                _settingsError = string.Empty;
                _settingsPhase = AdministrationPhase.Ready;
                OnPropertyChanged(nameof(CanEditSettings));
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (ReferenceEquals(_settingsCts, cts))
            {
                _settingsPhase = AdministrationPhase.Idle;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return;
        }
        catch (Exception exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_settingsCts, cts))
            {
                return;
            }

            _settingsData = null;
            _settingsSections = [];
            _settingsError = string.Format(T(L10nKeys.SettingsLoadFailed), exception.Message);
            _settingsPhase = AdministrationPhase.Error;
        }
        finally
        {
            if (ReferenceEquals(_settingsCts, cts))
            {
                _settingsCts = null;
                cts.Dispose();
                NotifyAdministrationChanged();
            }
        }
    }

    private async Task LoadAdminAsync(CancellationToken cancellationToken = default)
    {
        if (_isAdminBusy)
        {
            return;
        }

        if (_snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: not null,
                SelectedProject: not null,
            } snapshot ||
            !string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var workspaceKey = snapshot.WorkspaceKey;
        CancelAdminRequest();
        _adminWorkspaceKey = workspaceKey;
        var cts = cancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : new CancellationTokenSource();
        _adminCts = cts;
        _adminPhase = AdministrationPhase.Loading;
        _adminError = string.Empty;
        _adminActionMessage = string.Empty;
        _isAdminActionError = false;
        _hasAdminIssuedToken = false;
        _adminIssuedTokenName = string.Empty;
        _adminIssuedTokenValue = string.Empty;
        CloseAdminDialogCore();
        NotifyAdministrationChanged();
        try
        {
            if (_administrationSource is null)
            {
                throw new TaskerApiException("The admin panel is not available");
            }

            var data = await _administrationSource.GetAdminDataAsync(workspaceKey, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_adminCts, cts))
            {
                return;
            }

            if (data is null)
            {
                _adminData = null;
                _adminSections = [];
                _adminError = string.Format(T(L10nKeys.AdminLoadFailed), "The current user is not available");
                _adminPhase = AdministrationPhase.Error;
            }
            else
            {
                ApplyAdminData(data, resetLocalProfileDraft: true);
                _adminError = string.Empty;
                _adminPhase = AdministrationPhase.Ready;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (ReferenceEquals(_adminCts, cts))
            {
                _adminPhase = AdministrationPhase.Idle;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return;
        }
        catch (Exception exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_adminCts, cts))
            {
                return;
            }

            _adminData = null;
            _adminSections = [];
            _adminError = string.Format(T(L10nKeys.AdminLoadFailed), exception.Message);
            _adminPhase = AdministrationPhase.Error;
            CloseAdminDialogCore();
        }
        finally
        {
            if (ReferenceEquals(_adminCts, cts))
            {
                _adminCts = null;
                cts.Dispose();
                NotifyAdministrationChanged();
            }
        }
    }

    private void CancelSettingsRequest()
    {
        var cts = _settingsCts;
        _settingsCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void CancelAdminRequest()
    {
        var cts = _adminCts;
        _adminCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    [RelayCommand]
    private async Task RefreshMembersAsync()
    {
        await LoadProjectMembersAsync();
    }

    private static bool IsMembershipServerOnlyError(TaskerApiException exception)
    {
        return exception.Message.Contains("available only on the server", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsMemberConflict(Exception exception)
    {
        return exception is TaskerApiException api &&
               (api.Code == "entity.modified" || api.StatusCode == 409);
    }

    private string MemberOperationError(Exception exception)
    {
        if (exception is TaskerApiException api && api.Code == "project.lastPerson")
        {
            return T(L10nKeys.SettingsMemberLast);
        }

        if (IsMemberConflict(exception))
        {
            return T(L10nKeys.SettingsModified);
        }

        return string.Format(T(L10nKeys.SettingsFailed), exception.Message);
    }

    private async Task LoadProjectMembersAsync(CancellationToken cancellationToken = default)
    {
        if (_snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: not null,
                SelectedProject: not null,
            } snapshot ||
            !string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var workspaceKey = snapshot.WorkspaceKey;
        var projectId = snapshot.SelectedProject.Id;
        CancelMembersRequest();
        var cts = cancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : new CancellationTokenSource();
        _membersCts = cts;
        _membersPhase = MembersPhase.Loading;
        _membersError = string.Empty;
        NotifyAdministrationChanged();
        try
        {
            if (_projectMembersSource is null)
            {
                if (ReferenceEquals(_membersCts, cts))
                {
                    _settingsMembersRaw = [];
                    _settingsMembers = [];
                    _membersPhase = MembersPhase.ServerOnly;
                    _membersError = string.Empty;
                }

                return;
            }

            var members = await _projectMembersSource.GetProjectMembersAsync(workspaceKey, projectId, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_membersCts, cts))
            {
                return;
            }

            _settingsMembersRaw = members;
            RebuildSettingsMembers();
            _membersPhase = MembersPhase.Ready;
            _membersError = string.Empty;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (ReferenceEquals(_membersCts, cts))
            {
                _membersPhase = MembersPhase.Idle;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return;
        }
        catch (TaskerApiException exception) when (IsMembershipServerOnlyError(exception))
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_membersCts, cts))
            {
                return;
            }

            _settingsMembersRaw = [];
            _settingsMembers = [];
            _membersPhase = MembersPhase.ServerOnly;
            _membersError = string.Empty;
        }
        catch (Exception exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_membersCts, cts))
            {
                return;
            }

            _settingsMembersRaw = [];
            _settingsMembers = [];
            _membersPhase = MembersPhase.Error;
            _membersError = string.Format(T(L10nKeys.SettingsMembersLoadFailed), exception.Message);
        }
        finally
        {
            if (ReferenceEquals(_membersCts, cts))
            {
                _membersCts = null;
                cts.Dispose();
                NotifyAdministrationChanged();
            }
        }
    }

    [RelayCommand]
    private async Task OpenAddProjectMemberAsync()
    {
        if (!CanAddProjectMember)
        {
            return;
        }

        _isMembersAddOpen = true;
        _memberSearchQuery = string.Empty;
        _memberCandidatesRaw = [];
        _visibleMemberCandidates = [];
        _memberCandidatesError = string.Empty;
        _memberRightsEditingId = null;
        _memberRightsTargetName = string.Empty;
        _memberRemoveConfirmId = null;
        _memberRemoveTargetName = string.Empty;
        NotifyAdministrationChanged();
        await LoadMemberCandidatesAsync();
    }

    [RelayCommand]
    private void CloseAddProjectMember()
    {
        if (_isMembersMutating)
        {
            return;
        }

        CancelMemberCandidatesRequest();
        _isMembersAddOpen = false;
        _memberSearchQuery = string.Empty;
        _memberCandidatesRaw = [];
        _visibleMemberCandidates = [];
        _memberCandidatesError = string.Empty;
        NotifyAdministrationChanged();
    }

    private async Task LoadMemberCandidatesAsync()
    {
        if (_snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: not null,
                SelectedProject: not null,
            } snapshot ||
            !string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase) ||
            _projectMembersSource is null)
        {
            return;
        }

        CancelMemberCandidatesRequest();
        var cts = new CancellationTokenSource();
        _memberCandidatesCts = cts;
        _isMemberCandidatesLoading = true;
        _memberCandidatesError = string.Empty;
        NotifyAdministrationChanged();
        try
        {
            var users = await _projectMembersSource.GetProjectMemberCandidatesAsync(
                snapshot.WorkspaceKey,
                cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_memberCandidatesCts, cts) || !_isMembersAddOpen)
            {
                return;
            }

            var memberIds = _settingsMembersRaw.Select(member => member.Id).ToHashSet();
            _memberCandidatesRaw = users.Where(user => !memberIds.Contains(user.Id)).ToArray();
            RebuildMemberCandidates();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_memberCandidatesCts, cts) || !_isMembersAddOpen)
            {
                return;
            }

            _memberCandidatesRaw = [];
            _visibleMemberCandidates = [];
            _memberCandidatesError = string.Format(T(L10nKeys.SettingsMembersCandidatesFailed), exception.Message);
        }
        finally
        {
            if (ReferenceEquals(_memberCandidatesCts, cts))
            {
                _memberCandidatesCts = null;
                _isMemberCandidatesLoading = false;
                cts.Dispose();
                NotifyAdministrationChanged();
            }
        }
    }

    [RelayCommand]
    private async Task AddProjectMemberAsync(ProjectMemberCandidateItem? candidate)
    {
        if (candidate is null || _isMembersMutating || _membersPhase != MembersPhase.Ready ||
            _snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: not null,
                SelectedProject: not null,
            } snapshot ||
            !string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase) ||
            _projectMembersSource is not { } source)
        {
            return;
        }

        var workspaceKey = snapshot.WorkspaceKey;
        var projectId = snapshot.SelectedProject.Id;
        _isMembersMutating = true;
        _membersMessage = string.Empty;
        _isMembersMessageError = false;
        NotifyAdministrationChanged();
        try
        {
            var rights = candidate.IsAgent ? new TaskerUserRights(true, true, true, true) : null;
            await source.AddProjectMemberAsync(workspaceKey, projectId, candidate.UserId, rights, CancellationToken.None);
            if (!IsMembersContext(workspaceKey, projectId))
            {
                return;
            }

            _membersMessage = T(L10nKeys.SettingsMemberAdded);
            _isMembersMessageError = false;
            CancelMemberCandidatesRequest();
            _isMembersAddOpen = false;
            _memberSearchQuery = string.Empty;
            _memberCandidatesRaw = [];
            _visibleMemberCandidates = [];
            _memberCandidatesError = string.Empty;
            await LoadProjectMembersAsync();
        }
        catch (Exception exception)
        {
            if (!IsMembersContext(workspaceKey, projectId))
            {
                return;
            }

            _membersMessage = MemberOperationError(exception);
            _isMembersMessageError = true;
            if (IsMemberConflict(exception))
            {
                await LoadProjectMembersAsync();
            }
        }
        finally
        {
            if (IsMembersContext(workspaceKey, projectId))
            {
                _isMembersMutating = false;
                NotifyAdministrationChanged();
            }
        }
    }

    private bool IsMembersContext(string workspaceKey, Guid projectId)
    {
        return _snapshot is { WorkspaceKey: { } currentKey, SelectedProject: { } project } &&
               string.Equals(currentKey, workspaceKey, StringComparison.Ordinal) &&
               project.Id == projectId;
    }

    [RelayCommand]
    private void EditProjectMemberRights(ProjectMemberItem? member)
    {
        if (member is null || !member.IsAgent || member.Rights is null || _isMembersMutating)
        {
            return;
        }

        _memberRightsEditingId = member.UserId;
        _memberRightsTargetName = member.Name;
        _memberRightsEditTasks = member.Rights.EditTasks;
        _memberRightsDeleteTasks = member.Rights.DeleteTasks;
        _memberRightsConfigureProject = member.Rights.ConfigureProject;
        _memberRightsManageSeries = member.Rights.ManageSeries;
        _memberRemoveConfirmId = null;
        _memberRemoveTargetName = string.Empty;
        _membersMessage = string.Empty;
        _isMembersMessageError = false;
        NotifyAdministrationChanged();
    }

    [RelayCommand]
    private void CancelMemberRights()
    {
        if (_isMembersMutating)
        {
            return;
        }

        _memberRightsEditingId = null;
        _memberRightsTargetName = string.Empty;
        NotifyAdministrationChanged();
    }

    [RelayCommand]
    private async Task SaveMemberRightsAsync()
    {
        if (_isMembersMutating || _memberRightsEditingId is not Guid userId ||
            _snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: not null,
                SelectedProject: not null,
            } snapshot ||
            !string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase) ||
            _projectMembersSource is not { } source)
        {
            return;
        }

        var workspaceKey = snapshot.WorkspaceKey;
        var projectId = snapshot.SelectedProject.Id;
        var rights = new TaskerUserRights(
            _memberRightsEditTasks,
            _memberRightsDeleteTasks,
            _memberRightsConfigureProject,
            _memberRightsManageSeries);
        _isMembersMutating = true;
        _membersMessage = string.Empty;
        _isMembersMessageError = false;
        NotifyAdministrationChanged();
        try
        {
            await source.UpdateProjectMemberAsync(workspaceKey, projectId, userId, rights, CancellationToken.None);
            if (!IsMembersContext(workspaceKey, projectId))
            {
                return;
            }

            _memberRightsEditingId = null;
            _memberRightsTargetName = string.Empty;
            _membersMessage = T(L10nKeys.SettingsMemberRightsSaved);
            _isMembersMessageError = false;
            await LoadProjectMembersAsync();
        }
        catch (Exception exception)
        {
            if (!IsMembersContext(workspaceKey, projectId))
            {
                return;
            }

            _membersMessage = MemberOperationError(exception);
            _isMembersMessageError = true;
            if (IsMemberConflict(exception))
            {
                await LoadProjectMembersAsync();
            }
        }
        finally
        {
            if (IsMembersContext(workspaceKey, projectId))
            {
                _isMembersMutating = false;
                NotifyAdministrationChanged();
            }
        }
    }

    [RelayCommand]
    private void RequestRemoveProjectMember(ProjectMemberItem? member)
    {
        if (member is null || _isMembersMutating)
        {
            return;
        }

        _memberRemoveConfirmId = member.UserId;
        _memberRemoveTargetName = member.Name;
        _memberRightsEditingId = null;
        _memberRightsTargetName = string.Empty;
        _membersMessage = string.Empty;
        _isMembersMessageError = false;
        NotifyAdministrationChanged();
    }

    [RelayCommand]
    private void CancelRemoveProjectMember()
    {
        if (_isMembersMutating)
        {
            return;
        }

        _memberRemoveConfirmId = null;
        _memberRemoveTargetName = string.Empty;
        NotifyAdministrationChanged();
    }

    [RelayCommand]
    private async Task ConfirmRemoveProjectMemberAsync()
    {
        if (_isMembersMutating || _memberRemoveConfirmId is not Guid userId ||
            _snapshot is not
            {
                State: TaskerDaemonState.Running,
                WorkspaceKey: not null,
                SelectedProject: not null,
            } snapshot ||
            !string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase) ||
            _projectMembersSource is not { } source)
        {
            return;
        }

        var workspaceKey = snapshot.WorkspaceKey;
        var projectId = snapshot.SelectedProject.Id;
        _isMembersMutating = true;
        _membersMessage = string.Empty;
        _isMembersMessageError = false;
        NotifyAdministrationChanged();
        try
        {
            await source.RemoveProjectMemberAsync(workspaceKey, projectId, userId, CancellationToken.None);
            if (!IsMembersContext(workspaceKey, projectId))
            {
                return;
            }

            _memberRemoveConfirmId = null;
            _memberRemoveTargetName = string.Empty;
            _membersMessage = T(L10nKeys.SettingsMemberRemoved);
            _isMembersMessageError = false;
            await LoadProjectMembersAsync();
        }
        catch (Exception exception)
        {
            if (!IsMembersContext(workspaceKey, projectId))
            {
                return;
            }

            _memberRemoveConfirmId = null;
            _memberRemoveTargetName = string.Empty;
            _membersMessage = MemberOperationError(exception);
            _isMembersMessageError = true;
            if (IsMemberConflict(exception))
            {
                await LoadProjectMembersAsync();
            }
        }
        finally
        {
            if (IsMembersContext(workspaceKey, projectId))
            {
                _isMembersMutating = false;
                NotifyAdministrationChanged();
            }
        }
    }

    private void RebuildSettingsMembers()
    {
        var owners = new Dictionary<Guid, string>();
        foreach (var member in _settingsMembersRaw)
        {
            owners[member.Id] = member.Username;
        }

        var items = new List<ProjectMemberItem>(_settingsMembersRaw.Count);
        foreach (var user in _settingsMembersRaw)
        {
            string detail;
            if (user.IsAgent)
            {
                detail = user.OwnerId is Guid ownerId && owners.TryGetValue(ownerId, out var owner)
                    ? string.Format(T(L10nKeys.SettingsMemberAgentOf), owner)
                    : T(L10nKeys.SettingsMemberAgent);
            }
            else
            {
                detail = (user.Email ?? string.Empty) + (user.IsAdmin ? T(L10nKeys.SettingsMemberAdmin) : string.Empty);
            }

            var role = user.IsAgent
                ? T(L10nKeys.AdminRolesAgent)
                : user.IsAdmin
                    ? T(L10nKeys.AdminRolesAdmin)
                    : T(L10nKeys.AdminRolesUser);
            items.Add(new ProjectMemberItem
            {
                UserId = user.Id,
                Name = user.Username,
                Email = user.Email,
                IsAgent = user.IsAgent,
                IsAdmin = user.IsAdmin,
                OwnerId = user.OwnerId,
                Rights = user.Rights,
                RoleText = role,
                DetailText = detail,
                RightsText = user.IsAgent ? AdminRightsText(user.Rights) : string.Empty,
                EditRightsCommand = EditProjectMemberRightsCommand,
                RemoveCommand = RequestRemoveProjectMemberCommand,
            });
        }

        _settingsMembers = items;
    }

    private void RebuildMemberCandidates()
    {
        var query = _memberSearchQuery.Trim();
        _visibleMemberCandidates = _memberCandidatesRaw
            .Where(user =>
                query.Length == 0 ||
                user.Username.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (user.Email?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                user.Id.ToString("D").Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(user => new ProjectMemberCandidateItem
            {
                UserId = user.Id,
                Name = user.Username,
                Email = user.Email,
                IsAgent = user.IsAgent,
                IsAdmin = user.IsAdmin,
                OwnerId = user.OwnerId,
                DetailText = user.IsAgent
                    ? T(L10nKeys.AdminRolesAgent)
                    : string.IsNullOrWhiteSpace(user.Email)
                        ? T(L10nKeys.AdminRolesUser)
                        : user.Email!,
                AddCommand = AddProjectMemberCommand,
            })
            .ToArray();
    }

    private void NotifyMemberCandidatesChanged()
    {
        OnPropertyChanged(nameof(VisibleMemberCandidates));
        OnPropertyChanged(nameof(HasVisibleMemberCandidates));
        OnPropertyChanged(nameof(ShowNoMemberCandidates));
    }

    private void CancelMembersRequest()
    {
        var cts = _membersCts;
        _membersCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void CancelMemberCandidatesRequest()
    {
        var cts = _memberCandidatesCts;
        _memberCandidatesCts = null;
        _isMemberCandidatesLoading = false;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void CloseMembersPanels()
    {
        CancelMemberCandidatesRequest();
        _isMembersAddOpen = false;
        _memberSearchQuery = string.Empty;
        _memberCandidatesRaw = [];
        _visibleMemberCandidates = [];
        _memberCandidatesError = string.Empty;
        _memberRightsEditingId = null;
        _memberRightsTargetName = string.Empty;
        _memberRemoveConfirmId = null;
        _memberRemoveTargetName = string.Empty;
    }

    private void ResetProjectMembersState()
    {
        CancelMembersRequest();
        CloseMembersPanels();
        _membersPhase = MembersPhase.Idle;
        _membersError = string.Empty;
        _settingsMembersRaw = [];
        _settingsMembers = [];
        _membersMessage = string.Empty;
        _isMembersMessageError = false;
        _isMembersMutating = false;
    }

    private void NotifyAdministrationChanged()
    {
        foreach (var propertyName in AdministrationPropertyNames)
        {
            OnPropertyChanged(propertyName);
        }
    }

    private IReadOnlyList<InfoSectionItem> BuildSettingsSections(TaskerProjectSettings data)
    {
        var statusNames = data.Statuses.ToDictionary(status => status.Id, status => status.Name);
        var statusSetNames = data.StatusSets.ToDictionary(set => set.Id, set => set.Name);
        var fieldNames = data.Fields.ToDictionary(field => field.Id, field => field.Name);
        var enumNames = data.Enums.ToDictionary(item => item.Id, item => item.Name);

        var statusRows = data.Statuses
            .Select(status => new InfoRowItem
            {
                SettingsKind = "statuses",
                SettingsId = status.Id,
                Title = status.Name,
                Subtitle = status.Description,
                Meta = status.Color,
                ColorHex = status.Color,
                Glyph = SettingsStatusGlyph(status, data),
            })
            .ToArray();
        var statusSetRows = data.StatusSets
            .Select(set => new InfoRowItem
            {
                SettingsKind = "statusSets",
                SettingsId = set.Id,
                Title = set.Name,
                Subtitle = set.StatusIds.Count == 0
                    ? T(L10nKeys.SettingsStatusSetEmpty)
                    : string.Join(
                        " → ",
                        set.StatusIds.Select(id => statusNames.TryGetValue(id, out var name)
                            ? name
                            : id.ToString("N")[..8])),
            })
            .ToArray();
        var typeRows = data.TaskTypes
            .Select(type =>
            {
                var setName = statusSetNames.TryGetValue(type.StatusSetId, out var found) ? found : "?";
                var names = type.Fields
                    .Select(field =>
                    {
                        var name = fieldNames.TryGetValue(field.FieldId, out var fieldName)
                            ? fieldName
                            : field.FieldId.ToString("N")[..8];
                        return field.Required ? name + " *" : name;
                    })
                    .ToArray();
                var summary = names.Length == 0
                    ? string.Format(T(L10nKeys.SettingsTypeSummaryNoFields), setName)
                    : string.Format(T(L10nKeys.SettingsTypeSummary), setName, string.Join(", ", names));
                return new InfoRowItem
                {
                    SettingsKind = "taskTypes",
                    SettingsId = type.Id,
                    Title = type.Name,
                    Subtitle = summary,
                    Meta = type.Description,
                };
            })
            .ToArray();
        var seriesRows = data.Series
            .Select(series => new InfoRowItem
            {
                SettingsKind = "series",
                SettingsId = series.Id,
                Title = series.Prefix,
                Subtitle = series.Name,
            })
            .ToArray();
        var fieldRows = data.Fields
            .Select(field =>
            {
                var subtitle = FieldTypeLabel(field.Type, field.Multiple);
                if (field.EnumId is Guid enumId && enumNames.TryGetValue(enumId, out var enumName))
                {
                    subtitle += " · " + string.Format(T(L10nKeys.SettingsFieldEnumOf), enumName);
                }

                return new InfoRowItem
                {
                    SettingsKind = "fields",
                    SettingsId = field.Id,
                    Title = field.Name,
                    Subtitle = subtitle,
                };
            })
            .ToArray();
        var enumRows = data.Enums
            .Select(item =>
            {
                var usedBy = data.Fields
                    .Where(field => field.EnumId == item.Id)
                    .Select(field => field.Name)
                    .ToArray();
                return new InfoRowItem
                {
                    SettingsKind = "enums",
                    SettingsId = item.Id,
                    Title = item.Name,
                    Subtitle = item.Values.Count == 0
                        ? T(L10nKeys.SettingsEnumEmpty)
                        : string.Join(", ", item.Values.Select(value => value.Name)),
                    Meta = usedBy.Length == 0
                        ? string.Empty
                        : string.Format(T(L10nKeys.SettingsEnumFields), string.Join(", ", usedBy)),
                };
            })
            .ToArray();
        var linkTypeRows = data.LinkTypes
            .Select(link => new InfoRowItem
            {
                SettingsKind = "linkTypes",
                SettingsId = link.Id,
                Title = link.Name,
                Subtitle = string.IsNullOrWhiteSpace(link.InwardName)
                    ? string.Format(
                        T(L10nKeys.SettingsLinkUndirected),
                        string.IsNullOrWhiteSpace(link.OutwardName) ? link.Name : link.OutwardName)
                    : $"{link.OutwardName} → {link.InwardName}",
            })
            .ToArray();

        return
        [
            new InfoSectionItem
            {
                SettingsKind = "statuses",
                NewLabel = T(L10nKeys.SettingsStatusNewTitle),
                Title = T(L10nKeys.SettingsPageStatuses),
                CountText = data.Statuses.Count.ToString(CultureInfo.InvariantCulture),
                Rows = statusRows,
            },
            new InfoSectionItem
            {
                SettingsKind = "statusSets",
                NewLabel = T(L10nKeys.SettingsStatusSetNewTitle),
                Title = T(L10nKeys.SettingsPageStatusSets),
                CountText = data.StatusSets.Count.ToString(CultureInfo.InvariantCulture),
                Rows = statusSetRows,
            },
            new InfoSectionItem
            {
                SettingsKind = "taskTypes",
                NewLabel = T(L10nKeys.SettingsTypeNewTitle),
                Title = T(L10nKeys.SettingsPageTypes),
                CountText = data.TaskTypes.Count.ToString(CultureInfo.InvariantCulture),
                Rows = typeRows,
            },
            new InfoSectionItem
            {
                SettingsKind = "series",
                NewLabel = T(L10nKeys.SettingsSeriesNewTitle),
                Title = T(L10nKeys.SettingsPageSeries),
                CountText = data.Series.Count.ToString(CultureInfo.InvariantCulture),
                Rows = seriesRows,
            },
            new InfoSectionItem
            {
                SettingsKind = "fields",
                NewLabel = T(L10nKeys.SettingsFieldNewTitle),
                Title = T(L10nKeys.SettingsPageFields),
                CountText = data.Fields.Count.ToString(CultureInfo.InvariantCulture),
                Rows = fieldRows,
            },
            new InfoSectionItem
            {
                SettingsKind = "enums",
                NewLabel = T(L10nKeys.SettingsEnumNewTitle),
                Title = T(L10nKeys.SettingsPageEnums),
                CountText = data.Enums.Count.ToString(CultureInfo.InvariantCulture),
                Rows = enumRows,
            },
            new InfoSectionItem
            {
                SettingsKind = "linkTypes",
                NewLabel = T(L10nKeys.SettingsLinkTypeNewTitle),
                Title = T(L10nKeys.SettingsPageLinkTypes),
                CountText = data.LinkTypes.Count.ToString(CultureInfo.InvariantCulture),
                Rows = linkTypeRows,
            },
        ];
    }

    private TaskStatusGlyph SettingsStatusGlyph(TaskerSettingsStatus status, TaskerProjectSettings data)
    {
        if (!string.IsNullOrWhiteSpace(status.Icon) && IsNamedGlyph(status.Icon))
        {
            return TaskStatusGlyph.Named(status.Icon);
        }

        foreach (var set in data.StatusSets)
        {
            var index = set.StatusIds.ToList().IndexOf(status.Id);
            if (index >= 0)
            {
                return TaskStatusGlyph.Positional(index, set.StatusIds.Count);
            }
        }

        return TaskStatusGlyph.Named("dashed");
    }

    private IReadOnlyList<InfoSectionItem> BuildAdminSections(TaskerAdminData data)
    {
        var me = data.Me;
        var profileRows = Array.Empty<InfoRowItem>();
        if (me is not null)
        {
            var profileSubtitle = AdminRoleText(me);
            if (!string.IsNullOrWhiteSpace(me.Email))
            {
                profileSubtitle += " · " + me.Email;
            }

            profileRows =
            [
                new InfoRowItem
                {
                    Title = me.Username,
                    Subtitle = profileSubtitle,
                    Meta = FormatDateTime(me.CreatedAt, CurrentLanguage),
                },
            ];
        }

        var userRows = data.Users
            .Where(user => !user.IsAgent && !string.Equals(user.Kind, "agent", StringComparison.OrdinalIgnoreCase))
            .Select(user =>
            {
                var subtitle = AdminRoleText(user);
                if (!string.IsNullOrWhiteSpace(user.Email))
                {
                    subtitle += " · " + user.Email;
                }

                var rights = AdminRightsText(user.Rights);
                if (rights.Length > 0)
                {
                    subtitle += " · " + rights;
                }

                return new InfoRowItem
                {
                    Title = user.Username,
                    Subtitle = subtitle,
                    Meta = FormatDateTime(user.CreatedAt, CurrentLanguage),
                };
            })
            .ToArray();
        var agentRows = data.Agents
            .Select(agent =>
            {
                // A missing rights record means full access (same as macOS and AgentGuard).
                var rights = AdminRightsText(agent.Rights ?? new TaskerUserRights(true, true, true, true));
                var actions = new List<InfoRowActionItem>();
                if (data.Me is null)
                {
                    // On the server agent rights live in project memberships, not on the agent.
                    actions.Add(new InfoRowActionItem
                    {
                        Label = T(L10nKeys.AdminRightsEdit),
                        AutomationName = T(L10nKeys.AdminRightsEdit) + ": " + agent.Username,
                        Command = BeginAdminRightsCommand,
                        CommandParameter = agent.Id,
                        IsEnabled = !_isAdminBusy,
                    });
                }

                actions.Add(new InfoRowActionItem
                {
                    Label = T(L10nKeys.AdminAgentRename),
                    AutomationName = T(L10nKeys.AdminAgentRename) + ": " + agent.Username,
                    Command = BeginRenameAdminAgentCommand,
                    CommandParameter = agent.Id,
                    IsEnabled = !_isAdminBusy,
                });
                actions.Add(new InfoRowActionItem
                {
                    Label = T(L10nKeys.AdminAgentDelete),
                    AutomationName = T(L10nKeys.AdminAgentDelete) + ": " + agent.Username,
                    Command = BeginDeleteAdminAgentCommand,
                    CommandParameter = agent.Id,
                    IsEnabled = !_isAdminBusy,
                    IsDestructive = true,
                });
                if (data.TokensAvailable)
                {
                    actions.Add(new InfoRowActionItem
                    {
                        Label = T(L10nKeys.WebAgentsIssueToken),
                        AutomationName = T(L10nKeys.WebAgentsIssueToken) + ": " + agent.Username,
                        Command = BeginIssueAdminTokenCommand,
                        CommandParameter = agent.Id,
                        IsEnabled = !_isAdminBusy,
                    });
                }

                return new InfoRowItem
                {
                    Title = agent.Username,
                    Subtitle = rights,
                    Meta = FormatDateTime(agent.CreatedAt, CurrentLanguage),
                    Actions = actions,
                };
            })
            .ToArray();
        var tokenRows = data.Agents
            .SelectMany(agent => agent.Tokens.Select(token => new InfoRowItem
            {
                Title = $"{agent.Username} · {token.Name}",
                Subtitle = $"{token.Prefix} · {TokenStatusText(token)}",
                Meta = FormatDateTime(token.CreatedAt, CurrentLanguage),
                Actions = data.TokensAvailable && !_isAdminBusy && IsAdminTokenActive(token)
                    ? [
                        new InfoRowActionItem
                        {
                            Label = T(L10nKeys.WebAgentsRevokeToken),
                            AutomationName = T(L10nKeys.WebAgentsRevokeToken) + ": " + token.Name,
                            Command = BeginRevokeAdminTokenCommand,
                            CommandParameter = token.Id,
                            IsDestructive = true,
                        },
                    ]
                    : [],
            }))
            .ToArray();

        var sections = new List<InfoSectionItem>();
        if (profileRows.Length > 0)
        {
            sections.Add(new InfoSectionItem
            {
                Title = T(L10nKeys.AdminPageProfile),
                CountText = profileRows.Length.ToString(CultureInfo.InvariantCulture),
                Rows = profileRows,
            });
        }

        sections.Add(new InfoSectionItem
            {
                Title = T(L10nKeys.AdminUsersTitle),
                CountText = userRows.Length.ToString(CultureInfo.InvariantCulture),
                Rows = userRows,
            });
        sections.Add(new InfoSectionItem
        {
            Title = T(L10nKeys.AdminPageAgents),
            CountText = agentRows.Length.ToString(CultureInfo.InvariantCulture),
            EmptyText = T(L10nKeys.AdminAgentsEmpty),
            Rows = agentRows,
            Actions =
            [
                new InfoRowActionItem
                {
                    Label = T(L10nKeys.AdminAgentCreate),
                    AutomationName = T(L10nKeys.AdminAgentCreate),
                    Command = BeginCreateAdminAgentCommand,
                    IsEnabled = !_isAdminBusy,
                    IsPrimary = true,
                },
            ],
        });
        sections.Add(new InfoSectionItem
            {
                Title = T(L10nKeys.AdminTokensTitle),
                CountText = tokenRows.Length.ToString(CultureInfo.InvariantCulture),
                EmptyText = data.TokensAvailable
                    ? T(L10nKeys.AdminTokensEmpty)
                    : T(L10nKeys.AdminTokensServerOnly),
                Rows = tokenRows,
            });
        return sections;
    }

    private string AdminRoleText(TaskerAdminUser user)
    {
        var isAgent = user.IsAgent || string.Equals(user.Kind, "agent", StringComparison.OrdinalIgnoreCase);
        var role = isAgent ? T(L10nKeys.AdminRolesAgent) : T(L10nKeys.AdminRolesUser);
        return user.IsAdmin ? role + " · " + T(L10nKeys.AdminRolesAdmin) : role;
    }

    private string AdminRightsText(TaskerUserRights? rights)
    {
        if (rights is null)
        {
            return string.Empty;
        }

        if (rights.IsFull)
        {
            return T(L10nKeys.AdminRightsFull);
        }

        if (rights.IsReadOnly)
        {
            return T(L10nKeys.AdminRightsReadOnly);
        }

        return string.Format(T(L10nKeys.AdminRightsLimited), rights.Count);
    }

    private string TokenStatusText(TaskerAgentToken token)
    {
        if (token.RevokedAt is not null)
        {
            return T(L10nKeys.AdminTokenRevoked);
        }

        if (token.ExpiresAt is DateTimeOffset expiresAt && expiresAt <= DateTimeOffset.UtcNow)
        {
            return T(L10nKeys.AdminTokenExpired);
        }

        return T(L10nKeys.AdminTokenActive);
    }

    private void NotifyTaskCardChanged()
    {
        foreach (var propertyName in TaskCardPropertyNames)
        {
            OnPropertyChanged(propertyName);
        }
    }

    private string T(string key) => _localization.Get(key);

    private void SaveSettings()
    {
        _store.TrySave(new DesktopSettings
        {
            Theme = SelectedTheme,
            Language = SelectedLanguage,
            Section = SelectedSection,
            SidebarVisible = SidebarVisible,
            WorkspacePath = _selectedWorkspacePath,
            ProjectId = _preferredProjectId,
            TaskListStates = _taskListStates.Count == 0
                ? null
                : new Dictionary<string, TaskListState>(_taskListStates, StringComparer.Ordinal),
            NotificationsEnabled = _notificationsEnabled,
            Servers = _servers.Count == 0 ? null : _servers.ToArray(),
            SourceTabs = _sourceTabs.Count == 0 ? null : _sourceTabs.ToArray(),
            ActiveSourceTabId = _activeSourceTabId,
        });
    }

    private void RefreshLocalization()
    {
        RebuildTaskListControlOptions();
        var taskRowsChanged = RebuildTaskListRows(force: true);
        OnPropertyChanged(nameof(CurrentLanguage));
        OnPropertyChanged(nameof(LanguageLabel));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(AppName));
        OnPropertyChanged(nameof(ProjectName));
        OnPropertyChanged(nameof(LogoLetter));
        OnPropertyChanged(nameof(SidebarProjectTooltip));
        OnPropertyChanged(nameof(SearchLabel));
        OnPropertyChanged(nameof(SearchShortcut));
        OnPropertyChanged(nameof(SectionTasks));
        OnPropertyChanged(nameof(SectionBoards));
        OnPropertyChanged(nameof(SectionSettings));
        OnPropertyChanged(nameof(SectionAdmin));
        OnPropertyChanged(nameof(TaskListTitle));
        OnPropertyChanged(nameof(SidebarProfile));
        OnPropertyChanged(nameof(SidebarLanguageTooltip));
        OnPropertyChanged(nameof(ThemeMenuLabel));
        OnPropertyChanged(nameof(SidebarShowLabel));
        OnPropertyChanged(nameof(WorkspaceOpenLabel));
        OnPropertyChanged(nameof(TabCloseHelp));
        OnPropertyChanged(nameof(DaemonTitle));
        OnPropertyChanged(nameof(DaemonStatusText));
        NotifyLiveStatusChanged();
        OnPropertyChanged(nameof(ContentMessage));
        OnPropertyChanged(nameof(HasContentMessage));
        if (taskRowsChanged)
        {
            OnPropertyChanged(nameof(TaskListRows));
        }

        OnPropertyChanged(nameof(IsTaskListVisible));
        OnPropertyChanged(nameof(BreadcrumbSeparator));
        OnPropertyChanged(nameof(LanguageSystemLabel));
        OnPropertyChanged(nameof(LanguageRuLabel));
        OnPropertyChanged(nameof(LanguageEnLabel));
        OnPropertyChanged(nameof(ThemeSystemLabel));
        OnPropertyChanged(nameof(ThemeLightLabel));
        OnPropertyChanged(nameof(ThemeDarkLabel));
        OnPropertyChanged(nameof(SidebarToggleHelp));
        OnPropertyChanged(nameof(CurrentBreadcrumbTitle));
        if (_selectedTask is not null)
        {
            PopulateTaskCard(_selectedTask);
        }

        if (_boardData is not null && _snapshot is not null)
        {
            ApplyBoardData(_boardData, _snapshot);
        }

        if (_settingsData is not null)
        {
            _settingsSections = BuildSettingsSections(_settingsData);
        }

        if (_adminData is not null)
        {
            RebuildAdminTokenLifetimeOptions();
            RebuildAdminSections();
        }

        RebuildSettingsMembers();
        RebuildMemberCandidates();
        NotifyBoardChanged();
        NotifyCreateTaskChanged();
        NotifyAdministrationChanged();
        NotifyTaskListChanged();
        NotifyTaskCardChanged();
        NotifyPlatformLocalization();
        NotifyAppUpdateLocalization();
        NotifyServerLocalizationChanged();
    }
}
