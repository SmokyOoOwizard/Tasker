using Autofac;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tasker.Core;
using Tasker.Core.Agents;
using Tasker.Core.Boards;
using Tasker.Core.Comments;
using Tasker.Core.Dto;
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
using Tasker.Storage.Files;
using Xunit;

namespace Tasker.Tests;

/// <summary>Автор задачи и поле типа «Персона» на сервисах ядра, одинаково для файлов и БД.</summary>
public abstract class TaskAuthorPersonContract : IAsyncLifetime
{
    private sealed class AsUser(Guid? id) : ICurrentUser
    {
        public Guid? Id => id;
    }

    protected sealed record Setup(Guid Project, Guid Status, Guid Type, Guid Creator, Guid Alice, Guid Bob, Guid Carol);

    protected abstract bool Server { get; }
    protected abstract Task<T> Run<T>(Func<ILifetimeScope, Task<T>> action);

    public abstract Task InitializeAsync();
    public abstract Task DisposeAsync();

    protected CoreServices Core(ILifetimeScope scope, Guid? user) => new(
        new StorageSet(
            scope.Resolve<IProjectStorage>(), scope.Resolve<ITaskStorage>(), scope.Resolve<IStatusStorage>(), scope.Resolve<IStatusSetStorage>(),
            scope.Resolve<ITaskTypeStorage>(), scope.Resolve<ISeriesStorage>(), scope.Resolve<IWriteScope>(), scope.Resolve<ILinkTypeStorage>(),
            scope.Resolve<IFieldStorage>(), scope.Resolve<IFieldEnumStorage>(), scope.Resolve<IBoardStorage>(), scope.Resolve<IUserStorage>(),
            scope.Resolve<IEditLockStorage>(), scope.Resolve<ITaskCommentStorage>(), scope.ResolveOptional<IAgentTokenStorage>()),
        new AsUser(user), new OpenProjectAccess(), new UserOptions(false),
        members: scope.ResolveOptional<IProjectMemberStorage>());

    protected async Task<Setup> NewSetup() => await Run(async scope =>
    {
        var project = Guid.NewGuid();
        var status = Guid.NewGuid();
        var set = Guid.NewGuid();
        var type = Guid.NewGuid();
        var at = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        await scope.Resolve<IProjectStorage>().Add(new Project { Id = project, Name = "P" + project.ToString("N")[..6], CreatedAt = at, Version = "" });
        await scope.Resolve<IStatusStorage>().Add(new Status { Id = status, ProjectId = project, Name = "Open", Color = "#000000", Version = "" });
        await scope.Resolve<IStatusSetStorage>().Add(new StatusSet { Id = set, ProjectId = project, Name = "S", StatusIds = [status], Version = "" });
        await scope.Resolve<ITaskTypeStorage>().Add(new TaskType { Id = type, ProjectId = project, Name = "T", StatusSetId = set, Version = "" });

        var users = scope.Resolve<IUserStorage>();
        var creator = Guid.NewGuid();
        var alice = Guid.NewGuid();
        var bob = Guid.NewGuid();
        var carol = Guid.NewGuid();
        foreach (var (id, name) in new[] { (creator, "creator"), (alice, "alice"), (bob, "bob"), (carol, "carol") })
            await users.Add(new User { Id = id, Username = name + id.ToString("N")[..6], IsAdmin = false, CreatedAt = at, Version = "" }, null);

        if (scope.ResolveOptional<IProjectMemberStorage>() is { } members)
        {
            await members.Add(project, creator);
            await members.Add(project, alice);
            await members.Add(project, bob);
        }
        return new Setup(project, status, type, creator, alice, bob, carol);
    });

    protected static async Task<FieldDefinition> AddField(
        ILifetimeScope scope, CoreServices core, Setup s, string name, FieldType type, bool multiple = false, bool required = false)
    {
        var field = await core.Fields.Create(s.Project, new CreateField(name, type, multiple ? true : null, null));
        var taskType = (await scope.Resolve<ITaskTypeStorage>().GetById(s.Project, s.Type))!;
        await core.TaskTypes.Update(s.Project, s.Type,
            new UpdateTaskType(null, null, taskType.Version, [.. taskType.Fields, new TaskTypeField(field.Id, required)]));
        return field;
    }

    protected static TaskFieldChanges Set(FieldDefinition field, params string[] values) =>
        new() { Values = [new TaskFieldValueInput(field.Id, values)] };

    private static string UserName(Setup s, Guid id) =>
        id == s.Creator ? "creator" : id == s.Alice ? "alice" : id == s.Bob ? "bob" : "carol";

