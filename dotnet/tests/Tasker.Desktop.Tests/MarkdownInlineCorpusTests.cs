using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tasker.Desktop.Controls;
using Tasker.Desktop.Models;

namespace Tasker.Desktop.Tests;

/// <summary>
/// TSK-280: inline CommonMark parity corpus. The expectations are derived from the CommonMark 0.31.2
/// spec HTML (single-paragraph inline examples) plus explicit Tasker policy cases. macOS Foundation
/// was not executed on this machine; see the corpus metadata and the desktop README for the limitation.
/// </summary>
public sealed class MarkdownInlineCorpusTests
{
    private sealed class CorpusFile
    {
        public List<CorpusCase> Cases { get; init; } = [];
        public CorpusCounts Counts { get; init; } = new();
        public List<ExcludedExample> ExcludedSpecExamples { get; init; } = [];
    }

    private sealed class CorpusCounts
    {
        public int Total { get; init; }
        public int Commonmark { get; init; }
        public int Tasker { get; init; }
        public int Regression { get; init; }
    }

    private sealed class ExcludedExample
    {
        public int SpecExample { get; init; }
        public string Reason { get; init; } = "";
    }

    public sealed class CorpusCase
    {
        public string Id { get; init; } = "";
        public string Section { get; init; } = "";
        public int? SpecExample { get; init; }
        public string Markdown { get; init; } = "";
        public string[]? Prefixes { get; init; }
        public bool Regression { get; init; }
        public string? TaskerPolicy { get; init; }
        public string? Note { get; init; }
        public List<CorpusSegment> Expected { get; init; } = [];
    }

    public sealed class CorpusSegment
    {
        [JsonPropertyName("text")] public string Text { get; init; } = "";
        [JsonPropertyName("bold")] public bool Bold { get; init; }
        [JsonPropertyName("italic")] public bool Italic { get; init; }
        [JsonPropertyName("code")] public bool Code { get; init; }
        [JsonPropertyName("strike")] public bool Strike { get; init; }
        [JsonPropertyName("link")] public bool Link { get; init; }
        [JsonPropertyName("taskReference")] public bool TaskReference { get; init; }
        [JsonPropertyName("linkUrl")] public string? LinkUrl { get; init; }
    }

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

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly Lazy<CorpusFile> Corpus = new(LoadCorpus);

