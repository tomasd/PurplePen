using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using PurplePen.Graphics2D;
using PurplePen.MapModel;

namespace PurplePen.Mcp
{
    /// <summary>An object of the page layout. X and Y are mm from the top left corner of the paper.</summary>
    public sealed record LayoutObject(int Id, string Kind, double X, double Y, double Width, double Height, string? Text, string[] Courses);

    /// <summary>A text on a map file. X and Y are mm from the top left corner of the map.</summary>
    public sealed record MapText(string Text, double X, double Y, double Width, double Height);

    /// <summary>
    /// The part of EventSession that works with logos, titles, tables and other things printed around the map.
    /// Purple Pen stores them as special objects in map coordinates.
    /// </summary>
    public sealed partial class EventSession
    {
        private const float PageTolerance = 0.1F;       // mm
        private const float ClusterDistance = 5F;       // mm; closer objects are kept together when copied to another paper size

        private static readonly SpecialKind[] layoutKinds = { SpecialKind.Text, SpecialKind.Image, SpecialKind.Rectangle, SpecialKind.Ellipse,
                                                              SpecialKind.Line, SpecialKind.WhiteOut, SpecialKind.Descriptions };

        // Get the first printed page of a course or course part.
        private PrintedPage GetPrintedPage(CourseDesignator designator)
        {
            CoursePageLayout pageLayout = new CoursePageLayout(EventDB, SymbolDB, controller, controller.GetCourseAppearance(), true);
            CoursePage page = pageLayout.LayoutPages(new CourseDesignator[] { PrintedDesignators(designator)[0] })[0];
            SizeF paper = page.landscape ? new SizeF(page.paperSize.SizeInHundreths.Height, page.paperSize.SizeInHundreths.Width)
                                         : new SizeF(page.paperSize.SizeInHundreths.Width, page.paperSize.SizeInHundreths.Height);
            RectangleF printed = page.printRectangle;
            return new PrintedPage(page.mapRectangle,
                                   new RectangleF(printed.X * HundredthInchToMm, printed.Y * HundredthInchToMm, printed.Width * HundredthInchToMm, printed.Height * HundredthInchToMm),
                                   new SizeF(paper.Width * HundredthInchToMm, paper.Height * HundredthInchToMm), ScaleRatio(designator.CourseId));
        }

        /// <summary>
        /// Adds items to the printed pages of courses, as one undoable change. Courses printed on the same part of the map share the objects.
        /// </summary>
        /// <returns>Number of created objects.</returns>
        public int AddLayout(Id<Course>[] courses, LayoutItem[] items)
        {
            if (items.Any(item => item?.Type == null))
                throw new ToolException("Every item needs a type.");

            List<(PrintedPage page, CourseDesignator[] courses, LayoutPart part)> toAdd = new List<(PrintedPage, CourseDesignator[], LayoutPart)>();

            foreach (IGrouping<PrintedPage, CourseDesignator> group in courses.SelectMany(Parts).GroupBy(GetPrintedPage)) {
                foreach (LayoutItem item in items) {
                    // The size of descriptions and of a text with macros is different on each course.
                    bool differs = item.Type.Trim().ToLowerInvariant() == "descriptions" || (item.Text ?? "").Contains("$(") || (item.Rows ?? Array.Empty<string[]>()).Any(row => row != null && row.Any(cell => (cell ?? "").Contains("$(")));
                    IEnumerable<CourseDesignator[]> sharing = differs ? group.Select(designator => new CourseDesignator[] { designator }) : new CourseDesignator[][] { group.ToArray() };

                    foreach (CourseDesignator[] designators in sharing) {
                        CourseView courseView = PrintedView(designators[0]);
                        LayoutPartBuilder builder = new LayoutPartBuilder(text => CourseFormatter.ExpandText(EventDB, courseView, text),
                                                                          (boxSize, columns) => MeasureDescriptions(designators[0], boxSize, columns, group.Key));
                        foreach (LayoutPart built in builder.Build(item)) {
                            // The white margin around a text may be cut off.
                            LayoutPart part = built.Kind == SpecialKind.WhiteOut && item.White ? built with { Bounds = RectangleF.Intersect(built.Bounds, group.Key.Printed) } : built;
                            CheckOnPage(part, group.Key, designators[0]);
                            toAdd.Add((group.Key, designators, part));
                        }
                    }
                }
            }

            AddParts("Add page layout", toAdd);
            return toAdd.Count;
        }

