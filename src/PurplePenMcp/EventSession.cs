using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using PurplePen.Graphics2D;
using PurplePen.MapModel;

namespace PurplePen.Mcp
{
    /// <summary>Paper size and margin, in hundredths of an inch like PrintArea. Width is the shorter side.</summary>
    public sealed record Paper(int Width, int Height, int Margin);

    /// <summary>How to position print areas.</summary>
    public enum PrintAreaPosition { Automatic, FitEach, Shared }

    /// <summary>Print area of a course or course part, and whether the course fits on it.</summary>
    public sealed record PrintAreaStatus(string Course, int? Part, float PrintScale, double PageWidthMm, double PageHeightMm, double MarginMm,
                                         bool Automatic, bool Fits, double[]? OverflowMmOnPaper);

    /// <summary>Result of cutting circles and legs.</summary>
    public sealed record CutResult(int CirclesCut, int LegsCut);

    /// <summary>
    /// An event opened without a user interface. The file it was opened from is never written: changes
    /// are kept in memory, can be undone, and are saved only to new files.
    /// </summary>
    public sealed partial class EventSession : IDisposable
    {
        private const float HundredthInchToMm = 0.254F;
        private const float SmallestPieceLeft = 1.0F;      // mm; shorter pieces of a circle or leg left between cuts are cut too.
        private const float MaximumCircleCut = 300F;       // degrees

        private readonly HeadlessUI ui;
        private readonly Controller controller;
        private readonly CreatedFiles createdFiles;
        private Map? map;
        private HiddenDetailFinder? detailFinder;

        private EventSession(HeadlessUI ui, Controller controller, CreatedFiles createdFiles)
        {
            this.ui = ui;
            this.controller = controller;
            this.createdFiles = createdFiles;
        }

        /// <summary>
        /// Opens an event file.
        /// </summary>
        /// <param name="fileName">Full path of the .ppen file.</param>
        /// <param name="createdFiles">Files created by this server. New files are added to it.</param>
        public static async Task<EventSession> OpenAsync(string fileName, CreatedFiles createdFiles)
        {
            if (!File.Exists(fileName))
                throw new ToolException("File not found: " + fileName);

            HeadlessUI ui = new HeadlessUI();
            Controller controller = new Controller(ui);
            if (!await controller.LoadInitialFile(fileName, false)) {
                controller.Dispose();
                throw new ToolException("Purple Pen could not open the file. " + string.Join(" ", ui.TakeMessages()));
            }

            // The user interface shows these after loading.
            if (controller.MissingFontList() is { Length: > 0 } fonts)
                await ui.WarningMessage("Fonts that are missing on this computer and are replaced by others: " + string.Join(", ", fonts));
            if (controller.NonrenderableObjects(true) is { Length: > 0 } objects)
                await ui.WarningMessage("Parts of the map that can't be drawn: " + string.Join(", ", objects));

            return new EventSession(ui, controller, createdFiles);
        }

        public EventDB EventDB => controller.GetEventDB();

        public string FileName => controller.FileName;

        public bool IsDirty => controller.IsDirty;

        /// <summary>Returns and forgets warnings from Purple Pen, such as a missing map.</summary>
        public string[] TakeMessages() => ui.TakeMessages();

        public void Dispose()
        {
            map?.Dispose();
            controller.Dispose();
        }

        /// <summary>
        /// Finds courses by name. Null or an empty array means every course.
        /// </summary>
        public Id<Course>[] FindCourses(string[]? names)
        {
            Id<Course>[] all = QueryEvent.SortedCourseIds(EventDB, true);
            if (names == null || names.Length == 0)
                return all;
            return names.Select(name => FindCourse(name, all)).Distinct().ToArray();
        }

