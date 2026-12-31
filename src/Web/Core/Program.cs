using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using PurplePen.Graphics2D;
using PurplePen.MapModel;
using SkiaSharp;

namespace PurplePen.Web
{
    /// <summary>
    /// Functions of Purple Pen that the web application calls. See App/src/core/worker.js.
    /// </summary>
    [SupportedOSPlatform("browser")]
    public static partial class Program
    {
        private static MapDisplay? mapDisplay;
        private static EventEditor? editor;
        private static EventCreator? creator;

        /// <summary>
        /// Does nothing. The web application calls the exported functions.
        /// </summary>
        public static void Main() { }

        /// <summary>
        /// Writes a file to the in-memory file system of the page.
        /// </summary>
        /// <param name="path">Path of the file. A relative path is relative to the application directory.</param>
        /// <param name="data">Contents of the file.</param>
        [JSExport]
        public static void WriteFile(string path, byte[] data)
        {
            string fullPath = Path.Combine(AppContext.BaseDirectory, path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllBytes(fullPath, data);
        }

        /// <summary>
        /// Registers the services that PurplePenCore needs. The fonts and symbols.xml must have been written before.
        /// </summary>
        [JSExport]
        public static void Initialize()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddSingleton<IGraphicsBitmapLoader, SkiaBitmapGraphicsLoader>();
            services.AddSingleton<IBitmapGraphicsTargetProvider, SkiaBitmapGraphicsTargetProvider>();
            services.AddSingleton<IFontLoader>(SkiaFontLoader.Instance);
            services.AddSingleton<ITextMetrics, Skia_TextMetrics>();
            services.AddSingleton<IFileLoaderProvider, SkiaFileLoaderProvider>();
            services.AddSingleton<IPdfLoadingStatus, NoPdfLoadingStatus>();
            Services.RegisterServiceProvider(services.BuildServiceProvider());
            FontDesc.InitializeFonts();
        }

        /// <summary>
        /// Reads a Purple Pen file.
        /// </summary>
        /// <param name="path">Path of a file written by WriteFile.</param>
        /// <returns>The event and its courses as JSON, see EventWriter.</returns>
        [JSExport]
        public static string ReadEvent(string path)
        {
            EventDB eventDB = new EventDB(new UndoMgr(1));
            eventDB.Load(Path.Combine(AppContext.BaseDirectory, path));
            return new EventWriter(eventDB).Write();
        }

        /// <summary>
        /// Reads a map to make a new event from it.
        /// </summary>
        /// <param name="path">Path of a file written by WriteFile.</param>
        /// <returns>The type, scale and resolution of the map as JSON, see EventCreator.</returns>
        [JSExport]
        public static string ReadMap(string path)
        {
            creator = null;
            creator = new EventCreator(Path.Combine(AppContext.BaseDirectory, path));
            return creator.WriteMap();
        }

        /// <summary>
        /// Cuts a rectangle out of an OCAD or OpenOrienteering Mapper map.
        /// </summary>
        /// <param name="path">Path of a file written by WriteFile. It doesn't change.</param>
        /// <param name="left">Left edge in millimeters.</param>
        /// <param name="bottom">Bottom edge. The Y axis points up.</param>
        /// <param name="right">Right edge.</param>
        /// <param name="top">Top edge.</param>
        /// <returns>The new map in the same format.</returns>
        [JSExport]
        public static byte[] CropMap(string path, double left, double bottom, double right, double top) =>
            EventCreator.CropMap(Path.Combine(AppContext.BaseDirectory, path), RectangleF.FromLTRB((float)left, (float)bottom, (float)right, (float)top));

        /// <summary>
        /// Makes a new event from the map that was read last.
        /// </summary>
        /// <param name="options">JSON text, see EventCreator.</param>
        /// <returns>The event as .ppen.</returns>
        [JSExport]
        public static byte[] CreateEvent(string options) => (creator ?? throw new InvalidOperationException("No map has been read.")).Create(options);

        /// <summary>
        /// Opens a Purple Pen file to change it. Only one can be open.
        /// </summary>
        /// <param name="path">Path of a file written by WriteFile.</param>
        /// <returns>The event as JSON for the editor, see EventWriter.</returns>
        [JSExport]
        public static string OpenEditor(string path)
        {
            editor = new EventEditor(Path.Combine(AppContext.BaseDirectory, path));
            return editor.Write();
        }

