using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using NUnit.Framework;
using PurplePen;
using PurplePen.Graphics2D;
using PurplePen.Mcp;
using PurplePen.MapModel;

namespace PurplePenMcp.Tests
{
    using Symbol = PurplePen.MapModel.Symbol;

    /// <summary>
    /// Tests HiddenDetailFinder on small maps created by the tests. Circles have a radius of 3 around (0,0).
    /// </summary>
    [TestFixture]
    public class HiddenDetailFinderTests
    {
        private Map map = null!;
        private SymColor color = null!;
        private readonly Dictionary<string, SymDef> symdefs = new Dictionary<string, SymDef>();

        [SetUp]
        public void SetUp()
        {
            map = new Map(Services.TextMetricsProvider, null);
            symdefs.Clear();
            using (map.Write())
                color = map.AddColor("Black", 1, 0, 0, 0, 1, false);
            AddPoint("109", 50, 50);    // marks the map as ISOM 2017
        }

        [TearDown]
        public void TearDown()
        {
            map.Dispose();
        }

        // Add a dot with a diameter of 0.6 mm.
        private void AddPoint(string number, float x, float y)
        {
            using (map.Write()) {
                if (!symdefs.TryGetValue(number, out SymDef? symdef)) {
                    Glyph glyph = new Glyph();
                    glyph.AddFilledCircle(color, new PointF(0, 0), 0.6F);
                    glyph.ConstructionComplete();
                    symdef = symdefs[number] = new PointSymDef("Point " + number, number, glyph, false);
                    map.AddSymdef(symdef);
                }
                map.AddSymbol(new PointSymbol((PointSymDef)symdef, new PointF(x, y), 0, null));
            }
        }

        // Add a line 0.2 mm wide.
        private void AddLine(string number, params PointF[] points)
        {
            using (map.Write()) {
                if (!symdefs.TryGetValue(number, out SymDef? symdef)) {
                    symdef = symdefs[number] = new LineSymDef("Line " + number, number, color, 0.2F, LineJoinMode.Miter, LineCapMode.Flat);
                    map.AddSymdef(symdef);
                }
                map.AddSymbol(new LineSymbol((LineSymDef)symdef, new SymPath(points)));
            }
        }

        private List<HiddenDetail> UnderCircle(CircleGap[]? gaps = null)
        {
            using (map.Read())
                return new HiddenDetailFinder(map).FindUnderCircle(new CircleTarget(default, new PointF(0, 0), new float[] { 3 }, 0.35F, 1, 10000, gaps));
        }

        private List<HiddenDetail> UnderLeg(LegGap[]? gaps = null)
        {
            SymPath path = new SymPath(new PointF[] { new PointF(0, 0), new PointF(40, 0) });
            using (map.Read())
                return new HiddenDetailFinder(map).FindUnderLeg(new LegTarget(default, default, path, 0, 0.35F, 1, gaps));
        }

        [Test]
        public void PointUnderCircleIsCut()
        {
            AddPoint("204", 0, 3);

            HiddenDetail detail = UnderCircle().Single();
            Assert.That(detail.Recommended, Is.True);
            Assert.That((detail.Start + detail.Stop) / 2, Is.EqualTo(90).Within(1));
            // 0.6 mm dot, half of the line and the clearance on each side.
            Assert.That(detail.CutLength, Is.EqualTo(0.6 + 0.35 + 0.24).Within(0.1));
            Assert.That((detail.Stop - detail.Start) * Math.PI / 180 * 3, Is.EqualTo(detail.CutLength).Within(0.01));
        }

        [Test]
        public void PointEastOfCircleIsOneDetail()
        {
            AddPoint("204", 3, 0);

            HiddenDetail detail = UnderCircle().Single();
            Assert.That(((detail.Start + detail.Stop) / 2) % 360, Is.EqualTo(0).Within(1).Or.EqualTo(360).Within(1));
        }

        [Test]
        public void DetailsAwayFromCircleAreIgnored()
        {
            AddPoint("204", 0, 0);
            AddPoint("204", 0, 4);
            Assert.That(UnderCircle(), Is.Empty);
        }

        [Test]
        public void DetailInGapIsNotHidden()
        {
            AddPoint("204", 0, 3);
            Assert.That(UnderCircle(new CircleGap[] { new CircleGap(70, 110) }), Is.Empty);
        }

        [Test]
        public void ContoursAndCourseSymbolsAreIgnored()
        {
            AddLine("101", new PointF(-5, 3), new PointF(5, 3));
            AddPoint("703", 0, 3);
            Assert.That(UnderCircle(), Is.Empty);
        }

        [Test]
        public void CircleIsNeverCutAway()
        {
            for (int angle = 0; angle < 360; angle += 30)
                AddPoint("204", (float)(3 * Math.Cos(angle * Math.PI / 180)), (float)(3 * Math.Sin(angle * Math.PI / 180)));

            List<HiddenDetail> found = UnderCircle();
            Assert.That(found, Has.Count.EqualTo(12));
            Assert.That(found.Where(detail => detail.Recommended).Sum(detail => detail.Stop - detail.Start), Is.GreaterThan(50).And.LessThanOrEqualTo(100));
        }

        [Test]
        public void PointUnderLegIsCut()
        {
            AddPoint("204", 10, 0);

            HiddenDetail detail = UnderLeg().Single();
            Assert.That(detail.Recommended, Is.True);
            Assert.That((detail.Start + detail.Stop) / 2, Is.EqualTo(10).Within(0.1));
            Assert.That(UnderLeg(new LegGap[] { new LegGap(9, 2) }), Is.Empty);
        }

        [Test]
        public void PathIsCutOnlyWhereLegRunsAlong()
        {
            AddLine("505", new PointF(5, -5), new PointF(5, 5));
            AddLine("505", new PointF(20, 5), new PointF(20, 0), new PointF(23, 0), new PointF(23, 5));

            List<HiddenDetail> found = UnderLeg();
            Assert.That(found, Has.Count.EqualTo(2));
            Assert.That(found[0].Recommended, Is.True);
            Assert.That(found[0].Location.X, Is.EqualTo(21.5F).Within(0.2F));
            Assert.That(found[1].Recommended, Is.False);
        }

        [Test]
        public void LegIsNeverCutAway()
        {
            for (int x = 2; x < 40; x += 2)
                AddPoint("204", x, 0);

            Assert.That(UnderLeg().Where(detail => detail.Recommended).Sum(detail => detail.CutLength), Is.GreaterThan(4).And.LessThanOrEqualTo(8));
        }
    }
}
