using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using AILauncher.Models;
using AILauncher.Services;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace AILauncher.Views
{
    public partial class MainWindow
    {
        private int _layoutTicket;
        private bool _arranging;

        private void Hero_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (Artwork == null) return;
            Artwork.Clip = new RectangleGeometry(new Rect(e.NewSize), 17, 17);
            if (_ready) Hero.Background = WorkbenchTheme.Surface(Options, e.NewSize.Width, e.NewSize.Height);
        }

        private void LayoutMap_SizeChanged(object sender, SizeChangedEventArgs e) { RefreshMap(); }

        private void RefreshMap()
        {
            if (!_ready || LayoutMap == null) return;
            int count = Entries.Count(e => e.Managed);
            WindowCount.Text = count == 0 ? "尚未接入窗口" : count + " 个窗口已接入";
            var active = _demo ? Entries.Where(e => e.Managed).ToList() : _session.Arrangeable(Entries);
            bool sample = active.Count == 0;
            var ids = sample ? new List<string> { "01", "02", "03" } : active.Select(e => e.Id).ToList();
            var mode = Options.Layout;
            string label = LayoutEngine.Labels[(int)mode];
            if (mode == LayoutMode.Custom)
                label = LayoutEngine.HasSavedLayout(Options, ids) ? "记忆位置" : Options.Columns + " 列";
            MapCaption.Text = label + (sample ? " · 示例" : " · 布局预览");
            int width = (int)LayoutMap.ActualWidth;
            int height = (int)LayoutMap.ActualHeight;
            if (width < 20 || height < 12) return;
            LayoutMap.Children.Clear();
            var preview = Options.Clone();
            preview.Gap = Options.Gap == 0 ? 0 : Math.Max(2, Math.Min(6, Options.Gap / 4));
            var cells = LayoutEngine.Calculate(new Drawing.Rectangle(0, 0, width, height), ids, preview);
            for (int index = 0; index < cells.Length; index++)
            {
                var cell = cells[index];
                bool first = index == 0;
                string text = sample ? ids[index] : active[index].Name;
                var tile = new Border
                {
                    Width = cell.Width, Height = cell.Height, CornerRadius = new CornerRadius(4),
                    Background = new SolidColorBrush(first ? Color.FromArgb(227, 241, 255, 253) : Color.FromArgb(55, 255, 255, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(100, 255, 255, 255)), BorderThickness = new Thickness(1),
                    ToolTip = text
                };
                if (cell.Height > 17 && cell.Width > 20)
                    tile.Child = new TextBlock
                    {
                        Text = cell.Width < 54 && !sample ? (index + 1).ToString("00") : text, Foreground = first ? WorkbenchTheme.Accent(Options) : Brushes.White,
                        FontSize = cell.Width > 60 ? 11 : 10, FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center,
                        TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
                    };
                Canvas.SetTop(tile, cell.Y);
                Canvas.SetLeft(tile, cell.X);
                LayoutMap.Children.Add(tile);
            }
        }

        private void PulseMap()
        {
            if (!Animate) return;
            LayoutMap.BeginAnimation(OpacityProperty, new DoubleAnimation(.3, 1, TimeSpan.FromMilliseconds(260))
                { FillBehavior = FillBehavior.Stop });
            Sweep.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(30, -320, TimeSpan.FromMilliseconds(1250))
                { FillBehavior = FillBehavior.Stop, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut } });
        }

        private void UpdateTabs()
        {
            foreach (RadioButton tab in LayoutTabs.Children)
                tab.IsChecked = (int)Options.Layout == int.Parse(tab.Tag.ToString());
        }

        private void Layout_Click(object sender, RoutedEventArgs e)
        {
            Options.Layout = (LayoutMode)int.Parse(((RadioButton)sender).Tag.ToString());
            RefreshMap();
            PulseMap();
            Save(Options.Layout == LayoutMode.Custom ?
                "自定义：可在「外观与设置」中修改列数，或摆好窗口后点「记住位置」。" : "已选择" + LayoutEngine.Labels[(int)Options.Layout] + "布局。");
            if (Options.AutoArrange) RequestArrangement(false);
        }

        private void Auto_Click(object sender, RoutedEventArgs e)
        {
            Options.AutoArrange = AutoBox.IsChecked == true;
            Save(Options.AutoArrange ? "同时接入至少两个可调整窗口时将自动排列。" : "已暂停自动排列。");
            StopReflow();
            if (Options.AutoArrange) RequestArrangement(false);
        }

        private void StopReflow()
        {
            _layoutTicket++;
            _session.CancelArrangement();
            _arranging = false;
        }
        private Drawing.Rectangle WorkArea
        {
            get { return Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea; }
        }

        private void Arrange_Click(object sender, RoutedEventArgs e) { RequestArrangement(true); }

        // Coalesce races from group launches. A later choice, restore, or detach invalidates old callbacks.
        private async void RequestArrangement(bool explicitRequest)
        {
            StopReflow();
            int ticket = _layoutTicket;
            if (!explicitRequest) await Task.Delay(240);
            if (_closed || ticket != _layoutTicket || (!Options.AutoArrange && !explicitRequest)) return;
            RefreshMap();
            if (_demo)
            {
                if (explicitRequest) Status("演示模式 · 已更新布局预览，未移动真实窗口。");
                PulseMap();
                return;
            }
            if (!explicitRequest && _session.Arrangeable(Entries).Count < 2) return;
            _arranging = true;
            try
            {
                PulseMap();
                var source = PresentationSource.FromVisual(this);
                double dpi = source == null || source.CompositionTarget == null ? 1 : source.CompositionTarget.TransformToDevice.M11;
                await _session.ArrangeAsync(Entries, WorkArea, dpi, Options.Clone(), explicitRequest);
            }
            catch (Exception ex) { Status("无法完成排列：" + ex.Message); }
            finally { if (ticket == _layoutTicket) _arranging = false; }
        }

        private void Remember_Click(object sender, RoutedEventArgs e)
        {
            if (_arranging || Entries.Any(a => a.Pending))
            {
                Status("请等应用启动和排列完成后再记住位置。");
                return;
            }
            if (_demo) { Status("演示模式 · 正式版会记录当前屏幕上各个应用的相对位置。"); return; }
            StopReflow();
            var zones = _session.Capture(Entries, WorkArea);
            if (zones == null || zones.Count < 2)
            {
                Status("请在工作台所在屏幕上摆好至少两个已接入、未最小化的可调整窗口。");
                return;
            }
            if (Options.Zones.Count > 0 && !Confirm("用当前窗口位置覆盖已保存的自定义布局？", "更新布局")) return;
            Options.Zones = zones;
            Options.Layout = LayoutMode.Custom;
            UpdateTabs();
            RefreshMap();
            PulseMap();
            Save("已记住 " + zones.Count + " 个应用的相对位置，下次选择「自定义」即可恢复。");
        }

        private void Restore_Click(object sender, RoutedEventArgs e)
        {
            StopReflow();
            Options.AutoArrange = false;
            AutoBox.IsChecked = false;
            if (_demo) { Status("演示模式 · 已暂停自动排列。"); return; }
            if (Save("已暂停自动排列。")) _session.Restore();
            else
            {
                _session.Restore();
                Status("已请求还原窗口；无法保存新的排列偏好。");
            }
            RefreshMap();
        }

        // A dialog is only shown for a direct, user-initiated action. Hover never picks an
        // arbitrary document if two same-application windows are open.
        private IManagedWindow ChooseWindow(AppEntry entry, IList<IManagedWindow> windows)
        {
            CancelHover();
            var dialog = new Window
            {
                Owner = this, Title = "选择 " + entry.Name + " 窗口", Width = 450, Height = 325,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                FontFamily = FontFamily, ResizeMode = ResizeMode.CanResizeWithGrip, MinWidth = 300, MinHeight = 200
            };
            var panel = new DockPanel { Margin = new Thickness(16) };
            var choices = new ListBox { ItemsSource = windows, DisplayMemberPath = "Title", SelectedIndex = 0 };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0) };
            var cancel = new Button { Content = "取消", IsCancel = true, Style = (Style)FindResource("Action") };
            var accept = new Button { Content = "选择窗口", IsDefault = true, Margin = new Thickness(10, 0, 0, 0),
                Style = (Style)FindResource("PrimaryAction") };
            accept.Click += delegate { if (choices.SelectedItem != null) dialog.DialogResult = true; };
            buttons.Children.Add(cancel);
            buttons.Children.Add(accept);
            DockPanel.SetDock(buttons, Dock.Bottom);
            panel.Children.Add(buttons);
            panel.Children.Add(choices);
            dialog.Content = panel;
            return dialog.ShowDialog() == true ? (IManagedWindow)choices.SelectedItem : null;
        }
    }
}
