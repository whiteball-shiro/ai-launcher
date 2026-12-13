using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AILauncher.Models;
using AILauncher.Services;
using Forms = System.Windows.Forms;

namespace AILauncher.Views
{
    public partial class MainWindow : Window
    {
        private readonly ConfigService _storage = new ConfigService();
        private readonly WindowSession _session;
        private readonly LauncherConfig _config;
        private readonly DispatcherTimer _health = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.75) };
        private readonly bool _demo = App.Demo || !string.IsNullOrEmpty(App.ScreenshotOutputPath);
        private readonly bool _capture = !string.IsNullOrEmpty(App.ScreenshotOutputPath);
        private bool _ready, _closed, _exit;
        private Forms.NotifyIcon _tray;
        private System.Drawing.Icon _trayImage;
        private WindowState _beforeMinimize;
        private WorkbenchSettings Options { get { return _config.Workbench; } }
        private List<AppEntry> Entries { get { return _config.Entries; } }
        private bool Animate { get { return !_capture && Options.Motion && SystemParameters.ClientAreaAnimation; } }

        public MainWindow()
        {
            InitializeComponent();
            _session = new WindowSession(Status, ChooseWindow, WindowTarget.Resolve);
            _config = _demo ? Sample() : _storage.Load();
            if (_demo) DemoLabel.Visibility = Visibility.Visible;
            if (!_capture)
            {
                var work = SystemParameters.WorkArea;
                MinWidth = Math.Min(MinWidth, work.Width);
                MinHeight = Math.Min(MinHeight, work.Height);
                Width = Math.Min(Width, work.Width);
                Height = Math.Min(Height, work.Height);
                // Keep controls reachable on tiny work areas (high DPI, portrait displays).
                double ratio = Math.Min(1, Math.Min(work.Width / 900, work.Height / 610));
                if (ratio > 0 && ratio < 1) Board.LayoutTransform = new ScaleTransform(ratio, ratio);
            }
            _ready = true;
            ApplySettings();
            RefreshEntries();
            RefreshHistory();
            if (_demo) FillDemoRelay();
            Status(_storage.Warning ?? (_demo ? "演示数据 · 不会读写你的应用配置。" :
                "就绪 · 可从开始菜单添加应用，或拖入 .exe 和 .lnk。"));
            _hoverTimer.Tick += HoverTick;
            _health.Tick += delegate
            {
                if (_session.Refresh(Entries))
                {
                    RefreshMap();
                    if (Options.AutoArrange && !Entries.Any(a => a.Pending)) RequestArrangement(false);
                }
            };
            Loaded += OnReady;
            Deactivated += delegate { CancelHover(); };
            SizeChanged += delegate { if (_ready) { CancelHover(); FitBoard(); } };
            StateChanged += delegate
            {
                CancelHover();
                if (WindowState != WindowState.Minimized) _beforeMinimize = WindowState;
                Frame.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
                MaxButton.Content = WindowState == WindowState.Maximized ? "❐" : "□";
            };
            if (_capture) ContentRendered += Screenshot;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var handle = new WindowInteropHelper(this).Handle;
            if (!_demo) TaskbarIdentity.Apply(handle, Title);
            DialogCorners.Apply(handle);
        }

        private async void OnReady(object sender, RoutedEventArgs e)
        {
            Loaded -= OnReady;
            FitBoard();
            RefreshMap();
            if (Animate)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var duration = TimeSpan.FromMilliseconds(360);
                Board.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { FillBehavior = FillBehavior.Stop });
                Board.RenderTransform.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(14, 0, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
                PulseMap();
            }
            if (_demo) return;
            InitializeTray();
            _health.Start();
            foreach (var entry in Entries.ToArray())
            {
                if (_closed) break;
                if (Entries.Contains(entry)) await ReadIcon(entry);
            }
        }

        private void ApplySettings()
        {
            CancelHover();
            Options.Normalize();
            Resources["Primary"] = WorkbenchTheme.Accent(Options);
            Hero.Background = WorkbenchTheme.Surface(Options, Hero.ActualWidth, Hero.ActualHeight);
            Veil.Background = WorkbenchTheme.ContrastVeil(Options);
            AutoBox.IsChecked = Options.AutoArrange;
            HoverHint.Text = Options.HoverLaunch ? "悬停 AI 图标 3 秒打开  ·  Esc 取消" : "悬停启动已关闭";
            UpdateTabs();
            RefreshMap();
            if (!Animate) Sweep.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, null);
        }

        private void Preferences_Click(object sender, RoutedEventArgs e)
        {
            CancelHover();
            var dialog = new SettingsDialog(Options.Clone(), _config.CloseBehavior) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            var current = Options;
            var next = dialog.Result;
            bool reflow = current.Layout != next.Layout || current.Columns != next.Columns ||
                current.PrimaryPercent != next.PrimaryPercent || current.Gap != next.Gap ||
                current.AutoArrange != next.AutoArrange || current.Zones.Count != next.Zones.Count;
            _config.Workbench = next;
            _config.CloseBehavior = dialog.SelectedCloseBehavior;
            ApplySettings();
            Save("已应用外观与偏好。");
            if (reflow)
            {
                StopReflow();
                if (Options.AutoArrange) RequestArrangement(false);
            }
        }

        private void FitBoard()
        {
            var width = LibraryPane.ActualWidth;
            if (width <= 0) return;
            Cards.Tag = width < 503 ? 2 : width < 661 ? 3 : Math.Max(4, Math.Min(7, (int)((width + 10) / 192)));
            Resources["CardHeight"] = Math.Max(132, Math.Min(178, Math.Floor((ActualHeight - 465) / 2)));
            SearchFrame.Width = width >= 595 ? 160 : Math.Max(70, width - 368);
            SearchHint.Text = SearchFrame.Width >= 142 ? "搜索应用   Ctrl+F" : "搜索";
            DiagramPane.Visibility = width < 495 ? Visibility.Collapsed : Visibility.Visible;
            var panel = (System.Windows.Controls.Grid)DiagramPane.Parent;
            panel.ColumnDefinitions[2].Width = width < 495 ? new GridLength(0) :
                new GridLength(Math.Min(220, Math.Max(102, width - 422)));
            Draft.Height = Math.Max(106, Math.Min(225, 126 + (ActualHeight - 804) * .35));
        }

        private void Status(string text)
        {
            if (!_closed) StatusLine.Text = text;
        }

        private bool Save(string message)
        {
            if (_demo)
            {
                Status("演示模式 · " + message + " 本次更改不会保存。");
                return true;
            }
            try
            {
                _storage.Save(_config);
                Status(message);
                return true;
            }
            catch (Exception ex)
            {
                Status("更改只在本次会话生效，保存失败：" + ex.Message);
                return false;
            }
        }

        private bool Confirm(string text, string title)
        {
            CancelHover();
            return DialogCorners.ShowSystemDialog(() => MessageBox.Show(this, text, title, MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No)) == MessageBoxResult.Yes;
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key != Key.Escape && _dwell.ActiveId != null) CancelHover();
            if (e.Key == Key.Escape)
            {
                if (_dwell.ActiveId != null) CancelHover();
                else if (SearchBox.IsKeyboardFocusWithin) SearchBox.Clear();
                else { base.OnPreviewKeyDown(e); return; }
                e.Handled = true;
            }
            else if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                CancelHover();
                switch (e.Key)
                {
                    case Key.F: SearchBox.Focus(); SearchBox.SelectAll(); break;
                    case Key.N: Add_Click(this, new RoutedEventArgs()); break;
                    case Key.L: Arrange_Click(this, new RoutedEventArgs()); break;
                    case Key.OemComma: Preferences_Click(this, new RoutedEventArgs()); break;
                    case Key.Enter:
                        if (!RelayPanel.IsKeyboardFocusWithin || !CopyOpen.IsEnabled) { base.OnPreviewKeyDown(e); return; }
                        CopyOpen_Click(this, new RoutedEventArgs()); break;
                    default: base.OnPreviewKeyDown(e); return;
                }
                e.Handled = true;
            }
            base.OnPreviewKeyDown(e);
        }

        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            CancelHover();
            base.OnPreviewMouseDown(e);
        }

        private void InitializeTray()
        {
            try
            {
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("显示工作台", null, delegate { RestoreFromTray(); });
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("退出工作台", null, delegate { _exit = true; Close(); });
                _trayImage = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
                _tray = new Forms.NotifyIcon
                {
                    Icon = _trayImage ?? System.Drawing.SystemIcons.Application,
                    Text = "Halo · AI 工作台", ContextMenuStrip = menu, Visible = true
                };
                _tray.DoubleClick += delegate { RestoreFromTray(); };
            }
            catch (Exception) { Status("系统托盘不可用，关闭按钮将直接退出工作台。"); }
        }

        internal void RestoreFromTray()
        {
            if (_closed) return;
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = _beforeMinimize;
            Activate();
        }

        private void Close_Click(object sender, RoutedEventArgs e) { Close(); }
        private void Maximize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
        private void Minimize_Click(object sender, RoutedEventArgs e) { WindowState = WindowState.Minimized; }

        protected override void OnClosing(CancelEventArgs e)
        {
            CancelHover();
            if (!_exit && _tray != null && _config.CloseBehavior == LauncherConfig.CloseBehaviorMinimizeToTray)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            if (!_demo && (_request != null || !string.IsNullOrWhiteSpace(Draft.Text) || _log.Items.Any()) &&
                !Confirm("退出将清空本次会话中的正文和交接记录，并停止未完成的本机请求。已打开的应用不会关闭。", "退出工作台？"))
            {
                _exit = false;
                e.Cancel = true;
                return;
            }
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            _closed = true;
            _health.Stop();
            _hoverTimer.Stop();
            _session.Dispose();
            if (_request != null) _request.Cancel();
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.ContextMenuStrip.Dispose();
                _tray.Dispose();
            }
            if (_trayImage != null) _trayImage.Dispose();
            base.OnClosed(e);
        }

        private void Screenshot(object sender, EventArgs e)
        {
            ContentRendered -= Screenshot;
            try
            {
                UpdateLayout();
                RefreshMap();
                UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(ActualWidth), (int)Math.Ceiling(ActualHeight),
                    96, 96, PixelFormats.Pbgra32);
                bitmap.Render(Frame);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = new System.IO.FileStream(App.ScreenshotOutputPath,
                    System.IO.FileMode.CreateNew, System.IO.FileAccess.Write)) encoder.Save(stream);
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法写入截图。请指定一个不存在的 PNG 文件名。\n" + ex.Message, "Halo");
            }
            finally { Close(); }
        }

        // Screenshots, demos and tests never read the user's real applications or chat text.
        private static LauncherConfig Sample()
        {
            var cfg = new LauncherConfig();
            var marks = new ResourceDictionary
            {
                Source = new Uri("/AILauncher;component/Views/DemoIcons.xaml", UriKind.Relative)
            };
            string[] names = { "ChatGPT", "Claude", "Gemini", "DeepSeek", "Word", "Excel", "PowerPoint", "Obsidian" };
            string[] colors = { "#143C39", "#BE603F", "#4264BF", "#3566DE", "#1B61B9", "#17825A", "#CA562D", "#7451B7" };
            string[] glyphs = { "G", "C", "✦", "D", "W", "X", "P", "O" };
            for (int i = 0; i < names.Length; i++)
                cfg.Entries.Add(new AppEntry
                {
                    Id = "demo" + i, Name = names[i], IconSource = (ImageSource)marks["Sample" + i], Category = i < 4 ? AppEntry.Ai : AppEntry.Desktop,
                    AccentColor = colors[i], GlyphText = glyphs[i], Managed = i == 0 || i == 1 || i == 4,
                    Selected = i == 0 || i == 1 || i == 4, LaunchType = LaunchType.Executable
                });
            cfg.Entries[3].LocalEndpoint = "http://127.0.0.1:1234/v1";
            cfg.Entries[3].LocalModel = "DeepSeek · 仅演示";
            cfg.Workbench.Layout = LayoutMode.Focus;
            return cfg;
        }
    }
}
