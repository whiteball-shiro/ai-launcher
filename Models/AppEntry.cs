using System;
using System.ComponentModel;
using System.Runtime.Serialization;

namespace AILauncher.Models
{
    // The numeric launch values must remain compatible with v0.1 configs.
    public enum LaunchType { AppUserModelId = 0, Executable = 1, Shortcut = 2, Url = 3 }

    [DataContract]
    public partial class AppEntry : INotifyPropertyChanged
    {
        public const string Ai = "AI";
        public const string Desktop = "Desktop";

        [DataMember] public string Id { get; set; }
        [DataMember] public string Name { get; set; }
        [DataMember] public string Subtitle { get; set; }
        [DataMember] public string RoleBadge { get; set; }
        [DataMember] public string Description { get; set; }
        [DataMember] public LaunchType LaunchType { get; set; }
        [DataMember] public string Target { get; set; }
        [DataMember] public string AccentColor { get; set; }
        [DataMember] public string GlyphText { get; set; }
        [DataMember] public bool IsDefault { get; set; }
        [DataMember] public string Category { get; set; }
        // Optional local API integration. No key, conversation or response is stored.
        [DataMember(EmitDefaultValue = false)] public string LocalEndpoint { get; set; }
        [DataMember(EmitDefaultValue = false)] public string LocalModel { get; set; }

        public bool IsAi { get { return Category == Ai; } }
        public string KindText { get { return IsAi ? "AI 助手" : "办公应用"; } }
        public bool HasLocalModel
        {
            get { return IsAi && !string.IsNullOrWhiteSpace(LocalEndpoint) && !string.IsNullOrWhiteSpace(LocalModel); }
        }

        private bool _selected;
        private bool _pending;
        private bool _managed;
        private double _hover;
        private string _problem;

        public bool Selected
        {
            get { return _selected; }
            set { if (_selected != value) { _selected = value; Changed("Selected"); } }
        }
        public bool Pending
        {
            get { return _pending; }
            set { if (_pending != value) { _pending = value; Changed("Pending", "StateText"); } }
        }
        public bool Managed
        {
            get { return _managed; }
            set { if (_managed != value) { _managed = value; Changed("Managed", "StateText"); } }
        }
        public double HoverProgress
        {
            get { return _hover; }
            set { _hover = value; Changed("HoverProgress", "RingOffset", "StateText"); }
        }
        public double RingOffset { get { return 55.50 * (1 - _hover); } }
        public string Problem
        {
            get { return _problem; }
            set { _problem = value; Changed("Problem", "HasProblem", "StateText"); }
        }
        public bool HasProblem { get { return !string.IsNullOrEmpty(Problem); } }
        public string StateText
        {
            get
            {
                if (Pending) return "正在打开…";
                if (HoverProgress > 0) return (Managed ? "唤回 · " : "启动 · ") +
                    Math.Max(1, (int)Math.Ceiling((1 - HoverProgress) * 3)) + " 秒";
                if (HasProblem) return "请检查入口";
                if (Managed) return "已接入";
                return HasLocalModel ? "本机模型" : KindText;
            }
        }

        public AppEntry Clone()
        {
            // Entry data is immutable once displayed. Edit a separate copy, replacing it only on Save.
            var copy = (AppEntry)MemberwiseClone();
            copy.PropertyChanged = null;
            copy._hover = 0;
            copy._problem = null;
            copy._pending = copy._managed = false;
            return copy;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(params string[] properties)
        {
            var handler = PropertyChanged;
            if (handler == null) return;
            foreach (string name in properties)
                handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