        // Only the print area is printed, not the margins around it.
        private void CheckOnPage(LayoutPart part, PrintedPage page, CourseDesignator designator)
        {
            RectangleF allowed = RectangleF.Inflate(page.Printed, PageTolerance, PageTolerance);
            if (!allowed.Contains(part.Bounds)) {
                RectangleF bounds = part.Bounds, printed = page.Printed;
                string what = part.Kind == SpecialKind.Text ? $"The text '{part.Text}'" : "The " + part.Kind.ToString().ToLowerInvariant();
                throw new ToolException(FormattableString.Invariant($"{what} would be at x {bounds.Left:0.#} to {bounds.Right:0.#}, y {bounds.Top:0.#} to {bounds.Bottom:0.#} mm, but on the page of ") +
                                        FormattableString.Invariant($"{EventDB.GetCourse(designator.CourseId).name} only x {printed.Left:0.#} to {printed.Right:0.#}, y {printed.Top:0.#} to {printed.Bottom:0.#} mm is printed. Nothing was changed."));
            }
        }

        // Add parts to the event as special objects, as one undoable change.
        private void AddParts(string commandName, List<(PrintedPage page, CourseDesignator[] courses, LayoutPart part)> toAdd)
        {
            Dictionary<PrintedPage, LayerColors> colors = toAdd.GroupBy(item => item.page).ToDictionary(group => group.Key, group => FindColors(group.SelectMany(item => item.courses)));
            Change(commandName, () => {
                foreach ((PrintedPage page, CourseDesignator[] designators, LayoutPart part) in toAdd)
                    ChangeEvent.ChangeDisplayedCourses(EventDB, AddPart(page, designators, part with { Color = colors[page].Next(part.Color) }), designators);
            });
        }

        // Get the colors that courses already have.
        private LayerColors FindColors(IEnumerable<CourseDesignator> designators)
        {
            return new LayerColors(designators.Distinct().SelectMany(designator => LayoutCourse(PrintedView(designator))).Select(courseObj => courseObj.CustomColor).ToList());
        }

        private CourseView PrintedView(CourseDesignator designator)
        {
            return CourseView.CreatePrintingCourseView(EventDB, PrintedDesignators(designator)[0]);
        }

        private Id<Special> AddPart(PrintedPage page, CourseDesignator[] designators, LayoutPart part)
        {
            RectangleF rect = page.ToMap(part.Bounds);
            switch (part.Kind) {
                case SpecialKind.Text:
                    string font = LayoutPartBuilder.InstalledFont(part.Font);
                    // Purple Pen stores the height of a digit instead of the font size.
                    float digitHeight = part.EmHeight * page.Ratio / BasicTextCourseObj.EmHeightToDigitHeightRatio(font, Util.GetTextEffects(part.Bold, part.Italic));
                    return ChangeEvent.AddTextSpecial(EventDB, rect, part.Text, font, part.Bold, part.Italic, part.Color, digitHeight);
                case SpecialKind.Descriptions:
                    // A course can have only one, so this must not be on other courses even for a moment.
                    return ChangeEvent.AddDescription(EventDB, false, designators, new PointF(rect.Left, rect.Bottom), part.LineWidth * page.Ratio, part.Columns);
                case SpecialKind.Image:
                    return ChangeEvent.AddImageSpecial(EventDB, rect, part.Bitmap, part.ImageData, QueryEvent.UniqueImageName(EventDB, part.ImageName));
                case SpecialKind.Rectangle:
                    return ChangeEvent.AddRectangleSpecial(EventDB, rect, false, part.Color, LineKind.Single, part.LineWidth * page.Ratio, 0, 0, 0);
                case SpecialKind.Line:
                    PointF[] ends = part.RisingLine ? new PointF[] { new PointF(rect.Left, rect.Top), new PointF(rect.Right, rect.Bottom) }
                                                    : new PointF[] { new PointF(rect.Left, rect.Bottom), new PointF(rect.Right, rect.Top) };
                    return ChangeEvent.AddLineSpecial(EventDB, ends, part.Color, LineKind.Single, part.LineWidth * page.Ratio, 0, 0);
                default:
                    return ChangeEvent.AddLineAreaSpecial(EventDB, SpecialKind.WhiteOut, new PointF[] { new PointF(rect.Left, rect.Top), new PointF(rect.Right, rect.Top),
                                                                                                       new PointF(rect.Right, rect.Bottom), new PointF(rect.Left, rect.Bottom) });
            }
        }

