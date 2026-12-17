using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tasker.Desktop.Controls;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using Tasker.Desktop.Views;

namespace Tasker.Desktop.Tests;

public sealed class MarkdownLinkHeadlessTests
{
    private sealed class RecordingCommand : ICommand
    {
        public List<object?> Parameters { get; } = [];

        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => Parameters.Add(parameter);
    }

    private sealed class RecordingExternalLinkOpener : IExternalLinkOpener
    {
        public List<Uri> Opened { get; } = [];

        public void Open(Uri uri) => Opened.Add(uri);
    }

    [AvaloniaFact]
    public void Markdown_view_renders_only_safe_links_as_clickable_inline_controls()
    {
        var command = new RecordingCommand();
        var view = new MarkdownView
        {
            Text = "[safe](https://e.test/a_(b) \"title\") and [unsafe](javascript:alert(1)) and [file](file:///etc/passwd)",
            OpenLinkCommand = command,
        };
        var window = new Window { Content = view, Width = 600, Height = 400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var containers = window.GetVisualDescendants().OfType<TextBlock>()
            .SelectMany(text => text.Inlines?.OfType<InlineUIContainer>() ?? Enumerable.Empty<InlineUIContainer>())
            .ToArray();
        var link = Assert.IsType<Border>(Assert.Single(containers).Child);
        var label = Assert.IsType<TextBlock>(link.Child);
        Assert.Equal("safe", label.Text);
        Assert.NotNull(label.TextDecorations);
        Assert.NotEmpty(label.TextDecorations);
        var runs = window.GetVisualDescendants().OfType<TextBlock>()
            .SelectMany(text => text.Inlines?.OfType<Run>() ?? Enumerable.Empty<Run>())
            .ToArray();
        Assert.Null(Assert.Single(runs, run => run.Text == "unsafe").TextDecorations);
        Assert.Null(Assert.Single(runs, run => run.Text == "file").TextDecorations);

        var point = link.TranslatePoint(
            new Point(link.Bounds.Width / 2, link.Bounds.Height / 2),
            window);
        Assert.NotNull(point);
        window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["https://e.test/a_(b)"], command.Parameters);
        window.Close();
    }

    [AvaloniaFact]
    public void Main_window_binds_external_link_command_to_task_markdown()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-link-ui-" + Guid.NewGuid().ToString("N"));
        var opener = new RecordingExternalLinkOpener();
        try
        {
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En },
                new DesktopSettingsStore(Path.Combine(directory, "desktop.json")),
                systemCulture: "en-US",
                externalLinkOpener: opener);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var markdown = window.FindControl<MarkdownView>("TaskCardDescriptionMarkdown")!;
            Assert.Same(vm.OpenExternalLinkCommand, markdown.OpenLinkCommand);
            Assert.Same(vm.OpenTaskReferenceCommand, markdown.OpenReferenceCommand);

            markdown.OpenLinkCommand!.Execute("https://e.test/path");
            Assert.Equal("https://e.test/path", Assert.Single(opener.Opened).AbsoluteUri);
            markdown.OpenLinkCommand.Execute("javascript:alert(1)");
            Assert.Single(opener.Opened);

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
