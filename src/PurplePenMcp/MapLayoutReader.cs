using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using PurplePen.Graphics2D;
using PurplePen.MapModel;

namespace PurplePen.Mcp
{
    using Symbol = PurplePen.MapModel.Symbol;

    /// <summary>
    /// Reads the page layout of an OCAD or OpenMapper file, so that it can be copied to an event. Texts stay texts, thick lines become lines,
    /// white areas are listed separately, and everything else, such as logos and legends, becomes images.
    /// </summary>
    internal static class MapLayoutReader
    {
        private const float Dpi = 600;
        private const int MaximumImagePixels = 6000;
        private const int MaximumLegendSymbols = 300;       // files with more ordinary symbols are maps, and only their layout objects are read
        private const float Tolerance = 0.1F;

        /// <summary>
        /// Reads the layout.
        /// </summary>
        /// <param name="area">The page, in mm from the top left corner of the map at the map's scale; or null for everything.</param>
        /// <param name="printScale">Scale that the page is printed at, or null for the scale of the map.</param>
        /// <param name="page">Size of the page in mm on paper.</param>
        /// <param name="whiteAreas">White areas, which usually hide parts of the old map.</param>
        /// <returns>Parts in drawing order, in mm on paper from the top left corner of the page.</returns>
        public static List<LayoutPart> Read(string fileName, RectangleF? area, float? printScale, out SizeF page, out List<RectangleF> whiteAreas)
        {
            using (Map map = new Map(Services.TextMetricsProvider, Services.FileLoaderProvider.GetFileLoaderForDirectory(Path.GetDirectoryName(fileName)))) {
                try {
                    InputOutput.ReadFile(fileName, map);
                }
                catch (Exception e) {
                    throw new ToolException("The map can't be read: " + e.Message);
                }

                List<Symbol> symbols;
                RectangleF pageOnMap;
                float ratio;
                using (map.Read()) {
                    ratio = (printScale ?? map.MapScale) / map.MapScale;
                    RectangleF bounds = map.Bounds;
                    Symbol[] all = map.AllSymdefs.SelectMany(symdef => symdef.Symbols).Where(symbol => symbol.IsVisible && symbol.BoundingBox.Width + symbol.BoundingBox.Height > 0).ToArray();
                    Symbol[] layoutObjects = all.Where(symbol => symbol.Definition is ImageSymDef).ToArray();
                    symbols = (all.Length - layoutObjects.Length <= MaximumLegendSymbols ? all : layoutObjects).ToList();
                    if (area != null) {
                        pageOnMap = new RectangleF(bounds.Left + area.Value.Left, bounds.Bottom - area.Value.Bottom, area.Value.Width, area.Value.Height);
                        symbols.RemoveAll(symbol => symbol is ITextLikeSymbol ? !pageOnMap.Contains(Geometry.RectCenter(symbol.BoundingBox)) : !symbol.BoundingBox.IntersectsWith(pageOnMap));
                    }
                    else {
                        pageOnMap = symbols.Count == 0 ? bounds : symbols.Select(symbol => symbol.BoundingBox).Aggregate(RectangleF.Union);
                    }
                }
                if (symbols.Count == 0)
                    throw new ToolException("There is no layout to copy in that file. A layout that is only visible on a picture or PDF must be made again with add_layout.");

                page = new SizeF(pageOnMap.Width / ratio, pageOnMap.Height / ratio);
                RectangleF ToPaper(RectangleF rect) => new RectangleF((rect.Left - pageOnMap.Left) / ratio, (pageOnMap.Bottom - rect.Bottom) / ratio, rect.Width / ratio, rect.Height / ratio);

                List<LayoutPart> result = new List<LayoutPart>();
                whiteAreas = new List<RectangleF>();
                List<Symbol> drawn = new List<Symbol>();
                foreach (Symbol symbol in symbols.OrderBy(symbol => symbol.Definition is ImageSymDef ? symbol.SortOrder : int.MinValue)) {
                    if (symbol is ImageAreaSymbol area1 && IsRectangle(area1)) {
                        RectangleF rect = RectangleF.Intersect(symbol.BoundingBox, pageOnMap);
                        if (IsWhite(area1.FillColor))
                            whiteAreas.Add(ToPaper(rect));
                        else
                            result.Add(FilledRectangle(ToPaper(rect), CustomColor(area1.FillColor)));
                    }
                    else if (symbol is ImageTextSymbol text && text.Rotation == 0) {
                        result.AddRange(TextLines(text.WrappedText, ToPaper(symbol.BoundingBox), 0, text.FontName, TextEffects.Regular, text.FontSize / ratio, text.FontSize * 1.2F / ratio, CustomColor(text.TextColor)));
                    }
                    else if (symbol is TextSymbol mapText && mapText.Rotation == 0 && mapText.Definition is TextSymDef definition &&
                             definition.Underline.underlineOn == false && definition.FramingInfo.framingStyle == TextSymDef.FramingStyle.None) {
                        TextSymDefHorizAlignment alignment = mapText.HorizontalAlignment == TextSymDefHorizAlignment.Default ? definition.FontAlignment : mapText.HorizontalAlignment;
                        float anchor = alignment == TextSymDefHorizAlignment.Center ? 0.5F : alignment == TextSymDefHorizAlignment.Right ? 1 : 0;
                        result.AddRange(TextLines(mapText.WrappedText, ToPaper(symbol.BoundingBox), anchor, definition.FontName, definition.TextEffects, definition.FontEmHeight / ratio, definition.LineSpacing / ratio, CustomColor(definition.FontColor.CmykColor)));
                    }
                    else if (symbol is ImageBitmapSymbol { EmbeddedData: not null } image && pageOnMap.Contains(Geometry.RectCenter(symbol.BoundingBox))) {
                        // Use the original image, which is sharper than drawing it, and has clean edges.
                        using (MemoryStream stream = new MemoryStream(image.EmbeddedData, false))
                            result.Add(new LayoutPart(SpecialKind.Image, ToPaper(symbol.BoundingBox), SpecialColor.Black, Bitmap: Services.BitmapLoader.ReadBitmapFromStream(stream),
                                                      ImageData: image.EmbeddedData, ImageName: ImageName(image.FileName, fileName)));
                    }
                    else {
                        drawn.Add(symbol);
                    }
                }

                // Draw the rest into images, after removing everything that would also be drawn.
                using (map.Write()) {
                    foreach (Symbol symbol in map.AllSymdefs.SelectMany(symdef => symdef.Symbols).Except(drawn).ToArray())
                        map.RemoveSymbol(symbol);
                }
                using (map.Read()) {
                    string baseName = Path.GetFileNameWithoutExtension(fileName);
                    foreach (List<int> cluster in EventSession.Clusters(drawn.Select(symbol => ToPaper(symbol.BoundingBox)).ToList())) {
                        RectangleF rect = cluster.Select(i => drawn[i].BoundingBox).Aggregate(RectangleF.Union);
                        rect.Inflate(Tolerance * ratio, Tolerance * ratio);
                        rect.Intersect(pageOnMap);
                        byte[] data = DrawImage(map, rect, ratio, out IGraphicsBitmap bitmap);
                        result.Add(new LayoutPart(SpecialKind.Image, ToPaper(rect), SpecialColor.Black, Bitmap: bitmap, ImageData: data, ImageName: baseName + ".png"));
                    }
                }
                return result;
            }
        }

