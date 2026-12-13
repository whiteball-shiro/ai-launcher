using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AILauncher.Models;
using AILauncher.Services;

namespace AILauncher.Views
{
    public partial class MainWindow
    {
        private readonly HoverGate _dwell = new HoverGate();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly DispatcherTimer _hoverTimer = new DispatcherTimer(DispatcherPriority.Input)
        { Interval = TimeSpan.FromMilliseconds(24) };
        private FrameworkElement _hoverIcon;
        private AppEntry _hoverEntry;
        private bool _launchingGroup;
        private bool _menuOpen;

        private void Icon_Enter(object sender, MouseEventArgs e)
        {
            CancelHover();
            var icon = (FrameworkElement)sender;
            var entry = icon.DataContext as AppEntry;
            if (!_ready || _capture || !IsActive || _menuOpen || _launchingGroup || entry == null || entry.Pending) return;
            var graphic = icon.Tag as UIElement;
            if (Animate && graphic != null)
            {
                var motion = new DoubleAnimation(0, -2, TimeSpan.FromMilliseconds(155))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                // Only the drawing moves. Animate a per-instance transform, never the
                // hit target (which would cause repeated mouse-leave events at the edge).
                var offset = new TranslateTransform();
                graphic.RenderTransform = offset;
                offset.BeginAnimation(TranslateTransform.YProperty, motion);
            }
            if (!Options.HoverLaunch || !entry.IsAi || Mouse.LeftButton != MouseButtonState.Released ||
                Mouse.RightButton != MouseButtonState.Released || Keyboard.Modifiers != ModifierKeys.None) return;
            _hoverIcon = icon;
            _hoverEntry = entry;
            _dwell.Enter(entry.Id, _clock.ElapsedMilliseconds);
            _hoverTimer.Start();
        }

        private void Icon_Leave(object sender, MouseEventArgs e)
        {
            var icon = (FrameworkElement)sender;
            var graphic = icon.Tag as UIElement;
            if (graphic != null) graphic.RenderTransform = Transform.Identity;
            if (icon == _hoverIcon) CancelHover();
        }

        private void CancelHover()
        {
            _hoverTimer.Stop();
            _dwell.Cancel();
            if (_hoverEntry != null) _hoverEntry.HoverProgress = 0;
            _hoverIcon = null;
            _hoverEntry = null;
        }

        private async void HoverTick(object sender, EventArgs e)
        {
            var entry = _hoverEntry;
            if (_closed || !IsActive || !IsEnabled || !IsVisible || _menuOpen || _launchingGroup ||
                WindowState == WindowState.Minimized || _hoverIcon == null || !_hoverIcon.IsVisible ||
                !_hoverIcon.IsMouseOver || _hoverIcon.DataContext != entry || entry == null || !entry.IsAi ||
                !Options.HoverLaunch || entry.Pending || !Entries.Contains(entry) || Mouse.Captured != null ||
                Keyboard.Modifiers != ModifierKeys.None || Mouse.LeftButton != MouseButtonState.Released ||
                Mouse.RightButton != MouseButtonState.Released)
            {
                CancelHover();
                return;
            }
            long now = _clock.ElapsedMilliseconds;
            var progress = _dwell.Progress(now);
            if (Animate || (int)(entry.HoverProgress * 3) != (int)(progress * 3) || entry.HoverProgress == 0)
                entry.HoverProgress = progress;
            if (!_dwell.Take(entry.Id, now)) return;
            CancelHover();
            await OpenEntry(entry, false);
        }

        private void Library_Wheel(object sender, MouseWheelEventArgs e) { CancelHover(); }
        private void CardScroll_Changed(object sender, ScrollChangedEventArgs e) { if (e.VerticalChange != 0) CancelHover(); }

        private void RefreshEntries()
        {
            Filter();
            RefreshAgentChoices();
            RefreshMap();
            UpdateSelection();
        }

        private void Filter_Click(object sender, RoutedEventArgs e) { Filter(); }
        private void Filter_TextChanged(object sender, TextChangedEventArgs e) { if (_ready) Filter(); }

