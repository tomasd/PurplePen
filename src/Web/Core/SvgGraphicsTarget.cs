using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using PurplePen.Graphics2D;

namespace PurplePen.Web
{
    /// <summary>
    /// Writes what is drawn into it as JSON that the web application shows as SVG: an array of { path, width, flat, sharp, alternate,
    /// color, opacity, clip } and { text, matrix, length, font, size, bold, italic, color }. Coordinates are those of the map, with the Y axis pointing
    /// down as in SVG. A shape without a width is filled, and one without a color has the color of the course.
    /// Bitmaps aren't supported.
    /// </summary>
    public sealed class SvgGraphicsTarget : IGraphicsTarget
    {
        /// <summary>
        /// Draw with this color to get shapes in the color of the course. Its 50% variant becomes a half transparent one.
        /// Nobody chooses this one for an object, because the user interface has only whole percents.
        /// </summary>
        public static readonly CmykColor CourseColor = CmykColor.FromCmyk(0, 1, 0, 0.001F);
        private static readonly CmykColor HalfCourseColor = CmykColor.FromCmyk(0, 0.5F, 0, 0.0005F);

        private record Pen(CmykColor Color, float Width, LineCapMode Caps, LineJoinMode Join);
        private record Font(string Family, float EmHeight, TextEffects Effects);
        private record Shape(Pen? Pen, CmykColor Color, string? Clip, bool Alternate, StringBuilder Path);

        private readonly Dictionary<object, object> resources = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        private readonly Stack<Matrix> transforms = new Stack<Matrix>();
        private readonly Stack<string?> clips = new Stack<string?>();
        private readonly List<object> output = new List<object>();      // Shapes, and texts as actions that write them.

        /// <summary>
        /// Creates an empty drawing.
        /// </summary>
        public SvgGraphicsTarget()
        {
            transforms.Push(new Matrix(1, 0, 0, -1, 0, 0));
        }