    private static CorpusFile LoadCorpus()
    {
        var assembly = typeof(MarkdownInlineCorpusTests).Assembly;
        var name = assembly.GetManifestResourceNames()
            .Single(item => item.EndsWith("commonmark-inline-corpus.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        return JsonSerializer.Deserialize<CorpusFile>(stream, JsonOptions)
            ?? throw new InvalidOperationException("The inline corpus resource could not be read.");
    }

    public static TheoryData<string> CaseIds
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var item in Corpus.Value.Cases)
            {
                data.Add(item.Id);
            }

            return data;
        }
    }

    private static CorpusCase Case(string id) => Corpus.Value.Cases.Single(item => item.Id == id);

    private static List<MarkdownInlineSegment> Normalize(IEnumerable<MarkdownInlineSegment> segments)
    {
        var result = new List<MarkdownInlineSegment>();
        foreach (var segment in segments)
        {
            if (segment.Text.Length == 0)
            {
                continue;
            }

            if (result.Count > 0 && SameFormat(result[^1], segment))
            {
                var previous = result[^1];
                result[^1] = previous with { Text = previous.Text + segment.Text };
            }
            else
            {
                result.Add(segment);
            }
        }

        return result;
    }

    private static bool SameFormat(MarkdownInlineSegment left, MarkdownInlineSegment right) =>
        left.Bold == right.Bold &&
        left.Italic == right.Italic &&
        left.Code == right.Code &&
        left.Strike == right.Strike &&
        left.Link == right.Link &&
        left.TaskReference == right.TaskReference &&
        left.LinkUrl == right.LinkUrl;

    private static List<MarkdownInlineSegment> Expected(CorpusCase testCase) =>
        Normalize(testCase.Expected.Select(segment => new MarkdownInlineSegment(
            segment.Text,
            segment.Bold,
            segment.Italic,
            segment.Code,
            segment.Strike,
            segment.Link,
            segment.TaskReference,
            segment.LinkUrl)));

    [Theory]
    [MemberData(nameof(CaseIds))]
    public void Inline_corpus_matches_expected_text_flags_and_links(string id)
    {
        var testCase = Case(id);

        var actual = Normalize(MarkdownParser.ParseInline(testCase.Markdown, testCase.Prefixes));

        Assert.Equal(Expected(testCase), actual);
    }

    [Fact]
    public void Corpus_metadata_matches_the_committed_cases()
    {
        var corpus = Corpus.Value;
        var counts = corpus.Counts;

        Assert.Equal(counts.Total, corpus.Cases.Count);
        Assert.Equal(counts.Commonmark, corpus.Cases.Count(item => item.SpecExample is not null));
        Assert.Equal(counts.Tasker, corpus.Cases.Count(item => item.Id.StartsWith("tasker-", StringComparison.Ordinal)));
        Assert.Equal(counts.Regression, corpus.Cases.Count(item => item.Regression));
        Assert.Equal(274, counts.Total);
        Assert.Equal(244, counts.Commonmark);
        Assert.Equal(30, counts.Tasker);
        Assert.Equal(88, counts.Regression);
        Assert.Equal(corpus.Cases.Count, corpus.Cases.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(corpus.Cases, item => Assert.False(string.IsNullOrWhiteSpace(item.Id)));
        Assert.All(corpus.Cases, item => Assert.False(string.IsNullOrWhiteSpace(item.Section)));
    }

    [Fact]
    public void Corpus_covers_every_inline_construct_and_baseline_regressions()
    {
        var sections = Corpus.Value.Cases.Select(item => item.Section).ToHashSet(StringComparer.Ordinal);

        Assert.Contains("Emphasis and strong emphasis", sections);
        Assert.Contains("Backslash escapes", sections);
        Assert.Contains("Code spans", sections);
        Assert.Contains("Entity and numeric character references", sections);
        Assert.Contains("Links", sections);
        Assert.Contains("Autolinks", sections);
        Assert.Contains("Hard line breaks", sections);
        Assert.Contains("Soft line breaks", sections);
        Assert.Contains("Tasker task references", sections);
        Assert.Contains("Tasker links", sections);
        Assert.Contains("Tasker extension (GFM-style)", sections);

        // The emphasis section alone is the bulk of the spec corpus and the previous parser failed 50 of it.
        Assert.True(Corpus.Value.Cases.Count(item => item.Section == "Emphasis and strong emphasis") >= 120);
        Assert.True(Corpus.Value.Counts.Regression >= 80);
        Assert.Contains(Corpus.Value.Cases, item => item.Id == "cm-352" && item.Regression);
        Assert.Contains(Corpus.Value.Cases, item => item.Id == "cm-342" && item.Regression);
        Assert.Contains(Corpus.Value.Cases, item => item.Id == "cm-518" && item.Regression);
        // cm-470 passed before TSK-280 and was a regression of the first delimiter-stack draft:
        // delimiters left inside a new emphasis node must leave the delimiter stack.
        Assert.Contains(Corpus.Value.Cases, item => item.Id == "cm-470");
    }

    [Fact]
    public void Known_limitations_are_not_counted_as_part_of_the_parity_corpus()
    {
        // Reference links need block-level definitions; the inline parser (and Foundation's inline-only
        // parser, as far as the macOS code shows) never sees them.
        var reference = MarkdownParser.ParseInline("[foo][bar]");
        Assert.Equal("[foo][bar]", string.Concat(reference.Select(segment => segment.Text)));
        Assert.DoesNotContain(reference, segment => segment.Link);

        // Tasker does not interpret raw inline HTML: the tags stay visible text. Foundation's exact
        // handling of raw HTML was not verified on macOS, so this is documented, not claimed as parity.
        var html = MarkdownParser.ParseInline("<span title=\"x\">hi</span>");
        Assert.Equal("<span title=\"x\">hi</span>", string.Concat(html.Select(segment => segment.Text)));
        Assert.DoesNotContain(html, segment => segment.Link);

        // Full/collapsed reference links and raw HTML are not part of the spec-derived corpus.
        Assert.Contains(
            Corpus.Value.ExcludedSpecExamples,
            item => item.Reason.Length > 0);
    }

    [AvaloniaFact]
    public void Markdown_view_renders_representative_emphasis_and_code_corpus_cases_as_runs()
    {
        var ids = new[]
        {
            "cm-352", "cm-355", "cm-369", "cm-373", "cm-389", "cm-392", "cm-407", "cm-410",
            "cm-418", "cm-427", "cm-432", "cm-470", "cm-471", "cm-472", "cm-342", "cm-525",
        };

        foreach (var id in ids)
        {
            var testCase = Case(id);
            var expected = Expected(testCase);
            Assert.DoesNotContain(expected, segment => segment.Link || segment.Strike);

            var view = new MarkdownView { Text = testCase.Markdown };
            var window = new Window { Content = view, Width = 700, Height = 300 };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();

                var paragraph = window.GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => text.Classes.Contains("md-text"));
                var runs = paragraph.Inlines?.OfType<Run>().ToArray() ?? [];
                var rendered = Normalize(runs.Select(run => new MarkdownInlineSegment(
                    run.Text ?? string.Empty,
                    Bold: run.FontWeight == FontWeight.Bold,
                    Italic: run.FontStyle == FontStyle.Italic,
                    Code: run.FontFamily?.Name.Contains("mono", StringComparison.OrdinalIgnoreCase) == true,
                    Strike: run.TextDecorations is { Count: > 0 },
                    Link: false,
                    TaskReference: false,
                    LinkUrl: null)));

                Assert.True(
                    expected.SequenceEqual(rendered),
                    $"{id}: expected {Describe(expected)} but rendered {Describe(rendered)} for {testCase.Markdown}");
            }
            finally
            {
                window.Close();
            }
        }
    }

    [AvaloniaFact]
    public void Markdown_view_renders_corpus_links_and_task_references_as_clickable_controls()
    {
        const string markdown =
            "**TSK-7** and `TSK-1` and [TSK-2](https://e.test) and *[TSK-5](https://e.test/i)* and TSK-3 and " +
            "<https://e.test/TSK-4> and <file:///etc/passwd>";
        var referenceCommand = new RecordingCommand();
        var linkCommand = new RecordingCommand();
        var view = new MarkdownView
        {
            Text = markdown,
            Prefixes = ["TSK"],
            OpenReferenceCommand = referenceCommand,
            OpenLinkCommand = linkCommand,
        };
        var window = new Window { Content = view, Width = 900, Height = 300 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var paragraph = window.GetVisualDescendants().OfType<TextBlock>()
                .Single(text => text.Classes.Contains("md-text"));
            var containers = paragraph.Inlines!.OfType<InlineUIContainer>().ToArray();
            var labels = containers
                .Select(container => Assert.IsType<TextBlock>(Assert.IsType<Border>(container.Child).Child))
                .ToArray();

            Assert.Equal(
                ["TSK-7", "TSK-2", "TSK-5", "TSK-3", "https://e.test/TSK-4"],
                labels.Select(label => label.Text ?? string.Empty).ToArray());
            Assert.Equal(FontWeight.Bold, labels[0].FontWeight);
            Assert.Equal(FontStyle.Normal, labels[1].FontStyle);
            Assert.Equal(FontStyle.Italic, labels[2].FontStyle);
            Assert.NotNull(labels[1].TextDecorations);
            Assert.NotNull(labels[2].TextDecorations);
            Assert.NotNull(labels[4].TextDecorations);

            var codeRun = Assert.Single(
                paragraph.Inlines!.OfType<Run>(),
                run => run.Text == "TSK-1");
            Assert.True(codeRun.FontFamily?.Name.Contains("mono", StringComparison.OrdinalIgnoreCase));
            Assert.Null(codeRun.TextDecorations);
            var literalRun = Assert.Single(
                paragraph.Inlines!.OfType<Run>(),
                run => (run.Text ?? string.Empty).Contains("<file:///etc/passwd>", StringComparison.Ordinal));
            Assert.Equal(" and <file:///etc/passwd>", literalRun.Text);
            Assert.Null(literalRun.TextDecorations);

            foreach (var container in containers)
            {
                var border = Assert.IsType<Border>(container.Child);
                var point = border.TranslatePoint(new Point(border.Bounds.Width / 2, border.Bounds.Height / 2), window);
                Assert.NotNull(point);
                window.MouseDown(point.Value, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
                window.MouseUp(point.Value, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }

            Assert.Equal(["TSK-7", "TSK-3"], referenceCommand.Parameters);
            Assert.Equal(
                ["https://e.test/", "https://e.test/i", "https://e.test/TSK-4"],
                linkCommand.Parameters);
        }
        finally
        {
            window.Close();
        }
    }

    private static string Describe(IEnumerable<MarkdownInlineSegment> segments) =>
        string.Join(
            " | ",
            segments.Select(segment =>
                $"{segment.Text.Replace("\n", "\\n")} " +
                $"[b={segment.Bold} i={segment.Italic} c={segment.Code} s={segment.Strike} " +
                $"l={segment.Link} r={segment.TaskReference} u={segment.LinkUrl ?? "∅"}]"));
}
