using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Tasker.Desktop.Design;

namespace Tasker.Desktop.Controls;

public enum MockupIconKind
{
    List,
    Board,
    Gear,
    Shield,
    Search,
    More,
    Check,
    Up,
    Down,
    X,
    Inbox,
    Plus,
    Trash,
    Back,
    ChevronDown,
    ChevronRight,
    Warn,
    Lock,
    Pen,
    ChevronsUpDown,
    Account,
    Folder,
    Server,
}

/// <summary>
/// One-to-one vector port of the macOS <c>MockupIcon</c> geometry on the same 16-unit grid.
/// </summary>
public sealed class MockupIcon : Control
{
    public static readonly StyledProperty<MockupIconKind> KindProperty =
        AvaloniaProperty.Register<MockupIcon, MockupIconKind>(nameof(Kind));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<MockupIcon, IBrush?>(nameof(Foreground));

    private double _scale;
    private Point _origin;
    private Pen _pen = new();
    private IBrush? _brush;

    static MockupIcon()
    {
        AffectsRender<MockupIcon>(KindProperty, ForegroundProperty);
    }

    public MockupIconKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0 || Foreground is null)
        {
            return;
        }

        _scale = size / DesignLayout.IconBox;
        _origin = new Point((Bounds.Width - size) / 2, (Bounds.Height - size) / 2);
        _brush = Foreground;
        var thickness = (Kind == MockupIconKind.More ? 2.4 : DesignLayout.IconStroke) * _scale;
        _pen = new Pen
        {
            Brush = Foreground,
            Thickness = thickness,
            LineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };

        switch (Kind)
        {
            case MockupIconKind.List:
                Line(context, 3, 4, 13, 4);
                Line(context, 3, 8, 13, 8);
                Line(context, 3, 12, 13, 12);
                break;
            case MockupIconKind.Board:
                Box(context, 2, 3, 3.5, 10);
                Box(context, 6.5, 3, 3.5, 7);
                Box(context, 11, 3, 3, 5);
                break;
            case MockupIconKind.Gear:
                Ellipse(context, 8, 8, 2);
                Line(context, 8, 1.5, 8, 3.5);
                Line(context, 8, 12.5, 8, 14.5);
                Line(context, 1.5, 8, 3.5, 8);
                Line(context, 12.5, 8, 14.5, 8);
                Line(context, 3.4, 3.4, 4.8, 4.8);
                Line(context, 11.2, 11.2, 12.6, 12.6);
                Line(context, 3.4, 12.6, 4.8, 11.2);
                Line(context, 11.2, 4.8, 12.6, 3.4);
                break;
            case MockupIconKind.Shield:
                DrawShield(context);
                break;
            case MockupIconKind.Search:
                Ellipse(context, 7, 7, 4.5);
                Line(context, 10.5, 10.5, 14, 14);
                break;
            case MockupIconKind.More:
                context.DrawEllipse(_brush, null, P(3.5, 8), 1.2 * _scale, 1.2 * _scale);
                context.DrawEllipse(_brush, null, P(8, 8), 1.2 * _scale, 1.2 * _scale);
                context.DrawEllipse(_brush, null, P(12.5, 8), 1.2 * _scale, 1.2 * _scale);
                break;
            case MockupIconKind.Check:
                Polyline(context, (3, 8.5), (6.2, 11.5), (13, 4.5));
                break;
            case MockupIconKind.Up:
                Polyline(context, (4, 9.5), (8, 5.5), (12, 9.5));
                break;
            case MockupIconKind.Down:
                Polyline(context, (4, 6.5), (8, 10.5), (12, 6.5));
                break;
            case MockupIconKind.X:
                Line(context, 4, 4, 12, 12);
                Line(context, 12, 4, 4, 12);
                break;
            case MockupIconKind.Plus:
                Line(context, 8, 3, 8, 13);
                Line(context, 3, 8, 13, 8);
                break;
            case MockupIconKind.Trash:
                Line(context, 3, 4.5, 13, 4.5);
                Polyline(context, (6.5, 4.5), (6.5, 3), (9.5, 3), (9.5, 4.5));
                Polyline(context, (4.5, 4.5), (5, 13), (11, 13), (11.5, 4.5));
                break;
            case MockupIconKind.Back:
                Polyline(context, (10, 3.5), (5.5, 8), (10, 12.5));
                break;
            case MockupIconKind.ChevronDown:
                Polyline(context, (3.5, 6), (8, 10.5), (12.5, 6));
                break;
            case MockupIconKind.ChevronRight:
                Polyline(context, (6, 3.5), (10.5, 8), (6, 12.5));
                break;
            case MockupIconKind.Warn:
                context.DrawGeometry(null, _pen, BuildPolygon((8, 2.5), (14, 13), (2, 13)));
                Line(context, 8, 6.5, 8, 9.5);
                context.DrawEllipse(_brush, null, P(8, 11.2), 0.35 * _scale, 0.35 * _scale);
                break;
            case MockupIconKind.Pen:
                context.DrawGeometry(null, _pen, BuildPolygon((3, 13), (3.7, 10), (11, 2.7), (13.3, 5), (6, 12.3)));
                break;
            case MockupIconKind.Lock:
                Box(context, 3.5, 7, 9, 6.5);
                DrawLockArc(context);
                break;
            case MockupIconKind.Inbox:
                Polyline(context, (2.5, 9.5), (4, 3.5), (12, 3.5), (13.5, 9.5));
                Polyline(context, (13.5, 12.5), (2.5, 12.5), (2.5, 9.5));
                Polyline(context, (2.5, 9.5), (5.5, 9.5), (6.5, 11), (9.5, 11), (10.5, 9.5), (13.5, 9.5));
                break;
            case MockupIconKind.ChevronsUpDown:
                Polyline(context, (4.8, 6.2), (8, 3), (11.2, 6.2));
                Polyline(context, (4.8, 9.8), (8, 13), (11.2, 9.8));
                break;
            case MockupIconKind.Account:
                Ellipse(context, 8, 8, 6.6);
                Ellipse(context, 8, 6.4, 2.15);
                DrawAccountShoulders(context);
                break;
            case MockupIconKind.Folder:
                DrawFolder(context);
                break;
            case MockupIconKind.Server:
                Box(context, 2.2, 2.5, 11.6, 4.6);
                Box(context, 2.2, 8.9, 11.6, 4.6);
                Line(context, 4.4, 4.8, 4.6, 4.8);
                Line(context, 4.4, 11.2, 4.6, 11.2);
                Line(context, 7, 4.8, 11, 4.8);
                Line(context, 7, 11.2, 11, 11.2);
                break;
        }
    }

    private Point P(double x, double y) => new(_origin.X + x * _scale, _origin.Y + y * _scale);

    private void Line(DrawingContext context, double x1, double y1, double x2, double y2)
    {
        context.DrawLine(_pen, P(x1, y1), P(x2, y2));
    }

    private void Ellipse(DrawingContext context, double cx, double cy, double radius)
    {
        context.DrawEllipse(null, _pen, P(cx, cy), radius * _scale, radius * _scale);
    }

    private void Box(DrawingContext context, double x, double y, double width, double height)
    {
        var rect = new Rect(P(x, y), new Size(width * _scale, height * _scale));
        context.DrawRectangle(null, _pen, new RoundedRect(rect, _scale));
    }

    private void Polyline(DrawingContext context, params (double X, double Y)[] points)
    {
        if (points.Length < 2)
        {
            return;
        }

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(P(points[0].X, points[0].Y), false);
            for (var i = 1; i < points.Length; i++)
            {
                ctx.LineTo(P(points[i].X, points[i].Y), true);
            }

            ctx.EndFigure(false);
        }

        context.DrawGeometry(null, _pen, geometry);
    }

    private StreamGeometry BuildPolygon(params (double X, double Y)[] points)
    {
        var geometry = new StreamGeometry();
        using var ctx = geometry.Open();
        ctx.BeginFigure(P(points[0].X, points[0].Y), false);
        for (var i = 1; i < points.Length; i++)
        {
            ctx.LineTo(P(points[i].X, points[i].Y), true);
        }

        ctx.EndFigure(true);
        return geometry;
    }

    private void DrawShield(DrawingContext context)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(P(8, 1.6), false);
            ctx.LineTo(P(13, 3.6), true);
            ctx.LineTo(P(13, 7.5), true);
            ctx.ArcTo(P(8, 14.4), new Size(5 * _scale, 5 * _scale), 0, false, SweepDirection.Clockwise, true);
            ctx.ArcTo(P(3, 7.5), new Size(5 * _scale, 5 * _scale), 0, false, SweepDirection.Clockwise, true);
            ctx.LineTo(P(3, 3.6), true);
            ctx.EndFigure(true);
        }

        context.DrawGeometry(null, _pen, geometry);
        Polyline(context, (5.9, 8), (7.4, 9.5), (10.2, 6.5));
    }

    private void DrawLockArc(DrawingContext context)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(P(5.5, 7), false);
            ctx.LineTo(P(5.5, 5), true);
            ctx.ArcTo(P(10.5, 5), new Size(2.5 * _scale, 2.5 * _scale), 0, false, SweepDirection.Clockwise, true);
            ctx.LineTo(P(10.5, 7), true);
            ctx.EndFigure(false);
        }

        context.DrawGeometry(null, _pen, geometry);
    }

    private void DrawAccountShoulders(DrawingContext context)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(P(4.1, 13.1), false);
            ctx.ArcTo(P(11.9, 13.1), new Size(4.1 * _scale, 4.1 * _scale), 0, false, SweepDirection.Clockwise, true);
            ctx.EndFigure(false);
        }

        context.DrawGeometry(null, _pen, geometry);
    }

    private void DrawFolder(DrawingContext context)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(P(2, 4.2), true);
            ctx.LineTo(P(6.1, 4.2), true);
            ctx.LineTo(P(7.4, 5.7), true);
            ctx.LineTo(P(14, 5.7), true);
            ctx.LineTo(P(14, 12.7), true);
            ctx.LineTo(P(2, 12.7), true);
            ctx.EndFigure(true);
        }

        context.DrawGeometry(_brush, null, geometry);
    }
}
