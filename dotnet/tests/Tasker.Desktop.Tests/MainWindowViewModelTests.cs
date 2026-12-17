using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Tests;

public sealed class MainWindowViewModelTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "tasker-desktop-vm-tests-" + Guid.NewGuid().ToString("N"));

    private DesktopSettingsStore NewStore() => new(Path.Combine(_directory, "desktop.json"));

    [Fact]
    public void Section_navigation_updates_selection_and_persists()
    {
        var store = NewStore();
        var vm = new MainWindowViewModel(new DesktopSettings(), store, systemCulture: "en-US");

        Assert.True(vm.IsTasksSelected);
        Assert.Equal("All tasks", vm.CurrentBreadcrumbTitle);

        vm.SelectSectionCommand.Execute(AppSection.Boards);

        Assert.True(vm.IsBoardsSelected);
        Assert.False(vm.IsTasksSelected);
        Assert.Equal("Boards", vm.CurrentBreadcrumbTitle);
        Assert.Equal(AppSection.Boards, store.Load().Section);
    }

    [Fact]
    public void Theme_change_raises_event_and_persists()
    {
        var store = NewStore();
        var vm = new MainWindowViewModel(new DesktopSettings(), store, systemCulture: "en-US");
        AppTheme? observed = null;
        vm.ThemeChanged += (_, theme) => observed = theme;

        vm.SetThemeCommand.Execute(AppTheme.Light);

        Assert.Equal(AppTheme.Light, observed);
        Assert.True(vm.IsThemeLight);
        Assert.False(vm.IsThemeSystem);
        Assert.Equal(AppTheme.Light, store.Load().Theme);
        Assert.Equal(Avalonia.Styling.ThemeVariant.Light, ThemeManager.ToVariant(vm.SelectedTheme));
    }

    [Fact]
    public void Language_change_recomputes_localized_properties()
    {
        var store = NewStore();
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.Ru },
            store,
            workspaceName: "TaskerNew");
        var changed = new List<string?>();
        vm.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        vm.SetLanguageCommand.Execute(AppLanguage.En);

        Assert.Equal(Language.En, vm.CurrentLanguage);
        Assert.Equal("EN", vm.LanguageLabel);
        Assert.Equal("Tasks", vm.SectionTasks);
        Assert.Equal("All tasks", vm.CurrentBreadcrumbTitle);
        Assert.Equal("No projects", vm.ProjectName);
        Assert.Equal("No open workspace", vm.ContentMessage);
        Assert.Equal("Open folder…", vm.WorkspaceOpenLabel);
        Assert.Contains(nameof(vm.SectionTasks), changed);
        Assert.Contains(nameof(vm.ContentMessage), changed);
        Assert.Equal(AppLanguage.En, store.Load().Language);

        vm.SetLanguageCommand.Execute(AppLanguage.Ru);
        Assert.Equal("Задачи", vm.SectionTasks);
        Assert.Equal("Все задачи", vm.CurrentBreadcrumbTitle);
    }

    [Fact]
    public void Sidebar_toggle_is_persisted()
    {
        var store = NewStore();
        var vm = new MainWindowViewModel(new DesktopSettings(), store, systemCulture: "en-US");

        Assert.False(vm.IsSidebarHidden);
        vm.ToggleSidebarCommand.Execute(null);

        Assert.True(vm.IsSidebarHidden);
        Assert.False(vm.SidebarVisible);
        Assert.Equal("Show sidebar", vm.SidebarToggleHelp);
        Assert.False(store.Load().SidebarVisible);
    }

    [Fact]
    public void Workspace_tab_can_be_closed_and_window_title_falls_back_to_app_name()
    {
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            workspaceName: "TaskerNew");

        Assert.True(vm.HasWorkspace);
        Assert.Equal("TaskerNew", vm.WindowTitle);
        Assert.Equal("TaskerNew", vm.WorkspaceTabTitle);

        vm.CloseWorkspaceTabCommand.Execute(null);

        Assert.False(vm.HasWorkspace);
        Assert.Equal("Tasker", vm.WindowTitle);
        Assert.Equal(string.Empty, vm.WorkspaceTabTitle);
    }

    [Theory]
    [InlineData(new[] { "--workspace", @"C:\work\TaskerNew\.tasker" }, "TaskerNew", false)]
    [InlineData(new[] { "--smoke-test" }, null, true)]
    [InlineData(new[] { "--workspace=C:\\work\\Demo", "--smoke-test" }, "Demo", true)]
    public void Launch_options_parse(string[] args, string? expectedName, bool smoke)
    {
        var options = DesktopLaunchOptions.Parse(args);

        Assert.Equal(expectedName, options.WorkspaceName);
        Assert.Equal(smoke, options.SmokeTest);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
