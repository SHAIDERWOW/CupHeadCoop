using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace CupheadCoop
{
    /// <summary>
    /// Optional Harmony 2.2.2 integration bridge for CupheadCoop v2.0.0.
    /// Strict JIT isolation: this outer facade class NEVER references HarmonyLib types directly.
    /// All HarmonyLib calls live inside the private nested HarmonyImpl class, which is only
    /// entered when CoopConfig.UseHarmony == true AND 0Harmony.dll exists next to CupheadCoop.dll.
    /// When use_harmony = false (or 0Harmony.dll is absent), 0Harmony.dll is never loaded into
    /// the AppDomain and the mod runs in 100% pure Doorstop fallback mode.
    /// </summary>
    public static class CoopHarmonyBridge
    {
        private const string HarmonyId = "com.cupheadcoop.v2";

        private static bool _installAttempted;
        private static bool _isActive;
        private static bool _resolverRegistered;
        private static string _statusReason = "Not initialized";
        private static int _corePatchCount;
        private static int _transpiledPrefixCount;
        private static int _transpiledMethodCount;

        public static bool IsActive { get { return _isActive; } }
        public static bool InstallAttempted { get { return _installAttempted; } }
        public static string StatusReason { get { return _statusReason; } }
        public static int CorePatchCount { get { return _corePatchCount; } }
        public static int TranspiledPrefixCount { get { return _transpiledPrefixCount; } }
        public static int TranspiledMethodCount { get { return _transpiledMethodCount; } }

        public static string ResolveHarmonyDllPath()
        {
            try
            {
                string rootDir = CoopConfig.GetModRootDirectory();
                if (!string.IsNullOrEmpty(rootDir))
                {
                    string candidate = Path.Combine(rootDir, "0Harmony.dll");
                    if (File.Exists(candidate))
                        return candidate;
                }
            }
            catch { }

            try
            {
                string cwdPath = Path.GetFullPath("0Harmony.dll");
                if (File.Exists(cwdPath))
                    return cwdPath;
            }
            catch { }

            return string.Empty;
        }

        /// <summary>
        /// Registers an AppDomain.AssemblyResolve handler exclusively for "0Harmony"
        /// from the Cuphead root folder so Cuphead_Data/Managed remains completely untouched.
        /// Called ONLY when CoopConfig.UseHarmony is true and 0Harmony.dll exists.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RegisterAssemblyResolverIfEnabled()
        {
            if (_resolverRegistered)
                return;

            if (!CoopConfig.UseHarmony)
            {
                _statusReason = "Disabled by config (use_harmony = false)";
                return;
            }

            string dllPath = ResolveHarmonyDllPath();
            if (string.IsNullOrEmpty(dllPath))
            {
                _statusReason = "0Harmony.dll not found (Doorstop Pure fallback)";
                return;
            }

            _resolverRegistered = true;
            AppDomain.CurrentDomain.AssemblyResolve += OnResolveHarmonyAssembly;
        }

        private static Assembly OnResolveHarmonyAssembly(object sender, ResolveEventArgs args)
        {
            try
            {
                if (args == null || string.IsNullOrEmpty(args.Name))
                    return null;

                string shortName = new AssemblyName(args.Name).Name;
                if (!string.Equals(shortName, "0Harmony", StringComparison.OrdinalIgnoreCase))
                    return null;

                string dllPath = ResolveHarmonyDllPath();
                if (!string.IsNullOrEmpty(dllPath) && File.Exists(dllPath))
                {
                    return Assembly.LoadFrom(dllPath);
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("[CoopDiag] Failed to resolve 0Harmony.dll: " + ex.Message);
            }
            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool TryInstall()
        {
            if (_installAttempted)
                return _isActive;
            _installAttempted = true;

            if (!CoopConfig.UseHarmony)
            {
                _isActive = false;
                _statusReason = "Disabled by config (use_harmony = false)";
                CupheadCoopBootstrapper.Log("[CoopDiag] Harmony disabled by config (use_harmony = false). Running in Doorstop Pure mode.");
                return false;
            }

            string dllPath = ResolveHarmonyDllPath();
            if (string.IsNullOrEmpty(dllPath))
            {
                _isActive = false;
                _statusReason = "0Harmony.dll not found (Doorstop Pure fallback)";
                CupheadCoopBootstrapper.Log("[CoopDiag] 0Harmony.dll not found next to CupheadCoop.dll. Running in Doorstop Pure fallback mode.");
                return false;
            }

            RegisterAssemblyResolverIfEnabled();

            try
            {
                int patched = InstallInternal();
                if (patched > 0)
                {
                    _corePatchCount = patched;
                    _isActive = true;
                    _statusReason = "Active (" + patched + " core patches)";
                    CupheadCoopBootstrapper.Log("[CoopDiag] Harmony active (" + patched + " core patches installed via 0Harmony.dll).");
                    return true;
                }

                _isActive = false;
                _statusReason = "No patches applied (Doorstop Pure fallback)";
                CupheadCoopBootstrapper.Log("[CoopDiag] Harmony applied 0 patches; falling back to Doorstop Pure mode.");
                return false;
            }
            catch (Exception ex)
            {
                _isActive = false;
                _statusReason = "Fallback (install error: " + ex.GetType().Name + ")";
                CupheadCoopBootstrapper.Log("[CoopDiag] Harmony install failed, rolling back to Doorstop Pure fallback: " + ex);
                try
                {
                    UninstallInternal();
                }
                catch { }
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int EnsureLevelTranspiled(Level level)
        {
            if (!_isActive || level == null)
                return 0;

            string typeName = level.GetType().Name;
            if (string.IsNullOrEmpty(typeName)
                || typeName == "Level"
                || typeName == "PlatformingLevel")
            {
                return 0;
            }

            return LazyTranspileBossPrefix(typeName);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int LazyTranspileBossPrefix(string bossPrefix)
        {
            if (!_isActive || string.IsNullOrEmpty(bossPrefix))
                return 0;

            try
            {
                int newlyTranspiled = TranspilePrefixInternal(bossPrefix);
                if (newlyTranspiled > 0)
                {
                    _transpiledPrefixCount++;
                    _transpiledMethodCount += newlyTranspiled;
                    CupheadCoopBootstrapper.LogDebug(string.Format(
                        "[CoopDiag] Harmony LazyTranspile '{0}': patched {1} RNG methods (total={2}).",
                        bossPrefix, newlyTranspiled, _transpiledMethodCount));
                }
                return newlyTranspiled;
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("[CoopDiag] Harmony LazyTranspile error for '" + bossPrefix + "': " + ex.Message);
                return 0;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Uninstall()
        {
            if (!_isActive)
                return;
            _isActive = false;
            try
            {
                UninstallInternal();
            }
            catch { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int InstallInternal()
        {
            return HarmonyImpl.Install();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int TranspilePrefixInternal(string bossPrefix)
        {
            return HarmonyImpl.TranspileBossPrefix(bossPrefix);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UninstallInternal()
        {
            HarmonyImpl.Uninstall();
        }

        /// <summary>
        /// Isolated nested class that holds all HarmonyLib references.
        /// Never JIT-compiled or loaded unless TryInstall() verifies use_harmony = true
        /// and 0Harmony.dll exists.
        /// </summary>
        private static class HarmonyImpl
        {
            private static Harmony _harmony;
            private static readonly HashSet<string> _transpiledPrefixes = new HashSet<string>(StringComparer.Ordinal);
            private static readonly HashSet<MethodBase> _transpiledMethods = new HashSet<MethodBase>();

            private static MethodInfo _randRangeFloat;
            private static MethodInfo _randRangeInt;
            private static MethodInfo _randGetValue;
            private static MethodInfo _coopRangeFloat;
            private static MethodInfo _coopRangeInt;
            private static MethodInfo _coopValue;
            private static MethodInfo _transpilerMethod;

            public static int Install()
            {
                _harmony = new Harmony(HarmonyId);

                _randRangeFloat = typeof(UnityEngine.Random).GetMethod("Range", BindingFlags.Public | BindingFlags.Static, null, new Type[] { typeof(float), typeof(float) }, null);
                _randRangeInt = typeof(UnityEngine.Random).GetMethod("Range", BindingFlags.Public | BindingFlags.Static, null, new Type[] { typeof(int), typeof(int) }, null);
                PropertyInfo valProp = typeof(UnityEngine.Random).GetProperty("value", BindingFlags.Public | BindingFlags.Static);
                _randGetValue = valProp != null ? valProp.GetGetMethod() : null;

                _coopRangeFloat = typeof(CoopBossRng).GetMethod("RangeFloat", BindingFlags.Public | BindingFlags.Static);
                _coopRangeInt = typeof(CoopBossRng).GetMethod("RangeInt", BindingFlags.Public | BindingFlags.Static);
                _coopValue = typeof(CoopBossRng).GetMethod("Value", BindingFlags.Public | BindingFlags.Static);
                _transpilerMethod = typeof(HarmonyImpl).GetMethod("TranspileRandomCalls", BindingFlags.NonPublic | BindingFlags.Static);

                int count = 0;

                // 1. Rand.Bool() & Rand.PosOrNeg()
                count += TryPatch(
                    typeof(Rand).GetMethod("Bool", BindingFlags.Public | BindingFlags.Static),
                    prefix: typeof(HarmonyImpl).GetMethod("Prefix_Rand_Bool", BindingFlags.NonPublic | BindingFlags.Static));
                count += TryPatch(
                    typeof(Rand).GetMethod("PosOrNeg", BindingFlags.Public | BindingFlags.Static),
                    prefix: typeof(HarmonyImpl).GetMethod("Prefix_Rand_PosOrNeg", BindingFlags.NonPublic | BindingFlags.Static));

                // 2. MinMax.RandomFloat() & MinMax.RandomInt() (also covers both op_Implicit operators)
                count += TryPatch(
                    typeof(MinMax).GetMethod("RandomFloat", BindingFlags.Public | BindingFlags.Instance),
                    prefix: typeof(HarmonyImpl).GetMethod("Prefix_MinMax_RandomFloat", BindingFlags.NonPublic | BindingFlags.Static));
                count += TryPatch(
                    typeof(MinMax).GetMethod("RandomInt", BindingFlags.Public | BindingFlags.Instance),
                    prefix: typeof(HarmonyImpl).GetMethod("Prefix_MinMax_RandomInt", BindingFlags.NonPublic | BindingFlags.Static));

                // 3. PlayerManager.GetNext() & PlayerManager.GetRandom()
                count += TryPatch(
                    typeof(PlayerManager).GetMethod("GetNext", BindingFlags.Public | BindingFlags.Static),
                    prefix: typeof(HarmonyImpl).GetMethod("Prefix_PlayerManager_GetNext", BindingFlags.NonPublic | BindingFlags.Static));
                count += TryPatch(
                    typeof(PlayerManager).GetMethod("GetRandom", BindingFlags.Public | BindingFlags.Static),
                    prefix: typeof(HarmonyImpl).GetMethod("Prefix_PlayerManager_GetRandom", BindingFlags.NonPublic | BindingFlags.Static));

                // 4. DamageReceiver.Awake() -> zero-frame enemy registration;
                //    DamageReceiver.TakeDamage(DamageInfo) -> guaranteed [PreGate -> Boss -> PostRestore + SendDamage] order
                count += TryPatch(
                    typeof(DamageReceiver).GetMethod("Awake", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance),
                    postfix: typeof(HarmonyImpl).GetMethod("Postfix_DamageReceiver_Awake", BindingFlags.NonPublic | BindingFlags.Static));
                count += TryPatch(
                    typeof(DamageReceiver).GetMethod("TakeDamage", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new Type[] { typeof(DamageDealer.DamageInfo) }, null),
                    prefix: typeof(HarmonyImpl).GetMethod("Prefix_DamageReceiver_TakeDamage", BindingFlags.NonPublic | BindingFlags.Static),
                    postfix: typeof(HarmonyImpl).GetMethod("Postfix_DamageReceiver_TakeDamage", BindingFlags.NonPublic | BindingFlags.Static));

                // 5. AbstractPlatformingLevelEnemy.OnParry(AbstractPlayerController) -> instant Run & Gun pink parry kill sync
                count += TryPatch(
                    typeof(AbstractPlatformingLevelEnemy).GetMethod("OnParry", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new Type[] { typeof(AbstractPlayerController) }, null),
                    postfix: typeof(HarmonyImpl).GetMethod("Postfix_PlatformingEnemy_OnParry", BindingFlags.NonPublic | BindingFlags.Static));

                // 6. SceneLoader.LoadScene / LoadLevel / ReloadLevel -> instant frame-0 scene transition notification
                count += TryPatch(
                    typeof(SceneLoader).GetMethod("LoadScene", BindingFlags.Public | BindingFlags.Static, null, new Type[] { typeof(string), typeof(SceneLoader.Transition), typeof(SceneLoader.Transition), typeof(SceneLoader.Icon), typeof(SceneLoader.Context) }, null),
                    prefix: typeof(HarmonyImpl).GetMethod("Prefix_SceneLoader_LoadSceneString", BindingFlags.NonPublic | BindingFlags.Static));
                count += TryPatch(
                    typeof(SceneLoader).GetMethod("LoadScene", BindingFlags.Public | BindingFlags.Static, null, new Type[] { typeof(Scenes), typeof(SceneLoader.Transition), typeof(SceneLoader.Transition), typeof(SceneLoader.Icon), typeof(SceneLoader.Context) }, null),
                    prefix: typeof(HarmonyImpl).GetMethod("Prefix_SceneLoader_LoadSceneEnum", BindingFlags.NonPublic | BindingFlags.Static));
                count += TryPatch(
                    typeof(SceneLoader).GetMethod("LoadLevel", BindingFlags.Public | BindingFlags.Static, null, new Type[] { typeof(Levels), typeof(SceneLoader.Transition), typeof(SceneLoader.Icon), typeof(SceneLoader.Context) }, null),
                    prefix: typeof(HarmonyImpl).GetMethod("Prefix_SceneLoader_LoadLevel", BindingFlags.NonPublic | BindingFlags.Static));
                count += TryPatch(
                    typeof(SceneLoader).GetMethod("ReloadLevel", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null),
                    prefix: typeof(HarmonyImpl).GetMethod("Prefix_SceneLoader_ReloadLevel", BindingFlags.NonPublic | BindingFlags.Static));

                // 7. SlotSelectScreen (Native Main Menu "Online Co-op" submenu)
                if (CoopConfig.EnableMainMenuCoop)
                {
                    count += TryPatch(
                        typeof(SlotSelectScreen).GetMethod("Start", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance),
                        postfix: typeof(HarmonyImpl).GetMethod("Postfix_SlotSelectScreen_Start", BindingFlags.NonPublic | BindingFlags.Static));
                    count += TryPatch(
                        typeof(SlotSelectScreen).GetMethod("UpdateMainMenu", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance),
                        prefix: typeof(HarmonyImpl).GetMethod("Prefix_SlotSelectScreen_UpdateMainMenu", BindingFlags.NonPublic | BindingFlags.Static));
                }

                return count;
            }

            private static int TryPatch(MethodBase target, MethodInfo prefix = null, MethodInfo postfix = null, MethodInfo transpiler = null)
            {
                if (target == null || _harmony == null)
                    return 0;

                try
                {
                    _harmony.Patch(
                        target,
                        prefix != null ? new HarmonyMethod(prefix) : null,
                        postfix != null ? new HarmonyMethod(postfix) : null,
                        transpiler != null ? new HarmonyMethod(transpiler) : null);
                    return 1;
                }
                catch (Exception ex)
                {
                    CupheadCoopBootstrapper.Log("[CoopDiag] Harmony skipped patch for " + target.DeclaringType.Name + "." + target.Name + ": " + ex.Message);
                    return 0;
                }
            }

            public static int TranspileBossPrefix(string bossPrefix)
            {
                if (_harmony == null || _transpilerMethod == null || string.IsNullOrEmpty(bossPrefix))
                    return 0;
                if (_transpiledPrefixes.Contains(bossPrefix))
                    return 0;
                _transpiledPrefixes.Add(bossPrefix);

                int patchedCount = 0;
                Assembly gameAsm = typeof(Level).Assembly;
                Type[] allTypes;
                try
                {
                    allTypes = gameAsm.GetTypes();
                }
                catch (ReflectionTypeLoadException rtle)
                {
                    allTypes = rtle.Types;
                }
                if (allTypes == null)
                    return 0;

                BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                for (int i = 0; i < allTypes.Length; i++)
                {
                    Type t = allTypes[i];
                    if (t == null || t.IsInterface || t.IsGenericTypeDefinition)
                        continue;

                    bool matchesPrefix = t.Name.StartsWith(bossPrefix, StringComparison.Ordinal)
                        || (t.DeclaringType != null && t.FullName != null && t.FullName.StartsWith(bossPrefix, StringComparison.Ordinal));
                    if (!matchesPrefix)
                        continue;

                    MethodInfo[] methods = t.GetMethods(flags);
                    for (int mIdx = 0; mIdx < methods.Length; mIdx++)
                    {
                        MethodInfo m = methods[mIdx];
                        if (m == null || m.IsAbstract || m.IsGenericMethod || m.IsGenericMethodDefinition)
                            continue;
                        if (_transpiledMethods.Contains(m))
                            continue;

                        try
                        {
                            if (m.GetMethodBody() == null)
                                continue;

                            List<CodeInstruction> instructions = PatchProcessor.GetOriginalInstructions(m, null);
                            if (instructions == null || instructions.Count == 0)
                                continue;

                            bool usesUnityRandom = false;
                            for (int k = 0; k < instructions.Count; k++)
                            {
                                CodeInstruction ci = instructions[k];
                                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt)
                                    continue;
                                object op = ci.operand;
                                if (op == null)
                                    continue;
                                if (Equals(op, _randRangeFloat) || Equals(op, _randRangeInt) || Equals(op, _randGetValue))
                                {
                                    usesUnityRandom = true;
                                    break;
                                }
                            }

                            if (!usesUnityRandom)
                                continue;

                            _harmony.Patch(m, null, null, new HarmonyMethod(_transpilerMethod));
                            _transpiledMethods.Add(m);
                            patchedCount++;
                        }
                        catch (Exception ex)
                        {
                            CupheadCoopBootstrapper.LogDebug("[CoopDiag] Harmony transpile skip " + t.FullName + "." + m.Name + ": " + ex.Message);
                        }
                    }
                }

                return patchedCount;
            }

            public static void Uninstall()
            {
                if (_harmony != null)
                {
                    _harmony.UnpatchAll(HarmonyId);
                    _harmony = null;
                }
                _transpiledPrefixes.Clear();
                _transpiledMethods.Clear();
            }

            private static IEnumerable<CodeInstruction> TranspileRandomCalls(IEnumerable<CodeInstruction> instructions)
            {
                foreach (CodeInstruction ci in instructions)
                {
                    if (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                    {
                        object op = ci.operand;
                        if (op != null)
                        {
                            if (_randRangeFloat != null && Equals(op, _randRangeFloat) && _coopRangeFloat != null)
                            {
                                ci.opcode = OpCodes.Call;
                                ci.operand = _coopRangeFloat;
                            }
                            else if (_randRangeInt != null && Equals(op, _randRangeInt) && _coopRangeInt != null)
                            {
                                ci.opcode = OpCodes.Call;
                                ci.operand = _coopRangeInt;
                            }
                            else if (_randGetValue != null && Equals(op, _randGetValue) && _coopValue != null)
                            {
                                ci.opcode = OpCodes.Call;
                                ci.operand = _coopValue;
                            }
                        }
                    }
                    yield return ci;
                }
            }

            // ---- Core Harmony Prefixes & Postfixes ----

            private static bool Prefix_Rand_Bool(ref bool __result)
            {
                if (!CoopBossRng.IsActive)
                    return true;
                __result = CoopBossRng.NextBool();
                return false;
            }

            private static bool Prefix_Rand_PosOrNeg(ref int __result)
            {
                if (!CoopBossRng.IsActive)
                    return true;
                __result = CoopBossRng.NextPosOrNeg();
                return false;
            }

            private static bool Prefix_MinMax_RandomFloat(MinMax __instance, ref float __result)
            {
                if (!CoopBossRng.IsActive || __instance == null)
                    return true;
                __result = CoopBossRng.RangeFloat(__instance.min, __instance.max);
                return false;
            }

            private static bool Prefix_MinMax_RandomInt(MinMax __instance, ref int __result)
            {
                if (!CoopBossRng.IsActive || __instance == null)
                    return true;
                __result = CoopBossRng.RangeInt((int)__instance.min, (int)__instance.max);
                return false;
            }

            private static bool Prefix_PlayerManager_GetNext(ref AbstractPlayerController __result)
            {
                if (!CoopBossRng.IsActive || !PlayerManager.Multiplayer)
                    return true;
                AbstractPlayerController picked = CoopBossRng.PickDeterministicPlayer(false);
                if (picked == null)
                    return true;
                __result = picked;
                return false;
            }

            private static bool Prefix_PlayerManager_GetRandom(ref AbstractPlayerController __result)
            {
                if (!CoopBossRng.IsActive || !PlayerManager.Multiplayer)
                    return true;
                AbstractPlayerController picked = CoopBossRng.PickDeterministicPlayer(true);
                if (picked == null)
                    return true;
                __result = picked;
                return false;
            }

            private static void Postfix_DamageReceiver_Awake(DamageReceiver __instance)
            {
                try
                {
                    if (__instance != null && CoopModManager.Instance != null && CoopModManager.Instance.Sync != null)
                    {
                        CoopModManager.Instance.Sync.OnHarmonyEnemyReceiverAwake(__instance);
                    }
                }
                catch { }
            }

            private static void Prefix_DamageReceiver_TakeDamage(DamageReceiver __instance, DamageDealer.DamageInfo info, out bool __state)
            {
                __state = false;
                try
                {
                    if (__instance != null && __instance.enabled && __instance.type == DamageReceiver.Type.Enemy && info != null
                        && CoopModManager.Instance != null && CoopModManager.Instance.Sync != null)
                    {
                        CoopModManager.Instance.Sync.OnHarmonyBeforeEnemyTakeDamage(__instance, info);
                        __state = true;
                    }
                }
                catch { }
            }

            private static void Postfix_DamageReceiver_TakeDamage(DamageReceiver __instance, DamageDealer.DamageInfo info, bool __state)
            {
                if (!__state)
                    return;
                try
                {
                    if (__instance != null && info != null && CoopModManager.Instance != null && CoopModManager.Instance.Sync != null)
                    {
                        CoopModManager.Instance.Sync.OnHarmonyAfterEnemyTakeDamage(__instance, info);
                    }
                }
                catch { }
            }

            private static void Postfix_PlatformingEnemy_OnParry(AbstractPlatformingLevelEnemy __instance, AbstractPlayerController player)
            {
                try
                {
                    if (__instance != null && CoopModManager.Instance != null && CoopModManager.Instance.Sync != null)
                    {
                        CoopModManager.Instance.Sync.OnHarmonyPlatformingEnemyParried(__instance, player);
                    }
                }
                catch { }
            }

            private static void Prefix_SceneLoader_LoadSceneString(string sceneName)
            {
                try
                {
                    if (!string.IsNullOrEmpty(sceneName) && CoopModManager.Instance != null && CoopModManager.Instance.Sync != null)
                    {
                        CoopModManager.Instance.Sync.OnHarmonySceneLoadStarted(sceneName);
                    }
                }
                catch { }
            }

            private static void Prefix_SceneLoader_LoadSceneEnum(Scenes scene)
            {
                try
                {
                    if (CoopModManager.Instance != null && CoopModManager.Instance.Sync != null)
                    {
                        CoopModManager.Instance.Sync.OnHarmonySceneLoadStarted(scene.ToString());
                    }
                }
                catch { }
            }

            private static void Prefix_SceneLoader_LoadLevel(Levels level)
            {
                try
                {
                    if (CoopModManager.Instance != null && CoopModManager.Instance.Sync != null)
                    {
                        CoopModManager.Instance.Sync.OnHarmonySceneLoadStarted(Level.GetLevelName(level));
                    }
                }
                catch { }
            }

            private static void Prefix_SceneLoader_ReloadLevel()
            {
                try
                {
                    if (CoopModManager.Instance != null && CoopModManager.Instance.Sync != null)
                    {
                        CoopModManager.Instance.Sync.OnHarmonySceneLoadStarted(SceneLoader.SceneName ?? string.Empty);
                    }
                }
                catch { }
            }

            private static void Postfix_SlotSelectScreen_Start(SlotSelectScreen __instance)
            {
                try
                {
                    CoopMainMenuUi.OnSlotSelectStart(__instance);
                }
                catch (Exception ex)
                {
                    CupheadCoopBootstrapper.Log("[CoopDiag] CoopMainMenuUi.OnSlotSelectStart error: " + ex.Message);
                }
            }

            private static bool Prefix_SlotSelectScreen_UpdateMainMenu(SlotSelectScreen __instance)
            {
                try
                {
                    return CoopMainMenuUi.OnSlotSelectUpdateMainMenu(__instance);
                }
                catch (Exception ex)
                {
                    CupheadCoopBootstrapper.Log("[CoopDiag] CoopMainMenuUi.UpdateMainMenu error: " + ex.Message);
                    return true;
                }
            }
        }
    }
}
