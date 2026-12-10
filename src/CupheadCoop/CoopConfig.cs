using System;
using System.IO;

namespace CupheadCoop
{
    public sealed class CoopConfigSnapshot
    {
        public bool UseHarmony = true;
        public bool EnableMainMenuCoop = true;
        public bool AutoOpenOverlay = false;
        public bool AutoOpenOverlaySpecified = false;
        public bool AutoHideOverlayInLevel = true;
        public bool AutoCheckUpdates = true;
        public string Language = "auto";
        public string OverlayKeyName = "F9";
        public string HostKeyName = "F5";
        public string JoinKeyName = "F6";
        public bool ShowPingHud = false;
        public int DefaultUdpPort = 26891;
        public string LastUdpIp = "127.0.0.1";
        public int AutoReconnectAttempts = 3;
        public bool SteamRichPresence = true;
        public bool EnableDebugLogs = false;
    }

    /// <summary>
    /// Pure .NET configuration reader for the [CupheadCoop] section of doorstop_config.ini.
    /// Intentionally has ZERO UnityEngine references so Doorstop.Entrypoint.Start() can call
    /// CoopConfig.Load() safely before UnityEngine.dll is loaded into the AppDomain.
    /// </summary>
    public static class CoopConfig
    {
        private static bool _loaded;
        private static string _loadedIniPath = string.Empty;
        private static CoopConfigSnapshot _current = new CoopConfigSnapshot();

        public static bool IsLoaded { get { return _loaded; } }
        public static string LoadedIniPath { get { return _loadedIniPath; } }
        public static CoopConfigSnapshot Current { get { return _current; } }

        public static bool UseHarmony { get { return _current.UseHarmony; } }
        public static bool EnableMainMenuCoop { get { return _current.EnableMainMenuCoop; } }
        public static bool AutoOpenOverlay { get { return _current.AutoOpenOverlay; } }
        public static bool AutoOpenOverlaySpecified { get { return _current.AutoOpenOverlaySpecified; } }
        public static bool AutoHideOverlayInLevel { get { return _current.AutoHideOverlayInLevel; } }
        public static bool AutoCheckUpdates { get { return _current.AutoCheckUpdates; } }
        public static string Language { get { return _current.Language; } }
        public static string OverlayKeyName { get { return _current.OverlayKeyName; } }
        public static string HostKeyName { get { return _current.HostKeyName; } }
        public static string JoinKeyName { get { return _current.JoinKeyName; } }
        public static bool ShowPingHud { get { return _current.ShowPingHud; } }
        public static int DefaultUdpPort { get { return _current.DefaultUdpPort; } }
        public static string LastUdpIp { get { return _current.LastUdpIp; } }
        public static int AutoReconnectAttempts { get { return _current.AutoReconnectAttempts; } }
        public static bool SteamRichPresence { get { return _current.SteamRichPresence; } }
        public static bool EnableDebugLogs { get { return _current.EnableDebugLogs; } }

        public static string GetModRootDirectory()
        {
            try
            {
                string asmLoc = typeof(CoopConfig).Assembly.Location;
                if (!string.IsNullOrEmpty(asmLoc))
                {
                    string asmDir = Path.GetDirectoryName(asmLoc);
                    if (!string.IsNullOrEmpty(asmDir) && Directory.Exists(asmDir))
                        return asmDir;
                }
            }
            catch { }

            try
            {
                return Path.GetFullPath(".");
            }
            catch
            {
                return string.Empty;
            }
        }

        public static string ResolveConfigFilePath()
        {
            try
            {
                string rootDir = GetModRootDirectory();
                if (!string.IsNullOrEmpty(rootDir))
                {
                    string candidate = Path.Combine(rootDir, "doorstop_config.ini");
                    if (File.Exists(candidate))
                        return candidate;
                }
            }
            catch { }

            try
            {
                string cwdPath = Path.GetFullPath("doorstop_config.ini");
                if (File.Exists(cwdPath))
                    return cwdPath;
            }
            catch { }

            return string.Empty;
        }

