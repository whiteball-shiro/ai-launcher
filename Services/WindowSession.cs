using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using AILauncher.Models;

namespace AILauncher.Services
{
    // Keep OS interactions behind two small contracts. The session can be exercised
    // deterministically with disposable windows and a controllable clock in tests.
    internal interface IManagedWindow
    {
        string Title { get; }
        bool IsVisible { get; }
        bool CanArrange { get; }
        Rectangle Frame { get; }
        bool StillMatches();
        bool SameWindow(IManagedWindow other);
        Task<bool> FocusAsync();
        Task<bool> PlaceAsync(Rectangle cell, Func<bool> valid);
        bool Restore();
    }

    internal interface ILaunchTarget
    {
        string Identity { get; }
        bool Trackable { get; }
        IList<IManagedWindow> Find();
        bool Launch(out string error);
    }

    /// <summary>UI-thread owner of verified, explicitly managed windows. Never closes a client.</summary>
    internal sealed class WindowSession : IDisposable
    {
        private readonly Dictionary<string, IManagedWindow> _windows = new Dictionary<string, IManagedWindow>();
        private readonly HashSet<string> _starting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Action<string> _status;
        private readonly Func<AppEntry, IList<IManagedWindow>, IManagedWindow> _chooseWindow;
        private readonly Func<AppEntry, ILaunchTarget> _resolve;
        private readonly Func<int, Task> _wait;
        private readonly HashSet<string> _unavailable = new HashSet<string>();
        private int _revision;
        private bool _disposed;

        public WindowSession(Action<string> status, Func<AppEntry, IList<IManagedWindow>, IManagedWindow> chooseWindow,
            Func<AppEntry, ILaunchTarget> resolve, Func<int, Task> wait = null)
        {
            _status = status;
            _chooseWindow = chooseWindow;
            _resolve = resolve;
            _wait = wait ?? Task.Delay;
        }
        public void Dispose()
        {
            _disposed = true;
            _revision++;
            _windows.Clear();
            _unavailable.Clear();
        }
        public void CancelArrangement() { _revision++; }
        public void Forget(AppEntry entry)
        {
            _windows.Remove(entry.Id);
            _unavailable.Remove(entry.Id);
            entry.Managed = false;
            _revision++;
        }

        public bool Refresh(IEnumerable<AppEntry> entries)
        {
            bool changed = false;
            foreach (var entry in entries)
            {
                IManagedWindow window;
                if (!_windows.TryGetValue(entry.Id, out window)) continue;
                if (!window.StillMatches() || !window.IsVisible)
                {
                    Forget(entry);
                    changed = true;
                }
                else
                {
                    entry.Managed = true;
                    // A minimized window remains registered but leaves the tiling set until restored.
                    changed |= window.CanArrange ? _unavailable.Remove(entry.Id) : _unavailable.Add(entry.Id);
                }
            }
            return changed;
        }

        // A window which pre-dates the workbench is focused, not moved, until the user explicitly
        // adopts it from the menu or elects to open it as part of a selected group.
        public async Task<bool> OpenAsync(AppEntry entry, bool adoptExisting, bool interactive, bool adoptOnly = false)
        {
            if (entry.Pending || _disposed) return false;
            string key = null;
            bool acquired = false;
            entry.Pending = true;
            entry.Problem = null;
            try
            {
                string error;
                if (!EntryRules.IsValidTarget(entry, out error))
                {
                    entry.Problem = error;
                    _status(entry.Name + "：" + error);
                    return false;
                }
                IManagedWindow known;
                if (_windows.TryGetValue(entry.Id, out known))
                {
                    if (known.StillMatches() && known.IsVisible)
                    {
                        bool focused = await known.FocusAsync();
                        _status(focused ? "已唤回 " + entry.Name : "无法切换至 " + entry.Name + "，请检查其对话框。");
                        return focused;
                    }
                    Forget(entry);
                }

                var target = _resolve(entry);
                key = target.Identity;
                if (!(acquired = _starting.Add(key)))
                {
                    _status("此应用正在启动，请稍候。");
                    return false;
                }
                var found = target.Find();
                if (found.Count > 0)
                {
                    var existing = found.Count == 1 ? found[0] : interactive ? _chooseWindow(entry, found) : null;
                    if (existing == null)
                    {
                        _status(entry.Name + " 有多个窗口，请点击图标选择。");
                        return false;
                    }
                    bool focused = await existing.FocusAsync();
                    if (_disposed) return false;
                    if (adoptExisting && existing.StillMatches())
                    {
                        if (!Register(entry, existing)) return false;
                        _status("已接入 " + entry.Name);
                    }
                    else _status(focused ? "已唤回 " + entry.Name + "。如需排列，请在菜单中选择「接入窗口」。" :
                        "系统未允许切换至 " + entry.Name + "，请从任务栏打开。");
                    return focused || entry.Managed;
                }

                if (adoptOnly)
                {
                    _status("找不到可接入的 " + entry.Name + " 窗口。请确认入口及窗口权限。");
                    return false;
                }
                if (!target.Launch(out error))
                {
                    entry.Problem = error;
                    _status(entry.Name + "：" + error);
                    return false;
                }
                if (!target.Trackable)
                {
                    _status("已发出打开请求。网页和带参数的快捷方式不自动排列。");
                    await _wait(850);
                    return true;
                }

                IManagedWindow previous = null;
                int steady = 0;
                for (int i = 0; i < 45; i++)
                {
                    await _wait(300);
                    if (_disposed) return false;
                    var matches = target.Find();
                    if (matches.Count != 1)
                    {
                        previous = null;
                        steady = 0;
                        if (matches.Count > 1 && i > 9)
                        {
                            _status(entry.Name + " 打开了多个窗口，请在菜单中选择「接入窗口」。");
                            return true;
                        }
                        continue;
                    }
                    var window = matches[0];
                    if (!window.SameWindow(previous)) { previous = window; steady = 0; continue; }
                    // Skip transient splashes. Fixed-size apps can be focused, but not tiled.
                    if (++steady < 2 || (!window.CanArrange && i < 10)) continue;
                    if (Register(entry, window))
                        _status("已接入 " + entry.Name + (window.CanArrange ? "" : "，窗口暂不可调整大小。"));
                    return true;
                }
                _status("已请求打开 " + entry.Name + "，尚未识别到可接入的窗口。可稍后从菜单手动接入。");
                return true;
            }
            catch (Exception ex)
            {
                entry.Problem = ex.Message;
                _status(entry.Name + "：" + ex.Message);
                return false;
            }
            finally
            {
                if (acquired) _starting.Remove(key);
                entry.Pending = false;
            }
        }

