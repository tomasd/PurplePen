using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using PurplePen.Graphics2D;
using PurplePen.MapModel;

namespace PurplePen.Web
{
    /// <summary>
    /// Writes an event as JSON for the web application. Everything is positioned the way Purple Pen draws it.
    /// Coordinates are in millimeters on the map, with the Y axis pointing up, and lengths of courses in meters.
    /// </summary>
    public class EventWriter
    {
        /// <summary>The language of the web page.</summary>
        public const string Language = "sk";

        // A course as it was written: the objects that it is made of, JSON and drawings.
        private record WrittenCourse(List<object> Parts, string Json, Dictionary<string, string> Drawings);

        private readonly EventDB eventDB;
        private readonly SymbolDB symbolDB;
        private readonly Textifier textifier;
        private bool forEditing;

        // What was drawn before, by the ID of a control and a special object. Drawing is slow, and most objects are on all courses and don't change.
        private readonly Dictionary<(int, int), List<(CourseObj, string, string)>> drawnObjects = new Dictionary<(int, int), List<(CourseObj, string, string)>>();
        private Dictionary<string, string> drawings = new Dictionary<string, string>();   // From a hash to JSON.
        private readonly Dictionary<Id<Course>, WrittenCourse> written = new Dictionary<Id<Course>, WrittenCourse>();
        private readonly Lazy<XElement[]> allSymbols;

        /// <summary>
        /// Creates a writer.
        /// </summary>
        /// <param name="eventDB">The event to write.</param>
        public EventWriter(EventDB eventDB)
        {
            this.eventDB = eventDB;
            symbolDB = new SymbolDB(Util.GetFileInAppDirectory("symbols.xml"));
            symbolDB.Standard = eventDB.GetEvent().descriptionStandard;
            allSymbols = new Lazy<XElement[]>(() => XDocument.Load(symbolDB.FileName).Root!.Elements("symbol").ToArray());
            textifier = new Textifier(eventDB, symbolDB, Language);
        }