        public static void Load(bool forceReload = false)
        {
            if (_loaded && !forceReload)
                return;

            _loaded = true;
            _loadedIniPath = string.Empty;
            CoopConfigSnapshot snap = new CoopConfigSnapshot();

            try
            {
                string iniPath = ResolveConfigFilePath();
                if (!string.IsNullOrEmpty(iniPath) && File.Exists(iniPath))
                {
                    _loadedIniPath = iniPath;
                    string content = File.ReadAllText(iniPath);
                    snap = ParseIniContent(content);
                }
            }
            catch { }

            _current = snap;
        }

        public static CoopConfigSnapshot ParseIniContent(string iniContent)
        {
            CoopConfigSnapshot cfg = new CoopConfigSnapshot();
            if (string.IsNullOrEmpty(iniContent))
                return cfg;

            bool inCupheadCoopSection = false;
            string[] lines = iniContent.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                    continue;

                if (line[0] == '[')
                {
                    int closeIdx = line.IndexOf(']');
                    if (closeIdx > 1)
                    {
                        string sectionName = line.Substring(1, closeIdx - 1).Trim();
                        inCupheadCoopSection = string.Equals(sectionName, "CupheadCoop", StringComparison.OrdinalIgnoreCase);
                    }
                    else
                    {
                        inCupheadCoopSection = false;
                    }
                    continue;
                }

                if (!inCupheadCoopSection)
                    continue;

                int eqIdx = line.IndexOf('=');
                if (eqIdx <= 0)
                    continue;

                string key = line.Substring(0, eqIdx).Trim();
                string rawVal = line.Substring(eqIdx + 1).Trim();
                int semiIdx = rawVal.IndexOf(';');
                if (semiIdx >= 0) rawVal = rawVal.Substring(0, semiIdx).Trim();
                int hashIdx = rawVal.IndexOf('#');
                if (hashIdx >= 0) rawVal = rawVal.Substring(0, hashIdx).Trim();

                if (string.IsNullOrEmpty(rawVal))
                    continue;

                if (string.Equals(key, "use_harmony", StringComparison.OrdinalIgnoreCase))
                {
                    bool b;
                    if (TryParseBool(rawVal, out b)) cfg.UseHarmony = b;
                }
                else if (string.Equals(key, "enable_main_menu_coop", StringComparison.OrdinalIgnoreCase))
                {
                    bool b;
                    if (TryParseBool(rawVal, out b)) cfg.EnableMainMenuCoop = b;
                }
                else if (string.Equals(key, "auto_open_overlay", StringComparison.OrdinalIgnoreCase))
                {
                    bool b;
                    if (TryParseBool(rawVal, out b))
                    {
                        cfg.AutoOpenOverlay = b;
                        cfg.AutoOpenOverlaySpecified = true;
                    }
                }
                else if (string.Equals(key, "auto_hide_overlay_in_level", StringComparison.OrdinalIgnoreCase))
                {
                    bool b;
                    if (TryParseBool(rawVal, out b)) cfg.AutoHideOverlayInLevel = b;
                }
                else if (string.Equals(key, "auto_check_updates", StringComparison.OrdinalIgnoreCase))
                {
                    bool b;
                    if (TryParseBool(rawVal, out b)) cfg.AutoCheckUpdates = b;
                }
                else if (string.Equals(key, "language", StringComparison.OrdinalIgnoreCase))
                {
                    string lang = rawVal.Trim().ToLowerInvariant();
                    if (lang == "auto")
                    {
                        cfg.Language = "auto";
                    }
                    else
                    {
                        if (lang == "pt-br") lang = "pt";
                        else if (lang == "en-us") lang = "en";
                        else if (lang == "jp" || lang == "ja-jp") lang = "ja";
                        else if (lang == "zh-cn" || lang == "zh-hans") lang = "zh";
                        else if (lang == "es-419" || lang == "es-mx") lang = "es-la";
                        if (lang == "en" || lang == "pt" || lang == "fr" || lang == "it" || lang == "de"
                            || lang == "es" || lang == "es-la" || lang == "ko" || lang == "ru"
                            || lang == "pl" || lang == "ja" || lang == "zh")
                        {
                            cfg.Language = lang;
                        }
                    }
                }
                else if (string.Equals(key, "overlay_key", StringComparison.OrdinalIgnoreCase))
                {
                    cfg.OverlayKeyName = rawVal.Trim();
                }
                else if (string.Equals(key, "host_key", StringComparison.OrdinalIgnoreCase))
                {
                    cfg.HostKeyName = rawVal.Trim();
                }
                else if (string.Equals(key, "join_key", StringComparison.OrdinalIgnoreCase))
                {
                    cfg.JoinKeyName = rawVal.Trim();
                }
                else if (string.Equals(key, "show_ping_hud", StringComparison.OrdinalIgnoreCase))
                {
                    bool b;
                    if (TryParseBool(rawVal, out b)) cfg.ShowPingHud = b;
                }
                else if (string.Equals(key, "default_udp_port", StringComparison.OrdinalIgnoreCase))
                {
                    int port;
                    if (int.TryParse(rawVal, out port))
                    {
                        if (port < 1024) port = 1024;
                        if (port > 65535) port = 65535;
                        cfg.DefaultUdpPort = port;
                    }
                }
                else if (string.Equals(key, "last_udp_ip", StringComparison.OrdinalIgnoreCase))
                {
                    string ip = rawVal.Trim();
                    if (ip.Length > 0 && ip.Length <= 64)
                        cfg.LastUdpIp = ip;
                }
                else if (string.Equals(key, "auto_reconnect_attempts", StringComparison.OrdinalIgnoreCase))
                {
                    int attempts;
                    if (int.TryParse(rawVal, out attempts))
                    {
                        if (attempts < 0) attempts = 0;
                        if (attempts > 10) attempts = 10;
                        cfg.AutoReconnectAttempts = attempts;
                    }
                }
                else if (string.Equals(key, "steam_rich_presence", StringComparison.OrdinalIgnoreCase))
                {
                    bool b;
                    if (TryParseBool(rawVal, out b)) cfg.SteamRichPresence = b;
                }
                else if (string.Equals(key, "enable_debug_logs", StringComparison.OrdinalIgnoreCase))
                {
                    bool b;
                    if (TryParseBool(rawVal, out b)) cfg.EnableDebugLogs = b;
                }
            }

