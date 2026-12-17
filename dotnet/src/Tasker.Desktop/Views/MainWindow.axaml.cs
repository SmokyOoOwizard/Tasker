using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tasker.Desktop.Models;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _viewModel;
    private bool _resettingTaskSelection;
    private const double BoardDragThreshold = 6;
    private BoardCardItem? _boardDragCard;
    private Point _boardDragStart;
    private bool _boardDragInProgress;
    private IPointer? _boardDragPointer;
    private Guid? _scrollTaskId;
    private IReadOnlyList<TaskCardCommentItem>? _observedTaskComments;
    private readonly Dictionary<Guid, double> _commentContentTops = [];
    private CommentScrollRestore? _pendingCommentScrollRestore;
    private bool _applyingCommentScrollRestore;
    private Guid? _pendingBoardFocusTaskId;

    public MainWindow()
    {
        InitializeComponent();
        TaskCommentsList.LayoutUpdated += OnTaskCommentsLayoutUpdated;
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnBoardPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnBoardPointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnBoardPointerReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerCaptureLostEvent, OnBoardPointerCaptureLost, RoutingStrategies.Tunnel);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (DataContext is MainWindowViewModel viewModel)
        {
            _viewModel = viewModel;
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
            viewModel.BoardCardFocusRequested += OnBoardCardFocusRequested;
            viewModel.Start();
            RebuildProjectMenu(viewModel);
            RebuildTypeMenu(viewModel);
            RebuildTaskListMenus(viewModel);
            RebuildTaskFieldAddMenu(viewModel);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            viewModel.BoardCardFocusRequested -= OnBoardCardFocusRequested;
            ClearPendingBoardFocus();
            _viewModel = null;
            _ = viewModel.DisposeAsync();
        }

        base.OnClosed(e);
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.Projects) &&
            _viewModel is not null)
        {
            RebuildProjectMenu(_viewModel);
        }

        if (e.PropertyName == nameof(MainWindowViewModel.TaskCardTaskId))
        {
            // NotifyTaskCardChanged raises every card property on each update, including comment
            // rebuilds. Only a different open task (or closing the card) should reset the scroll.
            var taskId = _viewModel?.TaskCardTaskId;
            if (taskId != _scrollTaskId)
            {
                _scrollTaskId = taskId;
                _pendingCommentScrollRestore = null;
                _observedTaskComments = null;
                _commentContentTops.Clear();
                TaskCardScrollViewer.Offset = default;
            }
        }

        if (e.PropertyName == nameof(MainWindowViewModel.TaskComments))
        {
            CaptureCommentScrollRestore();
        }

        if (e.PropertyName is nameof(MainWindowViewModel.TaskStatusOptions)
            or nameof(MainWindowViewModel.IsTaskStatusUpdating)
            && _viewModel is not null)
        {
            RebuildStatusMenu(_viewModel);
        }

        if (e.PropertyName is nameof(MainWindowViewModel.TaskListSortOptions)
            or nameof(MainWindowViewModel.TaskListGroupOptions)
            or nameof(MainWindowViewModel.TaskListStatusFilterOptions)
            or nameof(MainWindowViewModel.TaskListTypeFilterOptions)
            && _viewModel is not null)
        {
            RebuildTaskListMenus(_viewModel);
        }

        if (e.PropertyName is nameof(MainWindowViewModel.TaskTypeOptions)
            or nameof(MainWindowViewModel.CanChangeTaskType)
            or nameof(MainWindowViewModel.IsTaskTypeUpdating)
            && _viewModel is not null)
        {
            RebuildTypeMenu(_viewModel);
        }

        if (e.PropertyName is nameof(MainWindowViewModel.AddableTaskFields)
            or nameof(MainWindowViewModel.CanAddTaskField)
            or nameof(MainWindowViewModel.AddTaskFieldEmptyText)
            && _viewModel is not null)
        {
            RebuildTaskFieldAddMenu(_viewModel);
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsEditingOwnField) &&
            _viewModel?.IsEditingOwnField == true)
        {
            Dispatcher.UIThread.Post(() => OwnFieldNameTextBox.Focus());
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsEditingTaskCard) &&
            _viewModel?.IsEditingTaskCard == true)
        {
            Dispatcher.UIThread.Post(() => TaskDescriptionEditBox.Focus());
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsEditingComment) &&
            _viewModel?.IsEditingComment == true)
        {
            Dispatcher.UIThread.Post(() => FocusInlineCommentEditor("comment-edit"));
        }

        if (e.PropertyName == nameof(MainWindowViewModel.HasCommentReplyTarget) &&
            _viewModel?.HasCommentReplyTarget == true)
        {
            Dispatcher.UIThread.Post(() => FocusInlineCommentEditor("comment-reply"));
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsEditingTaskField) &&
            _viewModel?.IsEditingTaskField == true &&
            _viewModel.FieldEditUsesTextInput)
        {
            Dispatcher.UIThread.Post(() => TaskFieldEditTextBox.Focus());
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsCreateTaskReady) &&
            _viewModel?.IsCreateTaskReady == true)
        {
            Dispatcher.UIThread.Post(() => CreateTaskTitleTextBox.Focus());
        }
    }

    private sealed record CommentScrollRestore(double OffsetY, Guid? AnchorId, double? AnchorContentTop);

    private void OnTaskCommentsLayoutUpdated(object? sender, EventArgs e)
    {
        if (_pendingCommentScrollRestore is not null)
        {
            ApplyPendingCommentScrollRestore();
            return;
        }

        RememberCommentContentTops();
    }

    /// <summary>
    /// Called when the view model replaced the comment item list. The outer card ScrollViewer is
    /// the only scroll container around the tree (TaskCommentsList is a plain ItemsControl), so
    /// its offset is captured here, before the rebuilt items are measured, and restored once the
    /// new layout has been produced. When an inline composer opened, closed or changed, the
    /// comment it belongs to is used as an anchor so its position in the viewport is kept even
    /// when rows above it change height.
    /// </summary>
    private void CaptureCommentScrollRestore()
    {
        if (_viewModel is null)
        {
            return;
        }

        var newItems = _viewModel.TaskComments;
        var oldItems = _observedTaskComments;
        if (ReferenceEquals(newItems, oldItems))
        {
            return;
        }

        _observedTaskComments = newItems;
        var viewer = TaskCardScrollViewer;
        if (!viewer.IsEffectivelyVisible || viewer.Viewport.Height <= 0)
        {
            // The card is hidden or has not been laid out yet (opening a task): there is no
            // position worth preserving, and the new task starts at the top.
            _pendingCommentScrollRestore = null;
            return;
        }

        var anchorId = FindCommentScrollAnchor(newItems, oldItems) ??
                       _pendingCommentScrollRestore?.AnchorId;
        double? anchorContentTop = null;
        if (anchorId is Guid id)
        {
            anchorContentTop = GetCommentContentTop(id, oldItems);
        }

        var offset = _pendingCommentScrollRestore?.OffsetY ?? viewer.Offset.Y;
        _pendingCommentScrollRestore = new CommentScrollRestore(offset, anchorId, anchorContentTop);
        Dispatcher.UIThread.Post(
            TryApplyPendingCommentScrollRestore,
            DispatcherPriority.Loaded);
    }

    private void TryApplyPendingCommentScrollRestore()
    {
        if (_pendingCommentScrollRestore is not null)
        {
            ApplyPendingCommentScrollRestore();
        }
    }

    private void ApplyPendingCommentScrollRestore()
    {
        if (_pendingCommentScrollRestore is not { } restore || _applyingCommentScrollRestore)
        {
            return;
        }

        var viewer = TaskCardScrollViewer;
        if (!viewer.IsEffectivelyVisible || viewer.Viewport.Height <= 0)
        {
            _pendingCommentScrollRestore = null;
            return;
        }

        _applyingCommentScrollRestore = true;
        try
        {
            var current = viewer.Offset.Y;
            var target = restore.OffsetY;
            if (restore is { AnchorId: Guid anchorId, AnchorContentTop: double anchorContentTop } &&
                FindCommentContainer(anchorId)?.TranslatePoint(default, viewer)?.Y is double viewportTop)
            {
                // Keep the anchored comment at the same viewport position: its old viewport
                // top was anchorContentTop - restore.OffsetY, its new content top is
                // viewportTop + current, so the offset is their difference.
                target = viewportTop + current - anchorContentTop + restore.OffsetY;
            }

            var maximum = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
            target = Math.Clamp(target, 0, maximum);
            if (Math.Abs(viewer.Offset.Y - target) > 0.01)
            {
                viewer.Offset = new Vector(viewer.Offset.X, target);
            }
        }
        finally
        {
            _applyingCommentScrollRestore = false;
            _pendingCommentScrollRestore = null;
        }

        RememberCommentContentTops();
    }

    private static Guid? FindCommentScrollAnchor(
        IReadOnlyList<TaskCardCommentItem> newItems,
        IReadOnlyList<TaskCardCommentItem>? oldItems)
    {
        // The reply composer row points at the comment it answers; the edit composer replaces
        // the body of its own comment. After send/save the composer is gone, so look at the
        // previous list to still know which comment the user worked on.
        foreach (var item in newItems)
        {
            if (item.IsReplyComposer && item.ReplyTargetId is Guid targetId)
            {
                return targetId;
            }

            if (item.IsEditing)
            {
                return item.Id;
            }
        }

        if (oldItems is not null)
        {
            foreach (var item in oldItems)
            {
                if (item.IsReplyComposer && item.ReplyTargetId is Guid targetId)
                {
                    return targetId;
                }

                if (item.IsEditing)
                {
                    return item.Id;
                }
            }
        }

        return null;
    }

    private double? GetCommentContentTop(Guid id, IReadOnlyList<TaskCardCommentItem>? oldItems)
    {
        var container = FindCommentContainer(id);
        if (container is not null &&
            container.DataContext is TaskCardCommentItem realized &&
            oldItems is not null &&
            oldItems.Contains(realized) &&
            container.TranslatePoint(default, TaskCardScrollViewer)?.Y is double viewportTop)
        {
            return viewportTop + TaskCardScrollViewer.Offset.Y;
        }

        return _commentContentTops.TryGetValue(id, out var cached) ? cached : null;
    }

    private Control? FindCommentContainer(Guid id)
    {
        foreach (var container in TaskCommentsList.GetRealizedContainers())
        {
            if (container.DataContext is TaskCardCommentItem { IsReplyComposer: false } item && item.Id == id)
            {
                return container;
            }
        }

        return null;
    }

    private void RememberCommentContentTops()
    {
        _commentContentTops.Clear();
        if (!TaskCardScrollViewer.IsEffectivelyVisible)
        {
            return;
        }

        var offset = TaskCardScrollViewer.Offset.Y;
        foreach (var container in TaskCommentsList.GetRealizedContainers())
        {
            if (container.DataContext is TaskCardCommentItem { IsReplyComposer: false } item &&
                container.TranslatePoint(default, TaskCardScrollViewer)?.Y is double viewportTop)
            {
                _commentContentTops[item.Id] = viewportTop + offset;
            }
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (_boardDragInProgress)
        {
            if (e.Key == Key.Escape)
            {
                var pointer = _boardDragPointer;
                ResetBoardDragUi(pointer);
                viewModel.CancelBoardDrag();
                e.Handled = true;
                return;
            }
        }

        // Windows opens a context menu with Shift+F10 or the Menu key. Avalonia does
        // not raise ContextRequested for every headless/Linux key configuration, so
        // handle the gesture here for the focused board card as well.
        if ((e.Key == Key.Apps ||
             (e.Key == Key.F10 && e.KeyModifiers.HasFlag(KeyModifiers.Shift))) &&
            FocusManager?.GetFocusedElement() is Button focusedBoardCard &&
            focusedBoardCard.Classes.Contains("board-card") &&
            focusedBoardCard.ContextFlyout is { } boardCardFlyout)
        {
            e.Handled = true;
            boardCardFlyout.ShowAt(focusedBoardCard);
            return;
        }

        var primary = e.KeyModifiers.HasFlag(KeyModifiers.Control) ||
            e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (e.Source is TextBox commentEditor &&
            commentEditor.Tag is "comment-edit" or "comment-reply" &&
            commentEditor.GetVisualAncestors().Contains(TaskCommentsList))
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (commentEditor.Tag is "comment-edit")
                {
                    viewModel.CancelCommentEditCommand.Execute(null);
                }
                else
                {
                    viewModel.CancelCommentReplyCommand.Execute(null);
                }

                return;
            }

        if (e.Key == Key.Enter && primary)
            {
                e.Handled = true;
                if (commentEditor.Tag is "comment-edit")
                {
                    if (viewModel.CanSubmitCommentEdit)
                    {
                        viewModel.SaveCommentEditCommand.Execute(null);
                    }
                }
                else if (viewModel.CanSubmitCommentReply)
                {
                    viewModel.SendCommentReplyCommand.Execute(null);
                }

                return;
            }
        }

        if (viewModel.IsEditingOwnField)
        {
            if (e.Source is Visual ownFieldSource &&
                (ReferenceEquals(ownFieldSource, OwnFieldEditorPanel) ||
                 OwnFieldEditorPanel.GetVisualDescendants().Contains(ownFieldSource)))
            {
                if (e.Key == Key.Escape)
                {
                    if (viewModel.CanCancelOwnFieldEdit)
                    {
                        e.Handled = true;
                        viewModel.CancelOwnFieldEditCommand.Execute(null);
                    }

                    return;
                }

                if (e.Key == Key.Enter && primary)
                {
                    if (viewModel.CanSaveOwnField)
                    {
                        e.Handled = true;
                        viewModel.SaveOwnFieldCommand.Execute(null);
                    }

                    return;
                }
            }

            return;
        }

        if (viewModel.IsCreateTaskOpen)
        {
            if (e.Key == Key.Escape && viewModel.CanCloseCreateTask)
            {
                e.Handled = true;
                viewModel.CloseCreateTaskCommand.Execute(null);
                return;
            }

            if (e.Key == Key.Enter && primary && viewModel.CanSubmitCreateTask)
            {
                e.Handled = true;
                viewModel.SubmitCreateTaskCommand.Execute(null);
                return;
            }
        }

        if (e.Key == Key.N && primary && viewModel.CanOpenCreateTask)
        {
            e.Handled = true;
            viewModel.OpenCreateTaskCommand.Execute(null);
        }
    }

    private void OnBoardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_boardDragInProgress || _viewModel is not { IsBoardReady: true })
        {
            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            e.Source is not StyledElement { DataContext: BoardCardItem card } ||
            IsBoardCardMoveButtonSource(e.Source))
        {
            return;
        }

        _boardDragCard = card;
        _boardDragStart = e.GetPosition(this);
        _boardDragPointer = e.Pointer;
    }

    private static bool IsBoardCardMoveButtonSource(object? source)
    {
        if (source is not Visual visual)
        {
            return false;
        }

        foreach (var ancestor in visual.GetSelfAndVisualAncestors())
        {
            if (ancestor is not Button button)
            {
                continue;
            }

            if (button.Classes.Contains("board-card-move"))
            {
                return true;
            }

            if (button.Classes.Contains("board-card"))
            {
                return false;
            }
        }

        return false;
    }

    private void OnBoardCardFocusRequested(Guid taskId)
    {
        _pendingBoardFocusTaskId = taskId;
        BoardColumns.LayoutUpdated -= OnBoardColumnsLayoutUpdated;
        BoardColumns.LayoutUpdated += OnBoardColumnsLayoutUpdated;
        Dispatcher.UIThread.Post(TryRestorePendingBoardFocus, DispatcherPriority.Loaded);
        Dispatcher.UIThread.Post(TryRestorePendingBoardFocus, DispatcherPriority.Background);
    }

    private void OnBoardColumnsLayoutUpdated(object? sender, EventArgs e)
    {
        TryRestorePendingBoardFocus();
    }

    private void TryRestorePendingBoardFocus()
    {
        if (_pendingBoardFocusTaskId is not Guid taskId)
        {
            return;
        }

        if (_viewModel is not { IsBoardReady: true } viewModel)
        {
            ClearPendingBoardFocus();
            return;
        }

        if (!viewModel.BoardColumns.Any(column =>
                column.Cards.Any(card => card.TaskId == taskId)))
        {
            ClearPendingBoardFocus();
            return;
        }

        Button? target = null;
        foreach (var button in BoardColumns.GetVisualDescendants().OfType<Button>())
        {
            if (button.DataContext is not BoardCardItem card ||
                card.TaskId != taskId ||
                (!button.Classes.Contains("board-card") && !button.Classes.Contains("board-card-move")))
            {
                continue;
            }

            if (button.Classes.Contains("board-card-move") && button.IsEffectivelyEnabled)
            {
                target = button;
                break;
            }

            if (button.IsEffectivelyEnabled)
            {
                target ??= button;
            }
        }

        if (target is null || !target.Focus())
        {
            return;
        }

        ClearPendingBoardFocus();
    }

    private void ClearPendingBoardFocus()
    {
        _pendingBoardFocusTaskId = null;
        BoardColumns.LayoutUpdated -= OnBoardColumnsLayoutUpdated;
    }

    private void OnBoardPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_viewModel is not { } viewModel || _boardDragCard is not { } card)
        {
            return;
        }

        var point = e.GetPosition(this);
        if (!_boardDragInProgress)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                _boardDragCard = null;
                _boardDragPointer = null;
                return;
            }

            var dx = point.X - _boardDragStart.X;
            var dy = point.Y - _boardDragStart.Y;
            if (dx * dx + dy * dy < BoardDragThreshold * BoardDragThreshold)
            {
                return;
            }

            viewModel.BeginBoardDrag(card.TaskId);
            if (!viewModel.IsBoardDragActive || viewModel.DraggingBoardTaskId != card.TaskId)
            {
                _boardDragCard = null;
                _boardDragPointer = null;
                return;
            }

            _boardDragInProgress = true;
            e.Pointer.Capture(this);
            _boardDragPointer = e.Pointer;
            BoardDragGhostReference.Text = card.Reference;
            BoardDragGhostTitle.Text = card.Title;
            BoardDragGhost.IsVisible = true;
        }

        Canvas.SetLeft(BoardDragGhost, point.X + 14);
        Canvas.SetTop(BoardDragGhost, point.Y - 18);
        var column = HitTestBoardColumn(point);
        viewModel.UpdateBoardDropTarget(column?.Id);
        var allowed = column?.IsDropTarget == true;
        Cursor = new Cursor(allowed ? StandardCursorType.DragMove : StandardCursorType.No);
    }

    private void OnBoardPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_boardDragInProgress)
        {
            _boardDragCard = null;
            _boardDragPointer = null;
            return;
        }

        var card = _boardDragCard;
        var target = HitTestBoardColumn(e.GetPosition(this));
        e.Handled = true;
        ResetBoardDragUi(e.Pointer);
        if (_viewModel is not null && card is not null && target is not null)
        {
            _ = _viewModel.DropBoardCardAsync(card.TaskId, target.Id);
        }
        else
        {
            _viewModel?.CancelBoardDrag();
        }
    }

    private void OnBoardPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (!_boardDragInProgress)
        {
            return;
        }

        ResetBoardDragUi(null);
        _viewModel?.CancelBoardDrag();
    }

    private void ResetBoardDragUi(IPointer? pointer)
    {
        _boardDragInProgress = false;
        _boardDragCard = null;
        _boardDragPointer = null;
        BoardDragGhost.IsVisible = false;
        Cursor = new Cursor(StandardCursorType.Arrow);
        pointer?.Capture(null);
    }

    private BoardColumnItem? HitTestBoardColumn(Point point)
    {
        var viewerOrigin = BoardScrollViewer.TranslatePoint(default, this);
        if (viewerOrigin is null ||
            !new Rect(viewerOrigin.Value, BoardScrollViewer.Bounds.Size).Contains(point))
        {
            return null;
        }

        foreach (var border in BoardColumns.GetVisualDescendants().OfType<Border>())
        {
            if (!border.Classes.Contains("board-column") ||
                !border.IsEffectivelyVisible ||
                border.DataContext is not BoardColumnItem column)
            {
                continue;
            }

            var origin = border.TranslatePoint(default, this);
            if (origin is not null && new Rect(origin.Value, border.Bounds.Size).Contains(point))
            {
                return column;
            }
        }

        return null;
    }

    private void OnTaskFieldEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (e.Key == Key.Enter &&
            (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)))
        {
            e.Handled = true;
            if (viewModel.CanSaveTaskField)
            {
                viewModel.SaveTaskFieldCommand.Execute(null);
            }
        }
        else if (e.Key == Key.Escape && viewModel.IsEditingTaskField)
        {
            e.Handled = true;
            viewModel.CancelTaskFieldEditCommand.Execute(null);
        }
    }

    private void OnTaskSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            viewModel.ApplyTaskListSearchNowCommand.Execute(null);
        }
        else if (e.Key == Key.Escape && viewModel.HasTaskListSearchText)
        {
            e.Handled = true;
            viewModel.ClearTaskSearchCommand.Execute(null);
        }
    }

    private void FocusInlineCommentEditor(string tag)
    {
        var list = this.FindControl<ItemsControl>("TaskCommentsList");
        if (list is null)
        {
            return;
        }

        list.UpdateLayout();
        var editor = list.GetVisualDescendants()
            .OfType<TextBox>()
            .FirstOrDefault(box => box.IsEffectivelyVisible && Equals(box.Tag, tag));
        editor?.Focus();
    }

    private void OnNewCommentKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel &&
            e.Key == Key.Enter &&
            (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)))
        {
            e.Handled = true;
            if (viewModel.CanSubmitNewComment)
            {
                viewModel.SendNewCommentCommand.Execute(null);
            }
        }
    }

    private void OnTaskTitleLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { IsTaskCardReady: true, IsTaskContentSaving: false } viewModel)
        {
            viewModel.CommitTaskTitleCommand.Execute(null);
        }
    }

    private void OnTaskTitleKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            viewModel.CommitTaskTitleCommand.Execute(null);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            viewModel.CancelEditTaskCommand.Execute(null);
        }
    }

    private void OnTaskDescriptionLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { IsEditingTaskCard: true, IsTaskContentSaving: false } viewModel)
        {
            viewModel.CommitTaskDescriptionCommand.Execute(null);
        }
    }

    private void OnTaskDescriptionPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            DataContext is not MainWindowViewModel viewModel ||
            !viewModel.IsTaskCardViewMode)
        {
            return;
        }

        e.Handled = true;
        viewModel.BeginEditTaskCommand.Execute(null);
    }

    private void OnTaskDescriptionKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is MainWindowViewModel viewModel)
        {
            e.Handled = true;
            viewModel.CancelEditTaskCommand.Execute(null);
        }
    }

    private void RebuildStatusMenu(MainWindowViewModel viewModel)
    {
        if (TaskCardStatusButton.Flyout is not MenuFlyout menu)
        {
            return;
        }

        menu.Items.Clear();
        foreach (var option in viewModel.TaskStatusOptions)
        {
            menu.Items.Add(new MenuItem
            {
                Header = option.Name,
                IsChecked = option.IsCurrent,
                IsEnabled = !viewModel.IsTaskStatusUpdating,
                Command = viewModel.ChangeTaskStatusCommand,
                CommandParameter = option,
            });
        }
    }

    private void RebuildProjectMenu(MainWindowViewModel viewModel)
    {
        if (ProjectSwitcherButton.Flyout is not MenuFlyout menu)
        {
            return;
        }

        menu.Items.Clear();
        if (viewModel.Projects.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = viewModel.ProjectName, IsEnabled = false });
        }
        else
        {
            foreach (var project in viewModel.Projects)
            {
                menu.Items.Add(new MenuItem
                {
                    Header = project.Name,
                    Command = viewModel.SelectProjectCommand,
                    CommandParameter = project,
                    IsChecked = viewModel.ProjectName == project.Name,
                });
            }
        }
    }

    private void RebuildTypeMenu(MainWindowViewModel viewModel)
    {
        if (TaskCardTypeButton.Flyout is not MenuFlyout menu)
        {
            return;
        }

        menu.Items.Clear();
        foreach (var option in viewModel.TaskTypeOptions)
        {
            menu.Items.Add(new MenuItem
            {
                Header = option.Name,
                IsChecked = option.IsCurrent,
                IsEnabled = viewModel.CanChangeTaskType,
                Command = viewModel.ChangeTaskTypeCommand,
                CommandParameter = option,
            });
        }
    }

    private void RebuildTaskFieldAddMenu(MainWindowViewModel viewModel)
    {
        if (AddTaskFieldButton.Flyout is not MenuFlyout menu)
        {
            return;
        }

        menu.Items.Clear();
        foreach (var option in viewModel.AddableTaskFields)
        {
            menu.Items.Add(new MenuItem
            {
                Header = option.MenuLabel,
                IsEnabled = viewModel.CanAddTaskField,
                Command = viewModel.AddTaskFieldCommand,
                CommandParameter = option,
            });
        }

        if (viewModel.AddableTaskFields.Count > 0)
        {
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(new MenuItem
        {
            Header = viewModel.CreateOwnFieldLabel,
            IsEnabled = viewModel.CanCreateOwnField,
            Command = viewModel.BeginCreateOwnFieldCommand,
        });
    }

    private void RebuildTaskListMenus(MainWindowViewModel viewModel)
    {
        if (TaskListSortButton.Flyout is MenuFlyout sortMenu)
        {
            sortMenu.Items.Clear();
            foreach (var option in viewModel.TaskListSortOptions)
            {
                sortMenu.Items.Add(new MenuItem
                {
                    Header = option.Name,
                    IsChecked = option.IsCurrent,
                    Command = viewModel.SetTaskListSortCommand,
                    CommandParameter = option,
                });
            }
        }

        if (TaskListGroupButton.Flyout is MenuFlyout groupMenu)
        {
            groupMenu.Items.Clear();
            foreach (var option in viewModel.TaskListGroupOptions)
            {
                groupMenu.Items.Add(new MenuItem
                {
                    Header = option.Name,
                    IsChecked = option.IsCurrent,
                    Command = viewModel.SetTaskListGroupingCommand,
                    CommandParameter = option,
                });
            }
        }

        if (TaskListStatusFilterButton.Flyout is MenuFlyout statusMenu)
        {
            statusMenu.Items.Clear();
            foreach (var option in viewModel.TaskListStatusFilterOptions)
            {
                statusMenu.Items.Add(new MenuItem
                {
                    Header = option.Name,
                    IsChecked = option.IsCurrent,
                    Command = viewModel.SetTaskListStatusFilterCommand,
                    CommandParameter = option,
                });
            }
        }

        if (TaskListTypeFilterButton.Flyout is MenuFlyout typeMenu)
        {
            typeMenu.Items.Clear();
            foreach (var option in viewModel.TaskListTypeFilterOptions)
            {
                typeMenu.Items.Add(new MenuItem
                {
                    Header = option.Name,
                    IsChecked = option.IsCurrent,
                    Command = viewModel.SetTaskListTypeFilterCommand,
                    CommandParameter = option,
                });
            }
        }
    }

    private void OnTaskListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_resettingTaskSelection || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (TaskListBox.SelectedItem is not TaskListRow row || (!row.IsGroup && row.TaskId is null))
        {
            return;
        }

        _resettingTaskSelection = true;
        try
        {
            TaskListBox.SelectedItem = null;
            if (row.IsGroup)
            {
                return;
            }

            viewModel.OpenTaskCommand.Execute(row);
        }
        finally
        {
            _resettingTaskSelection = false;
        }
    }

    private void OnTaskListGroupClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel &&
            sender is Control { DataContext: TaskListRow { IsGroup: true } row })
        {
            viewModel.ToggleTaskGroupCommand.Execute(row);
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is Visual source && source.FindAncestorOfType<Button>() is not null)
        {
            return;
        }

        BeginMoveDrag(e);
    }
}
