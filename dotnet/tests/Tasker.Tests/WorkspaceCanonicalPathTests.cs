using Tasker.Global;
using Tasker.Storage.Files.Workspaces;
using Xunit;

namespace Tasker.Tests;

/// <summary>
/// Счётчик <see cref="CanonicalPath.OfCalls"/> общий на процесс, поэтому эти тесты не идут параллельно с другими:
/// иначе чужие вычисления канонического пути попали бы в замер.
/// </summary>
[CollectionDefinition("canonical path counter", DisableParallelization = true)]
public sealed class CanonicalPathCounterCollection
{
}

/// <summary>
/// Список областей в настройках не должен заново раскрывать канонический путь уже записанных областей:
/// иначе каждое добавление или удаление области стоит O(N) раскрытий и с десятками тысяч записей занимает минуты.
/// </summary>
[Collection("canonical path counter")]
public class WorkspaceCanonicalPathTests : IDisposable
{
    private const int Count = 20;

    private readonly IsolatedHome _home = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tasker-tests-" + Guid.NewGuid().ToString("N"));

    public WorkspaceCanonicalPathTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        _home.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_folder, name)).FullName;

    private WorkspaceLocation[] Locations() =>
        Enumerable.Range(0, Count).Select(i => WorkspaceLocation.Files(Folder($"w{i}"))).ToArray();

    [Fact]
    public async Task Adding_workspaces_canonicalizes_each_path_once()
    {
        var store = _home.Store;

        var before = CanonicalPath.OfCalls;
        var locations = Locations();
        foreach (var location in locations)
            Assert.True((await store.AddWorkspace(location)).Added);
        var calls = CanonicalPath.OfCalls - before;

        Assert.Equal(Count, store.Load().Mcp.Workspaces.Count);
        Assert.True(calls <= Count * 2, $"canonical path was computed {calls} times for {Count} additions: expected O(N)");
    }

    [Fact]
    public async Task Removing_workspaces_does_not_canonicalize_the_remaining_entries()
    {
        var store = _home.Store;
        var locations = Locations();
        foreach (var location in locations)
            Assert.True((await store.AddWorkspace(location)).Added);

        var before = CanonicalPath.OfCalls;
        foreach (var location in locations)
            Assert.True(await store.RemoveWorkspace(location));
        var calls = CanonicalPath.OfCalls - before;

        Assert.Empty(store.Load().Mcp.Workspaces);
        Assert.True(calls <= Count, $"canonical path was computed {calls} times for {Count} removals: expected O(N)");
    }

    [Fact]
    public async Task Adding_the_same_path_again_does_not_recannonicalize()
    {
        var store = _home.Store;
        var locations = Locations();
        foreach (var location in locations)
            await store.AddWorkspace(location);

        var before = CanonicalPath.OfCalls;
        Assert.False((await store.AddWorkspace(locations[0])).Added);

        Assert.Equal(0, CanonicalPath.OfCalls - before);
        Assert.Equal(Count, store.Load().Mcp.Workspaces.Count);
    }

    [Fact]
    public void Entry_remembers_its_location_and_keeps_data_equality()
    {
        var path = WorkspaceLocation.Files(Folder("cached")).Path;
        var entry = new WorkspaceEntry(WorkspaceKind.Files, path);

        var before = CanonicalPath.OfCalls;
        var first = entry.Location;
        var second = entry.Location;

        Assert.Same(first, second);
        Assert.Equal(1, CanonicalPath.OfCalls - before);
        Assert.Equal(path, first.Path);

        // Кэш — не часть значения записи: равенство и хэш не меняются от того, к Location уже обращались.
        var twin = new WorkspaceEntry(WorkspaceKind.Files, path);
        Assert.Equal(entry, twin);
        Assert.Equal(entry.GetHashCode(), twin.GetHashCode());
    }
}
