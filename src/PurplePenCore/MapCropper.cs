#nullable enable

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using PurplePen.Graphics2D;
using PurplePen.MapModel;
using MapSymbol = PurplePen.MapModel.Symbol;

namespace PurplePen
{
    /// <summary>
    /// Cuts a rectangle out of a map. Lines and areas are cut exactly at the edge of the rectangle. Coordinates don't change, so courses
    /// made on the whole map fit the cropped one too.
    /// </summary>
    public static class MapCropper
    {
        // Areas smaller than this, in square millimeters, are remains of an area that only touches the rectangle.
        private const double MinimumArea = 1E-4;

        /// <summary>
        /// What cropping did to a map.
        /// </summary>
        /// <param name="Removed">Number of objects removed because they were outside.</param>
        /// <param name="Cut">Number of lines and areas cut at the edge.</param>
        /// <param name="Kept">Number of objects left whole although they reach over the edge: symbols, texts and images.</param>
        public sealed record Result(int Removed, int Cut, int Kept);

        /// <summary>
        /// Removes everything outside of a rectangle from a map. Point symbols and texts can't be cut; they stay if their middle is inside.
        /// Images stay whole if any part is inside. Rectangles that reach over the edge are removed, because they are usually frames around the
        /// whole map. A dashed line that is cut gets new dashes, which start at the cut.
        /// Templates are not changed.
        /// </summary>
        /// <param name="map">The map to change. It must not be locked.</param>
        /// <param name="area">The part to keep, in map coordinates (mm, Y axis up).</param>
        public static Result Crop(Map map, RectangleF area)
        {
            if (!(area.Width > 0 && area.Height > 0) || float.IsInfinity(area.Width) || float.IsInfinity(area.Height))
                throw new ArgumentException("The area must not be empty.", nameof(area));

            int removed = 0, cut = 0, kept = 0;
            using (map.Write()) {
                // Holes are changed with the area that they are in.
                foreach (MapSymbol symbol in map.AllSymbols.Where(symbol => !(symbol is HoleSymbol)).ToList()) {
                    List<MapSymbol>? parts = CropSymbol(symbol, area);
                    if (parts == null) {
                        if (!area.Contains(symbol.BoundingBox) && !(symbol is AreaLikeSymbol) && (!(symbol is LineLikeSymbol) || symbol is LineTextSymbol))
                            ++kept;
                        continue;
                    }

                    map.RemoveSymbol(symbol);
                    foreach (MapSymbol part in parts)
                        map.AddSymbol(part);
                    if (parts.Count == 0)
                        ++removed;
                    else
                        ++cut;
                }
            }
            return new Result(removed, cut, kept);
        }

        // Get what remains of a symbol, or null if it doesn't change.
        private static List<MapSymbol>? CropSymbol(MapSymbol symbol, RectangleF area)
        {
            List<MapSymbol> nothing = new List<MapSymbol>();
            switch (symbol) {
                case PointSymbol point:
                    return IsInside(point.Location, area) ? null : nothing;

                case ITextLikeSymbol:
                    return IsInside(Geometry.RectCenter(symbol.BoundingBox), area) ? null : nothing;

                case LineLikeSymbol line:
                    if (IsInside(line.Path.BoundingBox, area))
                        return null;
                    return CropLine(line.Path, area).Select(path => (MapSymbol)line.CloneDetached(path)).ToList();

                case AreaLikeSymbol areaSymbol:
                    SymPathWithHoles whole = areaSymbol.Path;
                    if (IsInside(whole.BoundingBox, area))
                        return null;
                    // Holes can be larger than the main path; all rings together are filled by the even-odd rule.
                    List<SymPath> rings = new SymPath[] { whole.MainPath }.Concat(whole.Holes ?? Array.Empty<SymPath>()).Select(ring => CropArea(ring, area)).OfType<SymPath>().ToList();
                    // Two rings around the whole rectangle cancel each other.
                    List<SymPath> full = rings.Where(ring => (double)area.Width * area.Height - AreaOf(ring) < MinimumArea).ToList();
                    foreach (SymPath ring in full.Take(full.Count / 2 * 2))
                        rings.Remove(ring);
                    if (rings.Count == 0)
                        return nothing;
                    return new List<MapSymbol>() { areaSymbol.CloneDetached(new SymPathWithHoles(rings[0], rings.Count > 1 ? rings.Skip(1).ToArray() : null)) };

                case RectangleSymbol:
                    return IsInside(symbol.BoundingBox, area) ? null : nothing;

                default:
                    return symbol.BoundingBox.IntersectsWith(area) ? null : nothing;
            }
        }

