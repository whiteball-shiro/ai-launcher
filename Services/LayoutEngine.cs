using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using AILauncher.Models;

namespace AILauncher.Services
{
    /// <summary>Pure screen-pixel geometry, shared by preview, native placement and tests.</summary>
    internal static class LayoutEngine
    {
        public static readonly string[] Labels = { "均分", "主副", "分栏", "分行", "自定义" };

        public static bool HasSavedLayout(WorkbenchSettings options, IList<string> ids)
        {
            return ids.Count > 0 && ids.All(id => options.Zones.Any(z => z.EntryId == id && z.IsValid));
        }

        // The outer border is also a gap. Rounding at cell boundaries, rather than rounding
        // the cell size, distributes spare pixels and leaves no cumulative drift on e.g. 1366 px.
        public static Rectangle[] Calculate(Rectangle work, IList<string> ids, WorkbenchSettings options, double scale = 1)
        {
            var count = ids.Count;
            if (count == 0 || work.Width <= 0 || work.Height <= 0) return new Rectangle[0];
            if (options.Layout == LayoutMode.Custom && HasSavedLayout(options, ids))
                return ids.Select(id => Project(work, options.Zones.First(z => z.EntryId == id))).ToArray();

            int gap = Math.Max(0, Math.Min((int)Math.Round(options.Gap * scale),
                Math.Min(work.Width, work.Height) / (2 * (count + 1))));
            Rectangle inside = Rectangle.Inflate(work, -gap, -gap);
            if (count == 1) return new[] { inside };

            if (options.Layout == LayoutMode.Focus && inside.Width >= gap + 2)
            {
                int first = Math.Max(1, Math.Min(inside.Width - gap - 1,
                    (int)Math.Round((inside.Width - gap) * options.PrimaryPercent / 100.0)));
                var left = new Rectangle(inside.X, inside.Y, first, inside.Height);
                var side = new Rectangle(left.Right + gap, inside.Top, inside.Width - gap - first, inside.Height);
                int columns = count <= 4 ? 1 : BalancedColumns(side, count - 1);
                return new[] { left }.Concat(Grid(side, count - 1, columns, gap)).ToArray();
            }

            int cols;
            switch (options.Layout)
            {
                case LayoutMode.Columns: cols = count; break;
                case LayoutMode.Rows: cols = 1; break;
                case LayoutMode.Custom: cols = Math.Min(count, Math.Max(1, options.Columns)); break;
                default: cols = BalancedColumns(inside, count); break;
            }
            return Grid(inside, count, cols, gap).ToArray();
        }

        private static int BalancedColumns(Rectangle area, int count)
        {
            if (count == 2) return area.Width >= area.Height ? 2 : 1;
            double ratio = (double)area.Width / Math.Max(1, area.Height);
            // A target aspect of 1.5 suits editors and chat windows. Two by two remains balanced.
            return Math.Max(1, Math.Min(count, (int)Math.Round(Math.Sqrt(count * ratio / 1.5))));
        }

        private static IEnumerable<Rectangle> Grid(Rectangle area, int count, int columns, int gap)
        {
            int rows = (count + columns - 1) / columns;
            // A narrow secondary pane or very small diagram may not have room for the
            // requested gap. Preserve a positive pixel in each cell before allocating gaps.
            if (rows > 1) gap = Math.Min(gap, Math.Max(0, (area.Height - rows) / (rows - 1)));
            if (columns > 1) gap = Math.Min(gap, Math.Max(0, (area.Width - columns) / (columns - 1)));
            int h = area.Height - (rows - 1) * gap;
            for (int row = 0; row < rows; row++)
            {
                int n = Math.Min(columns, count - row * columns);
                int w = area.Width - (n - 1) * gap;
                int y = area.Y + row * gap + h * row / rows;
                int height = h * (row + 1) / rows - h * row / rows;
                for (int col = 0; col < n; col++)
                {
                    int x = area.X + col * gap + w * col / n;
                    int width = w * (col + 1) / n - w * col / n;
                    yield return new Rectangle(x, y, Math.Max(1, width), Math.Max(1, height));
                }
            }
        }

        public static SavedZone Capture(string entryId, Rectangle area, Rectangle frame)
        {
            Rectangle clipped = Rectangle.Intersect(area, frame);
            if (clipped.Width < 60 || clipped.Height < 40) return null;
            return new SavedZone
            {
                EntryId = entryId,
                X = (clipped.Left - area.Left) / (double)area.Width,
                Y = (clipped.Top - area.Top) / (double)area.Height,
                Width = clipped.Width / (double)area.Width,
                Height = clipped.Height / (double)area.Height
            };
        }

        private static Rectangle Project(Rectangle area, SavedZone zone)
        {
            int left = Math.Min(area.Width - 1, (int)Math.Round(area.Width * zone.X));
            int top = Math.Min(area.Height - 1, (int)Math.Round(area.Height * zone.Y));
            int right = Math.Min(area.Width, (int)Math.Round(area.Width * (zone.X + zone.Width)));
            int bottom = Math.Min(area.Height, (int)Math.Round(area.Height * (zone.Y + zone.Height)));
            return new Rectangle(area.X + left, area.Y + top, Math.Max(1, right - left), Math.Max(1, bottom - top));
        }
    }
}
