using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PurplePen.Graphics2D;
using PurplePen.MapModel;

namespace PurplePen.Web
{
    /// <summary>
    /// Changes an event the way the user interface of Purple Pen does, with undo. A change is JSON with the name of an operation in "op"
    /// and its parameters: IDs, coordinates in millimeters on the map with the Y axis pointing up, and texts.
    /// </summary>
    public class EventEditor
    {
        /// <summary>
        /// Something that can't be done, with a reason that the web application translates.
        /// </summary>
        public class EditException : Exception
        {
            /// <summary>
            /// Creates the exception.
            /// </summary>
            /// <param name="reason">Name of the reason, see App/src/lib/editor.svelte.js.</param>
            public EditException(string reason) : base("edit:" + reason) { }
        }

        private const int CommandCookie = 1;
        private const int MaxUndo = 200;

        // The map can't be changed here, so its name and place on the disk of the user are written back as they were.
        private static readonly Regex mapElement = new Regex("<map\\b[^>]*>[^<]*</map>");

        private readonly UndoMgr undoMgr = new UndoMgr(MaxUndo);
        private readonly EventDB eventDB;
        private readonly EventWriter writer;
        private readonly string fileName;
        private readonly string originalMap;

        // The control that a change has added, or moved in the course.
        private Id<ControlPoint> addedControl;
        private Id<CourseControl> addedCourseControl;
        private Id<Course> addedCourse;
        private Id<Special> addedSpecial;

        /// <summary>
        /// Opens an event.
        /// </summary>
        /// <param name="fileName">Full path of the .ppen file.</param>
        public EventEditor(string fileName)
        {
            this.fileName = fileName;
            eventDB = new EventDB(undoMgr);
            eventDB.Load(fileName);
            eventDB.Validate();
            undoMgr.Clear();
            writer = new EventWriter(eventDB);
            originalMap = mapElement.Match(File.ReadAllText(fileName)).Value;
        }

        /// <summary>
        /// Gets the event as .ppen.
        /// </summary>
        /// <returns>Contents of the file.</returns>
        public byte[] Save()
        {
            eventDB.Save(fileName);
            string text = File.ReadAllText(fileName);
            if (originalMap != "")
                text = mapElement.Replace(text, match => originalMap, 1);
            return Encoding.UTF8.GetBytes(text);
        }

        /// <summary>
        /// Gets the event as JSON for the editor, see EventWriter.
        /// </summary>
        /// <returns>JSON text.</returns>
        public string Write() => writer.Write(WriteState);

        /// <summary>
        /// Gets the event as JSON without what only the editor needs, for a new version.
        /// </summary>
        /// <returns>JSON text.</returns>
        public string WriteVersion() => new EventWriter(eventDB).Write();

        /// <summary>
        /// Gets the symbols for descriptions of controls, see EventWriter.
        /// </summary>
        /// <returns>JSON text.</returns>
        public string WriteAllSymbols() => writer.WriteAllSymbols();

        /// <summary>
        /// Takes back the last change.
        /// </summary>
        public void Undo()
        {
            ClearAdded();
            if (undoMgr.CanUndo)
                undoMgr.Undo();
        }

        /// <summary>
        /// Does again what was taken back.
        /// </summary>
        public void Redo()
        {
            ClearAdded();
            if (undoMgr.CanRedo)
                undoMgr.Redo();
        }

        /// <summary>
        /// Makes a change. When it fails, the event stays as it was.
        /// </summary>
        /// <param name="json">The change, see the class.</param>
        public void Edit(string json)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement change = document.RootElement;
            string op = change.GetProperty("op").GetString()!;
            ClearAdded();
            undoMgr.BeginCommand(CommandCookie, op);
            try {
                Apply(op, change);
                eventDB.Validate();
            }
            catch {
                undoMgr.Rollback();
                ClearAdded();
                throw;
            }
            undoMgr.EndCommand(CommandCookie);
        }

        // Forget what the previous change has added.
        private void ClearAdded()
        {
            addedControl = Id<ControlPoint>.None;
            addedCourseControl = Id<CourseControl>.None;
            addedCourse = Id<Course>.None;
            addedSpecial = Id<Special>.None;
        }

