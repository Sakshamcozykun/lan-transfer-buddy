using System;
using System.IO;
using System.Text.Json;

namespace LanTransfer.Utils
{
    /// <summary>
    /// Persists small user preferences (display name, theme, Turbo mode) in
    /// %APPDATA%\LanTransferBuddy\settings.json. All failures are non-fatal.
    /// </summary>
    public static class AppSettings
    {
        private sealed class Data
        {
            public string DisplayName { get; set; } = string.Empty;
            public string Theme { get; set; } = "light";
            public bool TurboMode { get; set; }
        }

        private static readonly object Sync = new();
        private static Data? _current;

        private static string SettingsDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LanTransferBuddy");

        private static string SettingsPath => Path.Combine(SettingsDir, "settings.json");

        /// <summary>Full path of settings.json, shown in the Settings dialog.</summary>
        public static string SettingsFilePath => SettingsPath;

        private static Data Current
        {
            get
            {
                if (_current != null) return _current;
                try
                {
                    if (File.Exists(SettingsPath))
                    {
                        var data = JsonSerializer.Deserialize<Data>(File.ReadAllText(SettingsPath));
                        if (data != null) return _current = data;
                    }
                }
                catch
                {
                    // Corrupt or unreadable settings fall back to defaults.
                }
                return _current = new Data();
            }
        }

        private static void Persist()
        {
            try
            {
                Directory.CreateDirectory(SettingsDir);
                File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Current));
            }
            catch
            {
                // Preferences are best-effort only.
            }
        }

        public static string? LoadDisplayName()
        {
            lock (Sync)
            {
                string? name = Current.DisplayName?.Trim();
                return string.IsNullOrWhiteSpace(name) ? null : name;
            }
        }

        public static void SaveDisplayName(string name)
        {
            lock (Sync)
            {
                Current.DisplayName = name;
                Persist();
            }
        }

        public static bool LoadDarkTheme()
        {
            lock (Sync)
            {
                return string.Equals(Current.Theme, "dark", StringComparison.OrdinalIgnoreCase);
            }
        }

        public static void SaveDarkTheme(bool dark)
        {
            lock (Sync)
            {
                Current.Theme = dark ? "dark" : "light";
                Persist();
            }
        }

        public static bool LoadTurboMode()
        {
            lock (Sync)
            {
                return Current.TurboMode;
            }
        }

        public static void SaveTurboMode(bool enabled)
        {
            lock (Sync)
            {
                Current.TurboMode = enabled;
                Persist();
            }
        }
    }
}
