using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using PurplePen;
using PurplePen.Graphics2D;
using PurplePen.Mcp;

namespace PurplePenMcp.Tests
{
    /// <summary>
    /// Tests adding and copying page layouts, on a copy of the Marymoor event.
    /// </summary>
    [TestFixture]
    public class LayoutTests
    {
        private static readonly Dictionary<string, string> noReplacements = new Dictionary<string, string>();

        private string folder = null!;
        private string imageFile = null!;
        private EventSession session = null!;
        private Id<Course>[] course = null!;

        [SetUp]
        public async Task SetUp()
        {
            folder = Directory.CreateTempSubdirectory("PurplePenMcp").FullName;
            foreach (string file in new string[] { "marymoor.ppen", "Marymoor.ocd" })
                File.Copy(TestFile(file), Path.Combine(folder, file));

            imageFile = Path.Combine(folder, "logo.png");
            using (Stream stream = File.Create(imageFile))
            using (PurplePen.Graphics2D.IGraphicsBitmap bitmap = Services.BitmapLoader.CreateEmptyBitmap(200, 100, Color.Red))
                bitmap.WriteToStream(PurplePen.Graphics2D.GraphicsBitmapFormat.PNG, stream, 100);

            session = await EventSession.OpenAsync(Path.Combine(folder, "marymoor.ppen"), new CreatedFiles());
            course = new Id<Course>[] { session.FindCourses(null)[0] };
            session.SetPrintAreas(course, PurplePenTools.ParsePaper("A3", 7), null, PrintAreaPosition.FitEach);
        }

        [TearDown]
        public void TearDown()
        {
            session.Dispose();
            Directory.Delete(folder, true);
        }

        private static string TestFile(string name)
        {
            return Path.Combine(TestContext.CurrentContext.TestDirectory, "TestFiles", name);
        }

        private LayoutObject[] Layout(Id<Course> id)
        {
            return session.GetLayout(id, null, out _);
        }

        [Test]
        public void AddedItemsAreWhereTheyShouldBeOnPaper()
        {
            int before = Layout(course[0]).Length;
            int added = session.AddLayout(course, new LayoutItem[] {
                new LayoutItem("text", 20, 15, Text: "Žltá mapa", SizePt: 20),
                new LayoutItem("image", 100, 20, Width: 30, File: imageFile),
                new LayoutItem("line", 20, 40, Width: 50, LineWidth: 5, Color: "0,0,0,1")
            });
            Assert.That(added, Is.EqualTo(3));

            LayoutObject[] objects = Layout(course[0]);
            Assert.That(objects.Length, Is.EqualTo(before + 3));
            LayoutObject text = objects.Single(item => item.Text == "Žltá mapa");
            Assert.That(text.X, Is.EqualTo(20).Within(0.2));
            Assert.That(text.Y, Is.EqualTo(15).Within(0.2));
            Assert.That(text.Height, Is.EqualTo(20 * 25.4 / 72 * 1.2).Within(1.5));
            LayoutObject image = objects.Single(item => item.Kind == "image" && item.Width is > 29.8 and < 30.2);
            Assert.That((image.X, image.Y, image.Height), Is.EqualTo((100.0, 20.0, 15.0)));

            session.Undo();
            Assert.That(Layout(course[0]).Length, Is.EqualTo(before));
        }

        [Test]
        public void TableHasACellForEachText()
        {
            session.AddLayout(course, new LayoutItem[] {
                new LayoutItem("table", 20, 20, Rows: new string[][] { new string[] { "Mapper", "A\nB" }, new string[] { "Scale", "1:10 000" } })
            });
            string?[] texts = Layout(course[0]).Where(item => item.Kind == "text").Select(item => item.Text).ToArray();
            Assert.That(texts, Is.SupersetOf(new string[] { "Mapper", "Scale", "1:10 000" }));
        }

