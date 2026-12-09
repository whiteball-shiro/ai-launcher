using System.Collections.Generic;
using System.Runtime.Serialization;

namespace AILauncher.Models
{
    [DataContract]
    public class LauncherConfig
    {
        public const string CloseBehaviorMinimizeToTray = "MinimizeToTray";
        public const string CloseBehaviorExit = "Exit";

        private string _selectedAppId;
        private string _closeBehavior;
        private List<AppEntry> _entries;

        public LauncherConfig()
        {
            _entries = new List<AppEntry>();
            _closeBehavior = CloseBehaviorMinimizeToTray;
        }

        [DataMember]
        public string SelectedAppId
        {
            get { return _selectedAppId; }
            set { _selectedAppId = value; }
        }

        [DataMember]
        public string CloseBehavior
        {
            get
            {
                return string.IsNullOrEmpty(_closeBehavior)
                    ? CloseBehaviorMinimizeToTray
                    : _closeBehavior;
            }
            set { _closeBehavior = value; }
        }

        [DataMember]
        public List<AppEntry> Entries
        {
            get { return _entries; }
            set { _entries = value ?? new List<AppEntry>(); }
        }
    }
}
