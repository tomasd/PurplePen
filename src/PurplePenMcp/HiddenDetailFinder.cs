using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using PurplePen.Graphics2D;
using PurplePen.MapModel;

namespace PurplePen.Mcp
{
    using Symbol = PurplePen.MapModel.Symbol;    // not PurplePen.Symbol, which is a description symbol.

    /// <summary>
    /// A control or finish circle that can be cut.
    /// </summary>
    /// <param name="Radii">Radii of the circles to draw, in map units; the finish has two.</param>
    /// <param name="Ratio">Size of course objects relative to the standard size.</param>
    /// <param name="GapScale">Scale that the gaps of the circle are stored for.</param>
    /// <param name="Gaps">Gaps the circle already has, or null.</param>
    public sealed record CircleTarget(Id<ControlPoint> ControlId, PointF Center, float[] Radii, float LineWidth, float Ratio, float GapScale, CircleGap[]? Gaps);

    /// <summary>
    /// A line between two controls that can be cut.
    /// </summary>
    /// <param name="Path">The line, which starts and ends at the edges of the control circles.</param>
    /// <param name="StartOffset">What to add to a distance along Path to get the distance stored in the event.</param>
    /// <param name="Gaps">Gaps the leg already has, or null. Distances are along Path.</param>
    public sealed record LegTarget(Id<ControlPoint> ControlId1, Id<ControlPoint> ControlId2, SymPath Path, float StartOffset, float LineWidth, float Ratio, LegGap[]? Gaps);

    /// <summary>
    /// A map detail covered by a circle or leg, and the cut that would uncover it.
    /// </summary>
    /// <param name="Start">Start of the cut; an angle in degrees for a circle, a distance along the path for a leg.</param>
    /// <param name="Stop">End of the cut.</param>
    /// <param name="CutLength">Length of the cut, in mm at map scale.</param>
    public sealed record HiddenDetail(CircleTarget? Circle, LegTarget? Leg, SymDef SymDef, PointF Location,
                                      float Start, float Stop, float CutLength, bool Recommended, int Priority, string Reason);

    /// <summary>
    /// Finds details of an OCAD or OpenMapper map that are covered by the circles and lines of a course.
    /// The geometry is computed here; which details are worth a cut is only a suggestion, based on the
    /// symbol numbers of ISOM 2017 and ISSprOM 2019.
    /// </summary>
    public sealed class HiddenDetailFinder
    {
        private enum DetailKind { Ignore, Point, Cliff, Line, SmallArea }

        // All of these are mm at the standard size of course objects, and are multiplied by the ratio of the target.
        private const float ClearanceAroundDetail = 0.12F;     // extra space cut on each side of the detail
        private const float MinimumOverlap = 0.07F;            // a detail is covered only if the line reaches this far over it
        private const float LegSampleDistance = 0.05F;
        private const float MinimumCut = 0.6F;                 // shorter cuts can't be seen on paper
        private const float MinimumRunAlong = 1.8F;            // line features covered for less are just crossed
        private const float MaximumRecommendedCut = 4.0F;
        private const float SmallFeatureSize = 2.5F;

        // Circles are never recommended to be cut by more than this in total, so they are still seen as circles.
        private const float MaximumRecommendedCircleCut = 100F;

        // Legs are never recommended to be cut by more than this part of their length.
        private const float MaximumRecommendedLegCut = 0.2F;

        private const int CircleSamples = 720;

        private static readonly MapHitTestOptions hitTestOptions = new MapHitTestOptions();

        private readonly List<(Symbol symbol, DetailKind kind)> details = new List<(Symbol, DetailKind)>();

        /// <summary>
        /// False if the map doesn't use the symbol numbers this class knows, so the recommendations are less useful.
        /// </summary>
        public bool KnownSymbolSet { get; }

