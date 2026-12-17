using System.Text.Json;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.Tests;

public sealed class LocalProfileStoreTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "tasker-desktop-local-profile-" + Guid.NewGuid().ToString("N"));

    private string SettingsFile => Path.Combine(_directory, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Missing_file_falls_back_to_system_name()
    {
        var store = new LocalProfileStore(_directory, "sys-user");

        Assert.Equal("sys-user", store.SystemName);
        Assert.Null(store.ConfiguredName);
        Assert.Equal("sys-user", store.EffectiveName);
    }

    [Fact]
    public void SetName_trims_saves_and_preserves_other_settings()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(
            SettingsFile,
            """{"userName":"Old","mcp":{"port":5721,"workspaces":[{"kind":"files","path":"D:\\work\\TaskerNew"}]}}""");
        var store = new LocalProfileStore(_directory, "sys-user");
        Assert.Equal("Old", store.ConfiguredName);
        Assert.Equal("Old", store.EffectiveName);

        store.SetName("  Ivan  ");

        Assert.Equal("Ivan", store.ConfiguredName);
        Assert.Equal("Ivan", store.EffectiveName);
        using (var document = JsonDocument.Parse(File.ReadAllText(SettingsFile)))
        {
            Assert.Equal("Ivan", document.RootElement.GetProperty("userName").GetString());
            Assert.Equal(5721, document.RootElement.GetProperty("mcp").GetProperty("port").GetInt32());
            var workspace = Assert.Single(
                document.RootElement.GetProperty("mcp").GetProperty("workspaces").EnumerateArray());
            Assert.Equal(@"D:\work\TaskerNew", workspace.GetProperty("path").GetString());
        }

        store.SetName("   ");

        Assert.Null(store.ConfiguredName);
        Assert.Equal("sys-user", store.EffectiveName);
        using (var document = JsonDocument.Parse(File.ReadAllText(SettingsFile)))
        {
            Assert.False(document.RootElement.TryGetProperty("userName", out _));
            Assert.Equal(5721, document.RootElement.GetProperty("mcp").GetProperty("port").GetInt32());
        }

        store.SetName("Andrei");
        store.SetName(null);
        Assert.Null(store.ConfiguredName);
        Assert.Equal("sys-user", store.EffectiveName);
    }

    [Fact]
    public void Too_long_name_is_rejected_without_touching_the_file()
    {
        var store = new LocalProfileStore(_directory, "sys-user");
        store.SetName("Ivan");
        var before = File.ReadAllText(SettingsFile);

        Assert.Throws<ArgumentException>(() =>
            store.SetName(new string('x', LocalProfileStore.MaxNameLength + 1)));

        Assert.Equal(before, File.ReadAllText(SettingsFile));
        Assert.Equal("Ivan", store.ConfiguredName);
    }

    [Fact]
    public void Malformed_settings_are_not_overwritten()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SettingsFile, "{not json");
        var store = new LocalProfileStore(_directory, "sys-user");

        Assert.Null(store.ConfiguredName);
        Assert.Equal("sys-user", store.EffectiveName);
        Assert.Throws<IOException>(() => store.SetName("Ivan"));
        Assert.Equal("{not json", File.ReadAllText(SettingsFile));
    }
}
