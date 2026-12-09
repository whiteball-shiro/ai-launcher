using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using AILauncher.Models;

namespace AILauncher.Services
{
    public class ConfigService
    {
        private readonly string _configDirectory;
        private readonly string _configFilePath;

        public ConfigService()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _configDirectory = Path.Combine(localAppData, "AILauncher");
            _configFilePath = Path.Combine(_configDirectory, "config.json");
        }

        public string ConfigFilePath
        {
            get { return _configFilePath; }
        }

        public LauncherConfig Load()
        {
            try
            {
                if (!File.Exists(_configFilePath))
                {
                    LauncherConfig defaults = CreateDefaultConfig();
                    Save(defaults);
                    return defaults;
                }

                byte[] bytes = File.ReadAllBytes(_configFilePath);
                if (bytes.Length == 0)
                {
                    LauncherConfig defaults = CreateDefaultConfig();
                    Save(defaults);
                    return defaults;
                }

                using (MemoryStream stream = new MemoryStream(bytes))
                {
                    DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(LauncherConfig));
                    LauncherConfig loaded = serializer.ReadObject(stream) as LauncherConfig;
                    if (loaded == null || loaded.Entries == null)
                    {
                        LauncherConfig defaults = CreateDefaultConfig();
                        Save(defaults);
                        return defaults;
                    }
                    return loaded;
                }
            }
            catch
            {
                LauncherConfig defaults = CreateDefaultConfig();
                return defaults;
            }
        }

        public void Save(LauncherConfig config)
        {
            if (config == null)
            {
                return;
            }

            if (!Directory.Exists(_configDirectory))
            {
                Directory.CreateDirectory(_configDirectory);
            }

            DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(LauncherConfig));
            using (MemoryStream stream = new MemoryStream())
            {
                serializer.WriteObject(stream, config);
                string json = Encoding.UTF8.GetString(stream.ToArray());
                string temporaryPath = _configFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
                    if (File.Exists(_configFilePath))
                        File.Replace(temporaryPath, _configFilePath, null);
                    else
                        File.Move(temporaryPath, _configFilePath);
                }
                finally
                {
                    if (File.Exists(temporaryPath))
                        File.Delete(temporaryPath);
                }
            }
        }

        public static LauncherConfig CreateDefaultConfig()
        {
            LauncherConfig config = new LauncherConfig();
            List<AppEntry> entries = new List<AppEntry>();
            Dictionary<string, string> systemNames = ShellLauncher.GetRegisteredAppNames();

            entries.Add(CreateRegisteredEntry(
                "chatgpt-codex",
                "OpenAI.Codex_2p2nqsd0c76g0!App",
                "ChatGPT",
                "#10A37F",
                "CG",
                systemNames));

            entries.Add(CreateRegisteredEntry(
                "deepseek-harness",
                "electron.app.DeepSeek Harness",
                "DeepSeek Harness",
                "#4D6BFE",
                "DS",
                systemNames));

            entries.Add(CreateRegisteredEntry(
                "kimi",
                "com.moonshot.kimichat",
                "Kimi",
                "#FF7A45",
                "KM",
                systemNames));

            entries.Add(CreateRegisteredEntry(
                "gemini",
                "com.google.gemini.windows",
                "Gemini",
                "#7C5CFF",
                "GM",
                systemNames));

            entries.Add(CreateRegisteredEntry(
                "antigravity",
                "electron.app.Antigravity",
                "Antigravity",
                "#06B6D4",
                "AG",
                systemNames));

            config.Entries = entries;
            config.SelectedAppId = entries[0].Id;
            return config;
        }

        private static AppEntry CreateRegisteredEntry(
            string id,
            string appUserModelId,
            string fallbackName,
            string accentColor,
            string glyphText,
            Dictionary<string, string> systemNames)
        {
            string resolvedName;
            if (systemNames == null || !systemNames.TryGetValue(appUserModelId, out resolvedName) || string.IsNullOrWhiteSpace(resolvedName))
            {
                resolvedName = fallbackName;
            }

            AppEntry entry = new AppEntry();
            entry.Id = id;
            entry.Name = resolvedName;
            entry.LaunchType = LaunchType.AppUserModelId;
            entry.Target = appUserModelId;
            entry.AccentColor = accentColor;
            entry.GlyphText = glyphText;
            entry.IsDefault = true;
            return entry;
        }
    }
}
