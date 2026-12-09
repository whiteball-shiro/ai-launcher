using System;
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
            return new LauncherConfig();
        }
    }
}
