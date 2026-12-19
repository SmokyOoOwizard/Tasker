using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.Tests;

internal sealed class SettingsCrudStore
{
    private int _versionCounter = 100;

    public Guid ProjectId { get; } = Guid.NewGuid();

    public Guid StatusTodo { get; } = Guid.NewGuid();

    public Guid StatusDone { get; } = Guid.NewGuid();

    public Guid StatusSet { get; } = Guid.NewGuid();

    public Guid TypeTask { get; } = Guid.NewGuid();

    public Guid SeriesId { get; } = Guid.NewGuid();

    public Guid FieldPriority { get; } = Guid.NewGuid();

    public Guid EnumPriority { get; } = Guid.NewGuid();

    public Guid EnumHigh { get; } = Guid.NewGuid();

    public Guid EnumLow { get; } = Guid.NewGuid();

    public Guid LinkBlocks { get; } = Guid.NewGuid();

    public TaskerProjectSettings Settings { get; private set; }

    public List<(string Operation, Guid? Id, object? Input, string? Version)> Calls { get; } = [];

    public Func<string, TaskerApiException?>? BeforeMutation { get; set; }

    public Func<string, Guid?, object?, string?, TaskerApiException?>? BeforeMutationDetailed { get; set; }

    public void Configure(Func<TaskerProjectSettings, TaskerProjectSettings> change) =>
        Settings = change(Settings);

    public int LoadCalls { get; private set; }