        // Get the special objects of the layout kinds that a page shows, with their bounds on paper.
        private IEnumerable<(Id<Special> id, Special special, RectangleF bounds)> LayoutSpecials(CourseDesignator designator, PrintedPage page)
        {
            foreach (CourseObj courseObj in LayoutCourse(PrintedView(designator))) {
                if (courseObj.specialId.IsNone)
                    continue;
                Special special = EventDB.GetSpecial(courseObj.specialId);
                if (!layoutKinds.Contains(special.kind))
                    continue;
                PointF[] points = special.locations;
                RectangleF bounds = RectangleF.FromLTRB(points.Min(point => point.X), points.Min(point => point.Y), points.Max(point => point.X), points.Max(point => point.Y));
                if (courseObj is BasicTextCourseObj text)
                    bounds = text.AdjustBoundingRect(bounds);
                else if (courseObj is DescriptionCourseObj descriptions)
                    bounds = descriptions.rect;
                RectangleF onPaper = page.ToPaper(bounds);
                if (onPaper.Left <= page.Printed.Right && onPaper.Right >= page.Printed.Left && onPaper.Top <= page.Printed.Bottom && onPaper.Bottom >= page.Printed.Top)
                    yield return (courseObj.specialId, special, onPaper);
            }
        }

        /// <summary>
        /// Lists the texts, images, lines, rectangles and white areas printed with a course. Some may be annotations of the map and not a layout.
        /// </summary>
        /// <param name="part">Part of a course with map exchanges, from 1.</param>
        public LayoutObject[] GetLayout(Id<Course> courseId, int? part, out PrintedPage page)
        {
            CourseDesignator designator = FindPart(courseId, part);
            page = GetPrintedPage(designator);
            return LayoutSpecials(designator, page).Select(found => new LayoutObject(
                found.id.id, found.special.kind.ToString().ToLowerInvariant(), Round(found.bounds.X), Round(found.bounds.Y), Round(found.bounds.Width), Round(found.bounds.Height), found.special.text,
                found.special.allCourses ? new string[] { "all" } : found.special.courses.Select(course => course.IsAllControls ? "all controls" : EventDB.GetCourse(course.CourseId).name).Distinct().ToArray())).ToArray();
        }

        private CourseDesignator FindPart(Id<Course> courseId, int? part)
        {
            CourseDesignator[] parts = Parts(courseId);
            if (part < 1 || part > parts.Length)
                throw new ToolException($"The course has {parts.Length} part(s).");
            return parts[(part ?? 1) - 1];
        }

        private static double Round(float number)
        {
            return Math.Round(number, 1);
        }

        /// <summary>
        /// Removes objects of the layout from every course, as one undoable change.
        /// </summary>
        public void RemoveLayout(int[] ids)
        {
            Id<Special>[] specials = ids.Distinct().Select(id => new Id<Special>(id)).ToArray();
            foreach (Id<Special> id in specials) {
                if (!EventDB.IsSpecialPresent(id) || !layoutKinds.Contains(EventDB.GetSpecial(id).kind))
                    throw new ToolException($"There is no layout object {id.id}. Nothing was changed.");
            }
            Change("Remove page layout", () => {
                foreach (Id<Special> id in specials)
                    ChangeEvent.DeleteSpecial(EventDB, id);
            });
        }