        // Write what can be undone and what was added.
        private void WriteState(Utf8JsonWriter json)
        {
            if (undoMgr.CanUndo)
                json.WriteString("undo", undoMgr.UndoName);
            if (undoMgr.CanRedo)
                json.WriteString("redo", undoMgr.RedoName);
            json.WriteStartObject("added");
            if (addedControl.IsNotNone)
                json.WriteNumber("control", addedControl.id);
            if (addedCourseControl.IsNotNone)
                json.WriteNumber("courseControl", addedCourseControl.id);
            if (addedCourse.IsNotNone)
                json.WriteNumber("course", addedCourse.id);
            if (addedSpecial.IsNotNone)
                json.WriteNumber("special", addedSpecial.id);
            json.WriteEndObject();
        }

        // Make a change inside of a command.
        private void Apply(string op, JsonElement change)
        {
            switch (op) {
            case "moveControl":
                ChangeEvent.ChangeControlLocation(eventDB, GetControlId(change), GetPoint(change));
                break;
            case "moveNumber":
                MoveNumber(change);
                break;
            case "addControl":
                AddControl(change);
                break;
            case "removeFromCourse":
                ChangeEvent.RemoveCourseControl(eventDB, GetCourseId(change), GetCourseControlId(change));
                break;
            case "deleteControl":
                ChangeEvent.RemoveControl(eventDB, GetControlId(change));
                break;
            case "moveInCourse":
                MoveInCourse(change);
                break;
            case "separateControl":
                SeparateControl(change);
                break;
            case "changeCode":
                ChangeCode(change);
                break;
            case "changeSymbol":
                ChangeEvent.ChangeDescriptionSymbol(eventDB, GetControlId(change), GetInt(change, "index"), GetText(change, "symbol"));
                break;
            case "changeSize":
                ChangeEvent.ChangeColumnFText(eventDB, GetControlId(change), GetText(change, "text"));
                break;
            case "rotateControl":
                ChangeEvent.ChangeControlOrientation(eventDB, GetControlId(change), GetFloat(change, "angle"));
                break;
            case "changeExchange":
                ChangeEvent.ChangeControlExchange(eventDB, GetCourseControlId(change), Enum.Parse<MapExchangeType>(GetText(change, "exchange")!));
                break;
            case "changePoints":
                ChangeEvent.ChangeScore(eventDB, GetCourseControlId(change), Math.Clamp(GetInt(change, "points"), 0, 999));
                break;
            case "addControlGap":
            case "removeControlGap":
                ChangeControlGap(change, op == "addControlGap");
                break;
            case "changeTitle":
                ChangeEvent.ChangeEventTitle(eventDB, GetText(change, "title")!);
                break;
            case "renumber":
                ChangeEvent.ChangeAutoNumbering(eventDB, GetInt(change, "first"), eventDB.GetEvent().disallowInvertibleCodes);
                ChangeEvent.AutoRenumberControls(eventDB);
                break;
            case "addCourse":
                AddCourse(change);
                break;
            case "duplicateCourse":
                addedCourse = ChangeEvent.DuplicateCourse(eventDB, GetCourseId(change), GetCourseName(change, Id<Course>.None));
                break;
            case "renameCourse":
                ChangeEvent.ChangeCourseName(eventDB, GetCourseId(change), GetCourseName(change, GetCourseId(change)));
                break;
            case "changeClimb":
                ChangeEvent.ChangeCourseClimb(eventDB, GetCourseId(change), change.GetProperty("climb").ValueKind == JsonValueKind.Null ? -1 : GetFloat(change, "climb"));
                break;
            case "deleteCourse":
                ChangeEvent.DeleteCourse(eventDB, GetCourseId(change));
                break;
            case "sortCourse":
                SortCourse(change);
                break;
            case "addBend":
                ChangeEvent.AddLegBend(eventDB, GetId<ControlPoint>(change, "from"), GetId<ControlPoint>(change, "to"), GetPoint(change));
                break;
            case "moveBend":
                ChangeEvent.MoveLegBend(eventDB, GetId<ControlPoint>(change, "from"), GetId<ControlPoint>(change, "to"), GetBend(change), GetPoint(change));
                break;
            case "removeBend":
                ChangeEvent.RemoveLegBend(eventDB, GetId<ControlPoint>(change, "from"), GetId<ControlPoint>(change, "to"), GetBend(change));
                break;
            case "changeFlagging":
                ChangeEvent.ChangeFlagging(eventDB, GetId<ControlPoint>(change, "from"), GetId<ControlPoint>(change, "to"), Enum.Parse<FlaggingKind>(GetText(change, "flagging")!));
                break;
            case "addLegGap":
                AddLegGap(change);
                break;
            case "removeLegGap":
                ChangeEvent.RemoveLegGap(eventDB, GetId<ControlPoint>(change, "from"), GetId<ControlPoint>(change, "to"), GetPoint(change));
                break;
            case "addSpecial":
                AddSpecial(change);
                break;
            case "changeSpecial":
                ChangeEvent.ChangeSpecialLocations(eventDB, GetId<Special>(change, "special"), GetPoints(change));
                break;
            case "rotateSpecial":
                ChangeEvent.ChangeSpecialOrientation(eventDB, GetId<Special>(change, "special"), GetFloat(change, "angle"));
                break;
            case "changeText":
                Special text = eventDB.GetSpecial(GetId<Special>(change, "special"));
                ChangeEvent.ChangeSpecialText(eventDB, GetId<Special>(change, "special"), GetText(change, "text")!, text.fontName, text.fontBold, text.fontItalic, text.color, text.fontHeight);
                break;
            case "changeSpecialCourses":
                ChangeSpecialCourses(change);
                break;
            case "deleteSpecial":
                ChangeEvent.DeleteSpecial(eventDB, GetId<Special>(change, "special"));
                break;
            default:
                throw new ArgumentException($"Unknown operation {op}.");
            }
        }

