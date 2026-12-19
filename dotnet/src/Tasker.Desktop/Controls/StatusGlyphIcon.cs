using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Tasker.Desktop.Design;
using Tasker.Desktop.Models;

namespace Tasker.Desktop.Controls;

/// <summary>
/// Renders the StatusGlyph primitives from design/tokens.json (14-unit box) in the status color.
/// </summary>
public sealed class StatusGlyphIcon : Control
{
    public static readonly StyledProperty<TaskStatusGlyph?> GlyphProperty =
        AvaloniaProperty.Register<StatusGlyphIcon, TaskStatusGlyph?>(nameof(Glyph));

    public static readonly StyledProperty<string> ColorHexProperty =
        AvaloniaProperty.Register<StatusGlyphIcon, string>(nameof(ColorHex), "#8B8F99");

    static StatusGlyphIcon()
    {
        AffectsRender<StatusGlyphIcon>(GlyphProperty, ColorHexProperty);
    }

    public TaskStatusGlyph? Glyph
    {
        get => GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public string ColorHex
    {
        get => GetValue(ColorHexProperty);
        set => SetValue(ColorHexProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var glyph = Glyph;
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (glyph is null || size <= 0)
        {
            return;
        }

        if (!Color.TryParse(ColorHex, out var color))
        {
            color = Color.Parse("#8B8F99");
        }

        var brush = new SolidColorBrush(color);
        var scale = size / 14;
        var originX = (Bounds.Width - size) / 2;
        var originY = (Bounds.Height - size) / 2;
        if (glyph.NamedIcon is not { } named)
        {
            DrawProgress(context, brush, scale, originX, originY, glyph.Fraction);
            return;
        }

        switch (named)
        {
            case "dashed":
                DrawStrokedCircle(context, new Pen(brush, 1.4 * scale)
                {
                    DashStyle = new DashStyle([2, 2.1], 0),
                    LineCap = PenLineCap.Round,
                }, scale, originX, originY, 5.5);
                break;
            case "empty":
                DrawStrokedCircle(context, StrokePen(brush, scale, 1.4), scale, originX, originY, 5.5);
                break;
            case "quarter":
                DrawNamedProgress(context, brush, scale, originX, originY, 0.25);
                break;
            case "half":
                DrawNamedProgress(context, brush, scale, originX, originY, 0.5);
                break;
            case "three":
                DrawNamedProgress(context, brush, scale, originX, originY, 0.75);
                break;
            case "review":
                DrawStrokedCircle(context, StrokePen(brush, scale, 1.4), scale, originX, originY, 5.5);
                DrawFilledCircle(context, brush, scale, originX, originY, 2.2);
                break;
            case "pause":
                DrawStrokedCircle(context, StrokePen(brush, scale, 1.4), scale, originX, originY, 5.5);
                DrawPath(context, brush, StrokePen(brush, scale, 1.4), "M5.6 4.8v4.4M8.4 4.8v4.4", scale, originX, originY);
                break;
            case "blocked":
                DrawStrokedCircle(context, StrokePen(brush, scale, 1.4), scale, originX, originY, 5.5);
                DrawPath(context, brush, StrokePen(brush, scale, 1.4), "M3.3 10.7l7.4-7.4", scale, originX, originY);
                break;
            case "done":
                DrawFilledCircle(context, brush, scale, originX, originY, 6.2);
                var checkBrush = new SolidColorBrush(Color.Parse("#FFFFFF"));
                DrawPath(
                    context,
                    null,
                    StrokePen(checkBrush, scale, 1.5, PenLineJoin.Round, PenLineCap.Round),
                    "M4.2 7.2l2 2 3.6-4",
                    scale,
                    originX,
                    originY);
                break;
            case "cancel":
                DrawStrokedCircle(context, StrokePen(brush, scale, 1.4), scale, originX, originY, 5.5);
                DrawPath(context, brush, StrokePen(brush, scale, 1.3), "M4.9 4.9l4.2 4.2M9.1 4.9L4.9 9.1", scale, originX, originY);
                break;
            case "flag":
                var flagBrush = new SolidColorBrush(color) { Opacity = 0.25 };
                DrawPath(context, flagBrush, StrokePen(brush, scale, 1.3), "M3.5 12.5V2m0 .6h6.3l-1.4 2.6 1.4 2.6H3.5", scale, originX, originY);
                break;
            case "star":
                var starBrush = new SolidColorBrush(color) { Opacity = 0.25 };
                DrawPath(context, starBrush, StrokePen(brush, scale, 1.2), "M7 1.8l1.6 3.3 3.6.5-2.6 2.5.6 3.6L7 10l-3.2 1.7.6-3.6L1.8 5.6l3.6-.5z", scale, originX, originY);
                break;
            default:
                DrawStrokedCircle(context, StrokePen(brush, scale, 1.4), scale, originX, originY, 5.5);
                break;
        }
    }

    private static Pen StrokePen(
        IBrush brush,
        double scale,
        double width,
        PenLineJoin join = PenLineJoin.Round,
        PenLineCap cap = PenLineCap.Round)
    {
        return new Pen(brush, width * scale)
        {
            LineJoin = join,
            LineCap = cap,
        };
    }

    private static void DrawNamedProgress(
        DrawingContext context,
        IBrush brush,
        double scale,
        double originX,
        double originY,
        double fraction)
    {
        DrawStrokedCircle(context, StrokePen(brush, scale, 1.4), scale, originX, originY, 5.5);
        DrawPie(context, brush, scale, originX, originY, fraction);
    }

    private static void DrawProgress(
        DrawingContext context,
        IBrush brush,
        double scale,
        double originX,
        double originY,
        double fraction)
    {
        DrawStrokedCircle(context, StrokePen(brush, scale, 1.4), scale, originX, originY, 5.5);
        if (fraction > 0)
        {
            DrawPie(context, brush, scale, originX, originY, fraction);
        }
    }

    private static void DrawFilledCircle(
        DrawingContext context,
        IBrush brush,
        double scale,
        double originX,
        double originY,
        double radius)
    {
        var center = new Point(originX + 7 * scale, originY + 7 * scale);
        context.DrawEllipse(brush, null, center, radius * scale, radius * scale);
    }

    private static void DrawStrokedCircle(
        DrawingContext context,
        Pen pen,
        double scale,
        double originX,
        double originY,
        double radius)
    {
        var center = new Point(originX + 7 * scale, originY + 7 * scale);
        if (pen.Brush is not null)
        {
            context.DrawEllipse(null, pen, center, radius * scale, radius * scale);
        }
    }

    private static void DrawPie(
        DrawingContext context,
        IBrush brush,
        double scale,
        double originX,
        double originY,
        double fraction)
    {
        var radius = 5.5 * scale;
        var center = new Point(originX + 7 * scale, originY + 7 * scale);
        var clamped = Math.Clamp(fraction, 0, 1);
        if (clamped <= 0)
        {
            return;
        }

        var geometry = new StreamGeometry();
        using (var geometryContext = geometry.Open())
        {
            geometryContext.BeginFigure(center, true);
            var start = new Point(center.X, center.Y - radius);
            geometryContext.LineTo(start);
            if (clamped >= 0.999)
            {
                geometryContext.ArcTo(
                    new Point(center.X + 0.01, center.Y - radius),
                    new Size(radius, radius),
                    0,
                    true,
                    SweepDirection.Clockwise);
            }
            else
            {
                var angle = -Math.PI / 2 + Math.PI * 2 * clamped;
                var end = new Point(
                    center.X + Math.Cos(angle) * radius,
                    center.Y + Math.Sin(angle) * radius);
                geometryContext.ArcTo(
                    end,
                    new Size(radius, radius),
                    0,
                    clamped > 0.5,
                    SweepDirection.Clockwise);
            }

            geometryContext.EndFigure(true);
        }

        context.DrawGeometry(brush, null, geometry);
    }

    private static void DrawPath(
        DrawingContext context,
        IBrush? fill,
        Pen pen,
        string path,
        double scale,
        double originX,
        double originY)
    {
        var geometry = Geometry.Parse(path);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(originX, originY)))
        {
            context.DrawGeometry(fill, pen, geometry);
        }
    }
}
