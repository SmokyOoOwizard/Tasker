using Autofac;
using Tasker.Core;
using Tasker.Core.Projects;
using Tasker.Core.Statuses;
using Tasker.Core.TaskSeries;
using Tasker.Core.Tasks;
using Tasker.Storage.Db;
using Tasker.Storage.Db.Configs.Tasker;
using Xunit;

namespace Tasker.Tests;

public class MixedBatchPostgresTests
{
    private static async Task Run(Func<ILifetimeScope, Guid, Guid, Guid, Task> test)
    {
        var connection = Environment.GetEnvironmentVariable("TASKER_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connection)) return;
        var builder = new ContainerBuilder();
        builder.RegisterModule(new DbStorageModule(new DbConfigs { PostgresConnectionString = connection }));
        await using var container = builder.Build();
        await container.Resolve<IStorageLifecycle>().Start(default);
        var project = Guid.NewGuid(); var status = Guid.NewGuid(); var set = Guid.NewGuid(); var type = Guid.NewGuid();
        await using var scope = container.BeginLifetimeScope();
        await scope.Resolve<IProjectStorage>().Add(new Project { Id = project, Name = "Mixed " + project, CreatedAt = DateTimeOffset.UtcNow, Version = "" });
        await scope.Resolve<IStatusStorage>().Add(new Status { Id = status, ProjectId = project, Name = "Open", Color = "#000000", Version = "" });
        await scope.Resolve<IStatusSetStorage>().Add(new StatusSet { Id = set, ProjectId = project, Name = "Flow", StatusIds = [status], Version = "" });
        await scope.Resolve<ITaskTypeStorage>().Add(new TaskType { Id = type, ProjectId = project, Name = "Task", StatusSetId = set, Version = "" });
        await test(scope, project, type, status);
    }

    private static TaskItem NewTask(Guid project, Guid type, Guid status) => new()
    {
        Id = Guid.NewGuid(), ProjectId = project, TypeId = type, StatusId = status, Title = "Original",
        CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, Version = ""
    };

    [Fact]
    public Task Mixed_batch_commits_add_and_update() => Run(async (scope, project, type, status) =>
    {
        var storage = scope.Resolve<ITaskStorage>();
        var original = NewTask(project, type, status);
        var version = await storage.Add(original);
        var added = NewTask(project, type, status);
        var result = await storage.ApplyMixedBatch([added], [new(original with { Title = "Changed" }, version)]);
        Assert.NotNull(result);
        Assert.Single(result.Value.Added); Assert.Single(result.Value.Updated);
        await using var fresh = scope.BeginLifetimeScope();
        var verify = fresh.Resolve<ITaskStorage>();
        var changed = await verify.GetById(project, original.Id);
        Assert.Equal("Changed", changed!.Title);
        Assert.Equal(result.Value.Updated[0], changed.Version);
        Assert.Equal(result.Value.Added[0], (await verify.GetById(project, added.Id))!.Version);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Stale_version_rolls_back_batch_and_preserves_outer_work(bool outer) => Run(async (scope, project, type, status) =>
    {
        var storage = scope.Resolve<ITaskStorage>();
        var first = NewTask(project, type, status);
        var second = NewTask(project, type, status);
        var firstVersion = await storage.Add(first);
        var staleVersion = await storage.Add(second);
        var currentVersion = await storage.Update(second with { Title = "Current" }, staleVersion);
        Assert.NotNull(currentVersion);
        var added = NewTask(project, type, status);
        var prior = NewTask(project, type, status);
        var after = NewTask(project, type, status);
        async Task<bool> Batch()
        {
            if (outer) await storage.Add(prior);
            var result = await storage.ApplyMixedBatch([added],
                [new(first with { Title = "Must roll back" }, firstVersion), new(second with { Title = "Stale" }, staleVersion)]);
            Assert.Null(result);
            if (outer) await storage.Add(after);
            return true;
        }
        if (outer) await scope.Resolve<IWriteScope>().Exclusive(project, Batch);
        else await Batch();
        await using var fresh = scope.BeginLifetimeScope();
        var verify = fresh.Resolve<ITaskStorage>();
        var persistedFirst = await verify.GetById(project, first.Id);
        Assert.Equal("Original", persistedFirst!.Title);
        Assert.Equal(firstVersion, persistedFirst.Version);
        var persistedSecond = await verify.GetById(project, second.Id);
        Assert.Equal("Current", persistedSecond!.Title);
        Assert.Equal(currentVersion, persistedSecond.Version);
        Assert.Null(await verify.GetById(project, added.Id));
        if (outer)
        {
            Assert.NotNull(await verify.GetById(project, prior.Id));
            Assert.NotNull(await verify.GetById(project, after.Id));
        }
    });
}
