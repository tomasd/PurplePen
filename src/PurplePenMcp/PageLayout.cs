using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using PurplePen.Graphics2D;
using PurplePen.MapModel;

namespace PurplePen.Mcp
{
    /// <summary>
    /// The printed page of a course or course part, to convert between mm on paper (from the top left corner) and map coordinates.
    /// </summary>
    /// <param name="MapRectangle">The printed part of the map, in map coordinates.</param>
    /// <param name="Printed">Where that part is on the paper, in mm.</param>
    /// <param name="Paper">Size of the paper in mm, in the orientation that is printed.</param>
    /// <param name="Ratio">Map units per mm on paper.</param>
    public sealed record PrintedPage(RectangleF MapRectangle, RectangleF Printed, SizeF Paper, float Ratio)
    {
        /// <summary>Converts a rectangle on paper to map coordinates.</summary>
        public RectangleF ToMap(RectangleF rect)
        {
            // Y is up on the map, and down on paper.
            return new RectangleF(MapRectangle.Left + (rect.Left - Printed.Left) * Ratio, MapRectangle.Bottom - (rect.Bottom - Printed.Top) * Ratio,
                                  rect.Width * Ratio, rect.Height * Ratio);
        }

        /// <summary>Converts a rectangle in map coordinates to paper.</summary>
        public RectangleF ToPaper(RectangleF rect)
        {
            return new RectangleF(Printed.Left + (rect.Left - MapRectangle.Left) / Ratio, Printed.Top + (MapRectangle.Bottom - rect.Bottom) / Ratio,
                                  rect.Width / Ratio, rect.Height / Ratio);
        }
    }

    /// <summary>
    /// A special object of Purple Pen to create: a white area, line, rectangle, image, a single line of text, or descriptions, which have
    /// the size of a box in LineWidth. Bounds are mm on paper.
    /// </summary>
    internal sealed record LayoutPart(SpecialKind Kind, RectangleF Bounds, SpecialColor Color, float LineWidth = 0, bool RisingLine = false,
                                      string Text = "", string Font = "", bool Bold = false, bool Italic = false, float EmHeight = 0,
                                      IGraphicsBitmap? Bitmap = null, byte[]? ImageData = null, string ImageName = "", float Anchor = 0, int Columns = 1);

    /// <summary>
    /// Splits layout items into the simple parts that Purple Pen can draw.
    /// </summary>
    internal sealed class LayoutPartBuilder
    {
        private const string DefaultFont = "Roboto";
        private const float PointToMm = 25.4F / 72F;
        private const float LineSpacing = 1.2F;             // relative to the font size
        private const float CellPadding = 0.35F;            // relative to the font size
        private const float CenterTolerance = 1F;           // mm
        private const float WhiteMargin = 0.5F;             // mm around text

        private readonly Func<string, string> expandText;
        private readonly Func<float, int, SizeF> measureDescriptions;

        /// <param name="expandText">Replaces macros such as $(CourseName).</param>
        /// <param name="measureDescriptions">Gets the size of the descriptions in mm on paper from the size of a box and the number of columns.</param>
        public LayoutPartBuilder(Func<string, string> expandText, Func<float, int, SizeF> measureDescriptions)
        {
            this.expandText = expandText;
            this.measureDescriptions = measureDescriptions;
        }

