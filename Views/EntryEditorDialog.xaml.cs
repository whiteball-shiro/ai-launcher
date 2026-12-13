using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using AILauncher.Models;
using AILauncher.Services;

namespace AILauncher.Views
{
    public partial class EntryEditorDialog : Window
    {
        private readonly AppEntry _originalEntry;
        private List<StartMenuAppCandidate> _allCandidates = new List<StartMenuAppCandidate>();
        private string _target;
        private LaunchType _launchType;
        private string _suggestedName;
        private double _hue;
        private double _saturation;
        private double _brightness;
        private bool _updatingColorText;

        public AppEntry ResultEntry { get; private set; }

        private readonly IList<AppEntry> _existing;
        private bool _explicitKind;
        private bool _closed;

        public EntryEditorDialog(AppEntry entryToEdit, string initialPath, IList<AppEntry> existing)
        {
            InitializeComponent();
            DialogSurface.SizeChanged += delegate(object sender, SizeChangedEventArgs e)
            {
                var bounds = new Rect(new Point(), e.NewSize);
                double radius = WindowOutline.CornerRadius.TopLeft;
                DialogSurface.Clip = new RectangleGeometry(bounds, radius, radius);
            };

            _originalEntry = entryToEdit;
            _existing = existing;
            var work = SystemParameters.WorkArea;
            MinHeight = Math.Min(MinHeight, work.Height);
            MinWidth = Math.Min(MinWidth, work.Width);
            Height = Math.Min(Height, work.Height);
            Width = Math.Min(Width, work.Width);
            if (Width > 0 && Width < 680)
                DialogSurface.LayoutTransform = new ScaleTransform(Width / 680, Width / 680);
            Closed += delegate { _closed = true; };
            if (entryToEdit != null)
            {
                Title = "编辑应用与入口";
                Endpoint.Text = entryToEdit.LocalEndpoint ?? "";
                Model.Text = entryToEdit.LocalModel ?? "";
                SetKind(entryToEdit.IsAi);
                _explicitKind = true;
                NameBox.Text = entryToEdit.Name ?? string.Empty;
                SetSource(entryToEdit.LaunchType, entryToEdit.Target);
            }

            AccentColorBox.Text = entryToEdit == null || string.IsNullOrWhiteSpace(entryToEdit.AccentColor)
                ? "#38BDF8" : entryToEdit.AccentColor;
            if (initialPath != null) ChooseLocalFile(initialPath);
            Loaded += delegate { ScanCandidates(); if (initialPath == null && entryToEdit == null) SearchBox.Focus(); };
        }

        private void SetSource(LaunchType type, string target)
        {
            _launchType = type;
            _target = target;
            TargetLabel.Text = target ?? "";
            if (!_explicitKind) SetKind(EntryRules.IsAiClient("", target, type));
            ValidationText.Text = string.Empty;
        }

        private void SuggestName(string name)
        {
            if (string.IsNullOrWhiteSpace(NameBox.Text) ||
                (_originalEntry == null && NameBox.Text == _suggestedName))
                NameBox.Text = name;
            _suggestedName = name;
        }