        private bool Register(AppEntry entry, IManagedWindow window)
        {
            if (_disposed || !window.StillMatches()) return false;
            if (_windows.Values.Any(w => w.SameWindow(window)))
            {
                _status("此窗口已通过另一个入口接入，未重复排列。");
                return false;
            }
            _windows[entry.Id] = window;
            if (!window.CanArrange) _unavailable.Add(entry.Id);
            entry.Managed = true;
            _revision++;
            return true;
        }

        public List<AppEntry> Arrangeable(IEnumerable<AppEntry> entries)
        {
            return entries.Where(e => _windows.ContainsKey(e.Id) && _windows[e.Id].CanArrange).ToList();
        }

        public async Task ArrangeAsync(IList<AppEntry> entries, Rectangle work, double scale,
            WorkbenchSettings settings, bool explicitRequest)
        {
            int revision = ++_revision;
            var chosen = Arrangeable(entries);
            int skipped = entries.Count(e => e.Managed) - chosen.Count;
            if (!explicitRequest && chosen.Count < 2) return;
            if (chosen.Count == 0)
            {
                _status("没有可调整的窗口。请先打开应用，或从应用菜单接入已有窗口。");
                return;
            }
            var ids = chosen.Select(e => e.Id).ToList();
            var cells = LayoutEngine.Calculate(work, ids, settings, scale);
            if (cells.Length != chosen.Count) return;
            var moves = chosen.Select((entry, index) => _windows[entry.Id].PlaceAsync(cells[index],
                () => !_disposed && revision == _revision)).ToList();
            bool[] results = await Task.WhenAll(moves);
            if (_disposed || revision != _revision) return;
            int failed = results.Count(r => !r);
            string summary = "已排列 " + (chosen.Count - failed) + " 个窗口";
            if (skipped != 0) summary += " · 已略过 " + skipped + " 个最小化或不可调整的窗口";
            if (failed != 0) summary += " · " + failed + " 个窗口受大小或权限限制，未完全对齐";
            if (settings.Layout == LayoutMode.Custom && settings.Zones.Count > 0 && !LayoutEngine.HasSavedLayout(settings, ids))
                summary += " · 存在新应用，已使用自定义列数";
            _status(summary);
        }

        public List<SavedZone> Capture(IList<AppEntry> entries, Rectangle work)
        {
            var result = new List<SavedZone>();
            foreach (var entry in Arrangeable(entries))
            {
                var window = _windows[entry.Id];
                if (!window.StillMatches()) return null;
                var frame = window.Frame;
                if (!work.Contains(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2))) return null;
                var zone = LayoutEngine.Capture(entry.Id, work, frame);
                if (zone == null) return null;
                result.Add(zone);
            }
            return result;
        }

        public void Restore()
        {
            _revision++;
            int failed = _windows.Values.Count(window => !window.Restore());
            _status(failed == 0 ? "已请求还原接入前的位置，自动排列已暂停。" :
                failed + " 个窗口暂时无法还原，请检查窗口状态或权限。");
        }
    }
}