        [Test]
        public void ItemsOutsideOfThePageAreRefused()
        {
            int before = Layout(course[0]).Length;
            LayoutItem[] items = { new LayoutItem("rectangle", 20, 20, 10, 10), new LayoutItem("text", 2, 2, Text: "x") };
            Assert.That(Assert.Throws<ToolException>(() => session.AddLayout(course, items))!.Message, Does.Contain("Nothing was changed"));
            Assert.That(Layout(course[0]).Length, Is.EqualTo(before));
        }

        [Test]
        public void RemoveLayoutRemovesOnlyThoseIds()
        {
            session.AddLayout(course, new LayoutItem[] { new LayoutItem("text", 20, 15, Text: "One"), new LayoutItem("text", 20, 30, Text: "Two") });
            session.RemoveLayout(new int[] { Layout(course[0]).Single(item => item.Text == "One").Id });
            Assert.That(Layout(course[0]).Select(item => item.Text), Does.Contain("Two").And.Not.Contain("One"));
            Assert.Throws<ToolException>(() => session.RemoveLayout(new int[] { 99999 }));
        }

        [Test]
        public void CopyFromEventKeepsDistanceFromNearestSides()
        {
            session.AddLayout(course, new LayoutItem[] {
                new LayoutItem("text", 10, 10, Text: "Title"),
                new LayoutItem("image", 380, 270, Width: 20, File: imageFile)
            });
            int[] ids = Layout(course[0]).Where(item => item.Text == "Title" || item.Kind == "image").Select(item => item.Id).ToArray();

            Id<Course>[] other = { session.FindCourses(null)[1] };
            session.SetPrintAreas(other, PurplePenTools.ParsePaper("A4", 7), PageOrientation(course[0]), PrintAreaPosition.FitEach);
            LayoutObject[] old = Layout(course[0]);
            session.GetLayout(course[0], null, out PrintedPage oldPage);
            session.CopyLayout(session, course[0], null, ids, new Dictionary<string, string> { ["Title"] = "New" }, other);

            LayoutObject[] copied = session.GetLayout(other[0], null, out PrintedPage page);
            LayoutObject title = copied.Single(item => item.Text == "New");
            Assert.That(title.X, Is.EqualTo(10).Within(0.3));
            LayoutObject image = copied.Single(item => item.Kind == "image"), oldImage = old.Single(item => item.Kind == "image");
            Assert.That(image.Width, Is.EqualTo(20).Within(0.1));
            Assert.That(page.Paper.Width - image.X, Is.EqualTo(oldPage.Paper.Width - oldImage.X).Within(0.3));
        }

        private bool? PageOrientation(Id<Course> id)
        {
            session.GetLayout(id, null, out PrintedPage page);
            return page.Paper.Width > page.Paper.Height;
        }

        [Test]
        public void CopyFromMapKeepsTextsAndTurnsTheRestIntoImages()
        {
            int before = Layout(course[0]).Length;
            session.CopyLayout(TestFile("layout/layout.ocd"), null, null, new Dictionary<string, string> { ["Hi There"] = "Nový názov" }, course, false, out _, out _);

            LayoutObject[] objects = Layout(course[0]);
            Assert.That(objects.Length, Is.GreaterThan(before));
            Assert.That(objects.Select(item => item.Text), Does.Contain("Nový názov").And.Not.Contain("Hi There"));
            Assert.That(objects.Any(item => item.Kind == "image"), Is.True);
        }

        [Test]
        public void UnknownReplacedTextIsRefused()
        {
            Dictionary<string, string> replace = new Dictionary<string, string> { ["Not there"] = "x" };
            int before = Layout(course[0]).Length;
            Assert.That(Assert.Throws<ToolException>(() => session.CopyLayout(TestFile("layout/layout.ocd"), null, null, replace, course, false, out _, out _))!.Message, Does.Contain("Hi There"));
            Assert.That(Layout(course[0]).Length, Is.EqualTo(before));
        }