        /// <summary>
        /// Gets the parts of a line inside of a rectangle, in the original direction.
        /// </summary>
        public static List<SymPath> CropLine(SymPath path, RectangleF area)
        {
            List<List<Segment>> runs = new List<List<Segment>>();
            bool connected = false;
            List<Segment> segments = Segments(path);
            for (int i = 0; i < segments.Count; ++i) {
                foreach (Segment piece in segments[i].Split(new float[] { area.Left, area.Right }, new float[] { area.Top, area.Bottom })) {
                    if (!piece.Samples.All(point => IsInside(point, area))) {
                        connected = false;
                        continue;
                    }
                    if (!connected)
                        runs.Add(new List<Segment>());
                    runs[runs.Count - 1].Add(piece);
                    connected = true;
                }
            }

            // A closed line can start inside, and then its end continues at its start.
            if (path.IsClosedCurve && connected && runs.Count > 1 && runs[0][0].Start == path.FirstPoint) {
                runs[runs.Count - 1].AddRange(runs[0]);
                runs.RemoveAt(0);
            }
            return runs.Select(run => CreatePath(run, false)).Where(part => !part.IsZeroLength).ToList();
        }

        /// <summary>
        /// Gets the outline of the part of an area inside of a rectangle, or null if there is none. If the part has several pieces, they are
        /// connected along the edge of the rectangle, where the connection has no width.
        /// </summary>
        public static SymPath? CropArea(SymPath outline, RectangleF area)
        {
            List<Segment> segments = Segments(outline);
            if (outline.FirstPoint != outline.LastPoint)
                segments.Add(new Segment(new PointF[] { outline.LastPoint, outline.FirstPoint }, PointKind.Normal, 0));

            segments = CropAtLine(segments, area.Left, true, point => point.X >= area.Left);
            segments = CropAtLine(segments, area.Right, true, point => point.X <= area.Right);
            segments = CropAtLine(segments, area.Top, false, point => point.Y >= area.Top);
            segments = CropAtLine(segments, area.Bottom, false, point => point.Y <= area.Bottom);
            if (segments.Count == 0)
                return null;

            SymPath result = CreatePath(segments, outline.LastPointSynthesized);
            // The area of a figure of eight can be zero too, but it isn't all at the edge.
            RectangleF inner = RectangleF.Inflate(area, -0.001F, -0.001F);
            return AreaOf(result) < MinimumArea && !result.FlattenedPoints.Any(point => IsInside(point, inner)) ? null : result;
        }

        // Keep the part of a closed outline on one side of a vertical or horizontal line.
        private static List<Segment> CropAtLine(List<Segment> segments, float position, bool vertical, Predicate<PointF> isInside)
        {
            float[] cuts = { position }, none = Array.Empty<float>();
            List<Segment> result = new List<Segment>();
            foreach (Segment piece in segments.SelectMany(segment => segment.Split(vertical ? cuts : none, vertical ? none : cuts)).Where(piece => piece.Samples.All(point => isInside(point)))) {
                Connect(result, piece.Start);
                result.Add(piece);
            }
            if (result.Count > 0)
                Connect(result, result[0].Start);
            return result;
        }

        // Continue an outline with a straight line, if it isn't at a point yet. The flag prevents a border from being drawn along it.
        private static void Connect(List<Segment> segments, PointF point)
        {
            if (segments.Count > 0 && segments[segments.Count - 1].End != point)
                segments.Add(new Segment(new PointF[] { segments[segments.Count - 1].End, point }, PointKind.Normal, SymPath.MAIN_STARTSTOPFLAG));
        }

        private static bool IsInside(PointF point, RectangleF area)
        {
            return point.X >= area.Left && point.X <= area.Right && point.Y >= area.Top && point.Y <= area.Bottom;
        }

        private static bool IsInside(RectangleF bounds, RectangleF area)
        {
            return bounds.Left >= area.Left && bounds.Right <= area.Right && bounds.Top >= area.Top && bounds.Bottom <= area.Bottom;
        }

        private static double AreaOf(SymPath path)
        {
            PointF[] points = path.FlattenedPoints;
            double sum = 0;
            for (int i = 0; i < points.Length; ++i) {
                PointF next = points[(i + 1) % points.Length];
                // Relative to the first point, because coordinates can be large.
                sum += ((double)points[i].X - points[0].X) * ((double)next.Y - points[0].Y) - ((double)next.X - points[0].X) * ((double)points[i].Y - points[0].Y);
            }
            return Math.Abs(sum) / 2;
        }

        private static List<Segment> Segments(SymPath path)
        {
            PointF[] points = path.Points;
            PointKind[] kinds = path.PointKinds;
            byte[] flags = path.StartStopFlags;
            List<Segment> segments = new List<Segment>();
            for (int i = 0; i < points.Length - 1; ) {
                int length = kinds[i + 1] == PointKind.BezierControl ? 3 : 1;
                segments.Add(new Segment(points[i..(i + length + 1)], kinds[i], flags == null ? (byte)0 : flags[i]) { EndKind = kinds[i + length] });
                i += length;
            }
            return segments;
        }

        private static SymPath CreatePath(List<Segment> segments, bool lastPointSynthesized)
        {
            List<PointF> points = new List<PointF>();
            List<PointKind> kinds = new List<PointKind>();
            List<byte> flags = new List<byte>();
            foreach (Segment segment in segments) {
                for (int i = 0; i < segment.Points.Length - 1; ++i) {
                    points.Add(segment.Points[i]);
                    kinds.Add(i == 0 ? segment.StartKind : PointKind.BezierControl);
                    flags.Add(i == 0 ? segment.Flags : (byte)0);
                }
            }
            points.Add(segments[segments.Count - 1].End);
            kinds.Add(segments[segments.Count - 1].EndKind);
            return new SymPath(points.ToArray(), kinds.ToArray(), flags.ToArray(), lastPointSynthesized && points[0] == points[points.Count - 1]);
        }