        private void RefreshCandidateList(string query)
        {
            string q = query == null ? string.Empty : query.Trim();
            List<StartMenuAppCandidate> filtered = new List<StartMenuAppCandidate>();
            foreach (StartMenuAppCandidate c in _allCandidates)
            {
                if (OnlyAi.IsChecked == true && !EntryRules.IsAiClient(c.Name, c.Target, c.LaunchType)) continue;
                if (string.IsNullOrEmpty(q) ||
                    (c.Name != null && c.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (c.Target != null && c.Target.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    filtered.Add(c);
                }
            }
            StartMenuListBox.ItemsSource = filtered;
            CandidateStatus.Text = filtered.Count == 0 ? "未找到应用，可手动浏览" : filtered.Count + " 个候选入口";
        }

        private void OnlyAi_Click(object sender, RoutedEventArgs e) { RefreshCandidateList(SearchBox.Text); }
        private void SetKind(bool ai)
        {
            AsAi.IsChecked = ai;
            AsOffice.IsChecked = !ai;
            LocalSettings.Visibility = ai ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Kind_Click(object sender, RoutedEventArgs e)
        {
            _explicitKind = true;
            SetKind(AsAi.IsChecked == true);
        }

        private async void ScanCandidates()
        {
            RescanButton.IsEnabled = false;
            CandidateStatus.Text = "正在查找应用…";
            try
            {
                var result = await Task.Run(() => ShellLauncher.GetStartMenuAndRegisteredApps());
                if (_closed) return;
                _allCandidates = result;
                RefreshCandidateList(SearchBox.Text);
            }
            catch (Exception) { CandidateStatus.Text = "未能扫描，可手动浏览"; }
            finally { RescanButton.IsEnabled = true; }
        }

        private void RescanButton_Click(object sender, RoutedEventArgs e)
        {
            ScanCandidates();
        }

        private void DialogSurface_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (SearchBox.IsKeyboardFocusWithin && !SearchBox.IsMouseOver)
                Keyboard.ClearFocus();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            RefreshCandidateList(SearchBox.Text);
        }

        private void StartMenuListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            StartMenuAppCandidate selected = StartMenuListBox.SelectedItem as StartMenuAppCandidate;
            if (selected == null)
            {
                return;
            }

            SetSource(selected.LaunchType, selected.Target);
            SuggestName(selected.Name);
            if (!_explicitKind) SetKind(EntryRules.IsAiClient(selected.Name, selected.Target, selected.LaunchType));
        }

        private void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                CheckFileExists = true, DereferenceLinks = false,
                Filter = "应用程序与快捷方式 (*.exe;*.lnk)|*.exe;*.lnk|可执行程序 (*.exe)|*.exe|快捷方式 (*.lnk)|*.lnk"
            };
            if (DialogCorners.ShowSystemDialog(() => dialog.ShowDialog(this)) != true)
                return;

            ChooseLocalFile(dialog.FileName);
        }

        private void ChooseLocalFile(string path)
        {
            LaunchType type;
            string extension = Path.GetExtension(path);
            if (string.Equals(extension, ".exe", StringComparison.OrdinalIgnoreCase))
                type = LaunchType.Executable;
            else if (string.Equals(extension, ".lnk", StringComparison.OrdinalIgnoreCase))
                type = LaunchType.Shortcut;
            else
            {
                ValidationText.Text = "请选择 .exe 或 .lnk 文件。";
                return;
            }

            string name = Path.GetFileNameWithoutExtension(path);
            StartMenuListBox.SelectedItem = null;
            SetSource(type, path);
            SuggestName(name);
        }

        private static bool TryReadColor(string text, out Color color)
        {
            string hex = (text ?? string.Empty).Trim();
            if (hex.StartsWith("#", StringComparison.Ordinal))
                hex = hex.Substring(1);

            uint rgb;
            if (hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out rgb))
            {
                color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                return true;
            }

