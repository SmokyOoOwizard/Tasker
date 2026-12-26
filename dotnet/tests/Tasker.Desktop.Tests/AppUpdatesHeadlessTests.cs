using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using Tasker.Desktop.Views;

namespace Tasker.Desktop.Tests;

public sealed class AppUpdatesHeadlessTests
{
    [AvaloniaFact]
    public async Task App_settings_updates_card_binds_check_download_and_restart_states()
    {
        var release = new AppUpdateRelease("1.2.0", "Fixed the thing", new object());
        var manager = new FakeAppUpdateManager
        {
            OnCheck = _ => Task.FromResult<AppUpdateRelease?>(release),
            OnDownload = (_, progress, _) =>
            {
                progress(40);
                progress(100);
                return Task.CompletedTask;
            },
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            new DesktopSettingsStore(Path.Combine(Path.GetTempPath(), "tasker-updates-headless-" + Guid.NewGuid().ToString("N"), "desktop.json")),
            systemCulture: "en-US",
            appUpdates: new AppUpdateService(manager));
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            vm.OpenAppSettingsCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            var card = window.FindControl<Border>("AppUpdateCard")!;
            var check = window.FindControl<Button>("AppUpdateCheckButton")!;
            var action = window.FindControl<Button>("AppUpdateActionButton")!;
            var unavailable = window.FindControl<TextBlock>("AppUpdateUnavailableTextBlock")!;
            var status = window.FindControl<TextBlock>("AppUpdateStatusTextBlock")!;
            var notes = window.FindControl<TextBlock>("AppUpdateNotesTextBlock")!;
            var progress = window.FindControl<ProgressBar>("AppUpdateProgressBar")!;
            var currentVersion = window.FindControl<TextBlock>("AppUpdateCurrentVersionTextBlock")!;

            Assert.True(card.IsVisible);
            Assert.True(check.IsVisible);
            Assert.True(check.IsEnabled);
            Assert.Equal("Check for updates", check.Content);
            Assert.Equal("Check for updates", Avalonia.Automation.AutomationProperties.GetName(check));
            Assert.Same(vm.CheckForAppUpdatesCommand, check.Command);
            Assert.False(action.IsVisible);
            Assert.False(unavailable.IsVisible);
            Assert.False(progress.IsVisible);
            Assert.Equal("Current version: 1.0.0", currentVersion.Text);
            Assert.Contains("Check for updates", status.Text);

            await vm.CheckForAppUpdatesCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            Assert.False(check.IsEnabled);
            Assert.True(action.IsVisible);
            Assert.True(action.IsEnabled);
            Assert.Equal("Download update", action.Content);
            Assert.Equal("Download update", Avalonia.Automation.AutomationProperties.GetName(action));
            Assert.Same(vm.RunAppUpdateActionCommand, action.Command);
            Assert.Contains("1.2.0", status.Text);
            Assert.True(notes.IsVisible);
            Assert.Equal("Fixed the thing", notes.Text);

            await vm.RunAppUpdateActionCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            Assert.True(action.IsVisible);
            Assert.Equal("Restart and install", action.Content);
            Assert.Equal("Restart and install", Avalonia.Automation.AutomationProperties.GetName(action));
            Assert.True(progress.IsVisible);
            Assert.Equal(100, progress.Value);
            Assert.Contains("1.2.0", status.Text);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task App_settings_shows_unavailable_updates_when_the_app_was_not_installed_by_velopack()
    {
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            new DesktopSettingsStore(Path.Combine(Path.GetTempPath(), "tasker-updates-headless-" + Guid.NewGuid().ToString("N"), "desktop.json")),
            systemCulture: "en-US");
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            vm.OpenAppSettingsCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            var unavailable = window.FindControl<TextBlock>("AppUpdateUnavailableTextBlock")!;
            var check = window.FindControl<Button>("AppUpdateCheckButton")!;
            var action = window.FindControl<Button>("AppUpdateActionButton")!;
            var status = window.FindControl<TextBlock>("AppUpdateStatusTextBlock")!;

            Assert.True(unavailable.IsVisible);
            Assert.Contains("not installed", unavailable.Text, StringComparison.OrdinalIgnoreCase);
            Assert.False(check.IsEnabled);
            Assert.False(action.IsVisible);
            Assert.False(status.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }
}