        /// <summary>
        /// Creates the parts of an item. Throws a ToolException if something is wrong with it.
        /// </summary>
        public List<LayoutPart> Build(LayoutItem item)
        {
            foreach (double? number in new double?[] { item.X, item.Y, item.Width, item.Height, item.SizePt, item.LineWidth, item.BoxSize }.Concat((item.ColumnWidths ?? Array.Empty<double>()).Cast<double?>())) {
                if (number != null && !(Math.Abs(number.Value) <= 5000))
                    throw new ToolException("Positions and sizes must be reasonable numbers in mm.");
            }
            if (item.LineWidth < 0 || item.LineWidth > 20)
                throw new ToolException("lineWidth must be between 0 and 20 mm.");

            if (item.Width <= 0 && item.Type.Trim().ToLowerInvariant() != "line")
                throw new ToolException("width must be more than 0.");

            SpecialColor color = ParseColor(item.Color ?? "black");
            switch (item.Type.Trim().ToLowerInvariant()) {
                case "text":
                    return BuildText(item, color);
                case "table":
                    return BuildTable(item, color);
                case "image":
                    return new List<LayoutPart> { BuildImage(item) };
                case "white":
                    return new List<LayoutPart> { new LayoutPart(SpecialKind.WhiteOut, Box(item), color) };
                case "rectangle":
                    return new List<LayoutPart> { new LayoutPart(SpecialKind.Rectangle, Box(item), color, VisibleLineWidth(item)) };
                case "line":
                    float width = (float)(item.Width ?? 0), height = (float)(item.Height ?? 0);
                    if (width == 0 && height == 0)
                        throw new ToolException("A line needs a width, a height or both.");
                    RectangleF bounds = Geometry.RectFromPoints((float)item.X, (float)item.Y, (float)item.X + width, (float)item.Y + height);
                    return new List<LayoutPart> { new LayoutPart(SpecialKind.Line, bounds, color, VisibleLineWidth(item), width * height < 0) };
                case "descriptions":
                    return BuildDescriptions(item);
                default:
                    throw new ToolException($"Unknown type '{item.Type}'. Use text, image, table, rectangle, line, white or descriptions.");
            }
        }

        private List<LayoutPart> BuildDescriptions(LayoutItem item)
        {
            if (!(item.BoxSize >= 2 && item.BoxSize <= 20))
                throw new ToolException("boxSize must be between 2 and 20 mm.");
            if (item.DescriptionColumns < 1 || item.DescriptionColumns > 10)
                throw new ToolException("descriptionColumns must be between 1 and 10.");

            RectangleF bounds = new RectangleF(new PointF((float)item.X, (float)item.Y), measureDescriptions((float)item.BoxSize, item.DescriptionColumns));
            List<LayoutPart> parts = new List<LayoutPart>();
            if (item.White)
                parts.Add(new LayoutPart(SpecialKind.WhiteOut, bounds, SpecialColor.Black));
            parts.Add(new LayoutPart(SpecialKind.Descriptions, bounds, SpecialColor.Black, (float)item.BoxSize, Columns: item.DescriptionColumns));
            return parts;
        }

        private static float VisibleLineWidth(LayoutItem item)
        {
            return item.LineWidth > 0 ? (float)item.LineWidth : throw new ToolException("lineWidth must be more than 0.");
        }

        private static RectangleF Box(LayoutItem item)
        {
            if (!(item.Width > 0) || !(item.Height > 0))
                throw new ToolException($"A {item.Type} needs a width and a height.");
            return new RectangleF((float)item.X, (float)item.Y, (float)item.Width.Value, (float)item.Height.Value);
        }

        private static SpecialColor ParseColor(string text)
        {
            try {
                SpecialColor color = SpecialColor.Parse(text.Trim().ToLowerInvariant());
                if (color.Kind != SpecialColor.ColorKind.Custom || new float[] { color.CustomColor.Cyan, color.CustomColor.Magenta, color.CustomColor.Yellow, color.CustomColor.Black }.All(c => c >= 0 && c <= 1))
                    return color;
            }
            catch (FormatException) {
            }
            throw new ToolException($"Unknown color '{text}'. Use black, purple, or CMYK as four numbers from 0 to 1, such as 0,1,1,0.");
        }

        private static void CheckFont(LayoutItem item)
        {
            if (!(item.SizePt >= 1 && item.SizePt <= 500))
                throw new ToolException("sizePt must be between 1 and 500.");
            if (item.Font == null || !Services.TextMetricsProvider.TextFaceIsInstalled(item.Font))
                throw new ToolException($"The font '{item.Font}' is not installed on this computer.");
        }

        private static string[] SplitLines(string text)
        {
            return text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        }

        private static SizeF Measure(string text, LayoutItem item, bool bold)
        {
            using (ITextFaceMetrics metrics = Services.TextMetricsProvider.GetTextFaceMetrics(item.Font, EmHeight(item), Util.GetTextEffects(bold, item.Italic)))
                return metrics.GetTextSize(text);
        }

        private static float EmHeight(LayoutItem item)
        {
            return (float)item.SizePt * PointToMm;
        }

        private static LayoutPart TextLine(string text, float x, float y, SizeF size, LayoutItem item, bool bold, SpecialColor color)
        {
            return new LayoutPart(SpecialKind.Text, new RectangleF(x, y, size.Width, size.Height), color,
                                  Text: text, Font: item.Font, Bold: bold, Italic: item.Italic, EmHeight: EmHeight(item));
        }