    [Fact]
    public async Task Created_by_is_the_current_user_and_does_not_change()
    {
        var s = await NewSetup();
        await Run(async scope =>
        {
            var byCreator = await Core(scope, s.Creator).Tasks.Create(s.Project, new CreateTask("One", null, s.Type, null));
            var byAlice = await Core(scope, s.Alice).Tasks.Create(s.Project, new CreateTask("Two", null, s.Type, null));
            Assert.Equal(s.Creator, byCreator.CreatedBy);
            Assert.Equal(s.Alice, byAlice.CreatedBy);

            var edited = await Core(scope, s.Bob).Tasks.Update(s.Project, byCreator.Id,
                new UpdateTask("One changed", null, null, null, byCreator.Version));
            Assert.Equal(s.Creator, edited!.CreatedBy);
            Assert.Equal("One changed", edited.Title);
            return 0;
        });
    }

    [Fact]
    public async Task Deleting_the_creator_keeps_created_by_as_history()
    {
        var s = await NewSetup();
        await Run(async scope =>
        {
            var core = Core(scope, s.Creator);
            var task = await core.Tasks.Create(s.Project, new CreateTask("One", null, s.Type, null));
            var creator = (await scope.Resolve<IUserStorage>().GetById(s.Creator))!;
            Assert.True(await core.Users.Delete(s.Creator, creator.Version));
            var after = await scope.Resolve<ITaskStorage>().GetById(s.Project, task.Id);
            Assert.Equal(s.Creator, after!.CreatedBy);
            return 0;
        });
    }

    [Fact]
    public async Task Person_field_resolves_user_names_to_ids_and_shows_user_names_as_texts()
    {
        var s = await NewSetup();
        await Run(async scope =>
        {
            var core = Core(scope, s.Creator);
            var field = await AddField(scope, core, s, "Reviewer", FieldType.Person);
            var created = await core.Tasks.Create(s.Project, new CreateTask("T", null, s.Type, null, Fields: Set(field, "alice" + s.Alice.ToString("N")[..6])));
            var view = (await core.Tasks.GetFields(s.Project, created))!.Single();
            Assert.Equal(FieldType.Person, view.Type);
            Assert.Equal([s.Alice.ToString("D")], view.Values);
            Assert.Equal(["alice" + s.Alice.ToString("N")[..6]], view.Texts);

            var edited = await core.Tasks.Update(s.Project, created.Id, new UpdateTask(null, null, null, null, created.Version,
                Set(field, "bob" + s.Bob.ToString("N")[..6])));
            var editedView = (await core.Tasks.GetFields(s.Project, edited!))!.Single();
            Assert.Equal([s.Bob.ToString("D")], editedView.Values);
            Assert.Equal(["bob" + s.Bob.ToString("N")[..6]], editedView.Texts);

            var cleared = await core.Tasks.Update(s.Project, edited!.Id, new UpdateTask(null, null, null, null, edited.Version, Set(field)));
            Assert.Empty((await core.Tasks.GetFields(s.Project, cleared!))!.Single().Values);
            return 0;
        });
    }

    [Fact]
    public async Task Person_field_supports_multiple_values_and_required()
    {
        var s = await NewSetup();
        await Run(async scope =>
        {
            var core = Core(scope, s.Creator);
            var field = await AddField(scope, core, s, "Reviewers", FieldType.Person, multiple: true, required: true);
            var error = await Assert.ThrowsAsync<TaskerRequiredFieldsException>(() =>
                core.Tasks.Create(s.Project, new CreateTask("No reviewer", null, s.Type, null)));
            Assert.Equal(["Reviewers"], error.FieldNames);

            var created = await core.Tasks.Create(s.Project, new CreateTask("T", null, s.Type, null,
                Fields: Set(field, "alice" + s.Alice.ToString("N")[..6], s.Bob.ToString("D"))));
            var view = (await core.Tasks.GetFields(s.Project, created))!.Single();
            Assert.Equal([s.Alice.ToString("D"), s.Bob.ToString("D")], view.Values);
            Assert.Equal(["alice" + s.Alice.ToString("N")[..6], "bob" + s.Bob.ToString("N")[..6]], view.Texts);

            await Assert.ThrowsAsync<TaskerRequiredFieldsException>(() => core.Tasks.Update(s.Project, created.Id,
                new UpdateTask(null, null, null, null, created.Version, Set(field))));
            return 0;
        });
    }