        /// <summary>
        /// Gets the drawing.
        /// </summary>
        /// <returns>JSON array, "[]" if nothing was drawn.</returns>
        public string ToJson()
        {
            using MemoryStream stream = new MemoryStream();
            using (Utf8JsonWriter json = new Utf8JsonWriter(stream)) {
                json.WriteStartArray();
                foreach (object item in output) {
                    json.WriteStartObject();
                    if (item is Shape shape)
                        WriteShape(json, shape);
                    else
                        ((Action<Utf8JsonWriter>)item)(json);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        // Write the properties of a shape.
        private static void WriteShape(Utf8JsonWriter json, Shape shape)
        {
            json.WriteString("path", shape.Path.ToString());
            if (shape.Pen != null) {
                json.WriteNumber("width", Math.Round(shape.Pen.Width, 3));
                if (shape.Pen.Caps == LineCapMode.Flat)
                    json.WriteBoolean("flat", true);
                if (shape.Pen.Join == LineJoinMode.Miter)
                    json.WriteBoolean("sharp", true);
            }
            else if (shape.Alternate)
                json.WriteBoolean("alternate", true);
            WriteColor(json, shape.Color);
            if (shape.Clip != null)
                json.WriteString("clip", shape.Clip);
        }

        // Write the color, unless it is the one of the course.
        private static void WriteColor(Utf8JsonWriter json, CmykColor color)
        {
            if (color.Equals(CourseColor))
                return;
            if (color.Equals(HalfCourseColor)) {
                json.WriteNumber("opacity", 0.5);
                return;
            }
            Color rgb = Graphics2D.ColorConverter.ToColor(color);
            json.WriteString("color", $"#{rgb.R:x2}{rgb.G:x2}{rgb.B:x2}");
        }

        // Add a path. Paths that follow each other and look the same are joined, for example the lines of a hatched area.
        private void Add(object key, bool isStroke, string path, bool alternate = false)
        {
            Pen? pen = isStroke ? (Pen)resources[key] : null;
            if (pen != null)
                pen = pen with { Width = pen.Width * Scale };
            CmykColor color = pen?.Color ?? (CmykColor)resources[key];
            string? clip = clips.Count > 0 ? clips.Peek() : null;
            if (pen != null && output.LastOrDefault() is Shape last && pen.Equals(last.Pen) && clip == last.Clip)
                last.Path.Append(path);
            else
                output.Add(new Shape(pen, color, clip, alternate, new StringBuilder(path)));
        }

        // How many times longer lines are in the result. All transforms of course objects keep proportions.
        private float Scale
        {
            get {
                float[] elements = transforms.Peek().Elements;
                return (float)Math.Sqrt(Math.Abs(elements[0] * elements[3] - elements[1] * elements[2]));
            }
        }

        // Convert points to the coordinates of the result, as text.
        private string Format(params PointF[] points)
        {
            PointF[] transformed = (PointF[])points.Clone();
            transforms.Peek().TransformPoints(transformed);
            return string.Join(" ", transformed.Select(point => FormattableString.Invariant($"{Math.Round(point.X, 2)} {Math.Round(point.Y, 2)}")));
        }

        // Get the path of a line, closed or not.
        private string FormatLine(PointF[] points, bool closed) => $"M{Format(points[0])}L{Format(points.Skip(1).ToArray())}{(closed ? "z" : "")}";

        // Get the path of parts.
        private string FormatParts(List<GraphicsPathPart> parts) => string.Concat(parts.Select(part => part.Kind switch {
            GraphicsPathPartKind.Start => "M" + Format(part.Points),
            GraphicsPathPartKind.Lines => "L" + Format(part.Points),
            GraphicsPathPartKind.Beziers => "C" + Format(part.Points),
            _ => "z",
        }));

        // Get the points of an arc of an ellipse, near enough to look smooth. Angles are in degrees.
        private static PointF[] GetArc(PointF center, float radiusX, float radiusY, float start, float sweep)
        {
            int count = Math.Max(2, (int)Math.Ceiling(Math.Abs(sweep) / 5));
            return Enumerable.Range(0, count + 1).Select(index => {
                double angle = (start + sweep * index / count) * Math.PI / 180;
                return new PointF((float)(center.X + radiusX * Math.Cos(angle)), (float)(center.Y + radiusY * Math.Sin(angle)));
            }).ToArray();
        }

        // Get the corners of a rectangle.
        private static PointF[] GetCorners(RectangleF rect) =>
            new[] { new PointF(rect.Left, rect.Top), new PointF(rect.Right, rect.Top), new PointF(rect.Right, rect.Bottom), new PointF(rect.Left, rect.Bottom) };

        #region IGraphicsTarget, see there

        public float Intensity { get; set; } = 1;
        public bool SupportsPatternBrushes => false;

        public void PushTransform(Matrix matrix)
        {
            Matrix transform = transforms.Peek().Clone();
            transform.Multiply(matrix, MatrixOrder.Prepend);
            transforms.Push(transform);
        }
        public void PopTransform() => transforms.Pop();

        // Only the innermost clip is used. Course objects don't have more of them.
        public void PushClip(object pathKey) => clips.Push(FormatParts((List<GraphicsPathPart>)resources[pathKey]));
        public void PushClip(RectangleF rectangle) => clips.Push(FormatLine(GetCorners(rectangle), true));
        public void PushClip(RectangleF[] rectangles) => clips.Push(string.Concat(rectangles.Select(rectangle => FormatLine(GetCorners(rectangle), true))));
        public void PushClip(List<GraphicsPathPart> parts, AreaFillMode windingMode) => clips.Push(FormatParts(parts));
        public void PopClip() => clips.Pop();

        public void PushAntiAliasing(bool antiAlias) { }
        public void PopAntiAliasing() { }
        public bool PushBlending(BlendMode blendMode) => false;
        public void PopBlending() { }

        public void CreatePath(object key, List<GraphicsPathPart> parts, AreaFillMode windingMode) => resources[key] = parts;
        public void CreateSolidBrush(object key, CmykColor color) => resources[key] = color;
        public IBrushTarget CreatePatternBrush(SizeF size, float angle, int bitmapWidth, int bitmapHeight) => throw new NotSupportedException();
        public void CreatePen(object key, object brushKey, float width, LineCapMode caps, LineJoinMode join, float miterLimit) => CreatePen(key, (CmykColor)resources[brushKey], width, caps, join, miterLimit);
        public void CreatePen(object key, CmykColor color, float width, LineCapMode caps, LineJoinMode join, float miterLimit) => resources[key] = new Pen(color, width, caps, join);
        public void CreateFont(object key, string familyName, float emHeight, TextEffects effects) => resources[key] = new Font(familyName, emHeight, effects);
        public bool HasPath(object pathKey) => resources.ContainsKey(pathKey);
        public bool HasBrush(object brushKey) => resources.ContainsKey(brushKey);
        public bool HasPen(object penKey) => resources.ContainsKey(penKey);
        public bool HasFont(object fontKey) => resources.ContainsKey(fontKey);

        public void DrawLine(object penKey, PointF start, PointF finish) => Add(penKey, true, FormatLine(new[] { start, finish }, false));
        public void DrawArc(object penKey, PointF center, float radius, float startAngle, float sweepAngle) => Add(penKey, true, FormatLine(GetArc(center, radius, radius, startAngle, sweepAngle), false));
        public void DrawEllipse(object penKey, PointF center, float radiusX, float radiusY) => Add(penKey, true, FormatLine(GetArc(center, radiusX, radiusY, 0, 360), true));
        public void FillEllipse(object brushKey, PointF center, float radiusX, float radiusY) => Add(brushKey, false, FormatLine(GetArc(center, radiusX, radiusY, 0, 360), true));
        public void DrawRectangle(object penKey, RectangleF rect) => Add(penKey, true, FormatLine(GetCorners(rect), true));
        public void FillRectangle(object brushKey, RectangleF rect) => Add(brushKey, false, FormatLine(GetCorners(rect), true));
        public void DrawPolygon(object penKey, PointF[] pts) => Add(penKey, true, FormatLine(pts, true));
        public void DrawPolyline(object penKey, PointF[] pts) => Add(penKey, true, FormatLine(pts, false));
        public void FillPolygon(object brushKey, PointF[] pts, AreaFillMode windingMode) => Add(brushKey, false, FormatLine(pts, true), windingMode == AreaFillMode.Alternate);
        public void DrawPath(object penKey, object pathKey) => DrawPath(penKey, (List<GraphicsPathPart>)resources[pathKey]);
        public void DrawPath(object penKey, List<GraphicsPathPart> parts) => Add(penKey, true, FormatParts(parts));
        public void FillPath(object brushKey, object pathKey) => FillPath(brushKey, (List<GraphicsPathPart>)resources[pathKey], AreaFillMode.Alternate);
        public void FillPath(object brushKey, List<GraphicsPathPart> parts, AreaFillMode windingMode) => Add(brushKey, false, FormatParts(parts), windingMode == AreaFillMode.Alternate);

        public void DrawText(string text, object fontKey, object brushKey, PointF upperLeft)
        {
            Font font = (Font)resources[fontKey];
            CmykColor color = (CmykColor)resources[brushKey];
            using ITextFaceMetrics metrics = Services.TextMetricsProvider.GetTextFaceMetrics(font.Family, font.EmHeight, font.Effects);
            float width = metrics.GetTextWidth(text);
            float[] elements = transforms.Peek().Elements;
            PointF[] baseline = { new PointF(upperLeft.X, upperLeft.Y + metrics.Ascent) };
            transforms.Peek().TransformPoints(baseline);
            float[] matrix = { elements[0], elements[1], elements[2], elements[3], baseline[0].X, baseline[0].Y };

            output.Add((Action<Utf8JsonWriter>)(json => {
                json.WriteString("text", text);
                json.WriteStartArray("matrix");
                foreach (float element in matrix)
                    json.WriteNumberValue(Math.Round(element, 4));
                json.WriteEndArray();
                json.WriteNumber("length", Math.Round(width, 3));
                json.WriteString("font", font.Family);
                json.WriteNumber("size", Math.Round(font.EmHeight, 3));
                if (font.Effects.HasFlag(TextEffects.Bold))
                    json.WriteBoolean("bold", true);
                if (font.Effects.HasFlag(TextEffects.Italic))
                    json.WriteBoolean("italic", true);
                WriteColor(json, color);
            }));
        }

        public void DrawTextOutline(string text, object fontKey, object penKey, PointF upperLeft) { }
        public void DrawBitmap(IGraphicsBitmap bm, RectangleF rectangle, BitmapScaling scalingMode) { }
        public void DrawBitmapPart(IGraphicsBitmap bm, int x, int y, int width, int height, RectangleF rectange, BitmapScaling scalingMode) { }

        public void Dispose() { }

        #endregion
    }
}
