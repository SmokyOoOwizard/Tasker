using System.Text.Json;

namespace Tasker.Desktop.Services;

public sealed record TaskerDaemonInfo(int Pid, int Port, string Token);

public static class TaskerDaemonInfoReader
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static TaskerDaemonInfo? Read()
    {
        return ReadFrom(TaskerDataPaths.DaemonInfoFile);
    }

    public static TaskerDaemonInfo? ReadFrom(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var info = JsonSerializer.Deserialize<TaskerDaemonInfo>(File.ReadAllText(path), JsonOptions);
            if (info is null ||
                info.Port is <= 0 or > 65535 ||
                string.IsNullOrWhiteSpace(info.Token))
            {
                return null;
            }

            return info;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
