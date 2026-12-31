using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PurplePen;
using PurplePen.Graphics2D;
using PurplePen.MapModel;
using PurplePen.Mcp;

namespace PurplePenMcp.Tests
{
    /// <summary>
    /// Tests of cutting a rectangle out of a map.
    /// </summary>
    [TestFixture]
    public class CropTests
    {
        private static readonly RectangleF square = new RectangleF(0, 0, 10, 10);

        private string folder = "";

        [SetUp]
        public void SetUp()
        {
            Program.InitializeServices();
            folder = Directory.CreateTempSubdirectory("PurplePenMcp").FullName;
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(folder, true);
        }

        private static PointF[] Points(params float[] coordinates)
        {
            return coordinates.Chunk(2).Select(pair => new PointF(pair[0], pair[1])).ToArray();
        }

        private static double AreaOf(SymPath path) => Math.Abs(path.Area());

        [Test]
        public void LineThatLeavesAndReturnsBecomesTwo()
        {
            List<SymPath> parts = MapCropper.CropLine(new SymPath(Points(5, 5, 15, 5, 15, 8, 5, 8)), square);
            Assert.That(parts.Select(part => part.Points), Is.EqualTo(new PointF[][] { Points(5, 5, 10, 5), Points(10, 8, 5, 8) }));
        }

        [Test]
        public void LineAcrossACornerOrOutside()
        {
            Assert.That(MapCropper.CropLine(new SymPath(Points(-5, 5, 5, 15)), square), Is.Empty);
            SymPath diagonal = MapCropper.CropLine(new SymPath(Points(-1, -1, 11, 11)), square).Single();
            Assert.That(diagonal.Points, Has.Length.EqualTo(2));
            Assert.That(diagonal.Length, Is.EqualTo(10 * MathF.Sqrt(2)).Within(0.001));
        }

        [Test]
        public void ClosedLineIsNotCutAtItsStart()
        {
            List<SymPath> parts = MapCropper.CropLine(new SymPath(Points(5, 5, 15, 5, 15, 8, 5, 8, 5, 5)), square);
            Assert.That(parts.Single().Points, Is.EqualTo(Points(10, 8, 5, 8, 5, 5, 10, 5)));
        }

        [Test]
        public void PointKindsAndGapsStay()
        {
            SymPath path = new SymPath(Points(-5, 5, 2, 5, 4, 5, 15, 5), new PointKind[] { PointKind.Normal, PointKind.Dash, PointKind.Corner, PointKind.Normal },
                                       new byte[] { 0, SymPath.MAIN_STARTSTOPFLAG, SymPath.DOUBLE_LEFT_STARTSTOPFLAG });
            SymPath part = MapCropper.CropLine(path, square).Single();
            Assert.That(part.Points, Is.EqualTo(Points(0, 5, 2, 5, 4, 5, 10, 5)));
            Assert.That(part.PointKinds, Is.EqualTo(new PointKind[] { PointKind.Normal, PointKind.Dash, PointKind.Corner, PointKind.Normal }));
            Assert.That(part.StartStopFlags, Is.EqualTo(new byte[] { 0, SymPath.MAIN_STARTSTOPFLAG, SymPath.DOUBLE_LEFT_STARTSTOPFLAG }));
        }

        [Test]
        public void CurveKeepsItsShape()
        {
            PointKind[] kinds = { PointKind.Normal, PointKind.BezierControl, PointKind.BezierControl, PointKind.Normal };
            SymPath curve = new SymPath(Points(2, 2, 4, 20, 8, 20, 9, 3), kinds);
            List<SymPath> parts = MapCropper.CropLine(curve, square);
            Assert.That(parts, Has.Count.EqualTo(2));
            Assert.That(parts[0].LastPoint.Y, Is.EqualTo(10));
            Assert.That(parts[1].FirstPoint.Y, Is.EqualTo(10));
            foreach (PointF point in parts.SelectMany(part => part.FlattenedPoints)) {
                Assert.That(curve.DistanceFromPoint(point), Is.LessThan(0.02));
                Assert.That(point.Y, Is.LessThan(10.001));
            }
        }

