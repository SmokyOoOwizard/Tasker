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

public class BatchPostgresTests
{
    [Fact]
    public async Task Concurrent_batch_writes_serialize_external_id_lookup()
    {
        var connection = Environment.GetEnvironmentVariable("TASKER_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connection)) return;
        var builder = new ContainerBuilder();
        builder.RegisterModule(new DbStorageModule(new DbConfigs { PostgresConnectionString = connection }));
        await using var container = builder.Build();
        await container.Resolve<IStorageLifecycle>().Start(default);
        var project = Guid.NewGuid(); var status = Guid.NewGuid(); var set = Guid.NewGuid(); var type = Guid.NewGuid();
        await using (var setup = container.BeginLifetimeScope())
        {
            await setup.Resolve<IProjectStorage>().Add(new Project { Id = project, Name = "Batch " + project, CreatedAt = DateTimeOffset.UtcNow, Version = "" });
            await setup.Resolve<IStatusStorage>().Add(new Status { Id = status, ProjectId = project, Name = "Open", Color = "#000000", Version = "" });
            await setup.Resolve<IStatusSetStorage>().Add(new StatusSet { Id = set, ProjectId = project, Name = "Flow", StatusIds = [status], Version = "" });
            await setup.Resolve<ITaskTypeStorage>().Add(new TaskType { Id = type, ProjectId = project, Name = "Task", StatusSetId = set, Version = "" });
        }
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var workers = Enumerable.Range(0, 6).Select(_ => Task.Run(async () =>
        {
            await using var scope = container.BeginLifetimeScope();
            var storage = scope.Resolve<ITaskStorage>();
            await gate.Task;
            return await scope.Resolve<IWriteScope>().Exclusive(project, async () =>
            {
                var existing = (await storage.GetAll(project, new TaskFilter())).SingleOrDefault(t => t.ExternalId == "source-1");
                if (existing != null) return existing.Id;
                var task = new TaskItem { Id = Guid.NewGuid(), ProjectId = project, Title = "Task", TypeId = type, StatusId = status, ExternalId = "source-1", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, Version = "" };
                await storage.AddMany([task]);
                return task.Id;
            });
        })).ToArray();
        gate.SetResult();
        Assert.Single((await Task.WhenAll(workers)).Distinct());
        await using var verify = container.BeginLifetimeScope();
        Assert.Single(await verify.Resolve<ITaskStorage>().GetAll(project, new TaskFilter()));
    }
}
