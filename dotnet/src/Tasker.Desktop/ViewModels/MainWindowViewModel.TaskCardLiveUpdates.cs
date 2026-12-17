using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.ViewModels;

public partial class MainWindowViewModel
{
    private TaskerTaskDetails? _externalTaskCardUpdate;
    private IReadOnlyList<TaskerTaskComment>? _externalTaskCardComments;
    private bool _externalTaskCardNoticeDismissed;
    private CancellationTokenSource? _externalTaskCardProbeCts;
    private bool _externalTaskCardApplying;
    private bool _externalTaskCardApplyScheduled;

    public bool HasPendingExternalTaskCardChange => _externalTaskCardUpdate is not null;

    public bool HasTaskCardExternalChangeNotice =>
        IsTaskCardReady &&
        _externalTaskCardUpdate is not null &&
        !_externalTaskCardNoticeDismissed;

    public string TaskCardExternalChangeTitle => T(L10nKeys.TaskDetailLiveChangedTitle);

    public string TaskCardExternalChangeBody => T(L10nKeys.TaskDetailLiveChangedBody);

    public string TaskCardExternalChangeReloadLabel => T(L10nKeys.TaskDetailLiveChangedReload);

    public string TaskCardExternalChangeKeepLabel => T(L10nKeys.TaskDetailLiveChangedKeep);

    public bool CanResolveTaskCardExternalChange =>
        _externalTaskCardUpdate is not null &&
        !_externalTaskCardApplying &&
        !_taskCardLoading;

    private static readonly string[] TaskCardExternalChangePropertyNames =
    [
        nameof(HasPendingExternalTaskCardChange), nameof(HasTaskCardExternalChangeNotice),
        nameof(TaskCardExternalChangeTitle), nameof(TaskCardExternalChangeBody),
        nameof(TaskCardExternalChangeReloadLabel), nameof(TaskCardExternalChangeKeepLabel),
        nameof(CanReloadTaskCardFromExternalChange), nameof(CanKeepTaskCardDraftFromExternalChange),
    ];

    public bool CanReloadTaskCardFromExternalChange => CanResolveTaskCardExternalChange;

    public bool CanKeepTaskCardDraftFromExternalChange => CanResolveTaskCardExternalChange;

    private void NotifyTaskCardExternalChangeChanged()
    {
        foreach (var propertyName in TaskCardExternalChangePropertyNames)
        {
            OnPropertyChanged(propertyName);
        }
    }

