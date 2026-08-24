using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace PsychroPrint.Rendering;

public static class WpfSceneRenderer
{
    public static DrawingImage CreateDrawingImage(ChartScene scene)
    {
        var visual = CreateDrawingVisual(scene, 1.0);
        var image = new DrawingImage(visual.Drawing);
        image.Freeze();
        return image;
    }

    public static DrawingVisual CreateDrawingVisual(ChartScene scene, double scale)
    {
        var visual = new DrawingVisual();
        using var context = visual.RenderOpen();
        context.PushTransform(new ScaleTransform(scale, scale));

        foreach (var element in scene.Elements)
            DrawElement(context, element);

        context.Pop();
        return visual;
    }

    private static void DrawElement(DrawingContext context, SceneElement element)
    {
        switch (element)
        {
            case SceneLine line:
                context.DrawLine(Pen(line.Stroke, line.StrokeWidth, line.Dash), Point(line.Start), Point(line.End));
                break;

            case ScenePolyline polyline when polyline.Points.Count >= 2:
                var geometry = new StreamGeometry();
                using (var geometryContext = geometry.Open())
                {
                    geometryContext.BeginFigure(Point(polyline.Points[0]), false, false);
                    geometryContext.PolyLineTo(polyline.Points.Skip(1).Select(Point).ToList(), true, false);
                }
                geometry.Freeze();
                context.DrawGeometry(null, Pen(polyline.Stroke, polyline.StrokeWidth, polyline.Dash), geometry);
                break;

            case ScenePolygon polygon when polygon.Points.Count >= 3:
                var polygonGeometry = new StreamGeometry();
                using (var polygonContext = polygonGeometry.Open())
                {
                    polygonContext.BeginFigure(Point(polygon.Points[0]), true, true);
                    polygonContext.PolyLineTo(polygon.Points.Skip(1).Select(Point).ToList(), true, false);
                }
                polygonGeometry.Freeze();
                context.DrawGeometry(
                    Brush(polygon.Fill),
                    polygon.Stroke is null ? null : Pen(polygon.Stroke.Value, polygon.StrokeWidth, null),
                    polygonGeometry);
                break;

            case SceneRectangle rectangle:
                context.DrawRectangle(
                    Brush(rectangle.Fill),
                    rectangle.Stroke is null ? null : Pen(rectangle.Stroke.Value, rectangle.StrokeWidth, null),
                    Rect(rectangle.Bounds));
                break;

            case SceneCircle circle:
                context.DrawEllipse(
                    Brush(circle.Fill),
                    circle.Stroke is null ? null : Pen(circle.Stroke.Value, circle.StrokeWidth, null),
                    Point(circle.Center),
                    circle.Radius,
                    circle.Radius);
                break;

            case SceneText text:
                DrawText(context, text);
                break;
        }
    }

    private static void DrawText(DrawingContext context, SceneText text)
    {
        var typeface = new Typeface(
            new FontFamily("Arial"),
            FontStyles.Normal,
            text.Bold ? FontWeights.Bold : FontWeights.Normal,
            FontStretches.Normal);
        var formatted = new FormattedText(
            text.Text,
            CultureInfo.GetCultureInfo("en-US"),
            FlowDirection.LeftToRight,
            typeface,
            text.FontSize,
            Brush(text.Fill)!,
            1.0);

        var x = text.Anchor switch
        {
            TextAnchor.Middle => text.Position.X - formatted.WidthIncludingTrailingWhitespace / 2,
            TextAnchor.End => text.Position.X - formatted.WidthIncludingTrailingWhitespace,
            _ => text.Position.X,
        };

        if (Math.Abs(text.RotationDegrees) > 0.001)
            context.PushTransform(new RotateTransform(text.RotationDegrees, text.Position.X, text.Position.Y));

        context.DrawText(formatted, new Point(x, text.Position.Y - formatted.Baseline));

        if (Math.Abs(text.RotationDegrees) > 0.001)
            context.Pop();
    }

    private static Point Point(ScenePoint point) => new(point.X, point.Y);
    private static Rect Rect(SceneRect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);

    private static SolidColorBrush? Brush(SceneColor? color)
    {
        if (color is null)
            return null;
        var brush = new SolidColorBrush(Color.FromRgb(color.Value.R, color.Value.G, color.Value.B));
        brush.Freeze();
        return brush;
    }

    private static Pen Pen(SceneColor color, double width, double[]? dash)
    {
        var pen = new Pen(Brush(color), width)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        if (dash is { Length: > 0 })
            pen.DashStyle = new DashStyle(dash, 0);
        pen.Freeze();
        return pen;
    }
}