        // Every line of the text is a separate object, so that it can be aligned.
        private List<LayoutPart> BuildText(LayoutItem item, SpecialColor color)
        {
            if (string.IsNullOrWhiteSpace(item.Text))
                throw new ToolException("A text item needs a text.");
            CheckFont(item);
            string align = (item.Align ?? "left").Trim().ToLowerInvariant();
            if (align is not ("left" or "center" or "right"))
                throw new ToolException("align must be left, center or right.");
            if (align != "left" && !(item.Width > 0))
                throw new ToolException("Text aligned to the center or right needs a width.");

            List<LayoutPart> lines = new List<LayoutPart>();
            float y = (float)item.Y;
            foreach (string line in SplitLines(item.Text)) {
                if (line.Trim().Length > 0) {
                    SizeF size = Measure(expandText(line), item, item.Bold);
                    if (item.Width > 0 && size.Width > item.Width + 0.05)
                        throw new ToolException($"The text '{expandText(line)}' is {size.Width:0.#} mm wide and doesn't fit in {item.Width} mm. Use a smaller size or more lines.");
                    float extra = (float)(item.Width ?? 0) - size.Width;
                    float x = (float)item.X + (align == "center" ? extra / 2 : align == "right" ? extra : 0);
                    lines.Add(TextLine(line, x, y, size, item, item.Bold, color));
                }
                y += EmHeight(item) * LineSpacing;
            }

            if (item.White)
                lines.Insert(0, new LayoutPart(SpecialKind.WhiteOut, RectangleF.Inflate(lines.Select(line => line.Bounds).Aggregate(RectangleF.Union), WhiteMargin, WhiteMargin), color));
            return lines;
        }

        private List<LayoutPart> BuildTable(LayoutItem item, SpecialColor color)
        {
            if (item.Rows == null || item.Rows.Length == 0 || item.Rows.Any(row => row == null || row.Length == 0))
                throw new ToolException("A table needs rows with at least one cell.");
            CheckFont(item);

            int columns = item.Rows.Max(row => row.Length);
            float em = EmHeight(item), padding = em * CellPadding;
            bool IsBold(int row) => item.Bold || (item.HeaderRow && row == 0);

            // Find how wide each column must be, and how high each row is.
            float[] needed = new float[columns];
            float[] heights = new float[item.Rows.Length];
            for (int row = 0; row < item.Rows.Length; ++row) {
                int lineCount = 1;
                for (int column = 0; column < item.Rows[row].Length; ++column) {
                    string[] lines = SplitLines(item.Rows[row][column] ?? "");
                    lineCount = Math.Max(lineCount, lines.Length);
                    needed[column] = Math.Max(needed[column], lines.Max(line => Measure(expandText(line), item, IsBold(row)).Width) + 2 * padding);
                }
                heights[row] = lineCount * em * LineSpacing + 2 * padding;
            }

            float[] widths = needed;
            if (item.ColumnWidths != null) {
                if (item.ColumnWidths.Length != columns)
                    throw new ToolException($"The table has {columns} columns, but {item.ColumnWidths.Length} column widths.");
                widths = item.ColumnWidths.Select(width => (float)width).ToArray();
            }
            else if (item.Width > 0) {
                // Share the remaining space in proportion to the text.
                float total = needed.Sum();
                widths = needed.Select(width => (float)item.Width.Value * width / total).ToArray();
            }
            for (int column = 0; column < columns; ++column) {
                if (widths[column] < needed[column] - 0.05F)
                    throw new ToolException($"Column {column + 1} of the table needs {needed[column]:0.#} mm for its text, but has {widths[column]:0.#} mm. Use a smaller size, more lines or a wider table.");
            }

            List<LayoutPart> parts = new List<LayoutPart>();
            float left = (float)item.X, top = (float)item.Y, tableWidth = widths.Sum(), tableHeight = heights.Sum();
            if (item.White)
                parts.Add(new LayoutPart(SpecialKind.WhiteOut, new RectangleF(left, top, tableWidth, tableHeight), color));

            float y = top;
            for (int row = 0; row < item.Rows.Length; ++row) {
                float x = left;
                for (int column = 0; column < item.Rows[row].Length; ++column) {
                    string[] lines = SplitLines(item.Rows[row][column] ?? "");
                    for (int i = 0; i < lines.Length; ++i) {
                        if (lines[i].Trim().Length > 0)
                            parts.Add(TextLine(lines[i], x + padding, y + padding + i * em * LineSpacing, Measure(expandText(lines[i]), item, IsBold(row)), item, IsBold(row), color));
                    }
                    x += widths[column];
                }
                y += heights[row];
            }

            if (item.LineWidth > 0) {
                float lineWidth = (float)item.LineWidth;
                parts.Add(new LayoutPart(SpecialKind.Rectangle, new RectangleF(left, top, tableWidth, tableHeight), color, lineWidth));
                y = top;
                foreach (float height in heights.SkipLast(1))
                    parts.Add(new LayoutPart(SpecialKind.Line, new RectangleF(left, y += height, tableWidth, 0), color, lineWidth));
                float x = left;
                foreach (float width in widths.SkipLast(1))
                    parts.Add(new LayoutPart(SpecialKind.Line, new RectangleF(x += width, top, 0, tableHeight), color, lineWidth));
            }

            return parts;
        }