        // Show an object on a course or hide it there. "course" is missing for all controls. It stays on the same parts of the other courses.
        private void ChangeSpecialCourses(JsonElement change)
        {
            Id<Special> specialId = GetId<Special>(change, "special");
            Special special = eventDB.GetSpecial(specialId);
            Id<Course> courseId = GetCourseId(change);
            CourseDesignator changed = courseId.IsNone ? CourseDesignator.AllControls : new CourseDesignator(courseId);
            IEnumerable<CourseDesignator> courses = special.allCourses
                ? QueryEvent.SortedCourseIds(eventDB, true).Select(id => new CourseDesignator(id)).Append(CourseDesignator.AllControls)
                : special.courses;
            courses = courses.Where(designator => designator.IsAllControls != changed.IsAllControls || designator.CourseId != courseId);
            if (change.GetProperty("shown").GetBoolean())
                courses = courses.Append(changed);
            CourseDesignator[] displayed = courses.ToArray();
            if (displayed.Length == 0)
                throw new EditException("noCourse");
            ChangeEvent.ChangeDisplayedCourses(eventDB, specialId, displayed);
        }

        // Move the number of a control. On the circle, it returns to where Purple Pen puts it.
        private void MoveNumber(JsonElement change)
        {
            Id<ControlPoint> controlId = GetControlId(change);
            Id<CourseControl> courseControlId = GetId<CourseControl>(change, "courseControl");
            PointF location = GetPoint(change);
            PointF center = eventDB.GetControl(controlId).location;
            CourseAppearance appearance = eventDB.GetEvent().courseAppearance;
            bool isCustom = Geometry.Distance(center, location) > appearance.ControlCircleOutsideDiameter / 2 * GetView(change).CourseObjRatio(appearance);
            if (courseControlId.IsNone)
                ChangeEvent.ChangeAllControlsCodeLocation(eventDB, controlId, isCustom, Geometry.Angle(center, location));
            else
                ChangeEvent.ChangeNumberLocation(eventDB, courseControlId, isCustom, location);
        }