    public SettingsCrudStore()
    {
        Settings = new TaskerProjectSettings(
            new TaskerSettingsProject(ProjectId, "Tasker", new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero), "p1"),
            [
                new TaskerSettingsStatus(StatusTodo, "Todo", "#2684FF", "First status", "dashed", "st1"),
                new TaskerSettingsStatus(StatusDone, "Done", "#36B37E", "Second status", "done", "st2"),
            ],
            [new TaskerSettingsStatusSet(StatusSet, "Default", [StatusTodo, StatusDone], "set1")],
            [
                new TaskerSettingsTaskType(
                    TypeTask,
                    "Task",
                    "Task type description",
                    StatusSet,
                    [new TaskerTaskTypeField(FieldPriority, true)],
                    "t1"),
            ],
            [new TaskerSettingsSeries(SeriesId, "Tasks", "TSK", "se1")],
            [new TaskerSettingsField(FieldPriority, "Priority", "enum", false, EnumPriority, "f1")],
            [
                new TaskerSettingsEnum(
                    EnumPriority,
                    "Priority",
                    [new TaskerFieldEnumValue(EnumHigh, "High"), new TaskerFieldEnumValue(EnumLow, "Low")],
                    "e1"),
            ],
            [new TaskerSettingsLinkType(LinkBlocks, "Blocks", "blocks", "is blocked by", false, false, false, "l1")]);
    }

    public TaskerProjectSettings Load()
    {
        LoadCalls++;
        return Settings;
    }

    public void BumpStatusVersion(Guid id) =>
        Settings = Settings with
        {
            Statuses = Settings.Statuses
                .Select(item => item.Id == id ? item with { Version = NextVersion() } : item)
                .ToArray(),
        };

    public void BumpLinkVersion(Guid id) =>
        Settings = Settings with
        {
            LinkTypes = Settings.LinkTypes
                .Select(item => item.Id == id ? item with { Version = NextVersion() } : item)
                .ToArray(),
        };

    private string NextVersion() => "v" + (++_versionCounter).ToString();

    private void Enter(string operation, Guid? id, object? input, string? version)
    {
        Calls.Add((operation, id, input, version));
        if (BeforeMutationDetailed?.Invoke(operation, id, input, version) is { } detailedException)
        {
            throw detailedException;
        }

        if (BeforeMutation?.Invoke(operation) is { } exception)
        {
            throw exception;
        }
    }

    private static void CheckVersion(string version, string actual)
    {
        if (!string.Equals(version, actual, StringComparison.Ordinal))
        {
            throw new TaskerApiException("Someone else modified this entity", "entity.modified", 409);
        }
    }

    private static TaskerApiException NotFound() =>
        new("Entity not found", "entity.notFound", 404);

    public TaskerSettingsStatus CreateStatus(TaskerSettingsStatusEdit input)
    {
        Enter("CreateStatus", null, input, null);
        var created = new TaskerSettingsStatus(
            Guid.NewGuid(), input.Name, input.Color, input.Description, input.Icon, NextVersion());
        Settings = Settings with { Statuses = [.. Settings.Statuses, created] };
        return created;
    }

    public TaskerSettingsStatus UpdateStatus(Guid id, TaskerSettingsStatusEdit input, string version)
    {
        Enter("UpdateStatus", id, input, version);
        var existing = Settings.Statuses.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        var updated = existing with
        {
            Name = input.Name,
            Color = input.Color,
            Description = input.Description,
            Icon = input.Icon,
            Version = NextVersion(),
        };
        Settings = Settings with
        {
            Statuses = Settings.Statuses.Select(item => item.Id == id ? updated : item).ToArray(),
        };
        return updated;
    }

    public void DeleteStatus(Guid id, string version)
    {
        Enter("DeleteStatus", id, null, version);
        var existing = Settings.Statuses.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        if (Settings.StatusSets.Any(set => set.StatusIds.Contains(id)))
        {
            throw new TaskerApiException($"Status “{existing.Name}” is in use: set “Default”.", "status.inUse", 409);
        }

        Settings = Settings with { Statuses = Settings.Statuses.Where(item => item.Id != id).ToArray() };
    }

    public TaskerSettingsStatusSet CreateStatusSet(TaskerSettingsStatusSetEdit input)
    {
        Enter("CreateStatusSet", null, input, null);
        var created = new TaskerSettingsStatusSet(Guid.NewGuid(), input.Name, input.StatusIds.ToArray(), NextVersion());
        Settings = Settings with { StatusSets = [.. Settings.StatusSets, created] };
        return created;
    }

    public TaskerSettingsStatusSet UpdateStatusSet(Guid id, TaskerSettingsStatusSetEdit input, string version)
    {
        Enter("UpdateStatusSet", id, input, version);
        var existing = Settings.StatusSets.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        var updated = existing with { Name = input.Name, StatusIds = input.StatusIds.ToArray(), Version = NextVersion() };
        Settings = Settings with
        {
            StatusSets = Settings.StatusSets.Select(item => item.Id == id ? updated : item).ToArray(),
        };
        return updated;
    }

    public void DeleteStatusSet(Guid id, string version)
    {
        Enter("DeleteStatusSet", id, null, version);
        var existing = Settings.StatusSets.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        if (Settings.TaskTypes.Any(type => type.StatusSetId == id))
        {
            throw new TaskerApiException($"Status set “{existing.Name}” is in use: type “Task”.", "statusSet.inUse", 409);
        }

        Settings = Settings with { StatusSets = Settings.StatusSets.Where(item => item.Id != id).ToArray() };
    }

    public TaskerSettingsTaskType CreateTaskType(TaskerSettingsTaskTypeEdit input)
    {
        Enter("CreateTaskType", null, input, null);
        var created = new TaskerSettingsTaskType(
            Guid.NewGuid(),
            input.Name,
            input.Description,
            input.StatusSetId,
            input.Fields.Select(item => new TaskerTaskTypeField(item.FieldId, item.Required)).ToArray(),
            NextVersion());
        Settings = Settings with { TaskTypes = [.. Settings.TaskTypes, created] };
        return created;
    }

    public TaskerSettingsTaskType UpdateTaskType(Guid id, TaskerSettingsTaskTypeEdit input, string version)
    {
        Enter("UpdateTaskType", id, input, version);
        var existing = Settings.TaskTypes.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        var updated = existing with
        {
            Name = input.Name,
            Description = input.Description,
            StatusSetId = input.StatusSetId,
            Fields = input.Fields.Select(item => new TaskerTaskTypeField(item.FieldId, item.Required)).ToArray(),
            Version = NextVersion(),
        };
        Settings = Settings with
        {
            TaskTypes = Settings.TaskTypes.Select(item => item.Id == id ? updated : item).ToArray(),
        };
        return updated;
    }

    public void DeleteTaskType(Guid id, string version)
    {
        Enter("DeleteTaskType", id, null, version);
        var existing = Settings.TaskTypes.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        Settings = Settings with { TaskTypes = Settings.TaskTypes.Where(item => item.Id != id).ToArray() };
    }

    public TaskerSettingsSeries CreateSeries(TaskerSettingsSeriesEdit input)
    {
        Enter("CreateSeries", null, input, null);
        var created = new TaskerSettingsSeries(Guid.NewGuid(), input.Name, input.Prefix, NextVersion());
        Settings = Settings with { Series = [.. Settings.Series, created] };
        return created;
    }

    public TaskerSettingsSeries UpdateSeries(Guid id, TaskerSettingsSeriesEdit input, string version)
    {
        Enter("UpdateSeries", id, input, version);
        var existing = Settings.Series.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        var updated = existing with { Name = input.Name, Prefix = input.Prefix, Version = NextVersion() };
        Settings = Settings with { Series = Settings.Series.Select(item => item.Id == id ? updated : item).ToArray() };
        return updated;
    }

    public void DeleteSeries(Guid id, string version)
    {
        Enter("DeleteSeries", id, null, version);
        var existing = Settings.Series.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        Settings = Settings with { Series = Settings.Series.Where(item => item.Id != id).ToArray() };
    }

    public TaskerSettingsField CreateField(TaskerSettingsFieldEdit input)
    {
        Enter("CreateField", null, input, null);
        var created = new TaskerSettingsField(
            Guid.NewGuid(), input.Name, input.Type, input.Multiple, input.EnumId, NextVersion());
        Settings = Settings with { Fields = [.. Settings.Fields, created] };
        return created;
    }

    public TaskerSettingsField UpdateField(Guid id, TaskerSettingsFieldEdit input, string version)
    {
        Enter("UpdateField", id, input, version);
        var existing = Settings.Fields.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        var updated = existing with
        {
            Name = input.Name,
            Type = input.Type,
            Multiple = input.Multiple,
            EnumId = input.EnumId,
            Version = NextVersion(),
        };
        Settings = Settings with { Fields = Settings.Fields.Select(item => item.Id == id ? updated : item).ToArray() };
        return updated;
    }

    public void DeleteField(Guid id, string version)
    {
        Enter("DeleteField", id, null, version);
        var existing = Settings.Fields.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        if (Settings.TaskTypes.Any(type => type.Fields.Any(field => field.FieldId == id)))
        {
            throw new TaskerApiException($"Field “{existing.Name}” is in use: type “Task”.", "field.inUse", 409);
        }

        Settings = Settings with { Fields = Settings.Fields.Where(item => item.Id != id).ToArray() };
    }

    public TaskerSettingsEnum CreateEnum(TaskerSettingsEnumEdit input)
    {
        Enter("CreateEnum", null, input, null);
        var created = new TaskerSettingsEnum(
            Guid.NewGuid(),
            input.Name,
            input.Values.Select(item => new TaskerFieldEnumValue(item.Id ?? Guid.NewGuid(), item.Name)).ToArray(),
            NextVersion());
        Settings = Settings with { Enums = [.. Settings.Enums, created] };
        return created;
    }

    public TaskerSettingsEnum UpdateEnum(Guid id, TaskerSettingsEnumEdit input, string version)
    {
        Enter("UpdateEnum", id, input, version);
        var existing = Settings.Enums.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        var updated = existing with
        {
            Name = input.Name,
            Values = input.Values
                .Select(item => new TaskerFieldEnumValue(item.Id ?? Guid.NewGuid(), item.Name))
                .ToArray(),
            Version = NextVersion(),
        };
        Settings = Settings with { Enums = Settings.Enums.Select(item => item.Id == id ? updated : item).ToArray() };
        return updated;
    }

    public void DeleteEnum(Guid id, string version)
    {
        Enter("DeleteEnum", id, null, version);
        var existing = Settings.Enums.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        if (Settings.Fields.Any(field => field.EnumId == id))
        {
            throw new TaskerApiException($"Enum “{existing.Name}” is in use: field “Priority”.", "enum.inUse", 409);
        }

        Settings = Settings with { Enums = Settings.Enums.Where(item => item.Id != id).ToArray() };
    }

    public TaskerSettingsLinkType CreateLinkType(TaskerSettingsLinkTypeEdit input)
    {
        Enter("CreateLinkType", null, input, null);
        var inward = input.InwardName.Length == 0 ? input.OutwardName : input.InwardName;
        var created = new TaskerSettingsLinkType(
            Guid.NewGuid(),
            input.Name,
            input.OutwardName,
            inward,
            input.Hierarchical ? false : input.AllowCycles,
            input.Hierarchical,
            string.Equals(input.OutwardName, inward, StringComparison.OrdinalIgnoreCase),
            NextVersion());
        Settings = Settings with { LinkTypes = [.. Settings.LinkTypes, created] };
        return created;
    }

    public TaskerSettingsLinkType UpdateLinkType(Guid id, TaskerSettingsLinkTypeEdit input, string version)
    {
        Enter("UpdateLinkType", id, input, version);
        var existing = Settings.LinkTypes.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        var inward = input.InwardName.Length == 0 ? existing.InwardName : input.InwardName;
        var updated = existing with
        {
            Name = input.Name,
            OutwardName = input.OutwardName,
            InwardName = inward,
            AllowCycles = input.Hierarchical ? false : input.AllowCycles,
            Hierarchical = input.Hierarchical,
            IsSymmetric = string.Equals(input.OutwardName, inward, StringComparison.OrdinalIgnoreCase),
            Version = NextVersion(),
        };
        Settings = Settings with
        {
            LinkTypes = Settings.LinkTypes.Select(item => item.Id == id ? updated : item).ToArray(),
        };
        return updated;
    }

    public void DeleteLinkType(Guid id, string version)
    {
        Enter("DeleteLinkType", id, null, version);
        var existing = Settings.LinkTypes.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        CheckVersion(version, existing.Version);
        Settings = Settings with { LinkTypes = Settings.LinkTypes.Where(item => item.Id != id).ToArray() };
    }
}

