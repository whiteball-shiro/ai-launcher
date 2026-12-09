using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using AILauncher.Models;
using AILauncher.Services;
using Forms = System.Windows.Forms;

namespace AILauncher.Views
{
    public partial class MainWindow : Window
    {
        private readonly ConfigService _configService;
        private readonly ObservableCollection<AppEntry> _entries;
        private LauncherConfig _config;
        private bool _isLoading;
        private bool _isExiting;
        private Forms.NotifyIcon _trayIcon;
        private readonly DispatcherTimer _clientTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        private AppEntry _pendingEntry;
        private DateTime _pendingUntil;
        private Process _closingProcess;
        private bool _recallVisible;
        private const int ExtendedWindowStyle = -20;
        private const int NoActivateStyle = 0x08000000;
        private const int AppWindowStyle = 0x40000;
        private bool _startupActive;
        private WindowMotion _windowMotion;
        private WindowState _stateBeforeMinimize = WindowState.Normal;
        private bool _restoreAfterMotion;
        private const double RestingRingOpacity = 0.30;
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowStyle(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowStyle(IntPtr window, int index, int value);

        public MainWindow()
        {
            InitializeComponent();
            HeroGlass.Loaded += delegate { UpdateHeroGlass(); };
            HeroGlass.SizeChanged += delegate { UpdateHeroGlass(); };
            WindowSurface.SizeChanged += delegate(object sender, SizeChangedEventArgs args)
            {
                var bounds = new Rect(new System.Windows.Point(), args.NewSize);
                double radius = WindowOutline.CornerRadius.TopLeft;
                WindowSurface.Clip = new System.Windows.Media.RectangleGeometry(bounds, radius, radius);
                if (!_startupActive)
                    SetRestingRing();
            };
            _configService = new ConfigService();
            _entries = new ObservableCollection<AppEntry>();
            AppListBox.ItemsSource = _entries;

            LoadConfiguration();
            RefreshClientState();
            Loaded += delegate { RefreshClientState(); };
            _clientTimer.Tick += delegate { RefreshClientState(); };
            _clientTimer.Start();
            Closed += delegate
            {
                _clientTimer.Stop();
                ClearPendingAction();
                _restoreAfterMotion = false;
                FinishWindowMotion();
            };

            if (!string.IsNullOrEmpty(App.ScreenshotOutputPath))
            {
                ContentRendered += MainWindow_CaptureScreenshotOnce;
            }
            else
            {
                if (SystemParameters.ClientAreaAnimation)
                    PrepareStartupVisual();
                else
                    InitializeTrayIcon();
            }
        }

        private void UpdateHeroGlass()
        {
            double width = HeroGlass.ActualWidth;
            double height = HeroGlass.ActualHeight;
            if (!HeroGlass.IsLoaded || width <= 0 || height <= 0)
                return;

            const double padding = 16;
            System.Windows.Point origin = HeroGlass.TranslatePoint(new System.Windows.Point(), BackgroundLayer);
            HeroBackdropBrush.Viewbox = new Rect(origin.X - padding, origin.Y - padding,
                width + padding * 2, height + padding * 2);
            HeroGlass.Clip = new System.Windows.Media.RectangleGeometry(new Rect(0, 0, width, height), 5, 5);
        }

        private void PrepareStartupVisual()
        {
            _startupActive = true;

            WindowOutline.Visibility = Visibility.Hidden;
            WindowBackdrop.Visibility = Visibility.Hidden;
            MainContent.Visibility = Visibility.Hidden;
            MainContent.IsHitTestVisible = false;
            StartupVisual.Opacity = 1;
            StartupVisual.Visibility = Visibility.Visible;
            SourceInitialized += ConfigureStartupWindow;
            ContentRendered += PlayStartupVisual;
        }

        private void ConfigureStartupWindow(object sender, EventArgs e)
        {
            SourceInitialized -= ConfigureStartupWindow;
            IntPtr handle = new WindowInteropHelper(this).Handle;
            int style = GetWindowStyle(handle, ExtendedWindowStyle);
            // Publish the taskbar button when the splash window becomes visible.
            SetWindowStyle(handle, ExtendedWindowStyle, style | AppWindowStyle | NoActivateStyle);
        }

        private void PlayStartupVisual(object sender, EventArgs e)
        {
            ContentRendered -= PlayStartupVisual;
            if (!_startupActive)
                return;

            var sweepDuration = new Duration(TimeSpan.FromMilliseconds(560));
            StartupRotation.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty,
                new DoubleAnimation(-22, 0, sweepDuration));
            var sweep = new DoubleAnimationUsingKeyFrames();
            sweep.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            sweep.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(240))));
            sweep.KeyFrames.Add(new LinearDoubleKeyFrame(0.22, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(560))));
            sweep.Completed += delegate { RevealStartupInterface(); };
            StartupBeams.BeginAnimation(OpacityProperty, sweep);
        }

        private void RevealStartupInterface()
        {
            if (!_startupActive)
                return;

            double halfWidth = WindowSurface.ActualWidth / 2;
            double halfHeight = WindowSurface.ActualHeight / 2;
            double fullRadius = Math.Sqrt(halfWidth * halfWidth + halfHeight * halfHeight) + 24;
            var clip = new System.Windows.Media.EllipseGeometry(new System.Windows.Point(halfWidth, halfHeight), 0, 0);
            WindowOutline.Clip = clip;
            WindowOutline.Visibility = Visibility.Visible;
            WindowBackdrop.Clip = clip;
            WindowBackdrop.Visibility = Visibility.Visible;
            MainContent.Clip = clip;
            MainContent.Visibility = Visibility.Visible;
            var duration = new Duration(TimeSpan.FromMilliseconds(720));
            var reveal = new DoubleAnimation(0, fullRadius, duration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            reveal.Completed += delegate { CompleteStartupVisual(); };
            clip.BeginAnimation(System.Windows.Media.EllipseGeometry.RadiusXProperty, reveal);
            clip.BeginAnimation(System.Windows.Media.EllipseGeometry.RadiusYProperty, new DoubleAnimation
            {
                From = reveal.From, To = reveal.To, Duration = reveal.Duration, EasingFunction = reveal.EasingFunction
            });

            var expansion = new DoubleAnimation(1, GetRestingRingScale(), duration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            StartupScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, expansion);
            StartupScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, expansion);
            StartupBeams.BeginAnimation(OpacityProperty, new DoubleAnimation(0.22, 0,
                new Duration(TimeSpan.FromMilliseconds(180))));
            StartupVisual.BeginAnimation(OpacityProperty, new DoubleAnimation(1, RestingRingOpacity, duration)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            });
        }

        private void CompleteStartupVisual()
        {
            if (!_startupActive)
                return;
            _startupActive = false;
            SetRestingRing();
            StartupVisual.BeginAnimation(OpacityProperty, null);
            StartupVisual.Opacity = RestingRingOpacity;
            StartupBeams.BeginAnimation(OpacityProperty, null);
            WindowOutline.Clip = null;
            WindowBackdrop.Clip = null;
            MainContent.Clip = null;
            MainContent.Visibility = Visibility.Visible;
            MainContent.IsHitTestVisible = true;
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero)
            {
                int style = GetWindowStyle(handle, ExtendedWindowStyle);
                SetWindowStyle(handle, ExtendedWindowStyle, style & ~NoActivateStyle);
            }
            InitializeTrayIcon();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (_startupActive)
                e.Handled = true;
            base.OnPreviewKeyDown(e);
        }

        private double GetRestingRingScale()
        {
            // Keep a full outer arc in view, independently of the reveal radius.
            return Math.Max(1, 0.94 * Math.Min(WindowSurface.ActualWidth, WindowSurface.ActualHeight) / 188);
        }

        private void SetRestingRing()
        {
            StartupScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, null);
            StartupScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, null);
            StartupScale.ScaleX = GetRestingRingScale();
            StartupScale.ScaleY = StartupScale.ScaleX;
        }

        private void MainWindow_CaptureScreenshotOnce(object sender, EventArgs e)
        {
            ContentRendered -= MainWindow_CaptureScreenshotOnce;
            try
            {
                UpdateLayout();
                int width = (int)Math.Ceiling(ActualWidth);
                int height = (int)Math.Ceiling(ActualHeight);
                if (width > 0 && height > 0)
                {
                    System.Windows.Media.Imaging.RenderTargetBitmap rtb =
                        new System.Windows.Media.Imaging.RenderTargetBitmap(
                            width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    rtb.Render(this);
                    System.Windows.Media.Imaging.PngBitmapEncoder encoder =
                        new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                    using (System.IO.FileStream fs = System.IO.File.Create(App.ScreenshotOutputPath))
                    {
                        encoder.Save(fs);
                    }
                }
            }
            finally
            {
                Close();
            }
        }

        private void LoadConfiguration()
        {
            _isLoading = true;
            try
            {
                _config = _configService.Load();
                _entries.Clear();

                AppEntry selected = null;
                foreach (AppEntry entry in _config.Entries)
                {
                    entry.IconSource = ShellLauncher.LoadEntryIcon(entry, 128);
                    _entries.Add(entry);
                    if (!string.IsNullOrEmpty(_config.SelectedAppId) &&
                        string.Equals(entry.Id, _config.SelectedAppId, StringComparison.OrdinalIgnoreCase))
                    {
                        selected = entry;
                    }
                }

                if (selected == null && _entries.Count > 0)
                {
                    selected = _entries[0];
                }

                AppListBox.SelectedItem = selected;
                DetailPanel.DataContext = selected;
            }
            finally
            {
                _isLoading = false;
            }
        }

        private void SaveConfiguration()
        {
            if (_config == null)
            {
                _config = new LauncherConfig();
            }

            _config.Entries.Clear();
            foreach (AppEntry entry in _entries)
            {
                _config.Entries.Add(entry);
            }

            AppEntry current = AppListBox.SelectedItem as AppEntry;
            _config.SelectedAppId = current != null ? current.Id : null;
            try
            {
                _configService.Save(_config);
            }
            catch (System.IO.IOException ex)
            {
                if (current != null) current.ErrorMessage = "配置保存失败：" + ex.Message;
            }
            catch (UnauthorizedAccessException ex)
            {
                if (current != null) current.ErrorMessage = "配置保存失败：" + ex.Message;
            }
        }

        private void AppListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AppEntry selected = AppListBox.SelectedItem as AppEntry;
            DetailPanel.DataContext = selected;
            RefreshClientState();

            if (!_isLoading && selected != null)
            {
                selected.StatusMessage = null;
                SaveConfiguration();
            }
        }

        private void AppListBox_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            // ListBoxItem can select itself on right mouse down.
            e.Handled = true;
        }

        private void AppListBox_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            DependencyObject source = e.OriginalSource as DependencyObject;
            if (e.CursorLeft == -1 && e.CursorTop == -1)
                source = Keyboard.FocusedElement as DependencyObject;

            ListBoxItem item = source == null ? null :
                ItemsControl.ContainerFromElement(AppListBox, source) as ListBoxItem;
            AppEntry entry = item == null ? null : item.Content as AppEntry;
            AppItemContextMenu.DataContext = entry;
            e.Handled = entry == null;
        }

        private void LaunchButton_Click(object sender, RoutedEventArgs e)
        {
            LaunchSelectedEntry();
        }

        private async void RecallButton_Click(object sender, RoutedEventArgs e)
        {
            AppEntry selected = AppListBox.SelectedItem as AppEntry;
            if (selected == null || _pendingEntry == selected)
                return;

            string error = await ShellLauncher.RecallClientWindowAsync(selected);
            selected.ErrorMessage = error;
            RefreshClientState();
        }

        private void SetRecallVisible(bool visible)
        {
            if (_recallVisible == visible || (visible && !IsLoaded))
                return;

            _recallVisible = visible;
            RecallButton.IsEnabled = visible;
            if (visible)
                RecallButton.Visibility = Visibility.Visible;

            double from = RecallScale.ScaleX;
            double to = visible ? 1 : 0;
            var scaleX = System.Windows.Media.ScaleTransform.ScaleXProperty;
            var scaleY = System.Windows.Media.ScaleTransform.ScaleYProperty;
            RecallScale.ScaleX = to;
            RecallScale.ScaleY = to;

            if (!SystemParameters.ClientAreaAnimation || from == to)
            {
                RecallScale.BeginAnimation(scaleX, null);
                RecallScale.BeginAnimation(scaleY, null);
                if (!visible)
                    RecallButton.Visibility = Visibility.Collapsed;
                return;
            }

            var animation = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(180 * Math.Abs(to - from)))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            };
            RecallScale.BeginAnimation(scaleY, animation);
            animation.Completed += delegate
            {
                if (!_recallVisible)
                    RecallButton.Visibility = Visibility.Collapsed;
            };
            RecallScale.BeginAnimation(scaleX, animation);
        }

        private void ClearPendingAction()
        {
            _pendingEntry = null;
            if (_closingProcess != null)
            {
                _closingProcess.Dispose();
                _closingProcess = null;
            }
        }

        private void RefreshClientState()
        {
            AppEntry selected = AppListBox.SelectedItem as AppEntry;
            if (_pendingEntry != null)
            {
                if (_closingProcess != null && _closingProcess.HasExited)
                    ClearPendingAction();
                else if (DateTime.UtcNow >= _pendingUntil)
                {
                    if (_closingProcess != null)
                        _pendingEntry.ErrorMessage = "结束进程请求已发出，但客户端仍在运行。";
                    else
                        _pendingEntry.StatusMessage = "已发送启动请求，尚未检测到客户端窗口";
                    ClearPendingAction();
                }
            }

            IntPtr hiddenWindow;
            using (Process running = ShellLauncher.FindClientWindow(selected, out hiddenWindow))
            {
                bool pending = selected != null && selected == _pendingEntry;
                if (pending && running != null && _closingProcess == null &&
                    hiddenWindow == IntPtr.Zero && running.MainWindowHandle != IntPtr.Zero)
                {
                    selected.StatusMessage = null;
                    ClearPendingAction();
                    pending = false;
                }

                SetRecallVisible(running != null && !pending);
                LaunchButton.IsEnabled = selected != null && _pendingEntry == null;
                if (pending)
                {
                    LaunchButton.Content = _closingProcess != null ? "正在退出…" : "正在启动…";
                    LaunchButton.Tag = "…";
                    LaunchButton.ToolTip = LaunchButton.Content;
                }
                else
                {
                    LaunchButton.Content = running == null ? "启动应用" : "正在运行 · 点击退出";
                    LaunchButton.Tag = running == null ? "▶" : "■";
                    LaunchButton.ToolTip = running == null ? "启动所选应用" : "直接结束所选客户端的主进程";
                }
            }
        }

        private void LaunchSelectedEntry()
        {
            AppEntry selected = AppListBox.SelectedItem as AppEntry;
            if (selected == null || _pendingEntry != null)
                return;

            selected.ErrorMessage = null;
            selected.StatusMessage = null;

            Process running = ShellLauncher.FindClientWindow(selected, out _);
            try
            {
                if (running != null)
                {
                    ShellLauncher.TerminateClient(selected, running);
                    _closingProcess = running;
                    running = null;
                    _pendingEntry = selected;
                    _pendingUntil = DateTime.UtcNow.AddSeconds(5);
                }
                else
                {
                    string errorMessage;
                    if (!ShellLauncher.Launch(selected, out errorMessage))
                        selected.SetError(errorMessage, true);
                    else if (ShellLauncher.CanTrackClient(selected))
                    {
                        _pendingEntry = selected;
                        _pendingUntil = DateTime.UtcNow.AddSeconds(15);
                    }
                    else
                        selected.StatusMessage = "已发送打开请求";
                }
            }
            catch (InvalidOperationException ex)
            {
                selected.ErrorMessage = ex.Message;
            }
            catch (Win32Exception ex)
            {
                selected.ErrorMessage = "无法结束客户端进程：" + ex.Message;
            }
            finally
            {
                if (running != null)
                    running.Dispose();
            }
            RefreshClientState();
        }

        private void AddAppButton_Click(object sender, RoutedEventArgs e)
        {
            EntryEditorDialog dialog = new EntryEditorDialog(null);
            dialog.Owner = this;
            if (dialog.ShowDialog() == true && dialog.ResultEntry != null)
            {
                AppEntry created = dialog.ResultEntry;
                created.IconSource = ShellLauncher.LoadEntryIcon(created, 128);
                _entries.Add(created);
                AppListBox.SelectedItem = created;
                SaveConfiguration();
                created.StatusMessage = string.Format("已添加应用「{0}」", created.Name);
            }
        }

        private void EditEntryButton_Click(object sender, RoutedEventArgs e)
        {
            OpenEditor(AppItemContextMenu.DataContext as AppEntry, false);
        }

        private void RebindEntryButton_Click(object sender, RoutedEventArgs e)
        {
            OpenEditor(AppListBox.SelectedItem as AppEntry, true);
        }

        private void OpenEditor(AppEntry selected, bool focusTarget)
        {
            if (selected == null)
            {
                return;
            }

            EntryEditorDialog dialog = new EntryEditorDialog(selected.Clone(), focusTarget);
            dialog.Owner = this;
            if (dialog.ShowDialog() == true && dialog.ResultEntry != null)
            {
                AppEntry updated = dialog.ResultEntry;
                selected.Name = updated.Name;
                selected.Subtitle = updated.Subtitle;
                selected.RoleBadge = updated.RoleBadge;
                selected.Description = updated.Description;
                selected.LaunchType = updated.LaunchType;
                selected.Target = updated.Target;
                selected.AccentColor = updated.AccentColor;
                selected.GlyphText = updated.GlyphText;
                selected.ErrorMessage = null;
                selected.IconSource = ShellLauncher.LoadEntryIcon(selected, 128);
                selected.StatusMessage = string.Format("已更新「{0}」的入口配置", selected.Name);

                SaveConfiguration();
            }
        }

        private void DeleteEntryButton_Click(object sender, RoutedEventArgs e)
        {
            AppEntry selected = AppItemContextMenu.DataContext as AppEntry;
            if (selected == null || !_entries.Contains(selected))
            {
                return;
            }

            MessageBoxResult confirm = DialogCorners.ShowSystemDialog(() => MessageBox.Show(
                this,
                string.Format("确定要从启动器移除「{0}」吗？\n（仅移除启动器入口，不会卸载本机应用）", selected.Name),
                "确认移除",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question));

            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }

            bool wasSelected = ReferenceEquals(AppListBox.SelectedItem, selected);
            int index = _entries.IndexOf(selected);
            _entries.Remove(selected);
            if (wasSelected && _entries.Count > 0)
            {
                int nextIndex = Math.Min(index, _entries.Count - 1);
                AppListBox.SelectedIndex = nextIndex;
            }
            else if (_entries.Count == 0)
            {
                DetailPanel.DataContext = null;
            }

            SaveConfiguration();
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            string currentBehavior = _config != null
                ? _config.CloseBehavior
                : LauncherConfig.CloseBehaviorMinimizeToTray;

            SettingsDialog dialog = new SettingsDialog(currentBehavior);
            dialog.Owner = this;
            if (dialog.ShowDialog() == true)
            {
                if (_config == null)
                {
                    _config = new LauncherConfig();
                }
                _config.CloseBehavior = dialog.SelectedCloseBehavior;
                SaveConfiguration();
            }
        }

        private void InitializeTrayIcon()
        {
            _trayIcon = new Forms.NotifyIcon();
            _trayIcon.Text = "AI 启动器";
            try
            {
                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                Icon extracted = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
                _trayIcon.Icon = extracted ?? System.Drawing.SystemIcons.Application;
            }
            catch
            {
                _trayIcon.Icon = System.Drawing.SystemIcons.Application;
            }

            Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
            Forms.ToolStripMenuItem openItem = new Forms.ToolStripMenuItem("打开 AI 启动器");
            openItem.Click += delegate { RestoreFromTray(); };
            Forms.ToolStripMenuItem exitItem = new Forms.ToolStripMenuItem("退出");
            exitItem.Click += delegate { ExitApplication(); };
            menu.Items.Add(openItem);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(exitItem);

            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.DoubleClick += delegate { RestoreFromTray(); };
            _trayIcon.Visible = true;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var source = (HwndSource)PresentationSource.FromVisual(this);
            if (source != null)
            {
                TaskbarIdentity.Apply(source.Handle, Title);
                WindowMotion.DisableNativeTransitions(source.Handle);
                source.AddHook(HandleWindowCommand);
            }
        }

        private IntPtr HandleWindowCommand(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int systemCommand = 0x0112;
            if (message != systemCommand || _startupActive || !SystemParameters.ClientAreaAnimation)
                return IntPtr.Zero;

            int command = (int)(wParam.ToInt64() & 0xFFF0);
            switch (command)
            {
                case 0xF020: // SC_MINIMIZE
                    handled = true;
                    ConcealWindow(false);
                    break;
                case 0xF030: // SC_MAXIMIZE
                    handled = true;
                    ChangeWindowSize(WindowState.Maximized);
                    break;
                case 0xF120: // SC_RESTORE
                    handled = true;
                    if (WindowState == WindowState.Minimized)
                        RestoreFromTray();
                    else
                        ChangeWindowSize(WindowState.Normal);
                    break;
            }
            return IntPtr.Zero;
        }

        private bool CanAnimateWindow()
        {
            return !_startupActive && SystemParameters.ClientAreaAnimation &&
                WindowSurface.ActualWidth > 0 && WindowSurface.ActualHeight > 0;
        }

        internal void RestoreFromTray()
        {
            if (_windowMotion != null)
            {
                _restoreAfterMotion = true;
                return;
            }

            if (IsVisible && WindowState != WindowState.Minimized)
            {
                Activate();
                return;
            }

            if (!CanAnimateWindow())
            {
                ShowRestoredWindow();
                return;
            }

            _windowMotion = new WindowMotion();
            HideLiveSurface();
            ShowRestoredWindow(false);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                if (_windowMotion == null)
                    return;
                Rect target = WindowMotion.ScreenBounds(WindowSurface);
                BitmapSource snapshot = CaptureRestoredSurface();
                _windowMotion.Begin(snapshot, null, GetTaskbarTarget(target), target, 0.12, 1, PresentRealWindow);
            }));
        }

        private void ShowRestoredWindow(bool activate = true)
        {
            if (!IsVisible)
                Show();
            if (WindowState == WindowState.Minimized)
                WindowState = _stateBeforeMinimize;
            if (activate)
                Activate();
        }

        private void ConcealWindow(bool toTray)
        {
            if (_windowMotion != null || !IsVisible || WindowState == WindowState.Minimized)
                return;

            if (!toTray)
                _stateBeforeMinimize = WindowState;

            Action conceal = delegate
            {
                if (toTray)
                    Hide();
                else
                    WindowState = WindowState.Minimized;
            };
            if (!CanAnimateWindow())
            {
                conceal();
                return;
            }

            Rect from = WindowMotion.ScreenBounds(WindowSurface);
            BitmapSource snapshot = WindowMotion.Capture(WindowSurface);
            _windowMotion = new WindowMotion();
            _windowMotion.Begin(snapshot, null, from, GetTaskbarTarget(from), 1, 0.12, delegate
            {
                conceal();
                ShowLiveSurface();
                FinishWindowMotion();
            });
            HideLiveSurface();
        }

        private void ChangeWindowSize(WindowState targetState)
        {
            if (_windowMotion != null || WindowState == targetState)
                return;
            if (!CanAnimateWindow())
            {
                WindowState = targetState;
                return;
            }

            Rect from = WindowMotion.ScreenBounds(WindowSurface);
            BitmapSource snapshot = WindowMotion.Capture(WindowSurface);
            _windowMotion = new WindowMotion();
            var screen = Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).Bounds;
            var canvasBounds = new Rect(screen.X, screen.Y, screen.Width, screen.Height);
            // Leave space for the invisible sizing borders of a maximized Win32 window.
            canvasBounds.Inflate(32, 32);
            _windowMotion.Hold(snapshot, from, canvasBounds);
            HideLiveSurface();
            WindowState = targetState;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                if (_windowMotion == null)
                    return;
                WindowSurface.UpdateLayout();
                Rect target = WindowMotion.ScreenBounds(WindowSurface);
                BitmapSource destination = CaptureRestoredSurface();
                _windowMotion.Begin(snapshot, destination, from, target, 1, 1, PresentRealWindow);
            }));
        }

        private void HideLiveSurface()
        {
            // Keep DWM from presenting the live window while its native bounds change.
            if (!WindowMotion.SetCloak(new WindowInteropHelper(this).Handle, true))
                WindowSurface.Opacity = 0;
        }

        private void ShowLiveSurface()
        {
            WindowSurface.Opacity = 1;
            WindowMotion.SetCloak(new WindowInteropHelper(this).Handle, false);
        }

        private BitmapSource CaptureRestoredSurface()
        {
            if (WindowSurface.Opacity == 1)
                return WindowMotion.Capture(WindowSurface);

            WindowSurface.Opacity = 1;
            try
            {
                return WindowMotion.Capture(WindowSurface);
            }
            finally
            {
                WindowSurface.Opacity = 0;
            }
        }

        private void PresentRealWindow()
        {
            ShowLiveSurface();
            Activate();
            WindowMotion motion = _windowMotion;
            // Leave the aligned preview above the live window while DWM receives its first frame.
            var handoff = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(48)
            };
            handoff.Tick += delegate
            {
                handoff.Stop();
                if (ReferenceEquals(_windowMotion, motion))
                    FinishWindowMotion();
            };
            handoff.Start();
        }

        private void FinishWindowMotion()
        {
            WindowMotion motion = _windowMotion;
            _windowMotion = null;
            if (motion != null)
                motion.Close();
            if (_restoreAfterMotion)
            {
                _restoreAfterMotion = false;
                RestoreFromTray();
            }
        }

        private static Rect GetTaskbarTarget(Rect bounds)
        {
            double x = bounds.Left + bounds.Width / 2;
            double y = bounds.Top + bounds.Height / 2;
            Forms.Screen screen = Forms.Screen.FromPoint(new System.Drawing.Point((int)x, (int)y));
            var work = screen.WorkingArea;
            var monitor = screen.Bounds;
            if (work.Left > monitor.Left)
                x = (work.Left + monitor.Left) / 2.0;
            else if (work.Right < monitor.Right)
                x = (work.Right + monitor.Right) / 2.0;
            else if (work.Top > monitor.Top)
                y = (work.Top + monitor.Top) / 2.0;
            else
                y = work.Bottom < monitor.Bottom ? (work.Bottom + monitor.Bottom) / 2.0 : monitor.Bottom - 8;
            double width = Math.Max(30, bounds.Width * 0.11);
            double height = Math.Max(20, bounds.Height * 0.11);
            return new Rect(x - width / 2, y - height / 2, width, height);
        }

        private void ExitApplication()
        {
            _isExiting = true;
            SaveConfiguration();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            Close();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_isExiting &&
                string.IsNullOrEmpty(App.ScreenshotOutputPath) &&
                _config != null &&
                string.Equals(_config.CloseBehavior, LauncherConfig.CloseBehaviorMinimizeToTray, StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                Dispatcher.BeginInvoke(new Action(delegate { ConcealWindow(true); }));
                return;
            }

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            base.OnClosing(e);
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            ConcealWindow(false);
        }

        private void MaximizeButton_Click(object sender, RoutedEventArgs e)
        {
            ChangeWindowSize(WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            SaveConfiguration();
            if (_config != null &&
                string.Equals(_config.CloseBehavior, LauncherConfig.CloseBehaviorMinimizeToTray, StringComparison.OrdinalIgnoreCase))
            {
                ConcealWindow(true);
            }
            else
            {
                ExitApplication();
            }
        }
    }
}
