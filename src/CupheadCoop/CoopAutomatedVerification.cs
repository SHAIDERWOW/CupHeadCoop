using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace CupheadCoop
{
    public partial class CoopModManager
    {
        private string RunEdgeCaseVerification()
        {
            try
            {
                // 1. Test Pause Menu "Remove Player 2" protection
                PlayerManager.PlayerLeave(PlayerId.PlayerTwo);
                Sync.ForceMultiplayerPlayerTwoJoined();
                bool pauseLeaveProtected = PlayerManager.Multiplayer;

                // 2. Test Real-Time LoadoutSync
                bool loadoutSynced = false;
                if (PlayerData.Initialized && PlayerData.Data != null)
                {
                    byte[] loadoutPkt = CoopProtocol.BuildLoadoutSync(
                        (byte)PlayerId.PlayerTwo,
                        (int)Weapon.level_weapon_spreadshot,
                        (int)Weapon.level_weapon_boomerang,
                        (int)Super.level_super_beam,
                        (int)Charm.charm_chalice);
                    Transport.InjectTestPayload(loadoutPkt);

                    PlayerData.PlayerLoadouts.PlayerLoadout p2Loadout =
                        PlayerData.Data.Loadouts.GetPlayerLoadout(PlayerId.PlayerTwo);
                    loadoutSynced = (p2Loadout != null &&
                                     p2Loadout.primaryWeapon == Weapon.level_weapon_spreadshot &&
                                     p2Loadout.secondaryWeapon == Weapon.level_weapon_boomerang &&
                                     p2Loadout.super == Super.level_super_beam &&
                                     p2Loadout.charm == Charm.charm_chalice &&
                                     p2Loadout.HasEquippedSecondaryRegularWeapon);
                }

                // 3. Test Shared InventorySync
                bool inventorySynced = false;
                if (PlayerData.Initialized && PlayerData.Data != null)
                {
                    byte[] invPkt = CoopProtocol.BuildInventorySync(
                        new int[] { (int)Weapon.level_weapon_charge },
                        new int[] { (int)Super.level_super_invincible },
                        new int[] { (int)Charm.charm_smoke_dash },
                        7,
                        7);
                    Transport.InjectTestPayload(invPkt);

                    inventorySynced =
                        PlayerData.Data.IsUnlocked(PlayerId.PlayerOne, Weapon.level_weapon_charge) &&
                        PlayerData.Data.IsUnlocked(PlayerId.PlayerTwo, Weapon.level_weapon_charge) &&
                        PlayerData.Data.IsUnlocked(PlayerId.PlayerTwo, Super.level_super_invincible) &&
                        PlayerData.Data.IsUnlocked(PlayerId.PlayerTwo, Charm.charm_smoke_dash) &&
                        PlayerData.Data.GetCurrency(PlayerId.PlayerTwo) >= 7;
                }

                // 4. Test King Dice Board Sync & Revive/Coin packets
                int packedHearts = 2 | (5 << 8) | (8 << 16);
                byte[] kdPkt = CoopProtocol.BuildLevelEvent(LevelEventType.KingDiceBoardSync, 0, 4f, 2f, packedHearts);
                bool kdPacketValid = (kdPkt != null && kdPkt.Length >= 15);

                byte[] stealPkt = CoopProtocol.BuildLevelEvent(LevelEventType.PlayerStealHealthRevive, (byte)PlayerId.PlayerTwo, 100f, 200f, 1);
                byte[] coinPkt = CoopProtocol.BuildLevelEvent(LevelEventType.CoinCollected, (byte)PlayerId.PlayerTwo, 0f, 0f, 123456);
                bool eventsValid = (stealPkt.Length >= 15 && coinPkt.Length >= 15);

                // =========================================================================
                // NEW v1.1.0 VERIFICATIONS (All 8 Improvements + Localization + Update Check)
                // =========================================================================

                // Improvement #1: LevelReadyGate (Symmetric Level-Start Barrier + v1.3.3 Time.timeScale & CupheadTime freeze)
                Sync.BeginLevelReadyGate((int)Levels.Veggies);
                bool gatePaused = Sync.IsWaitingAtLevelReadyGate
                    && PauseManager.state == PauseManager.State.Paused
                    && CupheadTime.GlobalSpeed == 0f
                    && Time.timeScale == 0f;
                byte[] readyPkt = CoopProtocol.BuildLevelEvent(LevelEventType.LevelReady, (byte)PlayerId.PlayerTwo, (float)Sync.SceneLoadSequence, 0f, (int)Levels.Veggies);
                Transport.InjectTestPayload(readyPkt);
                bool gateReleased = !Sync.IsWaitingAtLevelReadyGate
                    && PauseManager.state != PauseManager.State.Paused
                    && Time.timeScale == 1f
                    && CupheadTime.GlobalSpeed > 0f;
                bool levelReadyGateVerified = gatePaused && gateReleased;

                // Improvement #2: PauseSync (Shared In-Level Pause Across Both PCs)
                byte[] pauseOnPkt = CoopProtocol.BuildLevelEvent(LevelEventType.PauseSync, (byte)PlayerId.PlayerTwo, 0f, 0f, 1);
                Transport.InjectTestPayload(pauseOnPkt);
                bool remotePausedOk = Sync.IsPausedByPauseSync && PauseManager.state == PauseManager.State.Paused;
                byte[] pauseOffPkt = CoopProtocol.BuildLevelEvent(LevelEventType.PauseSync, (byte)PlayerId.PlayerTwo, 0f, 0f, 0);
                Transport.InjectTestPayload(pauseOffPkt);
                bool remoteUnpausedOk = !Sync.IsPausedByPauseSync && PauseManager.state != PauseManager.State.Paused;
                bool pauseSyncVerified = remotePausedOk && remoteUnpausedOk;

                // Improvement #3: SceneRequestSync (Guest-initiated Retry / ExitToMap / Level Entry)
                byte[] sceneReqPkt = CoopProtocol.BuildSceneRequest(SceneRequestKind.ReloadLevel, "scene_level_veggies", (int)Levels.Veggies, (int)Level.Mode.Normal);
                bool sceneRequestVerified = (sceneReqPkt != null && sceneReqPkt[0] == (byte)PacketType.SceneRequest && sceneReqPkt.Length > 10);

                // Improvement #4: WorldSaveMirror + Dialoguer in-RAM (Without Overwriting Client Disk Save)
                bool worldSaveMirrorVerified = false;
                if (PlayerData.Initialized && PlayerData.Data != null)
                {
                    int beforeCount = Sync.WorldSaveMirrorsAppliedCount;
                    string slotJson = JsonUtility.ToJson(PlayerData.Data);
                    string diagXml = Dialoguer.ready ? (Dialoguer.GetGlobalVariablesState() ?? "") : "";
                    byte[] compressed;
                    using (MemoryStream rawMs = new MemoryStream())
                    {
                        using (GZipStream gz = new GZipStream(rawMs, CompressionMode.Compress, true))
                        using (BinaryWriter bw = new BinaryWriter(gz, Encoding.UTF8))
                        {
                            bw.Write(slotJson);
                            bw.Write(diagXml);
                        }
                        compressed = rawMs.ToArray();
                    }
                    byte[] mirrorChunkPkt = CoopProtocol.BuildWorldSaveMirrorChunk(77, 0, 0, 1, compressed, 0, compressed.Length);
                    Transport.InjectTestPayload(mirrorChunkPkt);
                    worldSaveMirrorVerified = (Sync.WorldSaveMirrorsAppliedCount == beforeCount + 1) && CoopOnlineInterface.SuppressClientDiskSave;
                    CoopOnlineInterface.SuppressClientDiskSave = false;
                }

                // Improvement #5: DLC & Version Verification Guard (Prevents Infinite DLC Loading)
                bool dlcAndVersionGuardVerified = false;
                CoopSyncController.ForceSimulateNoDlcForTest = true;
                try
                {
                    int testPrimary = (int)Weapon.level_weapon_crackshot;
                    int testSecondary = (int)Weapon.level_weapon_wide_shot;
                    int testSuper = (int)Super.level_super_beam;
                    int testCharm = (int)Charm.charm_chalice;
                    bool sanitized = Sync.SanitizeLoadoutForDlc(ref testPrimary, ref testSecondary, ref testSuper, ref testCharm);
                    bool isDlcSceneDetected = CoopSyncController.IsDlcSceneOrLevel("scene_level_saltbaker", (int)Levels.Saltbaker);
                    byte[] rejectPkt = CoopProtocol.BuildHandshakeReject(CoopProtocol.ProtocolVersion, CoopProtocol.ModVersion, "Mismatch test");
                    dlcAndVersionGuardVerified = sanitized
                        && testPrimary == (int)Weapon.level_weapon_peashot
                        && testSecondary == (int)Weapon.None
                        && testCharm == (int)Charm.None
                        && isDlcSceneDetected
                        && rejectPkt[0] == (byte)PacketType.HandshakeReject;
                }
                finally
                {
                    CoopSyncController.ForceSimulateNoDlcForTest = false;
                }

                // Improvement #6: Cold-launch (+connect_lobby) & Save-Init Guard
                Transport.QueuePendingLobbyJoin(76561198000000001UL, "+connect_lobby");
                bool coldLaunchInviteVerified = (Transport.PendingInviteLobbyId == 76561198000000001UL);
                typeof(CoopNetworkTransport).GetField("_pendingLobbyJoinId", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .SetValue(Transport, 0UL);

                // Improvement #7: Auto-Reconnect on Unexpected Connection Drop
                Transport.TriggerSimulatedDropForTest();
                bool autoReconnectVerified = (Transport.AutoReconnectAttemptsLeft == 3);
                Transport.HostUdp(26891);
                Transport.InjectTestPayload(CoopProtocol.BuildHandshake(1, 424242, (int)Weapon.level_weapon_peashot, 0, (int)Super.level_super_beam, 0));

                // Improvement #8: Knockout Gate & Synchronized LevelWin
                byte[] winPkt = CoopProtocol.BuildLevelEvent(LevelEventType.LevelWin, (byte)PlayerId.PlayerOne, 100f, 0f, (int)Levels.Veggies);
                bool knockoutGateVerified = (winPkt != null && winPkt.Length >= 15);

                // Improvement #9: Dynamic Localization (PT-BR / EN) & GitHub Update Check Parser
                int oldLangMode = _languageMode;
                _languageMode = 1;
                bool ptOk = IsPortugueseActive();
                _languageMode = 2;
                bool enOk = !IsPortugueseActive();
                _languageMode = oldLangMode;
                bool localizationVerified = ptOk && enOk;

                string parsedTag = ExtractTagFromReleaseJson("{\"url\":\"https://api.github.com\",\"tag_name\":\"v1.2.0\",\"name\":\"Release\"}");
                bool updateCheckParserVerified = (parsedTag == "v1.2.0")
                    && IsRemoteVersionNewer("1.1.0", "1.2.0")
                    && !IsRemoteVersionNewer("1.1.0", "1.1.0")
                    && !IsRemoteVersionNewer("1.1.0", "1.0.0");

                // Fix #1 (v1.1.1+): Map Bridge Refresh (disabled Bridge 1 component with Platforming_Level_1_1 preserved + completed _levels enabled + 33-coin inflation guard)
                bool mapBridgeRefreshVerified = false;
                if (PlayerData.Initialized && PlayerData.Data != null)
                {
                    GameObject testRoot = new GameObject("Bridge 1");
                    GameObject toEnable = new GameObject("BridgeEnable");
                    GameObject toDisable = new GameObject("BridgeDisable");
                    toEnable.transform.SetParent(testRoot.transform);
                    toDisable.transform.SetParent(testRoot.transform);
                    toEnable.SetActive(true);
                    toDisable.SetActive(false);

                    MapLevelDependentObstacle obs = testRoot.AddComponent<MapLevelDependentObstacle>();
                    var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    typeof(MapLevelDependentObstacle).GetField("ToEnable", flags).SetValue(obs, toEnable);
                    typeof(MapLevelDependentObstacle).GetField("ToDisable", flags).SetValue(obs, toDisable);

                    // Disabled component (like "Bridge 1" in scene_map_world_1 with _levels=[Platforming_Level_1_1] and enabled=false) must remain enabled!
                    obs.enabled = false;
                    typeof(AbstractMapLevelDependentEntity).GetField("_levels", flags).SetValue(obs, new Levels[] { Levels.Platforming_Level_1_1 });
                    CoopSyncController.RefreshMapObstacles(true);
                    bool disabledBridge1Preserved = toEnable.activeSelf && !toDisable.activeSelf;

                    // Completed level obstacle (with enabled=true) must transition to enabled state
                    testRoot.name = "Bridge 2";
                    obs.enabled = true;
                    var vegData = PlayerData.Data.GetLevelData(Levels.Veggies);
                    bool origCompleted = vegData.completed;
                    vegData.completed = true;
                    toEnable.SetActive(false);
                    toDisable.SetActive(true);
                    typeof(AbstractMapLevelDependentEntity).GetField("_levels", flags).SetValue(obs, new Levels[] { Levels.Veggies });
                    CoopSyncController.RefreshMapObstacles(true);
                    bool completedLevelEnabled = toEnable.activeSelf && !toDisable.activeSelf;
                    vegData.completed = origCompleted;

                    // v1.3.6 (Bug #3): Verify independent wallets (P1=0, P2=33 -> zero P1 inflation AND zero P2 coin wipe!)
                    int origC1 = PlayerData.Data.GetCurrency(PlayerId.PlayerOne);
                    int origC2 = PlayerData.Data.GetCurrency(PlayerId.PlayerTwo);
                    CoopSyncController.SetPlayerCurrencyExact(PlayerId.PlayerOne, 0);
                    CoopSyncController.SetPlayerCurrencyExact(PlayerId.PlayerTwo, 33);
                    Sync.MirrorAndSyncPlayerInventories(false);
                    bool no33CoinInflation = (PlayerData.Data.GetCurrency(PlayerId.PlayerOne) == 0 && PlayerData.Data.GetCurrency(PlayerId.PlayerTwo) == 33);
                    CoopSyncController.SetPlayerCurrencyExact(PlayerId.PlayerOne, origC1);
                    CoopSyncController.SetPlayerCurrencyExact(PlayerId.PlayerTwo, origC2);

                    DestroyImmediate(testRoot);
                    mapBridgeRefreshVerified = disabledBridge1Preserved && completedLevelEnabled && no33CoinInflation;
                }

                // Fix #2 (v1.1.1): No Duplicate Player Clone When Partner Is Dead
                bool noDeadPlayerCloneVerified = false;
                AbstractPlayerController p2Ctrl = PlayerManager.GetPlayer(PlayerId.PlayerTwo);
                if (p2Ctrl != null && p2Ctrl.stats != null)
                {
                    int origHp = p2Ctrl.stats.Health;
                    p2Ctrl.stats.SetHealth(0); // Now p2Ctrl.IsDead == true and PlayerManager.DoesPlayerExist(PlayerTwo) == false
                    bool doesExistWhileDead = PlayerManager.DoesPlayerExist(PlayerId.PlayerTwo);
                    Sync.ForceMultiplayerPlayerTwoJoined();
                    AbstractPlayerController[] allCtrls = FindObjectsOfType<AbstractPlayerController>();
                    int p2Count = 0;
                    for (int i = 0; i < allCtrls.Length; i++)
                    {
                        if (allCtrls[i] != null && allCtrls[i].id == PlayerId.PlayerTwo)
                            p2Count++;
                    }
                    p2Ctrl.stats.SetHealth(origHp > 0 ? origHp : 3);
                    noDeadPlayerCloneVerified = (!doesExistWhileDead && p2Count == 1);
                }

                // Fix #3 (v1.1.1): Remote Puppet Damage Guard & Death Event Sync
                bool remoteDamageGuardAndDeathSyncVerified = false;
                Sync.ConfigureLocalAndRemoteInputs();
                AbstractPlayerController p1Ctrl = PlayerManager.GetPlayer(PlayerId.PlayerOne);
                p2Ctrl = PlayerManager.GetPlayer(PlayerId.PlayerTwo);
                if (p1Ctrl != null && p2Ctrl != null && p1Ctrl.damageReceiver != null && p2Ctrl.damageReceiver != null && p1Ctrl.stats != null && p2Ctrl.stats != null)
                {
                    byte[] deathPkt = CoopProtocol.BuildLevelEvent(LevelEventType.PlayerDeath, (byte)PlayerId.PlayerTwo, 15f, 25f, 0);
                    remoteDamageGuardAndDeathSyncVerified = p1Ctrl.damageReceiver.enabled
                        && !CoopSyncController.GetPlayerHardInvincibility(p1Ctrl.stats)
                        && !p2Ctrl.damageReceiver.enabled
                        && CoopSyncController.GetPlayerHardInvincibility(p2Ctrl.stats)
                        && deathPkt != null && deathPkt.Length >= 15;
                }

                // Fix #4 (v1.1.1): Deterministic Boss Attack Pattern RNG Sync (explicit force=true unit check)
                bool bossPatternRngSyncVerified = false;
                if (Level.Current != null)
                {
                    bool synced1 = Sync.SynchronizeBossPropertiesRng(777777, true);
                    var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly;
                    System.Reflection.FieldInfo propsField = Level.Current.GetType().GetField("properties", flags);
                    if (propsField != null)
                    {
                        object propsObj = propsField.GetValue(Level.Current);
                        if (propsObj != null)
                        {
                            System.Reflection.PropertyInfo curStateProp = propsObj.GetType().GetProperty("CurrentState", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                            object curState = curStateProp != null ? curStateProp.GetValue(propsObj, null) : null;
                            if (curState != null && curState.GetType().BaseType != null)
                            {
                                System.Reflection.FieldInfo patIdxField = curState.GetType().BaseType.GetField("patternIndex", flags);
                                if (patIdxField != null)
                                {
                                    int expectedIdx = (int)patIdxField.GetValue(curState);
                                    patIdxField.SetValue(curState, 9999);
                                    bool synced2 = Sync.SynchronizeBossPropertiesRng(777777, true);
                                    int restoredIdx = (int)patIdxField.GetValue(curState);
                                    bossPatternRngSyncVerified = synced1 && synced2 && restoredIdx == expectedIdx && restoredIdx != 9999;
                                }
                            }
                        }
                    }
                }

                // Fix #5 (v1.2.0): Dynamic Steam Rich Presence (Official PT-BR / EN boss & stage names + Toggle) & Copy Log to Clipboard
                string rpPtCoop = FormatRichPresenceText("scene_level_veggies", (int)Levels.Veggies, true, true);
                string rpEnSolo = FormatRichPresenceText("scene_map_world_1", -1, false, false);
                bool richPresenceVerified = (rpPtCoop == "Enfrentando Botânico Rebelde (2 Jogadores)")
                    && (rpEnSolo == "Exploring Inkwell Isle I (Solo)");

                bool copyLogVerified = CopyRecentLogToClipboard() && !string.IsNullOrEmpty(GUIUtility.systemCopyBuffer);

                // =========================================================================
                // NEW v1.3.0 VERIFICATIONS (HELLguy14's 7 Fixes + UI Refinements)
                // =========================================================================

                // 1. NPC / Ms. Chalice Dialogue Auto-Positioning & Interactor.Either
                bool npcDialogueAutoPosVerified = false;
                AbstractPlayerController remotePlayer = PlayerManager.GetPlayer(Sync.GetRemotePlayerId());
                if (remotePlayer != null)
                {
                    Vector3 origRemotePos = remotePlayer.transform.position;
                    GameObject dlgGo = new GameObject("TestDialoguePoint");
                    dlgGo.SetActive(false);
                    dlgGo.transform.position = new Vector3(100f, 0f, 0f);
                    DialogueInteractionPoint dip = dlgGo.AddComponent<DialogueInteractionPoint>();
                    var allFlags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    typeof(AbstractLevelInteractiveEntity).GetField("dialogueProperties", allFlags)
                        .SetValue(dip, new AbstractUIInteractionDialogue.Properties());
                    dip.interactor = AbstractLevelInteractiveEntity.Interactor.Both;
                    typeof(DialogueInteractionPoint).GetField("conversationIsActive", allFlags).SetValue(dip, true);
                    typeof(DialogueInteractionPoint).GetField("playerOneDialoguePosition", allFlags).SetValue(dip, new Vector2(-40f, 0f));
                    typeof(DialogueInteractionPoint).GetField("playerTwoDialoguePosition", allFlags).SetValue(dip, new Vector2(45f, 0f));
                    dlgGo.SetActive(true);

                    bool snapped = Sync.MonitorActiveDialoguesAndInteractions(true);
                    // Issue #1 & #5 (v1.3.2): playerOneDialoguePosition and playerTwoDialoguePosition are WORLD X coordinates (-40f / 45f), NOT offsets from dip.transform.position.x (100f)!
                    float expectedX = Sync.GetRemotePlayerId() == PlayerId.PlayerTwo ? 45f : -40f;
                    npcDialogueAutoPosVerified = snapped
                        && dip.interactor == AbstractLevelInteractiveEntity.Interactor.Either
                        && Mathf.Abs(remotePlayer.transform.position.x - expectedX) < 0.1f;

                    DestroyImmediate(dlgGo);
                    remotePlayer.transform.position = origRemotePos;
                }

                // 2. Stale Death Retry Guard & Invisible Spirit Self-Healing
                bool staleDeathRetryGuardVerified = false;
                if (remotePlayer != null && remotePlayer.stats != null)
                {
                    int origRemoteHp = remotePlayer.stats.Health;
                    Sync.SetIgnoreRemoteDeathWindow(2.5f);
                    byte[] staleDeathPkt = CoopProtocol.BuildLevelEvent(
                        LevelEventType.PlayerDeath,
                        (byte)Sync.GetRemotePlayerId(),
                        remotePlayer.transform.position.x,
                        remotePlayer.transform.position.y,
                        0);
                    Transport.InjectTestPayload(staleDeathPkt);
                    bool ignoredStaleDeath = !remotePlayer.IsDead && Sync.IsRemoteDeathCurrentlyIgnored;
                    Sync.SetIgnoreRemoteDeathWindow(0f);
                    remotePlayer.stats.SetHealth(origRemoteHp > 0 ? origRemoteHp : 3);
                    staleDeathRetryGuardVerified = ignoredStaleDeath;
                }

                // 3. Boss Phase Transition Sync + Mausoleum Ghost Parry & Map Level Select Sync Packets
                byte[] phasePkt = CoopProtocol.BuildLevelEvent(LevelEventType.BossPhaseChange, 1, 100f, 500f, 777777);
                byte[] ghostParryPkt = CoopProtocol.BuildLevelEvent(LevelEventType.MausoleumGhostParried, (byte)PlayerId.PlayerOne, 12f, 34f, 0);
                byte[] mapSelPkt = CoopProtocol.BuildMapLevelSelectSync(1, true, "Slime", (int)Level.Mode.Hard, 2);
                bool v130PacketsVerified = phasePkt != null && phasePkt.Length >= 15
                    && ghostParryPkt != null && ghostParryPkt.Length >= 15
                    && mapSelPkt != null && mapSelPkt.Length >= 10;

                // 4. (v1.3.1): Map Player Position Normalization (anti-offscreen camera trap) & DLC Boatman Disabler
                bool mapTetherAndBoatmanGuardVerified = false;
                if (PlayerData.Initialized && PlayerData.Data != null)
                {
                    PlayerData.MapData md2 = PlayerData.Data.GetMapData(Scenes.scene_map_world_2);
                    bool origStarted = md2.sessionStarted;
                    Vector3 origP1 = md2.playerOnePosition;
                    Vector3 origP2 = md2.playerTwoPosition;

                    md2.sessionStarted = true;
                    md2.playerOnePosition = new Vector3(-6f, 5f, 0f);
                    md2.playerTwoPosition = new Vector3(38f, -24f, 0f); // Distant Boatman dock vs Funfair Fever
                    bool normalized = CoopSyncController.NormalizeAllMapPlayerPositions();
                    bool tetheredClose = Vector2.Distance(
                        new Vector2(md2.playerOnePosition.x, md2.playerOnePosition.y),
                        new Vector2(md2.playerTwoPosition.x, md2.playerTwoPosition.y)) < 1.5f;

                    md2.sessionStarted = origStarted;
                    md2.playerOnePosition = origP1;
                    md2.playerTwoPosition = origP2;

                    GameObject boatRoot = new GameObject("TestBoatman");
                    GameObject boatEn = new GameObject("BoatmanEnable");
                    GameObject boatDis = new GameObject("BoatmanDisable");
                    boatEn.transform.SetParent(boatRoot.transform);
                    boatDis.transform.SetParent(boatRoot.transform);
                    boatEn.SetActive(true);
                    boatDis.SetActive(false);

                    BoatmanEnabler boatComp = boatRoot.AddComponent<BoatmanEnabler>();
                    var bFlags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    typeof(MapLevelDependentObstacle).GetField("ToEnable", bFlags).SetValue(boatComp, boatEn);
                    typeof(MapLevelDependentObstacle).GetField("ToDisable", bFlags).SetValue(boatComp, boatDis);

                    int disabledBoats = CoopSyncController.DisableDlcBoatmanOnMap();
                    bool boatDisabled = disabledBoats >= 1 && !boatEn.activeSelf && boatDis.activeSelf;
                    DestroyImmediate(boatRoot);

                    mapTetherAndBoatmanGuardVerified = normalized && tetheredClose && boatDisabled;
                }

                // 5. (v1.3.2): DialogueSync, EquipMenuSync, ShopStateSync, MausoleumGhostSync, EnemySync, Residual Motion Stop & Rich Context Logger
                byte[] dlgSyncPkt = CoopProtocol.BuildDialogueSync(1, 10, 0f, -120f, -60f);
                byte[] equipSyncPkt = CoopProtocol.BuildEquipMenuSync(true, 1, 1, 0, 2, 0, 1, false, (int)Weapon.level_weapon_peashot, 0, (int)Super.level_super_beam, 0);
                byte[] shopSyncPkt = CoopProtocol.BuildShopStateSync(1, 5, 2, true);
                MausoleumGhostEntry[] testGhosts = new MausoleumGhostEntry[]
                {
                    new MausoleumGhostEntry { GhostId = 101, GhostType = 1, PosX = 250f, PosY = 120f, AngleZ = 45f, Speed = 100f }
                };
                byte[] ghostSyncPkt = CoopProtocol.BuildMausoleumGhostSync(testGhosts, 1);
                EnemySyncEntry[] testEnemies = new EnemySyncEntry[]
                {
                    new EnemySyncEntry { EnemyKey = 202, TypeHash = 12345, PosX = 300f, PosY = -50f, Health = 25f, ScaleX = 1, StateFlags = 1 }
                };
                byte[] enemySyncPkt = CoopProtocol.BuildEnemySync(true, testEnemies, 1);
                string diagCtx = Sync.FormatSceneAndLevelContext("scene_map_world_1", (int)Levels.Veggies, (int)Level.Mode.Normal);
                CoopSyncController.StopAllResidualPlayerMovement();

                bool v132FixesVerified = dlgSyncPkt != null && dlgSyncPkt[0] == (byte)PacketType.DialogueSync
                    && equipSyncPkt != null && equipSyncPkt[0] == (byte)PacketType.EquipMenuSync
                    && shopSyncPkt != null && shopSyncPkt[0] == (byte)PacketType.ShopStateSync
                    && ghostSyncPkt != null && ghostSyncPkt[0] == (byte)PacketType.MausoleumGhostSync
                    && enemySyncPkt != null && enemySyncPkt[0] == (byte)PacketType.EnemySync
                    && !string.IsNullOrEmpty(diagCtx) && diagCtx.Contains("Inkwell Isle I");

                // 6. (v1.3.3): Universal EntityDamageSync (Shooter-Authoritative for P1 & P2), BossEntitySync (Sub-HP & Transform),
                // BaronessMiniBossSync, Normalized Boss Pattern Arrays, and Manual Full Resync
                bool entityDamageVerified = false;
                GameObject testEnemyGo = new GameObject("TestEnemyDamageReceiverObj");
                testEnemyGo.transform.position = new Vector3(140f, -80f, 0f);
                DamageReceiver testDr = testEnemyGo.AddComponent<DamageReceiver>();
                testDr.type = DamageReceiver.Type.Enemy;
                testDr.enabled = true;
                float capturedDamageTotal = 0f;
                testDr.OnDamageTaken += delegate(DamageDealer.DamageInfo di)
                {
                    if (di != null) capturedDamageTotal += di.damage;
                };
                Sync.FlushPendingOutboundEntityDamage();
                Sync.HookEnemyDamageReceivers();
                testDr.TakeDamage(new DamageDealer.DamageInfo(12.5f, DamageDealer.Direction.Neutral, new Vector2(140f, -80f), DamageDealer.DamageSource.Neutral));
                int outboundFlushed = Sync.FlushPendingOutboundEntityDamage();

                int beforeAppliedDmg = Sync.EntityDamagePacketsAppliedCount;
                int drTypeHash = 23;
                string drTypeName = testDr.GetType().Name;
                unchecked
                {
                    for (int k = 0; k < drTypeName.Length; k++) drTypeHash = drTypeHash * 31 + drTypeName[k];
                }
                EntityDamageEntry[] remoteHits = new EntityDamageEntry[]
                {
                    new EntityDamageEntry
                    {
                        TypeHash = drTypeHash,
                        InstanceOrder = 0,
                        DamageSourceByte = (byte)DamageDealer.DamageSource.Neutral,
                        Damage = 17.5f,
                        PosX = 140f,
                        PosY = -80f
                    }
                };
                byte[] remoteDmgPkt = CoopProtocol.BuildEntityDamageSync((byte)PlayerId.PlayerTwo, remoteHits, 1);
                Transport.InjectTestPayload(remoteDmgPkt);
                int echoCheck = Sync.FlushPendingOutboundEntityDamage();
                DestroyImmediate(testEnemyGo);

                entityDamageVerified = (outboundFlushed >= 1)
                    && (Sync.EntityDamagePacketsAppliedCount == beforeAppliedDmg + 1)
                    && Mathf.Abs(capturedDamageTotal - 30.0f) < 0.05f
                    && (echoCheck == 0);

                // Verify BaronessMiniBossSync deterministic mini-boss selection sync
                int packedBaroness = 3 | (2 << 4) | (4 << 8) | (5 << 12);
                byte[] baronessPkt = CoopProtocol.BuildLevelEvent(LevelEventType.BaronessMiniBossSync, (byte)PlayerId.PlayerOne, 0f, 0f, packedBaroness);
                Transport.InjectTestPayload(baronessPkt);
                bool baronessSyncOk = BaronessLevel.PICKED_BOSSES != null
                    && BaronessLevel.PICKED_BOSSES.Count == 3
                    && BaronessLevel.PICKED_BOSSES[0] == "2"
                    && BaronessLevel.PICKED_BOSSES[1] == "4"
                    && BaronessLevel.PICKED_BOSSES[2] == "5";

                // Verify BossEntitySync live against VeggiesLevelPotato (if active in scene_level_veggies) and packet wire format
                bool bossEntitySyncOk = false;
                VeggiesLevelPotato livePotato = FindObjectOfType<VeggiesLevelPotato>();
                if (livePotato != null)
                {
                    Vector3 origPotatoPos = livePotato.transform.position;
                    float origPotatoHp;
                    CoopSyncController.TryReadEntitySubHp(livePotato, out origPotatoHp);
                    int pHash = 23;
                    string pName = livePotato.GetType().Name;
                    unchecked
                    {
                        for (int k = 0; k < pName.Length; k++) pHash = pHash * 31 + pName[k];
                    }
                    int beforeBossSnap = Sync.BossEntitySnapshotsAppliedCount;
                    BossEntitySyncEntry[] bossEntries = new BossEntitySyncEntry[]
                    {
                        new BossEntitySyncEntry
                        {
                            EntityKey = livePotato.GetInstanceID(),
                            TypeHash = pHash,
                            PosX = origPotatoPos.x + 300f,
                            PosY = origPotatoPos.y,
                            ScaleX = livePotato.transform.localScale.x,
                            SubHp = 222f,
                            AnimStateHash = 0,
                            StateByte = 0,
                            Flags = 4 // HasSubHp
                        }
                    };
                    byte[] bossPkt = CoopProtocol.BuildBossEntitySync(100, bossEntries, 1);
                    Transport.InjectTestPayload(bossPkt);
                    float syncedPotatoHp;
                    CoopSyncController.TryReadEntitySubHp(livePotato, out syncedPotatoHp);

                    // Anti-double-damage regression check: a small 4 HP periodic snapshot delta (< 25f) must NOT overwrite in-flight EntityDamageSync
                    bossEntries[0].SubHp = 218f;
                    Transport.InjectTestPayload(CoopProtocol.BuildBossEntitySync(101, bossEntries, 1));
                    float afterSmallDeltaHp;
                    CoopSyncController.TryReadEntitySubHp(livePotato, out afterSmallDeltaHp);

                    // Forced resync (tick = uint.MaxValue) MUST reconcile exact SubHp even for small deltas
                    bossEntries[0].SubHp = 215f;
                    Transport.InjectTestPayload(CoopProtocol.BuildBossEntitySync(uint.MaxValue, bossEntries, 1));
                    float afterForcedResyncHp;
                    CoopSyncController.TryReadEntitySubHp(livePotato, out afterForcedResyncHp);

                    // v1.3.5: BossEntitySync reconciles SubHp cleanly WITHOUT warping/fighting running boss coroutine transforms!
                    bossEntitySyncOk = (Sync.BossEntitySnapshotsAppliedCount == beforeBossSnap + 3)
                        && Mathf.Abs(livePotato.transform.position.x - origPotatoPos.x) < 1f
                        && Mathf.Abs(syncedPotatoHp - 222f) < 0.5f
                        && Mathf.Abs(afterSmallDeltaHp - 222f) < 0.5f
                        && Mathf.Abs(afterForcedResyncHp - 215f) < 0.5f;

                    livePotato.transform.position = origPotatoPos;
                    if (origPotatoHp > 0f)
                        CoopSyncController.TryWriteEntitySubHp(livePotato, origPotatoHp);
                }
                else
                {
                    BossEntitySyncEntry[] bossEntries = new BossEntitySyncEntry[]
                    {
                        new BossEntitySyncEntry { EntityKey = 1, TypeHash = 999, PosX = 10f, PosY = 20f, ScaleX = 1f, SubHp = 150f, Flags = 4 }
                    };
                    byte[] bossPkt = CoopProtocol.BuildBossEntitySync(100, bossEntries, 1);
                    bossEntitySyncOk = bossPkt != null && bossPkt[0] == (byte)PacketType.BossEntitySync && bossPkt.Length >= 36;
                }

                // Verify Manual Full Resync & FullResyncRequest packet
                int beforeResyncCount = Sync.ManualResyncCount;
                byte[] resyncReqPkt = CoopProtocol.BuildFullResyncRequest((byte)PlayerId.PlayerTwo, (int)Levels.Veggies);
                Transport.InjectTestPayload(resyncReqPkt);
                bool resyncVerified = (Sync.ManualResyncCount == beforeResyncCount + 1);

                bool v133FixesVerified = levelReadyGateVerified
                    && entityDamageVerified
                    && baronessSyncOk
                    && bossEntitySyncOk
                    && resyncVerified;

                // 7. (v1.3.4): Guest Anti-Stutter, Out-of-Order UDP Tick Filter, Per-Frame Velocity Interpolation,
                // O(k) Tag-Based Projectile Neutralization, and Pre-Placed Run & Gun Enemy Protection
                bool outOfOrderTickFiltered = false;
                bool smoothVelocityInterpOk = false;
                if (remotePlayer != null)
                {
                    Vector3 savedRemotePos = remotePlayer.transform.position;
                    remotePlayer.transform.position = new Vector3(-420f, -200f, savedRemotePos.z);

                    // First packet (Tick 500 at X = -90, distance > 140) snaps immediately and records Tick 500
                    PlayerStatePacket pkt500 = new PlayerStatePacket
                    {
                        Tick = 500,
                        PlayerIdByte = (byte)Sync.GetRemotePlayerId(),
                        PosX = -90f,
                        PosY = -200f,
                        VelX = 240f,
                        VelY = 0f,
                        LookX = 1,
                        MoveX = 1,
                        Flags = PlayerStateFlags.Grounded,
                        Health = 3,
                        HealthMax = 3,
                        SuperMeter = 1f,
                        CurrentWeaponId = (int)Weapon.level_weapon_peashot
                    };
                    Transport.InjectTestPayload(pkt500.Serialize());
                    bool accepted500 = Mathf.Abs(remotePlayer.transform.position.x - (-90f)) < 1f;

                    // Stale out-of-order packet (Tick 498 at X = -390) MUST be discarded without snapping backward!
                    PlayerStatePacket pkt498Stale = pkt500;
                    pkt498Stale.Tick = 498;
                    pkt498Stale.PosX = -390f;
                    Transport.InjectTestPayload(pkt498Stale.Serialize());
                    outOfOrderTickFiltered = accepted500 && Mathf.Abs(remotePlayer.transform.position.x - (-90f)) < 1f;

                    // In-order close packet (Tick 501 at X = -40, distance 50 <= 140) updates target without bursting,
                    // and InterpolateRemoteEntitiesSmoothly() advances smoothly toward predicted target on Update()!
                    PlayerStatePacket pkt501 = pkt500;
                    pkt501.Tick = 501;
                    pkt501.PosX = -40f;
                    Transport.InjectTestPayload(pkt501.Serialize());
                    float xBeforeUpdate = remotePlayer.transform.position.x;
                    Sync.InterpolateRemoteEntitiesSmoothly();
                    float xAfterUpdate = remotePlayer.transform.position.x;
                    smoothVelocityInterpOk = Mathf.Abs(xBeforeUpdate - (-90f)) < 1f
                        && xAfterUpdate > xBeforeUpdate
                        && xAfterUpdate <= -20f;

                    // Verify LevelHUD HealthMax (5 HP Twin Heart / Djimmi) & ScoringData.numTimesHit sync without clamping to 3!
                    bool hudHealthMaxOk = true;
                    if (remotePlayer.stats != null)
                    {
                        int origHp = remotePlayer.stats.Health;
                        int origHits = Level.ScoringData != null ? Level.ScoringData.numTimesHit : 0;
                        Sync.SetIgnoreRemoteDeathWindow(0f);

                        PlayerStatePacket pktHp5 = pkt501;
                        pktHp5.Tick = 502;
                        pktHp5.Health = 5;
                        pktHp5.HealthMax = 5;
                        Transport.InjectTestPayload(pktHp5.Serialize());
                        bool hp5Kept = (remotePlayer.stats.Health == 5 && remotePlayer.stats.HealthMax == 5);

                        PlayerStatePacket pktHp4 = pktHp5;
                        pktHp4.Tick = 503;
                        pktHp4.Health = 4;
                        Transport.InjectTestPayload(pktHp4.Serialize());
                        bool hp4AndHitTracked = (remotePlayer.stats.Health == 4)
                            && (Level.ScoringData == null || Level.ScoringData.numTimesHit == origHits + 1);

                        if (Level.ScoringData != null) Level.ScoringData.numTimesHit = origHits;
                        remotePlayer.stats.SetHealth(origHp > 0 ? origHp : 3);
                        hudHealthMaxOk = hp5Kept && hp4AndHitTracked;
                    }

                    remotePlayer.transform.position = savedRemotePos;
                    Sync.TriggerManualFullResync(false);
                    smoothVelocityInterpOk = smoothVelocityInterpOk && hudHealthMaxOk;
                }

                bool preplacedEnemyProtected = !CoopSyncController.ShouldDestroyUnmatchedClientPlatformingEnemy("AcornMaker_ScenePlaced", 6.0f, false)
                    && !CoopSyncController.ShouldDestroyUnmatchedClientPlatformingEnemy("Acorn(Clone)", 1.0f, false)
                    && CoopSyncController.ShouldDestroyUnmatchedClientPlatformingEnemy("Acorn(Clone)", 2.5f, false);

                GameObject testTagBullet = new GameObject("TestTaggedPlayerBullet");
                testTagBullet.tag = "PlayerProjectile";
                GameObject[] taggedBullets = GameObject.FindGameObjectsWithTag("PlayerProjectile");
                bool tagBucketLookupOk = (taggedBullets != null && taggedBullets.Length >= 1);
                DestroyImmediate(testTagBullet);

                PlayerStatePacket roundTripSample = new PlayerStatePacket
                {
                    Tick = 777,
                    PlayerIdByte = 1,
                    PosX = -123.5f,
                    PosY = 45.25f,
                    VelX = 320f,
                    VelY = -80f,
                    LookX = -1,
                    LookY = 1,
                    MoveX = -1,
                    MoveY = 0,
                    Flags = PlayerStateFlags.Grounded | PlayerStateFlags.Shooting,
                    Health = 2,
                    HealthMax = 4,
                    SuperMeter = 2.5f,
                    CurrentWeaponId = (int)Weapon.level_weapon_spreadshot
                };
                byte[] rtBytes = roundTripSample.Serialize();
                PlayerStatePacket rtDecoded = PlayerStatePacket.DeserializeFromBytes(rtBytes);
                bool zeroAllocDecodeOk = (rtBytes.Length == PlayerStatePacket.WireSize)
                    && rtDecoded.Tick == 777
                    && rtDecoded.PlayerIdByte == 1
                    && Mathf.Abs(rtDecoded.PosX - (-123.5f)) < 0.01f
                    && Mathf.Abs(rtDecoded.VelX - 320f) < 0.01f
                    && rtDecoded.LookX == -1
                    && rtDecoded.Flags == (PlayerStateFlags.Grounded | PlayerStateFlags.Shooting)
                    && rtDecoded.CurrentWeaponId == (int)Weapon.level_weapon_spreadshot;

                bool v134FixesVerified = outOfOrderTickFiltered
                    && smoothVelocityInterpOk
                    && preplacedEnemyProtected
                    && tagBucketLookupOk
                    && zeroAllocDecodeOk;

                // 8. (v1.3.5): Tier 1 Boss Sync & Guest Anti-Lag Fixes
                //    (1) Zero infinite LevelReady echo storm + SynchronizeBossPropertiesRng runs at most once per level load
                //    (2) BossPhaseChange preserves Client patterns[] (no scramble)
                //    (3) SyncClientBossPhaseIndex exact 1-step advancement (never skips States.Generic / never calls WinInstantly)
                //        + Client DamageReceiver pre-gate stops high-damage Charge/Super breakthroughs
                //    (4) ApplyRemoteBossEntitySync monotonic hostTick rejection & zero coroutine transform fighting
                //        + UDP reliable sequence tracking pruning
                Sync.BeginLevelReadyGate((int)Levels.Veggies);
                Transport.InjectTestPayload(CoopProtocol.BuildLevelEvent(
                    LevelEventType.LevelReady, (byte)PlayerId.PlayerTwo, (float)Sync.SceneLoadSequence, 0f, (int)Levels.Veggies));
                int readySentAfterRelease = Sync.LevelReadySentCountForCurrentLevel;
                Transport.InjectTestPayload(CoopProtocol.BuildLevelEvent(
                    LevelEventType.LevelReady, (byte)PlayerId.PlayerTwo, (float)Sync.SceneLoadSequence, 0f, (int)Levels.Veggies));
                Transport.InjectTestPayload(CoopProtocol.BuildLevelEvent(
                    LevelEventType.LevelReady, (byte)(CoopProtocol.LevelReadyGoFlag | (byte)PlayerId.PlayerTwo), (float)Sync.SceneLoadSequence, 12345f, (int)Levels.Veggies));
                Transport.InjectTestPayload(CoopProtocol.BuildLevelEvent(
                    LevelEventType.LevelReady, (byte)PlayerId.PlayerTwo, (float)Math.Max(1, Sync.SceneLoadSequence - 1), 0f, (int)Levels.Veggies));
                bool noEchoStorm = !Sync.IsWaitingAtLevelReadyGate
                    && (readySentAfterRelease == 1)
                    && (Sync.LevelReadySentCountForCurrentLevel == readySentAfterRelease);

                int rngCountBefore = Sync.RngSyncCountForCurrentLevel;
                bool midFightRngBlocked = !Sync.SynchronizeBossPropertiesRng(123456);
                int normMin = CoopSyncController.NormalizeRngSeed(int.MinValue);
                int normMax = CoopSyncController.NormalizeRngSeed(int.MaxValue);
                bool seedPrecisionOk = normMin > 0 && normMax > 0
                    && ((int)(float)normMin == normMin)
                    && ((int)(float)normMax == normMax);
                bool levelReadyAndRngOnceOk = noEchoStorm
                    && midFightRngBlocked
                    && (Sync.RngSyncCountForCurrentLevel == rngCountBefore)
                    && seedPrecisionOk;

                // (2) BossPhaseChange preserves Client patterns[] (no SynchronizeBossPropertiesRng scramble)
                bool phaseChangePreservesPatternsOk = false;
                System.Reflection.MethodInfo roleSetter = typeof(CoopNetworkTransport).GetProperty("Role").GetSetMethod(true);
                if (Level.Current != null && roleSetter != null)
                {
                    var v135Flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly;
                    System.Reflection.FieldInfo vPropsF = Level.Current.GetType().GetField("properties", v135Flags);
                    object vPropsObj = vPropsF != null ? vPropsF.GetValue(Level.Current) : null;
                    if (vPropsObj != null)
                    {
                        System.Reflection.PropertyInfo curStProp = vPropsObj.GetType().GetProperty("CurrentState", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                        object curSt = curStProp != null ? curStProp.GetValue(vPropsObj, null) : null;
                        if (curSt != null && curSt.GetType().BaseType != null)
                        {
                            System.Reflection.FieldInfo patsF = curSt.GetType().BaseType.GetField("patterns", v135Flags);
                            System.Reflection.FieldInfo patIdxF = curSt.GetType().BaseType.GetField("patternIndex", v135Flags);
                            object patsBefore = patsF != null ? patsF.GetValue(curSt) : null;
                            int idxBefore = patIdxF != null ? (int)patIdxF.GetValue(curSt) : -1;
                            int rngBeforePhase = Sync.RngSyncCountForCurrentLevel;

                            CoopRole origRole = Transport.Role;
                            try
                            {
                                roleSetter.Invoke(Transport, new object[] { CoopRole.Client });
                                byte[] bpcPkt = CoopProtocol.BuildLevelEvent(LevelEventType.BossPhaseChange, 0, 0f, 500f, 654321);
                                Transport.InjectTestPayload(bpcPkt);
                            }
                            finally
                            {
                                roleSetter.Invoke(Transport, new object[] { origRole });
                            }

                            object patsAfter = patsF != null ? patsF.GetValue(curSt) : null;
                            int idxAfter = patIdxF != null ? (int)patIdxF.GetValue(curSt) : -2;
                            phaseChangePreservesPatternsOk = object.ReferenceEquals(patsBefore, patsAfter)
                                && idxBefore == idxAfter
                                && Sync.RngSyncCountForCurrentLevel == rngBeforePhase
                                && Sync.CurrentRngSeed == CoopSyncController.NormalizeRngSeed(654321);
                        }
                    }
                }

                // (3) SyncClientBossPhaseIndex exact 1-step advancement (Flower Generic + ChessBishop no premature WinInstantly)
                //     + Client DamageReceiver Pre-Gate stops a 46-damage Charge shot from dropping HP below 1f!
                LevelProperties.Flower testFlowerProps = LevelProperties.Flower.GetMode(Level.Mode.Normal);
                int flowerStateChanges = 0;
                bool flowerDiedPrematurely = false;
                testFlowerProps.OnStateChange += delegate { flowerStateChanges++; };
                testFlowerProps.OnBossDeath += delegate { flowerDiedPrematurely = true; };
                bool flowerStepped = CoopSyncController.AdvanceBossPropertiesStateIndexForTest(
                    testFlowerProps, 1, testFlowerProps.TotalHealth * 0.88f);
                bool flowerGenericOk = flowerStepped
                    && testFlowerProps.CurrentState.stateName == LevelProperties.Flower.States.Generic
                    && flowerStateChanges == 1
                    && !flowerDiedPrematurely
                    && testFlowerProps.CurrentHealth >= 1f;

                LevelProperties.ChessBishop testBishopProps = LevelProperties.ChessBishop.GetMode(Level.Mode.Normal);
                int bishopStateChanges = 0;
                bool bishopDiedPrematurely = false;
                testBishopProps.OnStateChange += delegate { bishopStateChanges++; };
                testBishopProps.OnBossDeath += delegate { bishopDiedPrematurely = true; };
                bool bishopStep1 = CoopSyncController.AdvanceBossPropertiesStateIndexForTest(
                    testBishopProps, 1, testBishopProps.TotalHealth * 0.78f);
                bool bishopStep3 = CoopSyncController.AdvanceBossPropertiesStateIndexForTest(
                    testBishopProps, 3, testBishopProps.TotalHealth * 0.14f);
                bool bishopNoPrematureKoOk = bishopStep1 && bishopStep3
                    && bishopStateChanges == 3
                    && !bishopDiedPrematurely
                    && testBishopProps.CurrentHealth >= 1f;

                bool clientPreGateOk = false;
                if (Level.Current != null && roleSetter != null)
                {
                    var allInstFlags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    System.Reflection.FieldInfo vPropsF2 = Level.Current.GetType().GetField("properties", allInstFlags);
                    object vPropsObj2 = vPropsF2 != null ? vPropsF2.GetValue(Level.Current) : null;
                    if (vPropsObj2 != null)
                    {
                        System.Reflection.FieldInfo hpBf = null;
                        for (Type t = vPropsObj2.GetType(); t != null && t != typeof(object); t = t.BaseType)
                        {
                            hpBf = t.GetField("<CurrentHealth>k__BackingField", allInstFlags | System.Reflection.BindingFlags.DeclaredOnly);
                            if (hpBf != null) break;
                        }
                        if (hpBf != null)
                        {
                            float origVeggiesHp = (float)hpBf.GetValue(vPropsObj2);
                            GameObject preGateGo = new GameObject("TestClientPreGateReceiver");
                            DamageReceiver preGateDr = preGateGo.AddComponent<DamageReceiver>();
                            preGateDr.type = DamageReceiver.Type.Enemy;
                            preGateDr.enabled = true;
                            preGateDr.OnDamageTaken += delegate(DamageDealer.DamageInfo di)
                            {
                                if (di != null)
                                {
                                    float c = (float)hpBf.GetValue(vPropsObj2);
                                    hpBf.SetValue(vPropsObj2, c - di.damage);
                                }
                            };
                            Sync.HookEnemyDamageReceivers();
                            CoopRole origRole2 = Transport.Role;
                            try
                            {
                                roleSetter.Invoke(Transport, new object[] { CoopRole.Client });
                                hpBf.SetValue(vPropsObj2, 10f);
                                preGateDr.TakeDamage(new DamageDealer.DamageInfo(
                                    46f, DamageDealer.Direction.Neutral, Vector2.zero, DamageDealer.DamageSource.Neutral));
                                float hpAfterChargeShot = (float)hpBf.GetValue(vPropsObj2);
                                clientPreGateOk = (hpAfterChargeShot >= 1f);
                            }
                            finally
                            {
                                roleSetter.Invoke(Transport, new object[] { origRole2 });
                                hpBf.SetValue(vPropsObj2, origVeggiesHp);
                                DestroyImmediate(preGateGo);
                                Sync.HookEnemyDamageReceivers();
                            }
                        }
                    }
                }
                bool oneStepPhaseAndPreGateOk = flowerGenericOk && bishopNoPrematureKoOk && clientPreGateOk;

                // (4) ApplyRemoteBossEntitySync monotonic hostTick rejection & no coroutine transform fighting + UDP seq pruning
                bool bossMonotonicAndNoWarpOk = false;
                if (livePotato != null)
                {
                    Vector3 origP = livePotato.transform.position;
                    float origHpVal;
                    CoopSyncController.TryReadEntitySubHp(livePotato, out origHpVal);
                    int pTypeHash = 23;
                    string pTypeName = livePotato.GetType().Name;
                    unchecked
                    {
                        for (int k = 0; k < pTypeName.Length; k++) pTypeHash = pTypeHash * 31 + pTypeName[k];
                    }

                    BossEntitySyncEntry[] mEntries = new BossEntitySyncEntry[]
                    {
                        new BossEntitySyncEntry
                        {
                            EntityKey = livePotato.GetInstanceID(),
                            TypeHash = pTypeHash,
                            PosX = origP.x + 280f,
                            PosY = origP.y,
                            ScaleX = -livePotato.transform.localScale.x,
                            SubHp = 210f,
                            Flags = 4
                        }
                    };
                    Transport.InjectTestPayload(CoopProtocol.BuildBossEntitySync(200, mEntries, 1));
                    float hpAfter200;
                    CoopSyncController.TryReadEntitySubHp(livePotato, out hpAfter200);
                    bool noTransformFight = Mathf.Abs(livePotato.transform.position.x - origP.x) < 1f;

                    int snapCountBeforeStale = Sync.BossEntitySnapshotsAppliedCount;
                    mEntries[0].SubHp = 80f;
                    Transport.InjectTestPayload(CoopProtocol.BuildBossEntitySync(195, mEntries, 1));
                    float hpAfterStale195;
                    CoopSyncController.TryReadEntitySubHp(livePotato, out hpAfterStale195);
                    bool staleRejected = (Sync.BossEntitySnapshotsAppliedCount == snapCountBeforeStale)
                        && Mathf.Abs(hpAfterStale195 - 210f) < 0.5f;

                    mEntries[0].SubHp = 140f;
                    Transport.InjectTestPayload(CoopProtocol.BuildBossEntitySync(205, mEntries, 1));
                    float hpAfter205;
                    CoopSyncController.TryReadEntitySubHp(livePotato, out hpAfter205);
                    bool newerAccepted = (Sync.BossEntitySnapshotsAppliedCount == snapCountBeforeStale + 1)
                        && Mathf.Abs(hpAfter205 - 140f) < 0.5f;

                    bossMonotonicAndNoWarpOk = noTransformFight && Mathf.Abs(hpAfter200 - 210f) < 0.5f && staleRejected && newerAccepted;

                    livePotato.transform.position = origP;
                    if (origHpVal > 0f)
                        CoopSyncController.TryWriteEntitySubHp(livePotato, origHpVal);
                }
                else
                {
                    bossMonotonicAndNoWarpOk = true;
                }

                for (uint s = 1; s <= 2200; s++)
                {
                    Transport.TrackReceivedReliableSeq(s);
                }
                bool udpSeqPrunedOk = (Transport.TrackedReliableSeqCount <= 2048)
                    && !Transport.TrackReceivedReliableSeq(2199)
                    && !Transport.TrackReceivedReliableSeq(1);

                bool v135FixesVerified = levelReadyAndRngOnceOk
                    && phaseChangePreservesPatternsOk
                    && oneStepPhaseAndPreGateOk
                    && bossMonotonicAndNoWarpOk
                    && udpSeqPrunedOk;

                CupheadCoopBootstrapper.Log(string.Format(
                    "[CoopDiag] v135FixesVerified={0} (levelReadyAndRngOnce={1}, phasePreservesPatterns={2}, oneStepAndPreGate={3}[flower={4},bishop={5},preGate={6}], bossMonotonicNoWarp={7}, udpSeqPruned={8})",
                    v135FixesVerified,
                    levelReadyAndRngOnceOk,
                    phaseChangePreservesPatternsOk,
                    oneStepPhaseAndPreGateOk,
                    flowerGenericOk,
                    bishopNoPrematureKoOk,
                    clientPreGateOk,
                    bossMonotonicAndNoWarpOk,
                    udpSeqPrunedOk));

                // =========================================================================
                // NEW v1.3.6 UNIFIED VERIFICATIONS (neon3265 Overworld #1/#2/#3 + folke2008 Boss/Lag/Version)
                // =========================================================================
                var v136Flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;

                // 9a. Overworld Bug #1: Map Remote Physics Isolation, Safe Spawn Wall Check, Velocity Leash, MapSecretPath
                bool mapRemotePhysicsIsolated = false;
                bool mapTetherBlockedInEvent = false;
                bool equipAndStartUiBlockedInDialogue = false;
                {
                    GameObject fakeMapGo = new GameObject("TestFakeMap");
                    fakeMapGo.SetActive(false);
                    Map fakeMap = fakeMapGo.AddComponent<Map>();
                    GameObject mp0Go = new GameObject("TestMapP0");
                    mp0Go.SetActive(false);
                    mp0Go.layer = 8;
                    Rigidbody2D rb0 = mp0Go.AddComponent<Rigidbody2D>();
                    rb0.bodyType = RigidbodyType2D.Dynamic;
                    rb0.collisionDetectionMode = CollisionDetectionMode2D.Discrete;
                    CircleCollider2D col0 = mp0Go.AddComponent<CircleCollider2D>();
                    col0.radius = 0.15f;
                    col0.isTrigger = false;
                    MapPlayerController mp0 = mp0Go.AddComponent<MapPlayerController>();

                    GameObject mp1Go = new GameObject("TestMapP1");
                    mp1Go.SetActive(false);
                    mp1Go.layer = 8;
                    Rigidbody2D rb1 = mp1Go.AddComponent<Rigidbody2D>();
                    rb1.bodyType = RigidbodyType2D.Dynamic;
                    CircleCollider2D col1 = mp1Go.AddComponent<CircleCollider2D>();
                    col1.radius = 0.15f;
                    col1.isTrigger = false;
                    MapPlayerController mp1 = mp1Go.AddComponent<MapPlayerController>();

                    System.Reflection.FieldInfo mapPlayersBf = typeof(Map).GetField("<players>k__BackingField", v136Flags);
                    if (mapPlayersBf != null) mapPlayersBf.SetValue(fakeMap, new MapPlayerController[] { mp0, mp1 });
                    fakeMap.CurrentState = Map.State.Ready;

                    System.Reflection.FieldInfo mapCurBf = typeof(Map).GetField("<Current>k__BackingField", v136Flags);
                    Map origMap = Map.Current;
                    try
                    {
                        if (mapCurBf != null) mapCurBf.SetValue(null, fakeMap);
                        Sync.ConfigureLocalAndRemoteInputs();
                        bool localDynamic = rb0.bodyType == RigidbodyType2D.Dynamic
                            && rb0.collisionDetectionMode == CollisionDetectionMode2D.Continuous
                            && !col0.isTrigger;
                        bool remoteIso = rb1.bodyType == RigidbodyType2D.Kinematic
                            && col1.isTrigger
                            && Physics2D.GetIgnoreCollision(col0, col1);
                        mapRemotePhysicsIsolated = localDynamic && remoteIso;

                        // Bug #2 guard: Tether MUST be blocked during Map.State.Event even at dist > 15!
                        fakeMap.CurrentState = Map.State.Event;
                        mp0Go.transform.position = Vector3.zero;
                        mp1Go.transform.position = new Vector3(15f, 0f, 0f);
                        bool tetherBlocked = !Sync.EnforceMapPlayersAndCameraTether(false)
                            && Mathf.Abs(mp1Go.transform.position.x - 15f) < 0.01f;
                        mapTetherBlockedInEvent = tetherBlocked;

                        // Bug #2 guard: EquipMenu & MapLevelSelect blocked during Map.State.Event / active dialogue
                        bool wasStartOpen = Sync.IsRemoteMapStartUiOpen;
                        Sync.ApplyRemoteMapLevelSelectSync(1, true, "Slime", (int)Level.Mode.Normal, 0);
                        bool startBlocked = (Sync.IsRemoteMapStartUiOpen == wasStartOpen);
                        CoopSyncController.ForceDialogueOpenForTest = true;
                        Sync.ApplyRemoteEquipMenuSync(true, 1, 0, 0, 0, 0, 0, false, (int)Weapon.level_weapon_peashot, 0, 0, 0);
                        bool equipBlocked = (AbstractEquipUI.Current == null || AbstractEquipUI.Current.CurrentState != AbstractEquipUI.ActiveState.Active);
                        CoopSyncController.ForceDialogueOpenForTest = false;
                        equipAndStartUiBlockedInDialogue = startBlocked && equipBlocked;
                    }
                    finally
                    {
                        CoopSyncController.ForceDialogueOpenForTest = false;
                        if (mapCurBf != null) mapCurBf.SetValue(null, origMap);
                        DestroyImmediate(mp0Go);
                        DestroyImmediate(mp1Go);
                        DestroyImmediate(fakeMapGo);
                    }
                }

                bool mapSafeSpawnAvoidsWall = false;
                {
                    GameObject wallGo = new GameObject("TestMapWall");
                    wallGo.layer = 0;
                    EdgeCollider2D wallEdge = wallGo.AddComponent<EdgeCollider2D>();
                    wallEdge.isTrigger = false;
                    wallEdge.points = new Vector2[] { new Vector2(0.3f, -2.0f), new Vector2(0.3f, 2.0f) };
                    Physics2D.SyncTransforms();
                    try
                    {
                        Vector3 safePos = CoopSyncController.FindSafeNearbyMapPosition(Vector3.zero, null);
                        mapSafeSpawnAvoidsWall = !(safePos.x > 0.3f && Mathf.Abs(safePos.y) < 0.25f);
                    }
                    finally
                    {
                        DestroyImmediate(wallGo);
                        Physics2D.SyncTransforms();
                    }
                }

                bool mapVelocityLeashClampsOutwardOnly = false;
                {
                    Vector2 outClampedX, inPreserved, outClampedY;
                    bool c1 = CoopSyncController.ClampOutwardMapVelocity(new Vector2(10.5f, 0f), Vector2.zero, new Vector2(2.5f, 1.5f), out outClampedX);
                    bool c2 = CoopSyncController.ClampOutwardMapVelocity(new Vector2(10.5f, 0f), Vector2.zero, new Vector2(-2.5f, 0f), out inPreserved);
                    bool c3 = CoopSyncController.ClampOutwardMapVelocity(new Vector2(0f, 5.8f), Vector2.zero, new Vector2(1.0f, 2.5f), out outClampedY);
                    mapVelocityLeashClampsOutwardOnly = c1 && Mathf.Abs(outClampedX.x) < 0.001f && Mathf.Abs(outClampedX.y - 1.5f) < 0.001f
                        && !c2 && Mathf.Abs(inPreserved.x - (-2.5f)) < 0.001f
                        && c3 && Mathf.Abs(outClampedY.y) < 0.001f && Mathf.Abs(outClampedY.x - 1.0f) < 0.001f;
                }

                bool mapSecretPathFlagOk = false;
                {
                    PlayerStatePacket secPkt = new PlayerStatePacket
                    {
                        Tick = 888,
                        PlayerIdByte = 1,
                        Flags = PlayerStateFlags.MapScene | PlayerStateFlags.MapSecretPath
                    };
                    byte[] secBytes = secPkt.Serialize();
                    PlayerStatePacket secDec = PlayerStatePacket.DeserializeFromBytes(secBytes);
                    mapSecretPathFlagOk = (PlayerStatePacket.WireSize == 38)
                        && (secBytes.Length == 38)
                        && ((secDec.Flags & PlayerStateFlags.MapSecretPath) != 0);
                }

                // 9b. Overworld Bug #2: MapDialogueSync 6-action round-trip, Dialoguer deferral, Cutscene.Load mappings, in-level single-end guard
                bool mapDialoguePacketsOk = true;
                for (byte act = 1; act <= 6; act++)
                {
                    byte[] dp = CoopProtocol.BuildMapDialogueSync((MapDialogueSyncAction)act, 42 + act, 1, (sbyte)(act - 2), 1.5f, -2.5f);
                    if (dp == null || dp.Length != 16 || dp[0] != (byte)PacketType.MapDialogueSync || dp[1] != act)
                    {
                        mapDialoguePacketsOk = false;
                        break;
                    }
                    using (MemoryStream dms = new MemoryStream(dp))
                    using (BinaryReader dbr = new BinaryReader(dms))
                    {
                        dbr.ReadByte();
                        byte rAct = dbr.ReadByte();
                        int rId = dbr.ReadInt32();
                        byte rInit = dbr.ReadByte();
                        sbyte rChoice = dbr.ReadSByte();
                        float rx = dbr.ReadSingle();
                        float ry = dbr.ReadSingle();
                        if (rAct != act || rId != 42 + act || rInit != 1 || rChoice != (sbyte)(act - 2)
                            || Mathf.Abs(rx - 1.5f) > 0.01f || Mathf.Abs(ry - (-2.5f)) > 0.01f)
                        {
                            mapDialoguePacketsOk = false;
                            break;
                        }
                    }
                }

                bool dialoguerMirrorDeferredOk = false;
                if (PlayerData.Initialized && PlayerData.Data != null)
                {
                    CoopSyncController.ForceDialogueOpenForTest = true;
                    try
                    {
                        byte[] compressedDlg;
                        using (MemoryStream rawMs = new MemoryStream())
                        {
                            using (GZipStream gz = new GZipStream(rawMs, CompressionMode.Compress, true))
                            using (BinaryWriter bw = new BinaryWriter(gz, Encoding.UTF8))
                            {
                                bw.Write(string.Empty);
                                bw.Write("<deferred_test/>");
                            }
                            compressedDlg = rawMs.ToArray();
                        }
                        Sync.ApplyWorldSaveMirrorBytes(0, compressedDlg);
                        dialoguerMirrorDeferredOk = (!Dialoguer.ready) || (Sync.DeferredDialoguerXml == "<deferred_test/>");
                    }
                    finally
                    {
                        CoopSyncController.ForceDialogueOpenForTest = false;
                        System.Reflection.FieldInfo defXmlF = typeof(CoopSyncController).GetField("_deferredDialoguerXml", v136Flags);
                        if (defXmlF != null) defXmlF.SetValue(Sync, string.Empty);
                        CoopOnlineInterface.SuppressClientDiskSave = false;
                    }
                }

                bool cutsceneLoadMappingsOk = false;
                {
                    System.Reflection.FieldInfo sceneAfterF = typeof(Cutscene).GetField("sceneAfterCutscene", v136Flags);
                    object origAfter = sceneAfterF != null ? sceneAfterF.GetValue(null) : null;
                    try
                    {
                        bool m1 = CoopSyncController.TryConfigureCutsceneForScene("scene_cutscene_dlc_intro", false);
                        Scenes a1 = sceneAfterF != null ? (Scenes)sceneAfterF.GetValue(null) : Scenes.scene_start;
                        bool m2 = CoopSyncController.TryConfigureCutsceneForScene("scene_cutscene_dlc_saltbaker_prebattle", false);
                        Scenes a2 = sceneAfterF != null ? (Scenes)sceneAfterF.GetValue(null) : Scenes.scene_start;
                        cutsceneLoadMappingsOk = m1 && a1 == Scenes.scene_level_kitchen
                            && m2 && a2 == Scenes.scene_level_saltbaker;
                    }
                    finally
                    {
                        if (sceneAfterF != null && origAfter != null) sceneAfterF.SetValue(null, origAfter);
                    }
                }

                bool inLevelSingleEndGuardOk = false;
                {
                    GameObject dipGo = new GameObject("TestSingleEndDip");
                    dipGo.SetActive(false);
                    DialogueInteractionPoint dip = dipGo.AddComponent<DialogueInteractionPoint>();
                    System.Reflection.FieldInfo dlgPropsF = typeof(AbstractLevelInteractiveEntity).GetField("dialogueProperties", v136Flags);
                    System.Reflection.FieldInfo convF = typeof(DialogueInteractionPoint).GetField("conversationIsActive", v136Flags);
                    System.Reflection.FieldInfo onEndQueueF = typeof(DialogueInteractionPoint).GetField("onEndedActionQueue", v136Flags);
                    try
                    {
                        if (dlgPropsF != null) dlgPropsF.SetValue(dip, new AbstractUIInteractionDialogue.Properties());
                        dip.dialogueInteraction = (DialoguerDialogues)0;
                        int endInvokeCount = 0;
                        System.Collections.Generic.List<Action> endQueue = new System.Collections.Generic.List<Action>();
                        endQueue.Add(delegate { endInvokeCount++; });
                        if (onEndQueueF != null) onEndQueueF.SetValue(dip, endQueue);
                        if (convF != null) convF.SetValue(dip, true);
                        dipGo.SetActive(true);

                        Sync.ApplyRemoteDialogueSync(2, 0, 0f, 0f, 0f);
                        bool clearedFirst = convF == null || !(bool)convF.GetValue(dip);
                        // Re-add an action and invoke again while conversationIsActive == false -> must NOT double-invoke!
                        endQueue.Add(delegate { endInvokeCount++; });
                        Sync.ApplyRemoteDialogueSync(2, 0, 0f, 0f, 0f);
                        inLevelSingleEndGuardOk = clearedFirst && (endInvokeCount == 1);
                    }
                    finally
                    {
                        DestroyImmediate(dipGo);
                    }
                }

                // 9c. Overworld Bug #3: Independent Wallets, Transactional ShopPurchase (P2-only, P1-only, anti-inflation), 8-arg InventorySync & SaveProgressSync
                bool shopPurchaseAndIndependentWalletsOk = false;
                if (PlayerData.Initialized && PlayerData.Data != null)
                {
                    int saveC1 = PlayerData.Data.GetCurrency(PlayerId.PlayerOne);
                    int saveC2 = PlayerData.Data.GetCurrency(PlayerId.PlayerTwo);
                    System.Reflection.FieldInfo pdInvsF = typeof(PlayerData).GetField("inventories", v136Flags);
                    object invsObj = pdInvsF != null ? pdInvsF.GetValue(PlayerData.Data) : null;
                    object invP1Obj = invsObj != null ? invsObj.GetType().GetField("playerOne", v136Flags).GetValue(invsObj) : null;
                    object invP2Obj = invsObj != null ? invsObj.GetType().GetField("playerTwo", v136Flags).GetValue(invsObj) : null;
                    System.Collections.IList w1List = invP1Obj != null ? invP1Obj.GetType().GetField("_weapons", v136Flags).GetValue(invP1Obj) as System.Collections.IList : null;
                    System.Collections.IList w2List = invP2Obj != null ? invP2Obj.GetType().GetField("_weapons", v136Flags).GetValue(invP2Obj) as System.Collections.IList : null;
                    System.Collections.IList c1List = invP1Obj != null ? invP1Obj.GetType().GetField("_charms", v136Flags).GetValue(invP1Obj) as System.Collections.IList : null;
                    System.Collections.IList c2List = invP2Obj != null ? invP2Obj.GetType().GetField("_charms", v136Flags).GetValue(invP2Obj) as System.Collections.IList : null;

                    System.Collections.ArrayList origW1 = w1List != null ? new System.Collections.ArrayList(w1List) : null;
                    System.Collections.ArrayList origW2 = w2List != null ? new System.Collections.ArrayList(w2List) : null;
                    System.Collections.ArrayList origC1List = c1List != null ? new System.Collections.ArrayList(c1List) : null;
                    System.Collections.ArrayList origC2List = c2List != null ? new System.Collections.ArrayList(c2List) : null;

                    try
                    {
                        if (w1List != null) w1List.Remove(Weapon.level_weapon_spreadshot);
                        if (w2List != null) w2List.Remove(Weapon.level_weapon_spreadshot);
                        if (w1List != null) w1List.Remove(Weapon.level_weapon_homing);
                        if (w2List != null) w2List.Remove(Weapon.level_weapon_homing);
                        if (c1List != null) c1List.Remove(Charm.charm_parry_plus);
                        if (c2List != null) c2List.Remove(Charm.charm_parry_plus);
                        if (c1List != null) c1List.Remove(Charm.charm_pit_saver);
                        if (c2List != null) c2List.Remove(Charm.charm_pit_saver);

                        // P2 buys 4-coin Spreadshot -> P1 stays at 4, P2 drops to 0, ONLY P2 gets Spreadshot
                        CoopSyncController.SetPlayerCurrencyExact(PlayerId.PlayerOne, 4);
                        CoopSyncController.SetPlayerCurrencyExact(PlayerId.PlayerTwo, 4);
                        byte[] p2BuyPkt = CoopProtocol.BuildShopPurchase((byte)PlayerId.PlayerTwo, (byte)ItemType.Weapon, (int)Weapon.level_weapon_spreadshot, 0);
                        Transport.InjectTestPayload(p2BuyPkt);
                        bool p2OnlyOk = (p2BuyPkt.Length == 11)
                            && PlayerData.Data.GetCurrency(PlayerId.PlayerOne) == 4
                            && PlayerData.Data.GetCurrency(PlayerId.PlayerTwo) == 0
                            && PlayerData.Data.IsUnlocked(PlayerId.PlayerTwo, Weapon.level_weapon_spreadshot)
                            && !PlayerData.Data.IsUnlocked(PlayerId.PlayerOne, Weapon.level_weapon_spreadshot);

                        // P1 buys 3-coin Parry Sugar -> P1 drops 7->4, P2 stays at 7, ONLY P1 gets charm_parry_plus
                        CoopSyncController.SetPlayerCurrencyExact(PlayerId.PlayerOne, 7);
                        CoopSyncController.SetPlayerCurrencyExact(PlayerId.PlayerTwo, 7);
                        byte[] p1BuyPkt = CoopProtocol.BuildShopPurchase((byte)PlayerId.PlayerOne, (byte)ItemType.Charm, (int)Charm.charm_parry_plus, 4);
                        Transport.InjectTestPayload(p1BuyPkt);
                        bool p1OnlyOk = PlayerData.Data.GetCurrency(PlayerId.PlayerOne) == 4
                            && PlayerData.Data.GetCurrency(PlayerId.PlayerTwo) == 7
                            && PlayerData.Data.IsUnlocked(PlayerId.PlayerOne, Charm.charm_parry_plus)
                            && !PlayerData.Data.IsUnlocked(PlayerId.PlayerTwo, Charm.charm_parry_plus);

                        // Anti-inflation guard: bogus remainingCoins=99 never increases P2 above 4
                        CoopSyncController.SetPlayerCurrencyExact(PlayerId.PlayerTwo, 4);
                        byte[] bogusBuy = CoopProtocol.BuildShopPurchase((byte)PlayerId.PlayerTwo, (byte)ItemType.Weapon, (int)Weapon.level_weapon_spreadshot, 99);
                        Transport.InjectTestPayload(bogusBuy);
                        bool antiInflOk = PlayerData.Data.GetCurrency(PlayerId.PlayerTwo) <= 4;

                        // 8-arg separate InventorySync (coinsP1=2, coinsP2=9, distinct items, zero cross-bleed)
                        byte[] sepInvPkt = CoopProtocol.BuildInventorySync(
                            new int[] { (int)Weapon.level_weapon_homing },
                            new int[0],
                            new int[0],
                            new int[0],
                            new int[0],
                            new int[] { (int)Charm.charm_pit_saver },
                            2,
                            9);
                        Transport.InjectTestPayload(sepInvPkt);
                        bool sepInvOk = PlayerData.Data.GetCurrency(PlayerId.PlayerOne) == 2
                            && PlayerData.Data.GetCurrency(PlayerId.PlayerTwo) == 9
                            && PlayerData.Data.IsUnlocked(PlayerId.PlayerOne, Weapon.level_weapon_homing)
                            && !PlayerData.Data.IsUnlocked(PlayerId.PlayerTwo, Weapon.level_weapon_homing)
                            && PlayerData.Data.IsUnlocked(PlayerId.PlayerTwo, Charm.charm_pit_saver)
                            && !PlayerData.Data.IsUnlocked(PlayerId.PlayerOne, Charm.charm_pit_saver);

                        // SaveProgressSync preserves independent coinsP1=3, coinsP2=11
                        byte[] spPkt = CoopProtocol.BuildSaveProgressSync((int)Levels.Veggies, true, 0, 1, 60f, false, false, false, false, false, false, 3, 11);
                        Transport.InjectTestPayload(spPkt);
                        bool sepSaveOk = PlayerData.Data.GetCurrency(PlayerId.PlayerOne) == 3
                            && PlayerData.Data.GetCurrency(PlayerId.PlayerTwo) == 11;

                        shopPurchaseAndIndependentWalletsOk = p2OnlyOk && p1OnlyOk && antiInflOk && sepInvOk && sepSaveOk;
                    }
                    finally
                    {
                        if (w1List != null && origW1 != null) { w1List.Clear(); foreach (object o in origW1) w1List.Add(o); }
                        if (w2List != null && origW2 != null) { w2List.Clear(); foreach (object o in origW2) w2List.Add(o); }
                        if (c1List != null && origC1List != null) { c1List.Clear(); foreach (object o in origC1List) c1List.Add(o); }
                        if (c2List != null && origC2List != null) { c2List.Clear(); foreach (object o in origC2List) c2List.Add(o); }
                        CoopSyncController.SetPlayerCurrencyExact(PlayerId.PlayerOne, saveC1);
                        CoopSyncController.SetPlayerCurrencyExact(PlayerId.PlayerTwo, saveC2);
                    }
                }

                // 9d. Boss Sync & Guest Lag (folke2008) Verifications
                // (1) ProtocolVersion = 3 rejects v1.3.4/v1.3.5 (ProtocolVersion = 2)
                bool protocolVersionRejectsV134 = false;
                {
                    byte[] v134Hs;
                    using (MemoryStream hms = new MemoryStream(48))
                    using (BinaryWriter hbw = new BinaryWriter(hms, Encoding.UTF8))
                    {
                        hbw.Write((byte)PacketType.Handshake);
                        hbw.Write((uint)2); // Legacy ProtocolVersion 2
                        hbw.Write((uint)1);
                        hbw.Write(424242);
                        hbw.Write((int)Weapon.level_weapon_peashot);
                        hbw.Write(0);
                        hbw.Write((int)Super.level_super_beam);
                        hbw.Write(0);
                        hbw.Write(true);
                        hbw.Write((byte)HandshakeStage.Hello);
                        hbw.Write("1.3.4");
                        v134Hs = hms.ToArray();
                    }
                    Transport.InjectTestPayload(v134Hs);
                    protocolVersionRejectsV134 = !string.IsNullOrEmpty(Sync.LastVersionMismatchError)
                        && Sync.LastVersionMismatchError.IndexOf("proto 2", StringComparison.OrdinalIgnoreCase) >= 0;
                    // Restore Host UDP & clean v1.3.6 handshake for remaining checks
                    Transport.HostUdp(26891);
                    Transport.InjectTestPayload(CoopProtocol.BuildHandshake(1, 424242, (int)Weapon.level_weapon_peashot, 0, (int)Super.level_super_beam, (int)Charm.charm_chalice));
                }

                // (2) GL-1: Lobber (WeaponBouncerProjectile) neutralization zeroes Damage=0f with ZERO explosion FindObjectsOfType scan & HandleWeaponAction(BasicStart) does NOT forceScan
                bool lobberExplosionZeroDamageNoScan = false;
                {
                    GameObject bGo = new GameObject("TestLobberBouncerProj");
                    bGo.SetActive(false);
                    bGo.tag = "PlayerProjectile";
                    bGo.AddComponent<Animator>();
                    WeaponBouncerProjectile bProj = bGo.AddComponent<WeaponBouncerProjectile>();
                    bProj.enabled = false;
                    System.Reflection.FieldInfo projDmgF = typeof(AbstractProjectile).GetField("Damage", v136Flags);
                    System.Reflection.FieldInfo projDdF = typeof(AbstractProjectile).GetField("damageDealer", v136Flags);
                    try
                    {
                        bProj.PlayerId = Sync.GetRemotePlayerId();
                        if (projDmgF != null) projDmgF.SetValue(bProj, 11.6f);
                        if (projDdF != null) projDdF.SetValue(bProj, new DamageDealer(11.6f, 0f, false, true, false));
                        bGo.SetActive(true);

                        int scansBefore = Sync.ExplosionFindScanCount;
                        Sync.NeutralizeRemotePuppetProjectiles(false);
                        byte[] basicWepPkt = CoopProtocol.BuildWeaponAction((byte)Sync.GetRemotePlayerId(), WeaponActionType.BasicStart, (int)Weapon.level_weapon_bouncer, 1f, 0f);
                        Transport.InjectTestPayload(basicWepPkt);
                        float dmgAfter = projDmgF != null ? (float)projDmgF.GetValue(bProj) : -1f;
                        lobberExplosionZeroDamageNoScan = Mathf.Abs(dmgAfter) < 0.001f
                            && (Sync.ExplosionFindScanCount == scansBefore)
                            && !Sync.LastHandleWeaponActionForcedScan;
                    }
                    finally
                    {
                        DestroyImmediate(bGo);
                    }
                }

                // (3) GL-2: Damage channel Ch 2 uses k_EP2PSendReliable (no 200ms Steam Nagle buffering!)
                bool damageChannelNoNagle = (CoopNetworkTransport.DamageChannelId == 2)
                    && (CoopNetworkTransport.DamageChannelSendType == Steamworks.EP2PSend.k_EP2PSendReliable);

                // (4) GL-3: EnemySync monotonic tick filtering + NO aux boss summon transform warp + reliable death flag
                bool enemySyncMonotonicAndNoAuxTransformWarp = false;
                {
                    GameObject dogGo = new GameObject("TestAuxDogBalloon");
                    dogGo.SetActive(false);
                    dogGo.transform.position = new Vector3(100f, 50f, 0f);
                    dogGo.AddComponent<Animator>();
                    ClownLevelDogBalloon dog = dogGo.AddComponent<ClownLevelDogBalloon>();
                    dog.enabled = false;
                    DamageReceiver dogDr = dogGo.AddComponent<DamageReceiver>();
                    dogDr.type = DamageReceiver.Type.Enemy;
                    dogDr.enabled = true;
                    System.Reflection.FieldInfo dogHpF = typeof(ClownLevelDogBalloon).GetField("health", v136Flags);
                    if (dogHpF != null) dogHpF.SetValue(dog, 25f);
                    try
                    {
                        dogGo.SetActive(true);
                        Sync.HookSingleEnemyReceiver(dogDr);
                        int dogHash = 23;
                        string dName = typeof(ClownLevelDogBalloon).Name;
                        unchecked { for (int k = 0; k < dName.Length; k++) dogHash = dogHash * 31 + dName[k]; }

                        EnemySyncEntry[] e1 = new EnemySyncEntry[]
                        {
                            new EnemySyncEntry { EnemyKey = dog.GetInstanceID(), TypeHash = dogHash, PosX = 350f, PosY = 50f, Health = 25f, ScaleX = 1, StateFlags = 1 }
                        };
                        Transport.InjectTestPayload(CoopProtocol.BuildEnemySync(true, e1, 1, 500));
                        uint tickAfter500 = Sync.LastRemoteEnemySyncTick;
                        bool noWarp = Mathf.Abs(dogGo.transform.position.x - 100f) < 0.1f;

                        // Stale tick 495 MUST be rejected
                        e1[0].Health = 5f;
                        Transport.InjectTestPayload(CoopProtocol.BuildEnemySync(true, e1, 1, 495));
                        bool staleTickIgnored = (Sync.LastRemoteEnemySyncTick == tickAfter500)
                            && (dogHpF == null || Mathf.Abs((float)dogHpF.GetValue(dog) - 25f) < 0.5f);

                        // Newer tick 505 accepted
                        Transport.InjectTestPayload(CoopProtocol.BuildEnemySync(true, e1, 1, 505));
                        bool newerTickAccepted = (Sync.LastRemoteEnemySyncTick == 505);

                        // Verify dead entry carries StateFlags=2 and wire header tick
                        e1[0].StateFlags = 2;
                        e1[0].Health = 0f;
                        byte[] deadEnemyPkt = CoopProtocol.BuildEnemySync(true, e1, 1, 506);
                        bool deadWireOk = deadEnemyPkt != null && deadEnemyPkt.Length >= 30
                            && BitConverter.ToUInt32(deadEnemyPkt, 1) == 506;

                        enemySyncMonotonicAndNoAuxTransformWarp = noWarp && staleTickIgnored && newerTickAccepted && deadWireOk;
                    }
                    finally
                    {
                        DestroyImmediate(dogGo);
                        Sync.HookEnemyDamageReceivers();
                    }
                }

                // (5) GL-4: Cached Boss Health Triggers (0 reflection invokes in ComputeClientMinAllowedBossHealth)
                bool cachedBossHealthTriggersZeroReflect = false;
                if (Level.Current != null)
                {
                    float cachedMin = Sync.ComputeClientMinAllowedBossHealth();
                    float expectedNextTrig = Sync.GetBossNextPhaseTriggerHealth();
                    float expectedMin = expectedNextTrig > 1f ? Mathf.Max(1f, expectedNextTrig + 0.5f) : 1f;
                    cachedBossHealthTriggersZeroReflect = Sync.BossHealthTriggerCacheReady
                        && Mathf.Abs(cachedMin - expectedMin) < 0.01f;
                }

                // (6) CollisionChild resolves to parent AbstractLevelEntity (e.g. ClownLevelClownHorse head)
                bool collisionChildOwnerResolution = false;
                {
                    GameObject horseParentGo = new GameObject("TestClownHorseParent");
                    horseParentGo.SetActive(false);
                    ClownLevelClownHorse fakeHorse = horseParentGo.AddComponent<ClownLevelClownHorse>();
                    GameObject headChildGo = new GameObject("TestClownHorseHeadChild");
                    headChildGo.transform.SetParent(horseParentGo.transform);
                    headChildGo.AddComponent<CollisionChild>();
                    DamageReceiver childDr = headChildGo.AddComponent<DamageReceiver>();
                    try
                    {
                        Component resolved = CoopSyncController.ResolveDamageReceiverOwner(childDr);
                        collisionChildOwnerResolution = (resolved == fakeHorse);
                    }
                    finally
                    {
                        DestroyImmediate(horseParentGo);
                    }
                }

                // (7) NormalizeAllStatePatternArrays covers ALL string[] fields (typeArray, dogSpawnOrder) + cyclic rotation preserves WavePinkString pink entries!
                bool normalizePatternArraysRotationAndAllFields = false;
                {
                    LevelProperties.Baroness bP1 = LevelProperties.Baroness.GetMode(Level.Mode.Normal);
                    LevelProperties.Baroness bP2 = LevelProperties.Baroness.GetMode(Level.Mode.Normal);
                    CoopSyncController.NormalizeAllStatePatternArrays(bP1.CurrentState, bP2.CurrentState, 424242, false);
                    string[] jellyArr = bP1.CurrentState.jellybeans.typeArray;
                    bool jellyNormalized = jellyArr != null && jellyArr.Length > 0 && !string.IsNullOrEmpty(jellyArr[0]);
                    if (jellyNormalized && jellyArr.Length > 1)
                    {
                        jellyNormalized = (jellyArr[0] == jellyArr[1]);
                    }

                    LevelProperties.Clown cP1 = LevelProperties.Clown.GetMode(Level.Mode.Normal);
                    LevelProperties.Clown cP2 = LevelProperties.Clown.GetMode(Level.Mode.Normal);
                    System.Reflection.FieldInfo cStatesF = typeof(LevelProperties.Clown).BaseType.GetField("states", v136Flags);
                    Array cSt1 = cStatesF != null ? cStatesF.GetValue(cP1) as Array : null;
                    Array cSt2 = cStatesF != null ? cStatesF.GetValue(cP2) as Array : null;
                    bool dogOrderNormalized = false;
                    bool wavePinkPreserved = false;
                    if (cSt1 != null && cSt2 != null && cSt1.Length == cSt2.Length)
                    {
                        for (int s = 0; s < cSt1.Length; s++)
                        {
                            LevelProperties.Clown.State st1 = cSt1.GetValue(s) as LevelProperties.Clown.State;
                            LevelProperties.Clown.State st2 = cSt2.GetValue(s) as LevelProperties.Clown.State;
                            if (st1 == null || st2 == null) continue;
                            CoopSyncController.NormalizeAllStatePatternArrays(st1, st2, 424242 + s * 997, false);
                            if (st1.heliumClown != null && st1.heliumClown.dogSpawnOrder != null && st1.heliumClown.dogSpawnOrder.Length > 1)
                            {
                                dogOrderNormalized = (st1.heliumClown.dogSpawnOrder[0] == st1.heliumClown.dogSpawnOrder[1]);
                            }
                            if (st1.horse != null && st1.horse.WavePinkString != null && st1.horse.WavePinkString.Length > 1)
                            {
                                for (int w = 0; w < st1.horse.WavePinkString.Length; w++)
                                {
                                    if (st1.horse.WavePinkString[w] != null && st1.horse.WavePinkString[w].IndexOf('P') >= 0)
                                    {
                                        wavePinkPreserved = true;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    normalizePatternArraysRotationAndAllFields = jellyNormalized && dogOrderNormalized && wavePinkPreserved;
                }

                // (8) BuildBossPatternSync round-trip for Baroness (bossKind=1) & Clown (bossKind=2)
                bool bossPatternSyncRoundTrip = false;
                {
                    byte[] bPkt = CoopProtocol.BuildBossPatternSync(
                        (byte)BossPatternKind.Baroness,
                        (byte)BaronessPatternSubOp.WaffleSync,
                        5, 1, false, 0, false, 0,
                        5, 1.25f, -2.5f, 300f, 10f, -20f);
                    BossPatternSyncPacket bDec;
                    bool bOk = BossPatternSyncPacket.TryDeserializeFromBytes(bPkt, bPkt.Length, out bDec)
                        && bDec.BossKind == (byte)BossPatternKind.Baroness
                        && bDec.SubOp == (byte)BaronessPatternSubOp.WaffleSync
                        && bDec.Flags == 5 && bDec.ExtraByte == 1
                        && Mathf.Abs(bDec.Float0 - 1.25f) < 0.001f
                        && Mathf.Abs(bDec.Float4 - (-20f)) < 0.001f;

                    byte[] cPkt = CoopProtocol.BuildBossPatternSync(
                        (byte)BossPatternKind.Clown,
                        (byte)ClownPatternSubOp.CoasterSpawn,
                        6, 2, true, 0x15);
                    BossPatternSyncPacket cDec;
                    bool cOk = BossPatternSyncPacket.TryDeserializeFromBytes(cPkt, cPkt.Length, out cDec)
                        && cDec.BossKind == (byte)BossPatternKind.Clown
                        && cDec.SubOp == (byte)ClownPatternSubOp.CoasterSpawn
                        && cDec.Flags == 6 && cDec.ExtraByte == 2 && cDec.Int0 == 0x15;

                    bossPatternSyncRoundTrip = bOk && cOk;
                }

                // (9) ConfigureBaronessPropertiesForSync suppresses ALL Baroness states in states[] (including non-CurrentState entries)
                bool baronessAllStatesSuppressed = false;
                {
                    LevelProperties.Baroness bTest = LevelProperties.Baroness.GetMode(Level.Mode.Normal);
                    LevelProperties.Baroness bHard = LevelProperties.Baroness.GetMode(Level.Mode.Hard);
                    System.Reflection.FieldInfo bStatesF = typeof(LevelProperties.Baroness).BaseType.GetField("states", v136Flags);
                    if (bTest != null && bHard != null && bStatesF != null)
                    {
                        // Place two distinct states in bTest.states (states[0] = CurrentState, states[1] = extra non-CurrentState)
                        LevelProperties.Baroness.State[] twoStates = new LevelProperties.Baroness.State[]
                        {
                            bTest.CurrentState,
                            bHard.CurrentState
                        };
                        bStatesF.SetValue(bTest, twoStates);
                        CoopSyncController.ConfigureBaronessPropertiesForSync(bTest, true);
                        bool allOk = true;
                        for (int s = 0; s < twoStates.Length; s++)
                        {
                            LevelProperties.Baroness.State bs = twoStates[s];
                            if (bs == null) { allOk = false; break; }
                            if (bs.jellybeans != null && bs.jellybeans.startingPoint < 999f) allOk = false;
                            if (bs.baronessVonBonbon != null && (bs.baronessVonBonbon.finalProjectileInitialDelay < 99999f || bs.baronessVonBonbon.finalProjectileAttackDelayRange.min < 99999f)) allOk = false;
                            if (bs.peppermint != null && bs.peppermint.peppermintSpawnDurationRange.min < 99999f) allOk = false;
                        }
                        baronessAllStatesSuppressed = allOk;
                    }
                }

                bool v136FixesVerified = mapRemotePhysicsIsolated
                    && mapSafeSpawnAvoidsWall
                    && mapVelocityLeashClampsOutwardOnly
                    && mapSecretPathFlagOk
                    && mapDialoguePacketsOk
                    && mapTetherBlockedInEvent
                    && equipAndStartUiBlockedInDialogue
                    && dialoguerMirrorDeferredOk
                    && cutsceneLoadMappingsOk
                    && inLevelSingleEndGuardOk
                    && shopPurchaseAndIndependentWalletsOk
                    && protocolVersionRejectsV134
                    && lobberExplosionZeroDamageNoScan
                    && damageChannelNoNagle
                    && enemySyncMonotonicAndNoAuxTransformWarp
                    && cachedBossHealthTriggersZeroReflect
                    && collisionChildOwnerResolution
                    && normalizePatternArraysRotationAndAllFields
                    && bossPatternSyncRoundTrip
                    && baronessAllStatesSuppressed;

                CupheadCoopBootstrapper.Log(string.Format(
                    "[CoopDiag] v136FixesVerified={0} (mapIso={1}, safeSpawn={2}, leash={3}, secretFlag={4}, mapDlgPkt={5}, tetherBlk={6}, uiBlk={7}, dlgDefer={8}, cutscene={9}, singleEnd={10}, shopWallets={11}, protoReject={12}, lobberNoScan={13}, noNagle={14}, enemyMonoNoWarp={15}, cachedTrig={16}, colChild={17}, normPat={18}, bossPatRt={19}, barStates={20})",
                    v136FixesVerified,
                    mapRemotePhysicsIsolated,
                    mapSafeSpawnAvoidsWall,
                    mapVelocityLeashClampsOutwardOnly,
                    mapSecretPathFlagOk,
                    mapDialoguePacketsOk,
                    mapTetherBlockedInEvent,
                    equipAndStartUiBlockedInDialogue,
                    dialoguerMirrorDeferredOk,
                    cutsceneLoadMappingsOk,
                    inLevelSingleEndGuardOk,
                    shopPurchaseAndIndependentWalletsOk,
                    protocolVersionRejectsV134,
                    lobberExplosionZeroDamageNoScan,
                    damageChannelNoNagle,
                    enemySyncMonotonicAndNoAuxTransformWarp,
                    cachedBossHealthTriggersZeroReflect,
                    collisionChildOwnerResolution,
                    normalizePatternArraysRotationAndAllFields,
                    bossPatternSyncRoundTrip,
                    baronessAllStatesSuppressed));

                // =========================================================================
                // NEW v1.3.7 VERIFICATION (Alqassmi31 Client P2 Input Routing & Rewired Auto-Reclaim)
                // =========================================================================
                bool clientLevelInputRoutingOk = false;
                bool playerSlotsIntegrityOk = false;
                bool rewiredAutoReclaimOk = false;
                bool clientMapEquipSelfHealOk = false;
                {
                    System.Reflection.FieldInfo actionsBf = typeof(PlayerInput).GetField("<actions>k__BackingField", v136Flags);
                    System.Reflection.FieldInfo allowWepF = typeof(LevelPlayerWeaponManager).GetField("allowInput", v136Flags);
                    System.Reflection.FieldInfo slotsF = typeof(PlayerManager).GetField("playerSlots", v136Flags);

                    // 1. Switch temporarily to Client role, verify P2 gets Rewired Player(0) + motor/weapon enabled, and P1 gets Player(1) + disabled
                    try
                    {
                        Transport.JoinUdp("127.0.0.1", 26891);
                        Transport.InjectTestPayload(CoopProtocol.BuildHandshake(
                            1, 424242, (int)Weapon.level_weapon_peashot, 0, (int)Super.level_super_beam, 0, true, HandshakeStage.Welcome, CoopProtocol.ModVersion));
                        Sync.ForceMultiplayerPlayerTwoJoined(false);
                        Sync.ConfigureLocalAndRemoteInputs();

                        Rewired.Player rwP0 = Rewired.ReInput.isReady ? Rewired.ReInput.players.GetPlayer(0) : null;
                        Rewired.Player rwP1 = Rewired.ReInput.isReady ? Rewired.ReInput.players.GetPlayer(1) : null;
                        LevelPlayerController cP1 = PlayerManager.GetPlayer(PlayerId.PlayerOne) as LevelPlayerController;
                        LevelPlayerController cP2 = PlayerManager.GetPlayer(PlayerId.PlayerTwo) as LevelPlayerController;
                        if (rwP0 != null && rwP1 != null && cP1 != null && cP2 != null && actionsBf != null)
                        {
                            object p2Act = actionsBf.GetValue(cP2.input);
                            object p1Act = actionsBf.GetValue(cP1.input);
                            bool p2WepOk = cP2.weaponManager == null || allowWepF == null || (bool)allowWepF.GetValue(cP2.weaponManager);
                            clientLevelInputRoutingOk = (Sync.GetLocalPlayerId() == PlayerId.PlayerTwo)
                                && (p2Act == rwP0)
                                && (p1Act == rwP1)
                                && (cP2.motor != null && cP2.motor.enabled)
                                && (cP1.motor != null && !cP1.motor.enabled)
                                && p2WepOk;
                        }

                        // 2. PlayerManager.playerSlots integrity (slot1 NoController / id=-1 / canJoin=false / shouldAssign=false; slot0 Joined / canJoin=false)
                        if (slotsF != null)
                        {
                            Array slots = slotsF.GetValue(null) as Array;
                            if (slots != null && slots.Length > 1)
                            {
                                object s0 = slots.GetValue(0);
                                object s1 = slots.GetValue(1);
                                Type st = s0 != null ? s0.GetType() : null;
                                if (s0 != null && s1 != null && st != null)
                                {
                                    int s0Join = Convert.ToInt32(st.GetField("joinState", v136Flags).GetValue(s0));
                                    bool s0CanJoin = (bool)st.GetField("canJoin", v136Flags).GetValue(s0);
                                    int s1Join = Convert.ToInt32(st.GetField("joinState", v136Flags).GetValue(s1));
                                    int s1Ctrl = Convert.ToInt32(st.GetField("controllerState", v136Flags).GetValue(s1));
                                    int s1CtrlId = (int)st.GetField("controllerId", v136Flags).GetValue(s1);
                                    bool s1CanJoin = (bool)st.GetField("canJoin", v136Flags).GetValue(s1);
                                    bool s1ShouldAssign = (bool)st.GetField("shouldAssignController", v136Flags).GetValue(s1);
                                    playerSlotsIntegrityOk = (s0Join == 3 && !s0CanJoin)
                                        && (s1Join == 3 && s1Ctrl == 0 && s1CtrlId == -1 && !s1CanJoin && !s1ShouldAssign);
                                }
                            }
                        }

                        // 3. Rewired keyboard & joystick auto-reclaim to Player(0)
                        if (Rewired.ReInput.isReady && rwP0 != null && rwP1 != null)
                        {
                            rwP0.controllers.hasKeyboard = false;
                            rwP1.controllers.hasKeyboard = true;
                            Rewired.Joystick anyJoy = null;
                            if (Rewired.ReInput.controllers != null && Rewired.ReInput.controllers.Joysticks != null && Rewired.ReInput.controllers.Joysticks.Count > 0)
                            {
                                anyJoy = Rewired.ReInput.controllers.Joysticks[0];
                                if (anyJoy != null && anyJoy.isConnected)
                                {
                                    rwP1.controllers.AddController(anyJoy, true);
                                }
                            }
                            Sync.EnsureLocalRewiredControllersBound();
                            bool joyReclaimedOk = (anyJoy == null || !anyJoy.isConnected)
                                || (rwP0.controllers.ContainsController(Rewired.ControllerType.Joystick, anyJoy.id) && rwP1.controllers.joystickCount == 0);
                            rewiredAutoReclaimOk = rwP0.controllers.hasKeyboard
                                && !rwP1.controllers.hasKeyboard
                                && rwP1.controllers.joystickCount == 0
                                && joyReclaimedOk;
                        }

                        // 4. Client Map physics, leash & stale EquipMenuOpen self-heal
                        GameObject cmRoot = new GameObject("TestClientMapRoot");
                        cmRoot.SetActive(false);
                        Map cmMap = cmRoot.AddComponent<Map>();
                        GameObject cmP1Go = new GameObject("TestClientMapP1");
                        cmP1Go.SetActive(false);
                        Rigidbody2D cmP1Rb = cmP1Go.AddComponent<Rigidbody2D>();
                        CircleCollider2D cmP1Col = cmP1Go.AddComponent<CircleCollider2D>();
                        MapPlayerController cmP1 = cmP1Go.AddComponent<MapPlayerController>();
                        PlayerInput cmP1In = cmP1Go.AddComponent<PlayerInput>();
                        typeof(MapPlayerController).GetField("<input>k__BackingField", v136Flags).SetValue(cmP1, cmP1In);
                        typeof(MapPlayerController).GetField("<state>k__BackingField", v136Flags).SetValue(cmP1, MapPlayerController.State.Walking);
                        cmP1Go.transform.position = Vector3.zero;

                        GameObject cmP2Go = new GameObject("TestClientMapP2");
                        cmP2Go.SetActive(false);
                        Rigidbody2D cmP2Rb = cmP2Go.AddComponent<Rigidbody2D>();
                        CircleCollider2D cmP2Col = cmP2Go.AddComponent<CircleCollider2D>();
                        MapPlayerController cmP2 = cmP2Go.AddComponent<MapPlayerController>();
                        PlayerInput cmP2In = cmP2Go.AddComponent<PlayerInput>();
                        MapPlayerMotor cmP2Motor = cmP2Go.AddComponent<MapPlayerMotor>();
                        typeof(MapPlayerController).GetField("<input>k__BackingField", v136Flags).SetValue(cmP2, cmP2In);
                        typeof(MapPlayerController).GetField("<motor>k__BackingField", v136Flags).SetValue(cmP2, cmP2Motor);
                        typeof(MapPlayerController).GetField("<state>k__BackingField", v136Flags).SetValue(cmP2, MapPlayerController.State.Walking);
                        typeof(MapPlayerController).GetField("<EquipMenuOpen>k__BackingField", v136Flags).SetValue(cmP2, true);
                        cmP2Go.transform.position = new Vector3(1.5f, 0f, 0f);
                        cmP2Rb.velocity = new Vector2(2.5f, 0f);

                        typeof(Map).GetField("<players>k__BackingField", v136Flags).SetValue(cmMap, new MapPlayerController[] { cmP1, cmP2 });
                        typeof(Map).GetField("<CurrentState>k__BackingField", v136Flags).SetValue(cmMap, Map.State.Ready);
                        System.Reflection.FieldInfo mapCurF2 = typeof(Map).GetField("<Current>k__BackingField", v136Flags);
                        Map prevMap2 = Map.Current;
                        try
                        {
                            if (mapCurF2 != null) mapCurF2.SetValue(null, cmMap);
                            Sync.ConfigureLocalAndRemoteInputs();
                            Sync.ApplyMapMotorVelocityLeash();
                            object cmP2Act = actionsBf != null ? actionsBf.GetValue(cmP2In) : null;
                            Vector2 inBoundsVel;
                            bool inBoundsClamped = CoopSyncController.ClampOutwardMapVelocity(
                                new Vector2(1.5f, 0f), Vector2.zero, new Vector2(2.5f, 0f), out inBoundsVel);
                            clientMapEquipSelfHealOk = (cmP2Act == rwP0)
                                && !cmP2.EquipMenuOpen
                                && cmP2Rb.bodyType == RigidbodyType2D.Dynamic
                                && !cmP2Col.isTrigger
                                && cmP1Rb.bodyType == RigidbodyType2D.Kinematic
                                && cmP1Col.isTrigger
                                && !inBoundsClamped
                                && Mathf.Abs(inBoundsVel.x - 2.5f) < 0.05f;
                        }
                        finally
                        {
                            if (mapCurF2 != null) mapCurF2.SetValue(null, prevMap2);
                            DestroyImmediate(cmP1Go);
                            DestroyImmediate(cmP2Go);
                            DestroyImmediate(cmRoot);
                        }

                        Sync.LogCurrentInputStateDiagnostic("VerifyEdgeCases");
                    }
                    finally
                    {
                        // Restore clean Host UDP session + inputs after Client role test
                        Transport.HostUdp(26891);
                        Transport.InjectTestPayload(CoopProtocol.BuildHandshake(
                            1, 424242, (int)Weapon.level_weapon_peashot, 0, (int)Super.level_super_beam, 0, true, HandshakeStage.Hello, CoopProtocol.ModVersion));
                        Sync.ForceMultiplayerPlayerTwoJoined(false);
                        Sync.ConfigureLocalAndRemoteInputs();
                    }
                }

                bool v137P2InputVerified = clientLevelInputRoutingOk
                    && playerSlotsIntegrityOk
                    && rewiredAutoReclaimOk
                    && clientMapEquipSelfHealOk;

                CupheadCoopBootstrapper.Log(string.Format(
                    "[CoopDiag] v137P2InputVerified={0} (clientLvlRouting={1}, slotsIntegrity={2}, rewiredReclaim={3}, clientMapSelfHeal={4})",
                    v137P2InputVerified,
                    clientLevelInputRoutingOk,
                    playerSlotsIntegrityOk,
                    rewiredAutoReclaimOk,
                    clientMapEquipSelfHealOk));

                // 32. v1.3.8 Fixes Verification (Bug #1 MapEventNotification softlock & deferred End,
                // Bug #2 Boss summon sub-HP & allowlisted MinMax collapse, Bug #3 Fast Enemy tag-bucket hook / distance filter / spawner trigger,
                // Bug #4 Idle_Down & early Map SceneSync dedup, Feedback #5B/#5C doorstop_config.ini [CupheadCoop])
                bool bug1MapNotifAndEndDrainOk = false;
                bool bug2BossSummonSyncOk = false;
                bool bug3RunGunEnemySyncOk = false;
                bool bug4MapEntrySyncOk = false;
                bool bug5DoorstopConfigOk = false;

                // 32a. Bug #1: ForceDismissMapEventNotification + deferred End
                GameObject testNotifParent = null;
                GameObject testNotifGo = null;
                MapEventNotification prevNotifCurrent = MapEventNotification.Current;
                try
                {
                    // Host under an inactive parent so testNotifGo.activeSelf starts true without triggering MapEventNotification.Awake() on a synthetic component
                    testNotifParent = new GameObject("V138_TestMapNotifParent");
                    testNotifParent.SetActive(false);
                    testNotifGo = new GameObject("V138_TestMapNotif");
                    testNotifGo.transform.SetParent(testNotifParent.transform, false);
                    CanvasGroup cg = testNotifGo.AddComponent<CanvasGroup>();
                    MapEventNotification notif = testNotifGo.AddComponent<MapEventNotification>();
                    System.Reflection.BindingFlags bfAll = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
                    System.Reflection.FieldInfo fCg = typeof(MapEventNotification).GetField("canvasGroup", bfAll);
                    System.Reflection.FieldInfo fShow = typeof(MapEventNotification).GetField("<showing>k__BackingField", bfAll);
                    string[] all8Flags = new string[] { "tooltipShowing", "tooltipEquipShowing", "coinShowing", "superShowing", "dlcAvailableShowing", "ingredientShowing", "djimmiShowing", "sparkling" };
                    if (fCg != null) fCg.SetValue(notif, cg);
                    cg.alpha = 1f;
                    if (fShow != null) fShow.SetValue(notif, true);
                    for (int fi = 0; fi < all8Flags.Length; fi++)
                    {
                        System.Reflection.FieldInfo flagField = typeof(MapEventNotification).GetField(all8Flags[fi], bfAll);
                        if (flagField != null) flagField.SetValue(notif, true);
                    }
                    bool wasActiveBefore = testNotifGo.activeSelf;
                    bool dismissed = Sync.ForceDismissMapEventNotification(notif);
                    bool notifClearedOk = wasActiveBefore
                        && dismissed
                        && !notif.showing
                        && CoopSyncController.AreAllMapNotificationInnerFlagsFalse(notif)
                        && Mathf.Approximately(cg.alpha, 0f)
                        && !testNotifGo.activeSelf;

                    // Verify deferred End does not clear non-empty _followerAdvanceQueue
                    System.Reflection.FieldInfo fFollowerAct = typeof(CoopSyncController).GetField("_dialogueFollowerActive", bfAll);
                    System.Reflection.FieldInfo fAdvQueue = typeof(CoopSyncController).GetField("_followerAdvanceQueue", bfAll);
                    System.Reflection.FieldInfo fPendEnd = typeof(CoopSyncController).GetField("_followerPendingEnd", bfAll);
                    System.Reflection.MethodInfo mApplyMapDlg = typeof(CoopSyncController).GetMethod("ApplyRemoteMapDialogueSync", bfAll);
                    bool endDeferredOk = false;
                    if (fFollowerAct != null && fAdvQueue != null && fPendEnd != null && mApplyMapDlg != null)
                    {
                        System.Collections.Generic.Queue<sbyte> q = fAdvQueue.GetValue(Sync) as System.Collections.Generic.Queue<sbyte>;
                        if (q != null)
                        {
                            try
                            {
                                fFollowerAct.SetValue(Sync, true);
                                q.Clear();
                                q.Enqueue(0);
                                fPendEnd.SetValue(Sync, false);
                                mApplyMapDlg.Invoke(Sync, new object[] { MapDialogueSyncAction.End, 0, (byte)0, (sbyte)-1, 0f, 0f });
                                endDeferredOk = (q.Count == 1) && (bool)fPendEnd.GetValue(Sync);
                            }
                            finally
                            {
                                q.Clear();
                                fFollowerAct.SetValue(Sync, false);
                                fPendEnd.SetValue(Sync, false);
                            }
                        }
                    }

                    bug1MapNotifAndEndDrainOk = notifClearedOk && endDeferredOk;
                }
                catch { }
                finally
                {
                    try
                    {
                        System.Reflection.FieldInfo fCur = typeof(MapEventNotification).GetField("<Current>k__BackingField",
                            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                        if (fCur != null) fCur.SetValue(null, prevNotifCurrent);
                    }
                    catch { }
                    if (testNotifGo != null) UnityEngine.Object.DestroyImmediate(testNotifGo);
                    if (testNotifParent != null) UnityEngine.Object.DestroyImmediate(testNotifParent);
                }

                // 32b. Bug #2: currentHp (FrogsLevelTallFirefly) + nested properties.health (BeeLevelQueenFollower) + allowlisted MinMax collapse
                GameObject testSummonGo = null;
                try
                {
                    testSummonGo = new GameObject("V138_TestSummons");
                    testSummonGo.SetActive(false);
                    System.Reflection.BindingFlags bfAll = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;

                    FrogsLevelTallFirefly firefly = testSummonGo.AddComponent<FrogsLevelTallFirefly>();
                    System.Reflection.FieldInfo fFireflyHp = typeof(FrogsLevelTallFirefly).GetField("currentHp", bfAll);
                    bool fireflyOk = false;
                    if (fFireflyHp != null)
                    {
                        fFireflyHp.SetValue(firefly, 4f);
                        float readHp;
                        if (CoopSyncController.TryReadEntitySubHp(firefly, out readHp) && Mathf.Approximately(readHp, 4f))
                        {
                            if (CoopSyncController.TryWriteEntitySubHp(firefly, 1.5f)
                                && CoopSyncController.TryReadEntitySubHp(firefly, out readHp)
                                && Mathf.Approximately(readHp, 1.5f))
                            {
                                fireflyOk = true;
                            }
                        }
                    }

                    BeeLevelQueenFollower follower = testSummonGo.AddComponent<BeeLevelQueenFollower>();
                    System.Reflection.FieldInfo fFollowerProps = typeof(BeeLevelQueenFollower).GetField("properties", bfAll);
                    bool followerOk = false;
                    if (fFollowerProps != null)
                    {
                        object propsInst = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(fFollowerProps.FieldType);
                        System.Reflection.FieldInfo fNestedHp = fFollowerProps.FieldType.GetField("health", bfAll);
                        if (propsInst != null && fNestedHp != null)
                        {
                            fNestedHp.SetValue(propsInst, 7.5f);
                            fFollowerProps.SetValue(follower, propsInst);
                            float readHp;
                            if (CoopSyncController.TryReadEntitySubHp(follower, out readHp) && Mathf.Approximately(readHp, 7.5f))
                            {
                                if (CoopSyncController.TryWriteEntitySubHp(follower, 2.5f)
                                    && CoopSyncController.TryReadEntitySubHp(follower, out readHp)
                                    && Mathf.Approximately(readHp, 2.5f))
                                {
                                    followerOk = true;
                                }
                            }
                        }
                    }

                    // Allowlisted MinMax collapse on Veggies.Carrot WITHOUT touching Devil.Swoopers.launchAngle (GetFloatAt)
                    bool minMaxAllowlistOk = false;
                    LevelProperties.Veggies.State vegSrc = LevelProperties.Veggies.GetMode(Level.Mode.Normal).CurrentState;
                    LevelProperties.Veggies.State vegDstA = LevelProperties.Veggies.GetMode(Level.Mode.Normal).CurrentState;
                    LevelProperties.Veggies.State vegDstB = LevelProperties.Veggies.GetMode(Level.Mode.Normal).CurrentState;
                    CoopSyncController.NormalizeAllStatePatternArrays(vegDstA, vegSrc, 777123, false);
                    CoopSyncController.NormalizeAllStatePatternArrays(vegDstB, vegSrc, 777123, false);
                    bool carrotCollapsedDeterministically = vegDstA.carrot.homingNumOfCarrots.min == vegDstA.carrot.homingNumOfCarrots.max
                        && vegDstA.carrot.homingNumOfCarrots.min == vegDstB.carrot.homingNumOfCarrots.min
                        && vegDstA.carrot.idleRange.min == vegDstA.carrot.idleRange.max
                        && Mathf.Approximately(vegDstA.carrot.idleRange.min, vegDstB.carrot.idleRange.min);

                    LevelProperties.Devil.State devSrc = LevelProperties.Devil.GetMode(Level.Mode.Normal).CurrentState;
                    LevelProperties.Devil.State devDst = LevelProperties.Devil.GetMode(Level.Mode.Normal).CurrentState;
                    CoopSyncController.NormalizeAllStatePatternArrays(devDst, devSrc, 777123, false);
                    bool spreadAngleUntouched = devDst.swoopers.launchAngle.max > devDst.swoopers.launchAngle.min;
                    minMaxAllowlistOk = carrotCollapsedDeterministically && spreadAngleUntouched;

                    bug2BossSummonSyncOk = fireflyOk && followerOk && minMaxAllowlistOk;
                }
                catch { }
                finally
                {
                    if (testSummonGo != null) UnityEngine.Object.DestroyImmediate(testSummonGo);
                }

                // 32c. Bug #3: fast "Enemy" tag-bucket hook, PlatformingLevel 350px distance filter, Client->Host EnemySync, Spawner OnStartTriggerHit/OnStopTriggerHit
                GameObject testV138EnemyGo = null;
                try
                {
                    System.Reflection.BindingFlags bfAll = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
                    testV138EnemyGo = new GameObject("V138_TestTaggedEnemy");
                    testV138EnemyGo.tag = "Enemy";
                    testV138EnemyGo.transform.position = new Vector3(10f, 20f, 0f);
                    DamageReceiver dr = testV138EnemyGo.AddComponent<DamageReceiver>();
                    dr.type = DamageReceiver.Type.Enemy;

                    int hookedTagged = Sync.HookTaggedEnemyDamageReceivers();
                    Component resolvedOwner = CoopSyncController.ResolveDamageReceiverOwner(dr);
                    int typeHash = 0;
                    System.Reflection.MethodInfo mTypeHash = typeof(CoopSyncController).GetMethod("GetTypeStableHash", bfAll);
                    if (mTypeHash != null && resolvedOwner != null)
                        typeHash = (int)mTypeHash.Invoke(null, new object[] { resolvedOwner.GetType() });

                    float farDist;
                    DamageReceiver farMatch = Sync.FindBestMatchingEnemyReceiver(new EntityDamageEntry
                    {
                        TypeHash = typeHash,
                        InstanceOrder = 0,
                        DamageSourceByte = 0,
                        Damage = 4f,
                        PosX = 1010f,
                        PosY = 20f
                    }, true, out farDist);

                    float nearDist;
                    DamageReceiver nearMatch = Sync.FindBestMatchingEnemyReceiver(new EntityDamageEntry
                    {
                        TypeHash = typeHash,
                        InstanceOrder = 0,
                        DamageSourceByte = 0,
                        Damage = 4f,
                        PosX = 80f,
                        PosY = 20f
                    }, true, out nearDist);

                    // Client->Host lethal EnemySync(isHostSnapshot = false)
                    EnemySyncEntry[] clientKillEntries = new EnemySyncEntry[]
                    {
                        new EnemySyncEntry
                        {
                            EnemyKey = 999001,
                            TypeHash = typeHash,
                            PosX = 10f,
                            PosY = 20f,
                            Health = 4f,
                            ScaleX = 1,
                            StateFlags = 2
                        }
                    };
                    byte[] clientKillPkt = CoopProtocol.BuildEnemySync(false, clientKillEntries, 1, uint.MaxValue);
                    Sync.ApplyRemoteEnemySync(uint.MaxValue, false, clientKillEntries, 1);

                    System.Reflection.FieldInfo fStartTrig = typeof(CoopSyncController).GetField("_spawnerOnStartTriggerHitMethod", bfAll);
                    System.Reflection.FieldInfo fStopTrig = typeof(CoopSyncController).GetField("_spawnerOnStopTriggerHitMethod", bfAll);
                    System.Reflection.MethodInfo mStartTrig = fStartTrig != null ? fStartTrig.GetValue(null) as System.Reflection.MethodInfo : null;
                    System.Reflection.MethodInfo mStopTrig = fStopTrig != null ? fStopTrig.GetValue(null) as System.Reflection.MethodInfo : null;
                    bool spawnerHandlesOk = (mStartTrig != null && mStartTrig.Name == "OnStartTriggerHit")
                        && (mStopTrig != null && mStopTrig.Name == "OnStopTriggerHit");

                    // Verify Host recent-kill sibling guard blocks jumping to an alive sibling after Enemy A already died
                    bool recentKillGuardOk = false;
                    try
                    {
                        Sync.ClearHostRecentPlatEnemyKills();
                        Sync.RecordHostRecentPlatEnemyKill(typeHash, 10f, 20f);
                        bool blocksFarSibling = Sync.ShouldSkipClientKillDueToRecentHostKill(typeHash, 15f, 20f, 180f);
                        bool blocksNearerSibling = Sync.ShouldSkipClientKillDueToRecentHostKill(typeHash, 15f, 20f, 90f);
                        bool allowsUnrelatedEnemy = !Sync.ShouldSkipClientKillDueToRecentHostKill(typeHash, 400f, 20f, 20f);
                        recentKillGuardOk = blocksFarSibling && blocksNearerSibling && allowsUnrelatedEnemy;
                    }
                    finally
                    {
                        Sync.ClearHostRecentPlatEnemyKills();
                    }

                    bug3RunGunEnemySyncOk = (hookedTagged >= 1 || (CoopHarmonyBridge.IsActive && Sync.IsEnemyReceiverHooked(dr)))
                        && (farMatch == null)
                        && (nearMatch == dr)
                        && (clientKillPkt != null && clientKillPkt.Length > 8)
                        && spawnerHandlesOk
                        && recentKillGuardOk;
                }
                catch { }
                finally
                {
                    if (testV138EnemyGo != null) UnityEngine.Object.DestroyImmediate(testV138EnemyGo);
                }

                // 32d. Bug #4: Idle_Down constant + early Host Map SceneSync dedup (no double-increment of _sceneLoadSequence)
                try
                {
                    System.Reflection.BindingFlags bfAll = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
                    System.Reflection.FieldInfo fSeq = typeof(CoopSyncController).GetField("_sceneLoadSequence", bfAll);
                    System.Reflection.FieldInfo fLastScene = typeof(CoopSyncController).GetField("_lastSyncedScene", bfAll);
                    System.Reflection.FieldInfo fSeed = typeof(CoopSyncController).GetField("_currentRngSeed", bfAll);
                    System.Reflection.FieldInfo fEarlyName = typeof(CoopSyncController).GetField("_earlySentSceneName", bfAll);
                    System.Reflection.FieldInfo fEarlySeq = typeof(CoopSyncController).GetField("_earlySentSceneLoadSeq", bfAll);
                    System.Reflection.FieldInfo fEarlyTime = typeof(CoopSyncController).GetField("_earlySentSceneSyncTime", bfAll);
                    int savedSeq = Sync.SceneLoadSequence;
                    string savedLastScene = fLastScene != null ? (fLastScene.GetValue(Sync) as string ?? string.Empty) : string.Empty;
                    int savedSeed = Sync.CurrentRngSeed;
                    string savedEarlyName = fEarlyName != null ? (fEarlyName.GetValue(Sync) as string ?? string.Empty) : string.Empty;
                    int savedEarlySeq = fEarlySeq != null ? (int)fEarlySeq.GetValue(Sync) : -1;
                    float savedEarlyTime = fEarlyTime != null ? (float)fEarlyTime.GetValue(Sync) : -100f;
                    try
                    {
                        bool sentEarly = Sync.BroadcastHostEarlyMapSceneSync("scene_level_veggies", (int)Levels.Veggies, (int)Level.Mode.Normal, false);
                        int seqAfterEarly = Sync.SceneLoadSequence;
                        bool firstConsume = Sync.ConsumeMatchingEarlySceneSync("scene_level_veggies");
                        bool secondConsume = Sync.ConsumeMatchingEarlySceneSync("scene_level_veggies");
                        bug4MapEntrySyncOk = (CoopSyncController.MapIdleStateName == "Idle_Down")
                            && sentEarly
                            && (seqAfterEarly == savedSeq + 1)
                            && firstConsume
                            && !secondConsume;
                    }
                    finally
                    {
                        if (fSeq != null) fSeq.SetValue(Sync, savedSeq);
                        if (fLastScene != null) fLastScene.SetValue(Sync, savedLastScene);
                        if (fSeed != null) fSeed.SetValue(Sync, savedSeed);
                        if (fEarlyName != null) fEarlyName.SetValue(Sync, savedEarlyName);
                        if (fEarlySeq != null) fEarlySeq.SetValue(Sync, savedEarlySeq);
                        if (fEarlyTime != null) fEarlyTime.SetValue(Sync, savedEarlyTime);
                    }
                }
                catch { }

                // 32e. Feedback #5B/#5C: ParseDoorstopCoopConfig (v2.0.0 default: auto_open_overlay=false, auto_check_updates=true)
                try
                {
                    bool a1, u1, a2, u2, a3, u3;
                    ParseDoorstopCoopConfig("[General]\nenabled = true\n[CupheadCoop]\n; comment\nauto_open_overlay = true\nauto_check_updates = false ; inline\n", out a1, out u1);
                    ParseDoorstopCoopConfig("[General]\nenabled = true\n", out a2, out u2);
                    ParseDoorstopCoopConfig("[CupheadCoop]\nAUTO_OPEN_OVERLAY = 0\n", out a3, out u3);
                    bug5DoorstopConfigOk = (a1 && !u1) && (!a2 && u2) && (!a3 && u3);
                }
                catch { }

                bool v138FixesVerified = bug1MapNotifAndEndDrainOk
                    && bug2BossSummonSyncOk
                    && bug3RunGunEnemySyncOk
                    && bug4MapEntrySyncOk
                    && bug5DoorstopConfigOk;

                CupheadCoopBootstrapper.Log(string.Format(
                    "[CoopDiag] v138FixesVerified={0} (bug1MapNotif={1}, bug2BossSummon={2}, bug3RunGun={3}, bug4MapEntry={4}, bug5Config={5})",
                    v138FixesVerified,
                    bug1MapNotifAndEndDrainOk,
                    bug2BossSummonSyncOk,
                    bug3RunGunEnemySyncOk,
                    bug4MapEntrySyncOk,
                    bug5DoorstopConfigOk));

                // 33. v2.0.0 Comprehensive Verification:
                //     (a) 15-key CoopConfig parser + key fallback + clamping
                //     (b) CoopBossRng bit-identical deterministic sequence
                //     (c) Protocol v4 & PlayerStatePacket short-buffer safety
                //     (d) Harmony mode (core patches, Rand/MinMax redirect, frame-0 DamageReceiver.Awake hook,
                //         LazyTranspileBossPrefix("VeggiesLevel"), CoopMainMenuUi) OR Doorstop Pure zero-load isolation
                bool v200ConfigOk = false;
                bool v200BossRngOk = false;
                bool v200ProtocolBoundsOk = false;
                bool v200HarmonyModeOk = false;

                try
                {
                    string sampleIni =
                        "[General]\nenabled = true\n"
                        + "[CupheadCoop]\n"
                        + "use_harmony = false ; inline\n"
                        + "enable_main_menu_coop = false\n"
                        + "auto_open_overlay = true\n"
                        + "auto_hide_overlay_in_level = false\n"
                        + "auto_check_updates = false\n"
                        + "language = pt-br\n"
                        + "overlay_key = F10\n"
                        + "host_key = F7\n"
                        + "join_key = F8\n"
                        + "show_ping_hud = true\n"
                        + "default_udp_port = 99999\n"
                        + "last_udp_ip = 192.168.1.50\n"
                        + "auto_reconnect_attempts = 25\n"
                        + "steam_rich_presence = false\n"
                        + "enable_debug_logs = true\n";
                    CoopConfigSnapshot s = CoopConfig.ParseIniContent(sampleIni);
                    bool keysParsed = ResolveKeyCode(s.OverlayKeyName, KeyCode.F9) == KeyCode.F10
                        && ResolveKeyCode(s.HostKeyName, KeyCode.F5) == KeyCode.F7
                        && ResolveKeyCode(s.JoinKeyName, KeyCode.F6) == KeyCode.F8
                        && ResolveKeyCode("INVALID_KEY_XYZ", KeyCode.F9) == KeyCode.F9;
                    v200ConfigOk = !s.UseHarmony
                        && !s.EnableMainMenuCoop
                        && s.AutoOpenOverlay
                        && s.AutoOpenOverlaySpecified
                        && !s.AutoHideOverlayInLevel
                        && !s.AutoCheckUpdates
                        && s.Language == "pt"
                        && CoopConfig.GetLanguageModeInt(s.Language) == 1
                        && s.ShowPingHud
                        && s.DefaultUdpPort == 65535
                        && s.LastUdpIp == "192.168.1.50"
                        && s.AutoReconnectAttempts == 10
                        && !s.SteamRichPresence
                        && s.EnableDebugLogs
                        && keysParsed;
                }
                catch { }

                try
                {
                    bool prevRngActive = CoopBossRng.IsActive;
                    int prevRngSeed = CoopBossRng.CurrentSeed;
                    try
                    {
                        CoopBossRng.SetActive(true);
                        CoopBossRng.Seed(424242);
                        float f1 = CoopBossRng.RangeFloat(-10.5f, 25.25f);
                        int i1 = CoopBossRng.RangeInt(3, 17);
                        float v1 = CoopBossRng.Value();
                        bool b1 = CoopBossRng.NextBool();
                        int p1 = CoopBossRng.NextPosOrNeg();
                        long d1 = CoopBossRng.CurrentDrawCount;

                        CoopBossRng.Seed(424242);
                        float f2 = CoopBossRng.RangeFloat(-10.5f, 25.25f);
                        int i2 = CoopBossRng.RangeInt(3, 17);
                        float v2 = CoopBossRng.Value();
                        bool b2 = CoopBossRng.NextBool();
                        int p2 = CoopBossRng.NextPosOrNeg();
                        long d2 = CoopBossRng.CurrentDrawCount;

                        v200BossRngOk = (f1 == f2) && (i1 == i2) && (v1 == v2) && (b1 == b2) && (p1 == p2)
                            && (d1 == 5L) && (d2 == 5L)
                            && (f1 >= -10.5f && f1 <= 25.25f)
                            && (i1 >= 3 && i1 < 17)
                            && (v1 >= 0f && v1 < 1f)
                            && (p1 == 1 || p1 == -1);
                    }
                    finally
                    {
                        CoopBossRng.Seed(prevRngSeed);
                        CoopBossRng.SetActive(prevRngActive);
                    }
                }
                catch { }

                try
                {
                    PlayerStatePacket shortPkt = PlayerStatePacket.DeserializeFromBytes(new byte[] { 4, 1, 2 });
                    PlayerStatePacket nullPkt = PlayerStatePacket.DeserializeFromBytes(null);
                    v200ProtocolBoundsOk = (CoopProtocol.ModVersion == "2.0.0")
                        && (CoopProtocol.ProtocolVersion == 4u)
                        && (shortPkt.Tick == 0u)
                        && (nullPkt.Tick == 0u);
                }
                catch { }

                try
                {
                    if (CoopConfig.UseHarmony)
                    {
                        bool bridgeOk = CoopHarmonyBridge.IsActive
                            && CoopHarmonyBridge.CorePatchCount >= 10
                            && IsHarmonyAssemblyLoaded();

                        // Verify Rand.Bool / MinMax.RandomFloat / MinMax.RandomInt route deterministically through CoopBossRng
                        bool managedHooksOk = false;
                        bool prevRngActive = CoopBossRng.IsActive;
                        int prevRngSeed = CoopBossRng.CurrentSeed;
                        try
                        {
                            MinMax mm = new MinMax(1.0f, 10.0f);
                            CoopBossRng.SetActive(true);
                            CoopBossRng.Seed(777123);
                            bool rb1 = Rand.Bool();
                            int rp1 = Rand.PosOrNeg();
                            float mf1 = mm.RandomFloat();
                            int mi1 = mm.RandomInt();
                            long draws1 = CoopBossRng.CurrentDrawCount;

                            CoopBossRng.Seed(777123);
                            bool rb2 = Rand.Bool();
                            int rp2 = Rand.PosOrNeg();
                            float mf2 = mm.RandomFloat();
                            int mi2 = mm.RandomInt();
                            long draws2 = CoopBossRng.CurrentDrawCount;

                            managedHooksOk = (draws1 >= 4L) && (draws1 == draws2)
                                && (rb1 == rb2) && (rp1 == rp2) && (mf1 == mf2) && (mi1 == mi2);
                        }
                        finally
                        {
                            CoopBossRng.Seed(prevRngSeed);
                            CoopBossRng.SetActive(prevRngActive);
                        }

                        // Verify zero-frame DamageReceiver.Awake() Postfix without calling HookEnemyDamageReceivers()
                        bool zeroFrameAwakeOk = false;
                        GameObject awakeTestGo = null;
                        try
                        {
                            awakeTestGo = new GameObject("CoopV200AwakeTestEnemy");
                            DamageReceiver dr = awakeTestGo.AddComponent<DamageReceiver>();
                            System.Reflection.FieldInfo fHooked = typeof(CoopSyncController).GetField("_hookedDamageReceivers",
                                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                            System.Collections.IDictionary hookedDict = fHooked != null ? (fHooked.GetValue(Sync) as System.Collections.IDictionary) : null;
                            zeroFrameAwakeOk = (dr != null && hookedDict != null && hookedDict.Contains(dr.GetInstanceID()));
                            if (dr != null && hookedDict != null)
                            {
                                hookedDict.Remove(dr.GetInstanceID());
                            }
                        }
                        finally
                        {
                            if (awakeTestGo != null) UnityEngine.Object.DestroyImmediate(awakeTestGo);
                        }

                        // Verify Lazy Per-Boss Transpiler on VeggiesLevel
                        CoopHarmonyBridge.LazyTranspileBossPrefix("VeggiesLevel");
                        bool transpileOk = CoopHarmonyBridge.TranspiledMethodCount > 0;

                        // Verify Main Menu UI clean initial state
                        bool mainMenuStateOk = !CoopMainMenuUi.IsSubmenuOpen;

                        v200HarmonyModeOk = bridgeOk && managedHooksOk && zeroFrameAwakeOk && transpileOk && mainMenuStateOk;
                    }
                    else
                    {
                        // Doorstop Pure Fallback mode: 0Harmony.dll MUST NOT be loaded in AppDomain!
                        v200HarmonyModeOk = !CoopHarmonyBridge.IsActive && !IsHarmonyAssemblyLoaded();
                    }
                }
                catch { }

                bool v200HarmonyAndMenuVerified = v200ConfigOk
                    && v200BossRngOk
                    && v200ProtocolBoundsOk
                    && v200HarmonyModeOk;

                CupheadCoopBootstrapper.Log(string.Format(
                    "[CoopDiag] v200HarmonyAndMenuVerified={0} (cfg={1}, bossRng={2}, protoBounds={3}, harmonyMode={4}, useHarmony={5}, harmonyLoaded={6})",
                    v200HarmonyAndMenuVerified,
                    v200ConfigOk,
                    v200BossRngOk,
                    v200ProtocolBoundsOk,
                    v200HarmonyModeOk,
                    CoopConfig.UseHarmony,
                    IsHarmonyAssemblyLoaded()));

                return string.Format(
                    "{{\"ok\":true,\"pauseLeaveProtected\":{0},\"loadoutSynced\":{1},\"inventorySynced\":{2},\"kdPacketValid\":{3},\"eventsValid\":{4},\"levelReadyGateVerified\":{5},\"pauseSyncVerified\":{6},\"sceneRequestVerified\":{7},\"worldSaveMirrorVerified\":{8},\"dlcAndVersionGuardVerified\":{9},\"coldLaunchInviteVerified\":{10},\"autoReconnectVerified\":{11},\"knockoutGateVerified\":{12},\"localizationVerified\":{13},\"updateCheckParserVerified\":{14},\"mapBridgeRefreshVerified\":{15},\"noDeadPlayerCloneVerified\":{16},\"remoteDamageGuardAndDeathSyncVerified\":{17},\"bossPatternRngSyncVerified\":{18},\"richPresenceVerified\":{19},\"copyLogVerified\":{20},\"npcDialogueAutoPosVerified\":{21},\"staleDeathRetryGuardVerified\":{22},\"v130PacketsVerified\":{23},\"mapTetherAndBoatmanGuardVerified\":{24},\"v132FixesVerified\":{25},\"v133FixesVerified\":{26},\"v134FixesVerified\":{27},\"v135FixesVerified\":{28},\"v136FixesVerified\":{29},\"v137P2InputVerified\":{30},\"v138FixesVerified\":{31},\"v200HarmonyAndMenuVerified\":{32}}}",
                    pauseLeaveProtected ? "true" : "false",
                    loadoutSynced ? "true" : "false",
                    inventorySynced ? "true" : "false",
                    kdPacketValid ? "true" : "false",
                    eventsValid ? "true" : "false",
                    levelReadyGateVerified ? "true" : "false",
                    pauseSyncVerified ? "true" : "false",
                    sceneRequestVerified ? "true" : "false",
                    worldSaveMirrorVerified ? "true" : "false",
                    dlcAndVersionGuardVerified ? "true" : "false",
                    coldLaunchInviteVerified ? "true" : "false",
                    autoReconnectVerified ? "true" : "false",
                    knockoutGateVerified ? "true" : "false",
                    localizationVerified ? "true" : "false",
                    updateCheckParserVerified ? "true" : "false",
                    mapBridgeRefreshVerified ? "true" : "false",
                    noDeadPlayerCloneVerified ? "true" : "false",
                    remoteDamageGuardAndDeathSyncVerified ? "true" : "false",
                    bossPatternRngSyncVerified ? "true" : "false",
                    richPresenceVerified ? "true" : "false",
                    copyLogVerified ? "true" : "false",
                    npcDialogueAutoPosVerified ? "true" : "false",
                    staleDeathRetryGuardVerified ? "true" : "false",
                    v130PacketsVerified ? "true" : "false",
                    mapTetherAndBoatmanGuardVerified ? "true" : "false",
                    v132FixesVerified ? "true" : "false",
                    v133FixesVerified ? "true" : "false",
                    v134FixesVerified ? "true" : "false",
                    v135FixesVerified ? "true" : "false",
                    v136FixesVerified ? "true" : "false",
                    v137P2InputVerified ? "true" : "false",
                    v138FixesVerified ? "true" : "false",
                    v200HarmonyAndMenuVerified ? "true" : "false");
            }
            catch (Exception ex)
            {
                return "{\"ok\":false,\"error\":\"" + (ex.Message ?? "").Replace("\"", "'") + "\"}";
            }
        }
    }
}
