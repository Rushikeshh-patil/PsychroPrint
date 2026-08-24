using System.Globalization;
using System.IO;
using System.Text;
using PsychroPrint.Rendering;

namespace PsychroPrint.Services;

public static class PdfExporter
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static void Export(ChartScene scene, string outputPath, string title)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var content = BuildContentStream(scene);
        var objects = new List<byte[]>
        {
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
            Ascii("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Ascii($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Number(scene.PageWidth)} {Number(scene.PageHeight)}] /Resources << /Font << /F1 4 0 R /F2 5 0 R >> >> /Contents 6 0 R >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
            StreamObject(content),
            Ascii($"<< /Title ({EscapeText(title)}) /Author (SC Engineers) /Creator (PsychroPrint 1.0 - PsychroLib 2.5.0) /Producer (PsychroPrint vector PDF exporter) >>"),
        };

        using var stream = File.Create(outputPath);
        WriteAscii(stream, "%PDF-1.4\n%");
        stream.Write([0xE2, 0xE3, 0xCF, 0xD3]);
        WriteAscii(stream, "\n");

        var offsets = new List<long> { 0 };
        for (var index = 0; index < objects.Count; index++)
        {
            offsets.Add(stream.Position);
            WriteAscii(stream, $"{index + 1} 0 obj\n");
            stream.Write(objects[index]);
            WriteAscii(stream, "\nendobj\n");
        }

        var xrefOffset = stream.Position;
        WriteAscii(stream, $"xref\n0 {objects.Count + 1}\n");
        WriteAscii(stream, "0000000000 65535 f \n");
        foreach (var offset in offsets.Skip(1))
            WriteAscii(stream, $"{offset:0000000000} 00000 n \n");

        WriteAscii(stream, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R /Info 7 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");
    }

    private static byte[] BuildContentStream(ChartScene scene)
    {
        var builder = new StringBuilder(512 * 1024);
        builder.Append("1 J 1 j\n");

        foreach (var element in scene.Elements)
        {
            switch (element)
            {
                case SceneLine line:
                    SetStroke(builder, line.Stroke, line.StrokeWidth, line.Dash);
                    builder.AppendFormat(Invariant, "{0} {1} m {2} {3} l S\n",
                        Number(line.Start.X), Number(Y(scene, line.Start.Y)),
                        Number(line.End.X), Number(Y(scene, line.End.Y)));
                    break;

                case ScenePolyline polyline when polyline.Points.Count >= 2:
                    SetStroke(builder, polyline.Stroke, polyline.StrokeWidth, polyline.Dash);
                    AppendPath(builder, scene, polyline.Points, false);
                    builder.Append("S\n");
                    break;

                case ScenePolygon polygon when polygon.Points.Count >= 3:
                    SetPaint(builder, polygon.Fill, polygon.Stroke, polygon.StrokeWidth);
                    AppendPath(builder, scene, polygon.Points, true);
                    builder.Append(polygon.Fill is not null && polygon.Stroke is not null ? "B\n" : polygon.Fill is not null ? "f\n" : "S\n");
                    break;

                case SceneRectangle rectangle:
                    SetPaint(builder, rectangle.Fill, rectangle.Stroke, rectangle.StrokeWidth);
                    builder.AppendFormat(Invariant, "{0} {1} {2} {3} re {4}\n",
                        Number(rectangle.Bounds.X),
                        Number(scene.PageHeight - rectangle.Bounds.Y - rectangle.Bounds.Height),
                        Number(rectangle.Bounds.Width),
                        Number(rectangle.Bounds.Height),
                        rectangle.Fill is not null && rectangle.Stroke is not null ? "B" : rectangle.Fill is not null ? "f" : "S");
                    break;

                case SceneCircle circle:
                    SetPaint(builder, circle.Fill, circle.Stroke, circle.StrokeWidth);
                    AppendCircle(builder, scene, circle.Center, circle.Radius);
                    builder.Append(circle.Fill is not null && circle.Stroke is not null ? "B\n" : circle.Fill is not null ? "f\n" : "S\n");
                    break;

                case SceneText text:
                    AppendText(builder, scene, text);
                    break;
            }
        }

        return Ascii(builder.ToString());
    }

    private static void AppendPath(StringBuilder builder, ChartScene scene, IReadOnlyList<ScenePoint> points, bool close)
    {
        builder.AppendFormat(Invariant, "{0} {1} m ", Number(points[0].X), Number(Y(scene, points[0].Y)));
        for (var index = 1; index < points.Count; index++)
        {
            builder.AppendFormat(Invariant, "{0} {1} l ", Number(points[index].X), Number(Y(scene, points[index].Y)));
            if (index % 12 == 0)
                builder.Append('\n');
        }
        if (close)
            builder.Append("h ");
    }

    private static void AppendCircle(StringBuilder builder, ChartScene scene, ScenePoint center, double radius)
    {
        const double kappa = 0.5522847498307936;
        var x = center.X;
        var y = Y(scene, center.Y);
        var c = radius * kappa;
        builder.AppendFormat(Invariant,
            "{0} {1} m {2} {3} {4} {5} {6} {7} c {8} {9} {10} {11} {12} {13} c {14} {15} {16} {17} {18} {19} c {20} {21} {22} {23} {24} {25} c h ",
            Number(x + radius), Number(y),
            Number(x + radius), Number(y + c), Number(x + c), Number(y + radius), Number(x), Number(y + radius),
            Number(x - c), Number(y + radius), Number(x - radius), Number(y + c), Number(x - radius), Number(y),
            Number(x - radius), Number(y - c), Number(x - c), Number(y - radius), Number(x), Number(y - radius),
            Number(x + c), Number(y - radius), Number(x + radius), Number(y - c), Number(x + radius), Number(y));
    }

    private static void AppendText(StringBuilder builder, ChartScene scene, SceneText text)
    {
        SetFill(builder, text.Fill);
        var width = EstimateTextWidth(text.Text, text.FontSize);
        var anchorFraction = text.Anchor switch
        {
            TextAnchor.Middle => 0.5,
            TextAnchor.End => 1.0,
            _ => 0.0,
        };
        var positionY = Y(scene, text.Position.Y);
        var theta = -text.RotationDegrees * Math.PI / 180.0;
        var cosine = Math.Cos(theta);
        var sine = Math.Sin(theta);
        var x = text.Position.X - anchorFraction * width * cosine;
        var y = positionY - anchorFraction * width * sine;

        builder.AppendFormat(Invariant,
            "BT /{0} {1} Tf {2} {3} {4} {5} {6} {7} Tm ({8}) Tj ET\n",
            text.Bold ? "F2" : "F1",
            Number(text.FontSize),
            Number(cosine), Number(sine), Number(-sine), Number(cosine),
            Number(x), Number(y),
            EscapeText(text.Text));
    }

    private static void SetPaint(StringBuilder builder, SceneColor? fill, SceneColor? stroke, double strokeWidth)
    {
        if (fill is not null)
            SetFill(builder, fill.Value);
        if (stroke is not null)
            SetStroke(builder, stroke.Value, strokeWidth, null);
    }

    private static void SetFill(StringBuilder builder, SceneColor color)
        => builder.AppendFormat(Invariant, "{0} {1} {2} rg\n", Number(color.R / 255.0), Number(color.G / 255.0), Number(color.B / 255.0));

    private static void SetStroke(StringBuilder builder, SceneColor color, double width, double[]? dash)
    {
        builder.AppendFormat(Invariant, "{0} {1} {2} RG {3} w ",
            Number(color.R / 255.0), Number(color.G / 255.0), Number(color.B / 255.0), Number(width));
        if (dash is { Length: > 0 })
            builder.Append('[').Append(string.Join(' ', dash.Select(Number))).Append("] 0 d\n");
        else
            builder.Append("[] 0 d\n");
    }

    private static double EstimateTextWidth(string text, double fontSize)
    {
        var units = 0.0;
        foreach (var character in text)
        {
            units += character switch
            {
                ' ' => 0.278,
                'I' or 'i' or 'l' or '1' or '|' => 0.278,
                'M' or 'W' or 'm' or 'w' => 0.82,
                >= 'A' and <= 'Z' => 0.64,
                >= '0' and <= '9' => 0.556,
                _ => 0.50,
            };
        }
        return units * fontSize;
    }

    private static byte[] StreamObject(byte[] content)
    {
        using var stream = new MemoryStream(content.Length + 80);
        WriteAscii(stream, $"<< /Length {content.Length} >>\nstream\n");
        stream.Write(content);
        WriteAscii(stream, "\nendstream");
        return stream.ToArray();
    }

    private static byte[] Ascii(string value) => Encoding.ASCII.GetBytes(value);
    private static void WriteAscii(Stream stream, string value) => stream.Write(Ascii(value));
    private static double Y(ChartScene scene, double topDownY) => scene.PageHeight - topDownY;
    private static string Number(double value) => value.ToString("0.###", Invariant);

    private static string EscapeText(string value)
    {
        var builder = new StringBuilder(value.Length + 8);
        foreach (var character in value)
        {
            var safe = character is >= ' ' and <= '~' ? character : '?';
            if (safe is '(' or ')' or '\\')
                builder.Append('\\');
            builder.Append(safe);
        }
        return builder.ToString();
    }
}
