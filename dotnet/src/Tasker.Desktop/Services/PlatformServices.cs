namespace Tasker.Desktop.Services;

/// <summary>Actions the tray menu and a tray click invoke on the UI thread.</summary>
public sealed record TrayMenuActions(Action Show, Action Hide, Action Exit);

public sealed record TrayMenuLabels(string Tooltip, string Show, string Hide, string Quit);

public interface ITrayService : IAsyncDisposable
{
    /// <summary>Whether this platform can host a tray icon at all (not whether it started).</summary>
    bool IsSupported { get; }

    /// <summary>True after the tray icon was actually created.</summary>
    bool IsInitialized { get; }

    ValueTask InitializeAsync(TrayMenuActions actions, TrayMenuLabels labels);
}

public interface IFolderPickerService
{
    /// <summary>False when the current UI has no usable native folder picker.</summary>
    bool IsSupported { get; }

    /// <summary>Returns the chosen local folder, or null when cancelled/unavailable.</summary>
    ValueTask<string?> PickFolderAsync(object? owner = null, string? title = null);
}

public interface IAutostartService
{
    bool IsSupported { get; }

    ValueTask<bool> IsEnabledAsync(CancellationToken cancellationToken = default);

    ValueTask SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default);
}

public interface INotificationService
{
    bool IsSupported { get; }

    /// <summary>
    /// Shows a native OS notification. Returns false when the platform refused to show it, so
    /// the caller can fall back to an in-app toast. <paramref name="onClick"/> may be invoked on
    /// any thread.
    /// </summary>
    ValueTask<bool> ShowAsync(
        string title,
        string body,
        Action? onClick = null,
        CancellationToken cancellationToken = default);
}

public sealed record PlatformServices(
    ITrayService Tray,
    IFolderPickerService FolderPicker,
    IAutostartService Autostart,
    INotificationService Notifications)
{
    public static PlatformServices Stubs { get; } = new(
        new UnsupportedTrayService(),
        new UnsupportedFolderPickerService(),
        new UnsupportedAutostartService(),
        new UnsupportedNotificationService());

    public ValueTask DisposeAsync() => Tray.DisposeAsync();
}

/// <summary>Graceful fallback used in headless/test environments and on unsupported platforms.</summary>
public sealed class UnsupportedTrayService : ITrayService
{
    public bool IsSupported => false;

    public bool IsInitialized => false;

    public ValueTask InitializeAsync(TrayMenuActions actions, TrayMenuLabels labels) => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public sealed class UnsupportedFolderPickerService : IFolderPickerService
{
    public bool IsSupported => false;

    public ValueTask<string?> PickFolderAsync(object? owner = null, string? title = null)
    {
        return ValueTask.FromResult<string?>(null);
    }
}

public sealed class UnsupportedAutostartService : IAutostartService
{
    public bool IsSupported => false;

    public ValueTask<bool> IsEnabledAsync(CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(false);
    }

    public ValueTask SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        throw new PlatformNotSupportedException("Autostart is not supported on this platform");
    }
}

public sealed class UnsupportedNotificationService : INotificationService
{
    public bool IsSupported => false;

    public ValueTask<bool> ShowAsync(
        string title,
        string body,
        Action? onClick = null,
        CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(false);
    }
}