        /// <summary>
        /// Collects the details of a map that may be worth uncovering. The map must be locked for reading by the caller,
        /// both here and while calling the Find methods.
        /// </summary>
        public HiddenDetailFinder(Map map)
        {
            // 109 is a small knoll (a point) in ISOM 2017 and ISSprOM 2019, but an erosion gully (a line) in ISOM 2000.
            KnownSymbolSet = map.AllSymdefs.Any(symdef => SymbolNumber(symdef) == 109 && symdef is PointSymDef);

            foreach (SymDef symdef in map.AllSymdefs) {
                foreach (Symbol symbol in symdef.Symbols) {
                    DetailKind kind = Classify(symbol);
                    if (kind != DetailKind.Ignore && symbol.IsVisible)
                        details.Add((symbol, kind));
                }
            }
        }

        /// <summary>
        /// Finds the details covered by a circle, most important first.
        /// </summary>
        public List<HiddenDetail> FindUnderCircle(CircleTarget circle)
        {
            List<HiddenDetail> result = new List<HiddenDetail>();
            float outerRadius = circle.Radii.Max();
            float step = 360F / CircleSamples;

            foreach ((Symbol symbol, DetailKind kind) in SymbolsNear(RectangleF.FromLTRB(circle.Center.X - outerRadius, circle.Center.Y - outerRadius,
                                                                                       circle.Center.X + outerRadius, circle.Center.Y + outerRadius), circle.Ratio)) {
                PointF PointAt(int sample, float radius) => Geometry.MoveDistance(circle.Center, radius, sample * step);

                bool[] nearDetail = new bool[CircleSamples], covered = new bool[CircleSamples];
                for (int i = 0; i < CircleSamples; ++i) {
                    if (InCircleGap(circle.Gaps, i * step))
                        continue;
                    foreach (float radius in circle.Radii) {
                        SampleSymbol(symbol, PointAt(i, radius), circle.LineWidth, circle.Ratio, ref nearDetail[i], ref covered[i]);
                    }
                }

                float mmPerSample = step * MathF.PI / 180 * outerRadius;
                foreach ((int first, int count) in Runs(nearDetail, covered, true)) {
                    float coveredLength = CountCovered(covered, first, count) * mmPerSample;
                    ExtendToMinimum(first, count, mmPerSample, MinimumCut * circle.Ratio, out float start, out float samples);
                    result.Add(CreateDetail(circle, null, symbol, kind, PointAt(first + count / 2, outerRadius),
                                            start * step, (start + samples) * step, samples * mmPerSample, coveredLength, circle.Ratio));
                }
            }

            return LimitCircleCuts(circle, Sort(result));
        }

        /// <summary>
        /// Finds the details covered by a leg, most important first.
        /// </summary>
        public List<HiddenDetail> FindUnderLeg(LegTarget leg)
        {
            List<HiddenDetail> result = new List<HiddenDetail>();
            float length = leg.Path.Length;
            float step = LegSampleDistance * leg.Ratio;
            int sampleCount = (int)(length / step) + 1;
            PointF[] points = new PointF[sampleCount];
            for (int i = 0; i < sampleCount; ++i)
                points[i] = leg.Path.PointAtLength(Math.Min(i * step, length));

            foreach ((Symbol symbol, DetailKind kind) in SymbolsNear(leg.Path.BoundingBox, leg.Ratio)) {
                RectangleF nearSymbol = RectangleF.Inflate(symbol.BoundingBox, leg.Ratio, leg.Ratio);
                bool[] nearDetail = new bool[sampleCount], covered = new bool[sampleCount];
                for (int i = 0; i < sampleCount; ++i) {
                    if (nearSymbol.Contains(points[i]) && !InLegGap(leg.Gaps, i * step))
                        SampleSymbol(symbol, points[i], leg.LineWidth, leg.Ratio, ref nearDetail[i], ref covered[i]);
                }

                foreach ((int first, int count) in Runs(nearDetail, covered, false)) {
                    float coveredLength = CountCovered(covered, first, count) * step;
                    ExtendToMinimum(first, count, step, MinimumCut * leg.Ratio, out float start, out float samples);
                    float cutStart = Math.Max(0, start * step), cutStop = Math.Min(length, (start + samples) * step);
                    result.Add(CreateDetail(null, leg, symbol, kind, points[first + count / 2], cutStart, cutStop, cutStop - cutStart, coveredLength, leg.Ratio));
                }
            }

            return LimitLegCuts(leg, Sort(result));
        }