        [Test]
        public void PrintScaleChangesSizeOnPaper()
        {
            double Size(float? printScale)
            {
                session.CopyLayout(TestFile("layout/layout.ocd"), null, printScale, noReplacements, course, false, out _, out _);
                double height = Layout(course[0]).Single(item => item.Text == "Hi There").Height;
                session.Undo();
                return height;
            }
            double normal = Size(null);
            Assert.That(normal, Is.GreaterThan(1));
            // The page is drawn at a smaller scale, so everything is smaller on paper.
            Assert.That(Size(30000) < normal, Is.True);
        }

        [Test]
        public void CenteredLayoutTextOfOcadIsAroundItsLocation()
        {
            EventSession.RenderMapFile(TestFile("layout/aligned.ocd"), null, 300, out _, out MapText[] texts);
            MapText centered = texts.Single(text => text.Text == "Centered");
            Assert.That(centered.X + centered.Width / 2, Is.EqualTo(171.4).Within(0.3));
        }

        [Test]
        public void LaterItemsCoverEarlierOnesOfAnyCustomColor()
        {
            // White is already used, so without another color the text would be drawn under the bars.
            session.AddLayout(course, new LayoutItem[] { new LayoutItem("text", 20, 60, Text: "White", Color: "0,0,0,0") });
            session.AddLayout(course, new LayoutItem[] {
                new LayoutItem("line", 20, 25, Width: 100, LineWidth: 14, Color: "0,0,0,1"),
                new LayoutItem("text", 25, 20, Text: "MMMMMMMMMM", SizePt: 28, Color: "0,0,0,0"),
                new LayoutItem("line", 20, 45, Width: 100, LineWidth: 14, Color: "1,1,0,0.8"),
                new LayoutItem("text", 25, 40, Text: "MMMMMMMMMM", SizePt: 28, Color: "0,0,0,0")
            });
            session.GetLayout(course[0], null, out PrintedPage page);
            foreach (float y in new float[] { 20, 40 }) {
                byte[] png = session.Render(course[0], null, page.ToMap(new RectangleF(25, y, 60, 10)), 600, false);
                using (PurplePen.Graphics2D.IGraphicsBitmap image = Services.BitmapLoader.ReadBitmapFromStream(new MemoryStream(png))) {
                    Color[] pixels = Enumerable.Range(0, image.PixelHeight).SelectMany(row => Enumerable.Range(0, image.PixelWidth).Select(x => image.GetPixel(x, row))).ToArray();
                    Assert.That(pixels.Count(pixel => pixel.GetBrightness() > 0.95) / (double)pixels.Length, Is.GreaterThan(0.1));
                    Assert.That(pixels.Count(pixel => pixel.GetBrightness() < 0.4) / (double)pixels.Length, Is.GreaterThan(0.3));
                }
            }
        }

        [Test]
        public void ReplacedTextKeepsItsCenterAndMustFit()
        {
            session.GetLayout(course[0], null, out PrintedPage page);
            session.AddLayout(course, new LayoutItem[] {
                new LayoutItem("text", 10, 10, Width: page.Paper.Width - 20, Text: "Short", Align: "center"),
                new LayoutItem("text", page.Paper.Width - 40, 30, Text: "Right")
            });
            int[] ids = Layout(course[0]).Where(item => item.Text is "Short" or "Right").Select(item => item.Id).ToArray();
            Id<Course>[] other = { session.FindCourses(null)[1] };
            session.SetPrintAreas(other, PurplePenTools.ParsePaper("A3", 7), PageOrientation(course[0]), PrintAreaPosition.FitEach);

            session.CopyLayout(session, course[0], null, ids, new Dictionary<string, string> { ["Short"] = "A much longer title" }, other);
            LayoutObject title = Layout(other[0]).Single(item => item.Text == "A much longer title");
            Assert.That(title.X + title.Width / 2, Is.EqualTo(page.Paper.Width / 2).Within(0.3));

            Assert.Throws<ToolException>(() => session.CopyLayout(session, course[0], null, ids, new Dictionary<string, string> { ["Right"] = new string('W', 200) }, other));
        }