internal sealed class SettingsCrudTestSource : ITaskerWorkspaceSource, ITaskerAdministrationSource, ITaskerSettingsCatalogEditor
{
    public SettingsCrudTestSource(SettingsCrudStore store)
    {
        Store = store;
    }

    public SettingsCrudStore Store { get; }

    public int AdminCalls { get; private set; }

    public TaskerWorkspaceSnapshot Snapshot => new(
        TaskerDaemonState.Running,
        "0.1.0",
        "build",
        "TaskerNew",
        @"D:\work\TaskerNew",
        "open",
        null,
        [new TaskerProjectSummary(Store.ProjectId, "Tasker", "v1")],
        new TaskerProjectDetails(
            Store.ProjectId,
            "Tasker",
            "v1",
            new TaskerProjectStats(1, 0, 2, 1, 1, 1, 6),
            []),
        null,
        new TaskerTaskListData([], [], [], []));

    public Task<TaskerWorkspaceSnapshot> RefreshAsync(
        string? preferredWorkspacePath,
        Guid? preferredProjectId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Snapshot);

    public Task<TaskerProjectSettings?> GetProjectSettingsAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<TaskerProjectSettings?>(Store.Load());

    public Task<TaskerAdminData?> GetAdminDataAsync(string workspaceKey, CancellationToken cancellationToken = default)
    {
        AdminCalls++;
        return Task.FromResult<TaskerAdminData?>(null);
    }