    private void CancelExternalTaskCardProbe()
    {
        var cts = _externalTaskCardProbeCts;
        _externalTaskCardProbeCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void ResetTaskCardExternalChangeState(bool cancelProbe)
    {
        if (cancelProbe)
        {
            CancelExternalTaskCardProbe();
        }

        _externalTaskCardUpdate = null;
        _externalTaskCardComments = null;
        _externalTaskCardNoticeDismissed = false;
    }

    private bool HasLocalTaskCardDraft()
    {
        if (!IsTaskCardOpen || _selectedTask is not { } details)
        {
            return false;
        }

        if (_isEditingTaskCard ||
            _editingFieldId is not null ||
            _isEditingOwnField ||
            HasPendingTaskTypeChange ||
            HasPendingTaskFieldDelete ||
            IsTaskDeleteConfirmVisible ||
            _commentReplyTargetId is not null ||
            _commentEditTargetId is not null ||
            _commentDeleteTargetId is not null)
        {
            return true;
        }

        if (_newCommentDraft.Length > 0 ||
            _commentReplyDraft.Length > 0 ||
            _commentEditDraft.Length > 0 ||
            _commentDrafts.Values.Any(value => value.Length > 0))
        {
            return true;
        }

        return !string.Equals(_taskTitleDraft, details.Title, StringComparison.Ordinal) ||
               !string.Equals(_taskDescriptionDraft, details.Description ?? string.Empty, StringComparison.Ordinal);
    }

    private async Task FetchExternalTaskCardUpdateAsync(
        Guid taskId,
        bool hasPrefetchedDetails = false,
        TaskerTaskDetails? prefetchedDetails = null)
    {
        if (!IsTaskCardOpen ||
            _selectedTaskId != taskId ||
            _selectedTask is not { } current ||
            _taskDetailSource is not { } source ||
            _taskCardWorkspaceKey is not { } workspaceKey ||
            _taskCardProjectId is not Guid projectId)
        {
            return;
        }

        CancelExternalTaskCardProbe();
        var cts = new CancellationTokenSource();
        _externalTaskCardProbeCts = cts;
        try
        {
            // A targeted list patch may already have fetched the details for this task; reuse
            // them instead of asking the daemon a second time for the same change.
            var latest = hasPrefetchedDetails
                ? prefetchedDetails
                : await source.GetTaskAsync(workspaceKey, projectId, taskId, cts.Token);
            if (cts.IsCancellationRequested ||
                !ReferenceEquals(_externalTaskCardProbeCts, cts) ||
                !IsTaskCardOpen ||
                _selectedTaskId != taskId ||
                _selectedTask is not { } selected ||
                latest is null)
            {
                return;
            }

            var detailsDiffer = TaskCardDetailsDiffer(selected, latest);
            IReadOnlyList<TaskerTaskComment>? latestComments = null;
            var commentsDiffer = false;
            if (_commentsLoaded)
            {
                try
                {
                    latestComments = await source.GetTaskCommentsAsync(workspaceKey, projectId, taskId, cts.Token);
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception)
                {
                    latestComments = null;
                }

                if (cts.IsCancellationRequested ||
                    !ReferenceEquals(_externalTaskCardProbeCts, cts) ||
                    !IsTaskCardOpen ||
                    _selectedTaskId != taskId ||
                    _selectedTask is not { } selectedAfterComments)
                {
                    return;
                }

                if (latestComments is not null)
                {
                    commentsDiffer = !TaskCardCommentsEquivalent(_taskCommentModels, latestComments);
                    detailsDiffer = TaskCardDetailsDiffer(selectedAfterComments, latest);
                }
            }

            if (!detailsDiffer && !commentsDiffer)
            {
                if (_externalTaskCardUpdate is not null)
                {
                    ResetTaskCardExternalChangeState(cancelProbe: false);
                    NotifyTaskCardExternalChangeChanged();
                }

                return;
            }

            var hadPending = _externalTaskCardUpdate is not null;
            var newer = !hadPending ||
                TaskCardDetailsDiffer(_externalTaskCardUpdate!, latest) ||
                (latestComments is not null &&
                 !TaskCardCommentsEquivalent(_externalTaskCardComments ?? [], latestComments));
            _externalTaskCardUpdate = latest;
            if (latestComments is not null)
            {
                _externalTaskCardComments = latestComments;
            }

            if (newer)
            {
                _externalTaskCardNoticeDismissed = false;
            }

            NotifyTaskCardExternalChangeChanged();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
        }
        finally
        {
            if (ReferenceEquals(_externalTaskCardProbeCts, cts))
            {
                _externalTaskCardProbeCts = null;
                cts.Dispose();
            }
        }
    }

    private static bool TaskCardDetailsDiffer(TaskerTaskDetails left, TaskerTaskDetails right) =>
        !string.Equals(left.Version, right.Version, StringComparison.Ordinal) ||
        !string.Equals(left.Title, right.Title, StringComparison.Ordinal) ||
        !string.Equals(left.Description ?? string.Empty, right.Description ?? string.Empty, StringComparison.Ordinal) ||
        left.StatusId != right.StatusId ||
        left.TypeId != right.TypeId ||
        left.UpdatedAt != right.UpdatedAt;

    private static bool TaskCardCommentsEquivalent(
        IReadOnlyList<TaskerTaskComment> left,
        IReadOnlyList<TaskerTaskComment> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var index = 0; index < left.Count; index++)
        {
            var a = left[index];
            var b = right[index];
            if (a.Id != b.Id ||
                a.ParentId != b.ParentId ||
                a.Deleted != b.Deleted ||
                a.EditedAt != b.EditedAt ||
                !string.Equals(a.Body, b.Body, StringComparison.Ordinal) ||
                !string.Equals(a.Version, b.Version, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    [RelayCommand]
    private async Task ReloadTaskCardFromExternalChangeAsync()
    {
        if (!IsTaskCardOpen || _selectedTaskId is not Guid taskId || _taskCardLoading || _externalTaskCardApplying)
        {
            return;
        }

        _externalTaskCardApplying = true;
        try
        {
            CancelExternalTaskCardProbe();
            ResetTaskCardExternalChangeState(cancelProbe: false);
            NotifyTaskCardExternalChangeChanged();
            await LoadTaskCardAsync(taskId);
        }
        finally
        {
            _externalTaskCardApplying = false;
            NotifyTaskCardExternalChangeChanged();
        }
    }

    [RelayCommand]
    private void KeepTaskCardDraftFromExternalChange()
    {
        if (_externalTaskCardUpdate is null ||
            _externalTaskCardApplying ||
            _taskCardLoading)
        {
            return;
        }

        _externalTaskCardNoticeDismissed = true;
        NotifyTaskCardExternalChangeChanged();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_externalTaskCardUpdate is not null &&
            !_externalTaskCardApplying &&
            !_externalTaskCardApplyScheduled)
        {
            ScheduleDeferredTaskCardReloadIfReady();
        }
    }

    private void ScheduleDeferredTaskCardReloadIfReady()
    {
        if (_externalTaskCardUpdate is null ||
            _externalTaskCardApplying ||
            _externalTaskCardApplyScheduled ||
            !IsTaskCardOpen ||
            _taskCardLoading ||
            _selectedTask is null ||
            HasLocalTaskCardDraft() ||
            !CanLiveReloadTaskCard())
        {
            return;
        }

        _externalTaskCardApplyScheduled = true;
        _ = ApplyDeferredTaskCardReloadAsync();
    }

    private async Task ApplyDeferredTaskCardReloadAsync()
    {
        try
        {
            await Task.Yield();
            if (_externalTaskCardUpdate is null ||
                !IsTaskCardOpen ||
                _selectedTaskId is not Guid taskId ||
                HasLocalTaskCardDraft() ||
                !CanLiveReloadTaskCard())
            {
                return;
            }

            _externalTaskCardApplying = true;
            ResetTaskCardExternalChangeState(cancelProbe: true);
            NotifyTaskCardExternalChangeChanged();
            await LoadTaskCardAsync(taskId);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
        }
        finally
        {
            _externalTaskCardApplying = false;
            _externalTaskCardApplyScheduled = false;
        }
    }
}
