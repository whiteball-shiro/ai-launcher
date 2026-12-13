using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using AILauncher.Models;

namespace AILauncher.Services
{
    public sealed class ConfigService
    {
        private readonly string _directory;
        private bool _readOnly;
        private bool _badPrimary;
        public string ConfigFilePath { get; private set; }
        public string Warning { get; private set; }

        public ConfigService() : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AILauncher")) { }

        internal ConfigService(string directory)
        {
            _directory = directory;
            ConfigFilePath = Path.Combine(directory, "config.json");
        }

        public LauncherConfig Load()
        {
            Warning = null;
            _badPrimary = _readOnly = false;
            try
            {
                if (!File.Exists(ConfigFilePath))
                {
                    if (!File.Exists(ConfigFilePath + ".bak")) return new LauncherConfig();
                    Warning = "未找到主配置，已恢复最近的备份。";
                    return Read(ConfigFilePath + ".bak");
                }
                return Read(ConfigFilePath);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                // A temporary read failure must not cause an empty config to be written on top.
                _readOnly = true;
                Warning = "暂时无法读取配置。请检查文件权限或占用情况，重启后重试。";
                return new LauncherConfig();
            }
            catch (Exception ex) when (ex is SerializationException || ex is System.Xml.XmlException ||
                ex is FormatException || ex is ArgumentException || ex is OverflowException)
            {
                _badPrimary = true;
                Warning = "主配置损坏，原文件将另存保留。";
                try
                {
                    var backup = Read(ConfigFilePath + ".bak");
                    Warning += " 已恢复最近的备份。";
                    return backup;
                }
                catch (Exception) { return new LauncherConfig(); }
            }
        }

        private static LauncherConfig Read(string path)
        {
            using (Stream file = File.OpenRead(path))
            {
                var cfg = new DataContractJsonSerializer(typeof(LauncherConfig)).ReadObject(file) as LauncherConfig;
                if (cfg == null) throw new SerializationException("配置为空。");
                Normalize(cfg);
                return cfg;
            }
        }

        internal static void Normalize(LauncherConfig cfg)
        {
            cfg.Workbench.Normalize();
            if (cfg.CloseBehavior != LauncherConfig.CloseBehaviorExit)
                cfg.CloseBehavior = LauncherConfig.CloseBehaviorMinimizeToTray;
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            cfg.Entries.RemoveAll(e => e == null);
            foreach (var entry in cfg.Entries)
            {
                if (string.IsNullOrWhiteSpace(entry.Id) || !ids.Add(entry.Id))
                {
                    entry.Id = Guid.NewGuid().ToString("N");
                    ids.Add(entry.Id);
                }
                if (string.IsNullOrWhiteSpace(entry.Name)) entry.Name = "未命名应用";
                if (string.IsNullOrWhiteSpace(entry.GlyphText)) entry.GlyphText = EntryRules.Glyph(entry.Name);
                entry.AccentColor = WorkbenchSettings.SanitizeHex(entry.AccentColor, "#14786C");
                if (entry.Category != AppEntry.Ai && entry.Category != AppEntry.Desktop)
                    entry.Category = EntryRules.IsAiClient(entry.Name, entry.Target, entry.LaunchType)
                        ? AppEntry.Ai : AppEntry.Desktop;
            }
            cfg.Workbench.Zones.RemoveAll(z => !ids.Contains(z.EntryId));
            cfg.Workbench.LaunchGroup.RemoveAll(id => !ids.Contains(id));
        }

        public void Save(LauncherConfig config)
        {
            if (config == null) throw new ArgumentNullException("config");
            if (_readOnly) throw new IOException(Warning);
            Directory.CreateDirectory(_directory);
            string temp = ConfigFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(LauncherConfig)).WriteObject(file, config);
                    file.Flush(true);
                }
                if (File.Exists(ConfigFilePath))
                {
                    string backup = _badPrimary ? ConfigFilePath + ".corrupt-" + Guid.NewGuid().ToString("N") :
                        ConfigFilePath + ".bak";
                    File.Replace(temp, ConfigFilePath, backup);
                }
                else File.Move(temp, ConfigFilePath);
                _badPrimary = false;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
