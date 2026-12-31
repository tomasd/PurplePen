using System;
using System.Collections.Generic;
using System.Linq;
using PurplePen.Graphics2D;

namespace PurplePen.Mcp
{
    /// <summary>
    /// Chooses custom colors so that new objects of a page are drawn above older ones. Purple Pen draws all objects of one custom color
    /// together, in the order in which the colors first appear on the course. So an object whose color is already used below something
    /// gets a color that differs by 1 %, which is also the precision of colors in event files.
    /// </summary>
    internal sealed class LayerColors
    {
        private readonly HashSet<SpecialColor> used;
        private SpecialColor? last;
        private SpecialColor? lastResult;

        /// <param name="used">Colors that the page already has.</param>
        public LayerColors(IEnumerable<SpecialColor?> used)
        {
            this.used = used.OfType<SpecialColor>().ToHashSet();
        }

        /// <summary>
        /// Gets the color for the next object. Consecutive objects of the same color share it.
        /// </summary>
        public SpecialColor Next(SpecialColor color)
        {
            // Black and purple have their own layers above all custom colors.
            if (color == null || color.Kind != SpecialColor.ColorKind.Custom)
                return color!;
            if (color.Equals(last))
                return lastResult!;

            last = color;
            lastResult = Similar(color.CustomColor).First(candidate => !used.Contains(candidate));
            used.Add(lastResult);
            return lastResult;
        }

        // Get a color and then more and more different ones.
        private static IEnumerable<SpecialColor> Similar(CmykColor color)
        {
            int[] percents = new float[] { color.Cyan, color.Magenta, color.Yellow, color.Black }.Select(part => (int)Math.Round(part * 100)).ToArray();
            for (int distance = 0; distance <= 200; ++distance) {
                for (int c = 0; c <= distance; ++c) {
                    for (int m = 0; m <= distance - c; ++m) {
                        for (int y = 0; y <= distance - c - m; ++y) {
                            int[] steps = { c, m, y, distance - c - m - y };
                            if (steps.All(step => step <= 50)) {
                                float[] parts = percents.Select((percent, i) => (percent > 50 ? percent - steps[i] : percent + steps[i]) / 100F).ToArray();
                                yield return new SpecialColor(parts[0], parts[1], parts[2], parts[3]);
                            }
                        }
                    }
                }
            }
        }
    }
}
