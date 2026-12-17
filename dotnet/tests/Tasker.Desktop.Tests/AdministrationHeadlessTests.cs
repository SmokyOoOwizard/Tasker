using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using Tasker.Desktop.Views;

namespace Tasker.Desktop.Tests;

public sealed class AdministrationHeadlessTests
{
    private static string? TextOf(TextBlock text)
    {
        if (text.Text is not null)
        {
            return text.Text;
        }

        return text.Inlines is null
            ? null
            : string.Concat(text.Inlines.OfType<Run>().Select(run => run.Text));
    }

    [AvaloniaFact]
    public async Task Sidebar_navigation_renders_project_settings_and_admin_panel()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-admin-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var data = new HeadlessAdministrationData();
            var source = new HeadlessAdministrationSource
            {
                Snapshot = data.Snapshot(),
                Settings = data.Settings(),
                Admin = data.Admin(),
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Tasks,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                administrationSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            var settingsScreen = window.FindControl<Grid>("SettingsScreen")!;
            var adminScreen = window.FindControl<Grid>("AdminScreen")!;
            Assert.False(settingsScreen.IsVisible);
            Assert.False(adminScreen.IsVisible);
            Assert.Empty(source.SettingsCalls);
            Assert.Empty(source.AdminCalls);

            vm.SelectSectionCommand.Execute(AppSection.Settings);
            await WaitUntilAsync(() => vm.IsSettingsReady);
            Dispatcher.UIThread.RunJobs();

            Assert.True(settingsScreen.IsVisible);
            Assert.False(adminScreen.IsVisible);
            Assert.Single(source.SettingsCalls);
            var settingsSections = window.FindControl<ItemsControl>("SettingsSections")!;
            Assert.True(settingsSections.IsVisible);
            Assert.Equal(7, vm.SettingsSections.Count);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Settings", texts);
            Assert.Contains("Tasker", texts);
            Assert.Contains("Read-only lists; editing is not connected yet.", texts);
            Assert.Contains("Refresh", texts);
            Assert.Contains("Statuses", texts);
            Assert.Contains("Status sets", texts);
            Assert.Contains("Task types", texts);
            Assert.Contains("Series", texts);
            Assert.Contains("Fields", texts);
            Assert.Contains("Enums", texts);
            Assert.Contains("Link types", texts);
            Assert.Contains("Todo", texts);
            Assert.Contains("Default", texts);
            Assert.Contains("TSK", texts);
            Assert.Contains("High, Low", texts);
            Assert.Contains("blocks → is blocked by", texts);
            Assert.True(window.FindControl<Button>("RefreshSettingsButton")!.IsEnabled);

            vm.SelectSectionCommand.Execute(AppSection.Admin);
            await WaitUntilAsync(() => vm.IsAdminReady);
            Dispatcher.UIThread.RunJobs();

            Assert.False(settingsScreen.IsVisible);
            Assert.True(adminScreen.IsVisible);
            Assert.Equal("TaskerNew", Assert.Single(source.AdminCalls));
            var adminSections = window.FindControl<ItemsControl>("AdminSections")!;
            Assert.True(adminSections.IsVisible);
            Assert.Equal(4, vm.AdminSections.Count);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Admin panel", texts);
            Assert.Contains("Profile", texts);
            Assert.Contains("Users", texts);
            Assert.Contains("Agents", texts);
            Assert.Contains("Tokens", texts);
            Assert.Contains("Admin", texts);
            Assert.Contains("Alice", texts);
            Assert.Contains("Coder", texts);
            Assert.Contains("Coder · Claude", texts);
            Assert.Contains("tsk_abc · Active", texts);
            Assert.True(window.FindControl<Button>("RefreshAdminButton")!.IsEnabled);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 100 && !condition(); attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(condition());
    }

    private sealed class HeadlessAdministrationData
    {
        public Guid ProjectId { get; } = Guid.NewGuid();

        public Guid StatusId { get; } = Guid.NewGuid();

        public Guid StatusSetId { get; } = Guid.NewGuid();

