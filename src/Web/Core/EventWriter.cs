using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace PurplePen.Web
{
    /// <summary>
    /// Writes an event as JSON for the web application. Everything is positioned the way Purple Pen draws it.
    /// Coordinates are in millimeters on the map, with the Y axis pointing up, and lengths of courses in meters.
    /// </summary>
    public class EventWriter
    {
        // The language of the web page.
        private const string Language = "sk";

        private readonly EventDB eventDB;
        private readonly SymbolDB symbolDB;
        private readonly Textifier textifier;

        /// <summary>
        /// Creates a writer.
        /// </summary>
        /// <param name="eventDB">The event to write.</param>
        public EventWriter(EventDB eventDB)
        {
            this.eventDB = eventDB;
            symbolDB = new SymbolDB(Util.GetFileInAppDirectory("symbols.xml"));
            symbolDB.Standard = eventDB.GetEvent().descriptionStandard;
            textifier = new Textifier(eventDB, symbolDB, Language);
        }

        /// <summary>
        /// Writes the event.
        /// </summary>
        /// <returns>JSON text.</returns>
        public string Write()
        {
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
                foreach (Id<Course> courseId in QueryEvent.SortedCourseIds(eventDB, true))
                    WriteCourse(json, courseId);
                json.WriteEndArray();
                WriteSymbols(json);
                json.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        // Write a course: its controls in order, the lines between them and the numbers.
        private void WriteCourse(Utf8JsonWriter json, Id<Course> courseId)
        {
            Course course = eventDB.GetCourse(courseId);
            CourseAppearance appearance = eventDB.GetEvent().courseAppearance;
            CourseView view = CourseView.CreateViewingCourseView(eventDB, new CourseDesignator(courseId));
            CourseLayout layout = new CourseLayout();
            CourseFormatter.FormatCourseToLayout(symbolDB, view, appearance, layout, CourseLayer.MainCourse);
            float ratio = view.CourseObjRatio(appearance);

            json.WriteStartObject();
            json.WriteNumber("id", courseId.id);
            json.WriteString("name", course.name);
            json.WriteString("kind", course.kind.ToString());
            json.WriteNumber("length", Math.Round(view.MaxTotalLength));
            if (course.climb >= 0)
                json.WriteNumber("climb", course.climb);
            json.WriteNumber("lineWidth", Round(NormalCourseAppearance.lineThickness * appearance.lineWidth * ratio));
            json.WriteNumber("numberHeight", Round(NormalCourseAppearance.controlNumberFontRoboto.EmHeight * ratio * appearance.numberHeight));

            WriteControls(json, view, layout);
            WriteLegs(json, view, layout);

            json.WriteStartArray("numbers");
            foreach (ControlNumberCourseObj number in layout.OfType<ControlNumberCourseObj>()) {
                json.WriteStartObject();
                json.WriteString("text", number.text);
                WritePoint(json, number.centerPoint);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }

        // Write the start, controls and finish. A control that is visited twice is written twice.
        private void WriteControls(Utf8JsonWriter json, CourseView view, CourseLayout layout)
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
                if (point != null) {
                    json.WriteNumber("radius", Round(point.ApparentRadius));
                    json.WriteNumber("angle", Round(point.orientation));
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
                json.WriteStartArray("lines");
                foreach (LineCourseObj line in leg) {
                    json.WriteStartObject();
                    json.WriteBoolean("flagged", line is FlaggedLegCourseObj);
                    json.WriteStartArray("points");
                    foreach (PointF point in line.path.FlattenedPoints) {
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

        // Write the shapes of the symbols that descriptions of controls use, as SVG paths in a square from -100 to 100.
        // A shape without a width is filled.
        private void WriteSymbols(Utf8JsonWriter json)
        {
            HashSet<string> used = eventDB.AllControlPoints.Where(control => control.kind == ControlPointKind.Normal)
                .SelectMany(control => control.symbolIds).Where(id => id != null).ToHashSet();

            json.WriteStartObject("symbols");
            foreach (XElement symbol in XDocument.Load(symbolDB.FileName).Root!.Elements("symbol")) {
                string id = (string)symbol.Attribute("id")!;
                string? standards = (string?)symbol.Attribute("standard");
                if (!used.Contains(id) || (standards != null && !standards.Split(',').Contains(symbolDB.Standard)))
                    continue;
                used.Remove(id);
                json.WriteStartArray(id);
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
            json.WriteEndObject();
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