        // Get the integer part of the symbol number, or 0 if it isn't a number.
        private static int SymbolNumber(SymDef symdef)
        {
            string number = (symdef.SymbolId ?? "").Split('.')[0];
            return int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int result) ? result : 0;
        }

        // Decide what kind of detail a symbol is, if any.
        private DetailKind Classify(Symbol symbol)
        {
            int number = SymbolNumber(symbol.Definition);

            // 6xx and above are technical symbols, course overprinting and layout.
            if (number < 101 || number >= 600)
                return DetailKind.Ignore;

            if (symbol is PointSymbol) {
                // Slope lines and dots of patterns aren't details of their own.
                bool pattern = KnownSymbolSet && number is 101 or 102 or 103 or 113 or 114 or 208 or 209 or 210 or 211 or 212 or 213 or 412 or 413 or 414;
                return pattern ? DetailKind.Ignore : DetailKind.Point;
            }

            if (symbol is LineSymbol) {
                // Contours are everywhere, and vegetation boundaries are usually clear from the areas.
                if (number <= 103 || (number >= 400 && number < 500))
                    return DetailKind.Ignore;
                return KnownSymbolSet && number is 201 or 202 ? DetailKind.Cliff : DetailKind.Line;
            }

            if (symbol is AreaSymbol && number is 201 or 206 or 521 or 522 or 523)
                return DetailKind.SmallArea;

            return DetailKind.Ignore;
        }

        // Get the details that may be covered by something in the given rectangle.
        private IEnumerable<(Symbol symbol, DetailKind kind)> SymbolsNear(RectangleF rect, float ratio)
        {
            RectangleF area = RectangleF.Inflate(rect, ratio, ratio);
            return details.Where(detail => detail.symbol.BoundingBox.IntersectsWith(area));
        }

        // Check a point on the middle of a course line. "covered" is set if the line covers the symbol there,
        // "nearDetail" if it covers it or is so close that the cut should include it.
        private static void SampleSymbol(Symbol symbol, PointF point, float lineWidth, float ratio, ref bool nearDetail, ref bool covered)
        {
            float clearance = lineWidth / 2 + ClearanceAroundDetail * ratio;
            if (symbol.HitTest(point, clearance, hitTestOptions, out float distance, out int _)) {
                nearDetail = true;
                if (distance <= lineWidth / 2 - MinimumOverlap * ratio)
                    covered = true;
            }
        }

        private static int CountCovered(bool[] covered, int first, int count)
        {
            return Enumerable.Range(first, count).Count(i => covered[i % covered.Length]);
        }

        // Get the runs of consecutive samples near a detail that really cover it somewhere.
        // If "circular", a run can continue from the end of the array to the beginning.
        private static IEnumerable<(int first, int count)> Runs(bool[] nearDetail, bool[] covered, bool circular)
        {
            int total = nearDetail.Length;
            int origin = circular ? Math.Max(0, Array.IndexOf(nearDetail, false)) : 0;
            int count = 0;

            for (int i = 0; i <= total; ++i) {
                if (i < total && nearDetail[(origin + i) % total]) {
                    ++count;
                }
                else {
                    int first = origin + i - count;
                    if (count > 0 && CountCovered(covered, first, count) > 0)
                        yield return (first, count);
                    count = 0;
                }
            }
        }

        // Widen a run equally on both sides so the cut isn't too short.
        private static void ExtendToMinimum(int first, int count, float mmPerSample, float minimum, out float start, out float samples)
        {
            samples = Math.Max(count, minimum / mmPerSample);
            start = first - (samples - count) / 2;
        }

        private static bool InCircleGap(CircleGap[]? gaps, float angle)
        {
            if (gaps == null)
                return false;
            return gaps.Any(gap => ((angle - gap.startAngle) % 360 + 360) % 360 <= gap.stopAngle - gap.startAngle);
        }