        /// <summary>
        /// Changes the open event.
        /// </summary>
        /// <param name="change">What to change, see EventEditor, or "undo" or "redo".</param>
        /// <returns>The event as JSON for the editor.</returns>
        [JSExport]
        public static string Edit(string change)
        {
            EventEditor open = editor ?? throw new InvalidOperationException("No event is open.");
            if (change == "undo")
                open.Undo();
            else if (change == "redo")
                open.Redo();
            else
                open.Edit(change);
            try {
                return open.Write();
            }
            catch {
                // The page didn't get it, so it can't stay.
                if (change == "undo")
                    open.Redo();
                else
                    open.Undo();
                throw;
            }
        }

        /// <summary>
        /// Gets the symbols for descriptions of controls in the open event, see EventWriter.
        /// </summary>
        /// <returns>JSON text.</returns>
        [JSExport]
        public static string GetSymbols() => (editor ?? throw new InvalidOperationException("No event is open.")).WriteAllSymbols();

        /// <summary>
        /// Gets the open event for a new version.
        /// </summary>
        /// <returns>The event as JSON, the same as from ReadEvent.</returns>
        [JSExport]
        public static string WriteVersion() => (editor ?? throw new InvalidOperationException("No event is open.")).WriteVersion();

        /// <summary>
        /// Gets the open event as .ppen.
        /// </summary>
        /// <returns>Contents of the file.</returns>
        [JSExport]
        public static byte[] SaveEditor() => (editor ?? throw new InvalidOperationException("No event is open.")).Save();

        /// <summary>
        /// Loads the map that RenderMap draws.
        /// </summary>
        /// <param name="path">Path of a file written by WriteFile.</param>
        /// <param name="mapType">Name of a MapType. PDF maps aren't supported in a web browser.</param>
        /// <param name="dpi">Resolution of a bitmap map; ignored for others.</param>
        /// <returns>Left, bottom, right and top of the map in millimeters.</returns>
        [JSExport]
        public static double[] LoadMap(string path, string mapType, double dpi)
        {
            MapDisplay newMapDisplay = new MapDisplay();
            newMapDisplay.SetMapFile(Enum.Parse<MapType>(mapType), Path.Combine(AppContext.BaseDirectory, path));
            if (newMapDisplay.MapType == MapType.Bitmap)
                newMapDisplay.Dpi = (float)dpi;
            newMapDisplay.AntiAlias = true;
            newMapDisplay.MapIntensity = 1.0F;
            mapDisplay = newMapDisplay;

            RectangleF bounds = newMapDisplay.MapBounds;
            return new double[] { bounds.Left, bounds.Top, bounds.Right, bounds.Bottom };
        }

        /// <summary>
        /// Draws a square part of the map, without courses.
        /// </summary>
        /// <param name="left">Left edge in millimeters.</param>
        /// <param name="top">Top edge in millimeters. The Y axis points up.</param>
        /// <param name="pixels">Width and height of the result in pixels.</param>
        /// <param name="pixelsPerMm">Resolution of the result.</param>
        /// <returns>Pixels in RGBA order, by rows from the top.</returns>
        [JSExport]
        public static byte[] RenderMap(double left, double top, int pixels, double pixelsPerMm)
        {
            if (mapDisplay == null)
                throw new InvalidOperationException("No map is loaded.");

            float size = (float)(pixels / pixelsPerMm);
            RectangleF rectangle = new RectangleF((float)left, (float)top - size, size, size);

            using SKBitmap bitmap = new SKBitmap(new SKImageInfo(pixels, pixels, SKColorType.Rgba8888, SKAlphaType.Premul));
            using Skia_Bitmap graphicsBitmap = new Skia_Bitmap(bitmap);
            mapDisplay.Draw(graphicsBitmap, Geometry.CreateInvertedRectangleTransform(rectangle, new RectangleF(0, 0, pixels, pixels)));
            return bitmap.GetPixelSpan().ToArray();
        }

        /// <summary>
        /// Shows nothing. Events with a PDF map can be read, but the web application then says that such maps aren't supported.
        /// </summary>
        private class NoPdfLoadingStatus : IPdfLoadingStatus
        {
            /// <summary>
            /// Called when a PDF starts loading.
            /// </summary>
            /// <param name="fileName">The PDF file.</param>
            /// <returns>True, to continue.</returns>
            public bool ShowLoadingStatus(string fileName) => true;

            /// <summary>
            /// Called when a PDF has been loaded.
            /// </summary>
            /// <param name="success">Whether it was loaded.</param>
            /// <param name="errorMessage">Error message, if it wasn't.</param>
            public void LoadingComplete(bool success, string errorMessage) { }
        }
    }
}
