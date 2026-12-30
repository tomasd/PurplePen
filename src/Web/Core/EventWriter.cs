using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace PurplePen.Web
{
    /// <summary>
    /// Writes an event as JSON for the web application. Everything is positioned the way Purple Pen draws it.
    /// Coordinates are in millimeters on the map, with the Y axis pointing up, and lengths of courses in meters.
    /// </summary>
    public class EventWriter
    {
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
            string language = eventDB.GetEvent().descriptionLangId ?? "";
            textifier = new Textifier(eventDB, symbolDB, symbolDB.HasLanguage(language) ? language : "en");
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