        private static bool InLegGap(LegGap[]? gaps, float distance)
        {
            return gaps != null && gaps.Any(gap => distance >= gap.distanceFromStart && distance <= gap.distanceFromStart + gap.length);
        }

        // Decide if a cut should be recommended, and why.
        private static HiddenDetail CreateDetail(CircleTarget? circle, LegTarget? leg, Symbol symbol, DetailKind kind, PointF location,
                                                 float start, float stop, float cutLength, float coveredLength, float ratio)
        {
            float size = Math.Max(symbol.BoundingBox.Width, symbol.BoundingBox.Height);
            bool small = size <= SmallFeatureSize * ratio;
            bool recommended;
            int priority;
            string reason;

            if (kind == DetailKind.Point) {
                // Trees are often close together, so prefer other features when not everything can be uncovered.
                (recommended, priority, reason) = (true, SymbolNumber(symbol.Definition) / 100 == 4 ? 2 : 1, "covers a point feature");
            }
            else if (kind == DetailKind.SmallArea) {
                (recommended, priority, reason) = small ? (true, 1, "covers a small feature") : (false, 4, "covers part of a large feature");
            }
            else if (small && coveredLength >= 0.4F * size) {
                (recommended, priority, reason) = (true, kind == DetailKind.Cliff ? 1 : 2, "covers most of a short line feature");
            }
            else if (coveredLength >= MinimumRunAlong * ratio) {
                (recommended, priority, reason) = (true, kind == DetailKind.Cliff ? 2 : 3, "runs along a line feature");
            }
            else {
                (recommended, priority, reason) = (false, 4, "only crosses a line feature");
            }

            if (recommended && cutLength > MaximumRecommendedCut * ratio)
                (recommended, reason) = (false, reason + ", but the cut would be too long; look at it and decide");

            return new HiddenDetail(circle, leg, symbol.Definition, location, start, stop, cutLength, recommended, priority, reason);
        }

        private static List<HiddenDetail> Sort(List<HiddenDetail> found)
        {
            return found.OrderBy(detail => detail.Priority).ThenBy(detail => detail.Start).ToList();
        }

        // Stop recommending cuts when too little of the circle would be left. Existing gaps count too.
        private static List<HiddenDetail> LimitCircleCuts(CircleTarget circle, List<HiddenDetail> found)
        {
            CircleGap[]? gaps = circle.Gaps;
            List<HiddenDetail> result = new List<HiddenDetail>();

            foreach (HiddenDetail detail in found) {
                if (detail.Recommended) {
                    CircleGap[] newGaps = CircleGap.AddGap(gaps, detail.Start, detail.Stop);
                    if (newGaps.Sum(gap => gap.stopAngle - gap.startAngle) > MaximumRecommendedCircleCut) {
                        result.Add(detail with { Recommended = false, Reason = detail.Reason + ", but too little of the circle would be left" });
                        continue;
                    }
                    gaps = newGaps;
                }
                result.Add(detail);
            }

            return result;
        }

        // Stop recommending cuts when too little of the leg would be left. Existing gaps count too.
        private static List<HiddenDetail> LimitLegCuts(LegTarget leg, List<HiddenDetail> found)
        {
            float length = leg.Path.Length;
            LegGap[]? gaps = LegGap.SimplifyGaps(leg.Gaps, length);
            List<HiddenDetail> result = new List<HiddenDetail>();

            foreach (HiddenDetail detail in found) {
                if (detail.Recommended) {
                    LegGap[] newGaps = LegGap.SimplifyGaps((gaps ?? Array.Empty<LegGap>()).Append(new LegGap(detail.Start, detail.CutLength)).ToArray(), length);
                    if (newGaps.Sum(gap => gap.length) > MaximumRecommendedLegCut * length) {
                        result.Add(detail with { Recommended = false, Reason = detail.Reason + ", but too little of the line would be left" });
                        continue;
                    }
                    gaps = newGaps;
                }
                result.Add(detail);
            }

            return result;
        }
    }
}