        [Test]
        public void DescriptionsHaveTheSizeOfTheirBoxesAndAreUniquePerCourse()
        {
            Id<Course>[] courses = session.FindCourses(null).Take(2).ToArray();
            session.SetPrintAreas(courses, PurplePenTools.ParsePaper("A3", 7), null, PrintAreaPosition.FitEach);
            int[] before = courses.Select(id => Layout(id).Count(item => item.Kind == "descriptions")).ToArray();

            session.AddLayout(courses, new LayoutItem[] { new LayoutItem("descriptions", 10, 12, BoxSize: 5) });
            foreach (Id<Course> id in courses) {
                LayoutObject descriptions = Layout(id).Single(item => item.Kind == "descriptions");
                Assert.That((descriptions.X, descriptions.Y), Is.EqualTo((10.0, 12.0)));
                Assert.That(descriptions.Width, Is.EqualTo(13 * 5).Within(0.6));
                Assert.That(descriptions.Height, Is.GreaterThan(5 * 5));
            }

            session.AddLayout(courses.Take(1).ToArray(), new LayoutItem[] { new LayoutItem("descriptions", 30, 12, BoxSize: 6, DescriptionColumns: 2) });
            Assert.That(Layout(courses[0]).Single(item => item.Kind == "descriptions").X, Is.EqualTo(30));
            Assert.That(Layout(courses[1]).Single(item => item.Kind == "descriptions").X, Is.EqualTo(10));

            session.Undo();
            session.Undo();
            Assert.That(courses.Select(id => Layout(id).Count(item => item.Kind == "descriptions")), Is.EqualTo(before));
            Assert.Throws<ToolException>(() => session.AddLayout(courses, new LayoutItem[] { new LayoutItem("descriptions", 10, 280, BoxSize: 15) }));
        }

        [Test]
        public void CopiedDescriptionsKeepTheirBoxSize()
        {
            session.AddLayout(course, new LayoutItem[] { new LayoutItem("descriptions", 10, 12, BoxSize: 5) });
            int[] ids = { Layout(course[0]).Single(item => item.Kind == "descriptions").Id };
            Id<Course>[] other = { session.FindCourses(null)[1] };
            session.SetPrintAreas(other, PurplePenTools.ParsePaper("A3", 7), null, PrintAreaPosition.FitEach);
            session.CopyLayout(session, course[0], null, ids, noReplacements, other);
            Assert.That(Layout(other[0]).Single(item => item.Kind == "descriptions").Width, Is.EqualTo(13 * 5).Within(0.6));
            Assert.That(Layout(course[0]).Count(item => item.Kind == "descriptions"), Is.EqualTo(1));
        }

        [Test]
        public void BarAcrossThePageKeepsItsDistanceFromBothSides()
        {
            session.GetLayout(course[0], null, out PrintedPage oldPage);
            session.AddLayout(course, new LayoutItem[] {
                new LayoutItem("line", 10, 20, Width: oldPage.Paper.Width - 30, LineWidth: 14, Color: "0,0,0,1"),
                new LayoutItem("text", oldPage.Paper.Width - 60, 16, Text: "Scale", SizePt: 20, Color: "0,0,0,0")
            });
            int[] ids = Layout(course[0]).Where(item => item.Text == "Scale" || (item.Kind == "line" && item.X == 10 && item.Y == 20)).Select(item => item.Id).ToArray();
            Id<Course>[] other = { session.FindCourses(null)[1] };
            session.SetPrintAreas(other, PurplePenTools.ParsePaper("A4", 7), PageOrientation(course[0]), PrintAreaPosition.FitEach);
            HashSet<int> before = Layout(other[0]).Select(item => item.Id).ToHashSet();
            session.CopyLayout(session, course[0], null, ids, noReplacements, other);

            LayoutObject[] copied = session.GetLayout(other[0], null, out PrintedPage page).Where(item => !before.Contains(item.Id)).ToArray();
            LayoutObject bar = copied.Single(item => item.Kind == "line"), text = copied.Single(item => item.Kind == "text");
            Assert.That((bar.X, bar.Y), Is.EqualTo((10.0, 20.0)));
            Assert.That(page.Paper.Width - bar.X - bar.Width, Is.EqualTo(20).Within(0.3));
            Assert.That(page.Paper.Width - text.X, Is.EqualTo(60).Within(0.3));
            Assert.That(text.Y, Is.EqualTo(16).Within(0.2));
        }

