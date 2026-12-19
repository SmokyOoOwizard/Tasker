using Avalonia;
using Avalonia.Styling;
using Tasker.Desktop.Models;

namespace Tasker.Desktop.Services;

public static class ThemeManager
{
    public static ThemeVariant ToVariant(AppTheme theme)
    {
        return theme switch
        {
            AppTheme.Light => ThemeVariant.Light,
            AppTheme.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }

    public static void Apply(AppTheme theme)
    {
        if (Application.Current is { } application)
        {
            application.RequestedThemeVariant = ToVariant(theme);
        }
    }
}
