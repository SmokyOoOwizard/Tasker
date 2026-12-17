using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using Tasker.Desktop.Views;

namespace Tasker.Desktop.Tests;

public sealed class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public void Main_window_renders_macOS_shell_tokens_and_follows_view_model()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.Ru },
                store,
                workspaceName: "TaskerNew",
                systemCulture: "ru-RU");
            ThemeManager.Apply(vm.SelectedTheme);

            var window = new MainWindow { DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(960, window.Width);
            Assert.Equal(640, window.Height);
            Assert.Equal(640, window.MinWidth);
            Assert.Equal(420, window.MinHeight);

            var tabBar = window.FindControl<Border>("TabBarHost")!;
            var sidebar = window.FindControl<Border>("SidebarHost")!;
            var topBar = window.FindControl<Border>("TopBarHost")!;
            var workspaceTab = window.FindControl<Border>("WorkspaceTab")!;
            var contentMessage = window.FindControl<TextBlock>("ContentMessage")!;

            Assert.Equal(34, tabBar.Height);
            Assert.Equal(232, sidebar.Width);
            Assert.Equal(44, topBar.Height);
            Assert.True(workspaceTab.IsVisible);
            Assert.Equal("Нет открытой рабочей области", contentMessage.Text);
            Assert.Equal(Color.Parse("#0C0D10"), Assert.IsType<SolidColorBrush>(sidebar.Background).Color);
            Assert.Equal(Color.Parse("#0F1013"), Assert.IsType<SolidColorBrush>(window.Background).Color);

            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
            Assert.Contains("Tasker", texts);
            Assert.Contains("Задачи", texts);
            Assert.Contains("Все задачи", texts);
            Assert.Contains("Доски", texts);
            Assert.Contains("Настройки", texts);
            Assert.Contains("Админ-панель", texts);
            Assert.Contains("Нет проектов", texts);
            Assert.Contains("RU", texts);

            var tasksButton = window.FindControl<Button>("TasksButton")!;
            var boardsButton = window.FindControl<Button>("BoardsButton")!;
            var breadcrumb = window.FindControl<TextBlock>("BreadcrumbSection")!;
            Assert.Contains("selected", tasksButton.Classes);
            Assert.DoesNotContain("selected", boardsButton.Classes);
            Assert.Equal("Все задачи", breadcrumb.Text);

            vm.SelectSectionCommand.Execute(AppSection.Boards);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Доски", breadcrumb.Text);
            Assert.DoesNotContain("selected", tasksButton.Classes);
            Assert.Contains("selected", boardsButton.Classes);

            vm.SetThemeCommand.Execute(AppTheme.Light);
            ThemeManager.Apply(vm.SelectedTheme);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(Color.Parse("#F3F0EA"), Assert.IsType<SolidColorBrush>(sidebar.Background).Color);
            Assert.Equal(Color.Parse("#FAF8F4"), Assert.IsType<SolidColorBrush>(window.Background).Color);

            vm.SetLanguageCommand.Execute(AppLanguage.En);
            Dispatcher.UIThread.RunJobs();
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
            Assert.Contains("Tasks", texts);
            Assert.Contains("Boards", texts);
            Assert.Contains("No open workspace", texts);
            Assert.Equal("Boards", breadcrumb.Text);
            Assert.Equal("EN", window.FindControl<Button>("LanguageThemeButton")!.GetVisualDescendants().OfType<TextBlock>().First().Text);

            vm.ToggleSidebarCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(sidebar.IsVisible);
            Assert.True(window.FindControl<Button>("SidebarToggleButton")!.IsVisible);

            vm.CloseWorkspaceTabCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(workspaceTab.IsVisible);
            Assert.Equal("Tasker", window.Title);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