        [Test]
        public void AreaIsCutAtTheEdge()
        {
            // Around the whole square, over one side, a U whose arms are inside, and outside.
            Assert.That(AreaOf(MapCropper.CropArea(new SymPath(Points(-5, -5, 20, -5, 20, 20, -5, 20, -5, -5)), square)!), Is.EqualTo(100).Within(0.001));
            Assert.That(AreaOf(MapCropper.CropArea(new SymPath(Points(5, 2, 15, 2, 15, 4, 5, 4, 5, 2)), square)!), Is.EqualTo(10).Within(0.001));
            SymPath arms = MapCropper.CropArea(new SymPath(Points(5, 2, 15, 2, 15, 8, 5, 8, 5, 6, 12, 6, 12, 4, 5, 4, 5, 2)), square)!;
            Assert.That(AreaOf(arms), Is.EqualTo(20).Within(0.001));
            Assert.That(arms.IsClosedCurve, Is.True);
            Assert.That(MapCropper.CropArea(new SymPath(Points(11, 2, 15, 2, 15, 8, 11, 2)), square), Is.Null);
            Assert.That(MapCropper.CropArea(new SymPath(Points(10, 2, 15, 2, 15, 8, 10, 8, 10, 2)), square), Is.Null);
        }

        [Test]
        public void AreasThatLookEmptyStay()
        {
            PointKind[] kinds = { PointKind.Normal, PointKind.BezierControl, PointKind.BezierControl, PointKind.Normal };
            Assert.That(MapCropper.CropArea(new SymPath(Points(5, 5, 1, 11, 9, 11, 5, 5), kinds), square), Is.Not.Null);
            Assert.That(MapCropper.CropArea(new SymPath(Points(8, 2, 12, 6, 8, 6, 12, 2, 8, 2)), new RectangleF(0, 0, 20, 10)), Is.Not.Null);
        }

        [Test]
        public void CurveThatTouchesTheEdgeIsOutside()
        {
            PointKind[] kinds = { PointKind.Normal, PointKind.BezierControl, PointKind.BezierControl, PointKind.Normal };
            Assert.That(MapCropper.CropLine(new SymPath(Points(2, 13, 4, 9, 6, 9, 8, 13), kinds), square), Is.Empty);
        }

        [Test]
        public void NoBorderBetweenThePiecesOfAnArea()
        {
            SymPath arms = MapCropper.CropArea(new SymPath(Points(5, 2, 15, 2, 15, 8, 5, 8, 5, 6, 12, 6, 12, 4, 5, 4, 5, 2)), square)!;
            for (int i = 0; i < arms.Points.Length - 1; ++i) {
                bool alongEdge = arms.Points[i].X == 10 && arms.Points[i + 1].X == 10;
                Assert.That(arms.StartStopFlags[i], Is.EqualTo(alongEdge ? SymPath.MAIN_STARTSTOPFLAG : 0));
            }
        }

        [Test]
        public void HolesCanBeLargerThanTheOutlineOrFillTheMap()
        {
            using (Map map = new Map(Services.TextMetricsProvider, null)) {
                using (map.Write()) {
                    SymColor color = map.AddColor("black", 1, 0, 0, 0, 1, false);
                    AreaSymDef symdef = new AreaSymDef("area", "401", color, null);
                    map.AddSymdef(symdef);
                    SymPath Box(float left, float bottom, float right, float top) => new SymPath(Points(left, bottom, right, bottom, right, top, left, top, left, bottom));
                    map.AddSymbol(new AreaSymbol(symdef, new SymPathWithHoles(Box(20, 0, 25, 5), new SymPath[] { Box(5, 5, 30, 8) }), 0, new PointF()));
                    map.AddSymbol(new AreaSymbol(symdef, new SymPathWithHoles(Box(2, 2, 4, 4), new SymPath[] { Box(1, 1, 12, 5) }), 0, new PointF()));
                    map.AddSymbol(new AreaSymbol(symdef, new SymPathWithHoles(Box(-9, -9, 30, 30), new SymPath[] { Box(-5, -5, 20, 20) }), 0, new PointF()));
                }

                MapCropper.Result result = MapCropper.Crop(map, square);
                Assert.That(result, Is.EqualTo(new MapCropper.Result(1, 2, 0)));
                using (map.Read()) {
                    Assert.That(IsFilled(map, "401", new PointF(7, 6)), Is.True);
                    Assert.That(IsFilled(map, "401", new PointF(3, 3)), Is.False);
                    Assert.That(IsFilled(map, "401", new PointF(8, 3)), Is.True);
                    Assert.That(IsFilled(map, "401", new PointF(11, 6)), Is.False);
                }
            }
        }

