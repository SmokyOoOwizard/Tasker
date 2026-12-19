using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Tests;

public sealed class ExternalLinkTests
{
    private sealed class RecordingExternalLinkOpener : IExternalLinkOpener
    {
        public List<Uri> Opened { get; } = [];

        public Exception? Failure { get; set; }

        public void Open(Uri uri)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            Opened.Add(uri);
        }
    }

    private static MainWindowViewModel CreateViewModel(IExternalLinkOpener? opener = null)
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-link-tests-" + Guid.NewGuid().ToString("N"));
        return new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            new DesktopSettingsStore(Path.Combine(directory, "desktop.json")),
            systemCulture: "en-US",
            pollInterval: TimeSpan.FromHours(1),
            externalLinkOpener: opener);
    }

    [Theory]
    [InlineData("https://example.test/path")]
    [InlineData("http://example.test/a_(b)?x=1#frag")]
    [InlineData("HTTPS://EXAMPLE.TEST/Path")]
    [InlineData("mailto:user@example.test")]
    [InlineData("mailto:user@example.test?subject=Tasker")]
    public void Allowed_links_are_passed_to_opener_as_absolute_uris(string raw)
    {
        var opener = new RecordingExternalLinkOpener();
        var vm = CreateViewModel(opener);

        vm.OpenExternalLinkCommand.Execute(raw);

        var uri = Assert.Single(opener.Opened);
        Assert.True(uri.IsAbsoluteUri);
        Assert.Equal(new Uri(raw).AbsoluteUri, uri.AbsoluteUri);
        Assert.Contains(uri.Scheme, new[] { "http", "https", "mailto" });
        Assert.Equal(string.Empty, vm.TaskCardActionMessage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("example.test")]
    [InlineData("/relative/path")]
    [InlineData("//example.test/path")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("cmd:calc")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("ftp://example.test/a")]
    [InlineData("custom+scheme://example.test")]
    [InlineData("http://")]
    [InlineData("https://")]
    [InlineData("http:example.test")]
    [InlineData("mailto:")]
    [InlineData("https://example.test/a\nnext")]
    public void Forbidden_and_malformed_links_are_ignored(string? raw)
    {
        var opener = new RecordingExternalLinkOpener();
        var vm = CreateViewModel(opener);

        var exception = Record.Exception(() => vm.OpenExternalLinkCommand.Execute(raw));

        Assert.Null(exception);
        Assert.Empty(opener.Opened);
        Assert.Equal(string.Empty, vm.TaskCardActionMessage);
        Assert.False(vm.HasTaskCardActionMessage);
    }

    [Theory]
    [InlineData("https://example.test/a b", "https://example.test/a%20b")]
    [InlineData("mailto:user@example.test?subject=Hello world", "mailto:user@example.test?subject=Hello%20world")]
    public void Spaces_are_percent_encoded_before_opening(string raw, string expected)
    {
        var opener = new RecordingExternalLinkOpener();
        var vm = CreateViewModel(opener);

        vm.OpenExternalLinkCommand.Execute(raw);

        var uri = Assert.Single(opener.Opened);
        Assert.Equal(expected, uri.AbsoluteUri);
        Assert.Equal(string.Empty, vm.TaskCardActionMessage);
    }

    [Fact]
    public void Unicode_markdown_destination_with_space_is_normalized_after_parsing()
    {
        var opener = new RecordingExternalLinkOpener();
        var vm = CreateViewModel(opener);
        var segment = Assert.Single(MarkdownParser.ParseInline("[путь](<https://example.test/путь с пробелом>)"));
        Assert.Equal("https://example.test/путь с пробелом", segment.LinkUrl);

        vm.OpenExternalLinkCommand.Execute(segment.LinkUrl);

        var uri = Assert.Single(opener.Opened);
        Assert.Equal(
            "https://example.test/" + Uri.EscapeDataString("путь") + "%20" + Uri.EscapeDataString("с") +
                "%20" + Uri.EscapeDataString("пробелом"),
            uri.AbsoluteUri);
    }

    [Fact]
    public void Email_autolink_from_markdown_reaches_opener_as_mailto()
    {
        var opener = new RecordingExternalLinkOpener();
        var vm = CreateViewModel(opener);
        var segment = Assert.Single(MarkdownParser.ParseInline("<user@example.test>"));
        Assert.Equal("mailto:user@example.test", segment.LinkUrl);

        vm.OpenExternalLinkCommand.Execute(segment.LinkUrl);

        Assert.Equal("mailto:user@example.test", Assert.Single(opener.Opened).AbsoluteUri);
    }

    [Fact]
    public void Opener_failure_is_reported_in_task_card_action_message()
    {
        var opener = new RecordingExternalLinkOpener
        {
            Failure = new InvalidOperationException("browser unavailable"),
        };
        var vm = CreateViewModel(opener);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        var exception = Record.Exception(() =>
            vm.OpenExternalLinkCommand.Execute("https://example.test/fail"));

        Assert.Null(exception);
        Assert.Equal("Couldn't open the link: browser unavailable", vm.TaskCardActionMessage);
        Assert.True(vm.HasTaskCardActionMessage);
        Assert.Contains(nameof(vm.TaskCardActionMessage), changed);
        Assert.Contains(nameof(vm.HasTaskCardActionMessage), changed);
        Assert.Empty(opener.Opened);
    }

    [Fact]
    public void Successful_open_clears_previous_error()
    {
        var opener = new RecordingExternalLinkOpener
        {
            Failure = new InvalidOperationException("browser unavailable"),
        };
        var vm = CreateViewModel(opener);
        vm.OpenExternalLinkCommand.Execute("https://example.test/fail");
        Assert.True(vm.HasTaskCardActionMessage);

        opener.Failure = null;
        vm.OpenExternalLinkCommand.Execute("https://example.test/ok");

        Assert.Equal(string.Empty, vm.TaskCardActionMessage);
        Assert.False(vm.HasTaskCardActionMessage);
        Assert.Equal("https://example.test/ok", Assert.Single(opener.Opened).AbsoluteUri);
    }

    [Fact]
    public void Opener_injection_is_optional_and_ignored_schemes_never_launch_anything()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-link-tests-" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            new DesktopSettingsStore(Path.Combine(directory, "desktop.json")),
            systemCulture: "en-US");

        Assert.NotNull(vm.OpenExternalLinkCommand);
        var exception = Record.Exception(() =>
            vm.OpenExternalLinkCommand.Execute("javascript:alert(1)"));

        Assert.Null(exception);
        Assert.Equal(string.Empty, vm.TaskCardActionMessage);
    }

    [Fact]
    public void Policy_allows_only_absolute_http_https_and_mailto_uris()
    {
        Assert.True(ExternalLinkPolicy.TryCreateAllowedUri("https://example.test", out var safe));
        Assert.Equal("https://example.test/", safe.AbsoluteUri);
        Assert.True(ExternalLinkPolicy.IsAllowedUri(safe));

        Assert.False(ExternalLinkPolicy.TryCreateAllowedUri("file:///C:/Windows/win.ini", out _));
        Assert.False(ExternalLinkPolicy.TryCreateAllowedUri("javascript:alert(1)", out _));
        Assert.False(ExternalLinkPolicy.TryCreateAllowedUri("cmd:calc", out _));
        Assert.True(ExternalLinkPolicy.TryCreateAllowedUri("https://example.test/a b", out var spaced));
        Assert.Equal("https://example.test/a%20b", spaced.AbsoluteUri);
        Assert.True(ExternalLinkPolicy.IsAllowedUri(spaced));
        Assert.False(ExternalLinkPolicy.IsAllowedUri(new Uri("javascript:alert(1)")));
        Assert.False(ExternalLinkPolicy.IsAllowedUri(new Uri("file:///C:/Windows/win.ini")));
        Assert.False(ExternalLinkPolicy.IsAllowedUri(null));
        Assert.False(ExternalLinkPolicy.IsAllowedUri(new Uri("relative/path", UriKind.Relative)));
    }

    [Fact]
    public void System_opener_refuses_forbidden_uri_before_shell_start()
    {
        var javascript = Record.Exception(() =>
            SystemExternalLinkOpener.Instance.Open(new Uri("javascript:alert(1)")));
        Assert.IsType<ArgumentException>(javascript);

        var file = Record.Exception(() =>
            SystemExternalLinkOpener.Instance.Open(new Uri("file:///C:/Windows/win.ini")));
        Assert.IsType<ArgumentException>(file);
    }
}
