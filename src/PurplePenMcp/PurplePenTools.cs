using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PurplePen.MapModel;

namespace PurplePen.Mcp
{
    /// <summary>
    /// The tools offered to the MCP client. One event is open at a time.
    /// </summary>
    public sealed class PurplePenTools : IDisposable
    {
        private const int MaximumListedDetails = 150;

        private static readonly JsonSerializerOptions jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web) {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        private readonly SemaphoreSlim oneAtATime = new SemaphoreSlim(1);     // Purple Pen's core isn't thread-safe.
        private readonly CreatedFiles createdFiles = new CreatedFiles();
        private EventSession? session;
        private readonly Dictionary<string, HiddenDetail> foundDetails = new Dictionary<string, HiddenDetail>();

        public void Dispose()
        {
            session?.Dispose();
            oneAtATime.Dispose();
        }

        [McpServerTool(Name = "open_event", OpenWorld = false, Destructive = false)]
        [Description("Opens a Purple Pen event file (.ppen) and describes it. The file is never modified; save changes with save_copy.")]
        public Task<string> OpenEvent(
            [Description("Full path of the .ppen file.")] string path,
            [Description("Set to true to forget unsaved changes of the event that is open now.")] bool discardChanges = false)
        {
            return RunAsync(async () => {
                if (session != null && session.IsDirty && !discardChanges)
                    throw new ToolException("The open event has unsaved changes. Save them with save_copy, or set discardChanges.");

                EventSession newSession = await EventSession.OpenAsync(FullPath(path), createdFiles);
                session?.Dispose();
                session = newSession;
                foundDetails.Clear();
                return Json(DescribeEvent(newSession));
            });
        }

        [McpServerTool(Name = "get_event", ReadOnly = true, OpenWorld = false)]
        [Description("Describes the open event: map, courses with their controls in order, print scales and print areas, and whether each course fits on its page.")]
        public Task<string> GetEvent()
        {
            return RunAsync(() => Json(DescribeEvent(Session)));
        }

        [McpServerTool(Name = "render", ReadOnly = true, OpenWorld = false)]
        [Description("Draws a course on the map as an image. Use it to check cuts and print areas. North is up unless the map is rotated.")]
        public Task<ImageContentBlock> Render(
            [Description("Course name, or omit for all controls.")] string? course = null,
            [Description("Label of a control to zoom to, or omit for the whole print area.")] string? control = null,
            [Description("When zooming to a control, the width and height of the drawn area in mm on the map file's scale.")] double sizeMm = 20,
            [Description("Draw only the map, to see what the course covers.")] bool hideCourse = false,
            [Description("For a course with map exchanges, the part to draw, from 1. Omit for the whole course.")] int? part = null,
            [Description("Longer side of the image in pixels, 200 to 2000.")] int pixels = 1000)
        {
            return RunAsync(() => {
                Id<Course> courseId = course == null ? Id<Course>.None : Session.FindCourses(new string[] { course })[0];
                RectangleF? area = null;
                if (control != null) {
                    if (!(sizeMm >= 1 && sizeMm <= 1000))
                        throw new ToolException("sizeMm must be between 1 and 1000.");
                    PointF center = Session.EventDB.GetControl(Session.FindControl(control)).location;
                    area = new RectangleF(center.X - (float)sizeMm / 2, center.Y - (float)sizeMm / 2, (float)sizeMm, (float)sizeMm);
                }
                return ImageContentBlock.FromBytes(Session.Render(courseId, part, area, Math.Clamp(pixels, 200, 2000), hideCourse), "image/png");
            });
        }

        [McpServerTool(Name = "find_hidden_details", ReadOnly = true, OpenWorld = false)]
        [Description("Finds map details covered by control circles, and optionally by lines between controls, and computes the cut that would uncover each one. " +
                     "Recommendations come from symbol numbers and geometry only, so check the important ones with render. Ids are valid until the next call of this tool or change of the event.")]
        public Task<string> FindHiddenDetails(
            [Description("Course names, or omit for every course.")] string[]? courses = null,
            [Description("Only details at this control, and on lines from and to it.")] string? control = null,
            [Description("Look also at lines between controls. Lines usually aren't cut, because the map shows through the purple, so set this only if the user asks to cut lines.")] bool includeLines = false,
            [Description("List also details that aren't recommended to be cut, with the reason.")] bool includeOthers = false)
        {
            return RunAsync(() => {
                Id<ControlPoint> controlId = control == null ? Id<ControlPoint>.None : Session.FindControl(control);
                List<HiddenDetail> details = Session.FindHiddenDetails(Session.FindCourses(courses), includeLines, out bool knownSymbolSet)
                    .Where(detail => controlId.IsNone || detail.Circle?.ControlId == controlId || detail.Leg?.ControlId1 == controlId || detail.Leg?.ControlId2 == controlId)
                    .ToList();
                HiddenDetail[] selected = details.Where(detail => detail.Recommended || includeOthers).ToArray();

                // Every selected detail gets an id, even if it isn't listed, so that apply_cuts can apply all recommended ones.
                foundDetails.Clear();
                foreach (HiddenDetail detail in selected)
                    foundDetails.Add("d" + (foundDetails.Count + 1), detail);

                return Json(new {
                    recommended = details.Count(detail => detail.Recommended),
                    notRecommended = details.Count(detail => !detail.Recommended),
                    listed = Math.Min(selected.Length, MaximumListedDetails),
                    warning = knownSymbolSet ? null : "The map doesn't use ISOM 2017 or ISSprOM 2019 symbol numbers, so the recommendations are less reliable.",
                    details = foundDetails.Take(MaximumListedDetails).Select(pair => new {
                        id = pair.Key,
                        on = pair.Value.Circle != null ? "circle " + Session.ControlLabel(pair.Value.Circle.ControlId)
                                                       : "line " + Session.ControlLabel(pair.Value.Leg!.ControlId1) + " to " + Session.ControlLabel(pair.Value.Leg.ControlId2),
                        symbol = pair.Value.SymDef.SymbolId + " " + pair.Value.SymDef.Name.Trim(),
                        x = Math.Round(pair.Value.Location.X, 1),
                        y = Math.Round(pair.Value.Location.Y, 1),
                        cutMm = Math.Round(pair.Value.CutLength, 1),
                        recommended = pair.Value.Recommended,
                        reason = pair.Value.Reason
                    })
                });
            });
        }

        [McpServerTool(Name = "apply_cuts", OpenWorld = false, Destructive = false)]
        [Description("Cuts circles and lines to uncover details found by the last find_hidden_details. Existing cuts are kept. " +
                     "A control or line used by several courses is cut on all of them.")]
        public Task<string> ApplyCuts(
            [Description("Ids of the details to uncover, or omit for all recommended ones, including those that weren't listed.")] string[]? ids = null)
        {
            return RunAsync(() => {
                EventSession current = Session;
                if (foundDetails.Count == 0)
                    throw new ToolException("There are no found details. Call find_hidden_details first; the event may have changed since the last call.");

                string[] unknown = (ids ?? Array.Empty<string>()).Where(id => !foundDetails.ContainsKey(id)).ToArray();
                if (unknown.Length > 0)
                    throw new ToolException("Unknown ids: " + string.Join(", ", unknown) + ". Nothing was changed.");

                HiddenDetail[] details = ids != null ? ids.Distinct().Select(id => foundDetails[id]).ToArray()
                                                     : foundDetails.Values.Where(detail => detail.Recommended).ToArray();
                CutResult result = current.ApplyCuts(details);
                foundDetails.Clear();
                return Json(result);
            });
        }

        [McpServerTool(Name = "cut_circle", OpenWorld = false, Destructive = false)]
        [Description("Cuts the circle of a control between two angles, for a cut that find_hidden_details didn't suggest. Applies to every course that shows the control at the same scale.")]
        public Task<string> CutCircle(
            [Description("Label of the control.")] string control,
            [Description("Start of the cut in degrees, counter-clockwise from the right side of the circle (90 is up).")] double startAngle,
            [Description("End of the cut in degrees, counter-clockwise from startAngle.")] double stopAngle,
            [Description("Names of courses whose scales the cut is for, or omit for all.")] string[]? courses = null)
        {
            return RunAsync(() => {
                Session.AddCircleCut(Session.FindControl(control), Session.FindCourses(courses), (float)startAngle, (float)stopAngle);
                foundDetails.Clear();
                return "The circle was cut.";
            });
        }

        [McpServerTool(Name = "remove_cuts", OpenWorld = false, Destructive = true)]
        [Description("Removes all cuts, including those made by hand, from the circles of controls and from the lines to and from them.")]
        public Task<string> RemoveCuts([Description("Labels of the controls.")] string[] controls)
        {
            return RunAsync(() => {
                CutResult result = Session.RemoveCuts(controls.Select(Session.FindControl).ToArray());
                foundDetails.Clear();
                return Json(new { circlesRestored = result.CirclesCut, legsRestored = result.LegsCut });
            });
        }

        [McpServerTool(Name = "set_print_area", OpenWorld = false, Destructive = false)]
        [Description("Sets the paper and the printed part of the map for courses, and reports whether each course fits, including its descriptions. " +
                     "A course with map exchanges gets an area for each part.")]
        public Task<string> SetPrintArea(
            [Description("Course names, or omit for every course.")] string[]? courses = null,
            [Description("Paper size: A3, A4, A5, Letter, or width x height in mm such as 210x297.")] string paper = "A4",
            [Description("portrait, landscape, or auto to choose for each page.")] string orientation = "auto",
            [Description("Margin on each side in mm.")] double marginMm = 7,
            [Description("fit: centered on each course. shared: the same center for all the given courses. automatic: Purple Pen moves the area when the course changes.")] string position = "fit",
            [Description("Move the map this far right on the page from the centered position, in mm on paper; negative is left.")] double moveMapRightMm = 0,
            [Description("Move the map this far down on the page, in mm on paper; negative is up.")] double moveMapDownMm = 0)
        {
            return RunAsync(() => {
                Id<Course>[] courseIds = Session.FindCourses(courses);
                if (courseIds.Length == 0)
                    throw new ToolException("The event has no courses.");
                if (!(Math.Abs(moveMapRightMm) <= 1000 && Math.Abs(moveMapDownMm) <= 1000))
                    throw new ToolException("The map can be moved by 1000 mm at most.");
                Session.SetPrintAreas(courseIds, ParsePaper(paper, marginMm), ParseOrientation(orientation), ParsePosition(position), new SizeF((float)moveMapRightMm, (float)moveMapDownMm));
                foundDetails.Clear();
                return Json(Session.GetPrintAreas(courseIds));
            });
        }

        [McpServerTool(Name = "set_print_scale", OpenWorld = false, Destructive = false)]
        [Description("Sets the scale that courses are printed at. Set the print area afterwards, because a page covers a different part of the map at another scale.")]
        public Task<string> SetPrintScale(
            [Description("Course names.")] string[] courses,
            [Description("For example 10000 for 1:10000.")] double scale)
        {
            return RunAsync(() => {
                if (courses.Length == 0)
                    throw new ToolException("Name at least one course.");
                Id<Course>[] courseIds = Session.FindCourses(courses);
                Session.SetPrintScale(courseIds, (float)scale);
                foundDetails.Clear();
                return Json(Session.GetPrintAreas(courseIds));
            });
        }

        [McpServerTool(Name = "audit", ReadOnly = true, OpenWorld = false)]
        [Description("Runs Purple Pen's event audit: missing data, controls close together, lines run in both directions, unused controls.")]
        public Task<string> Audit()
        {
            return RunAsync(() => Session.GetAudit());
        }

        [McpServerTool(Name = "add_layout", OpenWorld = false, Destructive = false)]
        [Description("Adds titles, logos, tables, control descriptions, lines and white areas to the printed pages of courses. Set the paper and print area first, because the objects don't move with it. " +
                     "Positions are mm from the top left corner of the paper; get_layout tells the size of the page and the part that is printed. " +
                     "Images are drawn above everything else, then black and purple, and then other colors, where later items cover earlier ones. For white text on black, add a thick line with color 0,0,0,1 and then text with color 0,0,0,0.")]
        public Task<string> AddLayout(
            [Description("Items in drawing order; later ones cover earlier ones of the same kind of color.")] LayoutItem[] items,
            [Description("Course names, or omit for every course.")] string[]? courses = null)
        {
            return RunAsync(() => {
                if (items == null || items.Length == 0)
                    throw new ToolException("There are no items to add.");
                return Json(new { objectsAdded = Session.AddLayout(Session.FindCourses(courses), items) });
            });
        }

        [McpServerTool(Name = "copy_layout", OpenWorld = false, Destructive = false)]
        [Description("Copies the page layout of an old file to courses: titles, logos, tables, legends. The old file can be an event (.ppen) or an OCAD or OpenMapper map. " +
                     "Texts stay editable and can be replaced; logos of maps become images. Texts and logos outside of area are left out, other things are cropped. Bars across the page get longer or shorter with it. White areas of a map are copied only with copyWhiteAreas. Things keep their size and distance from the nearest sides of the page. " +
                     "Set the paper and print area first, look at the old file with view_map or get_layout, and check the result with render. For a layout on a PDF or picture, use view_map and add_layout.")]
        public Task<string> CopyLayout(
            [Description("Full path of the old file.")] string path,
            [Description("Courses to add the layout to, or omit for every course.")] string[]? courses = null,
            [Description("Texts to change, from the old text of one line to the new one. An empty new text leaves it out.")] Dictionary<string, string>? replaceTexts = null,
            [Description("For an event: the course to copy from. Omit for the first one.")] string? fromCourse = null,
            [Description("For an event: the part of a course with map exchanges, from 1.")] int? fromPart = null,
            [Description("For an event: ids of the objects to copy, or omit for all except white areas and slanted lines.")] int[]? ids = null,
            [Description("For a map: scale that the old page was printed at, if not the scale of the map. For example 15000. A higher one makes the layout smaller.")] double? printScale = null,
            [Description("For a map: the old page as x, y, width and height in mm, as view_map measures them. Omit to copy everything.")] double[]? area = null,
            [Description("For a map: copy white areas too. They hide the map under texts, but can also hide parts of the old map that are elsewhere on the new one, so check with render.")] bool copyWhiteAreas = false)
        {
            return RunAsync(async () => {
                string fullPath = FullPath(path);
                Id<Course>[] courseIds = Session.FindCourses(courses);
                Dictionary<string, string> replace = replaceTexts ?? new Dictionary<string, string>();

                if (string.Equals(Path.GetExtension(fullPath), ".ppen", StringComparison.OrdinalIgnoreCase)) {
                    using (EventSession source = await EventSession.OpenAsync(fullPath, createdFiles)) {
                        Id<Course>[] sourceCourses = source.FindCourses(fromCourse == null ? null : new string[] { fromCourse });
                        if (sourceCourses.Length == 0)
                            throw new ToolException("The old event has no courses.");
                        return Json(new { objectsAdded = Session.CopyLayout(source, sourceCourses[0], fromPart, ids, replace, courseIds) });
                    }
                }

                if (!File.Exists(fullPath))
                    throw new ToolException("File not found: " + fullPath);
                if (printScale != null && !(printScale >= 100 && printScale <= 100000))
                    throw new ToolException("printScale must be between 100 and 100000.");
                int added = Session.CopyLayout(fullPath, ParseArea(area), (float?)printScale, replace, courseIds, copyWhiteAreas, out string[] missingFonts, out List<RectangleF> whiteAreas);
                return Json(new { objectsAdded = added, fontsReplacedByRoboto = missingFonts.Length > 0 ? missingFonts : null,
                    notCopiedWhiteAreas = copyWhiteAreas ? null : whiteAreas.Select(rect => new { x = Math.Round(rect.X, 1), y = Math.Round(rect.Y, 1), width = Math.Round(rect.Width, 1), height = Math.Round(rect.Height, 1) }) });
            });
        }

        [McpServerTool(Name = "get_layout", ReadOnly = true, OpenWorld = false)]
        [Description("Lists the texts, images, control descriptions, lines, rectangles and white areas printed with a course, with their ids and positions in mm on paper, and the size of the page. " +
                     "Some of them can be annotations of the map, not a page layout.")]
        public Task<string> GetLayout(
            [Description("Course name.")] string course,
            [Description("For a course with map exchanges, the part, from 1.")] int? part = null,
            [Description("Full path of another .ppen file to look at, or omit for the open event.")] string? path = null)
        {
            return RunAsync(async () => {
                if (path == null)
                    return DescribeLayout(Session, course, part);
                using (EventSession other = await EventSession.OpenAsync(FullPath(path), createdFiles))
                    return DescribeLayout(other, course, part);
            });
        }

        private static string DescribeLayout(EventSession session, string course, int? part)
        {
            LayoutObject[] objects = session.GetLayout(session.FindCourses(new string[] { course })[0], part, out PrintedPage page);
            return Json(new {
                paperWidth = Math.Round(page.Paper.Width, 1),
                paperHeight = Math.Round(page.Paper.Height, 1),
                printed = new { x = Math.Round(page.Printed.X, 1), y = Math.Round(page.Printed.Y, 1), width = Math.Round(page.Printed.Width, 1), height = Math.Round(page.Printed.Height, 1) },
                objects
            });
        }

        [McpServerTool(Name = "remove_layout", OpenWorld = false, Destructive = true)]
        [Description("Removes texts, images, control descriptions, lines, rectangles and white areas from courses.")]
        public Task<string> RemoveLayout(
            [Description("Ids from get_layout.")] int[] ids,
            [Description("Names of courses to remove them from, or omit for every course that shows them.")] string[]? courses = null)
        {
            return RunAsync(() => {
                if (ids == null || ids.Length == 0)
                    throw new ToolException("Give at least one id.");
                Session.RemoveLayout(ids, courses == null || courses.Length == 0 ? null : Session.FindCourses(courses));
                return "Removed.";
            });
        }

        [McpServerTool(Name = "move_layout", OpenWorld = false, Destructive = false)]
        [Description("Moves a text, image, the control descriptions, a line, rectangle or white area to another place on the page. It moves on all parts of a course. With onlyThisCourse, objects can get new ids.")]
        public Task<string> MoveLayout(
            [Description("Name of a course that shows it.")] string course,
            [Description("Id from get_layout.")] int id,
            [Description("New left side, in mm from the left edge of the paper.")] double x,
            [Description("New top side, in mm from the top edge of the paper.")] double y,
            [Description("Leave it where it is on other courses that show it.")] bool onlyThisCourse = false,
            [Description("For a course with map exchanges, the part, from 1.")] int? part = null)
        {
            return RunAsync(() => {
                if (!(Math.Abs(x) <= 5000 && Math.Abs(y) <= 5000))
                    throw new ToolException("x and y must be reasonable numbers in mm.");
                Session.MoveLayout(Session.FindCourses(new string[] { course })[0], part, id, (float)x, (float)y, onlyThisCourse);
                return "Moved.";
            });
        }

        [McpServerTool(Name = "view_map", OpenWorld = false, Destructive = false)]
        [Description("Draws any OCAD, OpenMapper, PDF or image file, such as an old map with a layout to copy, and lists the texts of an OCAD or OpenMapper map. " +
                     "Can also save the drawn part as a PNG file, to use a logo from an old map in add_layout.")]
        public Task<IEnumerable<ContentBlock>> ViewMap(
            [Description("Full path of the file.")] string path,
            [Description("Part to draw as x, y, width and height in mm from the top left corner of the map, or omit for all of it.")] double[]? area = null,
            [Description("Longer side of the image in pixels, 200 to 2000, or up to 6000 if it is only saved.")] int pixels = 1200,
            [Description("Full path of a new .png file to save the image to, instead of returning it.")] string? saveTo = null)
        {
            return RunAsync<IEnumerable<ContentBlock>>(() => {
                byte[] image = EventSession.RenderMapFile(FullPath(path), ParseArea(area), Math.Clamp(pixels, 200, saveTo == null ? 2000 : 6000), out SizeF size, out MapText[] texts);
                string description = Json(new { widthMm = Math.Round(size.Width, 1), heightMm = Math.Round(size.Height, 1), texts = texts.Take(MaximumListedDetails) });
                if (saveTo == null)
                    return new ContentBlock[] { new TextContentBlock { Text = description }, ImageContentBlock.FromBytes(image, "image/png") };

                string newFile = FullPath(saveTo);
                if (!string.Equals(Path.GetExtension(newFile), ".png", StringComparison.OrdinalIgnoreCase))
                    throw new ToolException("The file name must end with .png.");
                createdFiles.CheckCanWrite(new string[] { newFile });
                File.WriteAllBytes(newFile, image);
                createdFiles.Add(newFile);
                return new ContentBlock[] { new TextContentBlock { Text = "Saved to " + newFile } };
            });
        }

        [McpServerTool(Name = "crop_map", OpenWorld = false, Destructive = false)]
        [Description("Cuts a rectangle out of an OCAD or OpenMapper map and saves it as a new map file of the same version. Lines and areas are cut exactly at the edge. " +
                     "Coordinates and scale stay the same, so courses made on the whole map fit it. Texts and the legend outside of the rectangle are lost. The original file isn't changed.")]
        public Task<string> CropMap(
            [Description("Full path of the map file.")] string path,
            [Description("Part to keep as x, y, width and height in mm from the top left corner of the map, as in view_map.")] double[] area,
            [Description("Full path of the new file, with the same extension.")] string saveTo)
        {
            return RunAsync(() => {
                string source = FullPath(path), newFile = FullPath(saveTo);
                if (!string.Equals(Path.GetExtension(source), Path.GetExtension(newFile), StringComparison.OrdinalIgnoreCase))
                    throw new ToolException("The new file must have the same extension as the map.");
                createdFiles.CheckCanWrite(new string[] { newFile });
                MapCropper.Result result = EventSession.CropMapFile(source, ParseArea(area) ?? throw new ToolException("Give an area."), newFile);
                createdFiles.Add(newFile);
                return Json(new { file = newFile, removedObjects = result.Removed, cutObjects = result.Cut, leftWholeOverTheEdge = result.Kept });
            });
        }

        private static RectangleF? ParseArea(double[]? area)
        {
            if (area == null)
                return null;
            if (area.Length != 4 || !area.All(double.IsFinite) || area[2] < 1 || area[3] < 1)
                throw new ToolException("area must be x, y, width and height in mm.");
            return new RectangleF((float)area[0], (float)area[1], (float)area[2], (float)area[3]);
        }

        [McpServerTool(Name = "undo", OpenWorld = false, Destructive = false)]
        [Description("Undoes the last change of the event.")]
        public Task<string> Undo()
        {
            return RunAsync(() => {
                string? undone = Session.Undo();
                foundDetails.Clear();
                return undone == null ? "There is nothing to undo." : "Undone: " + undone;
            });
        }

        [McpServerTool(Name = "save_copy", OpenWorld = false, Destructive = false)]
        [Description("Saves the event with all changes to a new .ppen file. The opened file, and files that this server didn't create or that were changed since, are never overwritten.")]
        public Task<string> SaveCopy([Description("Full path of the new file.")] string path)
        {
            return RunAsync(() => {
                string fullPath = FullPath(path);
                Session.SaveCopy(fullPath);
                return "Saved to " + fullPath;
            });
        }

        [McpServerTool(Name = "export_pdf", OpenWorld = false, Destructive = false)]
        [Description("Creates a PDF file for each course, or one file with all of them, with the current changes. Files that this server didn't create, or that were changed since, are never overwritten.")]
        public Task<string> ExportPdf(
            [Description("Full path of an existing folder.")] string folder,
            [Description("Course names, or omit for every course.")] string[]? courses = null,
            [Description("Put all courses into one file.")] bool singleFile = false)
        {
            return RunAsync(() => {
                Id<Course>[] ids = Session.FindCourses(courses);
                return Json(new { files = singleFile ? new string[] { Session.ExportSinglePdf(ids, FullPath(folder)) } : Session.ExportPdf(ids, FullPath(folder)) });
            });
        }

        private EventSession Session => session ?? throw new ToolException("No event is open. Call open_event first.");

        private static object DescribeEvent(EventSession session)
        {
            EventDB eventDB = session.EventDB;
            Event ev = eventDB.GetEvent();
            PrintAreaStatus[] printAreas = session.GetPrintAreas(session.FindCourses(null));

            return new {
                file = session.FileName,
                title = QueryEvent.GetEventTitle(eventDB, " "),
                map = ev.mapFileName,
                mapScale = ev.mapScale,
                unsavedChanges = session.IsDirty,
                messages = session.TakeMessages() is { Length: > 0 } messages ? messages : null,
                courses = session.FindCourses(null).Select(id => new {
                    name = eventDB.GetCourse(id).name,
                    kind = eventDB.GetCourse(id).kind.ToString(),
                    climb = eventDB.GetCourse(id).climb >= 0 ? eventDB.GetCourse(id).climb : (float?)null,
                    hasVariations = QueryEvent.HasVariations(eventDB, id),
                    controls = QueryEvent.EnumCourseControlIds(eventDB, new CourseDesignator(id)).Select(courseControl => session.ControlLabel(eventDB.GetCourseControl(courseControl).control))
                }),
                printAreas
            };
        }

        // Paper sizes in hundredths of an inch, like PurplePen's PrintArea.
        public static Paper ParsePaper(string paper, double marginMm)
        {
            string[] parts = paper.Trim().ToUpperInvariant() switch {
                "A3" => new string[] { "297", "420" },
                "A4" => new string[] { "210", "297" },
                "A5" => new string[] { "148", "210" },
                "LETTER" => new string[] { "215.9", "279.4" },
                string other => other.Split('X')
            };

            if (parts.Length != 2 || !TryParseMm(parts[0], out double width) || !TryParseMm(parts[1], out double height))
                throw new ToolException($"Unknown paper size '{paper}'. Use A3, A4, A5, Letter, or a size in mm such as 210x297.");
            if (!(marginMm >= 0 && marginMm * 2 < Math.Min(width, height) - 10))
                throw new ToolException("The margin doesn't leave enough space on the paper.");

            return new Paper(ToHundredthsOfInch(Math.Min(width, height)), ToHundredthsOfInch(Math.Max(width, height)), ToHundredthsOfInch(marginMm));
        }

        private static bool TryParseMm(string text, out double mm)
        {
            return double.TryParse(text, System.Globalization.NumberStyles.AllowDecimalPoint | System.Globalization.NumberStyles.AllowLeadingWhite | System.Globalization.NumberStyles.AllowTrailingWhite,
                                   System.Globalization.CultureInfo.InvariantCulture, out mm) && mm >= 50 && mm <= 2000;
        }

        private static int ToHundredthsOfInch(double mm)
        {
            return (int)Math.Round(mm / 0.254);
        }

        private static bool? ParseOrientation(string orientation)
        {
            return orientation.Trim().ToLowerInvariant() switch {
                "auto" => null,
                "portrait" => false,
                "landscape" => true,
                _ => throw new ToolException("orientation must be portrait, landscape or auto.")
            };
        }

        private static PrintAreaPosition ParsePosition(string position)
        {
            return position.Trim().ToLowerInvariant() switch {
                "fit" => PrintAreaPosition.FitEach,
                "shared" => PrintAreaPosition.Shared,
                "automatic" => PrintAreaPosition.Automatic,
                _ => throw new ToolException("position must be fit, shared or automatic.")
            };
        }

        private static string FullPath(string path)
        {
            if (!Path.IsPathFullyQualified(path))
                throw new ToolException("Use a full path: " + path);
            return Path.GetFullPath(path);
        }

        private static string Json(object value)
        {
            return JsonSerializer.Serialize(value, jsonOptions);
        }

        private Task<T> RunAsync<T>(Func<T> action)
        {
            return RunAsync(() => Task.FromResult(action()));
        }

        // Run a tool when no other one is running, and turn problems into errors that the client can see.
        private async Task<T> RunAsync<T>(Func<Task<T>> action)
        {
            await oneAtATime.WaitAsync();
            try {
                return await action();
            }
            catch (ToolException e) {
                throw new McpException(e.Message);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                throw new McpException(e.Message);
            }
            finally {
                oneAtATime.Release();
            }
        }
    }
}
