using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using PurplePen.MapModel;

namespace PurplePen.Web
{
    /// <summary>
    /// Makes a new event from a map file, with courses that have no controls yet. Everything that isn't asked for is set as in the
    /// wizard of Purple Pen.
    /// </summary>
    public class EventCreator
    {
        private const int CommandCookie = 1;
        private const float MaxSprintScale = 5000;

        private readonly string mapFileName;
        private readonly MapType mapType;
        private readonly float mapScale;
        private readonly float mapDpi;
        private readonly RectangleF mapBounds;
        private readonly int? lowerPurpleLayer;

        /// <summary>
        /// Reads a map.
        /// </summary>
        /// <param name="mapFileName">Full path of the map file.</param>
        public EventCreator(string mapFileName)
        {
            this.mapFileName = mapFileName;
            if (!CoreMapUtil.ValidateMapFile(mapFileName, out mapScale, out mapDpi, out Size _, out mapBounds, out mapType, out lowerPurpleLayer, out string error))
                throw new InvalidDataException(error);
        }

        /// <summary>
        /// Gets what is known about the map.
        /// </summary>
        /// <returns>JSON with "type" (a name of MapType), "scale", which is 0 when the file doesn't have it, and "dpi" of a bitmap.</returns>
        public string WriteMap()
        {
            using MemoryStream stream = new MemoryStream();
            using (Utf8JsonWriter json = new Utf8JsonWriter(stream)) {
                json.WriteStartObject();
                json.WriteString("type", mapType.ToString());
                json.WriteNumber("scale", mapScale);
                json.WriteNumber("dpi", mapDpi);
                json.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        /// <summary>
        /// Makes the event.
        /// </summary>
        /// <param name="options">JSON with "title", "courses" (names in order), and "scale" and "dpi" of the map.</param>
        /// <returns>Contents of the .ppen file. It has to be in the same directory as the map.</returns>
        public byte[] Create(string options)
        {
            using JsonDocument document = JsonDocument.Parse(options);
            JsonElement root = document.RootElement;
            float scale = root.GetProperty("scale").GetSingle();
            float dpi = root.GetProperty("dpi").GetSingle();
            string[] courseNames = root.GetProperty("courses").EnumerateArray().Select(name => name.GetString()!).ToArray();

            Event ev = new Event();
            ev.title = root.GetProperty("title").GetString();
            ev.mapFileName = mapFileName;
            ev.mapType = mapType;
            ev.mapScale = scale;
            ev.mapDpi = dpi;
            ev.allControlsPrintScale = scale;
            ev.allControlsDescKind = DescriptionKind.Symbols;
            ev.firstControlCode = 31;
            ev.descriptionLangId = EventWriter.Language;
            ev.descriptionStandard = "2018";
            ev.printArea = GetPrintArea(dpi);
            SetAppearance(ev.courseAppearance, scale);

            UndoMgr undoMgr = new UndoMgr(1);
            EventDB eventDB = new EventDB(undoMgr);
            undoMgr.BeginCommand(CommandCookie, "create");
            eventDB.ChangeEvent(ev);
            foreach (string name in courseNames) {
                ChangeEvent.CreateCourse(eventDB, CourseKind.Normal, name, ControlLabelKind.Sequence, -1, null, scale, -1, null, DescriptionKind.Symbols, 1, true, false);
            }
            eventDB.Validate();
            undoMgr.EndCommand(CommandCookie);

            string fileName = Path.ChangeExtension(mapFileName, ".new.ppen");
            eventDB.Save(fileName);
            byte[] data = File.ReadAllBytes(fileName);
            File.Delete(fileName);
            return data;
        }

        // The page that courses are printed on, for the whole map.
        private PrintArea GetPrintArea(float dpi)
        {
            PrintArea printArea = new PrintArea { autoPrintArea = true, restrictToPageSize = true };
            if (mapType == MapType.Bitmap) {
                // The user could have changed the resolution.
                RectangleF bounds = new RectangleF(0, 0, mapBounds.Width * mapDpi / dpi, mapBounds.Height * mapDpi / dpi);
                MapUtil.GetExactPageSize(bounds, 1, out printArea.pageWidth, out printArea.pageHeight, out printArea.pageLandscape);
            }
            else
                CoreMapUtil.GetDefaultPageSize(mapBounds, 1, out printArea.pageWidth, out printArea.pageHeight, out printArea.pageMargins, out printArea.pageLandscape);
            return printArea;
        }

        // Sizes of symbols follow the standard for sprint maps or for the others, see Controller.InitialNewEvent.
        private void SetAppearance(CourseAppearance appearance, float scale)
        {
            appearance.mapStandard = scale <= MaxSprintScale ? "Spr2019" : "2017";
            appearance.itemScaling = scale >= 9500 && scale <= 15500 ? ItemScaling.RelativeTo15000 : ItemScaling.RelativeToMap;
            if (mapType == MapType.OCAD && lowerPurpleLayer.HasValue) {
                appearance.purpleColorBlend = PurpleColorBlend.UpperLowerPurple;
                appearance.mapLayerForLowerPurple = lowerPurpleLayer.Value;
            }
            else
                appearance.purpleColorBlend = PurpleColorBlend.Blend;
        }
    }
}