        /// <summary>
        /// Copies the layout of a course of another event to courses of this event, as one undoable change. Objects near each other move
        /// together and keep their size and their distance from the nearest sides of the page.
        /// </summary>
        /// <param name="ids">Objects to copy, or null for all except white areas and slanted lines, which usually belong to the map or course.</param>
        /// <param name="replace">Texts to change, from old to new; an empty new text leaves the text out.</param>
        /// <returns>Number of created objects.</returns>
        public int CopyLayout(EventSession source, Id<Course> sourceCourse, int? sourcePart, int[]? ids, IReadOnlyDictionary<string, string> replace, Id<Course>[] courses)
        {
            CourseDesignator sourceDesignator = source.FindPart(sourceCourse, sourcePart);
            PrintedPage sourcePage = source.GetPrintedPage(sourceDesignator);
            List<(Id<Special> id, Special special, RectangleF bounds)> found = source.LayoutSpecials(sourceDesignator, sourcePage).ToList();
            if (ids != null) {
                int[] missing = ids.Where(id => found.All(item => item.id.id != id)).ToArray();
                if (missing.Length > 0)
                    throw new ToolException("The page doesn't have these objects: " + string.Join(", ", missing));
                found = found.Where(item => ids.Contains(item.id.id)).ToList();
            }
            else {
                found = found.Where(item => item.special.kind != SpecialKind.WhiteOut &&
                                         (item.special.kind != SpecialKind.Line || item.bounds.Width < PageTolerance || item.bounds.Height < PageTolerance)).ToList();
            }

            CheckReplacements(replace, found.Where(item => item.special.kind == SpecialKind.Text).Select(item => item.special.text));
            found = found.Where(item => item.special.kind != SpecialKind.Text || Replace(replace, item.special.text).Length > 0).ToList();

            // Replaced texts have another size.
            List<(Special special, RectangleF bounds, float dx)> objects = found.Select(item => {
                string text = item.special.kind == SpecialKind.Text ? Replace(replace, item.special.text) : item.special.text;
                if (text == item.special.text)
                    return (item.special, item.bounds, 0F);
                Special changed = (Special)item.special.Clone();
                changed.text = text;
                RectangleF bounds = LayoutPartBuilder.Resize(item.bounds, source.MeasureText(changed, sourceDesignator, sourcePage, item.bounds.Size), 0, sourcePage.Printed);
                return (changed, bounds, bounds.X - item.bounds.X);
            }).ToList();

            List<(PrintedPage page, CourseDesignator[] courses, int index, float dx, float dy)> placed =
                Place(objects.Select(item => (item.bounds, item.special.kind)).ToList(), sourcePage.Printed, courses);

            // Texts can be too long after a change, or because of macros, which are different on each course.
            foreach ((PrintedPage page, CourseDesignator[] designators, int index, float dx, float dy) in placed) {
                (Special special, RectangleF bounds, _) = objects[index];
                if (special.kind == SpecialKind.Text && (special.text != found[index].special.text || special.text.Contains("$("))) {
                    foreach (CourseDesignator designator in designators) {
                        SizeF size = MeasureText(special, designator, sourcePage, bounds.Size);
                        CheckOnPage(new LayoutPart(SpecialKind.Text, new RectangleF(bounds.X + dx, bounds.Y + dy, size.Width, size.Height), special.color, Text: special.text), page, designator);
                    }
                }
                else if (special.kind == SpecialKind.Descriptions) {
                    float boxSize = Math.Abs(special.locations[1].X - special.locations[0].X) / sourcePage.Ratio;
                    foreach (CourseDesignator designator in designators)
                        CheckOnPage(new LayoutPart(SpecialKind.Descriptions, new RectangleF(new PointF(bounds.X + dx, bounds.Y + dy), MeasureDescriptions(designator, boxSize, special.numColumns, page)), SpecialColor.Black), page, designator);
                }
            }

            Dictionary<PrintedPage, Dictionary<SpecialColor, SpecialColor>> colors = new Dictionary<PrintedPage, Dictionary<SpecialColor, SpecialColor>>();
            foreach (IGrouping<PrintedPage, CourseDesignator> group in placed.SelectMany(item => item.courses.Select(designator => (item.page, designator))).GroupBy(pair => pair.page, pair => pair.designator)) {
                LayerColors newColors = FindColors(group);
                colors[group.Key] = objects.Select(item => item.special.color).Where(color => color != null).Distinct().ToDictionary(color => color, newColors.Next);
            }

            Change("Copy page layout", () => {
                foreach ((PrintedPage page, CourseDesignator[] designators, int index, float dx, float dy) in placed) {
                    Special special = MoveSpecial(objects[index].special, sourcePage, page, dx + objects[index].dx, dy);
                    if (special.color != null)
                        special.color = colors[page][special.color];
                    if (special.kind == SpecialKind.Image)
                        special.text = QueryEvent.UniqueImageName(EventDB, special.text);
                    ChangeEvent.ChangeDisplayedCourses(EventDB, EventDB.AddSpecial(special), designators);
                }
            });
            return placed.Count;
        }

