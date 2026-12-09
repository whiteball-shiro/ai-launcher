using System;
using System.ComponentModel;
using System.Runtime.Serialization;
using System.Windows.Media;

namespace AILauncher.Models
{
    public enum LaunchType
    {
        AppUserModelId = 0,
        Executable = 1,
        Shortcut = 2,
        Url = 3
    }

    [DataContract]
    public class AppEntry : INotifyPropertyChanged
    {
        private string _id;
        private string _name;
        private string _subtitle;
        private string _roleBadge;
        private string _description;
        private LaunchType _launchType;
        private string _target;
        private string _accentColor;
        private string _glyphText;
        private bool _isDefault;

        private ImageSource _iconSource;
        private string _errorMessage;
        private string _statusMessage;

        public event PropertyChangedEventHandler PropertyChanged;

        [DataMember]
        public string Id
        {
            get { return _id; }
            set { _id = value; OnPropertyChanged("Id"); }
        }

        [DataMember]
        public string Name
        {
            get { return _name; }
            set { _name = value; OnPropertyChanged("Name"); }
        }

        [DataMember]
        public string Subtitle
        {
            get { return _subtitle; }
            set { _subtitle = value; OnPropertyChanged("Subtitle"); }
        }

        [DataMember]
        public string RoleBadge
        {
            get { return _roleBadge; }
            set
            {
                _roleBadge = value;
                OnPropertyChanged("RoleBadge");
                OnPropertyChanged("HasRoleBadge");
            }
        }

        [DataMember]
        public string Description
        {
            get { return _description; }
            set { _description = value; OnPropertyChanged("Description"); }
        }

        [DataMember]
        public LaunchType LaunchType
        {
            get { return _launchType; }
            set
            {
                _launchType = value;
                OnPropertyChanged("LaunchType");
                OnPropertyChanged("LaunchTypeDisplay");
            }
        }

        [DataMember]
        public string Target
        {
            get { return _target; }
            set
            {
                _target = value;
                OnPropertyChanged("Target");
                OnPropertyChanged("LaunchTypeDisplay");
            }
        }

        [DataMember]
        public string AccentColor
        {
            get { return _accentColor; }
            set
            {
                _accentColor = value;
                OnPropertyChanged("AccentColor");
                OnPropertyChanged("AccentBrush");
                OnPropertyChanged("AccentForeground");
                OnPropertyChanged("AccentSoftBrush");
                OnPropertyChanged("AccentBorderBrush");
            }
        }

        [DataMember]
        public string GlyphText
        {
            get { return _glyphText; }
            set { _glyphText = value; OnPropertyChanged("GlyphText"); }
        }

        [DataMember]
        public bool IsDefault
        {
            get { return _isDefault; }
            set { _isDefault = value; OnPropertyChanged("IsDefault"); }
        }

        public ImageSource IconSource
        {
            get { return _iconSource; }
            set
            {
                _iconSource = value;
                OnPropertyChanged("IconSource");
                OnPropertyChanged("HasIconSource");
                OnPropertyChanged("ShowFallbackGlyph");
            }
        }

        public bool HasIconSource
        {
            get { return _iconSource != null; }
        }

        public bool ShowFallbackGlyph
        {
            get { return _iconSource == null; }
        }

        public bool HasRoleBadge
        {
            get { return !string.IsNullOrWhiteSpace(_roleBadge); }
        }

        public string ErrorMessage
        {
            get { return _errorMessage; }
            set { SetError(value, false); }
        }

        public bool CanRebindAfterError { get; private set; }

        internal void SetError(string message, bool canRebind)
        {
            _errorMessage = message;
            CanRebindAfterError = canRebind && !string.IsNullOrEmpty(message);
            OnPropertyChanged("ErrorMessage");
            OnPropertyChanged("HasError");
            OnPropertyChanged("CanRebindAfterError");
        }

        public bool HasError
        {
            get { return !string.IsNullOrEmpty(_errorMessage); }
        }

        public string StatusMessage
        {
            get { return _statusMessage; }
            set
            {
                _statusMessage = value;
                OnPropertyChanged("StatusMessage");
                OnPropertyChanged("HasStatus");
            }
        }

        public bool HasStatus
        {
            get { return !string.IsNullOrEmpty(_statusMessage); }
        }

        public string LaunchTypeDisplay
        {
            get
            {
                switch (_launchType)
                {
                    case LaunchType.AppUserModelId:
                        return "Windows 应用入口 (AppUserModelID)";
                    case LaunchType.Executable:
                        return "可执行程序 (.exe)";
                    case LaunchType.Shortcut:
                        return "快捷方式 (.lnk)";
                    case LaunchType.Url:
                        return "网页入口 (URL)";
                    default:
                        return "未知入口";
                }
            }
        }

        public Brush AccentBrush
        {
            get { return CreateBrush(_accentColor, "#10A37F", 255); }
        }

        public Brush AccentForeground
        {
            get
            {
                Color color = ((SolidColorBrush)AccentBrush).Color;
                double luminance = 0.2126 * color.ScR + 0.7152 * color.ScG + 0.0722 * color.ScB;
                return luminance >= 0.179 ? Brushes.Black : Brushes.White;
            }
        }

        public Brush AccentSoftBrush
        {
            get { return CreateBrush(_accentColor, "#10A37F", 38); }
        }

        public Brush AccentBorderBrush
        {
            get { return CreateBrush(_accentColor, "#10A37F", 110); }
        }

        private static Brush CreateBrush(string hex, string fallbackHex, byte alpha)
        {
            Color color;
            try
            {
                string raw = string.IsNullOrWhiteSpace(hex) ? fallbackHex : hex;
                color = (Color)ColorConverter.ConvertFromString(raw);
            }
            catch
            {
                color = (Color)ColorConverter.ConvertFromString(fallbackHex);
            }
            color.A = alpha;
            SolidColorBrush brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        public AppEntry Clone()
        {
            AppEntry copy = new AppEntry();
            copy.Id = _id;
            copy.Name = _name;
            copy.Subtitle = _subtitle;
            copy.RoleBadge = _roleBadge;
            copy.Description = _description;
            copy.LaunchType = _launchType;
            copy.Target = _target;
            copy.AccentColor = _accentColor;
            copy.GlyphText = _glyphText;
            copy.IsDefault = _isDefault;
            copy.IconSource = _iconSource;
            return copy;
        }

        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(propertyName));
            }
        }
    }
}
