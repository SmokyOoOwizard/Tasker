namespace Tasker.Desktop.Services;

public interface ITrayService
{
    bool IsSupported { get; }

    ValueTask InitializeAsync();

    ValueTask DisposeAsync();
}

public interface IFolderPickerService
{
    ValueTask<string?> PickFolderAsync(object? owner = null);
}

public interface IAutostartService
{
    ValueTask<bool> IsEnabledAsync(CancellationToken cancellationToken = default);

    ValueTask SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default);
}

public sealed record PlatformServices(
    ITrayService Tray,
    IFolderPickerService FolderPicker,
    IAutostartService Autostart)
{
    public static PlatformServices Stubs { get; } = new(
        new StubTrayService(),
        new StubFolderPickerService(),
        new StubAutostartService());

    private sealed class StubTrayService : ITrayService
    {
        public bool IsSupported => false;

        public ValueTask InitializeAsync() => ValueTask.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubFolderPickerService : IFolderPickerService
    {
        public ValueTask<string?> PickFolderAsync(object? owner = null)
        {
            return ValueTask.FromResult<string?>(null);
        }
    }

    private sealed class StubAutostartService : IAutostartService
    {
        public ValueTask<bool> IsEnabledAsync(CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult(false);
        }

        public ValueTask SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
        {
            return ValueTask.CompletedTask;
        }
    }
}