        /// <summary>
        /// Copies the layout of an OCAD or OpenMapper file to courses of this event, as one undoable change. See the other CopyLayout.
        /// </summary>
        /// <param name="area">The page on the map, in mm from the top left corner of the map at the map's scale; or null for everything.</param>
        /// <param name="printScale">Scale that the old page was printed at, or null for the scale of the map.</param>
        /// <param name="missingFonts">Fonts that aren't installed and were replaced by Roboto.</param>
        /// <param name="whiteAreas">White areas of the old page, in mm on paper. They aren't copied, because they usually hide parts of the old map.</param>
        public int CopyLayout(string mapFileName, RectangleF? area, float? printScale, IReadOnlyDictionary<string, string> replace, Id<Course>[] courses, out string[] missingFonts, out List<RectangleF> whiteAreas)
        {
            List<LayoutPart> parts = MapLayoutReader.Read(mapFileName, area, printScale, out SizeF sourcePage, out whiteAreas);

            CheckReplacements(replace, parts.Where(part => part.Kind == SpecialKind.Text).Select(part => part.Text));
            missingFonts = parts.Where(part => part.Kind == SpecialKind.Text && !Services.TextMetricsProvider.TextFaceIsInstalled(part.Font)).Select(part => part.Font).Distinct().ToArray();
            SizeF sourceSize = sourcePage;
            parts = parts.Where(part => part.Kind != SpecialKind.Text || Replace(replace, part.Text).Length > 0)
                         .Select(part => part.Kind == SpecialKind.Text ? LayoutPartBuilder.WithText(part, Replace(replace, part.Text), new RectangleF(new PointF(), sourceSize)) : part).ToList();

            List<(PrintedPage, CourseDesignator[], LayoutPart)> toAdd = new List<(PrintedPage, CourseDesignator[], LayoutPart)>();
            foreach ((PrintedPage page, CourseDesignator[] designators, int index, float dx, float dy) in Place(parts.Select(part => (part.Bounds, part.Kind)).ToList(), new RectangleF(new PointF(), sourcePage), courses)) {
                RectangleF bounds = parts[index].Bounds;
                bounds.Offset(dx, dy);
                LayoutPart moved = parts[index] with { Bounds = bounds };
                CheckOnPage(moved, page, designators[0]);
                toAdd.Add((page, designators, moved));
            }
            AddParts("Copy page layout", toAdd);
            return toAdd.Count;
        }

        // Get the size of the control descriptions of a course in mm on paper. Variations can have different lengths, so get the largest size.
        private SizeF MeasureDescriptions(CourseDesignator designator, float boxSize, int columns, PrintedPage page)
        {
            SizeF result = new SizeF();
            foreach (CourseDesignator printed in PrintedDesignators(designator)) {
                DescriptionLine[] lines = CourseFormatter.GetCourseDescription(EventDB, SymbolDB, printed, out DescriptionKind kind, out bool columnHScore);
                RectangleF rect = new DescriptionCourseObj(Id<Special>.None, new PointF(), boxSize * page.Ratio, SymbolDB, lines, kind, columnHScore, columns).rect;
                result = new SizeF(Math.Max(result.Width, rect.Width / page.Ratio), Math.Max(result.Height, rect.Height / page.Ratio));
            }
            return result;
        }

        // Get the size of a text object in mm on paper, as shown on a course of this event.
        private SizeF MeasureText(Special special, CourseDesignator designator, PrintedPage page, SizeF automatic)
        {
            // Without a font height, the text is made to fit its box.
            if (special.fontHeight <= 0)
                return automatic;
            string font = LayoutPartBuilder.InstalledFont(special.fontName);
            TextEffects effects = Util.GetTextEffects(special.fontBold, special.fontItalic);
            float emHeight = special.fontHeight * BasicTextCourseObj.EmHeightToDigitHeightRatio(font, effects) / page.Ratio;
            using (ITextFaceMetrics metrics = Services.TextMetricsProvider.GetTextFaceMetrics(font, emHeight, effects))
                return metrics.GetTextSize(CourseFormatter.ExpandText(EventDB, PrintedView(designator), special.text));
        }

