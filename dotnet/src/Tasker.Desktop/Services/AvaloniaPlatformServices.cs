using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;

namespace Tasker.Desktop.Services;

/// <summary>
/// Folder picker backed by Avalonia's <see cref="IStorageProvider"/>: the native
/// <c>IFileOpenDialog</c> on Windows and the XDG desktop portal / GTK dialog on Linux.
/// Returns null (no crash) when the current top level has no usable provider, e.g. in
/// headless runs; the view model surfaces a localized message in that case.
/// </summary>
public sealed class AvaloniaFolderPickerService : IFolderPickerService
{
    private readonly Func<TopLevel?> _ownerProvider;

    public AvaloniaFolderPickerService(Func<TopLevel?> ownerProvider)
    {
        _ownerProvider = ownerProvider;
    }

    public bool IsSupported
    {
        get
        {
            try
            {
                return _ownerProvider()?.StorageProvider is { CanPickFolder: true };
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public async ValueTask<string?> PickFolderAsync(object? owner = null, string? title = null)
    {
        try
        {
            var topLevel = owner as TopLevel ?? _ownerProvider();
            var provider = topLevel?.StorageProvider;
            if (provider is null || !provider.CanPickFolder)
            {
                return null;
            }

            var picks = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
            });
            if (picks.Count == 0)
            {
                return null;
            }

            var folder = picks[0];
            var localPath = folder.TryGetLocalPath();
            if (!string.IsNullOrEmpty(localPath))
            {
                return localPath;
            }

            return folder.Path is { IsAbsoluteUri: true, IsFile: true } uri ? uri.LocalPath : null;
        }
        catch (Exception)
        {
            // A missing portal / cancelled platform dialog must not take the app down.
            return null;
        }
    }
}

/// <summary>
/// Tray icon and menu via Avalonia's <see cref="TrayIcon"/> (Win32 notification area,
/// StatusNotifierItem/AppIndicator on Linux). Any failure while creating the native icon is
/// swallowed and the service reports <see cref="IsInitialized"/> = false, which the settings
/// dialog shows as "tray unavailable".
/// </summary>
public sealed class AvaloniaTrayService : ITrayService
{
    private readonly Func<TopLevel?> _ownerProvider;
    private TrayIcon? _icon;
    private TrayIcons? _icons;
    private bool _platformSupported = true;

    public AvaloniaTrayService(Func<TopLevel?> ownerProvider)
    {
        _ownerProvider = ownerProvider;
    }

    public bool IsSupported => _platformSupported && (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS());

    public bool IsInitialized => _icon is not null;

    public ValueTask InitializeAsync(TrayMenuActions actions, TrayMenuLabels labels)
    {
        if (_icon is not null)
        {
            return ValueTask.CompletedTask;
        }

        if (!IsSupported || Application.Current is not { } app || _ownerProvider() is null)
        {
            return ValueTask.CompletedTask;
        }

        try
        {
            var icon = new TrayIcon
            {
                ToolTipText = labels.Tooltip,
                Icon = LoadIcon(),
                IsVisible = true,
            };

            var menu = new NativeMenu();
            var show = new NativeMenuItem(labels.Show);
            show.Click += (_, _) => actions.Show();
            var hide = new NativeMenuItem(labels.Hide);
            hide.Click += (_, _) => actions.Hide();
            var quit = new NativeMenuItem(labels.Quit);
            quit.Click += (_, _) => actions.Exit();
            menu.Items.Add(show);
            menu.Items.Add(hide);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(quit);
            icon.Menu = menu;
            icon.Clicked += (_, _) => actions.Show();

            var icons = new TrayIcons { icon };
            TrayIcon.SetIcons(app, icons);
            _icon = icon;
            _icons = icons;
        }
        catch (Exception)
        {
            _platformSupported = false;
            try
            {
                _icon?.Dispose();
            }
            catch (Exception)
            {
            }

            _icon = null;
            _icons = null;
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            if (Application.Current is { } app && _icons is not null)
            {
                TrayIcon.SetIcons(app, null);
            }
        }
        catch (Exception)
        {
        }

        try
        {
            _icon?.Dispose();
        }
        catch (Exception)
        {
        }

        _icon = null;
        _icons = null;
        return ValueTask.CompletedTask;
    }

    private static WindowIcon? LoadIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://Tasker.Desktop/Assets/tasker.png"));
            return new WindowIcon(stream);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
