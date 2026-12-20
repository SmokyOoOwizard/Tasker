using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using System.Threading.Channels;

namespace Tasker.Desktop.Tests;

public sealed partial class MainWindowViewModelTests
{
    private static TaskerTaskSummary ServerTask(Guid id, string title, Guid statusId, Guid typeId) =>
        new(
            id,
            title,
            statusId,
            typeId,
            [],
            new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));

    private static TaskerWorkspaceSnapshot ServerQuerySnapshot(
        Guid projectId,
        IReadOnlyList<TaskerStatusSummary> statuses,
        params TaskerTaskSummary[] tasks)
    {
        var statusSet = new TaskerStatusSetSummary(Guid.NewGuid(), "Default", statuses.Select(status => status.Id).ToArray());
        var taskList = new TaskerTaskListData(statuses, [statusSet], [], tasks);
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
                new TaskerProjectStats(tasks.Length, 0, statuses.Count, 1, 1, 0, 6),
                []),
            null,
            taskList);
    }

    private (DelegateWorkspaceSource Workspace, TaskListQueryTestSource QuerySource, MainWindowViewModel Vm) CreateServerQueryVm(
        TaskerWorkspaceSnapshot snapshot,
        TimeSpan? taskQueryDebounce = null)
    {
        var workspace = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot));
        var querySource = new TaskListQueryTestSource();
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: workspace,
            taskDetailSource: querySource,
            taskSearchDebounce: TimeSpan.Zero,
            taskQueryDebounce: taskQueryDebounce);
        return (workspace, querySource, vm);
    }

    [Fact]
    public async Task Server_task_list_controls_send_filters_search_sort_and_task_query()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var reviewId = Guid.NewGuid();
        var bugTypeId = Guid.NewGuid();
        var featureTypeId = Guid.NewGuid();
        var baselineId = Guid.NewGuid();
        var zetaId = Guid.NewGuid();
        var alphaId = Guid.NewGuid();
        var statuses = new[]
        {
            new TaskerStatusSummary(todoId, "Todo", "#2684FF", ""),
            new TaskerStatusSummary(reviewId, "Review", "#E0A23B", ""),
        };
        var snapshot = ServerQuerySnapshot(
            projectId,
            statuses,
            ServerTask(baselineId, "Baseline task", todoId, bugTypeId));
        var (_, source, vm) = CreateServerQueryVm(snapshot);
        var statusSetId = snapshot.TaskList!.StatusSets[0].Id;
        source.Vocabulary = new TaskerTaskVocabulary(
            [
                new TaskerTaskTypeSummary(bugTypeId, "Bug", statusSetId, []),
                new TaskerTaskTypeSummary(featureTypeId, "Feature", statusSetId, []),
            ],
            [],
            []);
        source.OnFirstPage = (_, _, _, _, _) => Task.FromResult<TaskerTaskListData?>(
            new TaskerTaskListData(
                statuses,
                snapshot.TaskList!.StatusSets,
                [],
                [
                    ServerTask(zetaId, "Zeta server", reviewId, featureTypeId),
                    ServerTask(alphaId, "Alpha server", todoId, bugTypeId),
                ],
                3));
        try
        {
            await vm.RefreshNowAsync();
            Assert.Empty(source.FirstPageRequests);
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));

            vm.TaskListSearchQuery = "needle";
            await WaitUntilAsync(() => source.FirstPageRequests.Count >= 1);
            var request = source.FirstPageRequests[^1].Query;
            Assert.Equal("needle", request.Search);
            Assert.Null(request.StatusIds);
            Assert.Null(request.TypeIds);
            Assert.Null(request.FieldFilters);
            Assert.Null(request.Sort);
            Assert.Null(request.Query);
            Assert.Equal(2, vm.TaskListLoadedCount);
            Assert.Equal(3, vm.TaskListTotalCount);
            Assert.Equal("Loaded 2 of 3", vm.TaskListPaginationText);
            Assert.Equal("Found 3", vm.TaskListFoundText);
            Assert.True(vm.HasMoreTaskListTasks);
            Assert.Equal(
                ["Zeta server", "Alpha server"],
                vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));

            vm.SetTaskListSortCommand.Execute(
                vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
            await WaitUntilAsync(() => source.FirstPageRequests.Count >= 2);
            Assert.Equal("title", source.FirstPageRequests[^1].Query.Sort);

            vm.SetTaskListStatusFilterCommand.Execute(
                vm.TaskListStatusFilterOptions.Single(option => option.Id == todoId));
            await WaitUntilAsync(() => source.FirstPageRequests.Count >= 3);
            Assert.Equal([todoId], source.FirstPageRequests[^1].Query.StatusIds);
            Assert.Equal("title", source.FirstPageRequests[^1].Query.Sort);

            vm.SetTaskListTypeFilterCommand.Execute(
                vm.TaskListTypeFilterOptions.Single(option => option.Id == bugTypeId));
            await WaitUntilAsync(() => source.FirstPageRequests.Count >= 4);
            Assert.Equal([bugTypeId], source.FirstPageRequests[^1].Query.TypeIds);
            Assert.Equal("needle", source.FirstPageRequests[^1].Query.Search);

            var queryText = ".Status == \"Todo\" | sort -.Updated";
            source.OnAnalyze = (_, _, _, _, _) => Task.FromResult<TaskerTaskQueryAnalysis?>(
                new TaskerTaskQueryAnalysis(true, true, [], []));
            vm.TaskListQueryText = queryText;
            await vm.ApplyTaskListQueryCommand.ExecuteAsync(null);

            var analyze = Assert.Single(source.AnalyzeRequests);
            Assert.Equal(queryText, analyze.Text);
            Assert.Equal(queryText.Length, analyze.Cursor);
            var query = source.FirstPageRequests[^1].Query;
            Assert.Equal(queryText, query.Query);
            Assert.Null(query.Sort);
            Assert.Equal("needle", query.Search);
            Assert.Equal([todoId], query.StatusIds);
            Assert.Equal([bugTypeId], query.TypeIds);
            Assert.True(vm.HasTaskListQuerySort);
            Assert.False(vm.CanChangeTaskListSort);
            Assert.True(vm.HasAppliedTaskListTaskQuery);
            Assert.False(vm.HasTaskListQueryError);
            Assert.Equal(
                ["Zeta server", "Alpha server"],
                vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));

            var saved = NewStore().Load().TaskListStates![projectId.ToString("D")];
            Assert.Equal(queryText, saved.TaskQuery);
            Assert.Equal("needle", saved.SearchQuery);
            Assert.Equal(TaskListSortMode.Title, saved.SortMode);
            Assert.Equal(todoId, saved.StatusFilterId);
            Assert.Equal(bugTypeId, saved.TypeFilterId);

            await vm.ClearTaskListQueryCommand.ExecuteAsync(null);
            Assert.Equal(string.Empty, vm.TaskListQueryText);
            Assert.False(vm.HasTaskListQuerySort);
            Assert.True(vm.CanChangeTaskListSort);
            Assert.Equal(string.Empty, vm.TaskListQueryError);
            var cleared = source.FirstPageRequests[^1].Query;
            Assert.Null(cleared.Query);
            Assert.Equal("title", cleared.Sort);
            Assert.Equal("needle", cleared.Search);

            vm.SetTaskListSortCommand.Execute(
                vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Default));
            vm.SetTaskListStatusFilterCommand.Execute(
                vm.TaskListStatusFilterOptions.Single(option => option.Id is null));
            vm.SetTaskListTypeFilterCommand.Execute(
                vm.TaskListTypeFilterOptions.Single(option => option.Id is null));
            vm.ClearTaskSearchCommand.Execute(null);
            await WaitUntilAsync(() => !vm.HasActiveTaskListControls);
            Assert.Equal(
                ["Baseline task"],
                vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));
            Assert.Equal(1, vm.TaskListLoadedCount);
            Assert.Equal("Found 1", vm.TaskListFoundText);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_task_query_parse_error_keeps_last_valid_result_and_draft()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var baselineId = Guid.NewGuid();
        var filteredId = Guid.NewGuid();
        var statuses = new[] { new TaskerStatusSummary(todoId, "Todo", "#2684FF", "") };
        var snapshot = ServerQuerySnapshot(
            projectId,
            statuses,
            ServerTask(baselineId, "Baseline task", todoId, typeId));
        var (_, source, vm) = CreateServerQueryVm(snapshot);
        var validQuery = ".Status == \"Todo\"";
        source.OnAnalyze = (_, _, text, _, _) =>
            Task.FromResult<TaskerTaskQueryAnalysis?>(
                text == validQuery
                    ? new TaskerTaskQueryAnalysis(true, false, [], [])
                    : new TaskerTaskQueryAnalysis(
                        false,
                        false,
                        [
                            new TaskerTaskQueryError(
                                "query.expectedValue",
                                "Expected a value",
                                [],
                                10,
                                10),
                        ],
                        []));
        source.OnFirstPage = (_, _, _, _, _) => Task.FromResult<TaskerTaskListData?>(
            new TaskerTaskListData(
                statuses,
                snapshot.TaskList!.StatusSets,
                [],
                [ServerTask(filteredId, "Filtered by query", todoId, typeId)],
                1));
        try
        {
            await vm.RefreshNowAsync();
            vm.TaskListQueryText = validQuery;
            await vm.ApplyTaskListQueryCommand.ExecuteAsync(null);
            var requestsAfterValid = source.FirstPageRequests.Count;
            Assert.Equal(1, requestsAfterValid);
            Assert.Contains(vm.TaskListRows, row => row.IsTask && row.Title == "Filtered by query");

            const string invalid = ".Status ==";
            vm.TaskListQueryText = invalid;
            await vm.ApplyTaskListQueryCommand.ExecuteAsync(null);

            Assert.Equal(invalid, vm.TaskListQueryText);
            Assert.True(vm.HasTaskListQueryError);
            Assert.Contains("Query not applied: Expected a value [10–10]", vm.TaskListQueryError);
            Assert.Equal(requestsAfterValid, source.FirstPageRequests.Count);
            Assert.True(vm.HasAppliedTaskListTaskQuery);
            Assert.Contains(vm.TaskListRows, row => row.IsTask && row.Title == "Filtered by query");
            Assert.DoesNotContain(vm.TaskListRows, row => row.IsTask && row.Title == "Baseline task");
            Assert.True(vm.HasTaskListQueryDraft);
            var saved = NewStore().Load().TaskListStates![projectId.ToString("D")];
            Assert.Equal(invalid, saved.TaskQuery);

            await vm.ClearTaskListQueryCommand.ExecuteAsync(null);
            Assert.Equal(string.Empty, vm.TaskListQueryText);
            Assert.False(vm.HasTaskListQueryError);
            Assert.False(vm.HasAppliedTaskListTaskQuery);
            Assert.Equal(requestsAfterValid, source.FirstPageRequests.Count);
            Assert.False(vm.HasActiveTaskListControls);
            Assert.Contains(vm.TaskListRows, row => row.IsTask && row.Title == "Baseline task");
            Assert.DoesNotContain(vm.TaskListRows, row => row.IsTask && row.Title == "Filtered by query");
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_field_filter_add_error_and_remove_use_chips_and_persist()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var baselineId = Guid.NewGuid();
        var statuses = new[] { new TaskerStatusSummary(todoId, "Todo", "#2684FF", "") };
        var snapshot = ServerQuerySnapshot(
            projectId,
            statuses,
            ServerTask(baselineId, "Baseline task", todoId, typeId));
        var (_, source, vm) = CreateServerQueryVm(snapshot);
        var estimateId = Guid.NewGuid();
        var levelId = Guid.NewGuid();
        source.Vocabulary = new TaskerTaskVocabulary(
            [new TaskerTaskTypeSummary(typeId, "Bug", snapshot.TaskList!.StatusSets[0].Id, [])],
            [
                new TaskerFieldDefinition(estimateId, "Estimate", "int", false, null),
                new TaskerFieldDefinition(levelId, "Level", "enum", false, null),
            ],
            []);
        source.OnFirstPage = (_, _, query, _, _) =>
        {
            if (query.FieldFilters is { Count: > 0 })
            {
                throw new TaskerApiException("Field filter value is invalid");
            }

            return Task.FromResult<TaskerTaskListData?>(
                new TaskerTaskListData(
                    statuses,
                    snapshot.TaskList!.StatusSets,
                    [],
                    [ServerTask(baselineId, "Baseline task", todoId, typeId)],
                    1));
        };
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => vm.TaskListFieldFilterFieldOptions.Count == 2);
            vm.SelectedTaskListFieldFilterField =
                vm.TaskListFieldFilterFieldOptions.Single(option => option.Name == "Estimate");
            vm.SelectedTaskListFieldFilterOperator =
                vm.TaskListFieldFilterOperatorOptions.Single(option => option.Value == ">=");
            vm.TaskListFieldFilterValueDraft = "3";
            vm.AddTaskListFieldFilterCommand.Execute(null);

            await WaitUntilAsync(() => vm.HasTaskListQueryError);
            var item = Assert.Single(vm.TaskListFieldFilters);
            Assert.Equal("Estimate>=3", item.Text);
            var request = source.FirstPageRequests[^1].Query;
            Assert.Equal(["Estimate>=3"], request.FieldFilters);
            Assert.Contains("Query not applied: Field filter value is invalid", vm.TaskListQueryError);
            Assert.Contains(vm.TaskListRows, row => row.IsTask && row.Title == "Baseline task");
            var saved = NewStore().Load().TaskListStates![projectId.ToString("D")];
            Assert.Equal(["Estimate>=3"], saved.FieldFilters);

            vm.RemoveTaskListFieldFilterCommand.Execute(item);
            await WaitUntilAsync(() => !vm.HasTaskListFieldFilters && !vm.HasTaskListQueryError);
            Assert.Empty(vm.TaskListFieldFilters);
            Assert.Empty(NewStore().Load().TaskListStates![projectId.ToString("D")].FieldFilters);
            Assert.Contains(vm.TaskListRows, row => row.IsTask && row.Title == "Baseline task");
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_task_list_load_more_reuses_query_and_superseded_query_is_cancelled()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var statuses = new[] { new TaskerStatusSummary(todoId, "Todo", "#2684FF", "") };
        var tasks = new[]
        {
            ServerTask(Guid.NewGuid(), "Task one", todoId, typeId),
            ServerTask(Guid.NewGuid(), "Task two", todoId, typeId),
            ServerTask(Guid.NewGuid(), "Task three", todoId, typeId),
        };
        var snapshot = ServerQuerySnapshot(projectId, statuses, tasks);
        var (_, source, vm) = CreateServerQueryVm(snapshot);
        source.OnFirstPage = (_, _, _, _, _) => Task.FromResult<TaskerTaskListData?>(
            new TaskerTaskListData(statuses, snapshot.TaskList!.StatusSets, [], tasks[..2], 3));
        source.OnPage = (_, _, _, _, _, _) => Task.FromResult<TaskerTaskListPage?>(
            new TaskerTaskListPage([tasks[2]], 3, 2, 100));
        try
        {
            await vm.RefreshNowAsync();
            vm.SetTaskListSortCommand.Execute(
                vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
            await WaitUntilAsync(() => source.FirstPageRequests.Count == 1);
            Assert.True(vm.CanLoadMoreTaskList);
            Assert.Equal(2, vm.TaskListLoadedCount);
            Assert.Equal(3, vm.TaskListTotalCount);

            await vm.LoadMoreTasksCommand.ExecuteAsync(null);
            var pageRequest = Assert.Single(source.PageRequests);
            var firstRequest = source.FirstPageRequests[0].Query;
            Assert.Equal(firstRequest.Search, pageRequest.Query.Search);
            Assert.Equal(firstRequest.StatusIds, pageRequest.Query.StatusIds);
            Assert.Equal(firstRequest.TypeIds, pageRequest.Query.TypeIds);
            Assert.Equal(firstRequest.FieldFilters, pageRequest.Query.FieldFilters);
            Assert.Equal(firstRequest.Sort, pageRequest.Query.Sort);
            Assert.Equal(firstRequest.Query, pageRequest.Query.Query);
            Assert.Equal("title", pageRequest.Query.Sort);
            Assert.Equal(2, pageRequest.Offset);
            Assert.Equal(100, pageRequest.Limit);
            Assert.Equal(3, vm.TaskListLoadedCount);
            Assert.Equal(3, vm.TaskListTotalCount);
            Assert.False(vm.HasMoreTaskListTasks);
            Assert.Equal("Loaded 3 of 3", vm.TaskListPaginationText);
            Assert.Equal(
                ["Task one", "Task two", "Task three"],
                vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));
        }
        finally
        {
            await vm.DisposeAsync();
        }

        var slowStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelledSlow = false;
        var cancelProject = Guid.NewGuid();
        var cancelStatusId = Guid.NewGuid();
        var cancelSnapshot = ServerQuerySnapshot(
            cancelProject,
            [new TaskerStatusSummary(cancelStatusId, "Todo", "#2684FF", "")],
            ServerTask(Guid.NewGuid(), "Baseline", cancelStatusId, Guid.NewGuid()));
        var (_, slowSource, slowVm) = CreateServerQueryVm(cancelSnapshot);
        slowSource.OnFirstPage = async (_, _, query, _, cancellationToken) =>
        {
            if (query.Search == "slow")
            {
                slowStarted.TrySetResult();
                try
                {
                    await Task.Delay(500, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    cancelledSlow = true;
                    throw;
                }

                return new TaskerTaskListData(
                    [new TaskerStatusSummary(cancelStatusId, "Todo", "#2684FF", "")],
                    cancelSnapshot.TaskList!.StatusSets,
                    [],
                    [ServerTask(Guid.NewGuid(), "Slow result", cancelStatusId, Guid.NewGuid())],
                    1);
            }

            return new TaskerTaskListData(
                [new TaskerStatusSummary(cancelStatusId, "Todo", "#2684FF", "")],
                cancelSnapshot.TaskList!.StatusSets,
                [],
                [ServerTask(Guid.NewGuid(), "Fast result", cancelStatusId, Guid.NewGuid())],
                1);
        };
        try
        {
            await slowVm.RefreshNowAsync();
            slowVm.TaskListSearchQuery = "slow";
            await slowStarted.Task;
            slowVm.TaskListSearchQuery = "fast";
            await WaitUntilAsync(() => slowVm.TaskListRows.Any(row => row.IsTask && row.Title == "Fast result"));
            await WaitUntilAsync(() => cancelledSlow);
            Assert.Equal("fast", slowVm.TaskListSearchQuery);
            Assert.DoesNotContain(slowVm.TaskListRows, row => row.IsTask && row.Title == "Slow result");
            Assert.Contains(slowVm.TaskListRows, row => row.IsTask && row.Title == "Fast result");
            Assert.False(slowVm.HasTaskListQueryError);
        }
        finally
        {
            await slowVm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_query_live_task_event_reruns_only_the_active_query_without_snapshot_refresh()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var statuses = new[] { new TaskerStatusSummary(statusId, "Todo", "#2684FF", "") };
        var snapshot = ServerQuerySnapshot(projectId, statuses, ServerTask(firstId, "Baseline", statusId, typeId));
        var (workspace, querySource, vm) = CreateServerQueryVm(snapshot);
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        workspace.LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken);
        var queryRuns = 0;
        querySource.OnFirstPage = (_, _, _, _, _) =>
        {
            queryRuns++;
            return Task.FromResult<TaskerTaskListData?>(new TaskerTaskListData(
                statuses,
                snapshot.TaskList!.StatusSets,
                [],
                queryRuns == 1
                    ? [ServerTask(firstId, "Alpha old", statusId, typeId), ServerTask(secondId, "Beta", statusId, typeId)]
                    : [ServerTask(firstId, "Alpha live", statusId, typeId), ServerTask(secondId, "Beta", statusId, typeId)],
                3));
        };
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => workspace.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));

            vm.TaskListSearchQuery = "Alpha";
            await WaitUntilAsync(() => querySource.FirstPageRequests.Count == 1 && vm.TaskListLoadedCount == 2);
            var snapshotRefreshes = workspace.Calls.Count;

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, firstId, null)));
            await WaitUntilAsync(() => vm.TaskListRows.Any(row => row.IsTask && row.Title == "Alpha live"));

            // The live task event re-ran only the active server query (one first-page request);
            // the snapshot was not refreshed and no list pages were re-read via the pager.
            Assert.Equal(snapshotRefreshes, workspace.Calls.Count);
            Assert.Equal(2, querySource.FirstPageRequests.Count);
            Assert.Equal(100, querySource.FirstPageRequests[^1].Limit);
            Assert.Empty(querySource.PageRequests);
            Assert.Empty(querySource.TaskDetailIds);
            Assert.Equal("Alpha", vm.TaskListSearchQuery);
            Assert.Equal(2, vm.TaskListLoadedCount);
            Assert.Equal(3, vm.TaskListTotalCount);
            Assert.Contains(vm.TaskListRows, row => row.IsTask && row.Title == "Alpha live");
            Assert.DoesNotContain(vm.TaskListRows, row => row.IsTask && row.Title == "Alpha old");
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_task_list_search_shows_description_reference_and_field_matches_without_local_filtering()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var statuses = new[] { new TaskerStatusSummary(todoId, "Todo", "#2684FF", "") };
        var snapshot = ServerQuerySnapshot(
            projectId,
            statuses,
            ServerTask(Guid.NewGuid(), "Baseline task", todoId, typeId));
        var (_, source, vm) = CreateServerQueryVm(snapshot);
        source.OnFirstPage = (_, _, query, _, _) => Task.FromResult<TaskerTaskListData?>(
            new TaskerTaskListData(
                statuses,
                snapshot.TaskList!.StatusSets,
                [],
                [ServerTask(Guid.NewGuid(), query.Search switch
                {
                    "hidden description" => "Description match title",
                    "TSK-42" => "Reference match title",
                    "High" => "Field match title",
                    _ => "Unexpected title",
                }, todoId, typeId)],
                1));
        try
        {
            await vm.RefreshNowAsync();
            var searches = new (string Search, string Title)[]
            {
                ("hidden description", "Description match title"),
                ("TSK-42", "Reference match title"),
                ("High", "Field match title"),
            };
            var expectedRequests = 0;
            foreach (var (search, title) in searches)
            {
                expectedRequests++;
                vm.TaskListSearchQuery = search;
                await WaitUntilAsync(() => source.FirstPageRequests.Count >= expectedRequests);
                Assert.Equal(search, source.FirstPageRequests[^1].Query.Search);
                Assert.Contains(vm.TaskListRows, row => row.IsTask && row.Title == title);
                Assert.DoesNotContain(vm.TaskListRows, row => row.IsTask && row.Title == "Baseline task");
            }
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_task_query_autocomplete_debounces_and_inserts_selected_suggestion()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var statuses = new[] { new TaskerStatusSummary(todoId, "Todo", "#2684FF", "") };
        var snapshot = ServerQuerySnapshot(
            projectId,
            statuses,
            ServerTask(Guid.NewGuid(), "Baseline task", todoId, typeId));
        var (_, source, vm) = CreateServerQueryVm(snapshot, TimeSpan.Zero);
        var suggestions = new TaskerTaskQuerySuggestion[]
        {
            new("value", "Doing", "\"Doing\" ", 11, 11, 7, null),
            new("value", "Done", "\"Done\" ", 11, 11, 6, null),
        };
        source.OnAnalyze = (_, _, text, _, _) => Task.FromResult<TaskerTaskQueryAnalysis?>(
            text == ".Status == "
                ? new TaskerTaskQueryAnalysis(true, false, [], suggestions)
                : new TaskerTaskQueryAnalysis(true, false, [], []));
        source.OnFirstPage = (_, _, _, _, _) => Task.FromResult<TaskerTaskListData?>(
            new TaskerTaskListData(
                statuses,
                snapshot.TaskList!.StatusSets,
                [],
                [ServerTask(Guid.NewGuid(), "Filtered result", todoId, typeId)],
                1));
        try
        {
            await vm.RefreshNowAsync();
            vm.TaskListQueryText = ".Status == ";
            await WaitUntilAsync(() => vm.IsTaskListQuerySuggestionOpen && vm.TaskListQuerySuggestions.Count == 2);
            Assert.Equal(".Status == ", source.AnalyzeRequests[^1].Text);
            Assert.Equal(11, source.AnalyzeRequests[^1].Cursor);
            Assert.False(vm.HasTaskListQueryError);
            Assert.Empty(source.FirstPageRequests);

            vm.MoveTaskListQuerySuggestion(1);
            Assert.Equal(0, vm.SelectedTaskListQuerySuggestionIndex);
            vm.MoveTaskListQuerySuggestion(1);
            Assert.Equal(1, vm.SelectedTaskListQuerySuggestionIndex);
            Assert.True(vm.AcceptTaskListQuerySuggestion());
            Assert.Equal(".Status == \"Done\" ", vm.TaskListQueryText);
            Assert.Equal(17, vm.TaskListQueryCursor);
            Assert.Empty(source.FirstPageRequests);

            await vm.ApplyTaskListQueryCommand.ExecuteAsync(null);
            Assert.Equal(".Status == \"Done\"", source.FirstPageRequests[^1].Query.Query);
            Assert.Contains(vm.TaskListRows, row => row.IsTask && row.Title == "Filtered result");
            Assert.False(vm.IsTaskListQuerySuggestionOpen);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_task_query_autocomplete_keeps_error_positions_and_discards_stale_responses()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var statuses = new[] { new TaskerStatusSummary(todoId, "Todo", "#2684FF", "") };
        var snapshot = ServerQuerySnapshot(
            projectId,
            statuses,
            ServerTask(Guid.NewGuid(), "Baseline task", todoId, typeId));
        var (_, source, vm) = CreateServerQueryVm(snapshot, TimeSpan.Zero);
        var slow = new TaskCompletionSource<TaskerTaskQueryAnalysis?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        source.OnAnalyze = (_, _, text, _, _) =>
            text == "slow"
                ? slow.Task
                : Task.FromResult<TaskerTaskQueryAnalysis?>(
                    text == "fast"
                        ? new TaskerTaskQueryAnalysis(
                            false,
                            false,
                            [new TaskerTaskQueryError("query.bad", "Fast error", [], 1, 3)],
                            [new TaskerTaskQuerySuggestion("value", "Fast suggestion", "fast ", 0, 0, 5, null)])
                        : new TaskerTaskQueryAnalysis(true, false, [], []));
        try
        {
            await vm.RefreshNowAsync();
            vm.TaskListQueryText = "slow";
            await WaitUntilAsync(() => source.AnalyzeRequests.Any(request => request.Text == "slow"));
            vm.TaskListQueryText = "fast";
            await WaitUntilAsync(() => vm.TaskListQueryErrors.Count == 1);

            var error = Assert.Single(vm.TaskListQueryErrors);
            Assert.Equal("query.bad", error.Code);
            Assert.Equal(1, error.Start);
            Assert.Equal(3, error.End);
            Assert.Contains("Fast error [1–3]", vm.TaskListQueryError);
            Assert.True(vm.IsTaskListQuerySuggestionOpen);
            Assert.Equal("Fast suggestion", Assert.Single(vm.TaskListQuerySuggestions).Label);

            slow.SetResult(new TaskerTaskQueryAnalysis(
                true,
                false,
                [],
                [new TaskerTaskQuerySuggestion("value", "STALE", "stale ", 0, 0, 6, null)]));
            await Task.Delay(50);
            Assert.DoesNotContain(vm.TaskListQuerySuggestions, suggestion => suggestion.Label == "STALE");
            Assert.Equal("fast", vm.TaskListQueryText);
            Assert.Contains("Fast error", vm.TaskListQueryError);

            await vm.ClearTaskListQueryCommand.ExecuteAsync(null);
            Assert.False(vm.HasTaskListQueryError);
            Assert.Empty(vm.TaskListQueryErrors);
            Assert.False(vm.IsTaskListQuerySuggestionOpen);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_field_filter_enum_values_come_from_the_project_enumeration()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var statuses = new[] { new TaskerStatusSummary(todoId, "Todo", "#2684FF", "") };
        var snapshot = ServerQuerySnapshot(
            projectId,
            statuses,
            ServerTask(Guid.NewGuid(), "Baseline task", todoId, typeId));
        var (_, source, vm) = CreateServerQueryVm(snapshot);
        var enumId = Guid.NewGuid();
        var levelId = Guid.NewGuid();
        var estimateId = Guid.NewGuid();
        source.Vocabulary = new TaskerTaskVocabulary(
            [new TaskerTaskTypeSummary(typeId, "Bug", snapshot.TaskList!.StatusSets[0].Id, [])],
            [
                new TaskerFieldDefinition(levelId, "Level", "enum", false, enumId),
                new TaskerFieldDefinition(estimateId, "Estimate", "int", false, null),
            ],
            [
                new TaskerFieldEnum(
                    enumId,
                    "Levels",
                    [new TaskerFieldEnumValue(Guid.NewGuid(), "High"), new TaskerFieldEnumValue(Guid.NewGuid(), "Low")]),
            ]);
        source.OnFirstPage = (_, _, query, _, _) => Task.FromResult<TaskerTaskListData?>(
            new TaskerTaskListData(
                statuses,
                snapshot.TaskList!.StatusSets,
                [],
                [ServerTask(Guid.NewGuid(), "Filtered field task", todoId, typeId)],
                1));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => vm.TaskListFieldFilterFieldOptions.Count == 2);
            vm.SelectedTaskListFieldFilterField =
                vm.TaskListFieldFilterFieldOptions.Single(option => option.Name == "Level");
            Assert.True(vm.IsTaskListFieldFilterChoiceField);
            Assert.True(vm.IsTaskListFieldFilterChoiceVisible);
            Assert.False(vm.IsTaskListFieldFilterTextValueVisible);
            Assert.Equal(["High", "Low"], vm.TaskListFieldFilterValueOptions.Select(option => option.Label));
            vm.SelectedTaskListFieldFilterValueOption =
                vm.TaskListFieldFilterValueOptions.Single(option => option.Value == "High");
            vm.AddTaskListFieldFilterCommand.Execute(null);
            await WaitUntilAsync(() => source.FirstPageRequests.Any(request =>
                request.Query.FieldFilters is ["Level=High"]));

            Assert.Equal("Level=High", Assert.Single(vm.TaskListFieldFilters).Text);
            Assert.Contains(vm.TaskListRows, row => row.IsTask && row.Title == "Filtered field task");
            var saved = NewStore().Load().TaskListStates![projectId.ToString("D")];
            Assert.Equal(["Level=High"], saved.FieldFilters);

            vm.SelectedTaskListFieldFilterField =
                vm.TaskListFieldFilterFieldOptions.Single(option => option.Name == "Estimate");
            Assert.False(vm.IsTaskListFieldFilterChoiceField);
            Assert.True(vm.IsTaskListFieldFilterTextValueVisible);
            Assert.Empty(vm.TaskListFieldFilterValueOptions);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Multi_key_sort_sends_comma_separated_sort_and_task_query_sort_wins()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var reviewId = Guid.NewGuid();
        var bugTypeId = Guid.NewGuid();
        var featureTypeId = Guid.NewGuid();
        var statuses = new[]
        {
            new TaskerStatusSummary(todoId, "Todo", "#2684FF", ""),
            new TaskerStatusSummary(reviewId, "Review", "#E0A23B", ""),
        };
        var snapshot = ServerQuerySnapshot(
            projectId,
            statuses,
            ServerTask(Guid.NewGuid(), "Baseline task", todoId, bugTypeId));
        var (_, source, vm) = CreateServerQueryVm(snapshot);
        source.Vocabulary = new TaskerTaskVocabulary(
            [
                new TaskerTaskTypeSummary(bugTypeId, "Bug", snapshot.TaskList!.StatusSets[0].Id, []),
                new TaskerTaskTypeSummary(featureTypeId, "Feature", snapshot.TaskList!.StatusSets[0].Id, []),
            ],
            [],
            []);
        source.OnFirstPage = (_, _, _, _, _) => Task.FromResult<TaskerTaskListData?>(
            new TaskerTaskListData(
                statuses,
                snapshot.TaskList!.StatusSets,
                [],
                [ServerTask(Guid.NewGuid(), "Zeta server", reviewId, featureTypeId)],
                1));
        try
        {
            await vm.RefreshNowAsync();
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));

            vm.ToggleTaskListSortKeyCommand.Execute("status");
            await WaitUntilAsync(() => source.FirstPageRequests.Count >= 1);
            Assert.Equal("status", source.FirstPageRequests[^1].Query.Sort);
            Assert.Equal(["↑ Status"], vm.TaskListSortPills.Select(pill => pill.Label));

            vm.ToggleTaskListSortKeyCommand.Execute("status");
            await WaitUntilAsync(() => source.FirstPageRequests.Count >= 2 &&
                                       source.FirstPageRequests[^1].Query.Sort == "-status");
            vm.ToggleTaskListSortKeyCommand.Execute("updated");
            await WaitUntilAsync(() => source.FirstPageRequests.Count >= 3 &&
                                       source.FirstPageRequests[^1].Query.Sort == "-status,updated");
            Assert.Equal(["↓ Status", "↑ Updated"], vm.TaskListSortPills.Select(pill => pill.Label));
            Assert.Equal("Sort: Status ↓", vm.TaskListSortLabel);

            vm.ToggleTaskListSortKeyDirectionCommand.Execute("updated");
            await WaitUntilAsync(() => source.FirstPageRequests.Count >= 4 &&
                                       source.FirstPageRequests[^1].Query.Sort == "-status,-updated");
            Assert.Equal(["↓ Status", "↓ Updated"], vm.TaskListSortPills.Select(pill => pill.Label));

            vm.RemoveTaskListSortKeyCommand.Execute("status");
            await WaitUntilAsync(() => source.FirstPageRequests.Count >= 5 &&
                                       source.FirstPageRequests[^1].Query.Sort == "-updated");
            Assert.Equal(["↓ Updated"], vm.TaskListSortPills.Select(pill => pill.Label));

            source.OnAnalyze = (_, _, _, _, _) => Task.FromResult<TaskerTaskQueryAnalysis?>(
                new TaskerTaskQueryAnalysis(true, true, [], []));
            vm.TaskListQueryText = ".Status == \"Todo\" | sort -.Updated";
            await vm.ApplyTaskListQueryCommand.ExecuteAsync(null);
            await WaitUntilAsync(() => vm.HasTaskListQuerySort && source.FirstPageRequests.Count >= 6);
            Assert.Null(source.FirstPageRequests[^1].Query.Sort);
            Assert.False(vm.CanChangeTaskListSort);
            Assert.False(vm.ShowTaskListSortPill);
            // Adding/removing keys is ignored while TaskQuery owns the order.
            vm.ToggleTaskListSortKeyCommand.Execute("title");
            vm.RemoveTaskListSortKeyCommand.Execute("updated");
            Assert.Equal(["↓ Updated"], vm.TaskListSortPills.Select(pill => pill.Label));

            await vm.ClearTaskListQueryCommand.ExecuteAsync(null);
            await WaitUntilAsync(() => source.FirstPageRequests.Count >= 7 && !vm.HasTaskListQuerySort);
            Assert.Equal("-updated", source.FirstPageRequests[^1].Query.Sort);
            Assert.True(vm.CanChangeTaskListSort);
            Assert.True(vm.ShowTaskListSortPill);
            Assert.Equal(["↓ Updated"], vm.TaskListSortPills.Select(pill => pill.Label));
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }
    private static TaskerTaskDetails QueryDetails(
        Guid projectId,
        TaskerTaskSummary task,
        string? title = null,
        Guid? statusId = null) =>
        new(
            task.Id,
            projectId,
            title ?? task.Title,
            "Description",
            task.TypeId,
            statusId ?? task.StatusId,
            task.SeriesNumbers,
            task.CreatedAt ?? task.UpdatedAt,
            task.UpdatedAt,
            "v1",
            [],
            []);

    [Fact]
    public async Task Server_query_live_status_change_under_title_sort_patches_the_loaded_row_locally()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var doneId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var alphaId = Guid.NewGuid();
        var betaId = Guid.NewGuid();
        var statuses = new[]
        {
            new TaskerStatusSummary(todoId, "Todo", "#2684FF", ""),
            new TaskerStatusSummary(doneId, "Done", "#36B37E", "done"),
        };
        var snapshot = ServerQuerySnapshot(projectId, statuses, ServerTask(Guid.NewGuid(), "Baseline", todoId, typeId));
        var (workspace, querySource, vm) = CreateServerQueryVm(snapshot);
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        workspace.LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken);
        var alpha = ServerTask(alphaId, "Alpha", todoId, typeId);
        var beta = ServerTask(betaId, "Beta", todoId, typeId);
        querySource.OnFirstPage = (_, _, _, _, _) => Task.FromResult<TaskerTaskListData?>(new TaskerTaskListData(
            statuses, snapshot.TaskList!.StatusSets, [], [alpha, beta], 2));
        querySource.OnGetTask = (_, _, id, _) => Task.FromResult<TaskerTaskDetails?>(
            id == alphaId ? QueryDetails(projectId, alpha, statusId: doneId) : null);
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => workspace.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            vm.SetTaskListSortCommand.Execute(
                vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
            await WaitUntilAsync(() => querySource.FirstPageRequests.Count == 1 && vm.TaskListLoadedCount == 2);
            var snapshotRefreshes = workspace.Calls.Count;
            Assert.Equal(["Alpha", "Beta"], vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, alphaId, null)));
            await WaitUntilAsync(() => vm.TaskListRows.Any(row => row.TaskId == alphaId && row.StatusId == doneId));

            // Title sort key and membership are unchanged: one GetTaskAsync patched the loaded
            // row in place — the server query was not re-run and no pages were requested.
            Assert.Equal(1, querySource.FirstPageRequests.Count);
            Assert.Empty(querySource.PageRequests);
            Assert.Equal([alphaId], querySource.TaskDetailIds);
            Assert.Equal(snapshotRefreshes, workspace.Calls.Count);
            Assert.Equal(2, vm.TaskListLoadedCount);
            Assert.Equal(2, vm.TaskListTotalCount);
            Assert.Equal(["Alpha", "Beta"], vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));
            Assert.Equal("#36B37E", vm.TaskListRows.Single(row => row.TaskId == alphaId).StatusColorHex);
            Assert.Equal("Sort: Title ↑", vm.TaskListSortLabel);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_query_live_title_change_under_status_filter_patches_in_place()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var alphaId = Guid.NewGuid();
        var betaId = Guid.NewGuid();
        var statuses = new[] { new TaskerStatusSummary(todoId, "Todo", "#2684FF", "") };
        var snapshot = ServerQuerySnapshot(projectId, statuses, ServerTask(Guid.NewGuid(), "Baseline", todoId, typeId));
        var (workspace, querySource, vm) = CreateServerQueryVm(snapshot);
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        workspace.LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken);
        var alpha = ServerTask(alphaId, "Alpha old", todoId, typeId);
        var beta = ServerTask(betaId, "Beta", todoId, typeId);
        querySource.OnFirstPage = (_, _, _, _, _) => Task.FromResult<TaskerTaskListData?>(new TaskerTaskListData(
            statuses, snapshot.TaskList!.StatusSets, [], [alpha, beta], 2));
        querySource.OnGetTask = (_, _, id, _) => Task.FromResult<TaskerTaskDetails?>(
            id == alphaId ? QueryDetails(projectId, alpha, title: "Alpha renamed") : null);
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => workspace.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            vm.SetTaskListStatusFilterCommand.Execute(
                vm.TaskListStatusFilterOptions.Single(option => option.Id == todoId));
            await WaitUntilAsync(() =>
                querySource.FirstPageRequests.Count == 1 &&
                querySource.FirstPageRequests[^1].Query.StatusIds is [var only] &&
                only == todoId &&
                vm.TaskListLoadedCount == 2);
            var snapshotRefreshes = workspace.Calls.Count;

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, alphaId, null)));
            await WaitUntilAsync(() => vm.TaskListRows.Any(row => row.Title == "Alpha renamed"));

            // The status filter membership is unchanged and the default sort key (createdAt)
            // is untouched: one GetTaskAsync patched the row, the query was not re-run.
            Assert.Equal(1, querySource.FirstPageRequests.Count);
            Assert.Empty(querySource.PageRequests);
            Assert.Equal([alphaId], querySource.TaskDetailIds);
            Assert.Equal(snapshotRefreshes, workspace.Calls.Count);
            Assert.Equal(2, vm.TaskListLoadedCount);
            Assert.Equal(2, vm.TaskListTotalCount);
            Assert.Equal(["Alpha renamed", "Beta"], vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));
            Assert.Equal(2, vm.TaskListRows.Count(row => row.IsTask));
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_query_live_status_change_that_leaves_the_filter_reruns_only_the_query()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var doneId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var alphaId = Guid.NewGuid();
        var betaId = Guid.NewGuid();
        var statuses = new[]
        {
            new TaskerStatusSummary(todoId, "Todo", "#2684FF", ""),
            new TaskerStatusSummary(doneId, "Done", "#36B37E", "done"),
        };
        var snapshot = ServerQuerySnapshot(projectId, statuses, ServerTask(Guid.NewGuid(), "Baseline", todoId, typeId));
        var (workspace, querySource, vm) = CreateServerQueryVm(snapshot);
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        workspace.LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken);
        var alpha = ServerTask(alphaId, "Alpha", todoId, typeId);
        var beta = ServerTask(betaId, "Beta", todoId, typeId);
        var queryRuns = 0;
        querySource.OnFirstPage = (_, _, _, _, _) =>
        {
            queryRuns++;
            return Task.FromResult<TaskerTaskListData?>(new TaskerTaskListData(
                statuses,
                snapshot.TaskList!.StatusSets,
                [],
                queryRuns == 1 ? [alpha, beta] : [beta],
                queryRuns == 1 ? 2 : 1));
        };
        querySource.OnGetTask = (_, _, id, _) => Task.FromResult<TaskerTaskDetails?>(
            id == alphaId ? QueryDetails(projectId, alpha, statusId: doneId) : null);
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => workspace.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            vm.SetTaskListStatusFilterCommand.Execute(
                vm.TaskListStatusFilterOptions.Single(option => option.Id == todoId));
            await WaitUntilAsync(() => querySource.FirstPageRequests.Count == 1 && vm.TaskListLoadedCount == 2);
            var snapshotRefreshes = workspace.Calls.Count;

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, alphaId, null)));
            await WaitUntilAsync(() => vm.TaskListLoadedCount == 1 && querySource.FirstPageRequests.Count == 2);

            // The status change flips the filtered membership: only the active server query is
            // re-run (one request), the snapshot is not refreshed and no pages are re-read.
            Assert.Equal(2, querySource.FirstPageRequests.Count);
            Assert.Empty(querySource.PageRequests);
            Assert.Equal([alphaId], querySource.TaskDetailIds);
            Assert.Equal(snapshotRefreshes, workspace.Calls.Count);
            Assert.Equal(1, vm.TaskListLoadedCount);
            Assert.Equal(1, vm.TaskListTotalCount);
            Assert.Equal(["Beta"], vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_query_live_title_change_under_title_sort_reruns_only_the_query()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var alphaId = Guid.NewGuid();
        var betaId = Guid.NewGuid();
        var statuses = new[] { new TaskerStatusSummary(todoId, "Todo", "#2684FF", "") };
        var snapshot = ServerQuerySnapshot(projectId, statuses, ServerTask(Guid.NewGuid(), "Baseline", todoId, typeId));
        var (workspace, querySource, vm) = CreateServerQueryVm(snapshot);
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        workspace.LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken);
        var alpha = ServerTask(alphaId, "Alpha old", todoId, typeId);
        var beta = ServerTask(betaId, "Beta", todoId, typeId);
        var alphaRenamed = ServerTask(alphaId, "Zeta renamed", todoId, typeId);
        var queryRuns = 0;
        querySource.OnFirstPage = (_, _, _, _, _) =>
        {
            queryRuns++;
            return Task.FromResult<TaskerTaskListData?>(new TaskerTaskListData(
                statuses,
                snapshot.TaskList!.StatusSets,
                [],
                queryRuns == 1 ? [alpha, beta] : [beta, alphaRenamed],
                2));
        };
        querySource.OnGetTask = (_, _, id, _) => Task.FromResult<TaskerTaskDetails?>(
            id == alphaId ? QueryDetails(projectId, alpha, title: "Zeta renamed") : null);
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => workspace.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            vm.SetTaskListSortCommand.Execute(
                vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
            await WaitUntilAsync(() => querySource.FirstPageRequests.Count == 1 && vm.TaskListLoadedCount == 2);
            var snapshotRefreshes = workspace.Calls.Count;
            Assert.Equal(["Alpha old", "Beta"], vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, alphaId, null)));
            await WaitUntilAsync(() =>
                querySource.FirstPageRequests.Count == 2 &&
                vm.TaskListRows.Any(row => row.Title == "Zeta renamed"));

            // The title edit changes the active title sort key: re-run the active query only.
            Assert.Equal(2, querySource.FirstPageRequests.Count);
            Assert.Empty(querySource.PageRequests);
            Assert.Equal(snapshotRefreshes, workspace.Calls.Count);
            Assert.Equal(2, vm.TaskListLoadedCount);
            Assert.Equal(["Beta", "Zeta renamed"], vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }
}