        // Add a new control ("kind", "x" and "y") or an existing one ("control") to a course, or a new one only to all controls. It goes after the
        // course control "after", between it and "before", or else into the closest leg.
        private void AddControl(JsonElement change)
        {
            Id<ControlPoint> controlId = GetId<ControlPoint>(change, "control");
            if (controlId.IsNone) {
                ControlPointKind newKind = Enum.Parse<ControlPointKind>(GetText(change, "kind")!);
                string? code = newKind == ControlPointKind.Normal ? QueryEvent.NextUnusedControlCode(eventDB) : null;
                controlId = ChangeEvent.AddControlPoint(eventDB, newKind, code, GetPoint(change), 0);
                if (newKind == ControlPointKind.Finish)
                    ChangeEvent.ChangeDescriptionSymbol(eventDB, controlId, 0, "14.3");     // Navigate to the finish.
                else if (newKind == ControlPointKind.CrossingPoint)
                    ChangeEvent.ChangeDescriptionSymbol(eventDB, controlId, 0, "13.3");     // Mandatory crossing point.
            }
            addedControl = controlId;

            Id<Course> courseId = GetCourseId(change);
            if (courseId.IsNone)
                return;
            ControlPoint control = eventDB.GetControl(controlId);
            if (control.kind == ControlPointKind.Start)
                addedCourseControl = ChangeEvent.AddStartOrMapIssueToCourse(eventDB, controlId, courseId, true);
            else if (control.kind == ControlPointKind.Finish)
                addedCourseControl = ChangeEvent.AddFinishToCourse(eventDB, controlId, courseId, true);
            else {
                CourseDesignator designator = new CourseDesignator(courseId);
                Id<CourseControl> first = GetId<CourseControl>(change, "after");
                Id<CourseControl> second = GetId<CourseControl>(change, "before");
                LegInsertionLoc place = LegInsertionLoc.Normal;
                if (first.IsNone) {
                    QueryEvent.LegInfo leg = QueryEvent.FindClosestLeg(eventDB, designator, control.location);
                    first = leg.courseControlId1;
                    second = leg.courseControlId2;
                }
                QueryEvent.FindControlInsertionPoint(eventDB, designator, ref first, ref second, ref place);
                CheckNotRepeated(controlId, first, second);
                if (eventDB.GetCourse(courseId).kind == CourseKind.Score && QueryEvent.CourseUsesControl(eventDB, designator, controlId))
                    throw new EditException("repeated");
                addedCourseControl = ChangeEvent.AddCourseControl(eventDB, controlId, courseId, first, second, place);
                if (control.kind == ControlPointKind.MapExchange)
                    ChangeEvent.ChangeControlExchange(eventDB, addedCourseControl, MapExchangeType.Exchange);
            }
        }

        // A control can't be next to itself.
        private void CheckNotRepeated(Id<ControlPoint> controlId, params Id<CourseControl>[] neighbors)
        {
            if (neighbors.Any(id => id.IsNotNone && eventDB.GetCourseControl(id).control == controlId))
                throw new EditException("repeated");
        }

        // Move a control by "offset" places in the order of a course.
        private void MoveInCourse(JsonElement change)
        {
            Id<Course> courseId = GetCourseId(change);
            Id<CourseControl> moved = GetCourseControlId(change);
            if (QueryEvent.HasVariations(eventDB, courseId))
                throw new EditException("variations");

            List<Id<CourseControl>> order = QueryEvent.EnumCourseControlIds(eventDB, new CourseDesignator(courseId)).ToList();
            int index = order.IndexOf(moved);
            order.RemoveAt(index);
            int target = index + GetInt(change, "offset");
            bool isFixed(Id<CourseControl> id) => eventDB.GetControl(eventDB.GetCourseControl(id).control).kind is ControlPointKind.Start or ControlPointKind.Finish or ControlPointKind.MapIssue;
            if (target < 0 || target > order.Count || isFixed(moved) || (target > index ? isFixed(order[target - 1]) : isFixed(order[target])))
                throw new EditException("order");

            Id<CourseControl> before = target > 0 ? order[target - 1] : Id<CourseControl>.None;
            Id<CourseControl> after = target < order.Count ? order[target] : Id<CourseControl>.None;
            CourseControl old = eventDB.GetCourseControl(moved);
            CheckNotRepeated(old.control, before, after);
            MapExchangeType exchange = !old.exchange ? MapExchangeType.None : old.exchangeIsFlip ? MapExchangeType.MapFlip : MapExchangeType.Exchange;
            addedControl = old.control;
            addedCourseControl = ChangeEvent.MoveControlInCourse(eventDB, courseId, moved, before, after, LegInsertionLoc.Normal);
            ChangeEvent.ChangeControlExchange(eventDB, addedCourseControl, exchange);
        }

