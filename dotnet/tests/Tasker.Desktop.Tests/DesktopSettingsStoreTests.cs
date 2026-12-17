using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.Tests;

public sealed class DesktopSettingsStoreTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "tasker-desktop-tests-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Missing_file_loads_defaults()
    {
        var store = new DesktopSettingsStore(Path.Combine(_directory, "missing.json"));

        var settings = store.Load();

        Assert.Equal(new DesktopSettings(), settings);
    }

    [Fact]
    public void Settings_round_trip_and_are_readable_json()
    {
        var path = Path.Combine(_directory, "desktop.json");
        var store = new DesktopSettingsStore(path);
        var expected = new DesktopSettings
        {
            Theme = AppTheme.Light,
            Language = AppLanguage.En,
            Section = AppSection.Boards,
            SidebarVisible = false,
        };

        Assert.True(store.TrySave(expected));

        Assert.Equal(expected, store.Load());
        var json = File.ReadAllText(path);
        Assert.Contains("\"theme\": \"Light\"", json);
        Assert.Contains("\"language\": \"En\"", json);
        Assert.Contains("\"section\": \"Boards\"", json);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void Corrupt_file_falls_back_to_defaults()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "desktop.json");
        File.WriteAllText(path, "{ not valid");
        var store = new DesktopSettingsStore(path);

        Assert.Equal(new DesktopSettings(), store.Load());
    }

    [Fact]
    public void Unknown_enum_values_fall_back_to_defaults()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "desktop.json");
        File.WriteAllText(path, "{\"theme\":\"Neon\",\"language\":\"Klingon\"}");
        var store = new DesktopSettingsStore(path);

        Assert.Equal(new DesktopSettings(), store.Load());
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
