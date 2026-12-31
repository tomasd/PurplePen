using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using PurplePen;
using PurplePen.Mcp;

namespace PurplePenMcp.Tests
{
    /// <summary>
    /// Registers the services of Purple Pen once for all tests.
    /// </summary>
    [SetUpFixture]
    public class TestServices
    {
        [OneTimeSetUp]
        public void SetUp()
        {
            Program.InitializeServices();
        }
    }

    /// <summary>
    /// Tests EventSession on a copy of the Marymoor event.
    /// </summary>
    [TestFixture]
    public class EventSessionTests
    {
        private static readonly Paper A4 = PurplePenTools.ParsePaper("A4", 7);

        private string folder = null!;
        private string eventFile = null!;
        private byte[] originalContents = null!;
        private EventSession session = null!;

        [SetUp]
        public async Task SetUp()
        {
            folder = Directory.CreateTempSubdirectory("PurplePenMcp").FullName;
            string testFiles = Path.Combine(TestContext.CurrentContext.TestDirectory, "TestFiles");
            foreach (string file in Directory.GetFiles(testFiles))
                File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));

            eventFile = Path.Combine(folder, "marymoor.ppen");
            originalContents = File.ReadAllBytes(eventFile);
            session = await EventSession.OpenAsync(eventFile, new CreatedFiles());
        }

        [TearDown]
        public void TearDown()
        {
            session.Dispose();
            bool unchanged = File.ReadAllBytes(eventFile).SequenceEqual(originalContents);
            Directory.Delete(folder, true);
            Assert.That(unchanged, Is.True, "The opened file must never change.");
        }

        private int CountGaps()
        {
            return session.EventDB.AllControlPoints.Count(control => control.gaps is { Count: > 0 }) + session.EventDB.AllLegs.Count(leg => leg.gaps != null);
        }

        [Test]
        public void ApplyCutsUncoversDetailsAndCanBeUndone()
        {
            int gapsBefore = CountGaps();
            List<HiddenDetail> found = session.FindHiddenDetails(session.FindCourses(null), true, out _);
            HiddenDetail[] toCut = found.Where(detail => detail.CutLength < 4).Take(5).ToArray();
            Assert.That(toCut, Is.Not.Empty);

            session.ApplyCuts(toCut);

            List<HiddenDetail> after = session.FindHiddenDetails(session.FindCourses(null), true, out _);
            foreach (HiddenDetail detail in toCut)
                Assert.That(after.Any(other => other.Location == detail.Location && other.SymDef == detail.SymDef), Is.False, detail.ToString());

            Assert.That(session.Undo(), Is.Not.Null);
            Assert.That(CountGaps(), Is.EqualTo(gapsBefore));
            Assert.That(session.IsDirty, Is.False);
            Assert.That(session.Undo(), Is.Null);
        }

        [Test]
        public void CutCircleAcrossEastAndRemove()
        {
            Id<ControlPoint> control = session.EventDB.AllControlPointIds.First(id => session.EventDB.GetControl(id).kind == ControlPointKind.Normal
                                                                                      && QueryEvent.CoursesUsingControl(session.EventDB, id, false).Length > 0
                                                                                      && session.EventDB.GetControl(id).gaps == null);
            session.AddCircleCut(control, session.FindCourses(null), 340, 20);
            CircleGap gap = session.EventDB.GetControl(control).gaps.Values.First().Single();
            Assert.That(gap.stopAngle - gap.startAngle, Is.EqualTo(40).Within(0.01));

            session.RemoveCuts(new Id<ControlPoint>[] { control });
            Assert.That(session.EventDB.GetControl(control).gaps is { Count: > 0 }, Is.False);
        }

        [Test]
        public void CutInsideExistingCutChangesNothing()
        {
            Id<ControlPoint> control = session.FindControl(session.FindHiddenDetails(session.FindCourses(null), true, out _).Where(detail => detail.Circle != null)
                                                                  .Select(detail => session.ControlLabel(detail.Circle!.ControlId)).First());
            session.RemoveCuts(new Id<ControlPoint>[] { control });
            session.AddCircleCut(control, session.FindCourses(null), 340, 20);
            session.AddCircleCut(control, session.FindCourses(null), 345, 350);
            CircleGap gap = session.EventDB.GetControl(control).gaps.Values.First().Single();
            Assert.That(gap.stopAngle - gap.startAngle, Is.EqualTo(40).Within(0.01));
        }

        [Test]
        public async Task CutsOnFlaggedLegsUncoverDetails()
        {
            using (EventSession legs = await OpenTestFile("legs", "SpecialLegs.ppen")) {
                Id<Course>[] courses = legs.FindCourses(null);
                HiddenDetail[] onFlagged = legs.FindHiddenDetails(courses, true, out _)
                    .Where(detail => detail.Leg != null && QueryEvent.GetLegFlagging(legs.EventDB, detail.Leg.ControlId1, detail.Leg.ControlId2) != FlaggingKind.None).ToArray();
                Assert.That(onFlagged, Is.Not.Empty);

                legs.ApplyCuts(onFlagged);
                List<HiddenDetail> after = legs.FindHiddenDetails(courses, true, out _);
                Assert.That(after.Any(detail => onFlagged.Any(cut => cut.Leg!.ControlId1 == detail.Leg?.ControlId1 && cut.Leg.ControlId2 == detail.Leg?.ControlId2)), Is.False);
            }
        }

        [Test]
        public async Task PrintAreasCoverEveryVariation()
        {
            using (EventSession relay = await OpenTestFile("relay", "relay.ppen")) {
                Id<Course>[] courses = relay.FindCourses(null).Where(id => QueryEvent.HasVariations(relay.EventDB, id)).ToArray();
                Assert.That(courses, Is.Not.Empty);
                relay.SetPrintAreas(courses, PurplePenTools.ParsePaper("2000x2000", 0), null, PrintAreaPosition.FitEach);
                Assert.That(relay.GetPrintAreas(courses).All(page => page.Fits), Is.True);
            }
        }

        [Test]
        public async Task PdfMapCanBeRendered()
        {
            using (EventSession pdf = await OpenTestFile("pdf", "UWLetter.ppen")) {
                Assert.That(pdf.Render(Id<Course>.None, null, null, 300, false), Is.Not.Empty);
                Assert.Throws<ToolException>(() => pdf.FindHiddenDetails(pdf.FindCourses(null), true, out _));
            }
        }

        [Test]
        public void ChangedOrOpenedFilesAreNotOverwritten()
        {
            string copy = Path.Combine(folder, "copy.ppen");
            session.SaveCopy(copy);
            File.AppendAllText(copy, "<!-- edited by the user -->");
            Assert.Throws<ToolException>(() => session.SaveCopy(copy));
        }

        [Test]
        public async Task CoursesWithSameFileNameAreNotLost()
        {
            // Give the first two courses different names that have the same file name.
            string[] names = session.FindCourses(null).Take(2).Select(id => session.EventDB.GetCourse(id).name).ToArray();
            string renamed = Path.Combine(folder, "renamed.ppen");
            File.WriteAllText(renamed, File.ReadAllText(eventFile).Replace($"<name>{names[0]}</name>", "<name>H/21</name>").Replace($"<name>{names[1]}</name>", "<name>H_21</name>"));
            using (EventSession other = await EventSession.OpenAsync(renamed, new CreatedFiles())) {
                Id<Course>[] courses = other.FindCourses(new string[] { "H/21", "H_21" });
                Assert.Throws<ToolException>(() => other.ExportPdf(courses, folder));
            }
        }

        private static Task<EventSession> OpenTestFile(string directory, string name)
        {
            return EventSession.OpenAsync(Path.Combine(TestContext.CurrentContext.TestDirectory, "TestFiles", directory, name), new CreatedFiles());
        }

        [Test]
        public void CuttingAwayCircleFailsWithoutChanges()
        {
            Id<ControlPoint> control = session.EventDB.AllControlPointIds.First(id => session.EventDB.GetControl(id).kind == ControlPointKind.Normal
                                                                                      && QueryEvent.CoursesUsingControl(session.EventDB, id, false).Length > 0);
            Assert.Throws<ToolException>(() => session.AddCircleCut(control, session.FindCourses(null), 10, 350));
            Assert.That(session.IsDirty, Is.False);
        }

        [Test]
        public void PrintAreasFitOrReportOverflow()
        {
            Id<Course>[] courses = session.FindCourses(null);
            session.SetPrintScale(courses, 10000);
            session.SetPrintAreas(courses, A4, null, PrintAreaPosition.FitEach);

            PrintAreaStatus[] status = session.GetPrintAreas(courses);
            Assert.That(status, Has.Length.GreaterThanOrEqualTo(courses.Length));
            Assert.That(status.All(page => page.PageWidthMm + page.PageHeightMm == 507), Is.True);

            session.SetPrintAreas(courses, PurplePenTools.ParsePaper("50x60", 0), null, PrintAreaPosition.FitEach);
            status = session.GetPrintAreas(courses);
            Assert.That(status.Any(page => !page.Fits && page.OverflowMmOnPaper!.Sum() > 0), Is.True);
        }

        [Test]
        public void SharedPrintAreaIsTheSameForAllCourses()
        {
            Id<Course>[] courses = session.FindCourses(null);
            session.SetPrintScale(courses, 10000);
            session.SetPrintAreas(courses, A4, false, PrintAreaPosition.Shared);
            Assert.That(courses.Select(id => session.EventDB.GetCourse(id).printArea.printAreaRectangle).Distinct().Count(), Is.EqualTo(1));
        }

        [Test]
        public async Task SavedCopyKeepsChanges()
        {
            Id<Course>[] courses = session.FindCourses(null);
            session.SetPrintAreas(courses, A4, true, PrintAreaPosition.FitEach);
            string copy = Path.Combine(folder, "copy.ppen");
            session.SaveCopy(copy);
            session.SaveCopy(copy);      // it may overwrite its own file
            Assert.That(session.IsDirty, Is.False);

            using (EventSession reopened = await EventSession.OpenAsync(copy, new CreatedFiles())) {
                Assert.That(reopened.GetPrintAreas(courses), Has.All.Matches<PrintAreaStatus>(page => page.PageWidthMm == 297 && page.PageHeightMm == 210));
                Assert.Throws<ToolException>(() => reopened.SaveCopy(copy));
            }
        }

        [Test]
        public void ExistingFilesAreNotOverwritten()
        {
            Assert.Throws<ToolException>(() => session.SaveCopy(eventFile));

            Id<Course>[] course = session.FindCourses(null).Take(1).ToArray();
            string pdf = session.ExportPdf(course, folder).Single();
            Assert.That(new FileInfo(pdf).Length, Is.GreaterThan(1000));
            session.ExportPdf(course, folder);      // it may overwrite its own file

            Assert.That(File.Exists(pdf), Is.True);
            Assert.That(async () => {
                using (EventSession other = await EventSession.OpenAsync(eventFile, new CreatedFiles()))
                    other.ExportPdf(course, folder);
            }, Throws.TypeOf<ToolException>());
        }

        [Test]
        public void CoursesAreInOnePdf()
        {
            Id<Course>[] courses = session.FindCourses(null).Take(2).ToArray();
            string one = session.ExportPdf(courses, folder)[0];
            string all = session.ExportSinglePdf(courses, folder);
            Assert.That(new FileInfo(all).Length, Is.GreaterThan(new FileInfo(one).Length));
            Assert.That(session.ExportSinglePdf(courses, folder), Is.EqualTo(all));      // it may overwrite its own file
        }

        [Test]
        public void RenderShowsCourse()
        {
            Id<Course> course = session.FindCourses(null)[0];
            byte[] withCourse = session.Render(course, null, null, 400, false);
            byte[] withoutCourse = session.Render(course, null, null, 400, true);
            Assert.That(withCourse.Take(4), Is.EqualTo(new byte[] { 0x89, 0x50, 0x4E, 0x47 }));
            Assert.That(withCourse, Is.Not.EqualTo(withoutCourse));
        }
    }
}
