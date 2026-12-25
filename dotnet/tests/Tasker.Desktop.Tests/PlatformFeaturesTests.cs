using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using Tasker.Desktop.Views;

namespace Tasker.Desktop.Tests;

public sealed class PlatformFeaturesTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "tasker-platform-tests-" + Guid.NewGuid().ToString("N"));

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

    // ---- palette matcher -------------------------------------------------------------

    [Fact]
    public void Palette_matcher_prefers_prefix_and_word_start_over_substring()
    {
        var prefix = PaletteMatcher.Score("task", "Task board");
        var wordStart = PaletteMatcher.Score("task", "New task");
        var substring = PaletteMatcher.Score("task", "multitasker");
        var missing = PaletteMatcher.Score("zzz", "Task board");

        Assert.True(prefix > substring);
        Assert.True(wordStart > substring);
        Assert.True(substring > 0);
        Assert.Equal(0, missing);
    }

    [Fact]
    public void Palette_matcher_requires_every_token_and_supports_subsequences()
    {
        Assert.True(PaletteMatcher.Score("new task", "Create new task") > 0);
        Assert.Equal(0, PaletteMatcher.Score("new missing", "Create new task"));
        Assert.True(PaletteMatcher.Score("ct", "Create task") > 0);
        Assert.True(PaletteMatcher.Score("tsk", "Tasker") > 0);
        Assert.True(PaletteMatcher.Score("  ", "anything") > 0);
    }

    [Fact]
    public void Palette_matcher_is_case_and_diacritic_insensitive()
    {
        Assert.True(PaletteMatcher.Score("cafe", "Café") > 0);
        Assert.True(PaletteMatcher.Score("ПОИСК", "Поиск задач") > 0);
    }

    [Fact]
    public void Palette_matcher_ranks_best_first_and_keeps_order_for_empty_query()
    {
        var entries = new List<PaletteEntry>
        {
            Entry("a", "Boards"),
            Entry("b", "Go to: Boards"),
            Entry("c", "Settings"),
        };

        var ranked = PaletteMatcher.Rank(entries, "boards");

        Assert.Equal(2, ranked.Count);
        Assert.Equal("a", ranked[0].Id);
        Assert.Equal("b", ranked[1].Id);
        Assert.Equal(["a", "b", "c"], PaletteMatcher.Rank(entries, "   ").Select(entry => entry.Id));
    }

    // ---- palette view model ---------------------------------------------------------

    [Fact]
    public async Task Palette_lists_navigation_projects_boards_and_runs_the_selected_command()
    {
        var projectId = Guid.NewGuid();
        var otherProjectId = Guid.NewGuid();
        var boardId = Guid.NewGuid();
        var snapshot = Snapshot(projectId, "TSK", tasks: [], board: new TaskerBoardSummary(boardId, "Roadmap"));
        snapshot = snapshot with
        {
            Projects =
            [
                new TaskerProjectSummary(projectId, "Tasker", "v1"),
                new TaskerProjectSummary(otherProjectId, "Studio", "v1"),
            ],
        };
        var source = new FakeWorkspaceSource { Snapshot = snapshot };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source);
        await vm.RefreshNowAsync();

        vm.OpenPaletteCommand.Execute(null);
        Assert.True(vm.IsPaletteOpen);
        Assert.Equal("Commands", vm.PaletteHeader);
        Assert.NotEmpty(vm.PaletteEntries);
        Assert.Contains(vm.PaletteEntries, entry => entry.Title == "Go to: Boards");
        Assert.Contains(vm.PaletteEntries, entry => entry.Title == "Go to: Settings");
        Assert.Contains(vm.PaletteEntries, entry => entry.Title == "Open folder…");
        Assert.Contains(vm.PaletteEntries, entry => entry.Title == "Application settings…");
        Assert.Contains(vm.PaletteEntries, entry => entry.Title == "Project: Studio");
        Assert.Contains(vm.PaletteEntries, entry => entry.Title == "Board: Roadmap");
        Assert.Contains(vm.PaletteEntries, entry => entry.Title == "Switch theme: dark");
        Assert.Contains(vm.PaletteEntries, entry => entry.Title == "Interface language: Русский");
        Assert.Equal(0, vm.PaletteSelectedIndex);
        Assert.True(vm.PaletteEntries[0].IsSelected);

        var boards = vm.PaletteEntries.Single(entry => entry.Title == "Go to: Boards");
        vm.RunPaletteEntryCommand.Execute(boards);

        Assert.False(vm.IsPaletteOpen);
        Assert.Equal(AppSection.Boards, vm.SelectedSection);
    }

    [Fact]
    public async Task Palette_query_filters_commands_and_enter_runs_the_selected_row()
    {
        var projectId = Guid.NewGuid();
        var source = new FakeWorkspaceSource { Snapshot = Snapshot(projectId, "TSK", tasks: []) };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source);
        await vm.RefreshNowAsync();

        vm.OpenPaletteCommand.Execute(null);
        vm.PaletteQuery = "boards";

        Assert.Equal("Commands", vm.PaletteHeader);
        Assert.Equal("Go to: Boards", vm.PaletteEntries[0].Title);
        Assert.All(vm.PaletteEntries, entry => Assert.True(PaletteMatcher.Score("boards", PaletteMatcher.SearchText(entry)) > 0));

        vm.MovePaletteSelectionCommand.Execute(1);
        Assert.Equal(0, vm.PaletteSelectedIndex);
        vm.MovePaletteSelectionCommand.Execute(-1);
        Assert.Equal(0, vm.PaletteSelectedIndex);

        vm.RunSelectedPaletteEntryCommand.Execute(null);
        Assert.False(vm.IsPaletteOpen);
        Assert.Equal(AppSection.Boards, vm.SelectedSection);
    }

    [Fact]
    public async Task Palette_search_uses_project_task_search_and_opens_the_task_card()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var task = new TaskerTaskSummary(
            taskId,
            "Alpha bug fix",
            statusId,
            typeId,
            [new TaskerSeriesNumber(seriesId, 7)],
            new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero));
        var snapshot = Snapshot(
            projectId,
            "Project",
            tasks: [],
            series: [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
            status: statusId);
        var source = new FakeWorkspaceSource { Snapshot = snapshot };
        var search = new FakeTaskSearchSource
        {
            Handler = _ => Task.FromResult<IReadOnlyList<TaskerTaskSearchHit>?>(
            [
                new TaskerTaskSearchHit(task, 0.9, "TITLE", "PREFIX", "Alpha bug fix"),
            ]),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskSearchSource: search);
        await vm.RefreshNowAsync();

        vm.OpenPaletteCommand.Execute(null);
        vm.PaletteQuery = "alpha";

        await WaitUntilAsync(() => !vm.IsPaletteSearching && vm.PaletteEntries.Any(entry => entry.Id == "task:" + taskId));

        Assert.Equal("alpha", Assert.Single(search.Queries));
        Assert.Equal("Tasks", vm.PaletteHeader);
        var entry = vm.PaletteEntries.Single(candidate => candidate.Id == "task:" + taskId);
        Assert.Equal("Alpha bug fix", entry.Title);
        Assert.Equal("TSK-7", entry.Reference);
        Assert.Equal("Todo", entry.Detail);
        Assert.Equal("Alpha bug fix", entry.Snippet);

        vm.RunPaletteEntryCommand.Execute(entry);

        Assert.False(vm.IsPaletteOpen);
        Assert.Equal(AppSection.Tasks, vm.SelectedSection);
        Assert.Equal(taskId, vm.TaskCardTaskId);
    }

    [Fact]
    public async Task Palette_shows_description_reference_and_field_hits_from_broad_search()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var descriptionTaskId = Guid.NewGuid();
        var referenceTaskId = Guid.NewGuid();
        var fieldTaskId = Guid.NewGuid();
        var descriptionTask = new TaskerTaskSummary(
            descriptionTaskId, "Description title", statusId, typeId, [],
            new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero));
        var referenceTask = new TaskerTaskSummary(
            referenceTaskId, "Reference title", statusId, typeId, [new TaskerSeriesNumber(seriesId, 42)],
            new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero));
        var fieldTask = new TaskerTaskSummary(
            fieldTaskId, "Field title", statusId, typeId, [],
            new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero));
        var snapshot = Snapshot(
            projectId,
            "Project",
            tasks: [],
            series: [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
            status: statusId);
        var source = new FakeWorkspaceSource { Snapshot = snapshot };
        var search = new FakeTaskSearchSource
        {
            Handler = _ => Task.FromResult<IReadOnlyList<TaskerTaskSearchHit>?>(
            [
                new TaskerTaskSearchHit(descriptionTask, 0.9, "search", "contains", "needle in description"),
                new TaskerTaskSearchHit(referenceTask, 0.8, "search", "contains", null),
                new TaskerTaskSearchHit(fieldTask, 0.7, "search", "contains", null),
            ]),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskSearchSource: search);
        await vm.RefreshNowAsync();

        vm.OpenPaletteCommand.Execute(null);
        vm.PaletteQuery = "needle";
        await WaitUntilAsync(() => !vm.IsPaletteSearching &&
            vm.PaletteEntries.Any(entry => entry.Id == "task:" + fieldTaskId));

        Assert.Equal("needle in description",
            vm.PaletteEntries.Single(entry => entry.Id == "task:" + descriptionTaskId).Snippet);
        Assert.Equal("TSK-42",
            vm.PaletteEntries.Single(entry => entry.Id == "task:" + referenceTaskId).Reference);
        Assert.Equal("Field title",
            vm.PaletteEntries.Single(entry => entry.Id == "task:" + fieldTaskId).Title);
    }

    [Fact]
    public async Task Palette_search_debounces_rapid_input_and_discards_a_stale_response()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        var task = new TaskerTaskSummary(
            taskId, "Fast target", statusId, Guid.NewGuid(), [],
            new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero));
        var snapshot = Snapshot(projectId, "TSK", tasks: [task]);
        var source = new FakeWorkspaceSource { Snapshot = snapshot };
        var slow = new TaskCompletionSource<IReadOnlyList<TaskerTaskSearchHit>?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var search = new FakeTaskSearchSource
        {
            Handler = query => query == "slow"
                ? slow.Task
                : Task.FromResult<IReadOnlyList<TaskerTaskSearchHit>?>(
                    [new TaskerTaskSearchHit(task, 1.0, "search", "contains", null)]),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskSearchSource: search,
            taskSearchDebounce: TimeSpan.Zero);
        await vm.RefreshNowAsync();

        vm.OpenPaletteCommand.Execute(null);
        vm.PaletteQuery = "slow";
        await WaitUntilAsync(() => search.Queries.Count == 1);
        vm.PaletteQuery = "fast";
        await WaitUntilAsync(() => !vm.IsPaletteSearching &&
            vm.PaletteEntries.Any(entry => entry.Id == "task:" + taskId));

        slow.SetResult(
        [
            new TaskerTaskSearchHit(
                new TaskerTaskSummary(
                    targetId, "STALE", statusId, Guid.NewGuid(), [],
                    new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero)),
                1.0, "search", "contains", null),
        ]);
        await Task.Delay(50);
        Assert.DoesNotContain(vm.PaletteEntries, entry => entry.Title == "STALE");
        Assert.Contains(vm.PaletteEntries, entry => entry.Id == "task:" + taskId);
        Assert.Equal(["slow", "fast"], search.Queries);
    }

    [Fact]
    public async Task Palette_search_debounces_rapid_input_to_the_latest_query()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var task = new TaskerTaskSummary(
            taskId, "Only last", statusId, Guid.NewGuid(), [],
            new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero));
        var source = new FakeWorkspaceSource { Snapshot = Snapshot(projectId, "TSK", tasks: [task]) };
        var search = new FakeTaskSearchSource
        {
            Handler = _ => Task.FromResult<IReadOnlyList<TaskerTaskSearchHit>?>(
                [new TaskerTaskSearchHit(task, 1.0, "search", "contains", null)]),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskSearchSource: search,
            taskSearchDebounce: TimeSpan.FromMilliseconds(40));
        await vm.RefreshNowAsync();

        vm.OpenPaletteCommand.Execute(null);
        vm.PaletteQuery = "debounced";
        vm.PaletteQuery = "only-last";
        Assert.Empty(search.Queries);
        await WaitUntilAsync(() => search.Queries.LastOrDefault() == "only-last" && !vm.IsPaletteSearching &&
            vm.PaletteEntries.Any(entry => entry.Id == "task:" + taskId));
        Assert.Equal(["only-last"], search.Queries);
        Assert.Contains(vm.PaletteEntries, entry => entry.Id == "task:" + taskId);
        await vm.DisposeAsync();
    }

    [Fact]
    public async Task Palette_falls_back_to_loaded_rows_when_task_search_is_unavailable()
    {
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var task = TaskSummary(taskId, "Alpha bug fix") with
        {
            SeriesNumbers = [new TaskerSeriesNumber(seriesId, 9)],
        };
        var snapshot = Snapshot(
            projectId,
            "TSK",
            tasks: [task],
            series: [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")]);
        var source = new FakeWorkspaceSource { Snapshot = snapshot };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source);
        await vm.RefreshNowAsync();

        vm.OpenPaletteCommand.Execute(null);
        vm.PaletteQuery = "alpha";

        Assert.False(vm.IsPaletteSearching);
        Assert.False(vm.IsPaletteSearchFailed);
        var entry = Assert.Single(vm.PaletteEntries, candidate => candidate.Id == "task:" + taskId);
        Assert.Equal("Alpha bug fix", entry.Title);
        Assert.Equal("TSK-9", entry.Reference);

        vm.RunPaletteEntryCommand.Execute(entry);
        Assert.Equal(taskId, vm.TaskCardTaskId);
    }

    [Fact]
    public async Task Palette_search_failure_keeps_local_rows_and_shows_the_failed_hint()
    {
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var source = new FakeWorkspaceSource { Snapshot = Snapshot(projectId, "TSK", tasks: [TaskSummary(taskId, "Alpha bug fix")]) };
        var search = new FakeTaskSearchSource
        {
            Handler = _ => throw new InvalidOperationException("search backend down"),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskSearchSource: search);
        await vm.RefreshNowAsync();

        vm.OpenPaletteCommand.Execute(null);
        vm.PaletteQuery = "alpha";

        await WaitUntilAsync(() => !vm.IsPaletteSearching &&
            vm.PaletteEntries.Any(entry => entry.Id == "task:" + taskId));
        Assert.True(vm.IsPaletteSearchFailed);
        Assert.Equal("Task search failed", vm.PaletteHint);
        Assert.Contains(vm.PaletteEntries, entry => entry.Id == "task:" + taskId);
    }

    [Fact]
    public async Task Palette_without_a_workspace_offers_open_folder_and_app_settings()
    {
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US");

        vm.OpenPaletteCommand.Execute(null);

        Assert.Contains(vm.PaletteEntries, entry => entry.Id == "open-folder");
        Assert.Contains(vm.PaletteEntries, entry => entry.Id == "app-settings");
        Assert.Contains(vm.PaletteEntries, entry => entry.Id == "go:Tasks");
        Assert.DoesNotContain(vm.PaletteEntries, entry => entry.Id == "create-task");
        Assert.NotEqual(-1, vm.PaletteSelectedIndex);
        vm.ClosePaletteCommand.Execute(null);
        Assert.False(vm.IsPaletteOpen);
        Assert.True(vm.HasPaletteEntries);
    }

    // ---- folder picker / open folder -------------------------------------------------

    [Fact]
    public async Task Open_folder_registers_the_picked_folder_and_switches_to_its_workspace()
    {
        var projectId = Guid.NewGuid();
        var picked = Path.Combine(_directory, "Picked Workspace");
        Directory.CreateDirectory(picked);
        var initial = Snapshot(projectId, "TSK", tasks: []);
        var workspaceName = Path.GetFileName(picked);
        var reopened = initial with
        {
            WorkspaceKey = workspaceName,
            WorkspacePath = picked,
        };
        var source = new FakeWorkspaceSource
        {
            Snapshot = initial,
            OnRefresh = preferred => string.Equals(preferred, picked, StringComparison.OrdinalIgnoreCase) ? reopened : initial,
        };
        var picker = new FakeFolderPicker { Result = picked };
        var registrar = new FakeRegistrar();
        var platform = new PlatformServices(new FakeTray(), picker, new FakeAutostart(), new FakeNotifications());
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            platform: platform,
            workspaceRegistrar: registrar);
        await vm.RefreshNowAsync();

        await vm.OpenFolderCommand.ExecuteAsync(null);

        Assert.Equal(1, picker.Calls);
        Assert.Equal("Open folder…", picker.LastTitle);
        Assert.Equal(picked, Assert.Single(registrar.Paths));
        Assert.Equal(picked, source.RequestedPaths[^1]);
        Assert.Equal(workspaceName, vm.WorkspaceTabTitle);
        Assert.Equal(string.Empty, vm.WorkspaceOpenMessage);
    }

    [Fact]
    public async Task Open_folder_cancel_does_nothing()
    {
        var source = new FakeWorkspaceSource { Snapshot = Snapshot(Guid.NewGuid(), "TSK", tasks: []) };
        var picker = new FakeFolderPicker { Result = null };
        var registrar = new FakeRegistrar();
        var platform = new PlatformServices(new FakeTray(), picker, new FakeAutostart(), new FakeNotifications());
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            platform: platform,
            workspaceRegistrar: registrar);
        await vm.RefreshNowAsync();
        var callsBefore = source.RefreshCalls;

        await vm.OpenFolderCommand.ExecuteAsync(null);

        Assert.Equal(1, picker.Calls);
        Assert.Empty(registrar.Paths);
        Assert.Equal(callsBefore, source.RefreshCalls);
        Assert.False(vm.HasWorkspaceOpenMessage);
    }

    [Fact]
    public async Task Open_folder_reports_a_missing_folder_and_registrar_failures()
    {
        var missing = Path.Combine(_directory, "does-not-exist");
        var source = new FakeWorkspaceSource { Snapshot = Snapshot(Guid.NewGuid(), "TSK", tasks: []) };
        var picker = new FakeFolderPicker { Result = missing };
        var registrar = new FakeRegistrar();
        var platform = new PlatformServices(new FakeTray(), picker, new FakeAutostart(), new FakeNotifications());
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            platform: platform,
            workspaceRegistrar: registrar);

        await vm.OpenFolderCommand.ExecuteAsync(null);
        Assert.Contains("the folder was not found", vm.WorkspaceOpenMessage);
        Assert.Empty(registrar.Paths);

        var existing = Path.Combine(_directory, "Existing");
        Directory.CreateDirectory(existing);
        picker.Result = existing;
        registrar.Fail = new IOException("settings.json is locked");
        await vm.OpenFolderCommand.ExecuteAsync(null);
        Assert.Contains("settings.json is locked", vm.WorkspaceOpenMessage);
        Assert.False(string.IsNullOrEmpty(vm.WorkspaceOpenMessage));
    }

    [Fact]
    public async Task Open_folder_without_picker_support_shows_a_graceful_message()
    {
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US");

        await vm.OpenFolderCommand.ExecuteAsync(null);

        Assert.Equal("Folder selection is not available in this environment.", vm.WorkspaceOpenMessage);
    }

    [Fact]
    public async Task Workspace_registrar_adds_the_folder_to_the_daemon_settings_file()
    {
        var dataDirectory = Path.Combine(_directory, "tasker-home");
        var workspace = Path.Combine(_directory, "My Project");
        Directory.CreateDirectory(workspace);
        var registrar = new TaskerWorkspaceRegistrar(dataDirectory);

        var added = await registrar.RegisterAsync(workspace);
        var again = await registrar.RegisterAsync(workspace);

        Assert.True(added);
        Assert.False(again);
        var settingsPath = Path.Combine(dataDirectory, "settings.json");
        Assert.True(File.Exists(settingsPath));
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(settingsPath));
        var workspaces = document.RootElement.GetProperty("mcp").GetProperty("workspaces");
        Assert.Contains(workspaces.EnumerateArray(), entry =>
            string.Equals(entry.GetProperty("path").GetString(), Path.GetFullPath(workspace), StringComparison.OrdinalIgnoreCase));
    }

    // ---- autostart --------------------------------------------------------------------

    [Fact]
    public async Task Linux_autostart_writes_and_removes_the_xdg_desktop_entry()
    {
        var config = Path.Combine(_directory, "xdg-config");
        const string command = "\"/opt/Tasker Desktop/Tasker.Desktop\"";
        var service = new LinuxAutostartService(command, config);

        Assert.True(service.IsSupported);
        Assert.False(await service.IsEnabledAsync());

        await service.SetEnabledAsync(true);

        Assert.True(await service.IsEnabledAsync());
        Assert.True(File.Exists(service.FilePath));
        var content = await File.ReadAllTextAsync(service.FilePath);
        Assert.Contains("[Desktop Entry]", content);
        Assert.Contains("Type=Application", content);
        Assert.Contains("Name=Tasker", content);
        Assert.Contains("Exec=" + command, content);
        Assert.Contains("X-GNOME-Autostart-enabled=true", content);

        await service.SetEnabledAsync(false);
        Assert.False(await service.IsEnabledAsync());
        Assert.False(File.Exists(service.FilePath));

        // Disabling an already missing entry is a no-op.
        await service.SetEnabledAsync(false);
    }

    [Fact]
    public void Autostart_command_line_quotes_paths()
    {
        Assert.Equal("\"C:\\Program Files\\Tasker\\Tasker.Desktop.exe\"", AutostartCommandLine.Quote(@"C:\Program Files\Tasker\Tasker.Desktop.exe"));
        Assert.Equal(@"Software\Microsoft\Windows\CurrentVersion\Run", WindowsAutostartService.RunKeyPath);
        Assert.Equal("Tasker", WindowsAutostartService.ValueName);
        Assert.False(string.IsNullOrWhiteSpace(AutostartCommandLine.ForCurrentProcess()));
    }

    [Fact]
    public async Task Autostart_setting_is_read_on_initialize_and_written_through_the_platform_service()
    {
        var autostart = new FakeAutostart { Enabled = true };
        var platform = new PlatformServices(new FakeTray(), new FakeFolderPicker(), autostart, new FakeNotifications());
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            platform: platform);

        Assert.False(vm.AutostartEnabled);
        await vm.InitializePlatformAsync();

        Assert.True(vm.CanChangeAutostart);
        Assert.True(vm.AutostartEnabled);
        Assert.Equal("Starts for the current user: Windows registry Run key, Linux ~/.config/autostart.", vm.AppSettingsAutostartHint);

        vm.AutostartEnabled = false;
        await WaitUntilAsync(() => !autostart.Enabled && !vm.IsAutostartMessageError);
        Assert.False(autostart.Enabled);
        Assert.False(vm.AutostartEnabled);

        autostart.FailSet = new InvalidOperationException("registry denied");
        vm.AutostartEnabled = true;
        await WaitUntilAsync(() => vm.HasAutostartMessage && vm.CanChangeAutostart);
        Assert.True(vm.IsAutostartMessageError);
        Assert.Contains("registry denied", vm.AutostartMessage);
        Assert.False(vm.AutostartEnabled);
    }

    [Fact]
    public async Task Unsupported_autostart_disables_the_checkbox_and_shows_the_unavailable_hint()
    {
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US");

        await vm.InitializePlatformAsync();

        Assert.False(vm.CanChangeAutostart);
        Assert.Equal("Autostart is not available on this platform.", vm.AppSettingsAutostartHint);
        Assert.False(vm.AutostartEnabled);
    }

    // ---- tray and notifications ------------------------------------------------------

    [Fact]
    public async Task Tray_initialization_uses_localized_labels_and_raises_window_requests()
    {
        var tray = new FakeTray();
        var platform = new PlatformServices(tray, new FakeFolderPicker(), new FakeAutostart(), new FakeNotifications());
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            platform: platform);
        var shown = 0;
        var hidden = 0;
        var exited = 0;
        vm.ShowWindowRequested += () => shown++;
        vm.HideWindowRequested += () => hidden++;
        vm.ExitRequested += () => exited++;

        await vm.InitializePlatformAsync();

        Assert.True(vm.IsTrayInitialized);
        Assert.Equal("Tasker", tray.Labels!.Tooltip);
        Assert.Equal("Show Tasker", tray.Labels.Show);
        Assert.Equal("Hide window", tray.Labels.Hide);
        Assert.Equal("Quit", tray.Labels.Quit);
        Assert.Equal("The tray icon is active: show, hide the window or quit from its menu.", vm.TrayStatusText);

        tray.Actions!.Show();
        tray.Actions.Hide();
        tray.Actions.Exit();
        Assert.Equal(1, shown);
        Assert.Equal(1, hidden);
        Assert.Equal(1, exited);
    }

    [Fact]
    public async Task Unsupported_tray_reports_that_it_is_unavailable()
    {
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US");

        await vm.InitializePlatformAsync();

        Assert.False(vm.IsTrayInitialized);
        Assert.Equal("The system tray is not available in this environment.", vm.TrayStatusText);
    }

    [Fact]
    public async Task App_settings_dialog_opens_and_closes_and_notifications_setting_persists()
    {
        var store = NewStore();
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            store,
            systemCulture: "en-US");

        vm.OpenAppSettingsCommand.Execute(null);
        Assert.True(vm.IsAppSettingsOpen);
        Assert.Equal("Application settings", vm.AppSettingsTitle);
        Assert.True(vm.NotificationsEnabled);

        vm.NotificationsEnabled = false;
        Assert.False(store.Load().NotificationsEnabled);

        var reloaded = new MainWindowViewModel(store.Load(), store, systemCulture: "en-US");
        Assert.False(reloaded.NotificationsEnabled);

        vm.CloseAppSettingsCommand.Execute(null);
        Assert.False(vm.IsAppSettingsOpen);
    }

    [Fact]
    public async Task Notifications_are_shown_for_background_changes_by_another_author_only()
    {
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var task = TaskSummary(taskId, "Alpha bug fix");
        var snapshot = Snapshot(projectId, "TSK", tasks: [task]);
        var live = new FakeLiveSource();
        var source = new FakeWorkspaceSource { Snapshot = snapshot };
        var notifications = new FakeNotifications { IsSupported = true, Result = true };
        var platform = new PlatformServices(new FakeTray(), new FakeFolderPicker(), new FakeAutostart(), notifications);
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            liveSource: live,
            platform: platform,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => live.WatchCalls == 1);
            live.Channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);

            var change = new TaskerWorkspaceChange("task", projectId, taskId, new TaskerChangeAuthor("agent", "Alice"));
            live.Channel.Writer.TryWrite(TaskerLiveEvent.ForChange(change));
            await Task.Delay(150);
            Assert.Empty(notifications.Calls);

            vm.SetWindowActive(false);
            live.Channel.Writer.TryWrite(TaskerLiveEvent.ForChange(change));
            await WaitUntilAsync(() => notifications.Calls.Count == 1);
            Assert.Equal("Alpha bug fix", notifications.Calls[0].Title);
            Assert.Equal("By Alice", notifications.Calls[0].Body);
            Assert.Equal("Alpha bug fix", vm.LastNotificationTitle);

            vm.NotificationsEnabled = false;
            live.Channel.Writer.TryWrite(TaskerLiveEvent.ForChange(change));
            await Task.Delay(150);
            Assert.Single(notifications.Calls);
            Assert.False(vm.HasToastMessage);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Unsupported_os_notifications_fall_back_to_the_in_app_toast()
    {
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = Snapshot(projectId, "TSK", tasks: [TaskSummary(taskId, "Alpha bug fix")]);
        var live = new FakeLiveSource();
        var source = new FakeWorkspaceSource { Snapshot = snapshot };
        var notifications = new FakeNotifications { IsSupported = false, Result = false };
        var platform = new PlatformServices(new FakeTray(), new FakeFolderPicker(), new FakeAutostart(), notifications);
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            liveSource: live,
            platform: platform,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => live.WatchCalls == 1);
            live.Channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            vm.SetWindowActive(false);

            live.Channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, taskId, new TaskerChangeAuthor("agent", "Alice"))));

            await WaitUntilAsync(() => vm.HasToastMessage);
            Assert.Empty(notifications.Calls);
            Assert.Contains("Alpha bug fix", vm.ToastMessage);
            Assert.Contains("By Alice", vm.ToastMessage);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    // ---- headless UI -----------------------------------------------------------------

    [AvaloniaFact]
    public async Task CtrlK_opens_the_palette_focuses_search_and_keyboard_navigation_runs_commands()
    {
        var projectId = Guid.NewGuid();
        var source = new FakeWorkspaceSource { Snapshot = Snapshot(projectId, "TSK", tasks: []) };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source);
        await vm.RefreshNowAsync();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, "k");
            Dispatcher.UIThread.RunJobs();
            await WaitUntilAsync(() =>
            {
                Dispatcher.UIThread.RunJobs();
                return vm.IsPaletteOpen && window.FindControl<TextBox>("PaletteSearchBox")!.IsFocused;
            });

            var overlay = window.FindControl<Border>("PaletteOverlay")!;
            var search = window.FindControl<TextBox>("PaletteSearchBox")!;
            Assert.True(overlay.IsVisible);
            Assert.True(search.IsFocused);
            Assert.NotEmpty(vm.PaletteEntries);

            var before = vm.PaletteSelectedIndex;
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.PaletteSelectedIndex > before);

            vm.PaletteQuery = "boards";
            Dispatcher.UIThread.RunJobs();
            var rows = window.FindControl<ItemsControl>("PaletteItems")!;
            var buttons = rows.GetVisualDescendants().OfType<Button>().ToArray();
            Assert.NotEmpty(buttons);
            Assert.Equal("Go to: Boards", Avalonia.Automation.AutomationProperties.GetName(buttons[0]));
            Assert.Same(vm.PaletteEntries[0], buttons[0].CommandParameter);

            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsPaletteOpen);
            Assert.Equal(AppSection.Boards, vm.SelectedSection);
            Assert.False(overlay.IsVisible);

            window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, "k");
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsPaletteOpen);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsPaletteOpen);

            // Clicking a row is wired through the same VM command.
            vm.OpenPaletteCommand.Execute(null);
            vm.PaletteQuery = "boards";
            Dispatcher.UIThread.RunJobs();
            buttons = rows.GetVisualDescendants().OfType<Button>().ToArray();
            Assert.NotNull(buttons[0].Command);
            buttons[0].Command!.Execute(buttons[0].CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsPaletteOpen);
            Assert.Equal(AppSection.Boards, vm.SelectedSection);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task App_settings_overlay_binds_autostart_and_notifications_checkboxes()
    {
        var autostart = new FakeAutostart { Enabled = true };
        var platform = new PlatformServices(new FakeTray(), new FakeFolderPicker(), autostart, new FakeNotifications());
        var store = NewStore();
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            store,
            systemCulture: "en-US",
            platform: platform);
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            vm.OpenAppSettingsCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            var overlay = window.FindControl<Border>("AppSettingsOverlay")!;
            var autostartBox = window.FindControl<CheckBox>("AutostartCheckBox")!;
            var notificationsBox = window.FindControl<CheckBox>("NotificationsCheckBox")!;
            var trayStatus = window.FindControl<TextBlock>("TrayStatusTextBlock")!;

            Assert.True(overlay.IsVisible);
            await WaitUntilAsync(() =>
            {
                Dispatcher.UIThread.RunJobs();
                return autostartBox.IsChecked == true && autostartBox.IsEnabled;
            });
            Assert.True(notificationsBox.IsChecked);
            Assert.Contains("tray icon is active", trayStatus.Text);

            notificationsBox.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.NotificationsEnabled);
            Assert.False(store.Load().NotificationsEnabled);

            window.FindControl<Button>("CloseAppSettingsButton")!.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(overlay.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Open_folder_button_is_bound_and_in_app_toast_overlay_is_visible_when_message_exists()
    {
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            systemCulture: "en-US");
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var button = window.FindControl<Button>("OpenFolderButton")!;
            Assert.NotNull(button.Command);
            Assert.Same(vm.OpenFolderCommand, button.Command);

            var message = window.FindControl<TextBlock>("WorkspaceOpenMessageText")!;
            button.Command!.Execute(null);
            await WaitUntilAsync(() =>
            {
                Dispatcher.UIThread.RunJobs();
                return message.IsVisible;
            });
            Assert.True(message.IsVisible);
            Assert.Equal("Folder selection is not available in this environment.", message.Text);
        }
        finally
        {
            window.Close();
        }
    }

    // ---- helpers ---------------------------------------------------------------------

    private static PaletteEntry Entry(string id, string title) => new()
    {
        Id = id,
        Title = title,
    };

    private static TaskerTaskSummary TaskSummary(Guid taskId, string title)
    {
        return new TaskerTaskSummary(
            taskId,
            title,
            Guid.NewGuid(),
            Guid.NewGuid(),
            [new TaskerSeriesNumber(Guid.NewGuid(), 9)],
            new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero));
    }

    private static TaskerWorkspaceSnapshot Snapshot(
        Guid projectId,
        string seriesPrefix,
        TaskerTaskSummary[] tasks,
        TaskerBoardSummary? board = null,
        IReadOnlyList<TaskerSeriesSummary>? series = null,
        Guid? status = null)
    {
        var statusId = status ?? (tasks.Length > 0 ? tasks[0].StatusId : Guid.NewGuid());
        var boards = board is null ? [] : new[] { board };
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            series ?? [],
            tasks);
        return new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(
                projectId,
                "Tasker",
                "v1",
                new TaskerProjectStats(tasks.Length, boards.Length, 1, 1, 1, series?.Count ?? 0, 6),
                boards),
            null,
            taskList);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15);
        }

        Assert.True(condition(), "The condition was not met in time");
    }

    private sealed class FakeWorkspaceSource : ITaskerWorkspaceSource
    {
        public TaskerWorkspaceSnapshot Snapshot { get; set; } = TaskerWorkspaceSnapshot.Stopped();

        public Func<string?, TaskerWorkspaceSnapshot>? OnRefresh { get; set; }

        public List<string?> RequestedPaths { get; } = [];

        public int RefreshCalls => RequestedPaths.Count;

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default)
        {
            RequestedPaths.Add(preferredWorkspacePath);
            return Task.FromResult(OnRefresh?.Invoke(preferredWorkspacePath) ?? Snapshot);
        }
    }

    private sealed class FakeLiveSource : ITaskerLiveSource
    {
        public Channel<TaskerLiveEvent> Channel { get; } = System.Threading.Channels.Channel.CreateUnbounded<TaskerLiveEvent>();

        public int WatchCalls;

        public async IAsyncEnumerable<TaskerLiveEvent> WatchAsync(
            string workspaceKey,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref WatchCalls);
            await foreach (var liveEvent in Channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return liveEvent;
            }
        }
    }

    private sealed class FakeTaskSearchSource : ITaskerTaskSearchSource
    {
        public Func<string, Task<IReadOnlyList<TaskerTaskSearchHit>?>>? Handler { get; set; }

        public List<string> Queries { get; } = [];

        public Task<IReadOnlyList<TaskerTaskSearchHit>?> SearchTasksAsync(
            string workspaceKey,
            Guid projectId,
            string query,
            int limit,
            CancellationToken cancellationToken = default)
        {
            Queries.Add(query);
            return Handler is null
                ? Task.FromResult<IReadOnlyList<TaskerTaskSearchHit>?>(null)
                : Handler(query);
        }
    }

    private sealed class FakeTray : ITrayService
    {
        public bool IsSupported { get; set; } = true;

        public bool IsInitialized { get; private set; }

        public TrayMenuActions? Actions { get; private set; }

        public TrayMenuLabels? Labels { get; private set; }

        public ValueTask InitializeAsync(TrayMenuActions actions, TrayMenuLabels labels)
        {
            Actions = actions;
            Labels = labels;
            IsInitialized = true;
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeFolderPicker : IFolderPickerService
    {
        public bool IsSupported { get; set; } = true;

        public string? Result { get; set; }

        public string? LastTitle { get; private set; }

        public int Calls { get; private set; }

        public ValueTask<string?> PickFolderAsync(object? owner = null, string? title = null)
        {
            Calls++;
            LastTitle = title;
            return ValueTask.FromResult(Result);
        }
    }

    private sealed class FakeAutostart : IAutostartService
    {
        public bool IsSupported { get; set; } = true;

        public bool Enabled { get; set; }

        public Exception? FailSet { get; set; }

        public ValueTask<bool> IsEnabledAsync(CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult(Enabled);
        }

        public ValueTask SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
        {
            if (FailSet is not null)
            {
                throw FailSet;
            }

            Enabled = enabled;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeNotifications : INotificationService
    {
        public bool IsSupported { get; set; } = true;

        public bool Result { get; set; } = true;

        public List<(string Title, string Body, Action? OnClick)> Calls { get; } = [];

        public ValueTask<bool> ShowAsync(
            string title,
            string body,
            Action? onClick = null,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((title, body, onClick));
            return ValueTask.FromResult(Result);
        }
    }

    private sealed class FakeRegistrar : IWorkspaceRegistrar
    {
        public List<string> Paths { get; } = [];

        public Exception? Fail { get; set; }

        public ValueTask<bool> RegisterAsync(string path, CancellationToken cancellationToken = default)
        {
            if (Fail is not null)
            {
                throw Fail;
            }

            Paths.Add(path);
            return ValueTask.FromResult(true);
        }
    }
}