        // The name can be a path of another operating system.
        private static string ImageName(string? imageFileName, string mapFileName)
        {
            string name = (imageFileName ?? "").Split('/', '\\').Last();
            return name.Length > 0 ? name : Path.GetFileNameWithoutExtension(mapFileName) + ".png";
        }

        private static bool IsRectangle(ImageAreaSymbol symbol)
        {
            PointF[] points = symbol.Path.MainPath.Points;
            if (symbol.Path.Holes is { Length: > 0 } || points.Length < 4 || points.Length > 5 || symbol.Path.MainPath.PointKinds.Contains(PointKind.BezierControl))
                return false;
            // Sides must be horizontal and vertical by turns.
            bool Horizontal(int i) => Math.Abs(points[i].Y - points[(i + 1) % 4].Y) < Tolerance;
            bool Vertical(int i) => Math.Abs(points[i].X - points[(i + 1) % 4].X) < Tolerance;
            return (Horizontal(0) && Vertical(1) && Horizontal(2) && Vertical(3)) || (Vertical(0) && Horizontal(1) && Vertical(2) && Horizontal(3));
        }

        private static bool IsWhite(CmykColor color)
        {
            return color.Cyan + color.Magenta + color.Yellow + color.Black < 0.01F;
        }

        // Black is a custom color too, because Purple Pen draws its own black above all custom colors, so white text on it would be hidden.
        private static SpecialColor CustomColor(CmykColor color)
        {
            return new SpecialColor(color.Cyan, color.Magenta, color.Yellow, color.Black);
        }

