import base64
import json
import os
import struct
import subprocess
import sys
import time
import winreg

ROOT_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
TEST_INSTALL_DIR = os.path.join(ROOT_DIR, "local", "test_install")
CUPHEAD_EXE = os.path.join(TEST_INSTALL_DIR, "Cuphead.exe")
HOST_SAVE_DIR = os.path.join(ROOT_DIR, "local", "test_saves", "host")
LOG_FILE = os.path.join(TEST_INSTALL_DIR, "CupheadCoop.log")
REQ_FILE = os.path.join(TEST_INSTALL_DIR, "coop_bridge_req.txt")
RESP_FILE = os.path.join(TEST_INSTALL_DIR, "coop_bridge_resp.json")
CUPHEAD_REG_PATH = r"Software\Studio MDHR\Cuphead"


def backup_cuphead_registry() -> dict:
    saved = {}
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, CUPHEAD_REG_PATH, 0, winreg.KEY_READ) as key:
            i = 0
            while True:
                try:
                    name, val, regtype = winreg.EnumValue(key, i)
                    saved[name] = (val, regtype)
                    i += 1
                except OSError:
                    break
    except OSError:
        pass
    return saved


def restore_cuphead_registry(saved: dict) -> None:
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, CUPHEAD_REG_PATH, 0, winreg.KEY_SET_VALUE) as key:
            for name, (val, regtype) in saved.items():
                try:
                    winreg.SetValueEx(key, name, 0, regtype, val)
                except OSError:
                    pass
            # Ensure Screenmanager resolution in Registry is never left at 640x360
            winreg.SetValueEx(key, "Screenmanager Resolution Width_h182942802", 0, winreg.REG_DWORD, 1920)
            winreg.SetValueEx(key, "Screenmanager Resolution Height_h2627697771", 0, winreg.REG_DWORD, 1080)
            winreg.SetValueEx(key, "Screenmanager Is Fullscreen mode_h3981298716", 0, winreg.REG_DWORD, 1)
    except OSError:
        pass


def bridge_cmd(cmd: str, timeout: float = 5.0) -> dict:
    if os.path.exists(RESP_FILE):
        try:
            os.remove(RESP_FILE)
        except OSError:
            pass

    tmp_req = REQ_FILE + ".tmp"
    with open(tmp_req, "w", encoding="utf-8") as f:
        f.write(cmd + "\n")
    os.replace(tmp_req, REQ_FILE)

    deadline = time.time() + timeout
    while time.time() < deadline:
        if os.path.exists(RESP_FILE):
            time.sleep(0.03)
            with open(RESP_FILE, "r", encoding="utf-8") as f:
                raw = f.read().strip()
            try:
                os.remove(RESP_FILE)
            except OSError:
                pass
            if raw:
                return json.loads(raw)
        time.sleep(0.05)

    raise TimeoutError(f"Bridge command timed out: {cmd}")


def build_handshake_payload(epoch: int = 1, rng_seed: int = 424242) -> bytes:
    # PacketType.Handshake = 1, ProtocolVersion = 4, epoch, rng_seed, pWep, sWep, super, charm, hasDlc=1, stage=0 (Hello), version="2.0.0"
    return (
        struct.pack("<BIIiiiiiBB", 1, 4, epoch, rng_seed, 1456773641, 0, 1456815409, 1522153206, 1, 0)
        + b"\x052.0.0"
    )


def build_achievement_sync_payload(ach_id: str) -> bytes:
    encoded = ach_id.encode("utf-8")
    assert len(encoded) < 128
    return struct.pack("<BBB", 8, 1, len(encoded)) + encoded + struct.pack("<if", 0, 0.0)


def build_player_state_payload(tick: int, player_id: int, pos_x: float, pos_y: float) -> bytes:
    # PacketType.PlayerState = 4
    # uint Tick, byte PlayerId, float PosX, float PosY, float VelX, float VelY,
    # sbyte LookX, sbyte LookY, sbyte MoveX, sbyte MoveY, ushort Flags, byte Health, byte HealthMax, float SuperMeter, int WeaponId
    return struct.pack(
        "<BIBffffbbbbHBBfi",
        4,
        tick,
        player_id,
        pos_x,
        pos_y,
        0.0,
        0.0,
        1,
        0,
        1,
        0,
        1,  # Grounded
        3,
        3,
        1.0,
        1456773641,
    )


def build_weapon_action_payload(player_id: int, action_type: int, weapon_id: int = 1456773641) -> bytes:
    # PacketType.WeaponAction = 5, byte playerId, byte action, int weaponId, float aimX, float aimY
    return struct.pack("<BBBiff", 5, player_id, action_type, weapon_id, 1.0, 0.0)