        [TestCase("Marymoor.ocd", 0.3F, 0.3F, 0.3F, 0.3F)]
        [TestCase("crop/TeanawayClipped.ocd", 0.27F, 0.31F, 0.4F, 0.35F)]
        [TestCase("crop/NSeattleCollege.omap", 0.3F, 0.3F, 0.3F, 0.3F)]
        public void InsideOfTheMapIsTheSame(string name, float left, float top, float width, float height)
        {
            string original = Path.Combine(TestContext.CurrentContext.TestDirectory, "TestFiles", name), cropped = Path.Combine(folder, "cropped" + Path.GetExtension(name));
            RectangleF area, kept;
            using (Map map = Read(original))
            using (map.Read()) {
                RectangleF bounds = map.Bounds;
                area = new RectangleF(bounds.Width * left, bounds.Height * top, bounds.Width * width, bounds.Height * height);
                kept = new RectangleF(bounds.Left + area.Left, bounds.Bottom - area.Bottom, area.Width, area.Height);
            }
            MapCropper.Result result = EventSession.CropMapFile(original, area, cropped);
            Assert.That(result.Cut, Is.GreaterThan(5));
            Assert.That(result.Removed, Is.GreaterThan(50));

            using (Map before = Read(original), after = Read(cropped))
            using (before.Read())
            using (after.Read()) {
                Assert.That(after.MapScale, Is.EqualTo(before.MapScale));
                Assert.That(after.RealWorldCoords, Is.EqualTo(before.RealWorldCoords));

                // Nothing outside. Map files are precise to 0.01 mm.
                RectangleF allowed = RectangleF.Inflate(kept, 0.02F, 0.02F);
                foreach (LineLikeSymbol line in after.AllSymbols.OfType<LineLikeSymbol>().Where(line => !(line is LineTextSymbol)))
                    Assert.That(line.Path.FlattenedPoints.All(point => allowed.Contains(point)));
                foreach (AreaLikeSymbol cut in after.AllSymbols.OfType<AreaLikeSymbol>())
                    Assert.That(cut.Path.MainPath.FlattenedPoints.All(point => allowed.Contains(point)));

                Assert.That(after.AllSymbols.OfType<RectangleSymbol>().All(rectangle => allowed.Contains(rectangle.BoundingBox)));

                // Inside, the lines are as long as before and the areas cover the same places.
                float lengthBefore = before.AllSymbols.OfType<LineSymbol>().Sum(line => MapCropper.CropLine(line.Path, kept).Sum(part => part.Length));
                Assert.That(after.AllSymbols.OfType<LineSymbol>().Sum(line => line.Path.Length), Is.EqualTo(lengthBefore).Within(0.2).Percent);
                Random random = new Random(1);
                int covered = 0;
                for (int i = 0; i < 1000; ++i) {
                    PointF point = new PointF(kept.Left + kept.Width * random.NextSingle(), kept.Top + kept.Height * random.NextSingle());
                    string[] areasBefore = AreasAt(before, point), areasAfter = AreasAt(after, point);
                    covered += areasBefore.Length;
                    Assert.That(areasAfter, Is.EqualTo(areasBefore), point.ToString());
                }
                Assert.That(covered, Is.GreaterThan(100));
            }
        }

        [Test]
        public void EncryptedMapIsRefused()
        {
            string original = Path.Combine(TestContext.CurrentContext.TestDirectory, "TestFiles", "Marymoor.ocd"), encrypted = Path.Combine(folder, "encrypted.ocd");
            InputOutput.EncryptFile(original, encrypted);
            Assert.Throws<ToolException>(() => EventSession.CropMapFile(encrypted, new RectangleF(50, 50, 50, 50), Path.Combine(folder, "cropped.ocd")));
            Assert.That(File.Exists(Path.Combine(folder, "cropped.ocd")), Is.False);
        }

        // Get the ids of the area symbols at a point.
        private static string[] AreasAt(Map map, PointF point)
        {
            return map.AllSymbols.OfType<AreaSymbol>().Where(area => IsFilled(area, point)).Select(area => area.Definition.SymbolId).Order().ToArray();
        }

        private static bool IsFilled(Map map, string symbolId, PointF point) => AreasAt(map, point).Contains(symbolId);

        // The outline and all holes together are filled by the even-odd rule.
        private static bool IsFilled(AreaSymbol area, PointF point)
        {
            if (!area.BoundingBox.Contains(point))
                return false;
            bool inside = false;
            foreach (SymPath ring in area.Path.Holes == null ? new SymPath[] { area.Path.MainPath } : area.Path.Holes.Prepend(area.Path.MainPath)) {
                PointF[] points = ring.FlattenedPoints;
                for (int i = 0; i < points.Length; ++i) {
                    PointF start = points[i], end = points[(i + 1) % points.Length];
                    if ((start.Y > point.Y) != (end.Y > point.Y) && point.X < start.X + (point.Y - start.Y) * (end.X - start.X) / (end.Y - start.Y))
                        inside = !inside;
                }
            }
            return inside;
        }

        private static Map Read(string fileName)
        {
            Map map = new Map(Services.TextMetricsProvider, Services.FileLoaderProvider.GetFileLoaderForDirectory(Path.GetDirectoryName(fileName)));
            InputOutput.ReadFile(fileName, map);
            return map;
        }
    }
}
