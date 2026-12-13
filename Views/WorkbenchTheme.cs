using System;
using System.Windows;
using System.Windows.Media;
using AILauncher.Models;

namespace AILauncher.Views
{
    internal static class WorkbenchTheme
    {
        private static Color Read(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }

        // An absolute projection preserves the selected angle on wide, non-square banners.
        public static Brush Surface(WorkbenchSettings settings, double width, double height)
        {
            Color a = Read(settings.ColorA), b = Read(settings.ColorB);
            if (!settings.Gradient) return new SolidColorBrush(a);
            double radians = settings.Angle * Math.PI / 180;
            double dx = Math.Cos(radians), dy = Math.Sin(radians);
            if (width <= 0 || height <= 0) return new SolidColorBrush(a);
            double d = 0.5 * (width * Math.Abs(dx) + height * Math.Abs(dy));
            return new LinearGradientBrush(a, b, new Point(width / 2 - dx * d, height / 2 - dy * d),
                new Point(width / 2 + dx * d, height / 2 + dy * d)) { MappingMode = BrushMappingMode.Absolute };
        }

        public static Brush ContrastVeil(WorkbenchSettings settings)
        {
            // Keep white type legible even when a user picks a very light background.
            var a = Read(settings.ColorA);
            var b = settings.Gradient ? Read(settings.ColorB) : a;
            int alpha = 4;
            while (alpha < 200 && Math.Max(Brightness(Composite(a, alpha)), Brightness(Composite(b, alpha))) > .16)
                alpha += 2;
            return new SolidColorBrush(Color.FromArgb((byte)alpha, 6, 23, 31));
        }

        private static Color Composite(Color color, int alpha)
        {
            return Color.FromRgb(
                (byte)Math.Round((color.R * (255 - alpha) + 6 * alpha) / 255.0),
                (byte)Math.Round((color.G * (255 - alpha) + 23 * alpha) / 255.0),
                (byte)Math.Round((color.B * (255 - alpha) + 31 * alpha) / 255.0));
        }

        private static double Brightness(Color c) { return .2126 * c.ScR + .7152 * c.ScG + .0722 * c.ScB; }

        public static SolidColorBrush Accent(WorkbenchSettings settings)
        {
            var c = Read(settings.Gradient ? settings.ColorB : settings.ColorA);
            while (Brightness(c) > .17)
                c = Color.FromRgb((byte)(c.R * .92), (byte)(c.G * .92), (byte)(c.B * .92));
            return new SolidColorBrush(c);
        }
    }
}
