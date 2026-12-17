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

    public MainWindow()
    {
        InitializeComponent();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (DataContext is MainWindowViewModel viewModel)
        {
            _viewModel = viewModel;
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
            viewModel.Start();
            RebuildProjectMenu(viewModel);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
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

        if (e.PropertyName == nameof(MainWindowViewModel.TaskCardTitle))
        {
            Dispatcher.UIThread.Post(() => TaskCardScrollViewer.Offset = default);
        }

        if (e.PropertyName is nameof(MainWindowViewModel.TaskStatusOptions)
            or nameof(MainWindowViewModel.IsTaskStatusUpdating)
            && _viewModel is not null)
        {
            RebuildStatusMenu(_viewModel);
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsEditingTaskCard) &&
            _viewModel?.IsEditingTaskCard == true)
        {
            Dispatcher.UIThread.Post(() => TaskDescriptionEditBox.Focus());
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

    private void OnTaskListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_resettingTaskSelection || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (TaskListBox.SelectedItem is not TaskListRow { TaskId: not null } row)
        {
            return;
        }

        _resettingTaskSelection = true;
        try
        {
            TaskListBox.SelectedItem = null;
            viewModel.OpenTaskCommand.Execute(row);
        }
        finally
        {
            _resettingTaskSelection = false;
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