        private static void CheckReplacements(IReadOnlyDictionary<string, string> replace, IEnumerable<string> texts)
        {
            string[] existing = texts.Select(text => text.Trim()).Distinct().ToArray();
            string[] unknown = replace.Keys.Where(key => !existing.Contains(key.Trim())).ToArray();
            if (unknown.Length > 0)
                throw new ToolException($"The layout doesn't have these texts: {string.Join("; ", unknown)}. It has: {string.Join("; ", existing)}. Nothing was changed.");
        }

        private static string Replace(IReadOnlyDictionary<string, string> replace, string text)
        {
            foreach (KeyValuePair<string, string> pair in replace) {
                if (pair.Key.Trim() == text.Trim())
                    return (pair.Value ?? "").Trim();
            }
            return text;
        }

        // Decide where on the pages of courses to put the objects of an old page. Returns how far each object moves, in mm on paper.
        private List<(PrintedPage page, CourseDesignator[] courses, int index, float dx, float dy)> Place(List<(RectangleF bounds, SpecialKind kind)> objects, RectangleF oldPage, Id<Course>[] courses)
        {
            if (objects.Count == 0)
                throw new ToolException("There is nothing to copy.");

            // White areas often lie under several unrelated things, so they don't connect them.
            List<List<int>> clusters = objects.Select((item, index) => (item, index)).Where(pair => pair.item.kind == SpecialKind.WhiteOut).Select(pair => new List<int> { pair.index }).ToList();
            List<int> others = Enumerable.Range(0, objects.Count).Where(i => objects[i].kind != SpecialKind.WhiteOut).ToList();
            clusters.AddRange(Clusters(others.Select(i => objects[i].bounds).ToList()).Select(cluster => cluster.Select(i => others[i]).ToList()));

            List<(PrintedPage, CourseDesignator[], int index, float, float)> result = new List<(PrintedPage, CourseDesignator[], int, float, float)>();
            foreach (IGrouping<PrintedPage, CourseDesignator> group in courses.SelectMany(Parts).GroupBy(GetPrintedPage)) {
                RectangleF newPage = group.Key.Printed;
                CourseDesignator[] designators = group.ToArray();
                List<(PrintedPage, CourseDesignator[], int index, float, float)> onPage = new List<(PrintedPage, CourseDesignator[], int, float, float)>();
                foreach (List<int> cluster in clusters) {
                    RectangleF bounds = cluster.Select(i => objects[i].bounds).Aggregate(RectangleF.Union);
                    if (bounds.Width > newPage.Width + PageTolerance || bounds.Height > newPage.Height + PageTolerance)
                        throw new ToolException(FormattableString.Invariant($"A part of the layout is {bounds.Width:0.#} x {bounds.Height:0.#} mm, but only {newPage.Width:0.#} x {newPage.Height:0.#} mm is printed on the page of {EventDB.GetCourse(designators[0].CourseId).name}. Use smaller margins, larger paper or copy only a smaller area of a map. Nothing was changed."));
                    float dx = Shift(bounds.Left, bounds.Right, oldPage.Left, oldPage.Right, newPage.Left, newPage.Right);
                    float dy = Shift(bounds.Top, bounds.Bottom, oldPage.Top, oldPage.Bottom, newPage.Top, newPage.Bottom);
                    onPage.AddRange(cluster.Select(i => (group.Key, designators, i, dx, dy)));
                }
                // Keep the drawing order.
                result.AddRange(onPage.OrderBy(item => item.index));
            }
            return result;
        }

        // Group rectangles that touch or almost touch each other. The indices in each group are in the original order, which is the drawing order.
        internal static List<List<int>> Clusters(List<RectangleF> rectangles)
        {
            List<List<int>> clusters = new List<List<int>>();
            for (int i = 0; i < rectangles.Count; ++i) {
                RectangleF near = RectangleF.Inflate(rectangles[i], ClusterDistance, ClusterDistance);
                List<List<int>> touching = clusters.Where(cluster => cluster.Any(j => near.IntersectsWith(rectangles[j]))).ToList();
                clusters.RemoveAll(touching.Contains);
                clusters.Add(touching.SelectMany(cluster => cluster).Append(i).Order().ToList());
            }
            return clusters;
        }

