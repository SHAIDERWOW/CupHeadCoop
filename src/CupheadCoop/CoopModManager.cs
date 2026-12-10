using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace CupheadCoop
{
    public partial class CoopModManager : MonoBehaviour
    {
        public static CoopModManager Instance { get; private set; }

        public const string GitHubRepoUrl = "https://github.com/SHAIDERWOW/CupHeadCoop";
        public const string GitHubReleasesUrl = "https://github.com/SHAIDERWOW/CupHeadCoop/releases";
        public const string GitHubLatestReleaseApiUrl = "https://api.github.com/repos/SHAIDERWOW/CupHeadCoop/releases/latest";
        public const string NexusModsUrl = "https://www.nexusmods.com/cuphead/mods/219";

        public CoopNetworkTransport Transport { get; private set; }
        public CoopSyncController Sync { get; private set; }

        public bool IsOverlayVisible { get { return _showMenu; } }

        private bool _showMenu = false;
        private bool _autoOpenOverlay = false;
        private bool _autoHideOverlayInLevel = true;
        private bool _autoCheckUpdates = true;
        private bool _showPingHud = false;
        private KeyCode _overlayKey = KeyCode.F9;
        private KeyCode _hostKey = KeyCode.F5;
        private KeyCode _joinKey = KeyCode.F6;
        private string _ipInput = "127.0.0.1";
        private string _portInput = "26891";
        private string _lobbyCodeInput = "";
        private float _pingTimer;
        private TcpListener _bridgeListener;
        private int _bridgePort = 26899;
        private string _bridgeReqPath;
        private string _bridgeRespPath;
        private float _nextBridgePollTime;

        // 0 = Auto (Follow Cuphead's Localization.language), 1 = Forced PT-BR, 2 = Forced EN
        private int _languageMode;

        // Dynamic Steam Rich Presence & Copy Feedback state (v1.2.0 / v1.3.0 / v1.3.3)
        private bool _richPresenceEnabled = true;
        private string _lastAppliedRichPresence = string.Empty;
        private float _richPresenceTimer;
        private float _logCopiedFeedbackUntil;
        private float _codeCopiedFeedbackUntil;
        private float _resyncFeedbackUntil;
        private float _f9HintUntilTime = -100f;

        // Asynchronous GitHub Update Checker state
        private bool _updateCheckCompleted;
        private bool _updateAvailable;
        private string _latestRemoteVersion = CoopProtocol.ModVersion;

        // Cached IMGUI styles & Steam Persona names to prevent Unity 2017 Boehm GC allocations in OnGUI()
        private GUIStyle _cachedRichLabelStyle;
        private GUIStyle _cachedCenterLabelStyle;
        private Vector2 _overlayScrollPos;
        private string _cachedLocalPersonaName = string.Empty;
        private string _cachedRemotePersonaName = string.Empty;
        private ulong _cachedRemoteSteamIdULong;
        private float _nextPersonaCacheRefreshTime;

        public static void EnsureCreated()
        {
            if (Instance != null)
                return;

            GameObject go = new GameObject("CupheadCoopManager");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<CoopModManager>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
            Application.runInBackground = true;

            Transport = new CoopNetworkTransport();
            Sync = new CoopSyncController(Transport);
            _bridgeReqPath = Path.GetFullPath("coop_bridge_req.txt");
            _bridgeRespPath = Path.GetFullPath("coop_bridge_resp.json");

            ApplyCoopConfig();
            _showMenu = _autoOpenOverlay;
            ParseCommandLineArgs();
            StartAutomationBridge(_bridgePort);
            CupheadCoopBootstrapper.Log("CoopModManager v" + CoopProtocol.ModVersion + " initialized. Press " + _overlayKey + " in-game to toggle Co-op Overlay.");
        }

        private void Start()
        {
            if (_autoCheckUpdates && !CoopOnlineInterface.TestModeNoSteamWrite)
            {
                StartCoroutine(CheckForModUpdateCoroutine());
            }
        }

        public void SetOverlayVisible(bool visible)
        {
            _showMenu = visible;
            if (_showMenu)
            {
                CoopMainMenuUi.CloseSubmenu();
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
            else
            {
                Cursor.visible = false;
            }
        }

        public static KeyCode ResolveKeyCode(string keyName, KeyCode fallback)
        {
            if (string.IsNullOrEmpty(keyName))
                return fallback;
            try
            {
                KeyCode parsed = (KeyCode)Enum.Parse(typeof(KeyCode), keyName.Trim(), true);
                if (parsed == KeyCode.None)
                    return fallback;
                return parsed;
            }
            catch
            {
                return fallback;
            }
        }

        public static bool IsHarmonyAssemblyLoaded()
        {
            try
            {
                System.Reflection.Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < loaded.Length; i++)
                {
                    if (loaded[i] != null && string.Equals(loaded[i].GetName().Name, "0Harmony", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { }
            return false;
        }

        public static void ParseDoorstopCoopConfig(string iniContent, out bool autoOpenOverlay, out bool autoCheckUpdates)
        {
            CoopConfigSnapshot snap = CoopConfig.ParseIniContent(iniContent);
            autoOpenOverlay = snap.AutoOpenOverlay;
            autoCheckUpdates = snap.AutoCheckUpdates;
        }

        private void ApplyCoopConfig()
        {
            CoopConfig.Load();
            _autoCheckUpdates = CoopConfig.AutoCheckUpdates;
            _autoHideOverlayInLevel = CoopConfig.AutoHideOverlayInLevel;
            _showPingHud = CoopConfig.ShowPingHud;
            _ipInput = CoopConfig.LastUdpIp;
            _portInput = CoopConfig.DefaultUdpPort.ToString();
            _languageMode = CoopConfig.GetLanguageModeInt(CoopConfig.Language);
            _overlayKey = ResolveKeyCode(CoopConfig.OverlayKeyName, KeyCode.F9);
            _hostKey = ResolveKeyCode(CoopConfig.HostKeyName, KeyCode.F5);
            _joinKey = ResolveKeyCode(CoopConfig.JoinKeyName, KeyCode.F6);
            _richPresenceEnabled = CoopConfig.SteamRichPresence;

            if (CoopConfig.AutoOpenOverlaySpecified)
            {
                _autoOpenOverlay = CoopConfig.AutoOpenOverlay;
            }
            else
            {
                // v2.0.0: Keep F9 collapsed by default when the native Main Menu Co-op item is active;
                // automatically fall back to opening F9 if Harmony or Main Menu integration is unavailable.
                _autoOpenOverlay = !(CoopHarmonyBridge.IsActive && CoopConfig.EnableMainMenuCoop);
            }

            CupheadCoopBootstrapper.Log(string.Format(
                "[CoopDiag] Applied v2.0.0 config: {0} | effectiveAutoOpenOverlay={1} | harmonyActive={2}",
                CoopConfig.FormatSummary(), _autoOpenOverlay, CoopHarmonyBridge.IsActive));
        }

        public bool IsPortugueseActive()
        {
            if (_languageMode == 1)
                return true;
            if (_languageMode == 2)
                return false;

            try
            {
                return Localization.language == Localization.Languages.PortugueseBrazil;
            }
            catch
            {
                return false;
            }
        }

        private IEnumerator CheckForModUpdateCoroutine()
        {
            yield return new WaitForSecondsRealtime(2.0f);

            UnityWebRequest req = null;
            try
            {
                req = UnityWebRequest.Get(GitHubLatestReleaseApiUrl);
                req.SetRequestHeader("User-Agent", "CupheadCoop/" + CoopProtocol.ModVersion);
                req.SetRequestHeader("Accept", "application/vnd.github.v3+json");
                req.timeout = 8;
            }
            catch
            {
                if (req != null) req.Dispose();
                yield break;
            }

            using (req)
            {
                yield return req.SendWebRequest();

                try
                {
                    if (!req.isNetworkError && !req.isHttpError && req.downloadHandler != null)
                    {
                        string json = req.downloadHandler.text ?? string.Empty;
                        string remoteTag = ExtractTagFromReleaseJson(json);
                        if (!string.IsNullOrEmpty(remoteTag))
                        {
                            _latestRemoteVersion = remoteTag.TrimStart('v', 'V');
                            _updateAvailable = IsRemoteVersionNewer(CoopProtocol.ModVersion, _latestRemoteVersion);
                            _updateCheckCompleted = true;
                            CupheadCoopBootstrapper.Log(string.Format(
                                "GitHub Update Check: local=v{0}, latest=v{1}, updateAvailable={2}",
                                CoopProtocol.ModVersion, _latestRemoteVersion, _updateAvailable));
                        }
                    }
                }
                catch { }
            }
        }

        public static string ExtractTagFromReleaseJson(string json)
        {
            if (string.IsNullOrEmpty(json))
                return string.Empty;

            const string key = "\"tag_name\"";
            int keyIdx = json.IndexOf(key, StringComparison.OrdinalIgnoreCase);
            if (keyIdx < 0)
                return string.Empty;

            int colonIdx = json.IndexOf(':', keyIdx + key.Length);
            if (colonIdx < 0)
                return string.Empty;

            int firstQuote = json.IndexOf('"', colonIdx + 1);
            if (firstQuote < 0)
                return string.Empty;

            int secondQuote = json.IndexOf('"', firstQuote + 1);
            if (secondQuote < 0)
                return string.Empty;

            return json.Substring(firstQuote + 1, secondQuote - firstQuote - 1).Trim();
        }

        public static bool IsRemoteVersionNewer(string localVersion, string remoteVersion)
        {
            if (string.IsNullOrEmpty(remoteVersion))
                return false;

            int[] localParts = ParseVersionNumbers(localVersion);
            int[] remoteParts = ParseVersionNumbers(remoteVersion);
            for (int i = 0; i < 3; i++)
            {
                if (remoteParts[i] > localParts[i])
                    return true;
                if (remoteParts[i] < localParts[i])
                    return false;
            }
            return false;
        }

        private static int[] ParseVersionNumbers(string ver)
        {
            int[] parts = new int[3];
            if (string.IsNullOrEmpty(ver))
                return parts;

            string clean = ver.Trim().TrimStart('v', 'V');
            int dashIdx = clean.IndexOf('-');
            if (dashIdx >= 0)
                clean = clean.Substring(0, dashIdx);

            string[] tokens = clean.Split('.');
            for (int i = 0; i < tokens.Length && i < 3; i++)
            {
                int val;
                if (int.TryParse(tokens[i], out val))
                    parts[i] = val;
            }
            return parts;
        }

        private void ParseCommandLineArgs()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length; i++)
                {
                    if ((args[i] == "+connect_lobby" || args[i] == "-coop-join-lobby") && i + 1 < args.Length)
                    {
                        ulong lobbyId;
                        if (ulong.TryParse(args[i + 1].Trim(), out lobbyId) && lobbyId != 0)
                        {
                            _lobbyCodeInput = lobbyId.ToString();
                            Transport.QueuePendingLobbyJoin(lobbyId, "+connect_lobby");
                        }
                    }
                    else if (args[i] == "-coop-bridge-port" && i + 1 < args.Length)
                    {
                        int.TryParse(args[i + 1], out _bridgePort);
                    }
                    else if (args[i] == "-coop-host-udp" && i + 1 < args.Length)
                    {
                        int port;
                        if (int.TryParse(args[i + 1], out port))
                            Transport.HostUdp(port);
                    }
                    else if (args[i] == "-coop-join-udp" && i + 2 < args.Length)
                    {
                        int port;
                        if (int.TryParse(args[i + 2], out port))
                            Transport.JoinUdp(args[i + 1], port);
                    }
                    else if (args[i] == "-coop-save-dir" && i + 1 < args.Length)
                    {
                        CoopOnlineInterface.OverrideSaveDirectory = args[i + 1];
                        CupheadCoopBootstrapper.Log("Isolated save directory set to: " + CoopOnlineInterface.OverrideSaveDirectory);
                    }
                    else if (args[i] == "-coop-test-mode")
                    {
                        CoopOnlineInterface.TestModeNoSteamWrite = true;
                        CupheadCoopBootstrapper.Log("TestModeNoSteamWrite enabled (protects real Steam achievements during QA).");
                    }
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("ParseCommandLineArgs warning: " + ex.Message);
            }
        }

        private void StartAutomationBridge(int port)
        {
            try
            {
                _bridgeListener = new TcpListener(IPAddress.Loopback, port);
                _bridgeListener.Server.Blocking = false;
                _bridgeListener.Start();
                CupheadCoopBootstrapper.Log("Automation QA Bridge listening on 127.0.0.1:" + port);
            }
            catch
            {
                try
                {
                    _bridgePort = port + 1;
                    _bridgeListener = new TcpListener(IPAddress.Loopback, _bridgePort);
                    _bridgeListener.Server.Blocking = false;
                    _bridgeListener.Start();
                    CupheadCoopBootstrapper.Log("Automation QA Bridge listening on 127.0.0.1:" + _bridgePort);
                }
                catch { }
            }
        }

        public void OnUnitySceneLoaded(string sceneName)
        {
            if (Sync != null)
            {
                Sync.OnSceneLoaded(sceneName);
            }
            // v1.3.6 (GL-4) & v2.0.0: Auto-collapse the F9 overlay when connected and entering a gameplay level
            // (configurable via auto_hide_overlay_in_level = true/false).
            if (_autoHideOverlayInLevel && Transport != null && Transport.IsConnected && !string.IsNullOrEmpty(sceneName)
                && sceneName.StartsWith("scene_level_", StringComparison.OrdinalIgnoreCase))
            {
                if (_showMenu)
                {
                    _showMenu = false;
                    Cursor.visible = false;
                }
                _f9HintUntilTime = Time.unscaledTime + 5.0f;
            }
            UpdateSteamRichPresence(true);
        }

        private void Update()
        {
            if (!Application.runInBackground)
                Application.runInBackground = true;

            _richPresenceTimer += Time.unscaledDeltaTime;
            if (_richPresenceTimer >= 1.5f)
            {
                _richPresenceTimer = 0f;
                UpdateSteamRichPresence(false);
            }

            if (Input.GetKeyDown(_overlayKey))
            {
                SetOverlayVisible(!_showMenu);
            }

            if (_showMenu)
            {
                if (!Cursor.visible)
                    Cursor.visible = true;
                if (Cursor.lockState != CursorLockMode.None)
                    Cursor.lockState = CursorLockMode.None;

                if (Input.GetKeyDown(_hostKey))
                {
                    if (Transport.Role == CoopRole.None)
                        Transport.HostSteamLobby();
                    else if (Transport.UsingSteamP2P && Transport.CurrentLobbyId.IsValid())
                        Transport.InviteSteamFriend();
                }
                if (Input.GetKeyDown(_joinKey))
                {
                    if (Transport.Role == CoopRole.None)
                    {
                        string clip = (GUIUtility.systemCopyBuffer ?? string.Empty).Trim();
                        if (!string.IsNullOrEmpty(clip))
                            _lobbyCodeInput = clip;
                        ulong lobbyId;
                        if (ulong.TryParse(_lobbyCodeInput.Trim(), out lobbyId))
                            Transport.JoinSteamLobby(lobbyId);
                    }
                    else if (Transport.UsingSteamP2P && Transport.CurrentLobbyId.IsValid())
                    {
                        GUIUtility.systemCopyBuffer = Transport.CurrentLobbyId.m_SteamID.ToString();
                        _codeCopiedFeedbackUntil = Time.unscaledTime + 2.5f;
                    }
                }
            }

            if (Transport != null)
            {
                Transport.Poll();

                if (Transport.IsConnected)
                {
                    _pingTimer += Time.unscaledDeltaTime;
                    if (_pingTimer >= 1.0f)
                    {
                        _pingTimer = 0f;
                        Transport.Send(CoopProtocol.BuildPingPong(PacketType.Ping, DateTime.UtcNow.Ticks), false);
                    }
                }
            }

            if (Sync != null)
            {
                Sync.UpdateSync();
            }

            PollAutomationBridge();
        }

        private void LateUpdate()
        {
            if (Sync != null)
            {
                Sync.ApplyMapMotorVelocityLeash();
            }
            if (_showMenu)
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
        }

        private void FixedUpdate()
        {
            if (Sync != null)
            {
                Sync.FixedUpdateSync();
            }
        }

        private void PollAutomationBridge()
        {
            // v1.3.5: Throttle OS File.Exists() syscall and reuse cached paths (zero per-frame string allocs)
            float pollInterval = CoopOnlineInterface.TestModeNoSteamWrite ? 0.03f : 0.25f;
            if (Time.unscaledTime < _nextBridgePollTime)
                return;
            _nextBridgePollTime = Time.unscaledTime + pollInterval;

            try
            {
                string reqPath = !string.IsNullOrEmpty(_bridgeReqPath) ? _bridgeReqPath : Path.GetFullPath("coop_bridge_req.txt");
                string respPath = !string.IsNullOrEmpty(_bridgeRespPath) ? _bridgeRespPath : Path.GetFullPath("coop_bridge_resp.json");
                if (File.Exists(reqPath))
                {
                    string cmd = File.ReadAllText(reqPath, Encoding.UTF8).Trim();
                    File.Delete(reqPath);
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        string resp = HandleBridgeCommand(cmd);
                        CupheadCoopBootstrapper.FlushLog();
                        File.WriteAllText(respPath, resp, new UTF8Encoding(false));
                    }
                }
            }
            catch { }

            if (_bridgeListener == null)
                return;

            try
            {
                if (!_bridgeListener.Pending())
                    return;

                using (TcpClient client = _bridgeListener.AcceptTcpClient())
                using (NetworkStream stream = client.GetStream())
                using (StreamReader sr = new StreamReader(stream, Encoding.UTF8))
                using (StreamWriter sw = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true })
                {
                    client.ReceiveTimeout = 200;
                    string line = sr.ReadLine();
                    if (string.IsNullOrEmpty(line))
                        return;

                    string response = HandleBridgeCommand(line.Trim());
                    sw.WriteLine(response);
                }
            }
            catch { }
        }

        private string HandleBridgeCommand(string cmd)
        {
            if (cmd == "status")
            {
                Sync.EnsureOnlineWrapper();
                string scene = SceneManager.GetActiveScene().name;
                int achCount = Sync.OnlineWrapper != null ? Sync.OnlineWrapper.AchievementsSyncedCount : 0;
                string lastAch = Sync.OnlineWrapper != null ? Sync.OnlineWrapper.LastUnlockedAchievement : "None";
                bool p2Exists = PlayerManager.DoesPlayerExist(PlayerId.PlayerTwo);
                bool harmonyLoaded = IsHarmonyAssemblyLoaded();
                return string.Format(
                    "{{\"ok\":true,\"version\":\"{0}\",\"role\":\"{1}\",\"connected\":{2},\"scene\":\"{3}\",\"multiplayer\":{4},\"p2Exists\":{5},\"tick\":{6},\"seed\":{7},\"rttMs\":{8:F1},\"achievementsSynced\":{9},\"lastAchievement\":\"{10}\",\"bothHaveDlc\":{11},\"harmonyActive\":{12},\"harmonyLoaded\":{13},\"harmonyCorePatches\":{14},\"harmonyTranspiledMethods\":{15},\"useHarmonyConfig\":{16}}}",
                    CoopProtocol.ModVersion,
                    Transport.Role,
                    Transport.IsConnected ? "true" : "false",
                    scene,
                    PlayerManager.Multiplayer ? "true" : "false",
                    p2Exists ? "true" : "false",
                    Sync.LocalTick,
                    Sync.CurrentRngSeed,
                    Transport.LastRttMs,
                    achCount,
                    lastAch,
                    Sync.BothPlayersHaveDlc ? "true" : "false",
                    CoopHarmonyBridge.IsActive ? "true" : "false",
                    harmonyLoaded ? "true" : "false",
                    CoopHarmonyBridge.CorePatchCount,
                    CoopHarmonyBridge.TranspiledMethodCount,
                    CoopConfig.UseHarmony ? "true" : "false");
            }
            if (cmd == "force_join_p2")
            {
                Sync.ForceMultiplayerPlayerTwoJoined();
                Sync.ConfigureLocalAndRemoteInputs();
                return "{\"ok\":true,\"multiplayer\":true}";
            }
            if (cmd.StartsWith("load_level "))
            {
                string lvlName = cmd.Substring("load_level ".Length).Trim();
                Levels lvl = (Levels)Enum.Parse(typeof(Levels), lvlName, true);
                if (!PlayerData.Initialized)
                {
                    PlayerData.Init(null);
                }
                PlayerData.inGame = true;
                PlayerManager.Multiplayer = true;
                Sync.ForceMultiplayerPlayerTwoJoined();
                Level.SetCurrentMode(Level.Mode.Normal);
                SceneLoader.LoadLevel(lvl, SceneLoader.Transition.Fade, SceneLoader.Icon.None, null);
                return "{\"ok\":true,\"loadingLevel\":\"" + lvl + "\"}";
            }
            if (cmd == "get_players")
            {
                AbstractPlayerController p1 = PlayerManager.GetPlayer(PlayerId.PlayerOne);
                AbstractPlayerController p2 = PlayerManager.GetPlayer(PlayerId.PlayerTwo);
                float p1x = p1 != null ? p1.transform.position.x : 0f;
                float p1y = p1 != null ? p1.transform.position.y : 0f;
                float p2x = p2 != null ? p2.transform.position.x : 0f;
                float p2y = p2 != null ? p2.transform.position.y : 0f;
                LevelPlayerController lp2 = p2 as LevelPlayerController;
                bool p2Shooting = (lp2 != null && lp2.weaponManager != null && lp2.weaponManager.IsShooting);
                return string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "{{\"ok\":true,\"p1Exists\":{0},\"p2Exists\":{1},\"p1x\":{2:F2},\"p1y\":{3:F2},\"p2x\":{4:F2},\"p2y\":{5:F2},\"p2Shooting\":{6}}}",
                    p1 != null ? "true" : "false",
                    p2 != null ? "true" : "false",
                    p1x, p1y, p2x, p2y,
                    p2Shooting ? "true" : "false");
            }
            if (cmd.StartsWith("host_udp "))
            {
                int port = int.Parse(cmd.Substring("host_udp ".Length).Trim());
                Transport.HostUdp(port);
                return "{\"ok\":true,\"action\":\"host_udp\"}";
            }
            if (cmd.StartsWith("join_udp "))
            {
                string[] parts = cmd.Substring("join_udp ".Length).Trim().Split(':');
                Transport.JoinUdp(parts[0], int.Parse(parts[1]));
                return "{\"ok\":true,\"action\":\"join_udp\"}";
            }
            if (cmd.StartsWith("inject_packet "))
            {
                string b64 = cmd.Substring("inject_packet ".Length).Trim();
                byte[] raw = Convert.FromBase64String(b64);
                Transport.InjectTestPayload(raw);
                return "{\"ok\":true,\"injectedBytes\":" + raw.Length + "}";
            }
            if (cmd.StartsWith("unlock_achievement "))
            {
                Sync.EnsureOnlineWrapper();
                string achId = cmd.Substring("unlock_achievement ".Length).Trim();
                if (OnlineManager.Instance != null && OnlineManager.Instance.Interface != null)
                {
                    OnlineManager.Instance.Interface.UnlockAchievement(Sync.GetLocalPlayerId(), achId);
                    return "{\"ok\":true,\"unlocked\":\"" + achId + "\"}";
                }
                return "{\"ok\":false,\"error\":\"OnlineManager not ready\"}";
            }
            if (cmd == "verify_edge_cases")
            {
                return RunEdgeCaseVerification();
            }
            return "{\"ok\":false,\"error\":\"unknown_command\"}";
        }


        public static string FormatRichPresenceText(string sceneName, int levelId, bool isCoopConnected, bool pt)
        {
            string suffix = isCoopConnected
                ? (pt ? " (2 Jogadores)" : " (2 Players)")
                : (pt ? " (Sozinho)" : " (Solo)");

            string s = (sceneName ?? string.Empty).Trim();

            if (s.IndexOf("scene_title", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("scene_slot_select", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("scene_cutscene_intro", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return (pt ? "No Menu Principal" : "In Main Menu") + suffix;
            }
            if (s.IndexOf("scene_map_world_1", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return (pt ? "Explorando a Ilha Tinteiro I" : "Exploring Inkwell Isle I") + suffix;
            }
            if (s.IndexOf("scene_map_world_2", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return (pt ? "Explorando a Ilha Tinteiro II" : "Exploring Inkwell Isle II") + suffix;
            }
            if (s.IndexOf("scene_map_world_3", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return (pt ? "Explorando a Ilha Tinteiro III" : "Exploring Inkwell Isle III") + suffix;
            }
            if (s.IndexOf("scene_map_world_4", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return (pt ? "No Cassino do Rei Dado" : "In King Dice's Casino") + suffix;
            }
            if (s.IndexOf("scene_map_world_DLC", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return (pt ? "Explorando a Ilha Tinteiro IV" : "Exploring Inkwell Isle IV") + suffix;
            }
            if (s.IndexOf("scene_shop", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return (pt ? "No Empório do Torresmo" : "In Porkrind's Emporium") + suffix;
            }
            if (s.IndexOf("scene_win", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return (pt ? "Tela de Vitória" : "Victory Screen") + suffix;
            }

            if (Enum.IsDefined(typeof(Levels), levelId))
            {
                Levels lvl = (Levels)levelId;
                bool isRunAndGun = lvl == Levels.Platforming_Level_1_1
                    || lvl == Levels.Platforming_Level_1_2
                    || lvl == Levels.Platforming_Level_2_1
                    || lvl == Levels.Platforming_Level_2_2
                    || lvl == Levels.Platforming_Level_3_1
                    || lvl == Levels.Platforming_Level_3_2;
                bool isMausoleum = lvl == Levels.Mausoleum
                    || s.IndexOf("mausoleum", StringComparison.OrdinalIgnoreCase) >= 0;

                string lvlName = GetOfficialLevelName(lvl, pt);
                if (!string.IsNullOrEmpty(lvlName))
                {
                    if (isRunAndGun || isMausoleum)
                        return (pt ? "Jogando " : "Playing ") + lvlName + suffix;
                    return (pt ? "Enfrentando " : "Fighting ") + lvlName + suffix;
                }
            }

            if (s.StartsWith("scene_level_", StringComparison.OrdinalIgnoreCase))
            {
                return (pt ? "Em Combate" : "In Battle") + suffix;
            }

            return (pt ? "Jogando Cuphead" : "Playing Cuphead") + suffix;
        }

        public static string GetOfficialLevelName(Levels level, bool pt)
        {
            switch (level)
            {
                // World 1 Bosses
                case Levels.Veggies: return pt ? "Botânico Rebelde" : "The Root Pack";
                case Levels.Slime: return pt ? "Goopy Le Grande" : "Goopy Le Grande";
                case Levels.Frogs: return pt ? "Ribby e Croaks" : "Ribby and Croaks";
                case Levels.FlyingBlimp: return pt ? "Hilda Berg" : "Hilda Berg";
                case Levels.Flower: return pt ? "Cagney Cravo" : "Cagney Carnation";

                // World 2 Bosses
                case Levels.Baroness: return pt ? "Baronesa Von Bombom" : "Baroness Von Bon Bon";
                case Levels.Clown: return pt ? "Beppi, o Palhaço" : "Beppi The Clown";
                case Levels.FlyingGenie: return pt ? "Djimmi, o Grande" : "Djimmi The Great";
                case Levels.Dragon: return pt ? "Grim Matchstick" : "Grim Matchstick";
                case Levels.FlyingBird: return pt ? "Wally Warbles" : "Wally Warbles";

                // World 3 Bosses
                case Levels.Bee: return pt ? "Rumor Honeybottoms" : "Rumor Honeybottoms";
                case Levels.Pirate: return pt ? "Capitão Brineybeard" : "Captain Brineybeard";
                case Levels.SallyStagePlay: return pt ? "Sally Stageplay" : "Sally Stageplay";
                case Levels.Mouse: return pt ? "Werner Werman" : "Werner Werman";
                case Levels.Robot: return pt ? "Robô do Dr. Kahl" : "Dr. Kahl's Robot";
                case Levels.FlyingMermaid: return pt ? "Cala Maria" : "Cala Maria";
                case Levels.Train: return pt ? "Expresso Fantasma" : "Phantom Express";

                // World 4 (King Dice & Devil)
                case Levels.DicePalaceMain:
                case Levels.DicePalaceBooze:
                case Levels.DicePalaceChips:
                case Levels.DicePalaceCigar:
                case Levels.DicePalaceDomino:
                case Levels.DicePalaceEightBall:
                case Levels.DicePalaceFlyingHorse:
                case Levels.DicePalaceFlyingMemory:
                case Levels.DicePalaceRabbit:
                case Levels.DicePalaceRoulette:
                    return pt ? "Rei Dado" : "King Dice";
                case Levels.Devil:
                    return pt ? "O Diabo" : "The Devil";

                // DLC (Inkwell Isle IV) Bosses
                case Levels.OldMan: return pt ? "Glumstone, o Gigante" : "Glumstone The Giant";
                case Levels.RumRunners: return pt ? "Máfia do Contrabando" : "Moonshine Mob";
                case Levels.Airplane: return pt ? "Os Irmãos Uivantes" : "The Howling Aces";
                case Levels.SnowCult: return pt ? "Mortimer Freeze" : "Mortimer Freeze";
                case Levels.FlyingCowboy: return pt ? "Esther Winchester" : "Esther Winchester";
                case Levels.Saltbaker: return pt ? "Chef Saltbaker" : "Chef Saltbaker";
                case Levels.Graveyard: return pt ? "Anjo e Demônio" : "Angel and Demon";
                case Levels.ChessPawn:
                case Levels.ChessKnight:
                case Levels.ChessBishop:
                case Levels.ChessRook:
                case Levels.ChessQueen:
                    return pt ? "Torre do Rei" : "The King's Leap";

                // Run & Gun + Mausoleum
                case Levels.Platforming_Level_1_1: return pt ? "Loucura na Floresta" : "Forest Follies";
                case Levels.Platforming_Level_1_2: return pt ? "Problema na Árvore" : "Treetop Trouble";
                case Levels.Platforming_Level_2_1: return pt ? "Febre do Circo" : "Funfair Fever";
                case Levels.Platforming_Level_2_2: return pt ? "Casa de Diversões" : "Funhouse Frazzle";
                case Levels.Platforming_Level_3_1: return pt ? "Perigo no Píer" : "Perilous Piers";
                case Levels.Platforming_Level_3_2: return pt ? "Cume Tempestuoso" : "Rugged Ridge";
                case Levels.Mausoleum: return pt ? "Mausoléu" : "Mausoleum";
                default:
                    return string.Empty;
            }
        }

        private void UpdateSteamRichPresence(bool force)
        {
            if (CoopOnlineInterface.TestModeNoSteamWrite)
                return;

            try
            {
                if (!CoopNetworkTransport.IsSteamInitialized())
                    return;

                if (!_richPresenceEnabled)
                {
                    if (_lastAppliedRichPresence != "__CLEARED__")
                    {
                        Steamworks.SteamFriends.ClearRichPresence();
                        _lastAppliedRichPresence = "__CLEARED__";
                    }
                    return;
                }

                string sceneName = SceneManager.GetActiveScene().name;
                int levelId = Level.Current != null ? (int)Level.Current.CurrentLevel : (int)Level.PreviousLevel;
                if (sceneName == null || !sceneName.StartsWith("scene_level_", StringComparison.OrdinalIgnoreCase))
                {
                    if (Level.Current == null)
                        levelId = -1;
                }

                bool isConnected = Transport != null && Transport.IsConnected;
                bool pt = IsPortugueseActive();
                string statusText = FormatRichPresenceText(sceneName, levelId, isConnected, pt);

                if (!force && statusText == _lastAppliedRichPresence)
                    return;

                Steamworks.SteamFriends.SetRichPresence("status", statusText);
                _lastAppliedRichPresence = statusText;
            }
            catch { }
        }

        private string GetCurrentActivityText(bool pt)
        {
            try
            {
                string sceneName = SceneManager.GetActiveScene().name;
                int levelId = Level.Current != null ? (int)Level.Current.CurrentLevel : (int)Level.PreviousLevel;
                if (sceneName == null || !sceneName.StartsWith("scene_level_", StringComparison.OrdinalIgnoreCase))
                {
                    if (Level.Current == null)
                        levelId = -1;
                }
                bool isConnected = Transport != null && Transport.IsConnected;
                return FormatRichPresenceText(sceneName, levelId, isConnected, pt);
            }
            catch
            {
                return pt ? "Jogando Cuphead" : "Playing Cuphead";
            }
        }

        public bool CopyRecentLogToClipboard()
        {
            try
            {
                CupheadCoopBootstrapper.FlushLog();
                string path = Path.GetFullPath("CupheadCoop.log");
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    GUIUtility.systemCopyBuffer = "CupheadCoop v" + CoopProtocol.ModVersion + " - Log file not found.";
                    _logCopiedFeedbackUntil = Time.unscaledTime + 3.0f;
                    return true;
                }

                System.Collections.Generic.List<string> lineList = new System.Collections.Generic.List<string>(256);
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
                {
                    string ln;
                    while ((ln = sr.ReadLine()) != null)
                    {
                        lineList.Add(ln);
                    }
                }
                string[] lines = lineList.ToArray();
                int lastSessionIdx = -1;
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    if (lines[i] != null && lines[i].IndexOf("InitializeEarly()", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        lastSessionIdx = i;
                        break;
                    }
                }

                int start = lastSessionIdx >= 0
                    ? Math.Max(0, lastSessionIdx)
                    : Math.Max(0, lines.Length - 180);
                if (lines.Length - start > 180)
                    start = lines.Length - 180;

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("=== CupheadCoop v" + CoopProtocol.ModVersion + " Log ===");
                for (int i = start; i < lines.Length; i++)
                {
                    sb.AppendLine(lines[i]);
                }
                GUIUtility.systemCopyBuffer = sb.ToString();
                _logCopiedFeedbackUntil = Time.unscaledTime + 3.0f;
                return true;
            }
            catch (Exception ex)
            {
                try
                {
                    GUIUtility.systemCopyBuffer = "CupheadCoop v" + CoopProtocol.ModVersion + " Log Error: " + ex.Message;
                    _logCopiedFeedbackUntil = Time.unscaledTime + 3.0f;
                }
                catch { }
                return false;
            }
        }

        private string GetLocalPlayerDisplayName(bool pt)
        {
            if (string.IsNullOrEmpty(_cachedLocalPersonaName) || Time.unscaledTime >= _nextPersonaCacheRefreshTime)
            {
                try
                {
                    if (CoopNetworkTransport.IsSteamInitialized())
                    {
                        string name = Steamworks.SteamFriends.GetPersonaName();
                        if (!string.IsNullOrEmpty(name))
                            _cachedLocalPersonaName = name;
                    }
                    _nextPersonaCacheRefreshTime = Time.unscaledTime + 2.0f;
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(_cachedLocalPersonaName))
                return _cachedLocalPersonaName;
            return pt ? "Voce" : "You";
        }

        private string GetRemotePlayerDisplayName(bool pt)
        {
            if (Transport == null || !Transport.IsConnected)
                return pt ? "Aguardando parceiro..." : "Waiting for partner...";

            try
            {
                if (Transport.UsingSteamP2P && Transport.RemoteSteamId.IsValid() && CoopNetworkTransport.IsSteamInitialized())
                {
                    ulong remId = Transport.RemoteSteamId.m_SteamID;
                    if (remId != _cachedRemoteSteamIdULong || string.IsNullOrEmpty(_cachedRemotePersonaName) || Time.unscaledTime >= _nextPersonaCacheRefreshTime)
                    {
                        string friendName = Steamworks.SteamFriends.GetFriendPersonaName(Transport.RemoteSteamId);
                        if (!string.IsNullOrEmpty(friendName))
                        {
                            _cachedRemotePersonaName = friendName;
                            _cachedRemoteSteamIdULong = remId;
                        }
                        _nextPersonaCacheRefreshTime = Time.unscaledTime + 2.0f;
                    }
                    if (!string.IsNullOrEmpty(_cachedRemotePersonaName) && remId == _cachedRemoteSteamIdULong)
                        return _cachedRemotePersonaName;
                }
            }
            catch { }

            return Transport.Role == CoopRole.Host ? "Player 2" : "Host";
        }

        private string GetLocalizedStatusMessage(bool pt)
        {
            string raw = Transport.StatusMessage ?? string.Empty;
            if (raw == "Idle (Not Connected)" || raw == "Disconnected")
            {
                return pt ? "Desconectado (Pronto para conectar)" : "Idle (Not Connected)";
            }
            if (!pt)
            {
                // Translate common PT internal transport messages when UI is in English
                if (raw.StartsWith("Convite recebido", StringComparison.OrdinalIgnoreCase))
                    return "Steam Invite received! Waiting for saves to load...";
                if (raw.StartsWith("Parceiro caiu", StringComparison.OrdinalIgnoreCase))
                    return "Partner dropped. Lobby open, waiting for auto-reconnect...";
                if (raw.StartsWith("Conexao oscilou", StringComparison.OrdinalIgnoreCase))
                    return "Connection dropped. Auto-reconnecting (" + Transport.AutoReconnectAttemptsLeft + "x)...";
                if (raw.StartsWith("Reconectando a sala", StringComparison.OrdinalIgnoreCase))
                    return "Reconnecting to Steam Lobby...";
            }
            else
            {
                // Translate common EN internal transport messages when UI is in Portuguese
                if (raw.StartsWith("Creating Steam Friend Lobby", StringComparison.OrdinalIgnoreCase))
                    return "Criando Sala de Amigos na Steam...";
                if (raw.StartsWith("Hosting Steam Lobby", StringComparison.OrdinalIgnoreCase))
                    return "Sala Steam criada! Convide seu amigo [F5] ou copie o codigo [F6].";
                if (raw.StartsWith("Joining Steam Lobby", StringComparison.OrdinalIgnoreCase))
                    return "Entrando na Sala Steam...";
            }
            return raw;
        }

        private void OnGUI()
        {
            if (CoopMainMenuUi.IsSubmenuOpen)
            {
                CoopMainMenuUi.DrawSubmenuGui();
                if (!_showMenu)
                    return;
            }

            bool remoteVerMismatch = Transport != null && Transport.IsConnected
                && Sync != null && !string.IsNullOrEmpty(Sync.RemoteModVersion)
                && Sync.RemoteModVersion != CoopProtocol.ModVersion;

            if (!_showMenu)
            {
                if (remoteVerMismatch)
                {
                    bool ptHud = IsPortugueseActive();
                    string warn = ptHud
                        ? ("AVISO: Versao diferente! Voce: v" + CoopProtocol.ModVersion + " | Parceiro: v" + Sync.RemoteModVersion + " (" + _overlayKey + ")")
                        : ("WARNING: Version mismatch! You: v" + CoopProtocol.ModVersion + " | Partner: v" + Sync.RemoteModVersion + " (" + _overlayKey + ")");
                    GUI.Box(new Rect(12, 12, 490, 28), warn);
                }
                else if (Time.unscaledTime < _f9HintUntilTime)
                {
                    bool ptHint = IsPortugueseActive();
                    GUI.Box(new Rect(12, 12, 260, 24), ptHint ? ("Pressione " + _overlayKey + " para o menu Co-op") : ("Press " + _overlayKey + " for Co-op menu"));
                }

                if (_showPingHud && Transport != null && Transport.IsConnected)
                {
                    int pingMs = Mathf.RoundToInt(Transport.LastRttMs);
                    GUI.Box(new Rect(Screen.width - 142, 12, 130, 24), string.Format("Ping: {0} ms", pingMs));
                }
                return;
            }

            bool pt = IsPortugueseActive();
            string title = pt
                ? ("Cuphead Co-op Online v" + CoopProtocol.ModVersion + " (" + _overlayKey + ")")
                : ("Cuphead Online Co-op v" + CoopProtocol.ModVersion + " (" + _overlayKey + ")");

            bool dlcLockedInSession = Transport.IsConnected && !Sync.BothPlayersHaveDlc;
            bool hasDlcWarn = !string.IsNullOrEmpty(Sync.LastDlcWarning);
            bool hasVerErr = !string.IsNullOrEmpty(Sync.LastVersionMismatchError);
            int contentHeight = 486
                + (_updateAvailable ? 48 : 0)
                + (dlcLockedInSession ? 38 : 0)
                + (hasDlcWarn ? 38 : 0)
                + (hasVerErr ? 42 : 0)
                + (remoteVerMismatch ? 40 : 0);
            int maxScreenBoxHeight = Mathf.Max(260, Screen.height - 24);
            bool needsScroll = contentHeight > maxScreenBoxHeight;
            int boxHeight = needsScroll ? maxScreenBoxHeight : contentHeight;
            const int boxWidth = 450;
            GUI.Box(new Rect(12, 12, boxWidth, boxHeight), title);

            // Language toggle pill in the top-right corner of the box (wider so "Idioma: Auto (PT)" never clips)
            string langBtnLabel = _languageMode == 0
                ? (pt ? "Idioma: Auto (PT)" : "Lang: Auto (EN)")
                : (pt ? "Idioma: PT" : "Lang: EN");
            if (GUI.Button(new Rect(12 + boxWidth - 126, 34, 118, 20), langBtnLabel))
            {
                _languageMode = (_languageMode + 1) % 3;
                UpdateSteamRichPresence(true);
            }

            GUILayout.BeginArea(new Rect(22, 38, boxWidth - 20, boxHeight - 32));
            if (needsScroll)
            {
                _overlayScrollPos = GUILayout.BeginScrollView(_overlayScrollPos, GUILayout.Width(boxWidth - 20), GUILayout.Height(boxHeight - 34));
            }
            bool steamReady = CoopNetworkTransport.IsSteamInitialized();
            GUILayout.Label("Steam API: " + (steamReady
                ? (pt ? "CONECTADA (Pronto)" : "CONNECTED (Ready)")
                : (pt ? "Inicializando..." : "Initializing...")));

            string engineLabel = CoopHarmonyBridge.IsActive
                ? string.Format("Harmony ON ({0} patches | {1} RNG)", CoopHarmonyBridge.CorePatchCount, CoopHarmonyBridge.TranspiledMethodCount)
                : (pt ? "Doorstop Puro (Fallback)" : "Doorstop Pure (Fallback)");
            GUILayout.Label((pt ? "Motor Sync: " : "Sync Engine: ") + engineLabel);

            GUILayout.Label("Status: " + GetLocalizedStatusMessage(pt));

            string roleLabel = Transport.Role == CoopRole.None
                ? (pt ? "Nenhum" : "None")
                : Transport.Role.ToString();
            string connLabel = Transport.IsConnected
                ? (pt ? "Sim" : "Yes")
                : (pt ? "Nao" : "No");
            GUILayout.Label(string.Format(
                pt ? "Papel: {0} | Conectado: {1} | Ping: {2:F0} ms" : "Role: {0} | Connected: {1} | Ping: {2:F0} ms",
                roleLabel, connLabel, Transport.LastRttMs));

            if (_cachedRichLabelStyle == null)
            {
                _cachedRichLabelStyle = new GUIStyle(GUI.skin.label) { richText = true };
            }
            if (_cachedCenterLabelStyle == null)
            {
                _cachedCenterLabelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
            }
            GUIStyle richLabelStyle = _cachedRichLabelStyle;
            string dlcStatus;
            if (!Transport.IsConnected)
            {
                if (CoopSyncController.IsLocalDlcEnabled())
                    dlcStatus = pt ? "Ativa (Detectada)" : "Active (Detected)";
                else
                    dlcStatus = pt ? "Desativada" : "Not detected";
            }
            else if (Sync.BothPlayersHaveDlc)
            {
                dlcStatus = pt ? "Ativa (Ambos possuem)" : "Active (Both players own DLC)";
            }
            else if (CoopSyncController.IsLocalDlcEnabled())
            {
                dlcStatus = pt
                    ? "<color=#FF6B6B><b>[!]</b></color> Bloqueada (Parceiro sem DLC)"
                    : "<color=#FF6B6B><b>[!]</b></color> Locked (Partner lacks DLC)";
            }
            else
            {
                dlcStatus = pt
                    ? "<color=#FF6B6B><b>[!]</b></color> Desativada (Apenas jogo base)"
                    : "<color=#FF6B6B><b>[!]</b></color> Disabled (Base game only)";
            }
            GUILayout.Label("DLC (Delicious Last Course): " + dlcStatus, richLabelStyle);

            if (dlcLockedInSession)
            {
                string dlcLockExplain = pt
                    ? "<color=#FF6B6B><b>[!]</b></color> Conteudo da DLC (Ilha IV, barco, armas, Chalice) bloqueado nesta sessao."
                    : "<color=#FF6B6B><b>[!]</b></color> DLC content (Isle IV, boat, weapons, Chalice) locked this session.";
                GUILayout.Label(dlcLockExplain, richLabelStyle);
            }

            string achStatus = Sync.OnlineWrapper != null
                ? string.Format(
                    pt ? "Ativo (Ultima: {0} | Total: {1})" : "Active (Last: {0} | Total: {1})",
                    Sync.OnlineWrapper.LastUnlockedAchievement,
                    Sync.OnlineWrapper.AchievementsSyncedCount)
                : (pt ? "Aguardando OnlineManager..." : "Waiting for OnlineManager...");
            GUILayout.Label((pt ? "Conquistas Steam: " : "Steam Achievements: ") + achStatus);

            if (!string.IsNullOrEmpty(Sync.LastDlcWarning))
            {
                GUILayout.Label(Sync.LastDlcWarning);
            }
            if (!string.IsNullOrEmpty(Sync.LastVersionMismatchError))
            {
                GUILayout.Label(Sync.LastVersionMismatchError);
            }
            if (remoteVerMismatch)
            {
                string mismatchBanner = pt
                    ? ("<color=#FF6B6B><b>[!]</b></color> Versao diferente! Voce: v" + CoopProtocol.ModVersion + " | Parceiro: v" + Sync.RemoteModVersion)
                    : ("<color=#FF6B6B><b>[!]</b></color> Version mismatch! You: v" + CoopProtocol.ModVersion + " | Partner: v" + Sync.RemoteModVersion);
                GUILayout.Label(mismatchBanner, richLabelStyle);
            }

            GUILayout.Space(4);

            if (Transport.Role == CoopRole.None)
            {
                GUILayout.Label(pt
                    ? "=== JOGAR PELA STEAM (Sem Radmin / Sem Portas) ==="
                    : "=== PLAY VIA STEAM (No VPN / No Port Forwarding) ===");
                if (GUILayout.Button(pt
                    ? ("1. CRIAR SALA STEAM - Host [Tecla " + _hostKey + "]")
                    : ("1. HOST STEAM LOBBY [" + _hostKey + " Key]")))
                {
                    Transport.HostSteamLobby();
                }

                GUILayout.BeginHorizontal();
                GUILayout.Label(pt ? "Codigo da Sala:" : "Lobby Code:", GUILayout.Width(95));
                _lobbyCodeInput = GUILayout.TextField(_lobbyCodeInput, GUILayout.Width(145));
                if (GUILayout.Button(pt ? ("Colar+Entrar [" + _joinKey + "]") : ("Paste+Join [" + _joinKey + "]"), GUILayout.Width(135)))
                {
                    string clip = (GUIUtility.systemCopyBuffer ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(clip))
                        _lobbyCodeInput = clip;
                    ulong lobbyId;
                    if (ulong.TryParse(_lobbyCodeInput.Trim(), out lobbyId))
                        Transport.JoinSteamLobby(lobbyId);
                }
                GUILayout.EndHorizontal();

                GUILayout.Space(4);
                GUILayout.Label(pt
                    ? "=== TESTE LOCAL / LAN (Opcional) ==="
                    : "=== DIRECT UDP / LAN (Optional) ===");
                GUILayout.BeginHorizontal();
                GUILayout.Label("IP:", GUILayout.Width(25));
                _ipInput = GUILayout.TextField(_ipInput, GUILayout.Width(130));
                GUILayout.Label(pt ? "Porta:" : "Port:", GUILayout.Width(42));
                _portInput = GUILayout.TextField(_portInput, GUILayout.Width(65));
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Host UDP"))
                {
                    int port;
                    if (int.TryParse(_portInput, out port))
                        Transport.HostUdp(port);
                }
                if (GUILayout.Button("Join UDP"))
                {
                    int port;
                    if (int.TryParse(_portInput, out port))
                        Transport.JoinUdp(_ipInput, port);
                }
                GUILayout.EndHorizontal();
            }
            else
            {
                // Connected Players List with Role & Ping
                string localName = GetLocalPlayerDisplayName(pt);
                string remoteName = GetRemotePlayerDisplayName(pt);
                int pingMs = Mathf.RoundToInt(Transport.LastRttMs);
                string hostLine;
                string p2Line;
                if (Transport.Role == CoopRole.Host)
                {
                    hostLine = string.Format(pt ? "  [Host] {0} (Voce) - 0 ms" : "  [Host] {0} (You) - 0 ms", localName);
                    p2Line = Transport.IsConnected
                        ? string.Format("  [Player 2] {0} - {1} ms", remoteName, pingMs)
                        : ("  [Player 2] " + remoteName);
                }
                else
                {
                    hostLine = Transport.IsConnected
                        ? string.Format("  [Host] {0} - {1} ms", remoteName, pingMs)
                        : ("  [Host] " + remoteName);
                    p2Line = string.Format(pt ? "  [Player 2] {0} (Voce) - 0 ms" : "  [Player 2] {0} (You) - 0 ms", localName);
                }
                GUILayout.Label(pt ? "Jogadores na Sessao:" : "Players in Session:");
                GUILayout.Label(hostLine);
                GUILayout.Label(p2Line);

                if (Transport.UsingSteamP2P && Transport.CurrentLobbyId.IsValid())
                {
                    string code = Transport.CurrentLobbyId.m_SteamID.ToString();
                    GUILayout.Label((pt ? "Codigo da sua Sala Steam: " : "Your Steam Lobby Code: ") + code);

                    bool showCodeCopied = Time.unscaledTime < _codeCopiedFeedbackUntil;
                    string copyCodeLabel = showCodeCopied
                        ? (pt ? "✔ Codigo Copiado!" : "✔ Code Copied!")
                        : (pt ? ("Copiar Codigo [" + _joinKey + "]") : ("Copy Code [" + _joinKey + "]"));

                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button(copyCodeLabel))
                    {
                        GUIUtility.systemCopyBuffer = code;
                        _codeCopiedFeedbackUntil = Time.unscaledTime + 2.5f;
                    }
                    if (GUILayout.Button(pt ? ("Convidar na Steam [" + _hostKey + "]") : ("Invite on Steam [" + _hostKey + "]")))
                    {
                        Transport.InviteSteamFriend();
                    }
                    GUILayout.EndHorizontal();
                }

                string resyncBtnLabel = (Time.unscaledTime < _resyncFeedbackUntil)
                    ? (pt ? "✔ Partida Ressincronizada!" : "✔ Match Resynced!")
                    : (pt ? "Ressincronizar Partida / Forcar Player 2" : "Resync Match / Force Player 2");
                if (GUILayout.Button(resyncBtnLabel))
                {
                    Sync.TriggerManualFullResync(false);
                    _resyncFeedbackUntil = Time.unscaledTime + 2.5f;
                }

                if (GUILayout.Button(pt
                    ? "Desconectar Sessao Co-op"
                    : "Disconnect Co-op Session"))
                {
                    Transport.Disconnect();
                    UpdateSteamRichPresence(true);
                }
            }

            GUILayout.Space(6);

            // Row 1 of Footer: Standardized GitHub + Nexus Mods (Feedback & Bugs)
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(pt ? "GitHub (Feedback & Bugs)" : "GitHub (Feedback & Bugs)"))
            {
                Application.OpenURL(GitHubRepoUrl);
            }
            if (GUILayout.Button(pt ? "Nexus Mods (Feedback & Bugs)" : "Nexus Mods (Feedback & Bugs)"))
            {
                Application.OpenURL(NexusModsUrl);
            }
            GUILayout.EndHorizontal();

            // Optional Dual Download Row when a new update is available
            if (_updateAvailable)
            {
                string updNotice = pt
                    ? ("Nova versao v" + _latestRemoteVersion + " disponivel! Escolha onde baixar:")
                    : ("New version v" + _latestRemoteVersion + " available! Choose download:");
                GUILayout.Label(updNotice, _cachedCenterLabelStyle);

                GUILayout.BeginHorizontal();
                if (GUILayout.Button(pt ? "Baixar no GitHub" : "Download on GitHub"))
                {
                    Application.OpenURL(GitHubReleasesUrl);
                }
                if (GUILayout.Button(pt ? "Baixar no Nexus Mods" : "Download on Nexus Mods"))
                {
                    Application.OpenURL(NexusModsUrl);
                }
                GUILayout.EndHorizontal();
            }

            // Bottom Row of Footer: Centered Version status + Copy Log to Clipboard with Instant Feedback
            GUILayout.BeginHorizontal();
            string verLabel = _updateAvailable
                ? ("v" + CoopProtocol.ModVersion + " -> v" + _latestRemoteVersion)
                : (_updateCheckCompleted
                    ? (pt ? ("v" + CoopProtocol.ModVersion + " (Atualizado)") : ("v" + CoopProtocol.ModVersion + " (Up to date)"))
                    : ("v" + CoopProtocol.ModVersion));
            GUILayout.Label(verLabel, _cachedCenterLabelStyle, GUILayout.Width(185), GUILayout.Height(22));

            bool showCopied = Time.unscaledTime < _logCopiedFeedbackUntil;
            string copyLogLabel = showCopied
                ? (pt ? "✔ Log Copiado!" : "✔ Log Copied!")
                : (pt ? "Copiar Log (CupheadCoop.log)" : "Copy Log (CupheadCoop.log)");
            if (GUILayout.Button(copyLogLabel))
            {
                CopyRecentLogToClipboard();
            }
            GUILayout.EndHorizontal();

            if (needsScroll)
            {
                GUILayout.EndScrollView();
            }
            GUILayout.EndArea();
        }

        private void OnApplicationQuit()
        {
            try
            {
                Time.timeScale = 1f;
                if (Transport != null && (Transport.IsConnected || Transport.Role != CoopRole.None))
                {
                    Transport.Disconnect();
                }
                CupheadCoopBootstrapper.CloseLogWriter();
            }
            catch { }
        }

        private void OnDestroy()
        {
            if (_bridgeListener != null)
            {
                try { _bridgeListener.Stop(); } catch { }
                _bridgeListener = null;
            }
        }
    }
}