        [Test]
        public void ObjectsCanBeMovedAndRemovedOnOneCourse()
        {
            Id<Course>[] courses = SharedPage("A3");
            session.AddLayout(courses, new LayoutItem[] { new LayoutItem("text", 20, 15, Text: "Logo") });
            int id = Layout(courses[0]).Single(item => item.Text == "Logo").Id;
            Assert.That(Layout(courses[1]).Single(item => item.Text == "Logo").Id, Is.EqualTo(id));

            session.MoveLayout(courses[0], null, id, 50, 40, true);
            LayoutObject moved = Layout(courses[0]).Single(item => item.Text == "Logo"), other = Layout(courses[1]).Single(item => item.Text == "Logo");
            Assert.That((moved.X, moved.Y, other.X, other.Y), Is.EqualTo((50.0, 40.0, 20.0, 15.0)));
            session.Undo();
            Assert.That(Layout(courses[0]).Single(item => item.Text == "Logo").X, Is.EqualTo(20));

            session.MoveLayout(courses[0], null, id, 50, 40, false);
            Assert.That(Layout(courses[1]).Single(item => item.Text == "Logo").X, Is.EqualTo(50));
            Assert.Throws<ToolException>(() => session.MoveLayout(courses[0], null, id, 1, 1, false));

            session.RemoveLayout(new int[] { id }, new Id<Course>[] { courses[0] });
            Assert.That(Layout(courses[0]).Any(item => item.Text == "Logo"), Is.False);
            Assert.That(Layout(courses[1]).Any(item => item.Text == "Logo"), Is.True);
            session.RemoveLayout(new int[] { id }, new Id<Course>[] { courses[1] });
            Assert.That(session.EventDB.IsSpecialPresent(new Id<Special>(id)), Is.False);
        }

        // Two courses with the same print scale and print area, which share the objects of their layout.
        private Id<Course>[] SharedPage(string paper)
        {
            Id<Course>[] courses = session.FindCourses(null).GroupBy(id => session.EventDB.GetCourse(id).printScale).First(group => group.Count() > 1).Take(2).ToArray();
            session.SetPrintAreas(courses, PurplePenTools.ParsePaper(paper, 7), null, PrintAreaPosition.Shared);
            return courses;
        }

        [TestCase("A3")]
        [TestCase("Letter")]
        [TestCase("200x250")]
        public void CoursesWithTheSamePrintAreaShareObjects(string paper)
        {
            foreach (float move in new float[] { 0, 3.3F, 7.7F }) {
                Id<Course>[] courses = session.FindCourses(null).GroupBy(id => session.EventDB.GetCourse(id).printScale).MaxBy(group => group.Count()).ToArray();
                session.SetPrintAreas(courses, PurplePenTools.ParsePaper(paper, 7), false, PrintAreaPosition.Shared, new SizeF(move, move));
                Assert.That(session.AddLayout(courses, new LayoutItem[] { new LayoutItem("text", 20, 15, Text: "Logo") }), Is.EqualTo(1));
            }
        }