    [Fact]
    public async Task Person_field_rejects_unknown_users_and_non_members()
    {
        var s = await NewSetup();
        await Run(async scope =>
        {
            var core = Core(scope, s.Creator);
            var field = await AddField(scope, core, s, "Reviewer", FieldType.Person);

            var missing = await Assert.ThrowsAsync<TaskerValidationException>(() =>
                core.Tasks.Create(s.Project, new CreateTask("Bad", null, s.Type, null, Fields: Set(field, "nobody"))) );
            Assert.Equal("fieldValue.personNotFound", missing.Error.Code);

            if (Server)
            {
                var notMember = await Assert.ThrowsAsync<TaskerValidationException>(() =>
                    core.Tasks.Create(s.Project, new CreateTask("Bad", null, s.Type, null, Fields: Set(field, "carol" + s.Carol.ToString("N")[..6]))));
                Assert.Equal("fieldValue.personNotMember", notMember.Error.Code);
            }
            else
            {
                var local = await core.Tasks.Create(s.Project, new CreateTask("Local", null, s.Type, null,
                    Fields: Set(field, "carol" + s.Carol.ToString("N")[..6])));
                Assert.Equal([s.Carol.ToString("D")], (await core.Tasks.GetFields(s.Project, local))!.Single().Values);
            }

            var badFilter = await Assert.ThrowsAsync<TaskerValidationException>(() =>
                core.Tasks.ParseFieldFilters(s.Project, ["Reviewer=nobody"]));
            Assert.Equal("fieldValue.personNotFound", badFilter.Error.Code);
            return 0;
        });
    }

    [Fact]
    public async Task Person_field_filters_by_name_or_id_and_in_the_query_language()
    {
        var s = await NewSetup();
        await Run(async scope =>
        {
            var core = Core(scope, s.Creator);
            var field = await AddField(scope, core, s, "Reviewer", FieldType.Person);
            var aliceTask = await core.Tasks.Create(s.Project, new CreateTask("Alice task", null, s.Type, null,
                Fields: Set(field, "alice" + s.Alice.ToString("N")[..6])));
            await core.Tasks.Create(s.Project, new CreateTask("Bob task", null, s.Type, null,
                Fields: Set(field, "bob" + s.Bob.ToString("N")[..6])));
            await core.Tasks.Create(s.Project, new CreateTask("None task", null, s.Type, null));

            var byName = await core.Tasks.List(s.Project, null, ["Reviewer=alice" + s.Alice.ToString("N")[..6]], new Page(0, Page.DefaultLimit));
            Assert.Equal([aliceTask.Id], byName.Data.Select(x => x.Id).ToArray());
            var byId = await core.Tasks.List(s.Project, null, ["Reviewer=" + s.Alice.ToString("D")], new Page(0, Page.DefaultLimit));
            Assert.Equal(1, byId.TotalCount);

            var byQuery = await core.Tasks.List(s.Project, null, null, new Page(0, Page.DefaultLimit),
                query: $".Field.Reviewer == \"alice{s.Alice.ToString("N")[..6]}\"");
            Assert.Equal([aliceTask.Id], byQuery.Data.Select(x => x.Id).ToArray());
            return 0;
        });
    }

    [Fact]
    public async Task Deleting_or_removing_a_user_clears_their_person_field_values_but_not_created_by()
    {
        var s = await NewSetup();
        await Run(async scope =>
        {
            var core = Core(scope, s.Creator);
            var field = await AddField(scope, core, s, "Reviewers", FieldType.Person, multiple: true);
            var task = await core.Tasks.Create(s.Project, new CreateTask("T", null, s.Type, null,
                Fields: Set(field, s.Alice.ToString("D"), s.Bob.ToString("D"))));

            var alice = (await scope.Resolve<IUserStorage>().GetById(s.Alice))!;
            Assert.True(await core.Users.Delete(s.Alice, alice.Version));
            var afterDelete = (await core.Tasks.GetFields(s.Project, task.Id))!.Single();
            Assert.Equal([s.Bob.ToString("D")], afterDelete.Values);
            Assert.Equal(s.Creator, (await scope.Resolve<ITaskStorage>().GetById(s.Project, task.Id))!.CreatedBy);

            if (Server)
            {
                var members = scope.Resolve<IProjectMemberStorage>();
                var removals = new ProjectMemberService(members, scope.Resolve<IUserStorage>(), core.Users, core.Tasks);
                Assert.True(await removals.Remove(s.Project, s.Bob));
                Assert.Empty((await core.Tasks.GetFields(s.Project, task.Id))!.Single().Values);
            }
            return 0;
        });
    }

