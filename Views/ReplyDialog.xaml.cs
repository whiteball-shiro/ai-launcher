using System;
using System.Windows;
using System.Windows.Controls;
using AILauncher.Services;

namespace AILauncher.Views
{
    public partial class ReplyDialog : Window
    {
        public string Result { get; private set; }

        public ReplyDialog(string senderName)
        {
            InitializeComponent();
            var area = SystemParameters.WorkArea;
            MinHeight = Math.Min(MinHeight, area.Height);
            MinWidth = Math.Min(MinWidth, area.Width);
            Height = Math.Min(Height, area.Height);
            Width = Math.Min(Width, area.Width);
            Heading.Text = "接收来自 " + senderName + " 的回复";
            Loaded += delegate { Reply.Focus(); };
        }

        private void Reply_Changed(object sender, TextChangedEventArgs e)
        {
            if (Receive == null || Length == null) return;
            bool tooLong = Reply.Text.Length > HandoffLog.MaxLength;
            Receive.IsEnabled = !tooLong && !string.IsNullOrWhiteSpace(Reply.Text);
            Length.Text = tooLong ? "请缩短至 32,000 字符以内" : Reply.Text.Length.ToString("N0") + " / 32,000";
        }

        private void Receive_Click(object sender, RoutedEventArgs e)
        {
            if (!Receive.IsEnabled) return;
            Result = Reply.Text;
            DialogResult = true;
        }
    }
}