        [Test]
        public void MoveIsRefusedIfTheObjectWouldLeaveAnotherCourse()
        {
            Id<Course>[] courses = SharedPage("A3");
            session.GetLayout(courses[0], null, out PrintedPage page);
            session.SetPrintAreas(new Id<Course>[] { courses[1] }, PurplePenTools.ParsePaper("A4", 7), PageOrientation(courses[0]), PrintAreaPosition.Shared);
            session.AddLayout(new Id<Course>[] { courses[0] }, new LayoutItem[] { new LayoutItem("text", page.Paper.Width / 2, page.Paper.Height / 2, Text: "Logo") });
            int id = Layout(courses[0]).Single(item => item.Text == "Logo").Id;
            Special shown = (Special)session.EventDB.GetSpecial(new Id<Special>(id)).Clone();
            Assert.That(shown.courses, Has.Length.EqualTo(1));

            // Show it on both courses.
            session.CopyLayout(session, courses[0], null, new int[] { id }, noReplacements, new Id<Course>[] { courses[1] });
            session.Undo();
            session.EventDB.GetSpecial(new Id<Special>(id)).courses = courses.Select(course => new CourseDesignator(course)).ToArray();
            Assert.That(Layout(courses[1]).Any(item => item.Id == id), Is.True);

            Assert.Throws<ToolException>(() => session.MoveLayout(courses[0], null, id, 10, 10, false));
            session.MoveLayout(courses[0], null, id, 10, 10, true);
            Assert.That(Layout(courses[1]).Any(item => item.Text == "Logo"), Is.True);
            Assert.That(Layout(courses[0]).Single(item => item.Text == "Logo").X, Is.EqualTo(10));
        }

        [Test]
        public void TextStaysAboveABarThatMovesOnOneCourse()
        {
            Id<Course>[] courses = SharedPage("A3");
            session.AddLayout(courses, new LayoutItem[] {
                new LayoutItem("line", 10, 20, Width: 200, LineWidth: 14, Color: "0,0,0,1"),
                new LayoutItem("text", 20, 16, Text: "Title", SizePt: 20, Color: "0,0,0,0")
            });
            session.MoveLayout(courses[0], null, Layout(courses[0]).Single(item => item.Kind == "line" && item.X == 10 && item.Y == 20).Id, 11, 20, true);
            foreach (Id<Course> shown in courses) {
                LayoutObject[] layout = Layout(shown);
                Assert.That(layout.Single(item => item.Text == "Title").Id, Is.GreaterThan(layout.Single(item => item.Kind == "line" && item.Y == 20 && item.Width == 200).Id));
            }
        }

        [Test]
        public void RemovingFromACourseThatDoesNotShowTheObjectIsRefused()
        {
            Id<Course>[] courses = SharedPage("A3");
            session.AddLayout(new Id<Course>[] { courses[0] }, new LayoutItem[] { new LayoutItem("text", 20, 15, Text: "Logo") });
            int id = Layout(courses[0]).Single(item => item.Text == "Logo").Id;
            Assert.Throws<ToolException>(() => session.RemoveLayout(new int[] { id }, new Id<Course>[] { courses[1] }));
            session.EventDB.GetSpecial(new Id<Special>(id)).allCourses = true;
            session.RemoveLayout(new int[] { id }, session.FindCourses(null));
            Assert.That(session.EventDB.IsSpecialPresent(new Id<Special>(id)), Is.False);
        }

        [Test]
        public void BarThatCannotShrinkIsRefused()
        {
            session.SetPrintAreas(course, PurplePenTools.ParsePaper("A3", 7), true, PrintAreaPosition.FitEach);
            session.AddLayout(course, new LayoutItem[] { new LayoutItem("line", 104, 20, Width: 212, LineWidth: 14) });
            int id = Layout(course[0]).Single(item => item.Kind == "line" && item.X == 104).Id;
            Id<Course>[] other = { session.FindCourses(null)[1] };
            session.SetPrintAreas(other, PurplePenTools.ParsePaper("A4", 7), false, PrintAreaPosition.FitEach);
            Assert.Throws<ToolException>(() => session.CopyLayout(session, course[0], null, new int[] { id }, noReplacements, other));
        }

