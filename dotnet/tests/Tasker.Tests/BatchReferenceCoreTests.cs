using Tasker.Core.Links;
using Tasker.Core.Locks;
using Tasker.Core;
using Tasker.Core.Tasks;
using Tasker.Tests.SeriesCore;
using Xunit;

namespace Tasker.Tests;

public class BatchReferenceCoreTests
{
    private readonly SeriesEnv env = new();

    [Fact]
    public async Task Retry_checks_links_instead_of_silently_ignoring_them()
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        CreateBatchTask[] initial =
        [
            new("a", new("A", null, env.TypeId, null), [new(type.Id, "b")], "a"),
            new("b", new("B", null, env.TypeId, null), ExternalId: "b")
        ];
        var created = await env.TaskSvc.ImportBatch(env.Project, initial);
        Assert.All(created.Items, x => Assert.Equal(BatchItemStatus.Created, x.Status));
        var retry = await env.TaskSvc.ImportBatch(env.Project, initial);
        Assert.All(retry.Items, x => Assert.Equal(BatchItemStatus.Existing, x.Status));
        var missing = await env.TaskSvc.ImportBatch(env.Project,
        [
            new("a", new("A", null, env.TypeId, null), [new(type.Id, "c")], "a"),
            new("c", new("C", null, env.TypeId, null), ExternalId: "c")
        ]);
        Assert.Equal(BatchItemStatus.Existing, missing.Items[0].Status);
        Assert.Equal(BatchItemStatus.Created, missing.Items[1].Status);
        Assert.Equal(3, env.Tasks.All().Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Existing_declaration_respects_lock_and_cycle(bool dryRun)
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        var old = (await env.TaskSvc.ImportBatch(env.Project, [new("old", new("Old", null, env.TypeId, null), ExternalId: "old")])).Items[0].Task!;
        env.Editor.Holder = FakeEditor.Anna;
        await env.Locks.Acquire(LockedEntity.Task, old.Id, ErrorSubject.Task("Old"));
        env.Editor.Holder = FakeEditor.Ivan;
        var locked = await env.TaskSvc.ImportBatch(env.Project, [
            new("old", new("Old", null, env.TypeId, null), [new(type.Id, "new")], "old"),
            new("new", new("New", null, env.TypeId, null)),
            new("independent", new("Independent", null, env.TypeId, null))
        ], BatchMode.Continue, dryRun);
        Assert.Equal(BatchItemStatus.Error, locked.Items[0].Status);
        Assert.Equal(BatchItemStatus.Error, locked.Items[1].Status);
        Assert.Equal(dryRun ? BatchItemStatus.Validated : BatchItemStatus.Created, locked.Items[2].Status);
        var cycle = await env.TaskSvc.ImportBatch(env.Project, [
            new("old", new("Old", null, env.TypeId, null), [new(type.Id, "new")], "old"),
            new("new", new("New", null, env.TypeId, null), [new(type.Id, "old")])
        ], BatchMode.Atomic, dryRun);
        Assert.All(cycle.Items, x => Assert.Equal(BatchItemStatus.Error, x.Status));
        Assert.Empty(env.Get(old.Id).Links);
    }

