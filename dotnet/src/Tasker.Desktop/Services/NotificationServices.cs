using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Tasker.Desktop.Services;

public static class NotificationServiceFactory
{
    public static INotificationService Create()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsBalloonNotificationService();
        }

        if (OperatingSystem.IsLinux())
        {
            return new NotifySendNotificationService();
        }

        return new UnsupportedNotificationService();
    }
}

/// <summary>
/// Windows 10/11 toast through the notification-area API: a temporary hidden window owns a
/// <c>Shell_NotifyIcon</c> icon whose <c>NIF_INFO</c> balloon is rendered by the shell as a
/// system notification. The icon lives only for the duration of the toast. Clicking it runs
/// the optional callback on the UI thread. Any Win32 failure returns false so the view model
/// can show its in-app fallback instead.
/// </summary>
public sealed class WindowsBalloonNotificationService : INotificationService
{
    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifInfo = 0x00000010;
    private const uint NiifInfo = 0x00000001;
    private const uint NinBalloonUserClick = 0x0405;
    private const uint WmClose = 0x0010;
    private const uint WmDestroy = 0x0002;
    private const uint WmTimer = 0x0113;
    private const uint CallbackMessage = 0x8000 + 0x278;
    private const uint ToastLifetimeMilliseconds = 10_000;

    public bool IsSupported => OperatingSystem.IsWindows();

