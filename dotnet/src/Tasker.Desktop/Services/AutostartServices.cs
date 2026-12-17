using System.Reflection;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace Tasker.Desktop.Services;

/// <summary>Builds the command line stored in OS autostart entries for the running app.</summary>
public static class AutostartCommandLine
{
    public static string ForCurrentProcess()
    {
        var processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath))
        {
            return string.Empty;
        }

        // `dotnet Tasker.Desktop.dll` runs the muxer: the entry needs both the host and the dll.
        var processName = Path.GetFileNameWithoutExtension(processPath);
        var assemblyPath = Assembly.GetEntryAssembly()?.Location;
        if (string.Equals(processName, "dotnet", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(assemblyPath))
        {
            return Quote(processPath) + " " + Quote(assemblyPath);
        }

        return Quote(processPath);
    }

    public static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";
}

public static class AutostartServiceFactory
{
    public static IAutostartService Create()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsAutostartService();
        }

        if (OperatingSystem.IsLinux())
        {
            return new LinuxAutostartService();
        }

        return new UnsupportedAutostartService();
    }
}

/// <summary>
/// Per-user Windows autostart through HKCU\Software\Microsoft\Windows\CurrentVersion\Run.
/// No elevation is needed and other users' settings are untouched.
/// </summary>
public sealed class WindowsAutostartService : IAutostartService
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "Tasker";

    private readonly string _command;

    public WindowsAutostartService(string? command = null)
    {
        _command = command ?? AutostartCommandLine.ForCurrentProcess();
    }

    public bool IsSupported => OperatingSystem.IsWindows();

    public ValueTask<bool> IsEnabledAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return ValueTask.FromResult(false);
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(ValueName) as string;
            return ValueTask.FromResult(!string.IsNullOrWhiteSpace(value));
        }
        catch (Exception exception) when (exception is SecurityException or UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            return ValueTask.FromResult(false);
        }
    }

    public ValueTask SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Autostart is not supported on this platform");
        }

        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
            ?? throw new InvalidOperationException("The Windows Run registry key is not accessible");
        if (enabled)
        {
            if (string.IsNullOrWhiteSpace(_command))
            {
                throw new InvalidOperationException("The executable path is not available");
            }

            key.SetValue(ValueName, _command, RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }

        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Per-user Linux autostart through the XDG autostart directory
/// (<c>$XDG_CONFIG_HOME/autostart/tasker.desktop</c>, normally ~/.config/autostart).
/// </summary>
public sealed class LinuxAutostartService : IAutostartService
{
    private readonly string _command;
    private readonly string _configDirectory;

    public LinuxAutostartService(string? command = null, string? configDirectory = null)
    {
        _command = command ?? AutostartCommandLine.ForCurrentProcess();
        var configured = configDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(configured))
        {
            configured = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".config");
        }

        _configDirectory = configured;
    }

    public bool IsSupported => true;

    public string FilePath => Path.Combine(_configDirectory, "autostart", "tasker.desktop");

    public string FileContent =>
        "[Desktop Entry]\n" +
        "Type=Application\n" +
        "Name=Tasker\n" +
        "Comment=Tasker desktop client\n" +
        "Exec=" + _command + "\n" +
        "Terminal=false\n" +
        "X-GNOME-Autostart-enabled=true\n";

    public ValueTask<bool> IsEnabledAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return ValueTask.FromResult(File.Exists(FilePath));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ValueTask.FromResult(false);
        }
    }

    public ValueTask SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (enabled)
        {
            if (string.IsNullOrWhiteSpace(_command))
            {
                throw new InvalidOperationException("The executable path is not available");
            }

            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(FilePath, FileContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        else if (File.Exists(FilePath))
        {
            File.Delete(FilePath);
        }

        return ValueTask.CompletedTask;
    }
}
