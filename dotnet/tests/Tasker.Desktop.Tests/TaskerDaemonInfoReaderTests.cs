using Tasker.Desktop.Services;

namespace Tasker.Desktop.Tests;

public sealed class TaskerDaemonInfoReaderTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "tasker-daemon-info-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Reads_port_and_token_ignoring_extra_fields()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "daemon.json");
        File.WriteAllText(
            path,
            """{"pid":13392,"port":5719,"token":"abc","startedAt":"2026-12-17T03:37:23Z"}""");

        var info = TaskerDaemonInfoReader.ReadFrom(path);

        Assert.NotNull(info);
        Assert.Equal(13392, info!.Pid);
        Assert.Equal(5719, info.Port);
        Assert.Equal("abc", info.Token);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"pid":1,"port":0,"token":"abc"}""")]
    [InlineData("""{"pid":1,"port":70000,"token":"abc"}""")]
    [InlineData("""{"pid":1,"port":5719,"token":""}""")]
    public void Invalid_files_return_null(string contents)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "daemon.json");
        File.WriteAllText(path, contents);

        Assert.Null(TaskerDaemonInfoReader.ReadFrom(path));
    }

    [Fact]
    public void Missing_file_returns_null()
    {
        Assert.Null(TaskerDaemonInfoReader.ReadFrom(Path.Combine(_directory, "missing.json")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
