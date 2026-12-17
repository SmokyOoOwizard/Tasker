using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tasker.Desktop.Services;

/// <summary>The desktop "who am I" name shown in edit locks ("edited by Ivan").</summary>
public interface ILocalProfileStore
{
    string SystemName { get; }

    string? ConfiguredName { get; }

    string EffectiveName { get; }

    /// <summary>Empty/null restores the operating-system user name.</summary>
    void SetName(string? name);
}

/// <summary>
/// The desktop has no sign-in: the local person name lives in <c>settings.json</c> next to
/// <c>desktop.json</c> — the same value <c>tasker whoami</c> reads and writes. Unknown
/// settings (MCP workspaces, port) are preserved by the read-modify-write below.
/// </summary>
public sealed class LocalProfileStore : ILocalProfileStore
{
    public const int MaxNameLength = 100;

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly string _systemName;

    public LocalProfileStore(string? directory = null, string? systemName = null)
    {
        _filePath = Path.Combine(directory ?? TaskerDataPaths.Home, "settings.json");
        var value = (systemName ?? Environment.UserName ?? string.Empty).Trim();
        _systemName = value.Length == 0 ? "user" : value;
    }

    public string FilePath => _filePath;

    public string SystemName => _systemName;

    public string? ConfiguredName
    {
        get
        {
            try
            {
                var name = ReadRoot()?["userName"]?.GetValue<string>()?.Trim();
                return string.IsNullOrEmpty(name) ? null : name;
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                return null;
            }
        }
    }

    public string EffectiveName => ConfiguredName ?? _systemName;

    public void SetName(string? name)
    {
        var value = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (value is { Length: > MaxNameLength })
        {
            throw new ArgumentException($"The name must be at most {MaxNameLength} characters");
        }

        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        JsonObject root;
        try
        {
            root = ReadRoot() ?? new JsonObject();
        }
        catch (JsonException exception)
        {
            // Never silently replace a settings file we cannot understand.
            throw new IOException($"Cannot read {_filePath}: {exception.Message}", exception);
        }

        if (value is null)
        {
            root.Remove("userName");
        }
        else
        {
            root["userName"] = value;
        }

        var temporary = _filePath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, root.ToJsonString(WriteOptions) + Environment.NewLine);
            File.Move(temporary, _filePath, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private JsonObject? ReadRoot()
    {
        if (!File.Exists(_filePath))
        {
            return null;
        }

        var text = File.ReadAllText(_filePath);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return JsonNode.Parse(text) as JsonObject
            ?? throw new JsonException("settings.json must contain a JSON object");
    }
}
