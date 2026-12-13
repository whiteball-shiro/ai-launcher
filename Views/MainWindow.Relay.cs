using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using AILauncher.Models;
using AILauncher.Services;

namespace AILauncher.Views
{
    public partial class MainWindow
    {
        private readonly HandoffLog _log = new HandoffLog();
        private readonly AppEntry _self = new AppEntry { Id = null, Name = "我", AccentColor = "#71828A" };
        private CancellationTokenSource _request;
        private bool _copying;
        private bool _bindingAgents;
        private AppEntry SourceAgent { get { return FromAgent.SelectedItem as AppEntry ?? _self; } }
        private AppEntry Destination { get { return ToAgent.SelectedItem as AppEntry; } }

        // Desktop apps can supply and receive reviewed text too. A source is a label
        // chosen by the user, not permission to inspect any application.
        private System.Collections.Generic.List<AppEntry> RelayApps()
        {
            return Entries.OrderByDescending(a => a.IsAi).ToList();
        }

        private void RefreshAgentChoices()
        {
            string fromId = SourceAgent.Id;
            string toId = Destination == null ? null : Destination.Id;
            var agents = RelayApps();
            _bindingAgents = true;
            FromAgent.ItemsSource = new[] { _self }.Concat(agents).ToList();
            ToAgent.ItemsSource = agents;
            FromAgent.SelectedItem = agents.FirstOrDefault(a => a.Id == fromId) ?? _self;
            ToAgent.SelectedItem = agents.FirstOrDefault(a => a.Id == toId) ??
                agents.FirstOrDefault(a => a != SourceAgent) ?? agents.FirstOrDefault();
            _bindingAgents = false;
            UpdateRelay();
        }