        // Give a course its own copy of a control that other courses use too.
        private void SeparateControl(JsonElement change)
        {
            Id<ControlPoint> controlId = GetControlId(change);
            ControlPoint copy = (ControlPoint)eventDB.GetControl(controlId).Clone();
            if (copy.kind == ControlPointKind.Normal)
                copy.code = QueryEvent.NextUnusedControlCode(eventDB);
            addedControl = eventDB.AddControlPoint(copy);
            ChangeEvent.ReplaceControlInCourse(eventDB, GetCourseId(change), controlId, addedControl);
        }

        // Change the code of a control. Two controls can't have the same one.
        private void ChangeCode(JsonElement change)
        {
            string code = GetText(change, "code") ?? "";
            if (!QueryEvent.IsLegalControlCode(code, out string _))
                throw new EditException("code");
            Id<ControlPoint> other = QueryEvent.FindCode(eventDB, code);
            if (other.IsNotNone && other != GetControlId(change))
                throw new EditException("codeInUse");
            ChangeEvent.ChangeCode(eventDB, GetControlId(change), code);
        }

        // Cut the circle of a control in the direction of a point, or close the cut there.
        private void ChangeControlGap(JsonElement change, bool add)
        {
            Id<ControlPoint> controlId = GetControlId(change);
            PointF point = GetPoint(change);
            PointF center = eventDB.GetControl(controlId).location;
            double angle = Math.Atan2(point.Y - center.Y, point.X - center.X);
            float scale = GetView(change).CircleGapScale(eventDB.GetEvent().courseAppearance);
            CircleGap[] gaps = QueryEvent.GetControlGaps(eventDB, controlId, scale);
            ChangeEvent.ChangeControlGaps(eventDB, controlId, scale, add ? ChangeEvent.AddGap(gaps, angle) : ChangeEvent.RemoveGap(gaps, angle));
        }

        // Cut 2 mm out of a leg around a point.
        private void AddLegGap(JsonElement change)
        {
            Id<ControlPoint> from = GetId<ControlPoint>(change, "from");
            Id<ControlPoint> to = GetId<ControlPoint>(change, "to");
            SymPath path = QueryEvent.GetLegPath(eventDB, from, to);
            path.DistanceFromPoint(GetPoint(change), out PointF onPath);
            float distance = path.LengthToPoint(onPath);
            LegGap[] gaps = LegGap.AddGap(path, QueryEvent.GetLegGaps(eventDB, from, to), path.PointAtLength(Math.Max(distance - 1, 0)), path.PointAtLength(Math.Min(distance + 1, path.Length)));
            ChangeEvent.ChangeLegGaps(eventDB, from, to, gaps);
        }

        // Add a course with the common start and finish, if there is only one of them.
        private void AddCourse(JsonElement change)
        {
            CourseKind kind = Enum.Parse<CourseKind>(GetText(change, "kind")!);
            bool isScore = kind == CourseKind.Score;
            addedCourse = ChangeEvent.CreateCourse(eventDB, kind, GetCourseName(change, Id<Course>.None), isScore ? ControlLabelKind.CodeAndScore : ControlLabelKind.Sequence,
                isScore ? 0 : -1, null, eventDB.GetEvent().mapScale, -1, null, DescriptionKind.Symbols, 1, true, false);
        }

