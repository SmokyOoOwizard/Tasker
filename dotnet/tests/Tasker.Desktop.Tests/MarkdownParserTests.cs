using Tasker.Desktop.Models;

namespace Tasker.Desktop.Tests;

public sealed class MarkdownParserTests
{
    [Fact]
    public void Parse_blocks_matches_macos_grammar()
    {
        var source = string.Join("\n", [
            "## Heading",
            "",
            "Paragraph line",
            "continues",
            "",
            "- one",
            "  - nested",
            "1. numbered",
            "> quoted",
            "> second",
            "```csharp",
            "var x = 1;",
            "```",
            "---",
            "| A | B |",
            "| :--- | ---: |",
            "| left | right |",
            "| x | y |",
        ]);

        var blocks = MarkdownParser.Parse(source);

        Assert.Collection(
            blocks,
            block => Assert.Equal(new MarkdownHeading(2, "Heading"), block),
            block => Assert.Equal(new MarkdownParagraph("Paragraph line\ncontinues"), block),
            block => Assert.Equal(new MarkdownListItem("•", 0, "one"), block),
            block => Assert.Equal(new MarkdownListItem("•", 1, "nested"), block),
            block => Assert.Equal(new MarkdownListItem("1.", 0, "numbered"), block),
            block => Assert.Equal(new MarkdownQuote("quoted\nsecond"), block),
            block => Assert.Equal(new MarkdownCode("var x = 1;"), block),
            block => Assert.IsType<MarkdownRule>(block),
            block =>
            {
                var table = Assert.IsType<MarkdownTable>(block);
                Assert.Equal(["A", "B"], table.Header);
                Assert.Equal([MarkdownColumnAlignment.Leading, MarkdownColumnAlignment.Trailing], table.Alignments);
                Assert.Equal(2, table.Rows.Count);
                Assert.Equal(["left", "right"], table.Rows[0]);
            });
    }

    [Fact]
    public void Table_cells_keep_escaped_pipes_and_pad_short_rows()
    {
        var blocks = MarkdownParser.Parse("| A\\|B | C |\n|---|---|\n| only |\n| one | two | extra |");

        var table = Assert.IsType<MarkdownTable>(Assert.Single(blocks));
        Assert.Equal(["A|B", "C"], table.Header);
        Assert.Equal(["only", ""], table.Rows[0]);
        Assert.Equal(["one", "two"], table.Rows[1]);
    }

    [Fact]
    public void Inline_markup_and_task_references_are_split_into_segments()
    {
        var segments = MarkdownParser.ParseInline(
            "**bold** and *italic* and `code` and ~~gone~~ and TSK-12 [link](https://example.test)",
            ["TSK"]);

        Assert.Contains(segments, segment => segment is { Text: "bold", Bold: true });
        Assert.Contains(segments, segment => segment is { Text: "italic", Italic: true });
        Assert.Contains(segments, segment => segment is { Text: "code", Code: true });
        Assert.Contains(segments, segment => segment is { Text: "gone", Strike: true });
        Assert.Contains(segments, segment => segment is { Text: "TSK-12", TaskReference: true });
        Assert.Contains(segments, segment => segment is { Text: "link", Link: true });
        Assert.DoesNotContain(segments, segment => segment.Text.Contains("**"));
        Assert.Equal("bold and italic and code and gone and TSK-12 link", string.Concat(segments.Select(segment => segment.Text)));
    }

    [Fact]
    public void Checkbox_and_nested_list_markers_are_recognized()
    {
        var blocks = MarkdownParser.Parse("* [ ] todo\n* [x] done\n\t+ tabbed");

        Assert.Equal(new MarkdownListItem("☐", 0, "todo"), blocks[0]);
        Assert.Equal(new MarkdownListItem("☑", 0, "done"), blocks[1]);
        Assert.Equal(new MarkdownListItem("•", 2, "tabbed"), blocks[2]);
    }

    [Fact]
    public void Inline_edge_cases_follow_commonmark_rules()
    {
        var underscoreWord = MarkdownParser.ParseInline("foo_bar_baz");
        Assert.Equal("foo_bar_baz", string.Concat(underscoreWord.Select(segment => segment.Text)));
        Assert.DoesNotContain(underscoreWord, segment => segment.Italic);

        var escaped = MarkdownParser.ParseInline("\\*literal\\* and \\q");
        Assert.Equal("*literal* and \\q", string.Concat(escaped.Select(segment => segment.Text)));
        Assert.DoesNotContain(escaped, segment => segment.Italic);

        var codeSpan = MarkdownParser.ParseInline("``code ` span``");
        var code = Assert.Single(codeSpan);
        Assert.True(code.Code);
        Assert.Equal("code ` span", code.Text);

        var strongEmphasis = MarkdownParser.ParseInline("***both***");
        var both = Assert.Single(strongEmphasis);
        Assert.True(both.Bold);
        Assert.True(both.Italic);
        Assert.Equal("both", both.Text);

        var nested = MarkdownParser.ParseInline("**bold *italic* rest**");
        Assert.All(nested, segment => Assert.True(segment.Bold));
        Assert.Contains(nested, segment => segment is { Text: "italic", Italic: true });
        Assert.Equal("bold italic rest", string.Concat(nested.Select(segment => segment.Text)));

        var autoLink = Assert.Single(MarkdownParser.ParseInline("<https://example.test>"));
        Assert.True(autoLink.Link);
        Assert.Equal("https://example.test", autoLink.Text);
    }
}