        // Get how far to move something from one page to another so that it stays at the same distance from the nearer side, or in the middle.
        private static float Shift(float start, float stop, float oldStart, float oldStop, float newStart, float newStop)
        {
            float before = start - oldStart, after = oldStop - stop;
            float middleShift = (newStart + newStop - oldStart - oldStop) / 2;
            if (Math.Abs(before - after) < 0.05F * (oldStop - oldStart))
                return middleShift;
            float shift = before < after ? newStart - oldStart : newStop - oldStop;
            // If it hangs out of the page, move it inside.
            if (stop - start <= newStop - newStart)
                shift = Math.Clamp(shift, newStart - start, newStop - stop);
            return shift;
        }

        // Create a copy of a special for another page, moved by the given mm on paper.
        private static Special MoveSpecial(Special original, PrintedPage oldPage, PrintedPage newPage, float dx, float dy)
        {
            Special special = (Special)original.Clone();
            float scale = newPage.Ratio / oldPage.Ratio;
            special.locations = original.locations.Select(location => {
                PointF onPaper = oldPage.ToPaper(new RectangleF(location, new SizeF())).Location;
                onPaper.X += dx;
                onPaper.Y += dy;
                return newPage.ToMap(new RectangleF(onPaper, new SizeF())).Location;
            }).ToArray();
            special.lineWidth *= scale;
            special.gapSize *= scale;
            special.dashSize *= scale;
            special.cornerRadius *= scale;
            if (special.fontHeight > 0)
                special.fontHeight *= scale;
            return special;
        }

        /// <summary>
        /// Draws any map, PDF or image file, such as an old map with a layout to copy.
        /// </summary>
        /// <param name="area">Part to draw, in mm from the top left corner of the map, or null for all of it.</param>
        /// <param name="size">Size of the whole map in mm.</param>
        /// <param name="texts">Texts in the drawn part, if the file is an OCAD or OpenMapper map.</param>
        /// <returns>Contents of a PNG file.</returns>
        public static byte[] RenderMapFile(string fileName, RectangleF? area, int maxPixels, out SizeF size, out MapText[] texts)
        {
            if (!File.Exists(fileName))
                throw new ToolException("File not found: " + fileName);
            if (!CoreMapUtil.ValidateMapFile(fileName, out float _, out float _, out Size _, out RectangleF bounds, out MapType mapType, out int? _, out string error))
                throw new ToolException(error);
            if (bounds.Width <= 0 || bounds.Height <= 0)
                throw new ToolException("The map is empty.");

            size = bounds.Size;
            RectangleF drawn = area == null ? bounds : new RectangleF(bounds.Left + area.Value.Left, bounds.Bottom - area.Value.Bottom, area.Value.Width, area.Value.Height);
            if (!drawn.IntersectsWith(bounds))
                throw new ToolException(FormattableString.Invariant($"That part is outside of the map, which is {size.Width:0} x {size.Height:0} mm."));

            using (MapDisplay mapDisplay = new MapDisplay()) {
                mapDisplay.SetMapFile(mapType, fileName);
                texts = mapType == MapType.OCAD ? FindTexts(fileName, bounds, drawn) : Array.Empty<MapText>();
                return CreatePng(mapDisplay, drawn, maxPixels);
            }
        }

        // Get the visible texts on a map.
        private static MapText[] FindTexts(string fileName, RectangleF bounds, RectangleF drawn)
        {
            using (Map map = new Map(Services.TextMetricsProvider, Services.FileLoaderProvider.GetFileLoaderForDirectory(Path.GetDirectoryName(fileName)))) {
                InputOutput.ReadFile(fileName, map);
                using (map.Read()) {
                    return map.AllSymdefs.SelectMany(symdef => symdef.Symbols).OfType<ITextLikeSymbol>().Select(text => (text, symbol: (MapModel.Symbol)text))
                        .Where(found => found.symbol.IsVisible && found.symbol.BoundingBox.IntersectsWith(drawn))
                        .Select(found => new MapText(string.Join("\n", found.text.Text), Round(found.symbol.BoundingBox.Left - bounds.Left), Round(bounds.Bottom - found.symbol.BoundingBox.Bottom),
                                                     Round(found.symbol.BoundingBox.Width), Round(found.symbol.BoundingBox.Height))).ToArray();
                }
            }
        }
    }
}