        // Move a course by "offset" places in the order of courses.
        private void SortCourse(JsonElement change)
        {
            List<Id<Course>> order = QueryEvent.SortedCourseIds(eventDB, true).ToList();
            Id<Course> moved = GetCourseId(change);
            int index = order.IndexOf(moved);
            int target = index + GetInt(change, "offset");
            if (target < 0 || target >= order.Count)
                throw new EditException("order");
            order.RemoveAt(index);
            order.Insert(target, moved);
            for (int i = 0; i < order.Count; ++i)
                ChangeEvent.ChangeCourseSortOrder(eventDB, order[i], i + 1);
        }

        // Add an area, a line, a text or another object to all courses.
        private void AddSpecial(JsonElement change)
        {
            SpecialKind kind = Enum.Parse<SpecialKind>(GetText(change, "kind")!);
            PointF[] points = GetPoints(change);
            switch (kind) {
            case SpecialKind.Line:
                addedSpecial = ChangeEvent.AddLineSpecial(eventDB, points, SpecialColor.UpperPurple, LineKind.Single, NormalCourseAppearance.lineThickness, 0, 0);
                break;
            case SpecialKind.Text:
                RectangleF rectangle = RectangleF.FromLTRB(Math.Min(points[0].X, points[1].X), Math.Min(points[0].Y, points[1].Y), Math.Max(points[0].X, points[1].X), Math.Max(points[0].Y, points[1].Y));
                addedSpecial = ChangeEvent.AddTextSpecial(eventDB, rectangle, GetText(change, "text")!, NormalCourseAppearance.fontNameTextSpecial, false, false, SpecialColor.UpperPurple, -1);
                break;
            default:
                addedSpecial = points.Length == 1 ? ChangeEvent.AddPointSpecial(eventDB, kind, points[0], 0) : ChangeEvent.AddLineAreaSpecial(eventDB, kind, points);
                break;
            }
        }

        // Get the course view that a change was made in, the one of all controls without "course".
        private CourseView GetView(JsonElement change)
        {
            Id<Course> courseId = GetCourseId(change);
            return CourseView.CreateViewingCourseView(eventDB, courseId.IsNone ? CourseDesignator.AllControls : new CourseDesignator(courseId));
        }

        // Get a name of a course that no other course has.
        private string GetCourseName(JsonElement change, Id<Course> except)
        {
            string name = (GetText(change, "name") ?? "").Trim();
            if (name == "")
                throw new EditException("courseName");
            if (eventDB.AllCourseIds.Any(id => id != except && eventDB.GetCourse(id).name == name))
                throw new EditException("courseNameInUse");
            return name;
        }

        // Get the bend "index" of a leg.
        private PointF GetBend(JsonElement change) =>
            eventDB.GetLeg(QueryEvent.FindLeg(eventDB, GetId<ControlPoint>(change, "from"), GetId<ControlPoint>(change, "to"))).bends[GetInt(change, "index")];

        // Read parameters of a change. An ID that isn't there is None.
        private static Id<T> GetId<T>(JsonElement change, string name) where T : StorableObject =>
            change.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? new Id<T>(value.GetInt32()) : Id<T>.None;
        private static Id<ControlPoint> GetControlId(JsonElement change) => GetId<ControlPoint>(change, "control");
        private static Id<CourseControl> GetCourseControlId(JsonElement change) => GetId<CourseControl>(change, "courseControl");
        private static Id<Course> GetCourseId(JsonElement change) => GetId<Course>(change, "course");
        private static int GetInt(JsonElement change, string name) => change.GetProperty(name).GetInt32();
        private static float GetFloat(JsonElement change, string name) => change.GetProperty(name).GetSingle();
        private static string? GetText(JsonElement change, string name) => change.GetProperty(name).GetString();
        private static PointF GetPoint(JsonElement change) => new PointF(GetFloat(change, "x"), GetFloat(change, "y"));

        // Read "points", which are x and y after each other.
        private static PointF[] GetPoints(JsonElement change) =>
            change.GetProperty("points").EnumerateArray().Select(value => value.GetSingle()).Chunk(2).Select(pair => new PointF(pair[0], pair[1])).ToArray();
    }
}
