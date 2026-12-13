using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace AILauncher.Models
{
    public enum LayoutMode { Balanced = 0, Focus = 1, Columns = 2, Rows = 3, Custom = 4 }

    [DataContract]
    public sealed class WorkbenchSettings
    {
        public const string DefaultStart = "#153E47";
        public const string DefaultEnd = "#147969";
        [DataMember] public bool HoverLaunch { get; set; }
        [DataMember] public bool AutoArrange { get; set; }
        [DataMember] public bool Motion { get; set; }
        [DataMember] public bool Gradient { get; set; }
        [DataMember] public string ColorA { get; set; }
        [DataMember] public string ColorB { get; set; }
        [DataMember] public int Angle { get; set; }
        [DataMember] public LayoutMode Layout { get; set; }
        [DataMember] public int Gap { get; set; }
        [DataMember] public int PrimaryPercent { get; set; }
        [DataMember] public int Columns { get; set; }
        [DataMember] public List<SavedZone> Zones { get; set; }
        [DataMember] public List<string> LaunchGroup { get; set; }

        public WorkbenchSettings() { SetDefaults(); }
        [OnDeserializing]
        private void OnDeserializing(StreamingContext context) { SetDefaults(); }
        private void SetDefaults()
        {
            HoverLaunch = AutoArrange = Motion = Gradient = true;
            ColorA = DefaultStart;
            ColorB = DefaultEnd;
            Angle = 18;
            Gap = 12;
            PrimaryPercent = 60;
            Columns = 2;
            Zones = new List<SavedZone>();
            LaunchGroup = new List<string>();
        }
        public static string SanitizeHex(string input, string fallback)
        {
            string s = (input ?? "").Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            return s.Length == 6 && s.All(Uri.IsHexDigit) ? "#" + s.ToUpperInvariant() : fallback;
        }
        public void Normalize()
        {
            ColorA = SanitizeHex(ColorA, DefaultStart);
            ColorB = SanitizeHex(ColorB, DefaultEnd);
            Angle = ((Angle % 360) + 360) % 360;
            Gap = Math.Max(0, Math.Min(40, Gap));
            PrimaryPercent = Math.Max(30, Math.Min(75, PrimaryPercent));
            Columns = Math.Max(1, Math.Min(6, Columns));
            if (!Enum.IsDefined(typeof(LayoutMode), Layout)) Layout = LayoutMode.Balanced;
            Zones = (Zones ?? new List<SavedZone>()).Where(z => z != null && z.IsValid)
                .GroupBy(z => z.EntryId).Select(g => g.First()).ToList();
            LaunchGroup = (LaunchGroup ?? new List<string>()).Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct().ToList();
        }
        public WorkbenchSettings Clone()
        {
            var copy = (WorkbenchSettings)MemberwiseClone();
            copy.Zones = Zones.Select(zone => zone.Clone()).ToList();
            copy.LaunchGroup = new List<string>(LaunchGroup);
            return copy;
        }
    }

    // Relative coordinates keep the layout usable when the display resolution changes.
    [DataContract]
    public sealed class SavedZone
    {
        [DataMember] public string EntryId { get; set; }
        [DataMember] public double X { get; set; }
        [DataMember] public double Y { get; set; }
        [DataMember] public double Width { get; set; }
        [DataMember] public double Height { get; set; }

        public SavedZone Clone() { return (SavedZone)MemberwiseClone(); }

        public bool IsValid
        {
            get
            {
                return !string.IsNullOrWhiteSpace(EntryId) && X >= 0 && Y >= 0 &&
                    Width > 0 && Height > 0 && X + Width <= 1.000001 && Y + Height <= 1.000001;
            }
        }
    }
}