            return cfg;
        }

        public static int GetLanguageModeInt(string lang)
        {
            if (string.Equals(lang, "pt", StringComparison.OrdinalIgnoreCase)
                || string.Equals(lang, "pt-br", StringComparison.OrdinalIgnoreCase))
                return 1;
            if (string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase)
                || string.Equals(lang, "en-us", StringComparison.OrdinalIgnoreCase))
                return 2;
            return 0;
        }

        public static bool TryParseBool(string value, out bool result)
        {
            result = true;
            if (string.IsNullOrEmpty(value))
                return false;

            if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "on", StringComparison.OrdinalIgnoreCase))
            {
                result = true;
                return true;
            }

            if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "0", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "no", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
            {
                result = false;
                return true;
            }

            return false;
        }

        public static string FormatSummary()
        {
            return string.Format(
                "use_harmony={0}, main_menu={1}, auto_open_overlay={2}, auto_hide_in_level={3}, auto_updates={4}, lang={5}, keys={6}/{7}/{8}, ping_hud={9}, udp={10}:{11}, reconnect={12}, rich_presence={13}, debug_logs={14}",
                _current.UseHarmony,
                _current.EnableMainMenuCoop,
                _current.AutoOpenOverlay,
                _current.AutoHideOverlayInLevel,
                _current.AutoCheckUpdates,
                _current.Language,
                _current.OverlayKeyName,
                _current.HostKeyName,
                _current.JoinKeyName,
                _current.ShowPingHud,
                _current.LastUdpIp,
                _current.DefaultUdpPort,
                _current.AutoReconnectAttempts,
                _current.SteamRichPresence,
                _current.EnableDebugLogs);
        }
    }
}