    [Fact]
    public async Task Person_field_can_be_an_own_field_and_converted_from_a_string_field()
    {
        var s = await NewSetup();
        await Run(async scope =>
        {
            var core = Core(scope, s.Creator);
            var own = await core.Tasks.Create(s.Project, new CreateTask("Own", null, s.Type, null,
                Fields: new TaskFieldChanges { NewOwnFields = [new NewOwnField("Owner", FieldType.Person, ["alice" + s.Alice.ToString("N")[..6]])] }));
            var ownView = (await core.Tasks.GetFields(s.Project, own))!.Single(x => x.Name == "Owner");
            Assert.Equal([s.Alice.ToString("D")], ownView.Values);
            Assert.Equal(["alice" + s.Alice.ToString("N")[..6]], ownView.Texts);

            var text = await AddField(scope, core, s, "FromText", FieldType.String);
            var withText = await core.Tasks.Create(s.Project, new CreateTask("Text", null, s.Type, null,
                Fields: Set(text, "bob" + s.Bob.ToString("N")[..6])));
            var converted = (await core.Fields.Update(s.Project, text.Id, new UpdateField(null, text.Version, Type: FieldType.Person)))!;
            var convertedView = (await core.Tasks.Describe(s.Project, withText.Id))!.FieldViews.Single(x => x.Name == "FromText");
            Assert.Equal(FieldType.Person, convertedView.Type);
            Assert.Equal([s.Bob.ToString("D")], convertedView.Values);
            Assert.Equal(["bob" + s.Bob.ToString("N")[..6]], convertedView.Texts);

            var back = (await core.Fields.Update(s.Project, text.Id, new UpdateField(null, converted.Version, Type: FieldType.String)))!;
            Assert.Equal(FieldType.String, back.Type);
            Assert.Equal(["bob" + s.Bob.ToString("N")[..6]], (await core.Tasks.Describe(s.Project, withText.Id))!.FieldViews.Single(x => x.Name == "FromText").Values);
            return 0;
        });
    }
}

public sealed class TaskAuthorPersonFilesTests : TaskAuthorPersonContract
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "tasker-tests-" + Guid.NewGuid().ToString("N"));
    private IContainer _container = null!;

    protected override bool Server => false;

    public override Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        var builder = new ContainerBuilder();
        builder.RegisterGeneric(typeof(NullLogger<>)).As(typeof(ILogger<>)).SingleInstance();
        builder.RegisterModule(new FileStorageModule(_root));
        _container = builder.Build();
        return Task.CompletedTask;
    }

    public override async Task DisposeAsync()
    {
        await _container.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    protected override async Task<T> Run<T>(Func<ILifetimeScope, Task<T>> action)
    {
        await using var scope = _container.BeginLifetimeScope();
        return await action(scope);
    }

    [Fact]
    public async Task Person_values_are_stored_in_the_task_file_as_user_ids()
    {
        var s = await NewSetup();
        await Run(async scope =>
        {
            var core = Core(scope, s.Creator);
            var field = await AddField(scope, core, s, "Reviewer", FieldType.Person);
            var task = await core.Tasks.Create(s.Project, new CreateTask("T", null, s.Type, null,
                Fields: Set(field, "alice" + s.Alice.ToString("N")[..6])));
            var file = Directory.GetFiles(Path.Combine(ProjectPaths.Folder(_root, s.Project), "tasks"), "*.yaml").Single();
            var text = await File.ReadAllTextAsync(file);
            Assert.Contains(s.Alice.ToString("D"), text);
            Assert.Contains(field.Id.ToString("D"), text);
            return task.Id;
        });
    }
}

public sealed class TaskAuthorPersonDbTests : TaskAuthorPersonContract
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "tasker-tests-" + Guid.NewGuid().ToString("N"));
    private IContainer _container = null!;

    protected override bool Server => true;

    private string DbFile => Path.Combine(_root, "tasker.db");

    public override async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        _container = Open();
        await _container.Resolve<IStorageLifecycle>().Start(default);
    }

    private IContainer Open()
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule(new DbStorageModule(new DbConfigs { SqliteFile = DbFile }));
        return builder.Build();
    }

    public override async Task DisposeAsync()
    {
        await _container.DisposeAsync();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    protected override async Task<T> Run<T>(Func<ILifetimeScope, Task<T>> action)
    {
        await using var scope = _container.BeginLifetimeScope();
        return await action(scope);
    }

    [Fact]
    public async Task An_existing_database_gets_the_created_by_column_on_start()
    {
        var s = await NewSetup();
        var old = await Run(scope => Core(scope, s.Creator).Tasks.Create(s.Project, new CreateTask("Old", null, s.Type, null)));
        await _container.DisposeAsync();
        SqliteConnection.ClearAllPools();

        await using (var connection = new SqliteConnection($"Data Source={DbFile}"))
        {
            await connection.OpenAsync();
            await using var drop = connection.CreateCommand();
            drop.CommandText = "ALTER TABLE \"tasks\" DROP COLUMN \"CreatedBy\";";
            await drop.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();

        _container = Open();
        await _container.Resolve<IStorageLifecycle>().Start(default);
        await using var scope = _container.BeginLifetimeScope();
        var after = await scope.Resolve<ITaskStorage>().GetById(s.Project, old.Id);
        Assert.NotNull(after);
        Assert.Null(after!.CreatedBy);
    }
}
