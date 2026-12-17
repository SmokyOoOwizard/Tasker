using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using System.Windows.Input;
using Tasker.Desktop.Design;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.Controls;

/// <summary>
/// Port of the macOS MarkdownView in TaskDetailComponents.swift.
/// </summary>
public sealed class MarkdownView : StackPanel
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<MarkdownView, string?>(nameof(Text));

    public static readonly StyledProperty<IReadOnlyList<string>?> PrefixesProperty =
        AvaloniaProperty.Register<MarkdownView, IReadOnlyList<string>?>(nameof(Prefixes));

    public static readonly StyledProperty<ICommand?> OpenReferenceCommandProperty =
        AvaloniaProperty.Register<MarkdownView, ICommand?>(nameof(OpenReferenceCommand));

    public static readonly StyledProperty<ICommand?> OpenLinkCommandProperty =
        AvaloniaProperty.Register<MarkdownView, ICommand?>(nameof(OpenLinkCommand));

    public MarkdownView()
    {
        Spacing = DesignSpacing.Gap8;
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public IReadOnlyList<string>? Prefixes
    {
        get => GetValue(PrefixesProperty);
        set => SetValue(PrefixesProperty, value);
    }

    public ICommand? OpenReferenceCommand
    {
        get => GetValue(OpenReferenceCommandProperty);
        set => SetValue(OpenReferenceCommandProperty, value);
    }

    public ICommand? OpenLinkCommand
    {
        get => GetValue(OpenLinkCommandProperty);
        set => SetValue(OpenLinkCommandProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty ||
            change.Property == PrefixesProperty ||
            change.Property == OpenReferenceCommandProperty ||
            change.Property == OpenLinkCommandProperty)
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        Children.Clear();
        foreach (var block in MarkdownParser.Parse(Text))
        {
            Children.Add(BuildBlock(block));
        }
    }

    private Control BuildBlock(MarkdownBlock block)
    {
        switch (block)
        {
            case MarkdownHeading heading:
            {
                var font = heading.Level == 1
                    ? DesignTypography.TitleSize
                    : DesignTypography.BaseSize + Math.Max(0, 3 - heading.Level);
                var text = CreateText(heading.Text, font, FontWeight.SemiBold);
                text.Margin = new Thickness(0, DesignSpacing.Gap6, 0, 0);
                return text;
            }
            case MarkdownParagraph paragraph:
                return CreateText(paragraph.Text, DesignTypography.BaseSize, FontWeight.Normal);
            case MarkdownListItem item:
            {
                var grid = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                    Margin = new Thickness(item.Level * 16 + 4, 0, 0, 0),
                };
                var marker = new TextBlock
                {
                    Text = item.Marker,
                    FontSize = DesignTypography.BaseSize,
                    Margin = new Thickness(0, 0, DesignSpacing.Gap6, 0),
                    VerticalAlignment = VerticalAlignment.Top,
                };
                marker.Classes.Add("md-muted");
                grid.Children.Add(marker);
                var content = CreateText(item.Text, DesignTypography.BaseSize, FontWeight.Normal);
                Grid.SetColumn(content, 1);
                grid.Children.Add(content);
                return grid;
            }
            case MarkdownQuote quote:
            {
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("3,*") };
                var bar = new Border
                {
                    Margin = new Thickness(0, 0, DesignSpacing.Gap10, 0),
                    VerticalAlignment = VerticalAlignment.Stretch,
                };
                bar.Classes.Add("md-quote-bar");
                grid.Children.Add(bar);
                var text = CreateText(quote.Text, DesignTypography.BaseSize, FontWeight.Normal, muted: true);
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
                return grid;
            }
            case MarkdownCode code:
            {
                var border = new Border
                {
                    Padding = new Thickness(DesignSpacing.Gap10),
                    Child = new TextBlock
                    {
                        Text = code.Text,
                        FontFamily = new FontFamily(DesignTypography.MonoFamily),
                        FontSize = DesignTypography.MonoSize,
                        TextWrapping = TextWrapping.Wrap,
                        Classes = { "md-code-text" },
                    },
                };
                border.Classes.Add("md-code");
                return border;
            }
            case MarkdownRule:
                var rule = new Border { Height = 1, Margin = new Thickness(0, DesignSpacing.Gap6) };
                rule.Classes.Add("md-rule");
                return rule;
            case MarkdownTable table:
                return BuildTable(table);
            default:
                return new Control();
        }
    }

    private Control BuildTable(MarkdownTable table)
    {
        var grid = new Grid();
        for (var column = 0; column < table.Header.Count; column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        }

        for (var row = 0; row <= table.Rows.Count; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var isHeader = row == 0;
            var cells = isHeader ? table.Header : table.Rows[row - 1];
            for (var column = 0; column < cells.Count; column++)
            {
                var alignment = table.Alignments[column];
                var cellText = CreateText(
                    cells[column],
                    DesignTypography.BaseSize,
                    isHeader ? FontWeight.SemiBold : FontWeight.Normal);
                cellText.TextAlignment = alignment switch
                {
                    MarkdownColumnAlignment.Center => TextAlignment.Center,
                    MarkdownColumnAlignment.Trailing => TextAlignment.Right,
                    _ => TextAlignment.Left,
                };
                cellText.MaxWidth = 260;
                cellText.VerticalAlignment = VerticalAlignment.Center;
                var cell = new Border
                {
                    Padding = new Thickness(DesignSpacing.Gap10, DesignSpacing.Gap6),
                    Child = cellText,
                };
                cell.Classes.Add("md-table-cell");
                if (isHeader)
                {
                    cell.Classes.Add("md-table-header");
                }

                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                grid.Children.Add(cell);
            }
        }

        var scroll = new ScrollViewer
        {
            Content = grid,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        var border = new Border { Child = scroll };
        border.Classes.Add("md-table");
        return border;
    }

    private TextBlock CreateText(
        string source,
        double fontSize,
        FontWeight weight,
        bool muted = false)
    {
        var text = new TextBlock
        {
            FontSize = fontSize,
            FontWeight = weight,
            TextWrapping = TextWrapping.Wrap,
        };
        text.Classes.Add(muted ? "md-muted" : "md-text");
        var accent = this.TryFindResource("DesignAccBrush", out var resource) ? resource as IBrush : null;
        foreach (var segment in MarkdownParser.ParseInline(source, Prefixes))
        {
            var isSafeLink = false;
            if (segment.Link && ExternalLinkPolicy.TryCreateAllowedUri(segment.LinkUrl, out var linkUri))
            {
                isSafeLink = true;
                if (OpenLinkCommand is { } openLinkCommand)
                {
                    var uri = linkUri.AbsoluteUri;
                    text.Inlines!.Add(new InlineUIContainer
                    {
                        Child = CreateLinkControl(
                            segment,
                            fontSize,
                            weight,
                            accent,
                            () => openLinkCommand.Execute(uri)),
                    });
                    continue;
                }
            }

            if (segment.TaskReference && OpenReferenceCommand is { } command)
            {
                text.Inlines!.Add(new InlineUIContainer
                {
                    Child = CreateLinkControl(
                        segment,
                        fontSize,
                        weight,
                        accent,
                        () => command.Execute(segment.Text)),
                });
                continue;
            }

            var run = new Run(segment.Text);
            if (segment.Bold)
            {
                run.FontWeight = FontWeight.Bold;
            }

            if (segment.Italic)
            {
                run.FontStyle = FontStyle.Italic;
            }

            if (segment.Strike)
            {
                run.TextDecorations = TextDecorations.Strikethrough;
            }

            if (segment.Code)
            {
                run.FontFamily = new FontFamily(DesignTypography.MonoFamily);
            }

            if (isSafeLink || segment.TaskReference)
            {
                run.Foreground = accent;
                if (isSafeLink)
                {
                    run.TextDecorations = TextDecorations.Underline;
                }
            }

            text.Inlines!.Add(run);
        }

        return text;
    }

    private static Border CreateLinkControl(
        MarkdownInlineSegment segment,
        double fontSize,
        FontWeight weight,
        IBrush? accent,
        Action activate)
    {
        var linkText = new TextBlock
        {
            Text = segment.Text,
            FontSize = fontSize,
            FontWeight = segment.Bold ? FontWeight.Bold : weight,
            FontStyle = segment.Italic ? FontStyle.Italic : FontStyle.Normal,
            Foreground = accent ?? Brushes.DodgerBlue,
            TextDecorations = TextDecorations.Underline,
        };
        if (segment.Code)
        {
            linkText.FontFamily = new FontFamily(DesignTypography.MonoFamily);
        }

        var link = new Border
        {
            Child = linkText,
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        link.PointerPressed += (_, eventArgs) =>
        {
            eventArgs.Handled = true;
            activate();
        };
        return link;
    }
}