        public Guid TypeId { get; } = Guid.NewGuid();

        public Guid SeriesId { get; } = Guid.NewGuid();

        public Guid FieldId { get; } = Guid.NewGuid();

        public Guid EnumId { get; } = Guid.NewGuid();

        public Guid HighId { get; } = Guid.NewGuid();

        public Guid LowId { get; } = Guid.NewGuid();

        public Guid LinkTypeId { get; } = Guid.NewGuid();

        public Guid MeId { get; } = Guid.NewGuid();

        public Guid AliceId { get; } = Guid.NewGuid();

        public Guid AgentId { get; } = Guid.NewGuid();

        public Guid TokenId { get; } = Guid.NewGuid();

        private static readonly DateTimeOffset CreatedAt =
            new(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);

        public TaskerWorkspaceSnapshot Snapshot()
        {
            return new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(ProjectId, "Tasker", "v1")],
                new TaskerProjectDetails(
                    ProjectId,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(0, 0, 1, 1, 1, 1, 1),
                    []),
                null,
                new TaskerTaskListData([], [], [], []));
        }

        public TaskerProjectSettings Settings()
        {
            return new TaskerProjectSettings(
                new TaskerSettingsProject(ProjectId, "Tasker", CreatedAt, "p1"),
                [new TaskerSettingsStatus(StatusId, "Todo", "#2684FF", "First status", "dashed", "st1")],
                [new TaskerSettingsStatusSet(StatusSetId, "Default", [StatusId], "set1")],
                [
                    new TaskerSettingsTaskType(
                        TypeId,
                        "Task",
                        "Task type description",
                        StatusSetId,
                        [new TaskerTaskTypeField(FieldId, true)],
                        "t1"),
                ],
                [new TaskerSettingsSeries(SeriesId, "Tasks", "TSK", "se1")],
                [new TaskerSettingsField(FieldId, "Priority", "enum", false, EnumId, "f1")],
                [
                    new TaskerSettingsEnum(
                        EnumId,
                        "Priority",
                        [new TaskerFieldEnumValue(HighId, "High"), new TaskerFieldEnumValue(LowId, "Low")],
                        "e1"),
                ],
                [new TaskerSettingsLinkType(LinkTypeId, "Blocks", "blocks", "is blocked by", false, false, false, "l1")]);
        }

        public TaskerAdminData Admin()
        {
            return new TaskerAdminData(
                new TaskerAdminUser(
                    MeId,
                    "Admin",
                    "human",
                    null,
                    "admin@example.test",
                    true,
                    CreatedAt,
                    "u1",
                    false,
                    new TaskerUserRights(true, true, true, true)),
                [
                    new TaskerAdminUser(
                        AliceId,
                        "Alice",
                        "human",
                        null,
                        "alice@example.test",
                        false,
                        CreatedAt,
                        "u1",
                        false),
                ],
                [
                    new TaskerAdminAgent(
                        AgentId,
                        "Coder",
                        CreatedAt,
                        "u1",
                        new TaskerUserRights(true, false, false, true),
                        [new TaskerAgentToken(TokenId, AgentId, "Claude", "tsk_abc", CreatedAt, null, null, null)]),
                ]);
        }
    }

    private sealed class HeadlessAdministrationSource : ITaskerWorkspaceSource, ITaskerAdministrationSource
    {
        public TaskerWorkspaceSnapshot Snapshot { get; set; } = TaskerWorkspaceSnapshot.Stopped();

        public TaskerProjectSettings? Settings { get; set; }

        public TaskerAdminData? Admin { get; set; }

        public List<(string WorkspaceKey, Guid ProjectId)> SettingsCalls { get; } = [];

        public List<string> AdminCalls { get; } = [];

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Snapshot);
        }

        public Task<TaskerProjectSettings?> GetProjectSettingsAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            SettingsCalls.Add((workspaceKey, projectId));
            return Task.FromResult(Settings);
        }

        public Task<TaskerAdminData?> GetAdminDataAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            AdminCalls.Add(workspaceKey);
            return Task.FromResult(Admin);
        }
    }
}
