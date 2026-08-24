namespace PsychroPrint.Rendering;

public readonly record struct SceneColor(byte R, byte G, byte B)
{
    public static SceneColor FromHex(string hex)
    {
        var value = hex.TrimStart('#');
        if (value.Length != 6)
            throw new ArgumentException("Colors must use six hexadecimal digits.", nameof(hex));

        return new SceneColor(
            Convert.ToByte(value[..2], 16),
            Convert.ToByte(value.Substring(2, 2), 16),
            Convert.ToByte(value.Substring(4, 2), 16));
    }
}

public readonly record struct ScenePoint(double X, double Y);
public readonly record struct SceneRect(double X, double Y, double Width, double Height);

public enum TextAnchor
{
    Start,
    Middle,
    End,
}

public abstract record SceneElement;

public sealed record SceneLine(
    ScenePoint Start,
    ScenePoint End,
    SceneColor Stroke,
    double StrokeWidth = 0.5,
    double[]? Dash = null) : SceneElement;

public sealed record ScenePolyline(
    IReadOnlyList<ScenePoint> Points,
    SceneColor Stroke,
    double StrokeWidth = 0.5,
    double[]? Dash = null) : SceneElement;

public sealed record ScenePolygon(
    IReadOnlyList<ScenePoint> Points,
    SceneColor? Fill,
    SceneColor? Stroke = null,
    double StrokeWidth = 0.5) : SceneElement;

public sealed record SceneRectangle(
    SceneRect Bounds,
    SceneColor? Fill,
    SceneColor? Stroke = null,
    double StrokeWidth = 0.5) : SceneElement;

public sealed record SceneCircle(
    ScenePoint Center,
    double Radius,
    SceneColor? Fill,
    SceneColor? Stroke = null,
    double StrokeWidth = 0.5) : SceneElement;

public sealed record SceneText(
    string Text,
    ScenePoint Position,
    double FontSize,
    SceneColor Fill,
    bool Bold = false,
    TextAnchor Anchor = TextAnchor.Start,
    double RotationDegrees = 0) : SceneElement;

public sealed class ChartScene
{
    public ChartScene(double pageWidth, double pageHeight)
    {
        PageWidth = pageWidth;
        PageHeight = pageHeight;
    }

    public double PageWidth { get; }
    public double PageHeight { get; }
    public List<SceneElement> Elements { get; } = [];
    public SceneRect PlotBounds { get; set; }

    public void Add(SceneElement element) => Elements.Add(element);
}