    public Task<TaskerAdminUser> CreateAgentAsync(string workspaceKey, string username, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<TaskerAdminUser> UpdateAgentAsync(string workspaceKey, Guid agentId, string? username, TaskerUserRights? rights, string version, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task DeleteAgentAsync(string workspaceKey, Guid agentId, string version, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<TaskerIssuedAgentToken> CreateAgentTokenAsync(string workspaceKey, Guid agentId, string name, DateTimeOffset? expiresAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task RevokeAgentTokenAsync(string workspaceKey, Guid agentId, Guid tokenId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<TaskerAdminUser> UpdateUserAsync(string workspaceKey, Guid userId, string? username, string? email, string version, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task ChangeUserPasswordAsync(string workspaceKey, Guid userId, string? currentPassword, string newPassword, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<TaskerSettingsStatus> CreateStatusAsync(
        string workspaceKey, Guid projectId, TaskerSettingsStatusEdit input, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.CreateStatus(input));

    public Task<TaskerSettingsStatus> UpdateStatusAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsStatusEdit input, string version, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.UpdateStatus(id, input, version));

    public Task DeleteStatusAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default)
    {
        Store.DeleteStatus(id, version);
        return Task.CompletedTask;
    }

    public Task<TaskerSettingsStatusSet> CreateStatusSetAsync(
        string workspaceKey, Guid projectId, TaskerSettingsStatusSetEdit input, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.CreateStatusSet(input));

    public Task<TaskerSettingsStatusSet> UpdateStatusSetAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsStatusSetEdit input, string version, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.UpdateStatusSet(id, input, version));

    public Task DeleteStatusSetAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default)
    {
        Store.DeleteStatusSet(id, version);
        return Task.CompletedTask;
    }

    public Task<TaskerSettingsTaskType> CreateTaskTypeAsync(
        string workspaceKey, Guid projectId, TaskerSettingsTaskTypeEdit input, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.CreateTaskType(input));

    public Task<TaskerSettingsTaskType> UpdateTaskTypeAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsTaskTypeEdit input, string version, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.UpdateTaskType(id, input, version));

    public Task DeleteTaskTypeAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default)
    {
        Store.DeleteTaskType(id, version);
        return Task.CompletedTask;
    }

    public Task<TaskerSettingsSeries> CreateSeriesAsync(
        string workspaceKey, Guid projectId, TaskerSettingsSeriesEdit input, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.CreateSeries(input));

    public Task<TaskerSettingsSeries> UpdateSeriesAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsSeriesEdit input, string version, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.UpdateSeries(id, input, version));