    [Theory]
    [InlineData(BatchMode.Atomic, false, LinkDirection.Outward)]
    [InlineData(BatchMode.Continue, false, LinkDirection.Outward)]
    [InlineData(BatchMode.Atomic, true, LinkDirection.Inward)]
    [InlineData(BatchMode.Continue, true, LinkDirection.Inward)]
    public async Task Existing_row_declares_link_to_new(BatchMode mode, bool dryRun, LinkDirection direction)
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        var old = (await env.TaskSvc.ImportBatch(env.Project, [new("old", new("Old", null, env.TypeId, null), ExternalId: "old")])).Items[0].Task!;
        CreateBatchTask[] batch = [
            new("old", new("Ignored", null, env.TypeId, null), [new(type.Id, "new", direction)], "old"),
            new("new", new("New", null, env.TypeId, null), ExternalId: "new")
        ];
        var result = await env.TaskSvc.ImportBatch(env.Project, batch, mode, dryRun);
        Assert.Equal(BatchItemStatus.Existing, result.Items[0].Status);
        Assert.Equal(dryRun ? BatchItemStatus.Validated : BatchItemStatus.Created, result.Items[1].Status);
        if (direction == LinkDirection.Outward && !dryRun)
            Assert.Equal(result.Items[1].Task!.Id, Assert.Single(env.Get(old.Id).Links).TargetId);
        if (direction == LinkDirection.Inward)
            Assert.Equal(old.Id, Assert.Single(result.Items[1].Task!.Links).TargetId);
        if (dryRun) Assert.Single(env.Tasks.All());
        else Assert.All((await env.TaskSvc.ImportBatch(env.Project, batch, mode)).Items, x => Assert.Equal(BatchItemStatus.Existing, x.Status));
    }

    [Theory]
    [InlineData(BatchMode.Atomic)]
    [InlineData(BatchMode.Continue)]
    public async Task External_id_import_is_refused_when_existing_tasks_are_unreadable(BatchMode mode)
    {
        env.Tasks.UnreadableFiles = 1;
        var error = await Assert.ThrowsAsync<TaskerValidationException>(() => env.TaskSvc.ImportBatch(env.Project,
            [new("ref", new("A", null, env.TypeId, null), ExternalId: "source")], mode));
        Assert.Contains("unreadable", error.Message);
        Assert.Empty(env.Tasks.All());
    }

    [Theory]
    [InlineData(BatchMode.Atomic)]
    [InlineData(BatchMode.Continue)]
    public async Task New_source_links_to_external_id_match_without_changing_existing(BatchMode mode)
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        var first = await env.TaskSvc.ImportBatch(env.Project,
            [new("old", new("Old", null, env.TypeId, null), ExternalId: "old")]);
        var old = first.Items[0].Task!;
        var result = await env.TaskSvc.ImportBatch(env.Project,
        [
            new("old", new("Ignored", null, env.TypeId, null), ExternalId: "old"),
            new("new", new("New", null, env.TypeId, null), [new(type.Id, "old")], "new")
        ], mode);
        Assert.Equal(BatchItemStatus.Existing, result.Items[0].Status);
        Assert.Equal(BatchItemStatus.Created, result.Items[1].Status);
        Assert.Equal(new TaskLink(type.Id, old.Id), Assert.Single(result.Items[1].Task!.Links));
        Assert.Empty(env.Get(old.Id).Links);
        Assert.Equal(old.Version, env.Get(old.Id).Version);
    }

    [Theory]
    [InlineData(BatchMode.Atomic)]
    [InlineData(BatchMode.Continue)]
    public async Task Existing_source_is_updated_with_link_to_new_task(BatchMode mode)
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        await env.TaskSvc.ImportBatch(env.Project, [new("old", new("Old", null, env.TypeId, null), ExternalId: "old")]);
        var result = await env.TaskSvc.ImportBatch(env.Project,
        [
            new("old", new("Ignored", null, env.TypeId, null), ExternalId: "old"),
            new("new", new("New", null, env.TypeId, null), [new(type.Id, "old", LinkDirection.Inward)])
        ], mode);
        Assert.Equal(BatchItemStatus.Created, result.Items[1].Status);
        Assert.Equal(2, env.Tasks.All().Length);
        Assert.Equal(result.Items[1].Task!.Id, Assert.Single(env.Get(result.Items[0].Task!.Id).Links).TargetId);
    }

    [Fact]
    public async Task Locked_existing_target_is_not_modified_and_inward_link_is_rejected()
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        var original = (await env.TaskSvc.ImportBatch(env.Project, [new("old", new("Old", null, env.TypeId, null), ExternalId: "old")])).Items[0].Task!;
        env.Editor.Holder = FakeEditor.Anna;
        await env.Locks.Acquire(LockedEntity.Task, original.Id, ErrorSubject.Task("Old"));
        env.Editor.Holder = FakeEditor.Ivan;
        var result = await env.TaskSvc.ImportBatch(env.Project,
        [
            new("old", new("Old", null, env.TypeId, null), ExternalId: "old"),
            new("allowed", new("Allowed", null, env.TypeId, null), [new(type.Id, "old")]),
            new("rejected", new("Rejected", null, env.TypeId, null), [new(type.Id, "old", LinkDirection.Inward)])
        ], BatchMode.Continue);
        Assert.Equal(BatchItemStatus.Error, result.Items[1].Status); // same graph component
        Assert.Equal(BatchItemStatus.Error, result.Items[2].Status);
        Assert.Equal(original.Version, env.Get(original.Id).Version);
        Assert.Empty(env.Get(original.Id).Links);
    }

    [Fact]
    public async Task Continue_links_forward_and_rejects_failed_components()
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        var result = await env.TaskSvc.ImportBatch(env.Project,
        [
            new("a", new("A", null, env.TypeId, null)),
            new("b", new("B", null, env.TypeId, null), [new(type.Id, "a")]),
            new("bad", new(" ", null, env.TypeId, null)),
            new("c", new("C", null, env.TypeId, null), [new(type.Id, "bad")]),
            new("d", new("D", null, env.TypeId, null), [new(type.Id, "later")]),
            new("later", new("Later", null, env.TypeId, null))
        ], BatchMode.Continue);
        Assert.Equal(new[] { BatchItemStatus.Created, BatchItemStatus.Created, BatchItemStatus.Error, BatchItemStatus.Error, BatchItemStatus.Created, BatchItemStatus.Created }, result.Items.Select(x => x.Status));
        Assert.Equal(result.Items[0].Task!.Id, Assert.Single(result.Items[1].Task!.Links).TargetId);
        Assert.Equal(result.Items[5].Task!.Id, Assert.Single(result.Items[4].Task!.Links).TargetId);
        Assert.Equal(4, env.Tasks.All().Count());
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Continue_rejects_cyclic_component_but_processes_independent_rows(bool dryRun)
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        var result = await env.TaskSvc.ImportBatch(env.Project,
        [
            new("a", new("A", null, env.TypeId, null), [new(type.Id, "b")]),
            new("b", new("B", null, env.TypeId, null), [new(type.Id, "a")]),
            new("c", new("C", null, env.TypeId, null), [new(type.Id, "d")]),
            new("d", new("D", null, env.TypeId, null))
        ], BatchMode.Continue, dryRun);
        Assert.All(result.Items.Take(2), x => { Assert.Equal(BatchItemStatus.Error, x.Status); Assert.Contains("Component", x.Error); });
        Assert.All(result.Items.Skip(2), x => Assert.Equal(dryRun ? BatchItemStatus.Validated : BatchItemStatus.Created, x.Status));
        Assert.Equal(result.Items[3].Task!.Id, Assert.Single(result.Items[2].Task!.Links).TargetId);
        Assert.Equal(dryRun ? 0 : 2, env.Tasks.All().Length);
    }

    [Fact]
    public async Task Preflight_error_rejects_connected_new_row_even_when_error_is_the_source()
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        var result = await env.TaskSvc.ImportBatch(env.Project,
        [
            new("bad", new("Bad", null, env.TypeId, null), [new(type.Id, "later")], " "),
            new("later", new("Later", null, env.TypeId, null)),
            new("independent", new("Independent", null, env.TypeId, null))
        ], BatchMode.Continue);
        Assert.Equal(BatchItemStatus.Error, result.Items[0].Status);
        Assert.Equal(BatchItemStatus.Error, result.Items[1].Status);
        Assert.Contains("row 0", result.Items[1].Error);
        Assert.Equal(BatchItemStatus.Created, result.Items[2].Status);
        Assert.Single(env.Tasks.All());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_existing_connects_all_neighbours_independent_of_order(bool reverse)
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        await env.TaskSvc.ImportBatch(env.Project, [new("old", new("Old", null, env.TypeId, null), ExternalId: "old")]);
        var rows = new CreateBatchTask[] {
            new("old", new("Old", null, env.TypeId, null), [new(type.Id, "a"), new(type.Id, "missing")], "old"),
            new("a", new("A", null, env.TypeId, null)),
            new("b", new("B", null, env.TypeId, null), [new(type.Id, "old")]),
            new("ind", new("Independent", null, env.TypeId, null))
        };
        var result = await env.TaskSvc.ImportBatch(env.Project, reverse ? rows.Reverse().ToArray() : rows, BatchMode.Continue);
        Assert.All(result.Items.Where(x => x.Ref != "ind"), x => Assert.Equal(BatchItemStatus.Error, x.Status));
        Assert.Equal(BatchItemStatus.Created, result.Items.Single(x => x.Ref == "ind").Status);
    }

    [Theory]
    [InlineData(BatchMode.Atomic)]
    [InlineData(BatchMode.Continue)]
    public async Task Old_cycle_does_not_reject_independent_edge(BatchMode mode)
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        var old = await env.TaskSvc.ImportBatch(env.Project, [new("x", new("X", null, env.TypeId, null)), new("y", new("Y", null, env.TypeId, null))]);
        var x = old.Items[0].Task!; var y = old.Items[1].Task!;
        env.Tasks.Touch(x.Id, t => t with { Links = [new(type.Id, y.Id)] });
        env.Tasks.Touch(y.Id, t => t with { Links = [new(type.Id, x.Id)] });
        var result = await env.TaskSvc.ImportBatch(env.Project, [new("a", new("A", null, env.TypeId, null), [new(type.Id, "b")]), new("b", new("B", null, env.TypeId, null))], mode);
        Assert.All(result.Items, r => Assert.Equal(BatchItemStatus.Created, r.Status));
    }

    [Theory]
    [InlineData(BatchMode.Atomic)]
    [InlineData(BatchMode.Continue)]
    public async Task Dry_run_returns_virtual_existing_links_without_writing(BatchMode mode)
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        var old = (await env.TaskSvc.ImportBatch(env.Project, [new("old", new("Old", null, env.TypeId, null), ExternalId: "old")])).Items[0].Task!;
        var result = await env.TaskSvc.ImportBatch(env.Project, [new("old", new("Old", null, env.TypeId, null), [new(type.Id, "new")], "old"), new("new", new("New", null, env.TypeId, null))], mode, true);
        Assert.Equal(result.Items[1].Task!.Id, Assert.Single(result.Items[0].Task!.Links).TargetId);
        Assert.Empty(env.Get(old.Id).Links);
    }

    [Theory]
    [InlineData(BatchMode.Atomic)]
    [InlineData(BatchMode.Continue)]
    public async Task Link_limit_applies_to_original_rows_not_translated_links(BatchMode mode)
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        var olds = Enumerable.Range(0, 101).Select(i => new CreateBatchTask($"o{i}", new($"Old {i}", null, env.TypeId, null), ExternalId: $"id{i}")).ToArray();
        await env.TaskSvc.ImportBatch(env.Project, olds);
        var rows = olds.Select(x => x with { Links = [new(type.Id, "new")] }).Append(new CreateBatchTask("new", new("New", null, env.TypeId, null))).ToArray();
        var result = await env.TaskSvc.ImportBatch(env.Project, rows, mode);
        Assert.Equal(BatchItemStatus.Created, result.Items[^1].Status);
        Assert.All(result.Items.Take(101), x => Assert.Equal(BatchItemStatus.Existing, x.Status));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failure_crosses_existing_declaration_chain(bool reverse)
    {
        var type = (await env.LinkTypeSvc.Find(env.Project, "Blocks"))!;
        await env.TaskSvc.ImportBatch(env.Project, [
            new("a", new("A", null, env.TypeId, null), ExternalId: "a"),
            new("b", new("B", null, env.TypeId, null), [new(type.Id, "c")], "b"),
            new("c", new("C", null, env.TypeId, null), ExternalId: "c")]);
        var rows = new CreateBatchTask[] {
            new("a", new("A", null, env.TypeId, null), [new(type.Id, "b"), new(type.Id, "missing")], "a"),
            new("b", new("B", null, env.TypeId, null), [new(type.Id, "c"), new(type.Id, "n1")], "b"),
            new("c", new("C", null, env.TypeId, null), [new(type.Id, "n2")], "c"),
            new("n1", new("N1", null, env.TypeId, null)),
            new("n2", new("N2", null, env.TypeId, null)),
            new("ind", new("Independent", null, env.TypeId, null))
        };
        var result = await env.TaskSvc.ImportBatch(env.Project, reverse ? rows.Reverse().ToArray() : rows, BatchMode.Continue);
        Assert.Equal(BatchItemStatus.Error, result.Items.Single(x => x.Ref == "n1").Status);
        Assert.Equal(BatchItemStatus.Error, result.Items.Single(x => x.Ref == "n2").Status);
        Assert.Equal(BatchItemStatus.Created, result.Items.Single(x => x.Ref == "ind").Status);
    }
}
