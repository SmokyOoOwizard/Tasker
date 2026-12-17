using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _viewModel;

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