        /// <summary>
        /// Writes the event.
        /// </summary>
        /// <param name="writeState">When the event is being changed, writes the state of the editor. What only the editor needs is then
        /// written too, with all controls as the first course.</param>
        /// <returns>JSON text.</returns>
        public string Write(Action<Utf8JsonWriter>? writeState = null)
        {
            forEditing = writeState != null;
            drawings.Clear();
            using MemoryStream stream = new MemoryStream();
            using (Utf8JsonWriter json = new Utf8JsonWriter(stream)) {
                Event ev = eventDB.GetEvent();
                json.WriteStartObject();
                json.WriteString("title", QueryEvent.GetEventTitle(eventDB, " "));
                json.WriteString("mapFile", (ev.mapFileName ?? "").Split('/', '\\').Last());
                json.WriteString("mapType", ev.mapType.ToString());
                json.WriteNumber("mapDpi", ev.mapDpi);
                json.WriteNumber("mapScale", ev.mapScale);
                json.WriteStartArray("courses");
                if (forEditing)
                    WriteCourseOnce(json, Id<Course>.None);
                foreach (Id<Course> courseId in QueryEvent.SortedCourseIds(eventDB, true))
                    WriteCourseOnce(json, courseId);
                json.WriteEndArray();
                WriteSymbols(json);
                json.WriteStartObject("drawings");
                foreach (KeyValuePair<string, string> drawing in drawings.OrderBy(pair => pair.Key, StringComparer.Ordinal)) {
                    json.WritePropertyName(drawing.Key);
                    json.WriteRawValue(drawing.Value);
                }
                json.WriteEndObject();
                if (writeState != null) {
                    WriteSpecials(json);
                    json.WriteStartObject("editing");
                    writeState(json);
                    json.WriteEndObject();
                }
                json.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        // Write a course, or what was written before if nothing that is on it has changed. Objects in EventDB are never changed, only replaced.
        private void WriteCourseOnce(Utf8JsonWriter json, Id<Course> courseId)
        {
            List<object> parts = GetParts(courseId);
            if (!written.TryGetValue(courseId, out WrittenCourse? course) || !course.Parts.SequenceEqual(parts, ReferenceEqualityComparer.Instance)) {
                Dictionary<string, string> otherDrawings = drawings;
                drawings = new Dictionary<string, string>();
                using MemoryStream stream = new MemoryStream();
                using (Utf8JsonWriter courseJson = new Utf8JsonWriter(stream))
                    WriteCourse(courseJson, courseId);
                course = new WrittenCourse(parts, Encoding.UTF8.GetString(stream.ToArray()), drawings);
                written[courseId] = course;
                drawings = otherDrawings;
            }
            foreach (KeyValuePair<string, string> drawing in course.Drawings)
                drawings.TryAdd(drawing.Key, drawing.Value);
            json.WriteRawValue(course.Json);
        }

        // Get everything that a course is made of. Without an ID, of all controls.
        private List<object> GetParts(Id<Course> courseId)
        {
            List<object> parts = new List<object> { eventDB.GetEvent() };
            if (courseId.IsNone)
                parts.AddRange(eventDB.AllControlPoints);
            else {
                parts.Add(eventDB.GetCourse(courseId));
                HashSet<Id<ControlPoint>> controls = new HashSet<Id<ControlPoint>>();
                foreach (Id<CourseControl> id in QueryEvent.EnumCourseControlIds(eventDB, new CourseDesignator(courseId))) {
                    CourseControl courseControl = eventDB.GetCourseControl(id);
                    controls.Add(courseControl.control);
                    parts.Add(courseControl);
                    parts.Add(eventDB.GetControl(courseControl.control));
                }
                parts.AddRange(eventDB.AllLegs.Where(leg => controls.Contains(leg.controlId1) && controls.Contains(leg.controlId2)));
            }
            parts.AddRange(eventDB.AllSpecials.Where(special => special.allCourses || special.courses.Any(designator => designator.CourseId == courseId)));
            return parts;
        }

        // Write a course: its controls in order, the lines between them and the numbers. Without an ID, write all controls.
        private void WriteCourse(Utf8JsonWriter json, Id<Course> courseId)
        {
            Course? course = courseId.IsNone ? null : eventDB.GetCourse(courseId);
            CourseAppearance appearance = eventDB.GetEvent().courseAppearance;
            CourseView view = CourseView.CreateViewingCourseView(eventDB, course == null ? CourseDesignator.AllControls : new CourseDesignator(courseId));
            CourseLayout layout = new CourseLayout();
            CourseFormatter.FormatCourseToLayout(symbolDB, view, appearance, layout, CourseLayer.MainCourse);
            float ratio = view.CourseObjRatio(appearance);

            json.WriteStartObject();
            json.WriteNumber("id", courseId.id);
            json.WriteString("name", course?.name ?? "");
            json.WriteString("kind", course?.kind.ToString() ?? "All");
            json.WriteNumber("length", Math.Round(view.MaxTotalLength));
            if (course?.climb >= 0)
                json.WriteNumber("climb", course.climb);
            json.WriteNumber("lineWidth", Round(NormalCourseAppearance.lineThickness * appearance.lineWidth * ratio));
            json.WriteNumber("numberHeight", Round(NormalCourseAppearance.controlNumberFontRoboto.EmHeight * ratio * appearance.numberHeight));

            WriteControls(json, view, layout, appearance.centerDotDiameter > 0);
            WriteLegs(json, view, layout);
            WriteObjects(json, layout);

            json.WriteStartArray("numbers");
            foreach (TextCourseObj number in layout.OfType<TextCourseObj>()) {
                PointF? center = (number as ControlNumberCourseObj)?.centerPoint ?? (number as CodeCourseObj)?.centerPoint;
                if (center == null)
                    continue;
                json.WriteStartObject();
                json.WriteString("text", number.text);
                WritePoint(json, center.Value);
                if (forEditing) {
                    json.WriteNumber("control", number.controlId.id);
                    json.WriteNumber("courseControl", number.courseControlId.id);
                }
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }

        // Write the start, controls and finish. A control that is visited twice is written twice. One that isn't a plain triangle or circle
        // has a drawing.
        private void WriteControls(Utf8JsonWriter json, CourseView view, CourseLayout layout, bool hasCenterDots)
        {
            Dictionary<Id<CourseControl>, PointCourseObj> drawn = new Dictionary<Id<CourseControl>, PointCourseObj>();
            foreach (PointCourseObj point in layout.OfType<PointCourseObj>()) {
                if (point.courseControlId.IsNotNone)
                    drawn.TryAdd(point.courseControlId, point);
            }

            json.WriteStartArray("controls");
            foreach (CourseView.ControlView controlView in view.ControlViews) {
                ControlPoint control = eventDB.GetControl(controlView.controlId);
                PointCourseObj? point = controlView.courseControlIds.Select(id => drawn.GetValueOrDefault(id)).FirstOrDefault(obj => obj != null);
                json.WriteStartObject();
                json.WriteNumber("id", controlView.controlId.id);
                json.WriteString("kind", control.kind.ToString());
                json.WriteString("code", control.code ?? "");
                if (controlView.ordinal > 0)
                    json.WriteNumber("number", controlView.ordinal);
                int points = controlView.courseControlIds.Select(id => id.IsNotNone ? eventDB.GetCourseControl(id).points : 0).FirstOrDefault();
                if (points > 0)
                    json.WriteNumber("points", points);
                WritePoint(json, control.location);
                if (forEditing && controlView.courseControlIds[0].IsNotNone) {
                    CourseControl courseControl = eventDB.GetCourseControl(controlView.courseControlIds[0]);
                    json.WriteNumber("courseControl", controlView.courseControlIds[0].id);
                    if (courseControl.exchange)
                        json.WriteString("exchange", courseControl.exchangeIsFlip ? "MapFlip" : "Exchange");
                }
                if (point != null) {
                    json.WriteNumber("radius", Round(point.ApparentRadius));
                    json.WriteNumber("angle", Round(point.orientation));
                    bool isPlain = control.kind switch {
                        ControlPointKind.Start or ControlPointKind.Finish => true,
                        ControlPointKind.Normal => point is ControlCourseObj && !hasCenterDots,
                        _ => false
                    };
                    if (point.gaps != null || !isPlain)
                        json.WriteString("drawing", Draw(point));
                }
                json.WriteString("text", textifier.CreateTextForControl(controlView.controlId, "") ?? "");
                if (control.kind == ControlPointKind.Normal) {
                    json.WriteStartArray("symbols");
                    foreach (string? symbolId in control.symbolIds)
                        json.WriteStringValue(symbolId);
                    json.WriteEndArray();
                    if (control.columnFText != null)
                        json.WriteString("size", control.columnFText);
                }
                json.WriteEndObject();
            }
            json.WriteEndArray();
        }

        // Write the legs. "from" and "to" are control IDs. A leg can have more lines, if a part of it is flagged.
        // A line that is completely covered by gaps is written as hidden, because comments still need its place.
        private void WriteLegs(Utf8JsonWriter json, CourseView view, CourseLayout layout)
        {
            ILookup<(Id<CourseControl>, Id<CourseControl>), LineCourseObj> lines = layout.OfType<LineCourseObj>()
                .Where(line => line is LegCourseObj or FlaggedLegCourseObj)
                .ToLookup(line => (line.courseControlId, line.courseControlId2));

            json.WriteStartArray("legs");
            foreach (IGrouping<(Id<CourseControl>, Id<CourseControl>), LineCourseObj> leg in lines) {
                Id<ControlPoint> from = eventDB.GetCourseControl(leg.Key.Item1).control;
                Id<ControlPoint> to = eventDB.GetCourseControl(leg.Key.Item2).control;
                json.WriteStartObject();
                json.WriteNumber("from", from.id);
                json.WriteNumber("to", to.id);
                json.WriteNumber("length", Math.Round(QueryEvent.ComputeLegLength(eventDB, from, to, QueryEvent.FindLeg(eventDB, from, to))));
                if (forEditing)
                    WriteLegDetails(json, leg.Key.Item1, leg.Key.Item2, from, to);
                json.WriteStartArray("lines");
                foreach ((LineCourseObj line, SymPath? path) in leg.SelectMany(line => LegGap.SplitPathWithGaps(line.path, line.gaps).DefaultIfEmpty().Select(path => (line, path)))) {
                    json.WriteStartObject();
                    if (path == null)
                        json.WriteBoolean("hidden", true);
                    json.WriteBoolean("flagged", line is FlaggedLegCourseObj);
                    json.WriteStartArray("points");
                    foreach (PointF point in (path ?? line.path).FlattenedPoints) {
                        json.WriteNumberValue(Round(point.X));
                        json.WriteNumberValue(Round(point.Y));
                    }
                    json.WriteEndArray();
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }
            json.WriteEndArray();
        }

        // Write what the editor needs to know about a leg.
        private void WriteLegDetails(Utf8JsonWriter json, Id<CourseControl> fromCourseControl, Id<CourseControl> toCourseControl, Id<ControlPoint> from, Id<ControlPoint> to)
        {
            json.WriteNumber("fromCourseControl", fromCourseControl.id);
            json.WriteNumber("toCourseControl", toCourseControl.id);
            Id<Leg> legId = QueryEvent.FindLeg(eventDB, from, to);
            json.WriteString("flagging", QueryEvent.GetLegFlagging(eventDB, from, to, legId).ToString());
            json.WriteBoolean("hasGaps", QueryEvent.GetLegGaps(eventDB, from, to, legId)?.Length > 0);
            WritePoints(json, "bends", legId.IsNone ? null : eventDB.GetLeg(legId).bends);
        }

        // Write the objects that the editor can change. "courses" is missing if it is on all of them, and has 0 for all controls.
        private void WriteSpecials(Utf8JsonWriter json)
        {
            json.WriteStartArray("specials");
            foreach (Id<Special> specialId in eventDB.AllSpecialIds) {
                Special special = eventDB.GetSpecial(specialId);
                json.WriteStartObject();
                json.WriteNumber("id", specialId.id);
                json.WriteString("kind", special.kind.ToString());
                json.WriteNumber("angle", special.orientation);
                if (special.kind == SpecialKind.Text)
                    json.WriteString("text", special.text);
                WritePoints(json, "points", special.locations);
                if (!special.allCourses) {
                    json.WriteStartArray("courses");
                    foreach (int id in special.courses.Select(designator => designator.IsAllControls ? 0 : designator.CourseId.id).Distinct())
                        json.WriteNumberValue(id);
                    json.WriteEndArray();
                }
                json.WriteEndObject();
            }
            json.WriteEndArray();
        }

        // Write points as x and y after each other.
        private static void WritePoints(Utf8JsonWriter json, string name, IEnumerable<PointF>? points)
        {
            json.WriteStartArray(name);
            foreach (PointF point in points ?? Enumerable.Empty<PointF>()) {
                json.WriteNumberValue(Round(point.X));
                json.WriteNumberValue(Round(point.Y));
            }
            json.WriteEndArray();
        }

        // Write which drawings are on the course besides controls, legs and numbers. White-out areas are under the others.
        // A map issue point on a leg belongs to no special object and no control.
        // Descriptions aren't drawn, because the web application shows them in its own way, nor are images.
        private void WriteObjects(Utf8JsonWriter json, CourseLayout layout)
        {
            CourseObj[] objects = layout.Where(obj => (obj.specialId.IsNotNone && obj is not (DescriptionCourseObj or ImageCourseObj))
                    || (obj is MapIssueCourseObj && obj.controlId.IsNone))
                .OrderBy(obj => obj is WhiteOutCourseObj ? 0 : 1).ToArray();
            if (objects.Length == 0)
                return;
            json.WriteStartArray("objects");
            foreach (CourseObj obj in objects)
                json.WriteStringValue(Draw(obj));
            json.WriteEndArray();
            if (forEditing) {
                json.WriteStartArray("objectIds");
                foreach (CourseObj obj in objects)
                    json.WriteNumberValue(obj.specialId.id);
                json.WriteEndArray();
            }
        }

        // Draw an object as it is on a printed course. Returns the key of the drawing in "drawings", which more courses can share.
        private string Draw(CourseObj obj)
        {
            if (!drawnObjects.TryGetValue((obj.controlId.id, obj.specialId.id), out List<(CourseObj, string, string)>? drawn))
                drawnObjects[(obj.controlId.id, obj.specialId.id)] = drawn = new List<(CourseObj, string, string)>();
            foreach ((CourseObj other, string otherKey, string otherDrawing) in drawn) {
                if (other.Equals(obj)) {
                    drawings.TryAdd(otherKey, otherDrawing);
                    return otherKey;
                }
            }

            CourseLayout layout = new CourseLayout();
            CmykColor color = SvgGraphicsTarget.CourseColor;
            layout.SetLayerColor(obj.layer, 0, "Course", color.Cyan, color.Magenta, color.Yellow, color.Black, false);
            layout.SetLayerColor(CourseLayer.Descriptions, 1, "Black", 0, 0, 0, 1, false);
            layout.AddCourseObject(obj);

            using SvgGraphicsTarget target = new SvgGraphicsTarget();
            Map map = layout.RenderToMap(new CourseLayout.MapRenderOptions());
            using (map.Write())
                map.Draw(target, new RectangleF(-100000, -100000, 200000, 200000), new RenderOptions { minResolution = 0.01F }, null);

            string drawing = target.ToJson();
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(drawing)), 0, 8);
            drawings.TryAdd(key, drawing);
            drawn.Add((obj, key, drawing));
            return key;
        }

        // Write the shapes of the symbols that descriptions of controls use, as SVG paths in a square from -100 to 100.
        // A shape without a width is filled.
        private void WriteSymbols(Utf8JsonWriter json)
        {
            HashSet<string> used = eventDB.AllControlPoints.Where(control => control.kind == ControlPointKind.Normal)
                .SelectMany(control => control.symbolIds).Where(id => id != null).ToHashSet();

            json.WriteStartObject("symbols");
            foreach (XElement symbol in allSymbols.Value) {
                string id = (string)symbol.Attribute("id")!;
                if (!used.Contains(id) || !IsInStandard(symbol))
                    continue;
                used.Remove(id);
                json.WritePropertyName(id);
                WriteSymbol(json, symbol);
            }
            json.WriteEndObject();
        }

        /// <summary>
        /// Writes the symbols that a description of a control can have.
        /// </summary>
        /// <returns>JSON array of { id, kind, name, shapes }, where the kind is a letter of the column.</returns>
        public string WriteAllSymbols()
        {
            using MemoryStream stream = new MemoryStream();
            using (Utf8JsonWriter json = new Utf8JsonWriter(stream)) {
                json.WriteStartArray();
                foreach (XElement symbol in allSymbols.Value.Where(IsInStandard)) {
                    string kind = (string)symbol.Attribute("kind")!;
                    if (kind.Length != 1 || kind[0] < 'C' || kind[0] > 'H')
                        continue;
                    string id = (string)symbol.Attribute("id")!;
                    json.WriteStartObject();
                    json.WriteString("id", id);
                    json.WriteString("kind", kind);
                    json.WriteString("name", symbolDB[id].GetName(Language));
                    json.WritePropertyName("shapes");
                    WriteSymbol(json, symbol);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        // Is a symbol in the standard of descriptions that the event uses?
        private bool IsInStandard(XElement symbol)
        {
            string? standards = (string?)symbol.Attribute("standard");
            return standards == null || standards.Split(',').Contains(symbolDB.Standard);
        }

        // Write the shapes of a symbol.
        private static void WriteSymbol(Utf8JsonWriter json, XElement symbol)
        {
            json.WriteStartArray();
            foreach (XElement shape in symbol.Elements().Where(element => element.Elements("point").Any())) {
                json.WriteStartObject();
                json.WriteString("path", GetPath(shape));
                if (shape.Attribute("thickness") is XAttribute thickness)
                    json.WriteNumber("width", (double)thickness);
                if ((string?)shape.Attribute("ends") == "flat")
                    json.WriteBoolean("flat", true);
                if ((string?)shape.Attribute("corners") == "sharp")
                    json.WriteBoolean("sharp", true);
                json.WriteEndObject();
            }
            json.WriteEndArray();
        }

        // Get the SVG path of a shape from symbols.xml. The Y axis points up there and down in SVG.
        private static string GetPath(XElement shape)
        {
            List<string> points = shape.Elements("point")
                .Select(point => FormattableString.Invariant($"{(double)point.Attribute("x")!} {-(double)point.Attribute("y")!}")).ToList();
            string rest = string.Join(" ", points.Skip(1));
            string name = shape.Name.LocalName;
            if (name.EndsWith("circle")) {
                double r = (double)shape.Attribute("radius")!;
                return FormattableString.Invariant($"M{points[0]}m{-r} 0a{r} {r} 0 1 0 {2 * r} 0a{r} {r} 0 1 0 {-2 * r} 0z");
            }
            return $"M{points[0]}{(name.EndsWith("beziers") ? "C" : "L")}{rest}{(name.EndsWith("polygon") ? "z" : "")}";
        }

        // Write the coordinates of a point into the current object.
        private static void WritePoint(Utf8JsonWriter json, PointF point)
        {
            json.WriteNumber("x", Round(point.X));
            json.WriteNumber("y", Round(point.Y));
        }

        // Round to 0.01 mm, which is 10 cm in the terrain on a 1:10 000 map.
        private static double Round(float value) => Math.Round(value, 2);
    }
}