        // A straight line with 2 points or a Bezier curve with 4 points. Flags are the start/stop flags of SymPath.
        private sealed record Segment(PointF[] Points, PointKind StartKind, byte Flags)
        {
            public PointKind EndKind { get; init; } = PointKind.Normal;
            public PointF Start => Points[0];
            public PointF End => Points[Points.Length - 1];
            // Several points, because a curve can touch the edge with its middle.
            public PointF[] Samples => new PointF[] { PointAt(0.25), PointAt(0.5), PointAt(0.75) };

            // Split where the segment crosses vertical lines (xs) and horizontal lines (ys).
            public IEnumerable<Segment> Split(float[] xs, float[] ys)
            {
                List<(double t, PointF point)> cuts = new List<(double, PointF)>();
                foreach (float x in xs)
                    cuts.AddRange(Crossings(Points.Select(point => (double)point.X).ToArray(), x).Select(t => (t, new PointF(x, PointAt(t).Y))));
                foreach (float y in ys)
                    cuts.AddRange(Crossings(Points.Select(point => (double)point.Y).ToArray(), y).Select(t => (t, new PointF(PointAt(t).X, y))));
                if (cuts.Count == 0)
                    return new Segment[] { this };

                List<Segment> pieces = new List<Segment>();
                (double t, PointF point) start = (0, Start);
                foreach ((double t, PointF point) end in cuts.OrderBy(cut => cut.t).Append((1, End))) {
                    // Crossing both lines in a corner gives the same place twice.
                    if (end.t - start.t > 1E-6) {
                        pieces.Add(Part(start, end));
                        start = end;
                    }
                }
                return pieces;
            }

            private Segment Part((double t, PointF point) start, (double t, PointF point) end)
            {
                PointF[] points = { start.point, end.point };
                if (Points.Length == 4) {
                    // The control points lie on the tangents at both ends.
                    double third = (end.t - start.t) / 3;
                    (double x, double y) first = Derivative(start.t), last = Derivative(end.t);
                    points = new PointF[] { start.point, new PointF((float)(start.point.X + first.x * third), (float)(start.point.Y + first.y * third)),
                                            new PointF((float)(end.point.X - last.x * third), (float)(end.point.Y - last.y * third)), end.point };
                }
                return new Segment(points, start.t == 0 ? StartKind : PointKind.Normal, Flags) { EndKind = end.t == 1 ? EndKind : PointKind.Normal };
            }

            private PointF PointAt(double t)
            {
                return new PointF((float)Value(Points.Select(point => (double)point.X).ToArray(), t), (float)Value(Points.Select(point => (double)point.Y).ToArray(), t));
            }

            private (double x, double y) Derivative(double t)
            {
                double Along(double a, double b, double c, double d) => 3 * ((1 - t) * (1 - t) * (b - a) + 2 * t * (1 - t) * (c - b) + t * t * (d - c));
                return (Along(Points[0].X, Points[1].X, Points[2].X, Points[3].X), Along(Points[0].Y, Points[1].Y, Points[2].Y, Points[3].Y));
            }

            // Get one coordinate at a place from 0 to 1.
            private static double Value(double[] c, double t)
            {
                double s = 1 - t;
                return c.Length == 2 ? s * c[0] + t * c[1] : s * s * s * c[0] + 3 * s * s * t * c[1] + 3 * s * t * t * c[2] + t * t * t * c[3];
            }

            // Find the places between 0 and 1 where a coordinate goes from one side of a value to the other.
            private static IEnumerable<double> Crossings(double[] c, double value)
            {
                if (c.Min() >= value || c.Max() <= value)
                    yield break;

                // Between turning points the coordinate only grows or only gets smaller, so there is at most one crossing.
                List<double> limits = new List<double>() { 0, 1 };
                if (c.Length == 4) {
                    double a = c[3] - 3 * c[2] + 3 * c[1] - c[0], b = 2 * (c[2] - 2 * c[1] + c[0]), d = c[1] - c[0];
                    double root = Math.Sqrt(Math.Max(0, b * b - 4 * a * d)), q = -(b + (b < 0 ? -root : root)) / 2;
                    limits.AddRange(new double[] { q / a, d / q }.Where(t => t > 0 && t < 1));
                    limits.Sort();
                }

                for (int i = 0; i < limits.Count - 1; ++i) {
                    double low = limits[i], high = limits[i + 1];
                    bool rising = Value(c, low) < value;
                    if (rising == (Value(c, high) < value))
                        continue;
                    for (int step = 0; step < 50; ++step) {
                        double middle = (low + high) / 2;
                        if ((Value(c, middle) < value) == rising)
                            low = middle;
                        else
                            high = middle;
                    }
                    if (high > 0 && high < 1)
                        yield return high;
                }
            }
        }
    }
}
