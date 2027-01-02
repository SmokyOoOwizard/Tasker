using System.Text.Json;

namespace Tasker.Desktop.Services;

/// <summary>
/// Protected local storage for server refresh tokens. Tokens never go into desktop.json:
/// they live in a separate per-user file that is restricted to the owner on Unix and every
/// write replaces the whole file atomically. Access tokens stay in memory only.
/// </summary>
public interface IServerTokenStore
{
    string? LoadRefreshToken(string serverId);

    void SaveRefreshToken(string serverId, string refreshToken);

    void RemoveRefreshToken(string serverId);
}

public sealed class FileServerTokenStore : IServerTokenStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly object _gate = new();

    public FileServerTokenStore(string? path = null)
    {
        FilePath = path ?? DefaultFilePath;
    }

    public string FilePath { get; }

    public static string DefaultFilePath => Path.Combine(TaskerDataPaths.Home, "server-sessions.json");

    public string? LoadRefreshToken(string serverId)
    {
        lock (_gate)
        {
            return ReadAll().TryGetValue(serverId, out var token) && !string.IsNullOrEmpty(token)
                ? token
                : null;
        }
    }

    public void SaveRefreshToken(string serverId, string refreshToken)
    {
        lock (_gate)
        {
            var all = ReadAll();
            all[serverId] = refreshToken;
            WriteAll(all);
        }
    }

    public void RemoveRefreshToken(string serverId)
    {
        lock (_gate)
        {
            var all = ReadAll();
            if (all.Remove(serverId))
            {
                WriteAll(all);
            }
        }
    }

    private Dictionary<string, string> ReadAll()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }

            var json = File.ReadAllText(FilePath);
            var data = JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions);
            return data is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(data, StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch (IOException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch (UnauthorizedAccessException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private void WriteAll(Dictionary<string, string> tokens)
    {
        string? temporary = null;
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            temporary = FilePath + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temporary, JsonSerializer.Serialize(tokens, JsonOptions));
            RestrictPermissions(temporary);
            File.Move(temporary, FilePath, overwrite: true);
            temporary = null;
            RestrictPermissions(FilePath);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        finally
        {
            if (temporary is not null)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private static void RestrictPermissions(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
        }
    }
}

/// <summary>In-memory token store for tests and for environments without a writable data directory.</summary>
public sealed class InMemoryServerTokenStore : IServerTokenStore
{
    private readonly Dictionary<string, string> _tokens = new(StringComparer.Ordinal);

    public string? LoadRefreshToken(string serverId) =>
        _tokens.TryGetValue(serverId, out var token) ? token : null;

    public void SaveRefreshToken(string serverId, string refreshToken) => _tokens[serverId] = refreshToken;

    public void RemoveRefreshToken(string serverId) => _tokens.Remove(serverId);
}
