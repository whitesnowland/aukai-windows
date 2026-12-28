using System;
using System.IO;
using System.Text.Json;

namespace AukaiWindowsCore
{
    public interface IPreferencesStore
    {
        AppPreferences Load();
        void Save(AppPreferences preferences);
        void Clear();
    }

    /// <summary>
    /// Persists only the selected assistant endpoint metadata (BaseUrl, DisplayName, Origin).
    /// Never stores OAuth tokens, authorization codes or credentials.
    /// </summary>
    public class PreferencesStore : IPreferencesStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private readonly string _filePath;

        public PreferencesStore(string customPath = null)
        {
            if (!string.IsNullOrEmpty(customPath))
            {
                _filePath = customPath;
            }
            else
            {
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                _filePath = Path.Combine(localAppData, "Aukai", "config.json");
            }
        }

        public string FilePath => _filePath;

        public AppPreferences Load()
        {
            try
            {
                if (!File.Exists(_filePath))
                {
                    return null;
                }
                var json = File.ReadAllText(_filePath);
                var prefs = JsonSerializer.Deserialize<AppPreferences>(json, JsonOptions);
                if (prefs == null || string.IsNullOrWhiteSpace(prefs.DefaultBaseUrl))
                {
                    return null;
                }
                return prefs;
            }
            catch
            {
                return null;
            }
        }

        public void Save(AppPreferences preferences)
        {
            if (preferences == null) return;
            var safe = new AppPreferences
            {
                DefaultBaseUrl = preferences.DefaultBaseUrl,
                DefaultDisplayName = preferences.DefaultDisplayName,
                DefaultOrigin = preferences.DefaultOrigin
            };

            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(_filePath, JsonSerializer.Serialize(safe, JsonOptions));
        }

        public void Clear()
        {
            try
            {
                if (File.Exists(_filePath))
                {
                    File.Delete(_filePath);
                }
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }
}