        private Id<Course> FindCourse(string name, Id<Course>[] all)
        {
            Id<Course>[] matches = all.Where(id => string.Equals(EventDB.GetCourse(id).name, name.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1)
                throw new ToolException($"There is no course named '{name}'. Courses: {string.Join("; ", all.Select(id => EventDB.GetCourse(id).name))}");
            return matches[0];
        }

        /// <summary>
        /// Finds a control by its label, see ControlLabel.
        /// </summary>
        public Id<ControlPoint> FindControl(string label)
        {
            foreach (Id<ControlPoint> id in EventDB.AllControlPointIds) {
                if (string.Equals(ControlLabel(id), label.Trim(), StringComparison.OrdinalIgnoreCase))
                    return id;
            }
            throw new ToolException($"There is no control '{label}'.");
        }

        /// <summary>
        /// Gets the label that identifies a control: its code, or e.g. "start#1" for points without a code.
        /// </summary>
        public string ControlLabel(Id<ControlPoint> id)
        {
            ControlPoint control = EventDB.GetControl(id);
            return control.kind == ControlPointKind.Normal ? control.code : control.kind.ToString().ToLowerInvariant() + "#" + id.id;
        }

        // Lay out a course the way it is printed.
        private CourseLayout LayoutCourse(CourseView courseView)
        {
            CourseLayout layout = new CourseLayout();
            CourseFormatter.FormatCourseToLayout(SymbolDB, courseView, controller.GetCourseAppearance(), layout, CourseLayer.MainCourse);
            return layout;
        }

        private SymbolDB SymbolDB => ui.SymbolDB;

        // Load the map a second time, because MapDisplay doesn't give access to its symbols.
        private Map LoadMap()
        {
            if (map == null) {
                if (controller.MapType != MapType.OCAD)
                    throw new ToolException("Hidden details can be found only on OCAD and OpenMapper maps.");
                string mapFile = controller.MapFileName;
                Map newMap = new Map(Services.TextMetricsProvider, Services.FileLoaderProvider.GetFileLoaderForDirectory(Path.GetDirectoryName(mapFile)));
                try {
                    InputOutput.ReadFile(mapFile, newMap);
                }
                catch (Exception e) {
                    newMap.Dispose();
                    throw new ToolException("The map can't be read: " + e.Message);
                }
                map = newMap;
            }
            return map;
        }

        /// <summary>
        /// Finds map details covered by the circles and legs of the given courses. A circle or leg shared
        /// by several courses is reported once.
        /// </summary>
        /// <param name="includeLegs">If false, only circles are checked.</param>
        /// <param name="knownSymbolSet">Set to false if the map uses symbol numbers that recommendations aren't tuned for.</param>
        public List<HiddenDetail> FindHiddenDetails(Id<Course>[] courses, bool includeLegs, out bool knownSymbolSet)
        {
            CollectTargets(courses, out Dictionary<(Id<ControlPoint>, int), CircleTarget> circles, out Dictionary<(Id<ControlPoint>, Id<ControlPoint>), LegTarget> legs);

            Map currentMap = LoadMap();
            using (currentMap.Read()) {
                HiddenDetailFinder finder = detailFinder ??= new HiddenDetailFinder(currentMap);
                knownSymbolSet = finder.KnownSymbolSet;
                return circles.Values.SelectMany(finder.FindUnderCircle).Concat(includeLegs ? legs.Values.SelectMany(finder.FindUnderLeg) : Enumerable.Empty<HiddenDetail>()).ToList();
            }
        }

        // Get the circles and legs of courses. Their gaps are only those stored in the event. Purple Pen also cuts circles and legs
        // that overlap, but differently on each course.
        private void CollectTargets(Id<Course>[] courses, out Dictionary<(Id<ControlPoint>, int), CircleTarget> circles,
                                    out Dictionary<(Id<ControlPoint>, Id<ControlPoint>), LegTarget> legs)
        {
            circles = new Dictionary<(Id<ControlPoint>, int), CircleTarget>();
            legs = new Dictionary<(Id<ControlPoint>, Id<ControlPoint>), LegTarget>();
            CourseAppearance appearance = controller.GetCourseAppearance();

            foreach (Id<Course> courseId in courses) {
                CourseView courseView = CourseView.CreatePrintingCourseView(EventDB, new CourseDesignator(courseId));
                float gapScale = courseView.CircleGapScale(appearance);

                foreach (CourseObj courseObj in LayoutCourse(courseView)) {
                    float ratio = courseObj.courseObjRatio;
                    float lineWidth = NormalCourseAppearance.lineThickness * appearance.lineWidth * ratio;

                    if (courseObj is ControlCourseObj or FinishCourseObj) {
                        PointCourseObj point = (PointCourseObj)courseObj;
                        float[] radii = point is FinishCourseObj ? new float[] { point.ApparentRadius, point.ApparentRadius - ratio * appearance.controlCircleSize }
                                                                 : new float[] { point.ApparentRadius };
                        circles.TryAdd((point.controlId, (int)Math.Round(gapScale)),
                                       new CircleTarget(point.controlId, point.location, radii, lineWidth, ratio, gapScale,
                                                        QueryEvent.GetControlGaps(EventDB, point.controlId, gapScale)));
                    }
                    else if (courseObj is LegCourseObj or FlaggedLegCourseObj) {
                        LineCourseObj line = (LineCourseObj)courseObj;
                        Id<ControlPoint> control1 = EventDB.GetCourseControl(line.courseControlId).control;
                        Id<ControlPoint> control2 = EventDB.GetCourseControl(line.courseControlId2).control;
                        // Gaps of a leg are the same in all scales, so look at the leg where it covers the most.
                        if (legs.TryGetValue((control1, control2), out LegTarget? existing) && existing.Ratio >= ratio)
                            continue;

                        // A partly flagged leg is drawn as two objects, so get the whole leg.
                        if (CourseFormatter.CreateSimpleLeg(EventDB, courseView, ratio, appearance, line.courseControlId, line.courseControlId2) is LegCourseObj leg) {
                            // The leg starts at the edge of the circle. For a stretched crossing point it isn't measured from the center.
                            float startOffset = EventDB.GetControl(control1).kind == ControlPointKind.CrossingPoint
                                ? ratio * NormalCourseAppearance.crossingRadius * appearance.controlCircleSize
                                : (float)Geometry.Distance(EventDB.GetControl(control1).location, leg.path.FirstPoint);
                            legs[(control1, control2)] = new LegTarget(control1, control2, leg.path, startOffset, lineWidth, ratio, leg.gaps);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Cuts circles and legs to uncover details, as one undoable change.
        /// </summary>
        public CutResult ApplyCuts(IReadOnlyCollection<HiddenDetail> details)
        {
            HashSet<Id<ControlPoint>> circlesCut = new HashSet<Id<ControlPoint>>();
            HashSet<(Id<ControlPoint>, Id<ControlPoint>)> legsCut = new HashSet<(Id<ControlPoint>, Id<ControlPoint>)>();

            Change("Cut circles and legs", () => {
                foreach (HiddenDetail detail in details) {
                    if (detail.Circle != null) {
                        CutCircle(detail.Circle.ControlId, detail.Circle.GapScale, detail.Start, detail.Stop,
                                  SmallestPieceLeft * detail.Circle.Ratio / detail.Circle.Radii.Max() * 180 / MathF.PI);
                        circlesCut.Add(detail.Circle.ControlId);
                    }
                    else if (detail.Leg != null) {
                        LegTarget leg = detail.Leg;
                        float smallest = SmallestPieceLeft * leg.Ratio;
                        float start = detail.Start < smallest ? 0 : detail.Start;
                        float stop = leg.Path.Length - detail.Stop < smallest ? leg.Path.Length : detail.Stop;
                        CutLeg(leg.ControlId1, leg.ControlId2, start + leg.StartOffset, stop + leg.StartOffset, smallest);
                        legsCut.Add((leg.ControlId1, leg.ControlId2));
                    }
                }
            });

            return new CutResult(circlesCut.Count, legsCut.Count);
        }

        /// <summary>
        /// Cuts the circle of a control in the scales of the given courses, as one undoable change.
        /// Angles are in degrees, counter-clockwise from east.
        /// </summary>
        public void AddCircleCut(Id<ControlPoint> control, Id<Course>[] courses, float startAngle, float stopAngle)
        {
            if (!float.IsFinite(startAngle) || !float.IsFinite(stopAngle))
                throw new ToolException("The angles must be numbers.");
            startAngle = (startAngle % 360 + 360) % 360;
            stopAngle = (stopAngle % 360 + 360) % 360;
            if (stopAngle <= startAngle)
                stopAngle += 360;

            CollectTargets(courses, out Dictionary<(Id<ControlPoint>, int), CircleTarget> circles, out _);
            CircleTarget[] targets = circles.Values.Where(circle => circle.ControlId == control).ToArray();
            if (targets.Length == 0)
                throw new ToolException($"{ControlLabel(control)} has no circle on these courses.");

            Change("Cut circle", () => {
                foreach (CircleTarget target in targets)
                    CutCircle(control, target.GapScale, startAngle, stopAngle, 0);
            });
        }

        // Add a gap to a circle. If less than "smallestPiece" degrees would be left next to an existing gap, cut that too.
        private void CutCircle(Id<ControlPoint> control, float gapScale, float start, float stop, float smallestPiece)
        {
            CircleGap[]? gaps = QueryEvent.GetControlGaps(EventDB, control, gapScale);
            if (gaps != null) {
                float originalStart = start, originalStop = stop;
                foreach (CircleGap gap in gaps) {
                    float before = ((originalStart - gap.stopAngle) % 360 + 360) % 360;
                    float after = ((gap.startAngle - originalStop) % 360 + 360) % 360;
                    if (before < smallestPiece)
                        start = Math.Min(start, originalStart - before);
                    if (after < smallestPiece)
                        stop = Math.Max(stop, originalStop + after);
                }
            }

            CircleGap[]? newGaps = stop - start > MaximumCircleCut ? null : CircleGap.AddGap(gaps, start, stop);
            if (newGaps == null || newGaps.Sum(gap => gap.stopAngle - gap.startAngle) > MaximumCircleCut)
                throw new ToolException($"Almost nothing of the circle of {ControlLabel(control)} would be left. Nothing was changed.");
            ChangeEvent.ChangeControlGaps(EventDB, control, gapScale, newGaps);
        }

        // Add a gap to a leg. Distances are from the center of the first control, as stored in the event. If less than "smallestPiece" would be left next to an existing gap, cut that too.
        private void CutLeg(Id<ControlPoint> control1, Id<ControlPoint> control2, float originalStart, float originalStop, float smallestPiece)
        {
            SymPath path = QueryEvent.GetLegPath(EventDB, control1, control2);
            LegGap[]? gaps = QueryEvent.GetLegGaps(EventDB, control1, control2);
            float start = originalStart, stop = originalStop;

            foreach (LegGap gap in gaps ?? Array.Empty<LegGap>()) {
                float gapStop = gap.distanceFromStart + gap.length;
                if (originalStart > gapStop && originalStart - gapStop < smallestPiece)
                    start = Math.Min(start, gapStop);
                if (gap.distanceFromStart > originalStop && gap.distanceFromStart - originalStop < smallestPiece)
                    stop = Math.Max(stop, gap.distanceFromStart);
            }

            LegGap[] newGaps = (gaps ?? Array.Empty<LegGap>()).Append(new LegGap(start, stop - start)).ToArray();
            ChangeEvent.ChangeLegGaps(EventDB, control1, control2, LegGap.SimplifyGaps(newGaps, path.Length));
        }

        /// <summary>
        /// Removes all cuts from the circle of a control (in every scale) and from the legs to and from it.
        /// </summary>
        public CutResult RemoveCuts(Id<ControlPoint>[] controls)
        {
            int circles = 0, legs = 0;

            Change("Remove cuts", () => {
                foreach (Id<ControlPoint> id in controls) {
                    if (EventDB.GetControl(id).gaps is { Count: > 0 } gaps) {
                        ++circles;
                        foreach (int scale in gaps.Keys.ToArray())
                            ChangeEvent.ChangeControlGaps(EventDB, id, scale, null);
                    }
                }

                foreach (Leg leg in EventDB.AllLegs.ToArray()) {
                    if (leg.gaps != null && (controls.Contains(leg.controlId1) || controls.Contains(leg.controlId2))) {
                        ++legs;
                        ChangeEvent.ChangeLegGaps(EventDB, leg.controlId1, leg.controlId2, null);
                    }
                }
            });

            return new CutResult(circles, legs);
        }

        // Get the course, or its parts if it has map exchanges.
        private CourseDesignator[] Parts(Id<Course> courseId)
        {
            CourseDesignator course = new CourseDesignator(courseId);
            int count = QueryEvent.CountCourseParts(EventDB, course, true);
            return count <= 1 ? new CourseDesignator[] { course }
                              : Enumerable.Range(0, count).Select(part => new CourseDesignator(courseId, part)).ToArray();
        }

        // Get what is printed for a course or part: itself, or that part of each variation.
        private CourseDesignator[] PrintedDesignators(CourseDesignator designator)
        {
            if (!QueryEvent.HasVariations(EventDB, designator.CourseId))
                return new CourseDesignator[] { designator };

            List<CourseDesignator> result = new List<CourseDesignator>();
            foreach (VariationInfo variation in QueryEvent.GetAllVariations(EventDB, designator.CourseId)) {
                CourseDesignator whole = new CourseDesignator(designator.CourseId, variation);
                if (designator.AllParts)
                    result.Add(whole);
                else if (designator.Part < QueryEvent.CountCourseParts(EventDB, whole))
                    result.Add(new CourseDesignator(designator.CourseId, variation, designator.Part));
            }
            return result.ToArray();
        }

        // Get the area that a printed course needs, including its descriptions.
        private RectangleF CourseBounds(CourseDesignator printed)
        {
            return LayoutCourse(CourseView.CreatePositioningCourseView(EventDB, printed)).BoundingRect();
        }

        /// <summary>
        /// Sets the paper and print area of courses, as one undoable change.
        /// </summary>
        /// <param name="landscape">Page orientation, or null to choose the better one for each page.</param>
        /// <param name="moveMap">How far to move the map right and down on the page, in mm on paper.</param>
        public void SetPrintAreas(Id<Course>[] courses, Paper paper, bool? landscape, PrintAreaPosition position, SizeF moveMap = default)
        {
            if (position == PrintAreaPosition.Automatic && !moveMap.IsEmpty)
                throw new ToolException("The map can't be moved on an automatic print area.");

            List<(CourseDesignator designator, RectangleF bounds, float mmPerUnit)> pages = new List<(CourseDesignator, RectangleF, float)>();
            foreach (CourseDesignator designator in courses.SelectMany(Parts))
                pages.Add((designator, PrintedDesignators(designator).Select(CourseBounds).Aggregate(RectangleF.Union), HundredthInchToMm * ScaleRatio(designator.CourseId)));

            RectangleF shared = pages.Select(page => page.bounds).Aggregate(RectangleF.Union);

            Change("Set print areas", () => {
                foreach ((CourseDesignator designator, RectangleF ownBounds, float mmPerUnit) in pages) {
                    RectangleF bounds = position == PrintAreaPosition.Shared ? shared : ownBounds;
                    SizeF portrait = new SizeF((paper.Width - 2 * paper.Margin) * mmPerUnit, (paper.Height - 2 * paper.Margin) * mmPerUnit);
                    bool useLandscape = landscape ?? IsLandscapeBetter(bounds.Size, portrait);
                    SizeF size = useLandscape ? new SizeF(portrait.Height, portrait.Width) : portrait;

                    // The other way than the map moves. The map's Y axis points up.
                    PointF center = Geometry.RectCenter(bounds);
                    float ratio = ScaleRatio(designator.CourseId);
                    center = new PointF(center.X - moveMap.Width * ratio, center.Y + moveMap.Height * ratio);

                    PrintArea printArea = new PrintArea() {
                        autoPrintArea = position == PrintAreaPosition.Automatic,
                        restrictToPageSize = true,
                        printAreaRectangle = Geometry.RectangleFromCenterSize(center, size),
                        pageWidth = paper.Width,
                        pageHeight = paper.Height,
                        pageMargins = paper.Margin,
                        pageLandscape = useLandscape
                    };

                    if (designator.AllParts || designator.Part == 0)
                        ChangeEvent.ChangePrintArea(EventDB, new CourseDesignator(designator.CourseId), true, printArea);
                    if (!designator.AllParts)
                        ChangeEvent.ChangePrintArea(EventDB, designator, false, printArea);
                }
            });
        }

        // Landscape is better if the course needs less extra space (or has more space left) that way.
        private static bool IsLandscapeBetter(SizeF needed, SizeF portrait)
        {
            float portraitUse = Math.Max(needed.Width / portrait.Width, needed.Height / portrait.Height);
            float landscapeUse = Math.Max(needed.Width / portrait.Height, needed.Height / portrait.Width);
            return landscapeUse < portraitUse;
        }

        private float ScaleRatio(Id<Course> courseId)
        {
            return EventDB.GetCourse(courseId).printScale / EventDB.GetEvent().mapScale;
        }

        /// <summary>
        /// Gets the print areas of courses and checks that the courses fit on them.
        /// </summary>
        public PrintAreaStatus[] GetPrintAreas(Id<Course>[] courses)
        {
            List<PrintAreaStatus> result = new List<PrintAreaStatus>();

            foreach (CourseDesignator designator in courses.SelectMany(Parts)) {
                Course course = EventDB.GetCourse(designator.CourseId);
                PrintArea printArea = controller.GetCurrentPrintArea(designator);
                float ratio = ScaleRatio(designator.CourseId);

                // How far the course extends over the page on each side (left, bottom, right, top; Y is up), for the worst variation.
                // The PDF has one page for each, even if the print area is larger.
                double[] overflow = new double[4];
                CoursePageLayout pageLayout = new CoursePageLayout(EventDB, SymbolDB, controller, controller.GetCourseAppearance(), true);
                foreach (CourseDesignator printed in PrintedDesignators(designator)) {
                    RectangleF page = pageLayout.LayoutPages(new CourseDesignator[] { printed })[0].mapRectangle, bounds = CourseBounds(printed);
                    float[] distances = { page.Left - bounds.Left, page.Top - bounds.Top, bounds.Right - page.Right, bounds.Bottom - page.Bottom };
                    for (int i = 0; i < 4; ++i)
                        overflow[i] = Math.Max(overflow[i], Math.Round(distances[i] / ratio, 1));
                }
                bool fits = overflow.All(distance => distance == 0);

                float width = printArea.pageLandscape ? printArea.pageHeight : printArea.pageWidth;
                float height = printArea.pageLandscape ? printArea.pageWidth : printArea.pageHeight;
                result.Add(new PrintAreaStatus(course.name, designator.AllParts ? null : designator.Part + 1, course.printScale,
                                               Math.Round(width * HundredthInchToMm), Math.Round(height * HundredthInchToMm),
                                               Math.Round(printArea.pageMargins * HundredthInchToMm, 1), printArea.autoPrintArea, fits, fits ? null : overflow));
            }

            return result.ToArray();
        }

        /// <summary>
        /// Sets the print scale of courses, as one undoable change.
        /// </summary>
        public void SetPrintScale(Id<Course>[] courses, float printScale)
        {
            if (!(printScale >= 100 && printScale <= 100000))
                throw new ToolException("The print scale must be between 100 and 100000, e.g. 10000 for 1:10000.");

            Change("Set print scale", () => {
                foreach (Id<Course> id in courses) {
                    Course course = EventDB.GetCourse(id);
                    ChangeEvent.ChangeCourseProperties(EventDB, id, course.kind, course.name, course.labelKind, course.scoreColumn, course.secondaryTitle,
                                                       printScale, course.climb, course.overrideCourseLength, course.descKind, course.firstControlOrdinal, course.hideFromReports);
                }
            });
        }

        /// <summary>
        /// Draws a course, or all controls, on the map.
        /// </summary>
        /// <param name="courseId">The course, or None for all controls.</param>
        /// <param name="part">Part of a course with map exchanges, from 1, or null for the whole course.</param>
        /// <param name="area">Area to draw, in map coordinates, or null for the print area.</param>
        /// <param name="maxPixels">Longer side of the image.</param>
        /// <param name="hideCourse">If true, draw only the map.</param>
        /// <returns>Contents of a PNG file.</returns>
        public byte[] Render(Id<Course> courseId, int? part, RectangleF? area, int maxPixels, bool hideCourse)
        {
            CourseDesignator designator = CourseDesignator.AllControls;
            if (!courseId.IsNone) {
                designator = new CourseDesignator(courseId);
                int parts = QueryEvent.CountCourseParts(EventDB, designator, true);
                if (part < 1 || part > parts)
                    throw new ToolException($"The course has {parts} part(s).");
                if (part != null && parts > 1)
                    designator = new CourseDesignator(courseId, part.Value - 1);
                designator = QueryEvent.AddDefaultVariationIfNecessary(EventDB, designator);
            }
            RectangleF rectangle = area ?? controller.GetCurrentPrintAreaRectangle(designator);

            // Don't dispose the clones; they share the map with the controller.
            MapDisplay mapDisplay = controller.MapDisplay.CloneToFullIntensity();
            mapDisplay.SetPrintArea(null);
            if (hideCourse) {
                mapDisplay.SetCourse(null);
            }
            else {
                CourseAppearance appearance = controller.GetCourseAppearance();
                CourseLayout layout = new CourseLayout();
                FindPurple.GetPurpleColor(mapDisplay, appearance, out short ocadId, out float c, out float m, out float y, out float k, out bool overprint);
                layout.SetLayerColor(CourseLayer.Descriptions, NormalCourseAppearance.blackColorOcadId, NormalCourseAppearance.blackColorName,
                                     NormalCourseAppearance.blackColorC, NormalCourseAppearance.blackColorM, NormalCourseAppearance.blackColorY, NormalCourseAppearance.blackColorK, false);
                layout.SetLayerColor(CourseLayer.MainCourse, ocadId, NormalCourseAppearance.courseColorName, c, m, y, k, overprint);
                layout.SetLowerLayerColor(CourseLayer.MainCourse, NormalCourseAppearance.lowerPurpleOcadId, NormalCourseAppearance.lowerPurpleColorName, c, m, y, k, overprint);
                CourseFormatter.FormatCourseToLayout(SymbolDB, CourseView.CreatePrintingCourseView(EventDB, designator), appearance, layout, CourseLayer.MainCourse);
                mapDisplay.SetCourse(layout);
            }

            return CreatePng(mapDisplay, rectangle, maxPixels);
        }

        // Draw part of a map display into the contents of a PNG file.
        private static byte[] CreatePng(MapDisplay mapDisplay, RectangleF rectangle, int maxPixels)
        {
            string temporaryFile = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".png");
            try {
                float dpi = maxPixels * 25.4F / Math.Max(rectangle.Width, rectangle.Height);
                new ExportBitmap(mapDisplay).CreateBitmap(temporaryFile, rectangle, GraphicsBitmapFormat.PNG, dpi, null);
                return File.ReadAllBytes(temporaryFile);
            }
            finally {
                File.Delete(temporaryFile);
            }
        }

        /// <summary>
        /// Gets Purple Pen's event audit as plain text, with table cells separated by " | ".
        /// </summary>
        public string GetAudit()
        {
            string html;
            using (Reports reports = new Reports())
                html = reports.CreateEventAuditReport(EventDB);

            html = Regex.Replace(html, @"<(style|title)\b.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            html = Regex.Replace(html, @"\s+", " ");
            html = Regex.Replace(html, @"</t[dh]>\s*(?=<t[dh])", " | ", RegexOptions.IgnoreCase);
            html = Regex.Replace(html, @"</(tr|p|h\d|table)>|<br\s*/?>", "\n", RegexOptions.IgnoreCase);
            string text = WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]*>", ""));
            return string.Join("\n", text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
        }

        /// <summary>
        /// Undoes the last change. Returns its name, or null if there is nothing to undo.
        /// </summary>
        public string? Undo()
        {
            UndoStatus status = controller.GetUndoStatus();
            // Changes made by loading the file have no name.
            if (!status.CanUndo || string.IsNullOrEmpty(status.UndoName))
                return null;
            controller.Undo();
            return status.UndoName;
        }

        /// <summary>
        /// Saves the event, with all changes, to a new file.
        /// </summary>
        public void SaveCopy(string fileName)
        {
            if (!string.Equals(Path.GetExtension(fileName), ".ppen", StringComparison.OrdinalIgnoreCase))
                throw new ToolException("The file name must end with .ppen.");
            if (string.Equals(fileName, FileName, StringComparison.OrdinalIgnoreCase))
                throw new ToolException("The opened file is never changed. Save to a new file.");
            createdFiles.CheckCanWrite(new string[] { fileName });

            // Not Controller.SaveAs, because that also changes the settings of the Purple Pen application.
            EventDB.Save(fileName);
            createdFiles.Add(fileName);
            controller.MarkClean();
        }

        /// <summary>
        /// Creates PDF files of courses, one per course. Returns the names of the files.
        /// </summary>
        public string[] ExportPdf(Id<Course>[] courses, string directory)
        {
            if (!Directory.Exists(directory))
                throw new ToolException("Folder not found: " + directory);

            // One course at a time, to notice when the names of two courses lead to the same file.
            CoursePdfSettings[] allSettings = courses.Select(id => new CoursePdfSettings() {
                AllCourses = false,
                CourseIds = new Id<Course>[] { id },
                FileCreation = CoursePdfSettings.PdfFileCreation.FilePerCourse,
                ShowProgressDialog = false,
                outputDirectory = directory
            }).ToArray();
            createdFiles.CheckCanWrite(allSettings.SelectMany(controller.OverwritingPdfFiles));

            List<string> result = new List<string>();
            foreach (CoursePdfSettings settings in allSettings) {
                string courseName = EventDB.GetCourse(settings.CourseIds[0]).name;
                if (controller.OverwritingPdfFiles(settings).Intersect(result, StringComparer.OrdinalIgnoreCase).Any())
                    throw new ToolException($"The PDF of '{courseName}' would have the same file name as another course. Export it to another folder. Created: {string.Join("; ", result)}");

                bool created = controller.CreateCoursePdfs(settings);
                List<string> files = controller.OverwritingPdfFiles(settings);
                foreach (string file in files)
                    createdFiles.Add(file);
                if (!created)
                    throw new ToolException($"The PDF of '{courseName}' could not be created. {string.Join(" ", ui.TakeMessages())} Created: {string.Join("; ", result)}");
                result.AddRange(files);
            }
            return result.ToArray();
        }

        /// <summary>
        /// Creates one PDF file with the pages of all given courses. Returns the name of the file.
        /// </summary>
        public string ExportSinglePdf(Id<Course>[] courses, string directory)
        {
            CoursePdfSettings settings = new CoursePdfSettings() {
                AllCourses = false,
                CourseIds = courses,
                FileCreation = CoursePdfSettings.PdfFileCreation.SingleFile,
                ShowProgressDialog = false,
                outputDirectory = directory
            };
            createdFiles.CheckCanWrite(controller.OverwritingPdfFiles(settings));
            if (!controller.CreateCoursePdfs(settings))
                throw new ToolException("The PDF could not be created. " + string.Join(" ", ui.TakeMessages()));
            string file = controller.OverwritingPdfFiles(settings).Single();
            createdFiles.Add(file);
            return file;
        }

        // Make a change to the event that can be undone as a whole. If it fails, nothing is changed.
        private void Change(string name, Action action)
        {
            const int commandCookie = 7301;
            UndoMgr undoMgr = controller.GetUndoMgr();
            undoMgr.BeginCommand(commandCookie, name);
            try {
                action();
            }
            catch {
                undoMgr.Rollback();
                throw;
            }
            undoMgr.EndCommand(commandCookie);
        }
    }
}
