using System.Text.Json;
using System.Text.Json.Serialization;
using Tasker.Desktop.Models;

namespace Tasker.Desktop.Services;

public sealed class DesktopSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public DesktopSettingsStore(string? path = null)
    {
        FilePath = path ?? DefaultFilePath;
    }

    public string FilePath { get; }

    public static string DefaultFilePath
    {
        get
        {
            var explicitPath = Environment.GetEnvironmentVariable("TASKER_DESKTOP_SETTINGS");
            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                return Path.GetFullPath(explicitPath);
            }

            var home = Environment.GetEnvironmentVariable("TASKER_HOME");
            if (string.IsNullOrWhiteSpace(home))
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrWhiteSpace(local))
                {
                    local = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        ".local",
                        "share");
                }

                home = Path.Combine(local, "Tasker");
            }

            return Path.Combine(home, "desktop.json");
        }
    }

    public DesktopSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new DesktopSettings();
            }

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<DesktopSettings>(json, JsonOptions) ?? new DesktopSettings();
        }
        catch (JsonException)
        {
            return new DesktopSettings();
        }
        catch (IOException)
        {
            return new DesktopSettings();
        }
        catch (UnauthorizedAccessException)
        {
            return new DesktopSettings();
        }
    }

    public bool TrySave(DesktopSettings settings)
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
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temporary, FilePath, overwrite: true);
            temporary = null;
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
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
}
