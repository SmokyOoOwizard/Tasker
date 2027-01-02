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
    public PlatformServices PlatformServices { get; private set; } = PlatformServices.Stubs;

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
            var platform = DesktopPlatformServices.Create(() => desktop.MainWindow);
            PlatformServices = platform;
            var localConnection = new TaskerWorkspaceConnection();
            var serverHub = new ServerHub();
            var workspaceSource = new DesktopSourceRouter(localConnection, serverHub);
            var appUpdates = new AppUpdateService(new VelopackAppUpdateManager());
            var viewModel = new MainWindowViewModel(
                store.Load(),
                store,
                workspaceName: options.WorkspaceName,
                workspaceSource: workspaceSource,
                requestedWorkspacePath: options.WorkspacePath,
                taskDetailSource: workspaceSource,
                boardSource: workspaceSource,
                platform: platform,
                workspaceRegistrar: new TaskerWorkspaceRegistrar(),
                taskSearchSource: workspaceSource,
                appUpdates: appUpdates,
                serverHub: serverHub);

            ThemeManager.Apply(viewModel.SelectedTheme);
            viewModel.ThemeChanged += (_, theme) => ThemeManager.Apply(theme);

            var window = new MainWindow { DataContext = viewModel };
            desktop.MainWindow = window;
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            desktop.Exit += (_, _) => _ = platform.DisposeAsync();

            if (options.SmokeTest)
            {
                DispatcherTimer.RunOnce(window.Close, TimeSpan.FromMilliseconds(500));
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