        [Test]
        public void WhiteAreaAndTitleStayWithWhatTheyBelongTo()
        {
            session.SetPrintAreas(course, PurplePenTools.ParsePaper("A3", 7), false, PrintAreaPosition.FitEach);
            HashSet<int> old = Layout(course[0]).Select(item => item.Id).ToHashSet();
            session.AddLayout(course, new LayoutItem[] {
                new LayoutItem("white", 18, 228, Width: 60, Height: 14),
                new LayoutItem("text", 20, 232, Text: "Mapper"),
                new LayoutItem("rectangle", 80, 100, Width: 20, Height: 138),
                new LayoutItem("white", 8, 380, Width: 280, Height: 20),
                new LayoutItem("line", 10, 20, Width: 277, LineWidth: 14, Color: "0,0,0,1"),
                new LayoutItem("text", 20, 16, Text: "Title", SizePt: 20, Color: "0,0,0,0"),
                new LayoutItem("rectangle", 20, 30, Width: 20, Height: 180)
            });
            int[] ids = Layout(course[0]).Select(item => item.Id).Where(id => !old.Contains(id)).ToArray();
            Id<Course>[] other = { session.FindCourses(null)[1] };
            session.SetPrintAreas(other, PurplePenTools.ParsePaper("A4", 7), false, PrintAreaPosition.FitEach);
            HashSet<int> before = Layout(other[0]).Select(item => item.Id).ToHashSet();
            session.CopyLayout(session, course[0], null, ids, noReplacements, other);

            LayoutObject[] copied = Layout(other[0]).Where(item => !before.Contains(item.Id)).ToArray();
            LayoutObject mapper = copied.Single(item => item.Text == "Mapper"), white = copied.Single(item => item.Kind == "whiteout" && item.Height == 14), strip = copied.Single(item => item.Kind == "whiteout" && item.Height == 20);
            Assert.That(mapper.Y - white.Y, Is.EqualTo(4).Within(0.2));
            Assert.That(strip.Width, Is.EqualTo(193).Within(0.5));
            Assert.That(copied.Single(item => item.Text == "Title").Y - copied.Single(item => item.Kind == "line").Y, Is.EqualTo(-4).Within(0.2));
        }

        [Test]
        public void MapMovesOnThePage()
        {
            Paper paper = PurplePenTools.ParsePaper("A3", 7);
            session.GetLayout(course[0], null, out PrintedPage before);
            PointF point = Geometry.RectCenter(before.MapRectangle);
            session.SetPrintAreas(course, paper, null, PrintAreaPosition.FitEach, new SizeF(12, 5));
            session.GetLayout(course[0], null, out PrintedPage after);
            RectangleF old = before.ToPaper(new RectangleF(point, new SizeF())), moved = after.ToPaper(new RectangleF(point, new SizeF()));
            Assert.That(moved.X - old.X, Is.EqualTo(12).Within(0.1));
            Assert.That(moved.Y - old.Y, Is.EqualTo(5).Within(0.1));
        }

        [Test]
        public void NullsAreRefusedOrMeanTheDefault()
        {
            Assert.Throws<ToolException>(() => session.AddLayout(course, new LayoutItem[] { null! }));
            Assert.Throws<ToolException>(() => session.AddLayout(course, new LayoutItem[] { new LayoutItem(null!, 20, 20) }));
            session.AddLayout(course, new LayoutItem[] { new LayoutItem("text", 20, 20, Text: "x", Color: null!, Align: null!) });

            session.CopyLayout(TestFile("layout/layout.ocd"), null, null, new Dictionary<string, string> { ["Hi There"] = null! }, course, false, out _, out _);
            Assert.That(Layout(course[0]).Select(item => item.Text), Does.Not.Contain("Hi There"));
        }

        [Test]
        public void MultilineTextOfMapStaysCentered()
        {
            HashSet<int> before = Layout(course[0]).Select(item => item.Id).ToHashSet();
            session.CopyLayout(TestFile("layout/text2.omap"), null, null, noReplacements, course, false, out _, out _);
            LayoutObject[] texts = Layout(course[0]).Where(item => item.Kind == "text" && !before.Contains(item.Id)).ToArray();

            // The line "Centered" is right below another line of the same text.
            LayoutObject centered = texts.First(item => item.Text == "Centered");
            LayoutObject above = texts.Where(item => item.Y < centered.Y).OrderBy(item => centered.Y - item.Y + System.Math.Abs(centered.X - item.X)).First();
            Assert.That(above.Width, Is.Not.EqualTo(centered.Width).Within(0.3));
            Assert.That(above.X + above.Width / 2, Is.EqualTo(centered.X + centered.Width / 2).Within(0.3));
        }
    }
}