        private void Filter()
        {
            CancelHover();
            string query = SearchBox.Text.Trim();
            SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var display = Entries.Where(entry => (FilterAll.IsChecked == true || entry.IsAi == (FilterAi.IsChecked == true))
                && (query.Length == 0 || entry.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (entry.Target ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            FilterAll.Content = "全部 " + Entries.Count;
            Cards.ItemsSource = display;
            Empty.Visibility = display.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            bool initial = Entries.Count == 0;
            EmptyTitle.Text = initial ? "把常用工具放在一起" : "没有匹配的应用";
            EmptyCopy.Text = initial ? "从开始菜单选择，或拖入本机 .exe、.lnk 文件。" : "试试其他关键词，或清除分类筛选。";
            EmptyAction.Content = initial ? "添加第一个应用" : "显示全部应用";
        }

        private void Empty_Click(object sender, RoutedEventArgs e)
        {
            if (Entries.Count == 0) Add_Click(sender, e);
            else { FilterAll.IsChecked = true; SearchBox.Clear(); Filter(); }
        }

        private async Task ReadIcon(AppEntry entry)
        {
            if (entry == null || _demo) return;
            var snapshot = entry.Clone();
            var icon = await Task.Run(() => ShellLauncher.LoadEntryIcon(snapshot, 96));
            if (!_closed && Entries.Contains(entry) && EntryRules.SameTarget(entry, snapshot)) entry.IconSource = icon;
        }

        private async void Card_Click(object sender, RoutedEventArgs e)
        {
            await OpenEntry((AppEntry)((FrameworkElement)sender).DataContext, true);
        }

        private async Task<bool> OpenEntry(AppEntry entry, bool interactive, bool adoptOnly = false, bool fromGroup = false)
        {
            CancelHover();
            if (entry == null || entry.Pending || _closed || !Entries.Contains(entry)) return false;
            if (_demo)
            {
                entry.Managed = true;
                RefreshMap();
                PulseMap();
                Status("演示模式 · 已模拟打开 " + entry.Name + "。");
                return true;
            }
            bool wasManaged = entry.Managed;
            bool success = await _session.OpenAsync(entry, adoptOnly || fromGroup, interactive, adoptOnly);
            if (_closed) return false;
            _config.SelectedAppId = entry.Id;
            RefreshMap();
            if (!_launchingGroup && !wasManaged && entry.Managed && Options.AutoArrange) RequestArrangement(false);
            return success;
        }

        private void GroupToggle_Click(object sender, RoutedEventArgs e) { UpdateSelection(); }
        private void UpdateSelection()
        {
            int total = Entries.Count(a => a.Selected);
            SelectedLabel.Text = total == 0 ? "勾选应用，即可一起打开" : "已选 " + total + " 个应用";
            OpenGroup.IsEnabled = !_launchingGroup && total > 0;
            SaveGroup.IsEnabled = !_launchingGroup && total > 0;
            LoadGroup.IsEnabled = !_launchingGroup && Options.LaunchGroup.Count > 0;
            ResetGroup.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
            OpenGroup.Content = _launchingGroup ? "正在打开…" : "打开所选";
        }

        private void SaveGroup_Click(object sender, RoutedEventArgs e)
        {
            if (Options.LaunchGroup.Count > 0 && !Confirm("要用当前勾选的应用替换之前的启动组合吗？", "保存组合")) return;
            Options.LaunchGroup = Entries.Where(a => a.Selected).Select(a => a.Id).ToList();
            UpdateSelection();
            Save("已保存 " + Options.LaunchGroup.Count + " 个应用。点击「载入组合」即可重新勾选。");
        }
        private void LoadGroup_Click(object sender, RoutedEventArgs e)
        {
            foreach (var entry in Entries) entry.Selected = Options.LaunchGroup.Contains(entry.Id);
            FilterAll.IsChecked = true;
            SearchBox.Clear();
            Filter();
            UpdateSelection();
            Status("已载入启动组合，点击「打开所选」开始。");
        }
        private void ResetGroup_Click(object sender, RoutedEventArgs e)
        {
            foreach (var entry in Entries) entry.Selected = false;
            UpdateSelection();
        }

        private async void OpenGroup_Click(object sender, RoutedEventArgs e)
        {
            if (_launchingGroup) return;
            // Multiple model profiles may share a single executable; start its UI once.
            var chosen = new List<AppEntry>();
            foreach (var candidate in Entries.Where(x => x.Selected))
                if (!chosen.Any(other => EntryRules.SameTarget(candidate, other)) || _demo) chosen.Add(candidate);
            if (chosen.Count == 0) return;
            string preview = string.Join("、", chosen.Select(x => x.Name));
            if (!Confirm("打开或唤回：" + preview + "。已有的匹配窗口也会接入工作台。" +
                (Options.AutoArrange ? "\n自动排列已开启，窗口位置可能改变。" : ""), "打开组合？")) return;
            _launchingGroup = true;
            UpdateSelection();
            try
            {
                int done = 0;
                // Bound concurrent shell/window discovery; never spawn unlimited polling loops.
                for (int i = 0; i < chosen.Count && !_closed; i += 4)
                {
                    var jobs = chosen.Skip(i).Take(4).Select(entry => OpenEntry(entry, false, fromGroup: true)).ToArray();
                    var result = await Task.WhenAll(jobs);
                    done += result.Count(ok => ok);
                }
                if (!_closed)
                {
                    Status("已处理 " + done + " / " + chosen.Count + " 个应用。" +
                        (done < chosen.Count ? "请检查未打开的入口或手动选择对应窗口。" : ""));
                    if (Options.AutoArrange) RequestArrangement(false);
                }
            }
            finally { _launchingGroup = false; UpdateSelection(); }
        }

        private void Add_Click(object sender, RoutedEventArgs e) { Edit(null, null); }

        private async void Edit(AppEntry current, string initialPath)
        {
            CancelHover();
            if (_demo) { Status("演示模式 · 正式版支持从开始菜单添加应用，或拖入 .exe 和 .lnk。"); return; }
            if (current != null && current.Pending) { Status("请等待应用完成启动。"); return; }
            var dialog = new EntryEditorDialog(current == null ? null : current.Clone(), initialPath, Entries) { Owner = this };
            if (dialog.ShowDialog() != true || dialog.ResultEntry == null) return;
            var result = dialog.ResultEntry;
            if (current == null) Entries.Add(result);
            else
            {
                if (!EntryRules.SameTarget(result, current))
                {
                    _session.Forget(current);
                    Options.Zones.RemoveAll(z => z.EntryId == current.Id);
                    result.IconSource = null;
                }
                else result.Managed = current.Managed;
                Entries[Entries.IndexOf(current)] = result;
            }
            _config.SelectedAppId = result.Id;
            FilterAll.IsChecked = true;
            SearchBox.Clear();
            RefreshEntries();
            Save((current == null ? "已添加 " : "已更新 ") + result.Name + "。");
            if (current != null && !EntryRules.SameTarget(result, current) && Options.AutoArrange)
                RequestArrangement(false);
            await ReadIcon(result);
        }

        private void Delete(AppEntry entry)
        {
            if (entry.Pending || !Entries.Contains(entry) || !Confirm("仅从工作台移除「" + entry.Name +
                "」，不会关闭或卸载应用。", "移除应用？")) return;
            _session.Forget(entry);
            Entries.Remove(entry);
            if (_config.SelectedAppId == entry.Id) _config.SelectedAppId = null;
            Options.Zones.RemoveAll(z => z.EntryId == entry.Id);
            Options.LaunchGroup.Remove(entry.Id);
            RefreshEntries();
            Save("已移除 " + entry.Name + "。");
            if (Options.AutoArrange) RequestArrangement(false);
        }

        private void Card_Context(object sender, MouseButtonEventArgs e)
        {
            ShowMenu((FrameworkElement)sender, PlacementMode.MousePoint);
            e.Handled = true;
        }

        private void Card_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Apps && !(e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) return;
            e.Handled = true;
            ShowMenu((FrameworkElement)sender, PlacementMode.Bottom);
        }
        private void CardMenu_Click(object sender, RoutedEventArgs e)
        {
            ShowMenu((FrameworkElement)sender, PlacementMode.Bottom);
        }

        private static MenuItem Option(string label, Action execute)
        {
            var item = new MenuItem { Header = label, Padding = new Thickness(9, 6, 13, 6) };
            item.Click += delegate { execute(); };
            return item;
        }
        private void ShowMenu(FrameworkElement owner, PlacementMode placement)
        {
            CancelHover();
            var entry = owner.DataContext as AppEntry;
            if (entry == null || entry.Pending || _launchingGroup) return;
            var menu = new ContextMenu { PlacementTarget = owner, Placement = placement, MinWidth = 160 };
            if (_request == null && !_copying)
            {
                menu.Items.Add(Option("设为交接来源", () => FromAgent.SelectedItem = entry));
                menu.Items.Add(Option("设为接收方", () => ToAgent.SelectedItem = entry));
                menu.Items.Add(new Separator());
            }
            if (entry.Managed)
                menu.Items.Add(Option("退出排列，不关应用", () =>
                {
                    _session.Forget(entry);
                    RefreshMap();
                    Status("已将 " + entry.Name + " 移出排列。");
                    if (Options.AutoArrange) RequestArrangement(false);
                }));
            else menu.Items.Add(Option("接入窗口", async () => { await OpenEntry(entry, true, true); }));
            if (Entries.IndexOf(entry) > 0)
                menu.Items.Add(Option("移到首位 · 主窗口", () => Move(entry, 0)));
            if (Entries.IndexOf(entry) > 1)
                menu.Items.Add(Option("向前移一位", () => Move(entry, Entries.IndexOf(entry) - 1)));
            if (Entries.IndexOf(entry) < Entries.Count - 1)
                menu.Items.Add(Option("向后移一位", () => Move(entry, Entries.IndexOf(entry) + 1)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Option("编辑应用与入口", () => Edit(entry, null)));
            menu.Items.Add(Option("从工作台移除", () => Delete(entry)));
            menu.Closed += delegate { _menuOpen = false; };
            _menuOpen = true;
            menu.IsOpen = true;
        }

        private void Move(AppEntry entry, int index)
        {
            Entries.Remove(entry);
            Entries.Insert(index, entry);
            Filter();
            RefreshMap();
            Save("已更新应用和窗口顺序。");
            if (Options.AutoArrange) RequestArrangement(false);
        }

        private static string DragPath(DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return null;
            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length != 1) return null;
            string path = paths[0];
            if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return null;
            return path;
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            CancelHover();
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Effects = DragPath(e) == null ? DragDropEffects.None : DragDropEffects.Copy;
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Handled = true;
            string path = DragPath(e);
            if (path == null || EntryRules.IsNetworkPath(path) || !File.Exists(path)) Status("每次请拖入一个存在的 .exe 或 .lnk 文件。");
            else Edit(null, path);
        }
    }
}