        /// <summary>
        /// Changes the text of a text part, and its size to fit. If the font isn't installed, Roboto is used.
        /// </summary>
        public static LayoutPart WithText(LayoutPart part, string text, RectangleF? page = null)
        {
            using (ITextFaceMetrics metrics = Services.TextMetricsProvider.GetTextFaceMetrics(InstalledFont(part.Font), part.EmHeight, Util.GetTextEffects(part.Bold, part.Italic)))
                return part with { Text = text, Bounds = Resize(part.Bounds, metrics.GetTextSize(text), part.Anchor, page) };
        }

        /// <summary>
        /// Gets the new bounds of a text with another size.
        /// </summary>
        /// <param name="anchor">What stays in place: 0 for the left side, 0.5 for the center, 1 for the right side. </param>
        /// <param name="page">If given, texts in the center of this page stay there too.</param>
        public static RectangleF Resize(RectangleF bounds, SizeF size, float anchor, RectangleF? page)
        {
            if (anchor == 0 && page is RectangleF rect && Math.Abs(bounds.Left + bounds.Right - rect.Left - rect.Right) < 2 * CenterTolerance)
                anchor = 0.5F;
            return new RectangleF(new PointF(bounds.X + (bounds.Width - size.Width) * anchor, bounds.Y), size);
        }

        /// <summary>
        /// Gets the font, or Roboto, which comes with Purple Pen, if it isn't installed.
        /// </summary>
        public static string InstalledFont(string font)
        {
            return Services.TextMetricsProvider.TextFaceIsInstalled(font) ? font : DefaultFont;
        }

        private static LayoutPart BuildImage(LayoutItem item)
        {
            if (string.IsNullOrEmpty(item.File) || !Path.IsPathFullyQualified(item.File))
                throw new ToolException("An image needs the full path of a file.");
            if (!(item.Width > 0 || item.Height > 0))
                throw new ToolException("An image needs a width or a height.");
            if (!File.Exists(item.File))
                throw new ToolException("File not found: " + item.File);

            byte[] data = File.ReadAllBytes(item.File);
            IGraphicsBitmap? bitmap = null;
            try {
                using (MemoryStream stream = new MemoryStream(data, false))
                    bitmap = Services.BitmapLoader.ReadBitmapFromStream(stream);
            }
            catch (Exception) {
                // Different loaders throw different exceptions for a bad file.
            }
            if (bitmap == null)
                throw new ToolException($"'{item.File}' can't be read as an image. Use PNG, JPEG, GIF, BMP or TIFF.");

            float aspect = (float)bitmap.PixelHeight / bitmap.PixelWidth;
            float width = item.Width > 0 ? (float)item.Width.Value : (float)item.Height!.Value / aspect;
            if (item.Height > 0)
                width = Math.Min(width, (float)item.Height.Value / aspect);
            SizeF size = new SizeF(width, width * aspect);
            float x = (float)item.X + (item.Width > 0 ? ((float)item.Width.Value - size.Width) / 2 : 0);
            float y = (float)item.Y + (item.Height > 0 ? ((float)item.Height.Value - size.Height) / 2 : 0);
            return new LayoutPart(SpecialKind.Image, new RectangleF(new PointF(x, y), size), SpecialColor.Black,
                                  Bitmap: bitmap, ImageData: data, ImageName: Path.GetFileName(item.File));
        }
    }
}
