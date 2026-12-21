using Autofac;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tasker.Core;
using Tasker.Core.Agents;
using Tasker.Core.Boards;
using Tasker.Core.Comments;
using Tasker.Core.Fields;
using Tasker.Core.Links;
using Tasker.Core.Locks;
using Tasker.Core.Projects;
using Tasker.Core.Statuses;
using Tasker.Core.Tasks;
using Tasker.Core.TaskSeries;
using Tasker.Core.Users;
using Tasker.Storage.Db;
using Tasker.Storage.Db.Configs.Tasker;
using Xunit;

namespace Tasker.Tests;

public class PostgresSeriesTests
{
    private sealed class Nobody : ICurrentUser
    {
        public Guid? Id => null;
    }

    private static IContainer Open(string connection)
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule(new CoreModule());
        builder.RegisterGeneric(typeof(NullLogger<>)).As(typeof(ILogger<>)).SingleInstance();
        builder.RegisterInstance(new UserOptions(RequireCredentials: false));
        builder.RegisterType<OpenProjectAccess>().As<IProjectAccess>().SingleInstance();
        builder.RegisterType<Nobody>().As<ICurrentUser>().SingleInstance();
        builder.RegisterModule(new DbStorageModule(new DbConfigs { PostgresConnectionString = connection }));
        return builder.Build();
    }

    private static CoreServices Core(ILifetimeScope scope) => new(
        new StorageSet(
            scope.Resolve<IProjectStorage>(), scope.Resolve<ITaskStorage>(), scope.Resolve<IStatusStorage>(), scope.Resolve<IStatusSetStorage>(),
            scope.Resolve<ITaskTypeStorage>(), scope.Resolve<ISeriesStorage>(), scope.Resolve<IWriteScope>(), scope.Resolve<ILinkTypeStorage>(),
            scope.Resolve<IFieldStorage>(), scope.Resolve<IFieldEnumStorage>(), scope.Resolve<IBoardStorage>(), scope.Resolve<IUserStorage>(),
            scope.Resolve<IEditLockStorage>(), scope.Resolve<ITaskCommentStorage>(), scope.ResolveOptional<IAgentTokenStorage>()),
        new Nobody(), new OpenProjectAccess(), new UserOptions(RequireCredentials: false),
        members: scope.ResolveOptional<IProjectMemberStorage>());

    private static async Task<(Guid Project, Guid Type, Guid Status)> SeedAsync(ILifetimeScope scope)
    {
        var project = Guid.NewGuid();
        var status = Guid.NewGuid();
        var set = Guid.NewGuid();
        var type = Guid.NewGuid();
        await scope.Resolve<IProjectStorage>().Add(new Project { Id = project, Name = "P" + project.ToString("N")[..8], CreatedAt = DateTimeOffset.UtcNow, Version = "" });
        await scope.Resolve<IStatusStorage>().Add(new Status { Id = status, ProjectId = project, Name = "Open", Color = "#112233", Version = "" });
        await scope.Resolve<IStatusSetStorage>().Add(new StatusSet { Id = set, ProjectId = project, Name = "Flow", StatusIds = [status], Version = "" });
        await scope.Resolve<ITaskTypeStorage>().Add(new TaskType { Id = type, ProjectId = project, Name = "Task", StatusSetId = set, Version = "" });
        return (project, type, status);
    }

    [Fact]
    public async Task Parallel_task_creation_in_one_series_gets_unique_consecutive_numbers()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        if (database is null) return;
        await using var container = Open(database.ConnectionString);
        await container.Resolve<IStorageLifecycle>().Start(default);

        Guid project;
        Guid type;
        Guid seriesId;
        await using (var setup = container.BeginLifetimeScope())
        {
            (project, type, _) = await SeedAsync(setup);
            var series = await Core(setup).Series.Create(project, new CreateSeries("Tasks", "PG"));
            seriesId = series.Id;
        }

        const int workers = 8;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, workers).Select(i => Task.Run(async () =>
        {
            await using var scope = container.BeginLifetimeScope();
            var core = Core(scope);
            await gate.Task;
            var created = await core.Tasks.Create(project, new CreateTask($"Parallel {i}", null, type, null, [seriesId]));
            return created.SeriesNumbers.Single().Number;
        })).ToArray();
        gate.SetResult();

        var numbers = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(Enumerable.Range(1, workers), numbers.Order());
        await using var verify = container.BeginLifetimeScope();
        var stored = await verify.Resolve<ITaskStorage>().GetAll(project, new TaskFilter());
        Assert.Equal(workers, stored.Length);
        Assert.Equal(Enumerable.Range(1, workers), stored.SelectMany(x => x.SeriesNumbers).Select(x => x.Number).Order());
    }

    [Fact]
    public async Task Serializable_conflict_is_retried_by_write_scope()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        if (database is null) return;
        await using var container = Open(database.ConnectionString);
        await container.Resolve<IStorageLifecycle>().Start(default);
        Guid project;
        await using (var setup = container.BeginLifetimeScope())
            (project, _, _) = await SeedAsync(setup);

        var bothRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrivals = 0;
        var attempts = new int[2];

        async Task<int> UpdateSameProject(int worker)
        {
            await using var scope = container.BeginLifetimeScope();
            var db = scope.Resolve<AppDbContext>();
            return await scope.Resolve<IWriteScope>().Exclusive(project, async () =>
            {
                attempts[worker]++;
                var row = await db.Projects.SingleAsync(x => x.Id == project);
                if (attempts[worker] == 1)
                {
                    if (Interlocked.Increment(ref arrivals) == 2) bothRead.TrySetResult();
                    await bothRead.Task.WaitAsync(TimeSpan.FromSeconds(20));
                }
                row.Name = $"retry-{worker}-{attempts[worker]}";
                await db.SaveChangesAsync();
                return attempts[worker];
            });
        }

        var result = await Task.WhenAll(UpdateSameProject(0), UpdateSameProject(1)).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Contains(result, x => x > 1);
        await using var verify = container.BeginLifetimeScope();
        var stored = await verify.Resolve<IProjectStorage>().GetById(project);
        Assert.StartsWith("retry-", stored!.Name);
    }

    [Fact]
    public async Task Deadlock_is_retried_by_write_scope()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        if (database is null) return;
        await using var container = Open(database.ConnectionString);
        await container.Resolve<IStorageLifecycle>().Start(default);
        Guid first;
        Guid second;
        await using (var setup = container.BeginLifetimeScope())
        {
            var storage = setup.Resolve<IProjectStorage>();
            first = Guid.NewGuid();
            second = Guid.NewGuid();
            await storage.Add(new Project { Id = first, Name = "First", CreatedAt = DateTimeOffset.UtcNow, Version = "" });
            await storage.Add(new Project { Id = second, Name = "Second", CreatedAt = DateTimeOffset.UtcNow, Version = "" });
        }

        var bothLockedFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrivals = 0;
        var attempts = new int[2];

        async Task<int> Swap(int worker, Guid lockFirst, Guid lockSecond)
        {
            await using var scope = container.BeginLifetimeScope();
            var db = scope.Resolve<AppDbContext>();
            return await scope.Resolve<IWriteScope>().Exclusive(first, async () =>
            {
                attempts[worker]++;
                var name = $"deadlock-{worker}-{attempts[worker]}";
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE projects SET \"Name\" = {name} WHERE \"Id\" = {lockFirst}");
                if (attempts[worker] == 1)
                {
                    if (Interlocked.Increment(ref arrivals) == 2) bothLockedFirst.TrySetResult();
                    await bothLockedFirst.Task.WaitAsync(TimeSpan.FromSeconds(20));
                }
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE projects SET \"Name\" = {name} WHERE \"Id\" = {lockSecond}");
                return attempts[worker];
            });
        }

        var result = await Task.WhenAll(Swap(0, first, second), Swap(1, second, first)).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Contains(result, x => x > 1);
        await using var verify = container.BeginLifetimeScope();
        var projects = verify.Resolve<IProjectStorage>();
        Assert.StartsWith("deadlock-", (await projects.GetById(first))!.Name);
        Assert.StartsWith("deadlock-", (await projects.GetById(second))!.Name);
    }

    [Fact]
    public async Task Cleanup_removes_a_dangling_series_reference_through_postgres_query()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        if (database is null) return;
        await using var container = Open(database.ConnectionString);
        await container.Resolve<IStorageLifecycle>().Start(default);
        await using var scope = container.BeginLifetimeScope();
        var (project, type, _) = await SeedAsync(scope);
        var core = Core(scope);
        var series = await core.Series.Create(project, new CreateSeries("Tasks", "PG"));
        var task = await core.Tasks.Create(project, new CreateTask("Orphan", null, type, null, [series.Id]));
        var storage = scope.Resolve<ITaskStorage>();
        Assert.Empty(await storage.GetWithSeriesNotIn(project, [series.Id]));

        var dangling = Guid.NewGuid();
        var changed = task with { SeriesNumbers = [..task.SeriesNumbers, new TaskSeriesNumber(dangling, 7)] };
        Assert.NotNull(await storage.Update(changed, task.Version));
        var invalid = Assert.Single(await storage.GetWithSeriesNotIn(project, [series.Id]));
        Assert.Equal(task.Id, invalid.Id);

        var report = await core.Cleanup.Run(project, new CleanupOptions());
        var change = Assert.Single(report.Changes, x => x.SeriesId == dangling);
        Assert.Equal(CleanupChangeKind.RemovedInvalidSeries, change.Kind);
        Assert.Equal(task.Id, change.TaskId);
        var after = await storage.GetById(project, task.Id);
        Assert.Equal([series.Id], after!.SeriesNumbers.Select(x => x.SeriesId));
        Assert.Empty(await storage.GetWithSeriesNotIn(project, [series.Id]));
    }
}