            color = Colors.Transparent;
            return false;
        }

        private void AccentColorBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            Color color;
            if (_updatingColorText || !TryReadColor(AccentColorBox.Text, out color))
                return;

            double max = Math.Max(color.R, Math.Max(color.G, color.B));
            double min = Math.Min(color.R, Math.Min(color.G, color.B));
            _brightness = max / 255;
            _saturation = max == 0 ? 0 : (max - min) / max;
            if (max != min)
                _hue = System.Drawing.Color.FromArgb(color.R, color.G, color.B).GetHue() / 360.0;
            RefreshSpectrum(color);
        }

        private static Color FromHsv(double hue, double saturation, double brightness)
        {
            double sector = (hue % 1) * 6;
            double chroma = brightness * saturation;
            double second = chroma * (1 - Math.Abs(sector % 2 - 1));
            double offset = brightness - chroma;
            switch ((int)sector)
            {
                case 0: return ToRgb(chroma, second, 0, offset);
                case 1: return ToRgb(second, chroma, 0, offset);
                case 2: return ToRgb(0, chroma, second, offset);
                case 3: return ToRgb(0, second, chroma, offset);
                case 4: return ToRgb(second, 0, chroma, offset);
                default: return ToRgb(chroma, 0, second, offset);
            }
        }

        private static Color ToRgb(double red, double green, double blue, double offset)
        {
            return Color.FromRgb((byte)Math.Round((red + offset) * 255),
                (byte)Math.Round((green + offset) * 255), (byte)Math.Round((blue + offset) * 255));
        }

        private void Spectrum_MouseDown(object sender, MouseButtonEventArgs e)
        {
            Grid surface = (Grid)sender;
            surface.CaptureMouse();
            PickSpectrumColor(surface, e.GetPosition(surface));
            e.Handled = true;
        }

        private void Spectrum_MouseMove(object sender, MouseEventArgs e)
        {
            Grid surface = (Grid)sender;
            if (surface.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
                PickSpectrumColor(surface, e.GetPosition(surface));
        }

        private void Spectrum_MouseUp(object sender, MouseButtonEventArgs e)
        {
            ((Grid)sender).ReleaseMouseCapture();
        }

        private void PickSpectrumColor(Grid surface, Point position)
        {
            double x = Math.Max(0, Math.Min(1, position.X / surface.ActualWidth));
            if (Equals(surface.Tag, "Hue"))
            {
                _hue = x;
                if (_saturation == 0 || _brightness == 0)
                {
                    _saturation = 1;
                    _brightness = 1;
                }
            }
            else
            {
                _saturation = x;
                _brightness = 1 - Math.Max(0, Math.Min(1, position.Y / surface.ActualHeight));
            }

            Color color = FromHsv(_hue, _saturation, _brightness);
            _updatingColorText = true;
            try
            {
                AccentColorBox.Text = string.Format("#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
            }
            finally
            {
                _updatingColorText = false;
            }
            RefreshSpectrum(color);
        }

        private void Spectrum_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            Color color;
            if (AccentColorBox != null && TryReadColor(AccentColorBox.Text, out color))
                RefreshSpectrum(color);
        }

        private void RefreshSpectrum(Color color)
        {
            if (AccentPreview == null)
                return;

            AccentPreview.Background = new SolidColorBrush(color);
            HueBackground.Background = new SolidColorBrush(FromHsv(_hue, 1, 1));
            double x = _saturation * HueBackground.ActualWidth;
            double y = (1 - _brightness) * HueBackground.ActualHeight;
            Canvas.SetLeft(ColorMarker, x - ColorMarker.Width / 2);
            Canvas.SetTop(ColorMarker, y - ColorMarker.Height / 2);
            Canvas.SetLeft(ColorMarkerInner, x - ColorMarkerInner.Width / 2);
            Canvas.SetTop(ColorMarkerInner, y - ColorMarkerInner.Height / 2);
            Canvas.SetLeft(HueMarker, _hue * ((FrameworkElement)HueMarker.Parent).ActualWidth - HueMarker.Width / 2);
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            string name = NameBox.Text.Trim();
            string target = (_target ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(target))
            {
                ValidationText.Text = "请在左侧选择应用，或浏览本地文件。";
                SearchBox.Focus();
                return;
            }

            if (string.IsNullOrEmpty(name))
            {
                ValidationText.Text = "请填写显示名称。";
                NameBox.Focus();
                return;
            }

            string colorText = AccentColorBox.Text.Trim();
            Color color;
            if (!TryReadColor(colorText, out color))
            {
                ValidationText.Text = "请输入六位十六进制颜色，例如 #38BDF8。";
                AccentColorBox.Focus();
                return;
            }

            AppEntry entry = _originalEntry != null ? _originalEntry.Clone() : new AppEntry();
            if (string.IsNullOrEmpty(entry.Id))
            {
                entry.Id = "custom-" + Guid.NewGuid().ToString("N");
            }
            entry.Name = name;
            entry.LaunchType = _launchType;
            entry.Target = target;
            entry.AccentColor = colorText.StartsWith("#", StringComparison.Ordinal) ? colorText : "#" + colorText;
            entry.GlyphText = EntryRules.Glyph(name);
            entry.Category = AsAi.IsChecked == true ? AppEntry.Ai : AppEntry.Desktop;
            string error;
            if (!EntryRules.IsValidTarget(entry, out error)) { ValidationText.Text = error; return; }
            entry.LocalEndpoint = entry.LocalModel = null;
            if (entry.IsAi && (Endpoint.Text.Trim().Length > 0 || Model.Text.Trim().Length > 0))
            {
                Uri endpoint;
                if (!LocalModelClient.TryEndpoint(Endpoint.Text, out endpoint) || string.IsNullOrWhiteSpace(Model.Text) ||
                    Model.Text.Any(char.IsControl))
                {
                    ValidationText.Text = "请填写有效的本机地址和模型 ID，或将两项都留空。";
                    Endpoint.Focus();
                    return;
                }
                entry.LocalEndpoint = endpoint.AbsoluteUri;
                entry.LocalModel = Model.Text.Trim();
            }
            if (_existing.Any(other => other.Id != entry.Id && EntryRules.IsDuplicate(other, entry)))
            {
                ValidationText.Text = "此入口已存在。若共用本机服务，请填写不同的显示名称和模型。";
                return;
            }
            ResultEntry = entry;
            DialogResult = true;
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
