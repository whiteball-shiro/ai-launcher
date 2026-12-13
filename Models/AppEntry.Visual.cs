using System.Windows.Media;

namespace AILauncher.Models
{
    public partial class AppEntry
    {
        private ImageSource _icon;
        public ImageSource IconSource
        {
            get { return _icon; }
            set { _icon = value; Changed("IconSource", "HasIconSource", "ShowFallbackGlyph"); }
        }
        public bool HasIconSource { get { return _icon != null; } }
        public bool ShowFallbackGlyph { get { return _icon == null; } }
        public Brush AccentBrush { get { return MakeBrush(255); } }
        public Brush AccentSoftBrush { get { return MakeBrush(32); } }
        public Brush GlyphBrush
        {
            get
            {
                Color c = ((SolidColorBrush)AccentBrush).Color;
                // White text is not legible on very bright theme colors.
                return .2126 * c.ScR + .7152 * c.ScG + .0722 * c.ScB > .179 ? Brushes.Black : Brushes.White;
            }
        }

        private Brush MakeBrush(byte alpha)
        {
            string hex = WorkbenchSettings.SanitizeHex(AccentColor, "#14786C");
            Color c = (Color)ColorConverter.ConvertFromString(hex);
            c.A = alpha;
            var brush = new SolidColorBrush(c);
            brush.Freeze();
            return brush;
        }
    }
}