    public Task DeleteSeriesAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default)
    {
        Store.DeleteSeries(id, version);
        return Task.CompletedTask;
    }

    public Task<TaskerSettingsField> CreateFieldAsync(
        string workspaceKey, Guid projectId, TaskerSettingsFieldEdit input, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.CreateField(input));

    public Task<TaskerSettingsField> UpdateFieldAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsFieldEdit input, string version, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.UpdateField(id, input, version));

    public Task DeleteFieldAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default)
    {
        Store.DeleteField(id, version);
        return Task.CompletedTask;
    }

    public Task<TaskerSettingsEnum> CreateEnumAsync(
        string workspaceKey, Guid projectId, TaskerSettingsEnumEdit input, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.CreateEnum(input));

    public Task<TaskerSettingsEnum> UpdateEnumAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsEnumEdit input, string version, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.UpdateEnum(id, input, version));

    public Task DeleteEnumAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default)
    {
        Store.DeleteEnum(id, version);
        return Task.CompletedTask;
    }

    public Task<TaskerSettingsLinkType> CreateLinkTypeAsync(
        string workspaceKey, Guid projectId, TaskerSettingsLinkTypeEdit input, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.CreateLinkType(input));

    public Task<TaskerSettingsLinkType> UpdateLinkTypeAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsLinkTypeEdit input, string version, CancellationToken cancellationToken = default) =>
        Task.FromResult(Store.UpdateLinkType(id, input, version));

    public Task DeleteLinkTypeAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default)
    {
        Store.DeleteLinkType(id, version);
        return Task.CompletedTask;
    }
}