    public ValueTask<bool> ShowAsync(
        string title,
        string body,
        Action? onClick = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

        var synchronizationContext = SynchronizationContext.Current;
        var shown = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => RunNotification(
            Limit(title, 63),
            Limit(body, 255),
            onClick,
            synchronizationContext,
            shown))
        {
            IsBackground = true,
            Name = "Tasker balloon notification",
        };
        thread.Start();
        return new ValueTask<bool>(WaitForResultAsync(shown.Task));
    }

    private static async Task<bool> WaitForResultAsync(Task<bool> shown)
    {
        var completed = await Task.WhenAny(shown, Task.Delay(TimeSpan.FromSeconds(1.5))).ConfigureAwait(false);
        return completed == shown && await shown.ConfigureAwait(false);
    }

    private static string Limit(string text, int length)
    {
        text ??= string.Empty;
        return text.Length <= length ? text : text[..length];
    }

    private static void RunNotification(
        string title,
        string body,
        Action? onClick,
        SynchronizationContext? synchronizationContext,
        TaskCompletionSource<bool> shown)
    {
        if (!OperatingSystem.IsWindows())
        {
            shown.TrySetResult(false);
            return;
        }

        var className = "TaskerNotify" + Guid.NewGuid().ToString("N");
        var instance = GetModuleHandleW(null);
        var clicked = 0;
        IntPtr window = IntPtr.Zero;
        var registered = false;
        WndProc? windowProcedure = null;

        try
        {
            windowProcedure = (handle, message, wParam, lParam) =>
            {
                switch (message)
                {
                    case CallbackMessage:
                    {
                        // With the default NOTIFYICON_VERSION the low word of lParam is the event.
                        var notificationEvent = unchecked((uint)(lParam.ToInt64() & 0xFFFF));
                        if (notificationEvent == NinBalloonUserClick && Interlocked.Exchange(ref clicked, 1) == 0)
                        {
                            if (onClick is not null)
                            {
                                if (synchronizationContext is not null)
                                {
                                    synchronizationContext.Post(_ => onClick(), null);
                                }
                                else
                                {
                                    ThreadPool.QueueUserWorkItem(_ => onClick());
                                }
                            }

                            PostMessageW(handle, WmClose, IntPtr.Zero, IntPtr.Zero);
                        }

                        return IntPtr.Zero;
                    }
                    case WmClose:
                        DestroyWindow(handle);
                        return IntPtr.Zero;
                    case WmDestroy:
                        PostQuitMessage(0);
                        return IntPtr.Zero;
                    default:
                        return DefWindowProcW(handle, message, wParam, lParam);
                }
            };

            var windowClass = new WndClassEx
            {
                cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(windowProcedure),
                hInstance = instance,
                lpszClassName = className,
            };
            if (RegisterClassExW(ref windowClass) == 0)
            {
                shown.TrySetResult(false);
                return;
            }

            registered = true;
            window = CreateWindowExW(
                0, className, "Tasker", 0,
                0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            if (window == IntPtr.Zero)
            {
                shown.TrySetResult(false);
                return;
            }

            var icon = LoadIconW(IntPtr.Zero, new IntPtr(32512));
            var data = new NotifyIconData
            {
                cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
                hWnd = window,
                uID = 1,
                uFlags = NifMessage | NifIcon | NifTip,
                uCallbackMessage = CallbackMessage,
                hIcon = icon,
                szTip = "Tasker",
                szInfo = string.Empty,
                szInfoTitle = string.Empty,
            };
            if (!Shell_NotifyIconW(NimAdd, ref data))
            {
                shown.TrySetResult(false);
                return;
            }

            data.uFlags = NifInfo;
            data.szInfo = body;
            data.szInfoTitle = title;
            data.dwInfoFlags = NiifInfo;
            var displayed = Shell_NotifyIconW(NimModify, ref data);
            shown.TrySetResult(displayed);
            if (!displayed)
            {
                return;
            }

            SetTimer(window, new UIntPtr(1), ToastLifetimeMilliseconds, IntPtr.Zero);
            while (GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                if (message.message == WmTimer)
                {
                    PostMessageW(window, WmClose, IntPtr.Zero, IntPtr.Zero);
                    continue;
                }

                TranslateMessage(ref message);
                DispatchMessageW(ref message);
            }
        }
        catch (Exception)
        {
            shown.TrySetResult(false);
        }
        finally
        {
            shown.TrySetResult(false);
            if (window != IntPtr.Zero)
            {
                try
                {
                    var data = new NotifyIconData
                    {
                        cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
                        hWnd = window,
                        uID = 1,
                    };
                    Shell_NotifyIconW(NimDelete, ref data);
                    DestroyWindow(window);
                }
                catch (Exception)
                {
                }
            }

            if (registered)
            {
                try
                {
                    UnregisterClassW(className, instance);
                }
                catch (Exception)
                {
                }
            }

            GC.KeepAlive(windowProcedure);
        }
    }

    private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;

        public uint dwState;
        public uint dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;

        public uint uVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;

        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr hwnd;
        public uint message;
        public UIntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int pointX;
        public int pointY;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WndClassEx windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool UnregisterClassW(string className, IntPtr instance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint exStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr parameter);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr instance, IntPtr iconName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetMessageW(out Message message, IntPtr hwnd, uint filterMin, uint filterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Message message);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DispatchMessageW(ref Message message);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern UIntPtr SetTimer(IntPtr hwnd, UIntPtr id, uint elapse, IntPtr timerProcedure);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);
}

/// <summary>
/// Linux fallback through the freedesktop <c>notify-send</c> helper (libnotify). It is used
/// only when the executable is on PATH; otherwise <see cref="IsSupported"/> is false and the
/// app falls back to an in-app toast. Click handling is not available through notify-send.
/// </summary>
public sealed class NotifySendNotificationService : INotificationService
{
    public bool IsSupported => OperatingSystem.IsLinux() && FindOnPath() is not null;

    public async ValueTask<bool> ShowAsync(
        string title,
        string body,
        Action? onClick = null,
        CancellationToken cancellationToken = default)
    {
        var executable = FindOnPath();
        if (executable is null)
        {
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("--app-name=Tasker");
            startInfo.ArgumentList.Add("--icon=tasker");
            startInfo.ArgumentList.Add(title);
            startInfo.ArgumentList.Add(body);
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return false;
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string? FindOnPath()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory, "notify-send");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (Exception)
            {
            }
        }

        return null;
    }
}
