using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using Tasker.Desktop.Views;

namespace Tasker.Desktop;

public partial class App : Application
{
    public PlatformServices PlatformServices { get; } = PlatformServices.Stubs;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var options = DesktopLaunchOptions.Parse(desktop.Args ?? []);
            var store = new DesktopSettingsStore();
            var workspaceSource = new TaskerWorkspaceConnection();
            var viewModel = new MainWindowViewModel(
                store.Load(),
                store,
                workspaceName: options.WorkspaceName,
                workspaceSource: workspaceSource,
                requestedWorkspacePath: options.WorkspacePath,
                taskDetailSource: workspaceSource,
                boardSource: workspaceSource);

            ThemeManager.Apply(viewModel.SelectedTheme);
            viewModel.ThemeChanged += (_, theme) => ThemeManager.Apply(theme);

            var window = new MainWindow { DataContext = viewModel };
            desktop.MainWindow = window;
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;

            if (options.SmokeTest)
            {
                DispatcherTimer.RunOnce(window.Close, TimeSpan.FromMilliseconds(500));
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
