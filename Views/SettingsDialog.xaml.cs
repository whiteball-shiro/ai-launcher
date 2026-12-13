using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AILauncher.Models;
using Forms = System.Windows.Forms;

namespace AILauncher.Views
{
    public partial class SettingsDialog : Window
    {
        private bool _initialized;
        public WorkbenchSettings Result { get; private set; }
        public string SelectedCloseBehavior { get; private set; }

        public SettingsDialog(WorkbenchSettings options, string closeBehavior)
        {
            InitializeComponent();
            var work = SystemParameters.WorkArea;
            MinHeight = Math.Min(MinHeight, work.Height);
            MinWidth = Math.Min(MinWidth, work.Width);
            Height = Math.Min(Height, work.Height);
            Width = Math.Min(Width, work.Width);
            ColorSample.SizeChanged += delegate { Refresh(); };
            Result = options;
            Start.Text = options.ColorA;
            End.Text = options.ColorB;
            Gradient.IsChecked = options.Gradient;
            Hover.IsChecked = options.HoverLaunch;
            Motion.IsChecked = options.Motion;
            Auto.IsChecked = options.AutoArrange;
            Tray.IsChecked = closeBehavior == LauncherConfig.CloseBehaviorMinimizeToTray;
            Angle.Value = options.Angle;
            Gap.Value = options.Gap;
            ColumnNumber.Value = options.Columns;
            PrimarySize.Value = options.PrimaryPercent;
            LayoutChoice.ItemsSource = Services.LayoutEngine.Labels;
            LayoutChoice.SelectedIndex = (int)options.Layout;
            _initialized = true;
            Refresh();
        }

        private void Refresh()
        {
            if (!_initialized) return;
            Result.Gradient = Gradient.IsChecked == true;
            Angle.IsEnabled = EndPanel.IsEnabled = Result.Gradient;
            EndPanel.Opacity = Result.Gradient ? 1 : .4;
            Result.Angle = (int)Angle.Value;
            Result.Layout = (LayoutMode)LayoutChoice.SelectedIndex;
            Result.Gap = (int)Gap.Value;
            Result.PrimaryPercent = (int)PrimarySize.Value;
            Result.Columns = (int)ColumnNumber.Value;
            AngleLabel.Text = "渐变角度  " + Result.Angle + "°";
            GapLabel.Text = "间距  " + Result.Gap + " px";
            PrimaryLabel.Text = "主窗口  " + Result.PrimaryPercent + "%";
            ColumnLabel.Text = "自定义  " + Result.Columns + " 列";
            Forget.IsEnabled = Result.Zones.Count > 0;
            ZoneNote.Text = Result.Zones.Count > 0 ? "已记住 " + Result.Zones.Count + " 个窗口。自定义优先使用记忆位置。" :
                "主副布局按比例，自定义按列数。也可在主页记住手动摆放的位置。";
            var a = WorkbenchSettings.SanitizeHex(Start.Text, null);
            var b = WorkbenchSettings.SanitizeHex(End.Text, null);
            Apply.IsEnabled = a != null && (b != null || !Result.Gradient);
            Validation.Text = Apply.IsEnabled ? "" : "请输入有效的六位十六进制颜色。";
            if (!Apply.IsEnabled) return;
            Result.ColorA = a;
            if (b != null) Result.ColorB = b;
            ChooseA.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Result.ColorA));
            ChooseB.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Result.ColorB));
            ColorSample.Background = WorkbenchTheme.Surface(Result, ColorSample.ActualWidth, ColorSample.ActualHeight);
            Contrast.Background = WorkbenchTheme.ContrastVeil(Result);
            Resources["Primary"] = WorkbenchTheme.Accent(Result);
        }

        private void Preview_Changed(object sender, RoutedEventArgs e) { Refresh(); }
        private void Color_Changed(object sender, TextChangedEventArgs e) { Refresh(); }
        private void Slider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) { Refresh(); }
        private void Layout_Changed(object sender, SelectionChangedEventArgs e) { Refresh(); }
        private void Forget_Click(object sender, RoutedEventArgs e) { Result.Zones.Clear(); Refresh(); }

        private void Pick_Click(object sender, RoutedEventArgs e)
        {
            var box = sender == ChooseA ? Start : End;
            using (var picker = new Forms.ColorDialog())
            {
                picker.FullOpen = true;
                picker.Color = System.Drawing.ColorTranslator.FromHtml(WorkbenchSettings.SanitizeHex(box.Text, "#147969"));
                if (picker.ShowDialog() == Forms.DialogResult.OK)
                    box.Text = string.Format("#{0:X2}{1:X2}{2:X2}", picker.Color.R, picker.Color.G, picker.Color.B);
            }
        }

        private void Preset_Click(object sender, RoutedEventArgs e)
        {
            var colors = ((Button)sender).Tag.ToString().Split(',');
            Start.Text = colors[0]; End.Text = colors[1];
            Refresh();
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            Refresh();
            if (!Apply.IsEnabled) return;
            SelectedCloseBehavior = Tray.IsChecked == true ? LauncherConfig.CloseBehaviorMinimizeToTray : LauncherConfig.CloseBehaviorExit;
            Result.HoverLaunch = Hover.IsChecked == true;
            Result.Motion = Motion.IsChecked == true;
            Result.AutoArrange = Auto.IsChecked == true;
            DialogResult = true;
        }
    }
}
