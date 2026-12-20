using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Globalization;
using Tasker.Desktop.Models;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _viewModel;
    private bool _resettingTaskSelection;
    private string _taskListQueryHighlightKey = string.Empty;
    private const double BoardDragThreshold = 6;
    private BoardCardItem? _boardDragCard;
    private Point _boardDragStart;
    private bool _boardDragInProgress;
    private IPointer? _boardDragPointer;
    private Guid? _scrollTaskId;
    private IReadOnlyList<TaskCardCommentItem>? _observedTaskComments;
    private double? _pendingCommentScrollOffset;
    private double? _cardReloadOffset;
    private bool _cardWasReady;
    private bool _applyingCommentScrollRestore;
    private Guid? _pendingBoardFocusTaskId;
    private bool _wasSettingsEditorOpen;
    private bool _wasSettingsCascadeOpen;
    private bool _wasTaskListSortPopoverOpen;
    private bool _wasTaskListFiltersPopoverOpen;
    private Control? _adminFocusBeforeDialog;
    private Control? _createTaskFocusBeforeDiscard;
    private const double TaskListAutoLoadThreshold = 120;
    private bool _taskListAutoLoadQueued;
    private int _taskListAutoLoadLoadedCount = -1;
    private bool _wasBoardEditorOpen;

    public MainWindow()
    {
        InitializeComponent();
        TaskCommentsList.LayoutUpdated += OnTaskCommentsLayoutUpdated;
        TaskListBox.LayoutUpdated += OnTaskListLayoutUpdated;
        TaskListQueryTextBox.LayoutUpdated += OnTaskListQueryLayoutUpdated;
        AddHandler(ScrollViewer.ScrollChangedEvent, OnTaskListScrollChanged, RoutingStrategies.Bubble);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnBoardPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnTaskListPopoverPointerPressed, RoutingStrategies.Tunnel);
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
            viewModel.CopyTextRequested += OnCopyTextRequested;
            viewModel.ShowWindowRequested += OnShowWindowRequested;
            viewModel.HideWindowRequested += OnHideWindowRequested;
            viewModel.ExitRequested += OnExitRequested;
            Activated += OnWindowActivated;
            Deactivated += OnWindowDeactivated;
            viewModel.Start();
            _ = viewModel.InitializePlatformAsync();
            RebuildProjectMenu(viewModel);
            RebuildTypeMenu(viewModel);
            RebuildTaskListMenus(viewModel);
            RebuildTaskFieldAddMenu(viewModel);
            UpdateTaskListQueryErrorHighlights();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            viewModel.BoardCardFocusRequested -= OnBoardCardFocusRequested;
            viewModel.CopyTextRequested -= OnCopyTextRequested;
            viewModel.ShowWindowRequested -= OnShowWindowRequested;
            viewModel.HideWindowRequested -= OnHideWindowRequested;
            viewModel.ExitRequested -= OnExitRequested;
            Activated -= OnWindowActivated;
            Deactivated -= OnWindowDeactivated;
            ClearPendingBoardFocus();
            _adminFocusBeforeDialog = null;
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

        if (e.PropertyName == nameof(MainWindowViewModel.IsPaletteOpen))
        {
            if (_viewModel?.IsPaletteOpen == true)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    PaletteSearchBox.Focus();
                    PaletteSearchBox.SelectAll();
                });
            }
        }

        if (e.PropertyName == nameof(MainWindowViewModel.PaletteSelectedIndex) &&
            _viewModel?.IsPaletteOpen == true)
        {
            Dispatcher.UIThread.Post(BringSelectedPaletteEntryIntoView);
        }

        if (e.PropertyName == nameof(MainWindowViewModel.TaskCardTaskId))
        {
            // NotifyTaskCardChanged raises every card property on each update, including comment
            // rebuilds. Only a different open task (or closing the card) should reset the scroll.
            var taskId = _viewModel?.TaskCardTaskId;
            if (taskId != _scrollTaskId)
            {
                _scrollTaskId = taskId;
                _pendingCommentScrollOffset = null;
                _cardReloadOffset = null;
                _cardWasReady = false;
                _observedTaskComments = null;
                TaskCardScrollViewer.Offset = default;
            }
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsTaskCardReady) && _viewModel is not null)
        {
            OnTaskCardReadyChanged(_viewModel.IsTaskCardReady, _viewModel.AreTaskCommentsLoaded);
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

        if (e.PropertyName is nameof(MainWindowViewModel.TaskListQueryErrors)
            or nameof(MainWindowViewModel.TaskListQueryText))
        {
            Dispatcher.UIThread.Post(UpdateTaskListQueryErrorHighlights);
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsEditingOwnField) &&
            _viewModel?.IsEditingOwnField == true)
        {
            Dispatcher.UIThread.Post(() => OwnFieldNameTextBox.Focus());
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsSettingsEditorOpen) && _viewModel is not null)
        {
            var isOpen = _viewModel.IsSettingsEditorOpen;
            if (isOpen && !_wasSettingsEditorOpen)
            {
                Dispatcher.UIThread.Post(() => SettingsNameBox.Focus());
            }

            _wasSettingsEditorOpen = isOpen;
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsSettingsDeleteOpen) &&
            _viewModel?.IsSettingsDeleteOpen == true)
        {
            Dispatcher.UIThread.Post(() => CancelSettingsDeleteButton.Focus());
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsSettingsCascadeOpen) && _viewModel is not null)
        {
            var isCascadeOpen = _viewModel.IsSettingsCascadeOpen;
            if (isCascadeOpen && !_wasSettingsCascadeOpen)
            {
                Dispatcher.UIThread.Post(() => SettingsCascadeModeBox.Focus());
            }

            _wasSettingsCascadeOpen = isCascadeOpen;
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

        if (e.PropertyName == nameof(MainWindowViewModel.IsCreateTaskDiscardConfirmOpen) &&
            _viewModel is not null)
        {
            if (_viewModel.IsCreateTaskDiscardConfirmOpen)
            {
                _createTaskFocusBeforeDiscard = FocusManager?.GetFocusedElement() as Control;
                Dispatcher.UIThread.Post(() => KeepEditingCreateTaskButton.Focus(), DispatcherPriority.Loaded);
            }
            else if (_viewModel.IsCreateTaskOpen)
            {
                var previous = _createTaskFocusBeforeDiscard;
                _createTaskFocusBeforeDiscard = null;
                Dispatcher.UIThread.Post(() => previous?.Focus(), DispatcherPriority.Loaded);
            }
            else
            {
                _createTaskFocusBeforeDiscard = null;
            }
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsAdminDialogOpen) &&
            _viewModel is { } adminViewModel)
        {
            if (adminViewModel.IsAdminDialogOpen)
            {
                _adminFocusBeforeDialog = FocusManager?.GetFocusedElement() as Control;
                Dispatcher.UIThread.Post(FocusAdminDialog, DispatcherPriority.Loaded);
            }
            else
            {
                Dispatcher.UIThread.Post(RestoreAdminFocus, DispatcherPriority.Loaded);
            }
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsBoardEditorOpen) &&
            _viewModel is { } boardEditorViewModel)
        {
            if (boardEditorViewModel.IsBoardEditorOpen)
            {
                _wasBoardEditorOpen = true;
                Dispatcher.UIThread.Post(FocusBoardEditor, DispatcherPriority.Loaded);
            }
            else if (_wasBoardEditorOpen)
            {
                _wasBoardEditorOpen = false;
                Dispatcher.UIThread.Post(
                    () =>
                    {
                        if (BoardEditorButton.IsEffectivelyVisible)
                        {
                            BoardEditorButton.Focus();
                        }
                        else
                        {
                            NewBoardButton.Focus();
                        }
                    },
                    DispatcherPriority.Loaded);
            }
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsBoardOutsideOpen) &&
            _viewModel is { IsBoardOutsideOpen: true })
        {
            Dispatcher.UIThread.Post(
                () => CloseBoardOutsideButton.Focus(),
                DispatcherPriority.Loaded);
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsTaskListSortPopoverOpen) &&
            _viewModel is { } sortPopoverViewModel)
        {
            if (sortPopoverViewModel.IsTaskListSortPopoverOpen)
            {
                _wasTaskListSortPopoverOpen = true;
                Dispatcher.UIThread.Post(
                    () =>
                    {
                        TaskListSortSearchBox.Focus();
                        TaskListSortSearchBox.SelectAll();
                    },
                    DispatcherPriority.Loaded);
            }
            else if (_wasTaskListSortPopoverOpen)
            {
                _wasTaskListSortPopoverOpen = false;
                Dispatcher.UIThread.Post(
                    () =>
                    {
                        if (TaskListSortButton.IsEffectivelyVisible)
                        {
                            TaskListSortButton.Focus();
                        }
                    },
                    DispatcherPriority.Loaded);
            }
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsTaskListFiltersPopoverOpen) &&
            _viewModel is { } filtersPopoverViewModel)
        {
            if (filtersPopoverViewModel.IsTaskListFiltersPopoverOpen)
            {
                _wasTaskListFiltersPopoverOpen = true;
                Dispatcher.UIThread.Post(
                    () => CloseTaskListFiltersButton.Focus(),
                    DispatcherPriority.Loaded);
            }
            else if (_wasTaskListFiltersPopoverOpen)
            {
                _wasTaskListFiltersPopoverOpen = false;
                Dispatcher.UIThread.Post(
                    () =>
                    {
                        if (TaskListFiltersButton.IsEffectivelyVisible)
                        {
                            TaskListFiltersButton.Focus();
                        }
                        else if (TaskListQueryTextBox.IsEffectivelyVisible)
                        {
                            TaskListQueryTextBox.Focus();
                        }
                    },
                    DispatcherPriority.Loaded);
            }
        }
    }

    private void OnTaskListPopoverPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel ||
            (!viewModel.IsTaskListSortPopoverOpen && !viewModel.IsTaskListFiltersPopoverOpen) ||
            e.Source is not Visual source)
        {
            return;
        }

        if (viewModel.IsTaskListSortPopoverOpen &&
            !IsWithin(source, TaskListSortPopover) &&
            !IsWithin(source, TaskListSortButton))
        {
            viewModel.CloseTaskListSortPopoverCommand.Execute(null);
        }

        if (viewModel.IsTaskListFiltersPopoverOpen &&
            !IsWithin(source, TaskListFiltersPopover) &&
            !IsWithin(source, TaskListFiltersButton))
        {
            viewModel.CloseTaskListFiltersPopoverCommand.Execute(null);
        }
    }

    private static bool IsWithin(Visual source, Visual container) =>
        ReferenceEquals(source, container) || source.GetVisualAncestors().Contains(container);

    private void FocusBoardEditor()
    {
        if (_viewModel is not { IsBoardEditorOpen: true })
        {
            return;
        }

        BoardEditorNameTextBox.Focus();
        BoardEditorNameTextBox.SelectAll();
    }

    private void OnBoardQueryKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (viewModel.ApplyBoardQueryCommand.CanExecute(null))
            {
                e.Handled = true;
                viewModel.ApplyBoardQueryCommand.Execute(null);
            }
        }
        else if (e.Key == Key.Escape && viewModel.HasBoardQueryDraft)
        {
            e.Handled = true;
            viewModel.ClearBoardQueryCommand.Execute(null);
        }
    }

    private void OnTaskListQueryKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (e.Key == Key.Down)
        {
            if (viewModel.TaskListQuerySuggestions.Count > 0)
            {
                e.Handled = true;
                viewModel.MoveTaskListQuerySuggestion(1);
            }

            return;
        }

        if (e.Key == Key.Up)
        {
            if (viewModel.TaskListQuerySuggestions.Count > 0)
            {
                e.Handled = true;
                viewModel.MoveTaskListQuerySuggestion(-1);
            }

            return;
        }

        if (e.Key == Key.Tab)
        {
            if (viewModel.IsTaskListQuerySuggestionOpen)
            {
                e.Handled = true;
                viewModel.AcceptTaskListQuerySuggestion();
            }

            return;
        }

        if (e.Key == Key.Enter)
        {
            if (viewModel.IsTaskListQuerySuggestionOpen &&
                viewModel.SelectedTaskListQuerySuggestionIndex is not null &&
                viewModel.AcceptTaskListQuerySuggestion())
            {
                e.Handled = true;
                return;
            }

            if (viewModel.IsTaskListQuerySuggestionOpen)
            {
                viewModel.CloseTaskListQuerySuggestions();
            }

            if (viewModel.ApplyTaskListQueryCommand.CanExecute(null))
            {
                e.Handled = true;
                viewModel.ApplyTaskListQueryCommand.Execute(null);
            }
        }
        else if (e.Key == Key.Escape)
        {
            if (viewModel.IsTaskListQuerySuggestionOpen)
            {
                e.Handled = true;
                viewModel.CloseTaskListQuerySuggestions();
            }
            else if (viewModel.HasTaskListQueryDraft)
            {
                e.Handled = true;
                viewModel.ClearTaskListQueryCommand.Execute(null);
            }
        }
    }

    private void OnTaskListQueryKeyUp(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || sender is not TextBox textBox)
        {
            return;
        }

        if (e.Key is Key.Up or Key.Down or Key.Enter or Key.Tab or Key.Escape)
        {
            return;
        }

        viewModel.SetTaskListQueryCursor(textBox.CaretIndex);
    }

    private void OnTaskListQueryPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && sender is TextBox textBox)
        {
            viewModel.SetTaskListQueryCursor(textBox.CaretIndex);
        }
    }

    private void OnTaskListQuerySuggestionPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || sender is not ListBox listBox)
        {
            return;
        }

        if (listBox.SelectedIndex is >= 0)
        {
            viewModel.AcceptTaskListQuerySuggestion(listBox.SelectedIndex);
        }
    }

    private void OnTaskListQueryLayoutUpdated(object? sender, EventArgs e) =>
        UpdateTaskListQueryErrorHighlights();

    private void UpdateTaskListQueryErrorHighlights()
    {
        if (_viewModel is null || TaskListQueryErrorLayer is null || TaskListQueryTextBox is null)
        {
            return;
        }

        var errors = _viewModel.TaskListQueryErrors;
        var text = TaskListQueryTextBox.Text ?? string.Empty;
        var width = TaskListQueryTextBox.Bounds.Width;
        var key = string.Join(
            "\u001f",
            text,
            width.ToString("F1", CultureInfo.InvariantCulture),
            TaskListQueryTextBox.FontSize.ToString("F1", CultureInfo.InvariantCulture),
            string.Join(";", errors.Select(error => $"{error.Start}:{error.End}")));
        if (key == _taskListQueryHighlightKey)
        {
            return;
        }

        _taskListQueryHighlightKey = key;
        TaskListQueryErrorLayer.Children.Clear();
        if (errors.Count == 0 || text.Length == 0 || width <= 0)
        {
            return;
        }

        var box = TaskListQueryTextBox;
        var typeface = new Typeface(box.FontFamily, box.FontStyle, box.FontWeight);
        var red = this.FindResource("DesignRedBrush") as IBrush ?? Brushes.Red;
        double Measure(string value)
        {
            if (value.Length == 0)
            {
                return 0;
            }

            try
            {
                return new FormattedText(
                    value,
                    CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    box.FontSize,
                    Brushes.Transparent).Width;
            }
            catch
            {
                return value.Length * Math.Max(1, box.FontSize) * 0.6;
            }
        }

        var left = Math.Max(0, box.Padding.Left);
        var top = Math.Max(0, box.Bounds.Height - 2);
        foreach (var error in errors)
        {
            var start = Math.Clamp(error.Start, 0, text.Length);
            var end = Math.Clamp(error.End, start, text.Length);
            if (end == start)
            {
                if (start < text.Length)
                {
                    end = start + 1;
                }
                else if (start > 0)
                {
                    start--;
                }
                else
                {
                    continue;
                }
            }

            var x1 = left + Measure(text[..start]);
            var x2 = left + Measure(text[..end]);
            var underline = new Border
            {
                Height = 2,
                Width = Math.Max(4, x2 - x1),
                Background = red,
                CornerRadius = new CornerRadius(1),
                Opacity = 0.9,
            };
            Canvas.SetLeft(underline, x1);
            Canvas.SetTop(underline, top);
            TaskListQueryErrorLayer.Children.Add(underline);
        }
    }

    private void OnCopyTextRequested(string text)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null && !string.IsNullOrEmpty(text))
        {
            _ = clipboard.SetTextAsync(text);
        }
    }

    private void OnShowWindowRequested()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    private void OnHideWindowRequested()
    {
        if (IsVisible)
        {
            Hide();
        }
    }

    private void OnExitRequested()
    {
        Close();
    }

    private void OnWindowActivated(object? sender, EventArgs e)
    {
        _viewModel?.SetWindowActive(true);
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        _viewModel?.SetWindowActive(false);
    }

    private void BringSelectedPaletteEntryIntoView()
    {
        if (_viewModel is not { IsPaletteOpen: true } viewModel ||
            viewModel.PaletteSelectedIndex < 0 ||
            viewModel.PaletteSelectedIndex >= viewModel.PaletteEntries.Count)
        {
            return;
        }

        var entry = viewModel.PaletteEntries[viewModel.PaletteSelectedIndex];
        var button = PaletteItems.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(candidate => ReferenceEquals(candidate.DataContext, entry));
        button?.BringIntoView();
    }

    private void FocusAdminDialog()
    {
        if (_viewModel is not { IsAdminDialogOpen: true } viewModel)
        {
            return;
        }

        if (viewModel.IsAdminAgentEditorOpen)
        {
            AdminAgentNameTextBox.Focus();
            AdminAgentNameTextBox.SelectAll();
        }
        else if (viewModel.IsAdminTokenDialogOpen)
        {
            AdminTokenNameTextBox.Focus();
        }
        else if (viewModel.IsAdminRightsDialogOpen)
        {
            AdminRightsEditTasksCheckBox.Focus();
        }
        else
        {
            // Destructive confirmations start on Cancel so a stray Enter cannot delete.
            CancelAdminDialogButton.Focus();
        }
    }

    private void RestoreAdminFocus()
    {
        if (_viewModel is not { IsAdminDialogOpen: false })
        {
            return;
        }

        var previous = _adminFocusBeforeDialog;
        _adminFocusBeforeDialog = null;
        if (previous is not null && previous.IsAttachedToVisualTree() && previous.IsEffectivelyVisible && previous.Focus())
        {
            return;
        }

        if (RefreshAdminButton.IsEffectivelyVisible)
        {
            RefreshAdminButton.Focus();
        }
    }

    private void OnTaskCardReadyChanged(bool ready, bool commentsLoaded)
    {
        if (!ready && _cardWasReady && _scrollTaskId is not null && _cardReloadOffset is null)
        {
            // The same card is hidden and rebuilt in place (live refresh, section switch):
            // clearing the tree shrinks the extent and can clamp the ScrollViewer back to the
            // top before the comments return, so remember where the user was.
            var offset = TaskCardScrollViewer.Offset.Y;
            if (offset > 0.01)
            {
                _cardReloadOffset = offset;
            }
        }

        _cardWasReady = ready;
        if (ready && _cardReloadOffset is double reloadOffset && commentsLoaded)
        {
            _pendingCommentScrollOffset = reloadOffset;
            Dispatcher.UIThread.Post(TryApplyPendingCommentScrollRestore, DispatcherPriority.Loaded);
        }
    }

    private void OnTaskCommentsLayoutUpdated(object? sender, EventArgs e)
    {
        if (_pendingCommentScrollOffset is not null)
        {
            ApplyPendingCommentScrollRestore();
        }
    }

    /// <summary>
    /// Called when the view model replaced the comment item list. The outer card ScrollViewer is
    /// the only scroll container around the tree (TaskCommentsList is a plain ItemsControl), so
    /// its viewport offset is captured here, before the rebuilt items are measured, and restored
    /// once the new layout has been produced. The offset itself is kept (clamped to the new
    /// extent) instead of anchoring to the top of the edited/replied comment: the top of a long
    /// comment can be thousands of pixels above the composer the user was working at.
    /// </summary>
    private void CaptureCommentScrollRestore()
    {
        if (_viewModel is null)
        {
            return;
        }

        var newItems = _viewModel.TaskComments;
        if (ReferenceEquals(newItems, _observedTaskComments))
        {
            return;
        }

        _observedTaskComments = newItems;
        var viewer = TaskCardScrollViewer;
        if (!viewer.IsEffectivelyVisible || viewer.Viewport.Height <= 0)
        {
            // The card is hidden or not laid out yet (opening a task, live reload in
            // progress). A preserved reload offset keeps tracking the working position.
            _pendingCommentScrollOffset = _cardReloadOffset;
            return;
        }

        _pendingCommentScrollOffset = _cardReloadOffset ?? _pendingCommentScrollOffset ?? viewer.Offset.Y;
        Dispatcher.UIThread.Post(
            TryApplyPendingCommentScrollRestore,
            DispatcherPriority.Loaded);
    }

    private void TryApplyPendingCommentScrollRestore()
    {
        if (_pendingCommentScrollOffset is not null)
        {
            ApplyPendingCommentScrollRestore();
        }
    }

    private void ApplyPendingCommentScrollRestore()
    {
        if (_pendingCommentScrollOffset is not double offset || _applyingCommentScrollRestore)
        {
            return;
        }

        var viewer = TaskCardScrollViewer;
        if (!viewer.IsEffectivelyVisible || viewer.Viewport.Height <= 0)
        {
            return;
        }

        _applyingCommentScrollRestore = true;
        try
        {
            var maximum = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
            var target = Math.Clamp(offset, 0, maximum);
            if (Math.Abs(viewer.Offset.Y - target) > 0.01)
            {
                viewer.Offset = new Vector(viewer.Offset.X, target);
            }
        }
        finally
        {
            _applyingCommentScrollRestore = false;
            _pendingCommentScrollOffset = null;
        }

        if (_cardReloadOffset is not null &&
            _viewModel is { IsTaskCardReady: true, AreTaskCommentsLoaded: true })
        {
            _cardReloadOffset = null;
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (viewModel.IsTaskListSortPopoverOpen)
            {
                e.Handled = true;
                viewModel.CloseTaskListSortPopoverCommand.Execute(null);
                return;
            }

            if (viewModel.IsTaskListFiltersPopoverOpen)
            {
                e.Handled = true;
                viewModel.CloseTaskListFiltersPopoverCommand.Execute(null);
                return;
            }
        }

        if (viewModel.IsAdminDialogOpen)
        {
            if (e.Key == Key.Escape && viewModel.CanCancelAdminDialog)
            {
                e.Handled = true;
                viewModel.CloseAdminDialogCommand.Execute(null);
                return;
            }

            if (e.Key == Key.Enter &&
                e.KeyModifiers == KeyModifiers.None &&
                e.Source is TextBox { AcceptsReturn: false } adminTextBox &&
                adminTextBox.GetVisualAncestors().Contains(AdminDialogOverlay))
            {
                if (viewModel.SubmitAdminDialogCommand.CanExecute(null))
                {
                    e.Handled = true;
                    viewModel.SubmitAdminDialogCommand.Execute(null);
                }

                return;
            }
        }

        if (viewModel.IsBoardEditorOpen)
        {
            if (e.Key == Key.Escape)
            {
                if (viewModel.CanCancelBoardDelete)
                {
                    e.Handled = true;
                    viewModel.CancelDeleteBoardCommand.Execute(null);
                }
                else if (viewModel.CanCancelBoardEditor)
                {
                    e.Handled = true;
                    viewModel.CloseBoardEditorCommand.Execute(null);
                }
            }

            return;
        }

        if (viewModel.IsBoardOutsideOpen)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                viewModel.CloseBoardOutsideCommand.Execute(null);
            }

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
        if (viewModel.IsPaletteOpen)
        {
            if (e.Key == Key.K && primary &&
                !e.KeyModifiers.HasFlag(KeyModifiers.Alt) &&
                !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                e.Handled = true;
                viewModel.ClosePaletteCommand.Execute(null);
                return;
            }

            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                viewModel.ClosePaletteCommand.Execute(null);
                return;
            }

            if (e.Key == Key.Down)
            {
                e.Handled = true;
                viewModel.MovePaletteSelectionCommand.Execute(1);
                return;
            }

            if (e.Key == Key.Up)
            {
                e.Handled = true;
                viewModel.MovePaletteSelectionCommand.Execute(-1);
                return;
            }

            if (e.Key == Key.PageDown)
            {
                e.Handled = true;
                viewModel.MovePaletteSelectionCommand.Execute(8);
                return;
            }

            if (e.Key == Key.PageUp)
            {
                e.Handled = true;
                viewModel.MovePaletteSelectionCommand.Execute(-8);
                return;
            }

            if (e.Key == Key.Enter &&
                !e.KeyModifiers.HasFlag(KeyModifiers.Control) &&
                !e.KeyModifiers.HasFlag(KeyModifiers.Meta) &&
                !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                e.Handled = true;
                viewModel.RunSelectedPaletteEntryCommand.Execute(null);
                return;
            }

            // Everything else (typing in the search box) stays with the focused TextBox;
            // only the shortcuts above are intercepted while the palette is open.
            return;
        }
        else if (e.Key == Key.K &&
                 primary &&
                 !e.KeyModifiers.HasFlag(KeyModifiers.Alt) &&
                 !e.KeyModifiers.HasFlag(KeyModifiers.Shift) &&
                 !viewModel.IsAdminDialogOpen &&
                 !viewModel.IsCreateTaskOpen &&
                 !viewModel.IsEditingOwnField &&
                 !viewModel.IsSettingsEditorOpen &&
                 !viewModel.IsSettingsDeleteOpen &&
                 !viewModel.IsAppSettingsOpen &&
                 !viewModel.IsEditingTaskCard)
        {
            e.Handled = true;
            viewModel.TogglePaletteCommand.Execute(null);
            return;
        }

        if (viewModel.IsAppSettingsOpen)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                viewModel.CloseAppSettingsCommand.Execute(null);
            }

            return;
        }

        if (viewModel.IsSettingsCascadeOpen)
        {
            if (e.Key == Key.Escape)
            {
                if (viewModel.CanCancelSettingsCascade)
                {
                    e.Handled = true;
                    viewModel.CancelSettingsCascadeCommand.Execute(null);
                }

                return;
            }

            if (e.Key == Key.Enter && primary)
            {
                if (viewModel.CanApplySettingsCascade)
                {
                    e.Handled = true;
                    viewModel.ApplySettingsCascadeCommand.Execute(null);
                }

                return;
            }

            return;
        }


        if (viewModel.IsSettingsDeleteOpen)
        {
            if (e.Key == Key.Escape && viewModel.CanCancelSettingsDelete)
            {
                e.Handled = true;
                viewModel.CancelSettingsDeleteCommand.Execute(null);
            }

            return;
        }

        if (viewModel.IsSettingsEditorOpen)
        {
            if (e.Key == Key.Escape)
            {
                if (viewModel.CanCancelSettingsEditor)
                {
                    e.Handled = true;
                    viewModel.CloseSettingsEditorCommand.Execute(null);
                }

                return;
            }

            if (e.Key == Key.Enter && primary)
            {
                if (viewModel.CanSaveSettingsEditor)
                {
                    e.Handled = true;
                    viewModel.SaveSettingsEditorCommand.Execute(null);
                }

                return;
            }

            if (e.Key == Key.Enter &&
                e.Source is TextBox enumValueBox &&
                ReferenceEquals(enumValueBox, SettingsEnumNewValueBox) &&
                viewModel.CanSaveSettingsEditor)
            {
                e.Handled = true;
                viewModel.AddSettingsEnumValueCommand.Execute(null);
                return;
            }

            return;
        }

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
            if (viewModel.IsCreateTaskDiscardConfirmOpen)
            {
                // Esc in the discard confirmation means "keep editing" (the cancel role on macOS).
                if (e.Key == Key.Escape && viewModel.CanKeepEditingCreateTask)
                {
                    e.Handled = true;
                    viewModel.KeepEditingCreateTaskCommand.Execute(null);
                }

                return;
            }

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

    private void OnTaskListScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel ||
            e.Source is not ScrollViewer viewer ||
            !viewer.GetVisualAncestors().Contains(TaskListBox))
        {
            return;
        }

        TryQueueTaskListAutoLoad(viewModel, viewer);
    }

    private void OnTaskListLayoutUpdated(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var viewer = TaskListBox.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (viewer is not null)
        {
            TryQueueTaskListAutoLoad(viewModel, viewer);
        }
    }

    private void TryQueueTaskListAutoLoad(MainWindowViewModel viewModel, ScrollViewer viewer)
    {
        // Infinite scroll: reaching the end of the loaded rows asks for the next page. When the
        // rows do not fill the viewport yet (maximum <= 1), keep filling it automatically instead
        // of waiting for a scrollbar or an explicit button.
        var maximum = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
        if (maximum > 1 && viewer.Offset.Y < maximum - TaskListAutoLoadThreshold)
        {
            _taskListAutoLoadLoadedCount = -1;
            return;
        }

        if (_taskListAutoLoadQueued || !viewModel.CanLoadMoreTaskList)
        {
            return;
        }

        var loaded = viewModel.TaskListLoadedCount;
        if (loaded == _taskListAutoLoadLoadedCount)
        {
            // No new rows arrived since the last automatic request: do not spin on an error or
            // on a pager that keeps returning the same list.
            return;
        }

        _taskListAutoLoadLoadedCount = loaded;
        _taskListAutoLoadQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _taskListAutoLoadQueued = false;
            if (_viewModel is not { } current ||
                !current.CanLoadMoreTaskList ||
                current.TaskListLoadedCount != loaded)
            {
                return;
            }

            if (current.LoadMoreTasksCommand.CanExecute(null))
            {
                current.LoadMoreTasksCommand.Execute(null);
            }
        }, DispatcherPriority.Loaded);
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

                if (row.IsTask && viewModel.IsTaskListTree && row.HasTreeChildren)
                {
                    // A tree parent row toggles its children instead of opening the task card.
                    viewModel.ToggleTaskTreeNodeCommand.Execute(row);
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