def main() -> int:
    if not os.path.exists(CUPHEAD_EXE):
        print(f"FAIL: {CUPHEAD_EXE} not found")
        return 1

    for path in (LOG_FILE, REQ_FILE, RESP_FILE):
        if os.path.exists(path):
            try:
                os.remove(path)
            except OSError:
                pass

    os.makedirs(HOST_SAVE_DIR, exist_ok=True)

    args = [
        CUPHEAD_EXE,
        "-screen-fullscreen", "0",
        "-screen-width", "640",
        "-screen-height", "360",
        "-coop-save-dir", HOST_SAVE_DIR,
        "-coop-test-mode",
        "-coop-host-udp", "26891",
    ]

    expect_harmony = True
    for arg in sys.argv[1:]:
        if arg == "--expect-harmony=false":
            expect_harmony = False
        elif arg == "--expect-harmony=true":
            expect_harmony = True

    mode_label = "Harmony ON" if expect_harmony else "Doorstop Pure Fallback"
    print(f"[QA] Launching isolated Cuphead test instance (v2.0.0 - {mode_label})...")
    reg_backup = backup_cuphead_registry()
    proc = subprocess.Popen(args, cwd=TEST_INSTALL_DIR)

    try:
        # 1. Wait for in-game CupheadCoop Bridge to respond
        status = None
        deadline = time.time() + 20.0
        while time.time() < deadline:
            if proc.poll() is not None:
                print(f"FAIL: Cuphead.exe exited early with code {proc.returncode}")
                return 1
            try:
                status = bridge_cmd("status", timeout=1.0)
                if status.get("ok") and status.get("scene") in ("scene_start", "scene_title", "scene_slot_select"):
                    break
            except Exception:
                time.sleep(0.3)

        if not status or not status.get("ok"):
            print("FAIL: Timed out waiting for in-game CupheadCoop Bridge")
            return 1

        print(f"[QA] Step 1 PASS - In-game bridge online: {json.dumps(status)}")
        assert status["role"] == "Host", f"Expected role=Host, got {status['role']}"
        assert status["version"] == "2.0.0", f"Expected version=2.0.0, got {status.get('version')}"
        if expect_harmony:
            assert status.get("harmonyActive") is True, f"Expected harmonyActive=true, got {status}"
            assert status.get("harmonyLoaded") is True, f"Expected harmonyLoaded=true, got {status}"
            assert status.get("harmonyCorePatches", 0) >= 10, f"Expected >= 10 core patches, got {status}"
        else:
            assert status.get("harmonyActive") is False, f"Expected harmonyActive=false, got {status}"
            assert status.get("harmonyLoaded") is False, f"Expected 0Harmony NOT loaded in AppDomain, got {status}"

        # 2. Inject Co-op Peer Handshake packet and verify Multiplayer activation
        hs_b64 = base64.b64encode(build_handshake_payload(1, 424242)).decode("ascii")
        res = bridge_cmd(f"inject_packet {hs_b64}")
        assert res.get("ok") is True

        status = bridge_cmd("status")
        print(f"[QA] Step 2 PASS - Status after Peer Handshake: {json.dumps(status)}")
        assert status["connected"] is True, "Expected connected=true after peer Handshake"
        assert status["multiplayer"] is True, "Expected PlayerManager.Multiplayer=true"
        assert status["bothHaveDlc"] is True, "Expected bothHaveDlc=true immediately after Handshake"

        # 3. Trigger local achievement ("DefeatBoss") and verify CoopOnlineInterface intercepts it
        res = bridge_cmd("unlock_achievement DefeatBoss")
        assert res.get("ok") is True
        status = bridge_cmd("status")
        print(f"[QA] Step 3 PASS - Local achievement intercepted: {json.dumps(status)}")
        assert status["lastAchievement"] == "DefeatBoss"
        assert status["achievementsSynced"] == 1

        # 4. Inject remote partner AchievementSync packet ("DefeatSaltbaker") and verify local unlock
        ach_b64 = base64.b64encode(build_achievement_sync_payload("DefeatSaltbaker")).decode("ascii")
        res = bridge_cmd(f"inject_packet {ach_b64}")
        assert res.get("ok") is True

        status = bridge_cmd("status")
        print(f"[QA] Step 4 PASS - Remote partner achievement synced locally: {json.dumps(status)}")
        assert status["lastAchievement"] == "DefeatSaltbaker"
        assert status["achievementsSynced"] == 2

        # 5. Load Boss Level ("Veggies" - The Root Pack) in Multiplayer Co-op and verify both players spawn
        res = bridge_cmd("load_level Veggies")
        assert res.get("ok") is True

        players = None
        lvl_deadline = time.time() + 15.0
        while time.time() < lvl_deadline:
            try:
                status = bridge_cmd("status", timeout=2.0)
                if status.get("scene") == "scene_level_veggies" and status.get("p2Exists") is True:
                    players = bridge_cmd("get_players", timeout=2.0)
                    if players.get("p1Exists") and players.get("p2Exists"):
                        break
            except Exception:
                pass
            time.sleep(0.4)

        assert players and players.get("p1Exists") and players.get("p2Exists"), f"Expected both P1 and P2 in level_veggies, got {players}"
        print(f"[QA] Step 5 PASS - Both Cuphead (P1) and Mugman (P2) spawned in Boss Level 'scene_level_veggies': {json.dumps(players)}")

        # 6. Inject PlayerTwo State + WeaponAction packets and verify live Puppet Transform & Weapon Firing
        state_b64 = base64.b64encode(build_player_state_payload(100, 1, -125.0, -210.0)).decode("ascii")
        wep_b64 = base64.b64encode(build_weapon_action_payload(1, 1)).decode("ascii")  # BasicStart = 1
        bridge_cmd(f"inject_packet {state_b64}")
        bridge_cmd(f"inject_packet {wep_b64}")

        players_after = bridge_cmd("get_players")
        print(f"[QA] Step 6 PASS - PlayerTwo synced position & shooting in Boss Level: {json.dumps(players_after)}")
        assert abs(players_after["p2x"] - (-125.0)) < 1.0, f"Expected p2x near -125.0, got {players_after['p2x']}"
        assert players_after["p2Shooting"] is True, "Expected p2Shooting=true after WeaponAction BasicStart"

        # 7. Verify Edge Cases & All 8 v1.1.0 Multiplayer Sync Improvements
        edge = bridge_cmd("verify_edge_cases")
        print(f"[QA] Step 7 PASS - Edge-Case & v1.1.0 Subsystems Verified: {json.dumps(edge)}")
        assert edge.get("ok") is True, f"Expected ok=True, got {edge}"
        assert edge.get("pauseLeaveProtected") is True, "Expected Pause Player2Leave protection to keep Multiplayer=true"
        assert edge.get("loadoutSynced") is True, "Expected real-time LoadoutSync to update PlayerTwo loadout (including Ms. Chalice)"
        assert edge.get("inventorySynced") is True, "Expected InventorySync to mirror unlocked weapons/supers/charms and currency"
        assert edge.get("kdPacketValid") is True, "Expected King Dice board sync packet valid"
        assert edge.get("eventsValid") is True, "Expected Steal-HP & CoinCollected packets valid"
        assert edge.get("levelReadyGateVerified") is True, "Expected LevelReadyGate barrier to pause and release on partner ready"
        assert edge.get("pauseSyncVerified") is True, "Expected PauseSync to pause and unpause gameplay across peers"
        assert edge.get("sceneRequestVerified") is True, "Expected SceneRequest packet for Guest-initiated retry/exit/entry"
        assert edge.get("worldSaveMirrorVerified") is True, "Expected WorldSaveMirror + Dialoguer in-RAM sync with disk save protection"
        assert edge.get("dlcAndVersionGuardVerified") is True, "Expected DLC & Version mismatch guard to sanitize DLC loadouts and detect DLC scenes"
        assert edge.get("coldLaunchInviteVerified") is True, "Expected +connect_lobby cold-launch invite queue & save-init guard"
        assert edge.get("autoReconnectVerified") is True, "Expected 3x Auto-Reconnect arming on unexpected connection drop"
        assert edge.get("knockoutGateVerified") is True, "Expected Knockout Gate & LevelWin sync packet"
        assert edge.get("localizationVerified") is True, "Expected dynamic PT-BR / EN localization detection & manual toggle"
        assert edge.get("updateCheckParserVerified") is True, "Expected GitHub release JSON parser & version comparator"
        assert edge.get("mapBridgeRefreshVerified") is True, "Expected MapBridgeRefresh to preserve empty _levels obstacles and enable completed _levels"
        assert edge.get("noDeadPlayerCloneVerified") is True, "Expected no duplicate player clone when PlayerTwo is dead"
        assert edge.get("remoteDamageGuardAndDeathSyncVerified") is True, "Expected remote puppet local damage disabled and PlayerDeath event valid"
        assert edge.get("bossPatternRngSyncVerified") is True, "Expected deterministic Boss LevelProperties attack pattern RNG sync"
        assert edge.get("richPresenceVerified") is True, "Expected Dynamic Steam Rich Presence formatting (PT-BR & EN)"
        assert edge.get("copyLogVerified") is True, "Expected Copy Log to clipboard to succeed"
        assert edge.get("npcDialogueAutoPosVerified") is True, "Expected NPC & Ms. Chalice Dialogue auto-positioning and Interactor.Either"
        assert edge.get("staleDeathRetryGuardVerified") is True, "Expected Retry stale death guard and invisible spirit self-healing"
        assert edge.get("v130PacketsVerified") is True, "Expected BossPhaseChange, MausoleumGhostParried, and MapLevelSelectSync packets valid"
        assert edge.get("mapTetherAndBoatmanGuardVerified") is True, "Expected Map player position tether normalization and DLC Boatman disabler"
        assert edge.get("v132FixesVerified") is True, "Expected v1.3.2 DialogueSync, EquipMenuSync, ShopStateSync, MausoleumGhostSync, EnemySync, and Rich Diagnostic Logger"
        assert edge.get("v133FixesVerified") is True, "Expected v1.3.3 True LevelReadyGate, EntityDamageSync, BossEntitySync, BaronessMiniBossSync, and Manual Full Resync"
        assert edge.get("v134FixesVerified") is True, "Expected v1.3.4 Guest Anti-Stutter, Out-of-Order Tick Filter, Per-Frame Velocity Interpolation, and Pre-Placed Enemy Protection"
        assert edge.get("v135FixesVerified") is True, "Expected v1.3.5 Strict 2-Phase LevelReadyGate (zero echo storm), Once-Per-Load RNG Guard, BossPhaseChange Pattern Preservation, 1-Step Generic Phase Advancement, Client Pre-Gate, and BossEntitySync Monotonic Tick Filter"
        assert edge.get("v136FixesVerified") is True, "Expected v1.3.6 Unified Overworld Anti-Clipping, NPC Dialogue Sync, Independent Shop Wallets, Baroness/Clown BossPatternSync, and Guest Anti-Lag Fixes"
        assert edge.get("v137P2InputVerified") is True, "Expected v1.3.7 Client P2 Rewired Input Routing, Auto-Reclaim, PlayerSlots Integrity, and Map Self-Heal"
        assert edge.get("v138FixesVerified") is True, "Expected v1.3.8 MapEventNotification softlock fix, Boss summon sub-HP/MinMax allowlist, Run & Gun fast enemy/spawner sync, Map entry Idle_Down/early SceneSync, and doorstop_config.ini [CupheadCoop] parser"
        assert edge.get("v200HarmonyAndMenuVerified") is True, "Expected v2.0.0 15-key CoopConfig, CoopBossRng determinism, Protocol v4 bounds, and Harmony/Doorstop Pure isolation verified"

        with open(LOG_FILE, "r", encoding="utf-8") as lf:
            log_text = lf.read()
        assert "[CupheadCoopV2.0.0]" in log_text, "Expected [CupheadCoopV2.0.0] version tag in CupheadCoop.log"
        if expect_harmony:
            assert "[CoopDiag] Harmony active" in log_text, "Expected [CoopDiag] Harmony active log in Harmony ON mode"
        else:
            assert "[CoopDiag] Harmony disabled by config" in log_text, "Expected [CoopDiag] Harmony disabled by config log in Doorstop Pure mode"
        assert "[CoopDiag] SceneLoaded: The Root Pack [raw=scene_level_veggies" in log_text, "Expected official boss/stage name in [CoopDiag] SceneLoaded log"
        assert "[CoopDiag] InputState" in log_text, "Expected [CoopDiag] InputState diagnostic log entry in CupheadCoop.log"
        assert "[CoopDiag] TriggerManualFullResync executed" in log_text, "Expected [CoopDiag] TriggerManualFullResync diagnostic entry in CupheadCoop.log"
        assert "[UNITY Error]" not in log_text, f"Unexpected [UNITY Error] in CupheadCoop.log:\n{log_text}"
        assert "[UNITY Exception]" not in log_text, f"Unexpected [UNITY Exception] in CupheadCoop.log:\n{log_text}"

        print("RESULT: PASS")
        return 0

    finally:
        if proc.poll() is None:
            proc.terminate()
            try:
                proc.wait(timeout=5.0)
            except subprocess.TimeoutExpired:
                proc.kill()
        restore_cuphead_registry(reg_backup)


if __name__ == "__main__":
    sys.exit(main())