        // Purple Pen can't fill a rectangle with a color, but it can draw a thick line.
        private static LayoutPart FilledRectangle(RectangleF rect, SpecialColor color)
        {
            RectangleF line = rect.Width >= rect.Height ? new RectangleF(rect.Left, rect.Top + rect.Height / 2, rect.Width, 0)
                                                        : new RectangleF(rect.Left + rect.Width / 2, rect.Top, 0, rect.Height);
            return new LayoutPart(SpecialKind.Line, line, color, Math.Min(rect.Width, rect.Height));
        }

        private static IEnumerable<LayoutPart> TextLines(string[] lines, RectangleF bounds, float anchor, string font, TextEffects effects, float emHeight, float lineSpacing, SpecialColor color)
        {
            for (int i = 0; i < lines.Length; ++i) {
                string text = lines[i].Trim();
                if (text.Length > 0) {
                    LayoutPart line = new LayoutPart(SpecialKind.Text, new RectangleF(bounds.X + bounds.Width * anchor, bounds.Y + i * lineSpacing, 0, 0), color, Text: text, Font: font,
                                                     Bold: (effects & TextEffects.Bold) != 0, Italic: (effects & TextEffects.Italic) != 0, EmHeight: emHeight, Anchor: anchor);
                    yield return LayoutPartBuilder.WithText(line, text);
                }
            }
        }

        // Draw a part of the map on a transparent background. Returns the contents of a PNG file.
        private static byte[] DrawImage(Map map, RectangleF rect, float ratio, out IGraphicsBitmap bitmap)
        {
            float scale = Math.Min(Dpi / 25.4F / ratio, MaximumImagePixels / Math.Max(rect.Width, rect.Height));
            int width = Math.Max(1, (int)Math.Round(rect.Width * scale)), height = Math.Max(1, (int)Math.Round(rect.Height * scale));
            using (IGraphicsBitmap canvas = Services.BitmapLoader.CreateEmptyBitmap(width, height, Color.Transparent)) {
                using (IBitmapGraphicsTarget target = canvas.GetGraphicsTarget(false, SwopColorConverter.Instance)) {
                    using (Matrix transform = Geometry.CreateInvertedRectangleTransform(rect, new RectangleF(0, 0, width, height)))
                        target.PushTransform(transform);
                    target.PushAntiAliasing(true);
                    map.Draw(target, rect, new RenderOptions { minResolution = 1 / scale, renderTemplates = RenderTemplateOption.MapOnly }, null);
                    target.PopAntiAliasing();
                    target.PopTransform();
                    target.FinishBitmap();
                }
                using (MemoryStream stream = new MemoryStream()) {
                    canvas.WriteToStream(GraphicsBitmapFormat.PNG, stream, 100);
                    byte[] data = stream.ToArray();
                    using (MemoryStream input = new MemoryStream(data, false))
                        bitmap = Services.BitmapLoader.ReadBitmapFromStream(input);
                    return data;
                }
            }
        }
    }
}