        private void Agent_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready || _bindingAgents) return;
            UpdateRelay();
        }

        private void Draft_Changed(object sender, TextChangedEventArgs e) { if (_ready) UpdateRelay(); }

        private void UpdateRelay()
        {
            bool running = _request != null;
            bool busy = running || _copying;
            var recipient = Destination;
            // Do not use TextBox.MaxLength here: a long paste would be silently truncated.
            bool tooLong = Draft.Text.Length > HandoffLog.MaxLength;
            bool noText = tooLong || string.IsNullOrWhiteSpace(Draft.Text);
            bool route = recipient != null && recipient != SourceAgent;
            DraftCount.Text = Draft.Text.Length.ToString("N0") + " / 32,000";
            DraftHint.Visibility = Draft.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Draft.IsReadOnly = busy;
            ClearDraft.IsEnabled = !busy && Draft.Text.Length > 0;
            CopyOpen.IsEnabled = !busy && route && !noText;
            Paste.IsEnabled = Prompts.IsEnabled = !busy;
            FromAgent.IsEnabled = !busy;
            ToAgent.IsEnabled = !busy && recipient != null;
            Swap.IsEnabled = !busy && recipient != null && Entries.Count > 1;
            RunLocal.Content = running ? "停止" : "本机调用";
            RunLocal.IsEnabled = running || (!busy && route && !noText && recipient.HasLocalModel);
            History.IsEnabled = !busy;
            if (running)
                RelayHint.Text = "正在等待本机模型回复，可随时停止。";
            else if (tooLong)
                RelayHint.Text = "正文超过 32,000 字符，未做截断。请缩短后再交接。";
            else if (recipient == null)
                RelayHint.Text = "添加 AI 助手或办公应用后即可交接。";
            else if (!route)
                RelayHint.Text = "请选择不同的来源和接收方。";
            else if (!recipient.IsAi)
                RelayHint.Text = "仅复制正文并打开办公应用。请自行选择文档与插入位置，再粘贴。";
            else if (_demo && recipient.HasLocalModel)
                RelayHint.Text = "演示接口已启用。本机调用将返回示例文本，不会连接任何服务。";
            else if (recipient.HasLocalModel)
                RelayHint.Text = "复制后由你粘贴发送；本机调用需确认，只发送当前正文至 " +
                    recipient.LocalModel + "。";
            else
                RelayHint.Text = "仅复制并打开目标，由你粘贴发送。可在应用编辑中配置本机模型。";
        }

        private void Swap_Click(object sender, RoutedEventArgs e)
        {
            var previous = SourceAgent;
            if (Destination == null) return;
            FromAgent.SelectedItem = Destination;
            ToAgent.SelectedItem = previous != _self && previous != SourceAgent ? previous :
                RelayApps().FirstOrDefault(a => a != SourceAgent);
        }

        private void InsertText(string content)
        {
            if (content.Length + Draft.Text.Length - Draft.SelectionLength > HandoffLog.MaxLength)
            {
                Status("正文最多 32000 字符，未截断或覆盖你的文字。");
                return;
            }
            int end = Draft.SelectionStart + content.Length;
            Draft.SelectedText = content;
            Draft.Select(Math.Min(Draft.Text.Length, end), 0);
            Draft.Focus();
        }

        private void Prompt_Click(object sender, RoutedEventArgs e)
        {
            var text = (string)((Button)sender).Tag;
            Draft.Select(Draft.Text.Length, 0);
            InsertText((Draft.Text.Length == 0 ? "" : Environment.NewLine + Environment.NewLine) + text);
        }

        private void Paste_Click(object sender, RoutedEventArgs e)
        {
            if (_demo) { Status("演示模式 · 不主动读取系统剪贴板。"); return; }
            try
            {
                string text = Clipboard.GetText();
                if (string.IsNullOrEmpty(text)) Status("剪贴板中没有可粘贴的文字。");
                else InsertText(text);
            }
            catch (Exception) { Status("剪贴板正忙，请在正文中按 Ctrl+V 重试。"); }
        }

        private bool CanReplace(string text)
        {
            return string.IsNullOrWhiteSpace(Draft.Text) || Draft.Text == text ||
                Confirm("当前正文还在编辑，确认替换吗？", "替换交接内容");
        }
        private void ClearDraft_Click(object sender, RoutedEventArgs e)
        {
            if (CanReplace("")) Draft.Clear();
        }

        private Handoff Prepare()
        {
            var recipient = Destination;
            if (recipient == null || recipient == SourceAgent || string.IsNullOrWhiteSpace(Draft.Text) ||
                Draft.Text.Length > HandoffLog.MaxLength || _copying || _request != null) return null;
            return new Handoff
            {
                SourceId = SourceAgent.Id, TargetId = recipient.Id,
                From = SourceAgent.Name, To = recipient.Name, Text = Draft.Text
            };
        }

        private async void CopyOpen_Click(object sender, RoutedEventArgs e)
        {
            var note = Prepare();
            var recipient = Destination;
            if (note == null) return;
            if (recipient.Pending) { Status("目标应用正在启动，请稍后再试。"); return; }
            _copying = true;
            UpdateRelay();
            try
            {
                if (!_demo)
                {
                    string problem;
                    if (!EntryRules.IsValidTarget(recipient, out problem)) { Status(problem); return; }
                    try { Clipboard.SetText(note.Text); }
                    catch (Exception) { Status("复制失败，未启动应用。请稍后重试。"); return; }
                }
                bool opened = await OpenEntry(recipient, true);
                if (!opened) { Status("正文已复制，但未确认目标打开；请手动切换并粘贴。"); return; }
                _log.Record(note);
                RefreshHistory();
                Status(_demo ? "演示模式 · 已模拟交接，未写入系统剪贴板。" :
                    "已复制正文。请在 " + recipient.Name + (recipient.IsAi ?
                    " 中粘贴并发送，再把回复带回来。" : " 中选择合适的位置粘贴。"));
            }
            finally { _copying = false; UpdateRelay(); }
        }

        private async void RunLocal_Click(object sender, RoutedEventArgs e)
        {
            if (_request != null) { _request.Cancel(); return; }
            var note = Prepare();
            AppEntry recipient = Destination;
            if (note == null || !recipient.HasLocalModel) return;
            if (_demo)
            {
                if (!Confirm("将用示例回复演示接力，不会连接任何服务。", "确认演示本机调用？")) return;
                note.Result = "【模拟回复】已收到交接内容。建议先核对来源，再将需要复核的要点交给下一位助手。";
                _log.Record(note);
                RefreshHistory();
                ContinueFrom(note);
                Status("模拟回复已回填，未调用真实服务或继续转发。");
                return;
            }
            Uri uri;
            if (!LocalModelClient.TryEndpoint(recipient.LocalEndpoint, out uri))
            {
                Status("本机接口地址不正确，请编辑应用。");
                return;
            }
            if (!Confirm("仅发送当前正文（" + note.Text.Length + " 字符）给你配置的服务：\n" + uri + "\n模型：" +
                recipient.LocalModel + "\n\n本机服务可能自行联网或留存内容。回复将回填到正文，不会自动转发。", "确认本次调用？")) return;
            _request = new CancellationTokenSource();
            UpdateRelay();
            try
            {
                note.Result = await LocalModelClient.CompleteAsync(uri.AbsoluteUri, recipient.LocalModel, note.Text, _request.Token);
                if (_closed || _request.IsCancellationRequested) return;
                _log.Record(note);
                RefreshHistory();
                ContinueFrom(note);
                Status("已收到 " + note.To + " 的回复。核对后可交给下一位，未自动发送。");
            }
            catch (OperationCanceledException) { Status("调用已停止或超时，保留原正文。"); }
            catch (Exception ex) { Status("本机调用失败，原正文已保留：" + ex.Message); }
            finally
            {
                _request.Dispose();
                _request = null;
                if (!_closed) UpdateRelay();
            }
        }

        private void ContinueFrom(Handoff note, bool original = false)
        {
            var agents = RelayApps();
            bool reply = note.HasResult && !original;
            string from = reply ? note.TargetId : note.SourceId;
            string next = reply ? note.SourceId : note.TargetId;
            FromAgent.SelectedItem = agents.FirstOrDefault(a => a.Id == from) ?? _self;
            ToAgent.SelectedItem = agents.FirstOrDefault(a => a.Id == next && a != SourceAgent) ??
                agents.FirstOrDefault(a => a != SourceAgent) ?? agents.FirstOrDefault();
            Draft.Text = reply ? note.Result : note.Text;
            Draft.CaretIndex = Draft.Text.Length;
            Draft.Focus();
            Draft.ScrollToHome();
        }

        private void RefreshHistory()
        {
            History.ItemsSource = _log.Items.ToArray();
            NoHistory.Visibility = _log.Items.Any() ? Visibility.Collapsed : Visibility.Visible;
            ClearHistory.IsEnabled = _log.Items.Any();
        }

        private void ClearHistory_Click(object sender, RoutedEventArgs e)
        {
            if (!Confirm("清除本次会话的交接记录？正文和系统剪贴板不会更改。", "清除交接记录")) return;
            _log.Clear();
            RefreshHistory();
        }

        private void History_Click(object sender, RoutedEventArgs e)
        {
            var note = (Handoff)((FrameworkElement)sender).DataContext;
            bool original = (string)((FrameworkElement)sender).Tag == "original";
            if (!CanReplace(original ? note.Text : note.Result ?? note.Text)) return;
            ContinueFrom(note, original);
        }

        private void Reply_Click(object sender, RoutedEventArgs e)
        {
            var note = (Handoff)((FrameworkElement)sender).DataContext;
            if (note.HasResult || _copying || _request != null) return;
            if (!string.IsNullOrWhiteSpace(Draft.Text) && Draft.Text != note.Text &&
                !Confirm("接收回复后会替换正在编辑的正文，是否继续？", "接回复")) return;
            var dialog = new ReplyDialog(note.To) { Owner = this };
            dialog.Resources["Primary"] = WorkbenchTheme.Accent(Options);
            if (dialog.ShowDialog() != true || !_log.Receive(note, dialog.Result)) return;
            RefreshHistory();
            ContinueFrom(note);
            Status("已接收并保留原文。请核对内容、选择下一位接收方，尚未发送。");
        }

        private void FillDemoRelay()
        {
            var a = Entries[0]; var b = Entries[1]; var c = Entries[2];
            _log.Record(new Handoff { From = "我", To = c.Name, TargetId = c.Id, Text = "整理本周调研记录，按问题归类。" });
            _log.Record(new Handoff { From = c.Name, To = a.Name, SourceId = c.Id, TargetId = a.Id, Text = "根据调研记录归纳本次迭代的重点。" });
            FromAgent.SelectedItem = a;
            ToAgent.SelectedItem = b;
            Draft.Text = "请复核这份迭代方案，特别关注两个问题：\n\n1. 窗口自动排列是否影响已有工作？\n2. 多个助手交接时，如何保留上下文？";
            RefreshHistory();
        }
    }
}
