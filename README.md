# CupheadCoop - Native Online Co-op + Steam Achievements Mod

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/Platform-Steam%20(PC)-orange.svg)](https://store.steampowered.com/app/268910/Cuphead/)
[![Game Version](https://img.shields.io/badge/Cuphead-v1.3.4%20%2B%20DLC-brightgreen.svg)]()
[![Releases](https://img.shields.io/github/v/release/SHAIDERWOW/CupHeadCoop?color=red)](https://github.com/SHAIDERWOW/CupHeadCoop/releases)

[**Português (Brasil)**](README_PT.md) | **English**

> **A 100% clean-room, native online multiplayer mod for Cuphead (Steam version).**  
> Play the entire base campaign and *The Delicious Last Course* DLC together with a friend over the internet without Steam Remote Play Together lag, without Hamachi/Radmin, and with **full Steam Achievements & progression synchronized for BOTH players**!

---

## 🎮 Highlights & Features

- **🏆 Full Steam Achievements & Stats Sync (`CoopOnlineInterface`):**
  - All 42 Steam Achievements (Base Game + DLC) unlock for **both Host and Client** in real-time.
  - Beat a boss as Ms. Chalice, buy items in Porkrind's Emporium, or defeat secret bosses - achievements and progression mirror to both players' Steam accounts!
- **⚡ 0ms Input Latency (Local Authority):**
  - Unlike Steam Remote Play Together (which streams compressed video with high input lag), both players run Cuphead locally on their own PCs. Your jumps, parries, dashes, and shots respond instantly (0ms latency).
- **🌐 Built-in Steam P2P (No Port Forwarding):**
  - Connect directly through your Steam Friends list or by sharing a 1-click Lobby Code with hotkeys (`F5` / `F6`). No VPNs, no router port forwarding.
  - Also includes a Direct UDP mode for offline LAN play.
- **🧭 Native Main Menu "ONLINE CO-OP" Submenu (`CoopMainMenuUi`):**
  - Integrated directly into Cuphead's Main Menu (`SlotSelectScreen`) with full **Controller, Keyboard, and Mouse** navigation.
  - Host a Steam Lobby, invite friends, join with a clipboard code, or join **Friends Hosting Now** (`SteamFriends.GetFriendGamePlayed`) in 1 click without even opening the `F9` overlay!
  - The **`F9`** technical overlay stays cleanly hidden by default (`auto_open_overlay = false`) and opens anytime for Resync, Ping diagnostics, Copy Log, Direct UDP/LAN, and Disconnect.
- **🧬 Optional Harmony 2.2.2 Deep Sync Engine (`CoopHarmonyBridge` + `CoopBossRng`):**
  - Isolates boss randomness into a zero-allocation deterministic PRNG (`CoopBossRng`) via a lazy per-boss transpiler plus hooks on `Rand`, `MinMax`, `PlayerManager.GetNext`/`GetRandom`, `DamageReceiver.Awake`/`TakeDamage`, `AbstractPlatformingLevelEnemy.OnParry`, and `SceneLoader.Load*`.
  - Cosmetic audio/VFX particles never drift boss RNG, and enemy hitboxes/parries/scene transitions hook on frame 0 (0ms blind window).
  - **100% Optional:** Set `use_harmony = false` in `doorstop_config.ini` (or remove `0Harmony.dll`) to run in pure Doorstop fallback mode (`0Harmony.dll` is never even loaded into memory).
- **🌐 Dynamic Regionalization (PT-BR / EN) & Update Checker:**
  - Automatically matches your in-game language setting (Portuguese or English) across all menus and notices, with a manual quick-toggle button in the `F9` overlay.
  - **Session Player List & Instant Copy Feedback:** Shows connected players' Steam names, roles (`[Host]` / `[Player 2]`), and real-time ping (`ms`) in the `F9` overlay, plus 1-click **"Copy Code [F6]"** (`✔ Code Copied!`) and **"Copy Log (CupheadCoop.log)"** (`✔ Log Copied!`) buttons and standardized **GitHub (Feedback & Bugs)** & **Nexus Mods (Feedback & Bugs)** links.
  - Silent, non-intrusive background check informs you when a new mod release is available with direct **[Download on GitHub]** and **[Download on Nexus Mods]** buttons.
- **🔄 Complete Gameplay Synchronization:**
  - **Symmetric Level-Start Barrier (`LevelReadyGate`):** Uses a strict 2-phase ready barrier keyed by scene sequence that freezes both `CupheadTime` and `Time.timeScale` until both players finish loading, synchronizing boss RNG pattern tables once before frame 0 so `"Ready? WALLOP!"` starts cleanly together with zero network echo loops.
  - **Manual Full Match Resync (`F9` Overlay):** Clicking **"Resync Match / Force Player 2"** (`✔ Match Resynced!`) from either Host or Client immediately resynchronizes active scenes, World Map progress, boss entities/HP/phases, active enemies, and player states mid-session.
  - **Shared Visual Pause Menu (`PauseSync`):** Pausing or unpausing during a level or on the World Map opens and closes the visual pause menu on both players' screens simultaneously.
  - **World Map Boss Title Card & Difficulty Selection Sync (`MapLevelSelectSync`):** When either player interacts with a level on the World Map, both players see the boss title card and watch the difficulty cursor (`Simple` / `Regular` / `Expert`) move in real time (without UI flashing when canceling).
  - **World Map Equip Menu Sync (`EquipMenuSync`):** Opening the Equip Menu opens it for both players, displays Player 2's unlocked and selected abilities (`MapEquipUICardFront.Refresh`), mirrors card flips and cursors in real time, waits for both to confirm, and refreshes the DLC boatman after Mausoleum I.
  - **Porkrind's Shop Independent Wallets & Co-Wait (`ShopStateSync` & `ShopPurchase`):** Just like vanilla Cuphead, Player 1 and Player 2 maintain separate coin wallets and independent item purchases (while collected coins still go to both), with transactional purchase sync, live shelf animations, and co-wait exit before returning to the World Map.
  - **Overworld & In-Level NPC Dialogue Sync (`MapDialogueSync` & `DialogueSync`):** Synchronizes both overworld Map NPC conversations (including `MapDialogueInteraction`, `SpeechBubble`, choices, Barbershop, notifications, and all 8 `Cutscene.Load` transitions such as the DLC Boatman) and in-level NPC dialogues (Elder Kettle, Saltbaker's Bakery, Mausoleum, King's Leap), with cross-UI guards and automatic anti-softlock recovery.
  - **Overworld Anti-Clipping & Camera Leash:** Isolates remote player map physics (`Kinematic` + `Trigger`) while upgrading the local player to continuous collision, disables solid camera edge walls in online co-op in favor of a smooth outward-only velocity leash, uses collision-safe return/tether positioning, and synchronizes the DLC secret path layer.
  - **Mausoleum Ghost, Parry & Victory Sync (`MausoleumGhostSync`):** Host-authoritative ghost waves, mirrored ghost parries across both screens, synchronized `OnPreWin` Ms. Chalice cutscene, and false client-side Game Over prevention.
  - **Run-n-Gun, Airplane & Boss Summon Enemy Sync (`EnemySync` & `SpawnerTriggerSync`):** Synchronizes enemy spawner triggers, enemy/minion positions, HP, deaths, and Client-to-Host damage reports (including homing carrots in The Root Pack), with Guest-side scene caching, path-enemy Bezier preservation, pre-placed enemy protection, and per-frame velocity-predicted puppet & camera scroll interpolation (`InterpolateRemoteEntitiesSmoothly`) for stutter-free Run & Gun stages.
  - **Two-Way Scene & Retry Controls (`SceneRequestSync`):** Either player (Host or Client) can trigger Retry/Restart (with stale-death packet filtering & invisible spirit self-healing), Return to Map, or enter a stage from the World Map. Returning to the Main Menu automatically closes the lobby cleanly and halts any residual movement.
  - **In-Memory World Map & Dialoguer Mirror (`WorldSaveMirror`):** Mirrors the Host's World Map state (bridges, boss completion flags, NPC dialogues via `Dialoguer`) in the Client's RAM while protecting the Client's personal local save files on disk from being overwritten.
  - **Universal Shooter-Authoritative Damage & Boss Pattern Sync (`EntityDamageSync`, `BossEntitySync` & `BossPatternSync`):** Both Player 1 and Player 2 deal 100% real, zero-latency damage on their own screens (even if the partner is dead or AFK), batched over a dedicated low-latency Steam P2P damage channel (Channel 2) across all `DamageReceiver` targets (including `CollisionChild` multi-hitbox bosses, multi-entity/sub-boss fights, Run-n-Gun, and Airplane enemies), alongside Host-authoritative sub-HP, reliable deaths, exact 1-step phase synchronization, normalized pattern arrays across all bosses, and deep pattern synchronization for multi-phase Isle 2 bosses (`BaronessLevel` Sugarland Shimmy and `ClownLevel` Carnival Kerfuffle).
  - **Bosses, Properties & Knockout Gate:** Synchronizes boss `AbstractLevelProperties` HP, timeline progress, phase transitions, deterministic RNG seeds, and a synchronized `KNOCKOUT!` gate (`LevelOutcomeSync`).
  - **Run & Gun Stages:** Coins (`LevelCoin`) collected by either player are awarded to both (`5/5`).
  - **King Dice Casino:** Board marker position, bonus hearts (`HEART_INDEXES`), and dice parry rolls (`DicePalaceMainLevelDice`) are strictly synced.
  - **Revive Mechanics:** Both ghost pink-heart parry revives (`OnParrySwitch`) and top-of-screen Steal-1-HP revives (`ReviveOutOfFrame`) work seamlessly online.
  - **Plane Levels (Shmup):** Syncs shooting, bombs, EX moves, parries, and mini-plane shrink state (`Shrink_In` / `Shrink_Out`).
  - **Real-Time Loadout & Inventory Mirroring:** Changing weapons or charms (e.g. Astral Cookie, Smoke Bomb, Cursed Relic) on the World Map or Game Over screen instantly updates for both players.
- **🛡️ Anti-Softlock, DLC & Connection Protections:**
  - **DLC & Version Handshake Guard:** Automatically checks mod version compatibility and whether both players have *The Delicious Last Course* DLC installed, preventing infinite loading screens or crashes if one player lacks the DLC.
  - **Cold-Launch Steam Invites (`+connect_lobby`) & Auto-Reconnect:** Supports accepting Steam invites even while Cuphead is closed (waiting until local saves initialize before joining) and automatically reconnects up to 3 times if the P2P connection drops briefly.
  - Fixes vanilla multi-player menu soft-locks when closing the Equip Card (`MapEquipUI`) or exiting Porkrind's Shop (`ShopScene`).
  - Blocks accidental "Remove Player 2" clicks in the Pause menu during online sessions.
- **🧹 Clean & 100% Reversible (No `.exe`, No Installer, No BepInEx):**
  - Built on Unity Doorstop + optional `0Harmony.dll`. **Never modifies or overwrites your original game files**.
  - Effortless uninstallation: simply delete the mod files to return to 100% vanilla anytime.

---

## 📥 Installation

> **Note:** Both you and your friend must have a legitimate copy of Cuphead on Steam.

1. Download the latest `CupheadCoop-v2.0.0.zip` from the [Releases](https://github.com/SHAIDERWOW/CupHeadCoop/releases) page (or from [Nexus Mods](https://www.nexusmods.com/cuphead/mods/219)).
2. Extract the contents of the `.zip` directly into your Cuphead game folder:
   - Default Steam path: `C:\Program Files (x86)\Steam\steamapps\common\Cuphead\`
3. Verify that the following files are present in the folder next to `Cuphead.exe`:
   - `winhttp.dll`
   - `doorstop_config.ini`
   - `CupheadCoop.dll`
   - `0Harmony.dll` *(optional: enables native Main Menu Co-op and deep Harmony boss sync; can be disabled via `use_harmony = false`)*
4. Start Cuphead normally through Steam!

---

## 🕹️ How to Play Online

1. Launch Cuphead on Steam (both Host and Client).
2. On Cuphead's **Main Menu**, select **`ONLINE CO-OP`** (navigable with Controller, Keyboard, or Mouse) or press **`F9`** anytime to open the technical overlay.

### Option A: Steam Friend Lobby (Recommended - Easiest)
- **Host:** Select **"Host Steam Lobby"** in the Main Menu `ONLINE CO-OP` submenu (or press **`F5`** in the `F9` overlay), then invite your friend on Steam or copy the lobby code.
- **Client:** Select your friend directly under **"Friends Hosting Now"** in the `ONLINE CO-OP` submenu, accept their Steam invite, or paste their Lobby Code (`Join with Clipboard Code` / **`F6`** in `F9`).
- **Ready!** Load into any save file. Player 2 spawns automatically as Mugman / Ms. Chalice!

### Option B: Direct UDP (LAN / Offline)
- Open the technical overlay (**`F9`**), pick a port (default: `26891`), and click **Host UDP** / **Join UDP**.

---

## 🗑️ How to Uninstall

If you or your friend want to remove the mod and return to pure vanilla Cuphead:
1. Open your Cuphead game folder and delete the mod files:
   - `winhttp.dll`
   - `doorstop_config.ini`
   - `CupheadCoop.dll`
   - `0Harmony.dll`
2. That's it! Your original game files, saves, and DLC remain 100% untouched.

---

## ⌨️ Hotkeys & Configuration (`doorstop_config.ini`)

| Default Key | INI Option | Action |
| :---: | :--- | :--- |
| **`F9`** | `overlay_key` | Toggle in-game Technical Overlay & Mouse Cursor |
| **`F5`** | `host_key` | Create Steam Lobby (when idle) / Open Steam Invite Overlay (when hosting) |
| **`F6`** | `join_key` | Paste Lobby Code & Join (when idle) / Copy Lobby Code (when hosting) |

All options live under the `[CupheadCoop]` section in `doorstop_config.ini`:

| Key | Default | Description |
| :--- | :---: | :--- |
| `use_harmony` | `true` | Enable optional `0Harmony.dll` engine (`false` = pure Doorstop mode, `0Harmony.dll` never loads) |
| `enable_main_menu_coop` | `true` | Inject native `ONLINE CO-OP` submenu into Cuphead's Main Menu |
| `auto_open_overlay` | `false` | Auto-open the `F9` overlay on startup (auto-falls back to `true` if Main Menu Co-op is disabled) |
| `auto_hide_overlay_in_level` | `true` | Auto-close the `F9` overlay when entering a boss or Run & Gun level |
| `auto_check_updates` | `true` | Silently check GitHub Releases for newer versions on startup |
| `language` | `auto` | UI language: `auto` (follows Cuphead's 12 languages) or `en`, `pt`, `fr`, `it`, `de`, `es`, `es-la`, `ko`, `ru`, `pl`, `ja`, `zh` |
| `overlay_key` / `host_key` / `join_key` | `F9` / `F5` / `F6` | Custom Unity `KeyCode` hotkeys |
| `show_ping_hud` | `false` | Show a compact `Ping: XX ms` counter in the top-right corner when connected |
| `default_udp_port` | `26891` | Default Direct UDP / LAN port (`1024..65535`) |
| `last_udp_ip` | `127.0.0.1` | Default Direct UDP / LAN IP address (read-only from INI) |
| `auto_reconnect_attempts` | `3` | Automatic Steam P2P reconnect attempts on drop (`0..10`) |
| `steam_rich_presence` | `true` | Show current boss/island in Steam Friends Rich Presence |
| `enable_debug_logs` | `false` | Write verbose Harmony & sync diagnostics to `CupheadCoop.log` |

---

## 🐛 Bug Reporting & Diagnostics

If you encounter any edge cases or desyncs during a boss fight:
1. Locate `CupheadCoop.log` inside your Cuphead installation folder right after the session.
2. Ask your co-op partner to grab their `CupheadCoop.log` as well.
3. Open an issue on [GitHub Issues](https://github.com/SHAIDERWOW/CupHeadCoop/issues) and attach both log files.

---

## 🏗️ Building from Source

This mod is 100% clean-room C# code targeting .NET 3.5 / Unity Mono.

### Prerequisites
- Windows 10/11
- .NET Framework 4.0+ compiler (`csc.exe` in `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\`)
- A legitimate Cuphead Steam install (to reference the game's public assembly interfaces)

### Build Command
Run the following in PowerShell from the project root:

```powershell
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /noconfig /target:library /optimize+ /nostdlib /out:build\CupheadCoop.dll `
  /r:<managed_dir>\mscorlib.dll `
  /r:<managed_dir>\System.dll `
  /r:<managed_dir>\System.Core.dll `
  /r:<managed_dir>\UnityEngine.dll `
  /r:<managed_dir>\UnityEngine.CoreModule.dll `
  /r:<managed_dir>\UnityEngine.IMGUIModule.dll `
  /r:<managed_dir>\UnityEngine.UI.dll `
  /r:<managed_dir>\UnityEngine.UnityWebRequestModule.dll `
  /r:<managed_dir>\UnityEngine.JSONSerializeModule.dll `
  /r:<managed_dir>\UnityEngine.TextRenderingModule.dll `
  /r:<managed_dir>\UnityEngine.AudioModule.dll `
  /r:<managed_dir>\UnityEngine.Physics2DModule.dll `
  /r:<managed_dir>\UnityEngine.AnimationModule.dll `
  /r:<managed_dir>\Assembly-CSharp.dll `
  /r:<managed_dir>\Assembly-CSharp-firstpass.dll `
  /r:<managed_dir>\Rewired_Core.dll `
  /r:local\deps\0Harmony.dll `
  src\CupheadCoop\*.cs
```

---

## 🧪 Automated QA Testing

We include a comprehensive, automated test runner ([`tests/run_automated_qa.py`](tests/run_automated_qa.py)) that launches an isolated game client in a sandbox and verifies 7 major multiplayer assertions:
1. Doorstop injection & in-game RPC IPC bridge online
2. Network handshake & 2-player multiplayer mode activation
3. Local Steam achievement interception
4. Remote peer Steam achievement synchronization
5. Dual-player spawning in level scenes (`scene_level_veggies`)
6. Real-time network puppet transform & continuous shooting replication
7. Edge-case subsystems verification (anti-softlock, loadout sync, inventory sync, King Dice packets)

To execute the test suite:
```powershell
python tests/run_automated_qa.py
```

---

## 📜 License & Acknowledgments

- Released under the [MIT License](LICENSE).
- Powered by [Unity Doorstop](https://github.com/NeighbourhoodRevival/UnityDoorstop).
- Optional runtime patching powered by [Harmony 2.2.2](https://github.com/pardeike/Harmony) (MIT License, by Andreas Pardeike).
- Research & guidelines inspired by [coop-anything](https://github.com/cranebeaker/coop-anything).
- Cuphead is a registered trademark of **Studio MDHR Entertainment Inc.** This project is an independent open-source modification and is not affiliated with or endorsed by Studio MDHR.
