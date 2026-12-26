using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Tests;

public sealed class AppUpdatesViewModelTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "tasker-app-updates-tests-" + Guid.NewGuid().ToString("N"));

    private DesktopSettingsStore NewStore() => new(Path.Combine(_directory, "desktop.json"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task Update_flow_goes_available_downloading_ready_then_restarts()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new AppUpdateRelease("1.2.0", "Fixed the thing", new object());
        var manager = new FakeAppUpdateManager
        {
            Version = "1.0.0",
            OnCheck = _ => Task.FromResult<AppUpdateRelease?>(release),
            OnDownload = async (_, progress, _) =>
            {
                progress(40);
                await gate.Task;
                progress(100);
            },
        };
        var service = new AppUpdateService(manager);
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            appUpdates: service);
        try
        {
            Assert.Equal("Current version: 1.0.0", vm.AppUpdateCurrentVersionText);
            Assert.Equal("Check for updates", vm.AppUpdateCheckLabel);
            Assert.True(vm.CanCheckForAppUpdates);
            Assert.False(vm.IsAppUpdateActionVisible);
            Assert.False(vm.IsAppUpdateUnavailable);

            await vm.CheckForAppUpdatesCommand.ExecuteAsync(null);

            Assert.Equal(AppUpdateState.Available, vm.UpdateState);
            Assert.Equal("Update 1.2.0 is available.", vm.AppUpdateStatusText);
            Assert.Equal("Download update", vm.AppUpdateActionLabel);
            Assert.True(vm.IsAppUpdateActionVisible);
            Assert.True(vm.CanRunAppUpdateAction);
            Assert.False(vm.CanCheckForAppUpdates);
            Assert.True(vm.IsAppUpdateNotesVisible);
            Assert.Equal("Fixed the thing", vm.AppUpdateNotesText);

            var download = vm.RunAppUpdateActionCommand.ExecuteAsync(null);
            await WaitUntilAsync(() => vm.UpdateState == AppUpdateState.Downloading);
            Assert.False(vm.IsAppUpdateActionVisible);
            Assert.True(vm.IsAppUpdateProgressVisible);
            Assert.False(vm.CanCheckForAppUpdates);

            gate.SetResult();
            await download;

            Assert.Equal(AppUpdateState.Ready, vm.UpdateState);
            Assert.Equal("Update 1.2.0 is ready to install.", vm.AppUpdateStatusText);
            Assert.Equal("Restart and install", vm.AppUpdateActionLabel);
            Assert.Equal(100, vm.AppUpdateProgress);
            Assert.True(vm.IsAppUpdateProgressVisible);
            Assert.True(vm.IsAppUpdateActionVisible);

            var exited = false;
            vm.ExitRequested += () => exited = true;
            await vm.RunAppUpdateActionCommand.ExecuteAsync(null);

            Assert.True(exited);
            Assert.Single(manager.Applied);
            Assert.Same(release, manager.Applied[0]);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Without_an_updater_the_settings_show_unavailable_and_check_does_nothing()
    {
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US");
        try
        {
            Assert.False(vm.IsAppUpdateSupported);
            Assert.True(vm.IsAppUpdateUnavailable);
            Assert.False(vm.CanCheckForAppUpdates);
            Assert.False(vm.IsAppUpdateActionVisible);
            Assert.Equal(string.Empty, vm.AppUpdateStatusText);
            Assert.False(vm.HasAppUpdateStatusText);
            Assert.Contains("not installed", vm.AppUpdateUnavailableText, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(AppBuildVersion.Current, vm.AppUpdateCurrentVersionText.Replace("Current version: ", string.Empty));

            await vm.CheckForAppUpdatesCommand.ExecuteAsync(null);
            Assert.Equal(AppUpdateState.Idle, vm.UpdateState);
            Assert.False(vm.HasAppUpdateError);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Check_error_is_shown_in_the_settings()
    {
        var manager = new FakeAppUpdateManager
        {
            OnCheck = _ => Task.FromException<AppUpdateRelease?>(new InvalidOperationException("offline")),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            appUpdates: new AppUpdateService(manager));
        try
        {
            await vm.CheckForAppUpdatesCommand.ExecuteAsync(null);

            Assert.Equal(AppUpdateState.Error, vm.UpdateState);
            Assert.True(vm.HasAppUpdateError);
            Assert.Equal("Update error: offline", vm.AppUpdateErrorText);
            Assert.Equal(string.Empty, vm.AppUpdateStatusText);
            Assert.False(vm.IsAppUpdateActionVisible);
            Assert.True(vm.CanCheckForAppUpdates);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Up_to_date_result_shows_the_latest_version_state_and_no_notes()
    {
        var manager = new FakeAppUpdateManager { OnCheck = _ => Task.FromResult<AppUpdateRelease?>(null) };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            appUpdates: new AppUpdateService(manager));
        try
        {
            await vm.CheckForAppUpdatesCommand.ExecuteAsync(null);

            Assert.Equal(AppUpdateState.UpToDate, vm.UpdateState);
            Assert.Equal("You have the latest version.", vm.AppUpdateStatusText);
            Assert.False(vm.HasAppUpdateError);
            Assert.False(vm.IsAppUpdateNotesVisible);
            Assert.True(vm.CanCheckForAppUpdates);
            Assert.False(vm.IsAppUpdateActionVisible);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Russian_labels_are_localized()
    {
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.Ru },
            NewStore(),
            systemCulture: "ru-RU");
        try
        {
            Assert.Equal("Обновления", vm.AppUpdateTitle);
            Assert.Equal("Проверить обновления", vm.AppUpdateCheckLabel);
            Assert.StartsWith("Текущая версия:", vm.AppUpdateCurrentVersionText);
            Assert.Contains("недоступны", vm.AppUpdateUnavailableText);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The update state was not reached in time.");
            }

            await Task.Delay(10);
        }
    }
}
