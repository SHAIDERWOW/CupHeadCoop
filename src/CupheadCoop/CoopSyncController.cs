using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using Rewired;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CupheadCoop
{
    public class CoopSyncController
    {
        private readonly CoopNetworkTransport _transport;
        private CoopOnlineInterface _onlineWrapper;

        private uint _localTick;
        private uint _sessionEpoch = 1;
        private int _currentRngSeed = 1337;
        private string _lastSyncedScene = string.Empty;
        private int _sceneLoadSequence = 1;
        private int _lastReceivedSceneLoadSeq = -1;

        private Level _hookedLevel;
        private int _lastHookedLevelInstanceId;
        private AbstractPlayerController _hookedLocalPlayer;
        private float _lastSentBossDamage;
        private float _lastSentBossPropertiesHp = -1f;
        private bool _applyingRemoteSceneLoad;
        private bool _applyingRemoteWeaponAction;
        private bool _applyingRemoteDeath;
        private bool _wasLocalShooting;
        private bool _wasRemoteParrying;
        private bool _wasRemotePlaneShrunk;
        private bool _wasRemotePlaneShooting;
        private int _lastSentPlaneWeaponId;

        // Real-time Loadout & Inventory tracking
        private int _lastSentPrimaryWep;
        private int _lastSentSecondaryWep;
        private int _lastSentSuper;
        private int _lastSentCharm;
        private int _lastSyncedInventoryCount = -1;
        private bool _lastDjimmiState;

        // 1. LevelReadyGate state (v1.3.5 strict 2-phase barrier, zero echo storm)
        private bool _waitingAtLevelReadyGate;
        private bool _gatePausedGameplay;
        private int _levelReadyGateLevelId = -1;
        private int _levelReadyGateSeq = -1;
        private int _remoteReadyForLevelId = -1;
        private int _remoteReadyForSeq = -1;
        private bool _levelReadyGoSentForCurrentSeq;
        private int _syncedRngForLevelInstanceId;
        private int _levelReadySentCountForCurrentLevel;
        private int _rngSyncCountForCurrentLevel;
        private float _levelReadyGateStartTime;
        private float _nextLevelReadyBroadcastTime;

        // 2. PauseSync state
        private bool _applyingRemotePause;
        private bool _isPausedByPauseSync;
        private bool _wasLocalPauseGuiOpen;
        private LevelPauseGUI _hookedPauseGui;

        // 3. SceneRequestSync state (Guest-initiated Retry / ExitToMap / Level Entry)
        private bool _wasSceneLoaderLoading;
        private string _lastClientRequestedScene = string.Empty;
        private float _lastClientRequestTime = -100f;
        private bool _clientInitiatedReload;
        private float _clientInitiatedReloadTime = -100f;
        private float _ignoreClientSceneRequestUntilTime = -100f;
        private bool _hasEnteredGameplayScene;

        // 4. WorldSaveMirror + Dialoguer in-RAM state (protects Client disk saves)
        private ushort _nextMirrorId = 1;
        private ushort _receivingMirrorId;
        private byte _receivingMirrorSlot;
        private ushort _receivingMirrorTotalChunks;
        private byte[][] _receivingMirrorChunks;
        private int _receivingMirrorReceivedCount;
        private bool _clientOriginalSavesBackedUp;
        private readonly string[] _clientOriginalSavesJson = new string[3];
        private int _clientOriginalSlotIndex;
        private string _clientOriginalDialoguerXml = string.Empty;
        private int _worldSaveMirrorsAppliedCount;

        // 5. 3-Way Handshake + Version Check + DLC Guard state
        private bool _handshakeCompleted;
        private bool _remoteHasDlc = true;
        private string _remoteModVersion = string.Empty;
        private string _lastDlcWarning = string.Empty;
        private string _lastVersionMismatchError = string.Empty;
        public static bool ForceSimulateNoDlcForTest { get; set; }

        // 8. LevelOutcomeSync (Knockout Gate + Boss AbstractLevelProperties reflection cache)
        private Level _cachedBossPropsLevel;
        private object _cachedBossProps;
        private PropertyInfo _bossCurrentHealthProp;
        private FieldInfo _bossCurrentHealthBackingField;
        private FieldInfo _bossTotalHealthField;
        private MethodInfo _bossDealDamageMethod;
        private MethodInfo _bossGetNextStateHealthTriggerMethod;
        private MethodInfo _bossWinInstantlyMethod;
        private FieldInfo _bossStateIndexField;
        private FieldInfo _bossStatesArrayField;
        private FieldInfo _bossOnStateChangeField;
        private FieldInfo _bossStateHealthTriggerField;
        private float _lastHostBossCurrentHealth = -1f;
        private int _lastHostBossStateIndex;
        private bool _hostConfirmedLevelWin;
        private bool _preGateBossHpActive;
        private float _preGateSavedBossHp;
        private float _preGateLiftedBossHp;
        private float _preGateMinAllowedBossHp;
        private Component _preGateSubHpOwner;
        private float _preGateSavedSubHp;
        private float _preGateLiftedSubHp;

        // 9. Retry Stale-Death Guard & Spirit Self-Healing (v1.3.0)
        private float _ignoreRemoteDeathUntilTime;
        private int _consecutiveRemoteAlivePacketsWhileDead;

        // 10. Mausoleum Sync State (v1.3.0)
        private int _hookedMausoleumInstanceId;
        private bool _sentMausoleumLose;
        private readonly HashSet<int> _parriedMausoleumGhostIds = new HashSet<int>();

        // 11. Map Level Select / Difficulty UI Sync State (v1.3.0 / v1.3.2)
        private bool _applyingRemoteMapStartUi;
        private bool _isRemoteMapStartUiOpen;
        private byte _remoteMapStartUiKind;
        private bool _wasLocalMapStartUiOpen;
        private byte _lastSentMapStartUiKind;
        private string _lastSentMapStartLevel = string.Empty;
        private int _lastSentMapStartDiff = -1;
        private int _lastSentMapStartCursor = -1;
        private float _ignoreLocalMapStartUiOpenUntilTime = -100f;

        // 12. Dialogue Sync State (v1.3.2 - Issue #1 & #5)
        private bool _applyingRemoteDialogue;
        private readonly HashSet<int> _activeDialogueInstanceIds = new HashSet<int>();
        private readonly Dictionary<int, float> _dialogueStartTimeByInstanceId = new Dictionary<int, float>();

        // 13. Map Equip Menu Sync State (v1.3.2 - Issue #8)
        private bool _applyingRemoteEquipMenu;
        private bool _wasLocalEquipMenuOpen;
        private bool _isRemoteEquipMenuOpen;
        private float _ignoreLocalEquipMenuUntilTime = -100f;
        private byte _lastSentEquipSide = 255;
        private byte _lastSentEquipBack = 255;
        private byte _lastSentEquipSlot = 255;
        private int _lastSentEquipFrontIdx = -1;
        private int _lastSentEquipBackIdx = -1;
        private bool _lastSentEquipReady;

        // 14. Shop Scene Co-Wait Sync State (v1.3.2 - Issue #11)
        private bool _applyingRemoteShopState;
        private byte _lastSentShopState = 255;
        private int _lastSentShopItemIdx = -1;
        private bool _lastSentShopExiting;

        // 15. Mausoleum Ghost & Enemy/Minion Sync State (v1.3.2 - Issue #5 & #10)
        private readonly Dictionary<int, MausoleumLevelGhostBase> _clientBoundMausoleumGhosts = new Dictionary<int, MausoleumLevelGhostBase>();
        private readonly HashSet<int> _startedSpawnerHashes = new HashSet<int>();
        private readonly HashSet<int> _endedSpawnerHashes = new HashSet<int>();
        private readonly Dictionary<int, float> _clientEnemyLastHostSeenTime = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _clientEnemySpawnGraceTime = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _hostEnemyLastKnownHp = new Dictionary<int, float>();
        private readonly Dictionary<int, Vector2> _hostEnemyLastKnownPos = new Dictionary<int, Vector2>();
        private readonly Dictionary<int, int> _hostEnemyLastKnownType = new Dictionary<int, int>();
        private readonly HashSet<int> _killedEnemyKeys = new HashSet<int>();
        private readonly Dictionary<int, float> _clientEnemyLastReportedHp = new Dictionary<int, float>();

        // 16. World Map Facing & Diagnostic Logging State (v1.3.2 - Issue #12 & Rich Logs)
        private sbyte _lastRemoteMapFacingX;
        private sbyte _lastRemoteMapFacingY = -1;
        private float _lastTetherLogTime = -100f;

        private struct CachedEnemyReceiverEntry
        {
            public DamageReceiver Receiver;
            public Component Owner;
            public int InstanceId;
            public int OwnerTypeHash;
            public byte InstanceOrder;
        }

        // 17. Authoritative Boss Entity Sync, Universal DamageReceiver Sync & Manual Resync (v1.3.3 - B3rrYBAd & drimbik)
        private bool _gateFrozeTimeScale;
        private bool _applyingRemoteEntityDamage;
        private readonly HashSet<int> _neutralizedRemoteProjectiles = new HashSet<int>();
        private readonly HashSet<int> _knownLocalProjectiles = new HashSet<int>();
        private readonly Dictionary<int, DamageReceiver> _hookedDamageReceivers = new Dictionary<int, DamageReceiver>();
        private readonly Dictionary<int, EntityDamageEntry> _pendingOutboundEntityDamage = new Dictionary<int, EntityDamageEntry>();
        private readonly Dictionary<int, float> _hostBossSubHpByInstance = new Dictionary<int, float>();
        private readonly Dictionary<int, int> _hostBossTypeByInstance = new Dictionary<int, int>();
        private readonly Dictionary<int, Vector2> _hostBossPosByInstance = new Dictionary<int, Vector2>();
        private readonly HashSet<int> _killedBossEntityInstances = new HashSet<int>();
        private string _lastSyncedBaronessPickedKey = string.Empty;
        private byte _lastSyncedVeggiesOnionState;
        private int _entityDamagePacketsAppliedCount;
        private int _bossEntitySnapshotsAppliedCount;
        private int _manualResyncCount;
        private float _lastRemoteWeaponActivityTime = -100f;
        private float _nextDialogueCacheRefreshTime;
        private DialogueInteractionPoint[] _cachedDialoguePoints;
        private PlatformingLevelEnemySpawner[] _cachedLevelSpawners;
        private readonly List<CachedEnemyReceiverEntry> _cachedEnemyReceivers = new List<CachedEnemyReceiverEntry>(32);
        private readonly Dictionary<int, CachedEnemyReceiverEntry> _cachedEnemyReceiverById = new Dictionary<int, CachedEnemyReceiverEntry>(32);
        private float _nextDamageMissRefreshTime;

        // 18. Guest Anti-Stutter, Entity Caching & Per-Frame Velocity Interpolation (v1.3.4 / v1.3.5)
        private AbstractPlatformingLevelEnemy[] _cachedPlatformingEnemies;
        private float _nextPlatEnemiesRefreshTime;
        private readonly List<MonoBehaviour> _cachedBossEntities = new List<MonoBehaviour>(16);
        private bool _bossEntitiesCachePopulated;
        private float _nextBossEntitiesRefreshTime;
        private uint _lastRemoteBossSyncTick;
        private VeggiesLevelCarrotHomingProjectile[] _cachedCarrotProjectiles;
        private float _nextCarrotProjectilesRefreshTime;
        private VeggiesLevelOnion _cachedVeggiesOnion;
        private float _nextVeggiesOnionRefreshTime;
        private readonly List<MonoBehaviour> _scratchBossEntities = new List<MonoBehaviour>(16);
        private readonly List<BossEntitySyncEntry> _scratchBossSyncEntries = new List<BossEntitySyncEntry>(18);
        private readonly HashSet<int> _scratchIntSetA = new HashSet<int>();
        private readonly List<int> _scratchIntList = new List<int>(16);
        private readonly List<AbstractCollidableObject> _scratchAuxEnemies = new List<AbstractCollidableObject>(12);
        private readonly List<EnemySyncEntry> _scratchEnemySyncEntries = new List<EnemySyncEntry>(30);
        private MausoleumLevelGhostBase[] _cachedMausoleumGhosts;
        private float _nextMausoleumGhostsRefreshTime;
        private float _nextMapBoatmanCheckTime;
        private float _nextPauseGuiLookupTime;
        private LevelCoin[] _cachedLevelCoins;
        private float _lastAnyPlayerDeadTime = -100f;
        private readonly Dictionary<int, Vector3> _clientEnemySmoothTargets = new Dictionary<int, Vector3>();
        private bool _hasPrevLocalLevelPos;
        private Vector2 _prevLocalLevelPos;
        private float _prevLocalLevelPosTime;
        private uint _lastRemotePlayerTick;
        private bool _hasRemoteLevelTarget;
        private Vector3 _remoteLevelTargetPos;
        private Vector2 _remoteLevelTargetVel;
        private float _lastRemoteStatePacketTime;
        private bool _hasRemoteMapTarget;
        private Vector3 _remoteMapTargetPos;
        private Vector2 _remoteMapTargetVel;
        private float _lastRemoteMapPacketTime;
        private int _consecutiveRemoteNotShootingPackets;
        private int _lastSyncedRemoteHealth = -1;
        private static bool _cachedDlcEnabled;
        private static float _nextDlcCheckTime;
        private static readonly Dictionary<Type, int> _typeNameHashCache = new Dictionary<Type, int>();

        // Cached 60Hz reflection handles & pre-boxed values (eliminates Unity 2017 Boehm GC allocations per tick)
        private static readonly object BoxedTrue = true;
        private static readonly object BoxedFalse = false;
        private static readonly object BoxedZeroFloat = 0f;
        private static readonly object[] BoxedTrueArgArray = new object[] { true };
        private static FieldInfo _playerSlotsField;
        private static FieldInfo _slotJoinStateField;
        private static FieldInfo _slotCtrlStateField;
        private static FieldInfo _slotCanJoinField;
        private static FieldInfo _slotPromptField;
        private static object _boxedSlotJoined;
        private static object _boxedSlotController;
        private static FieldInfo _playerInputActionsBf;
        private static FieldInfo _playerManagerCurrentIdField;
        private static FieldInfo _statsHardInvincField;
        private static FieldInfo _statsHealthMaxBf;
        private static FieldInfo _statsHealthBf;
        private static MethodInfo _statsOnHealthChangedMethod;
        private static FieldInfo _statsSuperMeterBf;
        private static MethodInfo _statsOnSuperChangedMethod;
        private static FieldInfo _lvlWepAllowInputField;
        private static FieldInfo _lvlWepCurrentField;
        private static MethodInfo _lvlWepUpdateAimMethod;
        private static MethodInfo _lvlWepStartBasicMethod;
        private static MethodInfo _lvlWepEndBasicMethod;
        private static FieldInfo _planeWepCurrentField;
        private static PropertyInfo _planeWepStatesProp;
        private static MethodInfo _planeWepStartMethod;
        private static PropertyInfo _planeWepStateProp;
        private static object _boxedPlaneWepReady;
        private static MethodInfo _planeWepSwitchMethod;
        private static MethodInfo _planeWepStartBasicMethod;
        private static MethodInfo _planeWepEndBasicMethod;
        private static FieldInfo _planeWepSuperField;
        private static FieldInfo _planeWepChaliceSuperField;
        private static FieldInfo _planeAnimShrinkStateField;
        private static FieldInfo _arcExplosionDealerField;
        private static FieldInfo _exploderExplosionDealerField;
        private static FieldInfo _exploderExplosionWeaponField;
        private static FieldInfo _abstractLvlWepPlayerField;
        private static FieldInfo _planeBombExplosionDealerField;
        private static readonly Dictionary<Type, FieldInfo> _superDealerFieldCache = new Dictionary<Type, FieldInfo>();
        private static FieldInfo _platEnemyHpBf;
        private static FieldInfo _platEnemyStartedBf;
        private static MethodInfo _platEnemyDieMethod;
        private static MethodInfo _platEnemyOnStartMethod;
        private static FieldInfo _carrotHpField;
        private static MethodInfo _carrotDieMethod;
        private static FieldInfo _spawnerStartedField;
        private static FieldInfo _spawnerEndedField;
        private static MethodInfo _spawnerStartMethod;
        private static MethodInfo _spawnerEndMethod;
        private static FieldInfo _pdInventoriesField;
        private static FieldInfo _invsP1Field;
        private static FieldInfo _invsP2Field;
        private static FieldInfo _invWepsField;
        private static FieldInfo _invSupsField;
        private static FieldInfo _invChmsField;
        private static FieldInfo _dlgConvActiveField;
        private static FieldInfo _dlgP1PosField;
        private static FieldInfo _dlgP2PosField;
        private static FieldInfo _robotPartHealthArrField;
        private static FieldInfo _robotPartCurrentField;
        private static FieldInfo _damageReceiverOnDamageTakenField;
        private static FieldInfo _levelTimelineBf;
        private static FieldInfo _baronessPropsField;
        private static FieldInfo _motorGroundedBf;
        private static FieldInfo _motorLockedBf;
        private static FieldInfo _motorParryingBf;
        private static FieldInfo _motorLookBf;
        private static FieldInfo _motorTrueLookBf;
        private static FieldInfo _motorMoveBf;
        private static FieldInfo _motorDashMgrField;
        private static MethodInfo _motorClearParentMethod;
        private static FieldInfo _dashMgrStateField;
        private static FieldInfo _dashMgrDirField;
        private static object _boxedDashReady;
        private static object _boxedDashActive;
        private static bool _fastReflectionInitialized;

        private static readonly Dictionary<Type, FieldInfo> _subHpFieldCache = new Dictionary<Type, FieldInfo>();
        private static readonly Dictionary<Type, MethodInfo> _dieMethodCache = new Dictionary<Type, MethodInfo>();
        private static readonly Dictionary<Type, FieldInfo> _deadBoolFieldCache = new Dictionary<Type, FieldInfo>();
        private static FieldInfo _projDamageField;
        private static FieldInfo _projDealerField;

        // DeathEffect & LevelCoin & KingDice tracking
        private readonly HashSet<int> _processedDeathEffects = new HashSet<int>();
        private readonly HashSet<int> _syncedCoinHashes = new HashSet<int>();
        private int _lastSyncedDiceInstanceId;
        private bool _sentKingDiceBoardInit;

        // Map post-win unstick & deferred obstacle refresh tracking
        private int _lastTrackedMapInstanceId;
        private float _mapSceneEnteredTime;
        private bool _pendingMapObstacleRefresh;

        private static readonly BindingFlags AllFlags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        public uint LocalTick { get { return _localTick; } }
        public int CurrentRngSeed { get { return _currentRngSeed; } }
        public int SceneLoadSequence { get { return _sceneLoadSequence; } }
        public int LevelReadySentCountForCurrentLevel { get { return _levelReadySentCountForCurrentLevel; } }
        public int RngSyncCountForCurrentLevel { get { return _rngSyncCountForCurrentLevel; } }
        public CoopOnlineInterface OnlineWrapper { get { return _onlineWrapper; } }
        public bool HandshakeCompleted { get { return _handshakeCompleted; } }
        public bool BothPlayersHaveDlc { get { return IsLocalDlcEnabled() && _remoteHasDlc; } }
        public string LastDlcWarning { get { return _lastDlcWarning; } }
        public string LastVersionMismatchError { get { return _lastVersionMismatchError; } }
        public bool IsWaitingAtLevelReadyGate { get { return _waitingAtLevelReadyGate; } }
        public bool IsPausedByPauseSync { get { return _isPausedByPauseSync; } }
        public int WorldSaveMirrorsAppliedCount { get { return _worldSaveMirrorsAppliedCount; } }
        public bool HostConfirmedLevelWin { get { return _hostConfirmedLevelWin; } }
        public bool IsRemoteDeathCurrentlyIgnored { get { return _waitingAtLevelReadyGate || Time.unscaledTime < _ignoreRemoteDeathUntilTime; } }
        public bool IsRemoteMapStartUiOpen { get { return _isRemoteMapStartUiOpen; } }
        public bool GateFrozeTimeScale { get { return _gateFrozeTimeScale; } }
        public int EntityDamagePacketsAppliedCount { get { return _entityDamagePacketsAppliedCount; } }
        public int BossEntitySnapshotsAppliedCount { get { return _bossEntitySnapshotsAppliedCount; } }
        public int ManualResyncCount { get { return _manualResyncCount; } }

        /// <summary>
        /// Masks any 32-bit integer seed into [1..0x007FFFFF] (23-bit positive odd integer) so it never
        /// overflows Math.Abs(int.MinValue), is never zero, and round-trips through IEEE 754 float with 0 bit loss.
        /// </summary>
        public static int NormalizeRngSeed(int seed)
        {
            return (seed & 0x007FFFFF) | 1;
        }

        private static void ResetSceneEndTransitionDelay()
        {
            try
            {
                SceneLoader.EndTransitionDelay = 0f;
            }
            catch { }
        }

        public void SetIgnoreRemoteDeathWindow(float durationSeconds)
        {
            _ignoreRemoteDeathUntilTime = Time.unscaledTime + Mathf.Max(0f, durationSeconds);
            _consecutiveRemoteAlivePacketsWhileDead = 0;
        }

        public CoopSyncController(CoopNetworkTransport transport)
        {
            _transport = transport;
            _transport.OnPeerConnected += OnPeerConnected;
            _transport.OnPeerDisconnected += OnPeerDisconnected;
            _transport.OnPacketReceived += OnPacketReceived;
        }

        private static void EnsureFastReflectionHandles()
        {
            if (_fastReflectionInitialized)
                return;
            _fastReflectionInitialized = true;

            try
            {
                _playerSlotsField = typeof(PlayerManager).GetField("playerSlots", AllFlags);
                if (_playerSlotsField != null)
                {
                    Type slotType = _playerSlotsField.FieldType.GetElementType();
                    if (slotType != null)
                    {
                        _slotJoinStateField = slotType.GetField("joinState", AllFlags);
                        _slotCtrlStateField = slotType.GetField("controllerState", AllFlags);
                        _slotCanJoinField = slotType.GetField("canJoin", AllFlags);
                        _slotPromptField = slotType.GetField("promptBeforeJoin", AllFlags);
                        if (_slotJoinStateField != null)
                            _boxedSlotJoined = Enum.ToObject(_slotJoinStateField.FieldType, 3);
                        if (_slotCtrlStateField != null)
                            _boxedSlotController = Enum.ToObject(_slotCtrlStateField.FieldType, 1);
                    }
                }

                _playerInputActionsBf = typeof(PlayerInput).GetField("<actions>k__BackingField", AllFlags);
                _playerManagerCurrentIdField = typeof(PlayerManager).GetField("currentId", AllFlags);
                _statsHardInvincField = typeof(PlayerStatsManager).GetField("hardInvincibility", AllFlags);
                _statsHealthMaxBf = typeof(PlayerStatsManager).GetField("<HealthMax>k__BackingField", AllFlags);
                _statsHealthBf = typeof(PlayerStatsManager).GetField("<Health>k__BackingField", AllFlags);
                _statsOnHealthChangedMethod = typeof(PlayerStatsManager).GetMethod("OnHealthChanged", AllFlags, null, Type.EmptyTypes, null);
                _statsSuperMeterBf = typeof(PlayerStatsManager).GetField("<SuperMeter>k__BackingField", AllFlags);
                _statsOnSuperChangedMethod = typeof(PlayerStatsManager).GetMethod("OnSuperChanged", AllFlags);

                _lvlWepAllowInputField = typeof(LevelPlayerWeaponManager).GetField("allowInput", AllFlags);
                _lvlWepCurrentField = typeof(LevelPlayerWeaponManager).GetField("currentWeapon", AllFlags);
                _lvlWepUpdateAimMethod = typeof(LevelPlayerWeaponManager).GetMethod("UpdateAim", AllFlags);
                _lvlWepStartBasicMethod = typeof(LevelPlayerWeaponManager).GetMethod("StartBasic", AllFlags);
                _lvlWepEndBasicMethod = typeof(LevelPlayerWeaponManager).GetMethod("EndBasic", AllFlags);

                _planeWepCurrentField = typeof(PlanePlayerWeaponManager).GetField("currentWeapon", AllFlags);
                _planeWepStatesProp = typeof(PlanePlayerWeaponManager).GetProperty("states", AllFlags);
                _planeWepStartMethod = typeof(PlanePlayerWeaponManager).GetMethod("Start", AllFlags);
                _planeWepStateProp = typeof(PlanePlayerWeaponManager).GetProperty("state", AllFlags);
                if (_planeWepStateProp != null)
                    _boxedPlaneWepReady = Enum.ToObject(_planeWepStateProp.PropertyType, 1);
                _planeWepSwitchMethod = typeof(PlanePlayerWeaponManager).GetMethod("SwitchWeapon", AllFlags);
                _planeWepStartBasicMethod = typeof(PlanePlayerWeaponManager).GetMethod("StartBasic", AllFlags);
                _planeWepEndBasicMethod = typeof(PlanePlayerWeaponManager).GetMethod("EndBasic", AllFlags);
                _planeWepSuperField = typeof(PlanePlayerWeaponManager).GetField("super", AllFlags);
                _planeWepChaliceSuperField = typeof(PlanePlayerWeaponManager).GetField("chaliceSuper", AllFlags);
                _planeAnimShrinkStateField = typeof(PlanePlayerAnimationController).GetField("<ShrinkState>k__BackingField", AllFlags);

                _arcExplosionDealerField = typeof(WeaponArcProjectileExplosion).GetField("damageDealer", AllFlags);
                _exploderExplosionDealerField = typeof(WeaponExploderProjectileExplosion).GetField("damageDealer", AllFlags);
                _exploderExplosionWeaponField = typeof(WeaponExploderProjectileExplosion).GetField("weapon", AllFlags);
                _abstractLvlWepPlayerField = typeof(AbstractLevelWeapon).GetField("player", AllFlags);
                _planeBombExplosionDealerField = typeof(PlaneWeaponBombExplosion).GetField("damageDealer", AllFlags);

                _platEnemyHpBf = typeof(AbstractPlatformingLevelEnemy).GetField("<Health>k__BackingField", AllFlags);
                _platEnemyStartedBf = typeof(AbstractPlatformingLevelEnemy).GetField("<_started>k__BackingField", AllFlags);
                _platEnemyDieMethod = typeof(AbstractPlatformingLevelEnemy).GetMethod("Die", AllFlags);
                _platEnemyOnStartMethod = typeof(AbstractPlatformingLevelEnemy).GetMethod("OnStart", AllFlags);
                _carrotHpField = typeof(VeggiesLevelCarrotHomingProjectile).GetField("health", AllFlags);
                _carrotDieMethod = typeof(VeggiesLevelCarrotHomingProjectile).GetMethod("Die", AllFlags);
                _spawnerStartedField = typeof(PlatformingLevelEnemySpawner).GetField("started", AllFlags);
                _spawnerEndedField = typeof(PlatformingLevelEnemySpawner).GetField("ended", AllFlags);
                _spawnerStartMethod = typeof(PlatformingLevelEnemySpawner).GetMethod("StartSpawning", AllFlags);
                _spawnerEndMethod = typeof(PlatformingLevelEnemySpawner).GetMethod("EndSpawning", AllFlags);

                _pdInventoriesField = typeof(PlayerData).GetField("inventories", AllFlags);
                if (_pdInventoriesField != null)
                {
                    Type invsType = _pdInventoriesField.FieldType;
                    _invsP1Field = invsType.GetField("playerOne", AllFlags);
                    _invsP2Field = invsType.GetField("playerTwo", AllFlags);
                    if (_invsP1Field != null)
                    {
                        Type invType = _invsP1Field.FieldType;
                        _invWepsField = invType.GetField("_weapons", AllFlags);
                        _invSupsField = invType.GetField("_supers", AllFlags);
                        _invChmsField = invType.GetField("_charms", AllFlags);
                    }
                }

                _dlgConvActiveField = typeof(DialogueInteractionPoint).GetField("conversationIsActive", AllFlags);
                _dlgP1PosField = typeof(DialogueInteractionPoint).GetField("playerOneDialoguePosition", AllFlags);
                _dlgP2PosField = typeof(DialogueInteractionPoint).GetField("playerTwoDialoguePosition", AllFlags);

                _robotPartHealthArrField = typeof(RobotLevelRobotBodyPart).GetField("currentHealth", AllFlags);
                _robotPartCurrentField = typeof(RobotLevelRobotBodyPart).GetField("current", AllFlags);
                _damageReceiverOnDamageTakenField = typeof(DamageReceiver).GetField("OnDamageTaken", AllFlags);
                _levelTimelineBf = typeof(Level).GetField("<timeline>k__BackingField", AllFlags);
                _baronessPropsField = typeof(BaronessLevel).GetField("properties", AllFlags);

                _motorGroundedBf = typeof(LevelPlayerMotor).GetField("<Grounded>k__BackingField", AllFlags);
                _motorLockedBf = typeof(LevelPlayerMotor).GetField("<Locked>k__BackingField", AllFlags);
                _motorParryingBf = typeof(LevelPlayerMotor).GetField("<Parrying>k__BackingField", AllFlags);
                _motorLookBf = typeof(LevelPlayerMotor).GetField("<LookDirection>k__BackingField", AllFlags);
                _motorTrueLookBf = typeof(LevelPlayerMotor).GetField("<TrueLookDirection>k__BackingField", AllFlags);
                _motorMoveBf = typeof(LevelPlayerMotor).GetField("<MoveDirection>k__BackingField", AllFlags);
                _motorClearParentMethod = typeof(LevelPlayerMotor).GetMethod("ClearParent", AllFlags);
                _motorDashMgrField = typeof(LevelPlayerMotor).GetField("dashManager", AllFlags);
                if (_motorDashMgrField != null)
                {
                    Type dmType = _motorDashMgrField.FieldType;
                    _dashMgrStateField = dmType.GetField("state", AllFlags);
                    _dashMgrDirField = dmType.GetField("direction", AllFlags);
                    if (_dashMgrStateField != null)
                    {
                        _boxedDashReady = Enum.ToObject(_dashMgrStateField.FieldType, 0);
                        _boxedDashActive = Enum.ToObject(_dashMgrStateField.FieldType, 2);
                    }
                }
            }
            catch { }
        }

        public static bool IsLocalDlcEnabled()
        {
            if (ForceSimulateNoDlcForTest)
                return false;
            if (_cachedDlcEnabled)
                return true;
            try
            {
                float now = Time.unscaledTime;
                if (now >= _nextDlcCheckTime)
                {
                    _cachedDlcEnabled = DLCManager.DLCEnabled();
                    _nextDlcCheckTime = now + 0.1f;
                }
                return _cachedDlcEnabled;
            }
            catch
            {
                return false;
            }
        }

        public void EnsureOnlineWrapper()
        {
            if (_onlineWrapper == null)
            {
                _onlineWrapper = CoopOnlineInterface.Install(_transport);
            }
        }

        public PlayerId GetLocalPlayerId()
        {
            return _transport.Role == CoopRole.Client ? PlayerId.PlayerTwo : PlayerId.PlayerOne;
        }

        public PlayerId GetRemotePlayerId()
        {
            return _transport.Role == CoopRole.Client ? PlayerId.PlayerOne : PlayerId.PlayerTwo;
        }

        private void OnPeerConnected()
        {
            EnsureOnlineWrapper();
            _handshakeCompleted = false;
            _lastVersionMismatchError = string.Empty;
            ForceMultiplayerPlayerTwoJoined();
            MirrorAndSyncPlayerInventories(true);
            ConfigureLocalAndRemoteInputs();

            if (_transport.Role == CoopRole.Host)
            {
                _sessionEpoch++;
                _currentRngSeed = NormalizeRngSeed(Environment.TickCount ^ 0x5A17C9);
                UnityEngine.Random.InitState(_currentRngSeed);
            }

            SendHandshakeStage(HandshakeStage.Hello);
            SendLocalLoadout(true);

            if (_transport.Role == CoopRole.Host)
            {
                SendWorldSaveMirror();
            }
        }

        private void SendHandshakeStage(HandshakeStage stage)
        {
            _nextDlcCheckTime = 0f;
            PlayerId localId = GetLocalPlayerId();
            int pWeapon = 0, sWeapon = 0, superId = 0, charmId = 0;
            if (PlayerData.Initialized && PlayerData.Data != null)
            {
                PlayerData.PlayerLoadouts.PlayerLoadout loadout =
                    PlayerData.Data.Loadouts.GetPlayerLoadout(localId);
                if (loadout != null)
                {
                    pWeapon = (int)loadout.primaryWeapon;
                    sWeapon = (int)loadout.secondaryWeapon;
                    superId = (int)loadout.super;
                    charmId = (int)loadout.charm;
                }
            }

            SanitizeLoadoutForDlc(ref pWeapon, ref sWeapon, ref superId, ref charmId);
            byte[] handshake = CoopProtocol.BuildHandshake(
                _sessionEpoch,
                _currentRngSeed,
                pWeapon,
                sWeapon,
                superId,
                charmId,
                IsLocalDlcEnabled(),
                stage,
                CoopProtocol.ModVersion);
            _transport.Send(handshake, true);
        }

        public string FormatSceneAndLevelContext(string sceneName, int levelId, int difficultyMode)
        {
            string friendlyScene = sceneName ?? "unknown_scene";
            if (friendlyScene == "scene_map_world_1") friendlyScene = "Inkwell Isle I (World Map 1)";
            else if (friendlyScene == "scene_map_world_2") friendlyScene = "Inkwell Isle II (World Map 2)";
            else if (friendlyScene == "scene_map_world_3") friendlyScene = "Inkwell Isle III (World Map 3)";
            else if (friendlyScene == "scene_map_world_4") friendlyScene = "Inkwell Hell (World Map 4)";
            else if (friendlyScene == "scene_map_world_DLC") friendlyScene = "Inkwell Isle IV (DLC World Map)";
            else if (friendlyScene == "scene_shop") friendlyScene = "Porkrind's Emporium (Shop)";
            else if (friendlyScene == "scene_shop_DLC") friendlyScene = "Porkrind's Emporium (DLC Shop)";
            else if (friendlyScene == "scene_level_house_elder_kettle") friendlyScene = "Elder Kettle's House";
            else if (friendlyScene == "scene_level_kitchen") friendlyScene = "Chef Saltbaker's Bakery";

            string lvlLabel = "None";
            int resolvedLevelInt = 0;
            if (levelId != 0 && Enum.IsDefined(typeof(Levels), levelId))
            {
                resolvedLevelInt = levelId;
                lvlLabel = ((Levels)levelId).ToString();
            }
            else if (Level.Current != null)
            {
                resolvedLevelInt = (int)Level.Current.CurrentLevel;
                lvlLabel = Level.Current.CurrentLevel.ToString();
            }

            if (resolvedLevelInt != 0 && friendlyScene == (sceneName ?? "unknown_scene") && friendlyScene != "scene_load_helper")
            {
                string officialEn = CoopModManager.GetOfficialLevelName((Levels)resolvedLevelInt, false);
                if (!string.IsNullOrEmpty(officialEn))
                {
                    friendlyScene = officialEn;
                }
            }

            string diffLabel = "Regular";
            if (Enum.IsDefined(typeof(Level.Mode), difficultyMode))
            {
                Level.Mode m = (Level.Mode)difficultyMode;
                diffLabel = (m == Level.Mode.Easy) ? "Simple" : (m == Level.Mode.Hard ? "Expert" : "Regular");
            }

            return string.Format(
                "{0} [raw={1}, level={2}, diff={3}, role={4}, LocalDLC={5}, PartnerDLC={6}, BothDLC={7}]",
                friendlyScene,
                sceneName ?? string.Empty,
                lvlLabel,
                diffLabel,
                _transport.Role,
                IsLocalDlcEnabled(),
                _remoteHasDlc,
                BothPlayersHaveDlc);
        }

        private void OnPeerDisconnected()
        {
            _handshakeCompleted = false;
            _wasLocalShooting = false;
            _wasRemoteParrying = false;
            _wasRemotePlaneShrunk = false;
            _wasRemotePlaneShooting = false;
            _isRemoteEquipMenuOpen = false;
            _wasLocalEquipMenuOpen = false;
            _lastRemotePlayerTick = 0;
            _lastRemoteBossSyncTick = 0;
            _syncedRngForLevelInstanceId = 0;
            _remoteReadyForLevelId = -1;
            _remoteReadyForSeq = -1;
            _levelReadyGateSeq = -1;
            _levelReadyGoSentForCurrentSeq = false;
            _hasRemoteLevelTarget = false;
            _hasRemoteMapTarget = false;
            _hasPrevLocalLevelPos = false;
            _consecutiveRemoteNotShootingPackets = 0;
            _lastSyncedRemoteHealth = -1;
            _clientEnemySmoothTargets.Clear();
            ReleaseLevelReadyGate();
            if (_isPausedByPauseSync)
            {
                ApplyRemotePauseSync(false);
            }
            _isPausedByPauseSync = false;

            // Issue #12 (v1.3.2): Immediately halt any residual movement/velocity/animator state on both players
            // so neither character continues walking or sliding forward when a peer leaves or drops!
            StopAllResidualPlayerMovement();

            if (_transport.Role == CoopRole.None && _transport.AutoReconnectAttemptsLeft == 0)
            {
                RestoreClientOriginalSavesIfBackedUp();
                try
                {
                    PlayerManager.PlayerLeave(PlayerId.PlayerTwo);
                    PlayerManager.Multiplayer = false;
                    if (Map.Current != null && Map.Current.players != null && Map.Current.players.Length > 1 && Map.Current.players[1] != null)
                    {
                        UnityEngine.Object.Destroy(Map.Current.players[1].gameObject);
                    }
                }
                catch { }
            }
            RestoreDefaultInputs();
            CupheadCoopBootstrapper.Log("[CoopDiag] Peer disconnected (role=" + _transport.Role + ", reconnectLeft=" + _transport.AutoReconnectAttemptsLeft + "). Restored inputs and stopped motion.");
        }

        public void OnSceneLoaded(string sceneName)
        {
            EnsureOnlineWrapper();

            // Issue #6 (v1.3.1): Returning to the Title Screen after entering gameplay automatically closes the lobby.
            // Never close the lobby on scene_slot_select (where the Host selects which save slot to load!).
            if (sceneName == "scene_title")
            {
                if (_hasEnteredGameplayScene && (_transport.IsConnected || _transport.Role != CoopRole.None))
                {
                    _hasEnteredGameplayScene = false;
                    CupheadCoopBootstrapper.Log("[CoopDiag] Returned to Main Menu (" + sceneName + "); automatically closing Co-op lobby.");
                    _transport.Disconnect();
                }
                return;
            }

            if (Map.Current != null || Level.Current != null)
            {
                _hasEnteredGameplayScene = true;
            }

            if (!_transport.IsConnected)
                return;

            // Ensure PauseManager and Time.timeScale are never left stuck when transitioning scenes
            RestoreGateTimeScaleIfFrozen();
            if (PauseManager.state == PauseManager.State.Paused && !_waitingAtLevelReadyGate)
            {
                PauseManager.Unpause();
            }

            // Hard DLC Scene Redirect (v1.3.1): If the Client loaded a DLC scene locally while !BothPlayersHaveDlc,
            // immediately bounce back to the Host's current map scene so the Client never gets stranded on the DLC island!
            if (_transport.Role == CoopRole.Client && !BothPlayersHaveDlc && IsDlcSceneOrLevel(sceneName, (int)SceneLoader.CurrentLevel))
            {
                _lastDlcWarning = "BLOQUEADO: O Host nao possui a DLC! Retornando para a ilha do Host.";
                CupheadCoopBootstrapper.Log(_lastDlcWarning);
                string fallbackScene = !string.IsNullOrEmpty(_lastSyncedScene) && !IsDlcSceneOrLevel(_lastSyncedScene, 0)
                    ? _lastSyncedScene
                    : "scene_map_world_1";
                _ignoreClientSceneRequestUntilTime = Time.unscaledTime + 4.0f;
                _applyingRemoteSceneLoad = true;
                try
                {
                    SceneLoader.LoadScene(fallbackScene, SceneLoader.Transition.Iris, SceneLoader.Transition.Iris, SceneLoader.Icon.Hourglass, null);
                }
                catch { }
                finally
                {
                    _applyingRemoteSceneLoad = false;
                }
                return;
            }

            // Issue #9 (v1.3.2): Reset all local/remote weapon & action edge-tracking flags on scene load / Retry
            // so Player 2's airplane and ground basic shots always resume firing after restarting a level!
            _wasLocalShooting = false;
            _wasRemoteParrying = false;
            _wasRemotePlaneShrunk = false;
            _wasRemotePlaneShooting = false;
            _lastSentPlaneWeaponId = 0;

            _processedDeathEffects.Clear();
            _syncedCoinHashes.Clear();
            _parriedMausoleumGhostIds.Clear();
            _clientBoundMausoleumGhosts.Clear();
            _activeDialogueInstanceIds.Clear();
            _dialogueStartTimeByInstanceId.Clear();
            _startedSpawnerHashes.Clear();
            _endedSpawnerHashes.Clear();
            _clientEnemyLastHostSeenTime.Clear();
            _clientEnemySpawnGraceTime.Clear();
            _hostEnemyLastKnownHp.Clear();
            _hostEnemyLastKnownPos.Clear();
            _hostEnemyLastKnownType.Clear();
            _killedEnemyKeys.Clear();
            _clientEnemyLastReportedHp.Clear();
            _neutralizedRemoteProjectiles.Clear();
            _knownLocalProjectiles.Clear();
            _hookedDamageReceivers.Clear();
            _cachedEnemyReceivers.Clear();
            _cachedEnemyReceiverById.Clear();
            _nextDamageMissRefreshTime = 0f;
            _cachedDialoguePoints = null;
            _nextDialogueCacheRefreshTime = 0f;
            _cachedLevelSpawners = null;
            _cachedPlatformingEnemies = null;
            _nextPlatEnemiesRefreshTime = 0f;
            _cachedBossEntities.Clear();
            _bossEntitiesCachePopulated = false;
            _nextBossEntitiesRefreshTime = 0f;
            _cachedCarrotProjectiles = null;
            _nextCarrotProjectilesRefreshTime = 0f;
            _cachedVeggiesOnion = null;
            _nextVeggiesOnionRefreshTime = 0f;
            _cachedMausoleumGhosts = null;
            _nextMausoleumGhostsRefreshTime = 0f;
            _nextMapBoatmanCheckTime = 0f;
            _nextPauseGuiLookupTime = 0f;
            _cachedLevelCoins = null;
            _lastAnyPlayerDeadTime = -100f;
            _clientEnemySmoothTargets.Clear();
            _hasPrevLocalLevelPos = false;
            _lastRemotePlayerTick = 0;
            _lastRemoteBossSyncTick = 0;
            _syncedRngForLevelInstanceId = 0;
            _rngSyncCountForCurrentLevel = 0;
            _levelReadySentCountForCurrentLevel = 0;
            _levelReadyGoSentForCurrentSeq = false;
            _levelReadyGateSeq = -1;
            _hasRemoteLevelTarget = false;
            _hasRemoteMapTarget = false;
            _consecutiveRemoteNotShootingPackets = 0;
            _lastSyncedRemoteHealth = -1;
            _lastRemoteWeaponActivityTime = -100f;
            _pendingOutboundEntityDamage.Clear();
            _hostBossSubHpByInstance.Clear();
            _hostBossTypeByInstance.Clear();
            _hostBossPosByInstance.Clear();
            _killedBossEntityInstances.Clear();
            _lastSyncedBaronessPickedKey = string.Empty;
            _lastSyncedVeggiesOnionState = 0;
            _hookedMausoleumInstanceId = 0;
            _sentMausoleumLose = false;
            _lastSyncedDiceInstanceId = 0;
            _sentKingDiceBoardInit = false;
            _hostConfirmedLevelWin = false;
            _lastHostBossCurrentHealth = -1f;
            _lastHostBossStateIndex = 0;
            _lastSentBossPropertiesHp = -1f;
            _preGateBossHpActive = false;
            _preGateSubHpOwner = null;
            _wasLocalPauseGuiOpen = false;
            _isPausedByPauseSync = false;
            _wasLocalEquipMenuOpen = false;
            _isRemoteEquipMenuOpen = false;
            _lastSentEquipSide = 255;
            _lastSentShopState = 255;
            _lastSentShopItemIdx = -1;
            _wasLocalMapStartUiOpen = false;
            _isRemoteMapStartUiOpen = false;
            _remoteMapStartUiKind = 0;
            _lastSentMapStartUiKind = 0;
            if (Level.Current == null || _remoteReadyForLevelId != (int)Level.Current.CurrentLevel || _remoteReadyForSeq != _sceneLoadSequence)
            {
                _remoteReadyForLevelId = -1;
                _remoteReadyForSeq = -1;
            }
            _lastRemoteMapFacingX = 0;
            _lastRemoteMapFacingY = -1;
            SetIgnoreRemoteDeathWindow(2.5f);

            int currentModeInt = Level.Current != null ? (int)Level.Current.mode : (int)Level.CurrentMode;
            CupheadCoopBootstrapper.Log("[CoopDiag] SceneLoaded: " + FormatSceneAndLevelContext(sceneName, (int)SceneLoader.CurrentLevel, currentModeInt));

            NormalizeAllMapPlayerPositions();
            ForceMultiplayerPlayerTwoJoined();
            MirrorAndSyncPlayerInventories(false);
            ConfigureLocalAndRemoteInputs();
            SendLocalLoadout(true);

            if (Map.Current != null)
            {
                _lastTrackedMapInstanceId = Map.Current.GetInstanceID();
                _mapSceneEnteredTime = Time.unscaledTime;
                _pendingMapObstacleRefresh = true;
                EnforceMapPlayersAndCameraTether(true);
                if (!BothPlayersHaveDlc)
                {
                    DisableDlcBoatmanOnMap();
                }
                else
                {
                    RefreshDlcBoatmanOnMapIfUnlocked();
                }
                if (_transport.Role == CoopRole.Host)
                {
                    SendWorldSaveMirror();
                }
            }

            if (_transport.Role == CoopRole.Host && !_applyingRemoteSceneLoad && !string.IsNullOrEmpty(sceneName))
            {
                if (sceneName != "scene_load_helper" && sceneName != "scene_cutscene_load")
                {
                    int levelId = (int)SceneLoader.CurrentLevel;
                    if (IsDlcSceneOrLevel(sceneName, levelId) && !BothPlayersHaveDlc)
                    {
                        _lastDlcWarning = "BLOQUEADO: Um dos jogadores nao tem a DLC! Fase da DLC nao enviada para evitar loading infinito.";
                        CupheadCoopBootstrapper.Log(_lastDlcWarning);
                        return;
                    }

                    _lastSyncedScene = sceneName;
                    _sceneLoadSequence++;
                    _remoteReadyForLevelId = -1;
                    _remoteReadyForSeq = -1;
                    _currentRngSeed = NormalizeRngSeed(Environment.TickCount ^ (sceneName.GetHashCode() + _sceneLoadSequence));
                    UnityEngine.Random.InitState(_currentRngSeed);

                    int diffMode = Level.Current != null ? (int)Level.Current.mode : (int)Level.CurrentMode;
                    byte[] pkt = CoopProtocol.BuildSceneSync(sceneName, levelId, diffMode, _currentRngSeed, _sceneLoadSequence);
                    _transport.Send(pkt, true);
                }
            }

            if (Level.Current != null && !IsMenuOrMapScene(sceneName))
            {
                ResetSceneEndTransitionDelay();
                bool waitingForHostSeedOnClientRequest = (_transport.Role == CoopRole.Client)
                    && (_clientInitiatedReload || (!string.IsNullOrEmpty(_lastClientRequestedScene) && _lastClientRequestedScene == sceneName));
                if (!waitingForHostSeedOnClientRequest)
                {
                    SynchronizeBossPropertiesRng(_currentRngSeed);
                }
                BeginLevelReadyGate((int)Level.Current.CurrentLevel);
            }
            else
            {
                ReleaseLevelReadyGate();
            }
        }

        private static bool IsMenuOrMapScene(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName))
                return true;
            return sceneName == "scene_start"
                || sceneName == "scene_title"
                || sceneName == "scene_slot_select"
                || sceneName == "scene_load_helper"
                || sceneName == "scene_cutscene_load"
                || sceneName == "scene_win"
                || sceneName == "scene_shop"
                || sceneName == "scene_shop_DLC"
                || sceneName.StartsWith("scene_map_", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Runs every Unity Update() frame (even while paused by PauseManager!) so LevelReadyGate,
        /// PauseSync, EquipMenuSync, ShopStateSync, MapLevelSelectSync, DialogueSync, and Client SceneLoader monitoring respond immediately.
        /// </summary>
        public void UpdateSync()
        {
            EnsureOnlineWrapper();
            MonitorMapPostWinAndObstacles();

            // Issue #6 (v1.3.1): Immediately close lobby if either Host or Client begins exiting to the Title Screen
            // after having entered gameplay (never close on scene_slot_select!).
            if (_hasEnteredGameplayScene && (_transport.IsConnected || _transport.Role != CoopRole.None) && SceneLoader.Exists && SceneLoader.CurrentlyLoading)
            {
                string loadingScene = SceneLoader.SceneName ?? string.Empty;
                if (loadingScene == "scene_title")
                {
                    _hasEnteredGameplayScene = false;
                    CupheadCoopBootstrapper.Log("[CoopDiag] Loading Main Menu (" + loadingScene + "); automatically closing Co-op lobby.");
                    _transport.Disconnect();
                    return;
                }
            }

            if (!_transport.IsConnected)
                return;

            InterpolateRemoteEntitiesSmoothly();
            UpdateLevelReadyGate();
            MonitorPauseSync();
            MonitorEquipMenuSync();
            MonitorShopSceneSync();
            MonitorActiveDialoguesAndInteractions(false);
            MonitorMapLevelSelectSync();
            MonitorClientSceneRequests();
        }

        public void FixedUpdateSync()
        {
            EnsureOnlineWrapper();
            if (!_transport.IsConnected)
                return;

            _localTick++;
            ForceMultiplayerPlayerTwoJoined(_localTick % 180 == 0);
            ConfigureLocalAndRemoteInputs();
            EnsureLevelHooks();
            UpdateLevelReadyGate();

            bool isActiveBossCombat = (Level.Current != null)
                && !(Level.Current is PlatformingLevel)
                && !(Level.Current is MausoleumLevel)
                && Map.Current == null
                && ShopScene.Current == null
                && AbstractEquipUI.Current == null;

            // Scan interactive entities once right after scene entry, and periodically outside active boss combat
            if (_localTick == 2 || (!isActiveBossCombat && _localTick % 120 == 0))
            {
                MonitorActiveDialoguesAndInteractions(true);
            }

            // Periodic checks every 15 ticks (~0.25s)
            if (_localTick % 15 == 0)
            {
                SendLocalLoadout(false);
                if (!isActiveBossCombat)
                {
                    MirrorAndSyncPlayerInventories(false);
                }
                if (Level.Current is PlatformingLevel)
                {
                    MonitorLevelCoins();
                }
                if (Map.Current != null)
                {
                    MonitorMapDjimmiWish();
                }
            }

            // Per-tick gameplay monitors (batch outbound EntityDamageSync over 3 ticks = 20 Hz on dedicated Steam Channel 2)
            NeutralizeRemotePuppetProjectiles(false);
            if (_localTick % 30 == 0)
            {
                HookEnemyDamageReceivers();
            }
            if (_localTick % 3 == 0)
            {
                FlushPendingOutboundEntityDamage();
            }
            MonitorDeathEffectsAndRevives();
            MonitorKingDiceBoard();
            MonitorMausoleumLevel();
            if (_localTick % 6 == 0)
            {
                MonitorSpecialBossDeterminism();
            }
            MonitorBossEntitiesSync(false);
            MonitorEnemiesAndSpawners(false);
            MonitorBossHealthAndKnockoutGate();

            SendLocalPlayerState();
        }

        // =====================================================================
        // 1. LEVEL READY GATE (Strict 2-Phase Symmetric Level-Start Barrier)
        // =====================================================================

        private void SendLevelReadyPacket(int levelId, bool isGo)
        {
            if (!_transport.IsConnected)
                return;

            byte flagsAndId = (byte)GetLocalPlayerId();
            if (isGo)
            {
                flagsAndId |= CoopProtocol.LevelReadyGoFlag;
            }

            float seedVal = (_transport.Role == CoopRole.Host)
                ? (float)NormalizeRngSeed(_currentRngSeed)
                : 0f;

            byte[] readyPkt = CoopProtocol.BuildLevelEvent(
                LevelEventType.LevelReady,
                flagsAndId,
                (float)_sceneLoadSequence,
                seedVal,
                levelId);
            _transport.Send(readyPkt, true);
            _levelReadySentCountForCurrentLevel++;
        }

        public void BeginLevelReadyGate(int levelId)
        {
            SetIgnoreRemoteDeathWindow(2.5f);
            if (!_transport.IsConnected || !_handshakeCompleted)
                return;

            ResetSceneEndTransitionDelay();
            _levelReadyGateLevelId = levelId;
            _levelReadyGateSeq = _sceneLoadSequence;
            _levelReadyGateStartTime = Time.unscaledTime;
            _nextLevelReadyBroadcastTime = 0f;
            _levelReadyGoSentForCurrentSeq = false;
            _levelReadySentCountForCurrentLevel = 0;

            bool sceneLoaderDone = !SceneLoader.Exists || !SceneLoader.CurrentlyLoading;
            bool partnerAlreadyReady = (_remoteReadyForLevelId == levelId)
                && (_remoteReadyForSeq == _sceneLoadSequence || _remoteReadyForSeq == 0);

            if (sceneLoaderDone && partnerAlreadyReady)
            {
                if (_transport.Role == CoopRole.Host && !_levelReadyGoSentForCurrentSeq)
                {
                    _levelReadyGoSentForCurrentSeq = true;
                    SendLevelReadyPacket(levelId, true);
                }
                ReleaseLevelReadyGate();
                return;
            }

            _waitingAtLevelReadyGate = true;
            if (PauseManager.state != PauseManager.State.Paused)
            {
                PauseManager.Pause();
                _gatePausedGameplay = true;
            }
            CupheadTime.GlobalSpeed = 0f;
            if (sceneLoaderDone)
            {
                Time.timeScale = 0f;
                _gateFrozeTimeScale = true;
            }
            CupheadCoopBootstrapper.Log("LevelReadyGate active for level " + (Levels)levelId + " (seq=" + _sceneLoadSequence + ", waiting for partner to finish loading).");
        }

        private void RestoreGateTimeScaleIfFrozen()
        {
            if (_gateFrozeTimeScale || (!_waitingAtLevelReadyGate && !_isPausedByPauseSync && !_wasLocalPauseGuiOpen && Time.timeScale == 0f))
            {
                Time.timeScale = 1f;
                _gateFrozeTimeScale = false;
            }
        }

        private void UpdateLevelReadyGate()
        {
            // v1.3.5: Zero post-release broadcasts! Stop all LevelReady sends once the gate is released.
            if (!_waitingAtLevelReadyGate)
                return;

            if (Level.Current == null)
            {
                ReleaseLevelReadyGate();
                return;
            }

            ResetSceneEndTransitionDelay();
            int activeLvlId = (int)Level.Current.CurrentLevel;
            int expectedSeq = _levelReadyGateSeq > 0 ? _levelReadyGateSeq : _sceneLoadSequence;
            bool sceneLoaderDone = !SceneLoader.Exists || !SceneLoader.CurrentlyLoading;
            bool partnerReady = (_remoteReadyForLevelId == activeLvlId)
                && (_remoteReadyForSeq == expectedSeq || _remoteReadyForSeq == 0);
            bool timedOut = (Time.unscaledTime - _levelReadyGateStartTime) >= 8.0f;

            // Phase 1 (Client): ONLY send LevelReady(seq) AFTER !SceneLoader.CurrentlyLoading while waiting
            if (sceneLoaderDone && _transport.Role == CoopRole.Client && !partnerReady && !timedOut && _transport.IsConnected)
            {
                if (Time.unscaledTime >= _nextLevelReadyBroadcastTime)
                {
                    _nextLevelReadyBroadcastTime = Time.unscaledTime + 0.5f;
                    SendLevelReadyPacket(activeLvlId, false);
                }
            }

            // Phase 2: Release strictly once BOTH local SceneLoader is done AND partner is ready (or timeout)
            if ((sceneLoaderDone && partnerReady) || timedOut)
            {
                if (_transport.Role == CoopRole.Host && !_levelReadyGoSentForCurrentSeq && _transport.IsConnected)
                {
                    _levelReadyGoSentForCurrentSeq = true;
                    SendLevelReadyPacket(activeLvlId, true);
                }
                CupheadCoopBootstrapper.Log("LevelReadyGate released for " + Level.Current.CurrentLevel
                    + " (seq=" + _sceneLoadSequence + ", partnerReady=" + partnerReady + ", timedOut=" + timedOut + ").");
                ReleaseLevelReadyGate();
                return;
            }

            if (PauseManager.state != PauseManager.State.Paused)
            {
                PauseManager.Pause();
                _gatePausedGameplay = true;
            }

            // Issue (v1.3.3): Level.Start() calls CupheadTime.SetAll(1f) on frame 0 after OnSceneLoaded,
            // and Level.startBattle_cr yields UnityEngine.WaitForSeconds (which runs on Time.timeScale).
            // Enforce CupheadTime.GlobalSpeed = 0f every frame, and freeze Time.timeScale = 0f strictly once
            // SceneLoader.CurrentlyLoading becomes false so SceneLoader's fade curtain never freezes mid-fade!
            if (CupheadTime.GlobalSpeed != 0f)
            {
                CupheadTime.GlobalSpeed = 0f;
            }

            if (sceneLoaderDone && Time.timeScale != 0f)
            {
                Time.timeScale = 0f;
                _gateFrozeTimeScale = true;
            }
        }

        public void ReleaseLevelReadyGate()
        {
            _waitingAtLevelReadyGate = false;
            RestoreGateTimeScaleIfFrozen();
            SetIgnoreRemoteDeathWindow(2.0f);
            if (Level.Current != null)
            {
                // Internally guarded by _syncedRngForLevelInstanceId and !Level.Current.Started
                SynchronizeBossPropertiesRng(_currentRngSeed);
            }
            if (_gatePausedGameplay || (!_isPausedByPauseSync && !_wasLocalPauseGuiOpen && PauseManager.state == PauseManager.State.Paused))
            {
                _gatePausedGameplay = false;
                if (!_isPausedByPauseSync && !_wasLocalPauseGuiOpen)
                {
                    if (PauseManager.state == PauseManager.State.Paused)
                    {
                        PauseManager.Unpause();
                    }
                    CupheadTime.GlobalSpeed = 1f;
                }
            }
        }

        private static FieldInfo GetFieldInHierarchy(Type type, string fieldName)
        {
            for (Type t = type; t != null && t != typeof(object); t = t.BaseType)
            {
                FieldInfo fi = t.GetField(fieldName, AllFlags | BindingFlags.DeclaredOnly);
                if (fi != null)
                    return fi;
            }
            return null;
        }

        /// <summary>
        /// Ensures Level.Current.properties (whose State constructors run in Level.Awake() before OnSceneLoaded)
        /// has identical attack patterns[] and patternIndex across both Host and Client, and resets PlayerManager.currentId.
        /// v1.3.5: Guarded by _syncedRngForLevelInstanceId and !Level.Current.Started so it runs AT MOST ONCE per level load
        /// (never re-runs mid-fight to scramble Client patternIndex or cause Guest GC storms).
        /// </summary>
        public bool SynchronizeBossPropertiesRng(int seed, bool force = false)
        {
            _currentRngSeed = NormalizeRngSeed(seed);

            if (Level.Current == null)
            {
                UnityEngine.Random.InitState(_currentRngSeed);
                return false;
            }

            int lvlInstId = Level.Current.GetInstanceID();
            if (!force)
            {
                if (Level.Current.Started || _syncedRngForLevelInstanceId == lvlInstId)
                    return false;
            }

            UnityEngine.Random.InitState(_currentRngSeed);

            try
            {
                EnsureFastReflectionHandles();
                if (_playerManagerCurrentIdField != null)
                {
                    _playerManagerCurrentIdField.SetValue(null, PlayerId.PlayerOne);
                }
            }
            catch { }

            try
            {
                FieldInfo propsField = GetFieldInHierarchy(Level.Current.GetType(), "properties");
                if (propsField == null)
                {
                    _syncedRngForLevelInstanceId = lvlInstId;
                    return false;
                }

                object existingProps = propsField.GetValue(Level.Current);
                if (existingProps == null)
                    return false;

                Type propsType = existingProps.GetType();
                MethodInfo getModeMethod = propsType.GetMethod("GetMode", AllFlags, null, new Type[] { typeof(Level.Mode) }, null);
                if (getModeMethod == null)
                    return false;

                UnityEngine.Random.InitState(_currentRngSeed);
                object freshProps = getModeMethod.Invoke(null, new object[] { Level.Current.mode });
                if (freshProps == null)
                    return false;

                FieldInfo statesField = GetFieldInHierarchy(propsType, "states");
                if (statesField != null)
                {
                    Array existingStates = statesField.GetValue(existingProps) as Array;
                    Array freshStates = statesField.GetValue(freshProps) as Array;
                    if (existingStates != null && freshStates != null && existingStates.Length == freshStates.Length)
                    {
                        for (int i = 0; i < existingStates.Length; i++)
                        {
                            object exState = existingStates.GetValue(i);
                            object frState = freshStates.GetValue(i);
                            if (exState == null || frState == null)
                                continue;

                            Type stType = exState.GetType();
                            FieldInfo patField = GetFieldInHierarchy(stType, "patterns");
                            FieldInfo patIdxField = GetFieldInHierarchy(stType, "patternIndex");
                            if (patField != null)
                                patField.SetValue(exState, patField.GetValue(frState));
                            if (patIdxField != null)
                                patIdxField.SetValue(exState, patIdxField.GetValue(frState));

                            // Issue #5 (v1.3.0) & v1.3.3: Deterministically normalize pattern string[] tables across ALL boss State sub-groups
                            FieldInfo mainField = stType.GetField("main", AllFlags);
                            if (mainField != null && Level.Current is MausoleumLevel)
                            {
                                object exMain = mainField.GetValue(exState);
                                object frMain = mainField.GetValue(frState);
                                if (exMain != null && frMain != null)
                                {
                                    NormalizeMausoleumWaveMain(exMain, frMain, _currentRngSeed + (i * 997));
                                }
                            }

                            NormalizeAllStatePatternArrays(exState, frState, _currentRngSeed + (i * 997), Level.Current is MausoleumLevel);
                        }
                    }
                }

                _syncedRngForLevelInstanceId = lvlInstId;
                _rngSyncCountForCurrentLevel++;
                UnityEngine.Random.InitState(_currentRngSeed ^ 0x3C6EF35F);
                return true;
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("SynchronizeBossPropertiesRng warning: " + ex.Message);
                return false;
            }
        }

        private static void NormalizeAllStatePatternArrays(object targetState, object sourceState, int stateSeed, bool skipMainField)
        {
            if (targetState == null || sourceState == null)
                return;

            Type stType = targetState.GetType();
            FieldInfo[] groupFields = stType.GetFields(AllFlags);
            for (int g = 0; g < groupFields.Length; g++)
            {
                FieldInfo gf = groupFields[g];
                if (gf == null || gf.IsStatic)
                    continue;
                if (skipMainField && gf.Name == "main")
                    continue;

                object exSub = gf.GetValue(targetState);
                object frSub = gf.GetValue(sourceState);
                if (exSub == null || frSub == null)
                    continue;

                Type subType = exSub.GetType();
                if (subType.IsPrimitive || subType == typeof(string) || subType.IsEnum || exSub is UnityEngine.Object)
                    continue;

                FieldInfo[] subFields = subType.GetFields(AllFlags);
                int groupHash = GetStableStringHash(gf.Name);
                for (int s = 0; s < subFields.Length; s++)
                {
                    FieldInfo sf = subFields[s];
                    if (sf == null || sf.IsStatic || sf.FieldType != typeof(string[]))
                        continue;

                    if (sf.Name.IndexOf("String", StringComparison.OrdinalIgnoreCase) < 0
                        && sf.Name.IndexOf("Pattern", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    string[] src = sf.GetValue(frSub) as string[];
                    if (src == null || src.Length == 0)
                        continue;

                    int subSeed = stateSeed ^ groupHash ^ (GetStableStringHash(sf.Name) * 397);
                    string chosen = src[Math.Abs(subSeed) % src.Length];
                    string rotated = RotateCommaSeparatedString(chosen, subSeed >> 4);
                    string[] normalized = new string[src.Length];
                    for (int k = 0; k < normalized.Length; k++)
                    {
                        normalized[k] = rotated;
                    }
                    sf.SetValue(exSub, normalized);
                }
            }
        }

        private static void NormalizeMausoleumWaveMain(object targetMain, object sourceMain, int waveSeed)
        {
            if (targetMain == null || sourceMain == null)
                return;

            Type mainType = targetMain.GetType();
            FieldInfo delayField = mainType.GetField("delayString", AllFlags);
            FieldInfo spawnField = mainType.GetField("spawnString", AllFlags);
            FieldInfo ghostField = mainType.GetField("ghostTypeString", AllFlags);

            if (delayField != null)
            {
                string[] src = delayField.GetValue(sourceMain) as string[];
                if (src != null && src.Length > 0)
                    delayField.SetValue(targetMain, new string[] { RotateCommaSeparatedString(src[Math.Abs(waveSeed) % src.Length], waveSeed >> 3) });
            }
            if (spawnField != null)
            {
                string[] src = spawnField.GetValue(sourceMain) as string[];
                if (src != null && src.Length > 0)
                    spawnField.SetValue(targetMain, new string[] { RotateCommaSeparatedString(src[Math.Abs(waveSeed ^ 0x1357) % src.Length], waveSeed >> 5) });
            }
            if (ghostField != null)
            {
                string[] src = ghostField.GetValue(sourceMain) as string[];
                if (src != null && src.Length > 0)
                    ghostField.SetValue(targetMain, new string[] { RotateCommaSeparatedString(src[Math.Abs(waveSeed ^ 0x2468) % src.Length], waveSeed >> 7) });
            }
        }

        private static string RotateCommaSeparatedString(string raw, int offset)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;
            string[] parts = raw.Split(',');
            if (parts.Length <= 1)
                return raw;
            int shift = Math.Abs(offset) % parts.Length;
            StringBuilder sb = new StringBuilder(raw.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(parts[(i + shift) % parts.Length]);
            }
            return sb.ToString();
        }

        // =====================================================================
        // 2. PAUSE SYNC (Shared Visual Pause Menu Across Both PCs on Level & Map)
        // =====================================================================

        private void MonitorPauseSync()
        {
            if (Level.Current == null && Map.Current == null)
                return;

            try
            {
                if (_hookedPauseGui == null && Time.unscaledTime >= _nextPauseGuiLookupTime)
                {
                    _hookedPauseGui = UnityEngine.Object.FindObjectOfType<LevelPauseGUI>();
                    _nextPauseGuiLookupTime = Time.unscaledTime + 0.5f;
                }

                if (_hookedPauseGui == null)
                    return;

                // Issue #2 (v1.3.0): Never treat State.Animating (0.15s fade in/out) as Unpaused,
                // which previously caused Player 2's client to cancel the remote pause immediately!
                if (_hookedPauseGui.state == AbstractPauseGUI.State.Animating)
                    return;

                bool isGuiPaused = (_hookedPauseGui.state == AbstractPauseGUI.State.Paused);
                if (isGuiPaused != _wasLocalPauseGuiOpen)
                {
                    _wasLocalPauseGuiOpen = isGuiPaused;
                    if (!isGuiPaused)
                    {
                        _isPausedByPauseSync = false;
                        if (!_waitingAtLevelReadyGate && PauseManager.state == PauseManager.State.Unpaused && CupheadTime.GlobalSpeed == 0f)
                        {
                            CupheadTime.GlobalSpeed = 1f;
                        }
                    }

                    if (!_applyingRemotePause && _transport.IsConnected)
                    {
                        byte[] pausePkt = CoopProtocol.BuildLevelEvent(
                            LevelEventType.PauseSync,
                            (byte)GetLocalPlayerId(),
                            0f,
                            0f,
                            isGuiPaused ? 1 : 0);
                        _transport.Send(pausePkt, true);
                    }
                }
            }
            catch { }
        }

        public void ApplyRemotePauseSync(bool remotePaused)
        {
            _applyingRemotePause = true;
            try
            {
                _isPausedByPauseSync = remotePaused;
                LevelPauseGUI pauseGui = _hookedPauseGui != null ? _hookedPauseGui : UnityEngine.Object.FindObjectOfType<LevelPauseGUI>();
                FieldInfo stateBf = typeof(AbstractPauseGUI).GetField("<state>k__BackingField", AllFlags);
                MethodInfo showImm = typeof(AbstractPauseGUI).GetMethod("ShowImmediate", AllFlags);
                MethodInfo hideImm = typeof(AbstractPauseGUI).GetMethod("HideImmediate", AllFlags);

                if (remotePaused)
                {
                    _wasLocalPauseGuiOpen = true;
                    if (pauseGui != null)
                    {
                        if (pauseGui.state != AbstractPauseGUI.State.Paused && pauseGui.state != AbstractPauseGUI.State.Animating)
                        {
                            // AbstractPauseGUI.Pause() aborts if PauseManager.state != Unpaused; reset before invoking Pause()
                            PauseManager.state = PauseManager.State.Unpaused;
                            MethodInfo pauseMethod = typeof(AbstractPauseGUI).GetMethod("Pause", AllFlags);
                            if (pauseMethod != null) pauseMethod.Invoke(pauseGui, null);
                        }

                        // Ensure the visual menu is visible and state is Paused/Animating even if coroutine didn't advance yet
                        if (pauseGui.state == AbstractPauseGUI.State.Unpaused)
                        {
                            if (stateBf != null) stateBf.SetValue(pauseGui, AbstractPauseGUI.State.Paused);
                            if (showImm != null) showImm.Invoke(pauseGui, null);
                        }
                        if (PauseManager.state != PauseManager.State.Paused)
                        {
                            PauseManager.Pause();
                        }
                    }
                    else if (PauseManager.state != PauseManager.State.Paused)
                    {
                        PauseManager.Pause();
                    }
                }
                else
                {
                    _wasLocalPauseGuiOpen = false;
                    if (pauseGui != null && (pauseGui.state == AbstractPauseGUI.State.Paused || pauseGui.state == AbstractPauseGUI.State.Animating))
                    {
                        // AbstractPauseGUI.Unpause() aborts if state != State.Paused; ensure state is Paused if still Animating
                        if (pauseGui.state == AbstractPauseGUI.State.Animating && stateBf != null)
                        {
                            stateBf.SetValue(pauseGui, AbstractPauseGUI.State.Paused);
                        }
                        MethodInfo unpauseMethod = typeof(AbstractPauseGUI).GetMethod("Unpause", AllFlags);
                        if (unpauseMethod != null) unpauseMethod.Invoke(pauseGui, null);

                        if (pauseGui.state == AbstractPauseGUI.State.Paused)
                        {
                            if (stateBf != null) stateBf.SetValue(pauseGui, AbstractPauseGUI.State.Unpaused);
                            if (hideImm != null) hideImm.Invoke(pauseGui, null);
                        }
                        if (PauseManager.state == PauseManager.State.Paused && !_waitingAtLevelReadyGate)
                        {
                            PauseManager.Unpause();
                        }
                        if (!_waitingAtLevelReadyGate && PauseManager.state == PauseManager.State.Unpaused && CupheadTime.GlobalSpeed == 0f)
                        {
                            CupheadTime.GlobalSpeed = 1f;
                        }
                    }
                    else if (PauseManager.state == PauseManager.State.Paused && !_waitingAtLevelReadyGate)
                    {
                        PauseManager.Unpause();
                        if (CupheadTime.GlobalSpeed == 0f)
                        {
                            CupheadTime.GlobalSpeed = 1f;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("ApplyRemotePauseSync warning: " + ex.Message);
            }
            finally
            {
                _applyingRemotePause = false;
            }
        }

        // =====================================================================
        // 3. SCENE REQUEST SYNC (Guest-Initiated Retry / ExitToMap / Level Entry)
        // =====================================================================

        private void MonitorClientSceneRequests()
        {
            if (_transport.Role != CoopRole.Client || !_transport.IsConnected)
                return;

            try
            {
                bool currentlyLoading = SceneLoader.Exists && SceneLoader.CurrentlyLoading;
                if (currentlyLoading && !_wasSceneLoaderLoading && !_applyingRemoteSceneLoad && Time.unscaledTime >= _ignoreClientSceneRequestUntilTime)
                {
                    _wasSceneLoaderLoading = true;
                    string targetScene = SceneLoader.SceneName ?? string.Empty;
                    int targetLevel = (int)SceneLoader.CurrentLevel;
                    int targetMode = (int)Level.CurrentMode;
                    string activeScene = SceneManager.GetActiveScene().name;

                    if (targetScene == "scene_title" && _hasEnteredGameplayScene)
                    {
                        // Guest chose "Exit to Title" -> leave session cleanly
                        _hasEnteredGameplayScene = false;
                        _transport.Disconnect();
                        return;
                    }

                    if (targetScene == "scene_slot_select" || targetScene == "scene_start")
                    {
                        return;
                    }

                    if (IsDlcSceneOrLevel(targetScene, targetLevel) && !BothPlayersHaveDlc)
                    {
                        _lastDlcWarning = "BLOQUEADO: O Host nao possui a DLC! Fase da DLC cancelada.";
                        CupheadCoopBootstrapper.Log(_lastDlcWarning);
                        if (!string.IsNullOrEmpty(activeScene) && !IsDlcSceneOrLevel(activeScene, 0))
                        {
                            _ignoreClientSceneRequestUntilTime = Time.unscaledTime + 3.5f;
                            _applyingRemoteSceneLoad = true;
                            try
                            {
                                SceneLoader.LoadScene(activeScene, SceneLoader.Transition.Iris, SceneLoader.Transition.Iris, SceneLoader.Icon.Hourglass, null);
                            }
                            catch { }
                            finally
                            {
                                _applyingRemoteSceneLoad = false;
                            }
                        }
                        return;
                    }

                    if (Map.Current != null)
                    {
                        SyncMapReturnPositionsFromActivePlayers();
                    }

                    SceneRequestKind kind = SceneRequestKind.LoadScene;
                    if (targetScene == activeScene && Level.Current != null)
                    {
                        kind = SceneRequestKind.ReloadLevel;
                        _clientInitiatedReload = true;
                        _clientInitiatedReloadTime = Time.unscaledTime;
                    }
                    else if (targetScene.StartsWith("scene_map_", StringComparison.OrdinalIgnoreCase) && Level.Current != null)
                    {
                        kind = SceneRequestKind.LoadLastMap;
                    }

                    _lastClientRequestedScene = targetScene;
                    _lastClientRequestTime = Time.unscaledTime;

                    byte[] reqPkt = CoopProtocol.BuildSceneRequest(kind, targetScene, targetLevel, targetMode);
                    _transport.Send(reqPkt, true);
                    CupheadCoopBootstrapper.Log("Client forwarded SceneRequest (" + kind + " -> " + targetScene + ") to Host.");
                }
                else if (!currentlyLoading)
                {
                    _wasSceneLoaderLoading = false;
                }
            }
            catch { }
        }

        private void HandleSceneRequest(BinaryReader br)
        {
            SceneRequestKind kind = (SceneRequestKind)br.ReadByte();
            string sceneName = br.ReadString();
            int levelId = br.ReadInt32();
            int diffMode = br.ReadInt32();

            if (_transport.Role != CoopRole.Host || !_transport.IsConnected)
                return;

            if (IsDlcSceneOrLevel(sceneName, levelId) && !BothPlayersHaveDlc)
            {
                _lastDlcWarning = "BLOQUEADO: Um dos jogadores nao tem a DLC! Pedido de fase da DLC ignorado.";
                CupheadCoopBootstrapper.Log(_lastDlcWarning);
                return;
            }

            if (SceneLoader.Exists && SceneLoader.CurrentlyLoading)
                return;

            try
            {
                if (Map.Current != null)
                {
                    SyncMapReturnPositionsFromActivePlayers();
                }

                CupheadCoopBootstrapper.Log("Host executing Client SceneRequest: " + kind + " (" + sceneName + ", level=" + (Levels)levelId + ")");
                switch (kind)
                {
                    case SceneRequestKind.ReloadLevel:
                        if (Level.Current != null)
                        {
                            if (Level.IsDicePalace || Level.IsDicePalaceMain)
                                DicePalaceMainLevelGameInfo.CleanUpRetry();
                            SceneLoader.ReloadLevel();
                        }
                        break;

                    case SceneRequestKind.LoadLastMap:
                        SceneLoader.LoadLastMap();
                        break;

                    case SceneRequestKind.LoadLevel:
                        Level.SetCurrentMode((Level.Mode)diffMode);
                        SceneLoader.LoadLevel((Levels)levelId, SceneLoader.Transition.Iris, SceneLoader.Icon.Hourglass, null);
                        break;

                    case SceneRequestKind.LoadScene:
                        if (!string.IsNullOrEmpty(sceneName))
                        {
                            Level.SetCurrentMode((Level.Mode)diffMode);
                            SceneLoader.SetCurrentLevel((Levels)levelId);
                            if (SceneManager.GetActiveScene().name == sceneName && Level.Current != null)
                            {
                                SceneLoader.ReloadLevel();
                            }
                            else
                            {
                                SceneLoader.LoadScene(
                                    sceneName,
                                    SceneLoader.Transition.Iris,
                                    SceneLoader.Transition.Iris,
                                    SceneLoader.Icon.Hourglass,
                                    null);
                            }
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("HandleSceneRequest warning: " + ex.Message);
            }
        }

        // =====================================================================
        // 4. WORLD SAVE MIRROR + DIALOGUER IN RAM (Without Overwriting Disk Save)
        // =====================================================================

        public void SendWorldSaveMirror()
        {
            if (!_transport.IsConnected || _transport.Role != CoopRole.Host || !PlayerData.Initialized || PlayerData.Data == null)
                return;

            try
            {
                if (Map.Current != null)
                {
                    SyncMapReturnPositionsFromActivePlayers();
                }
                NormalizeAllMapPlayerPositions();

                string dialoguerXml = string.Empty;
                if (Dialoguer.ready)
                {
                    dialoguerXml = Dialoguer.GetGlobalVariablesState() ?? string.Empty;
                    FieldInfo diagField = typeof(PlayerData).GetField("dialoguerState", AllFlags);
                    if (diagField != null && !string.IsNullOrEmpty(dialoguerXml))
                    {
                        diagField.SetValue(PlayerData.Data, dialoguerXml);
                    }
                }

                string slotJson = JsonUtility.ToJson(PlayerData.Data) ?? string.Empty;
                if (string.IsNullOrEmpty(slotJson))
                    return;

                byte[] compressed;
                using (MemoryStream rawMs = new MemoryStream())
                {
                    using (GZipStream gz = new GZipStream(rawMs, CompressionMode.Compress, true))
                    using (BinaryWriter bw = new BinaryWriter(gz, Encoding.UTF8))
                    {
                        bw.Write(slotJson);
                        bw.Write(dialoguerXml);
                    }
                    compressed = rawMs.ToArray();
                }

                const int MaxChunkSize = 900;
                ushort totalChunks = (ushort)((compressed.Length + MaxChunkSize - 1) / MaxChunkSize);
                if (totalChunks == 0)
                    return;

                ushort mirrorId = _nextMirrorId++;
                if (_nextMirrorId == 0) _nextMirrorId = 1;
                byte slotIdx = (byte)Mathf.Clamp(PlayerData.CurrentSaveFileIndex, 0, 2);

                for (ushort i = 0; i < totalChunks; i++)
                {
                    int offset = i * MaxChunkSize;
                    int count = Math.Min(MaxChunkSize, compressed.Length - offset);
                    byte[] chunkPkt = CoopProtocol.BuildWorldSaveMirrorChunk(mirrorId, slotIdx, i, totalChunks, compressed, offset, count);
                    _transport.Send(chunkPkt, true);
                }

                CupheadCoopBootstrapper.Log("Sent WorldSaveMirror #" + mirrorId + " (" + compressed.Length + " bytes compressed in " + totalChunks + " chunk(s)).");
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("SendWorldSaveMirror warning: " + ex.Message);
            }
        }

        private void HandleWorldSaveMirrorChunk(BinaryReader br)
        {
            ushort mirrorId = br.ReadUInt16();
            byte slotIdx = br.ReadByte();
            ushort chunkIdx = br.ReadUInt16();
            ushort totalChunks = br.ReadUInt16();
            ushort count = br.ReadUInt16();
            byte[] chunkBytes = br.ReadBytes(count);

            if (totalChunks == 0 || totalChunks > 256 || chunkIdx >= totalChunks)
                return;

            if (_receivingMirrorId != mirrorId || _receivingMirrorTotalChunks != totalChunks || _receivingMirrorChunks == null)
            {
                _receivingMirrorId = mirrorId;
                _receivingMirrorSlot = slotIdx;
                _receivingMirrorTotalChunks = totalChunks;
                _receivingMirrorChunks = new byte[totalChunks][];
                _receivingMirrorReceivedCount = 0;
            }

            if (_receivingMirrorChunks[chunkIdx] == null)
            {
                _receivingMirrorChunks[chunkIdx] = chunkBytes;
                _receivingMirrorReceivedCount++;
            }

            if (_receivingMirrorReceivedCount < totalChunks)
                return;

            // Reassemble and apply!
            int totalBytes = 0;
            for (int i = 0; i < totalChunks; i++)
                totalBytes += _receivingMirrorChunks[i].Length;

            byte[] fullCompressed = new byte[totalBytes];
            int pos = 0;
            for (int i = 0; i < totalChunks; i++)
            {
                Buffer.BlockCopy(_receivingMirrorChunks[i], 0, fullCompressed, pos, _receivingMirrorChunks[i].Length);
                pos += _receivingMirrorChunks[i].Length;
            }
            _receivingMirrorChunks = null;

            ApplyWorldSaveMirrorBytes(_receivingMirrorSlot, fullCompressed);
        }

        public void ApplyWorldSaveMirrorBytes(byte slotIdx, byte[] compressedBytes)
        {
            try
            {
                if (!PlayerData.Initialized || PlayerData.Data == null)
                    return;

                string slotJson;
                string dialoguerXml;
                using (MemoryStream ms = new MemoryStream(compressedBytes))
                using (GZipStream gz = new GZipStream(ms, CompressionMode.Decompress))
                using (BinaryReader br = new BinaryReader(gz, Encoding.UTF8))
                {
                    slotJson = br.ReadString();
                    dialoguerXml = br.ReadString();
                }

                BackupClientOriginalSavesOnce();

                // Preserve PlayerTwo's currently equipped loadout before overwriting PlayerData in RAM
                PlayerData.PlayerLoadouts.PlayerLoadout p2Loadout = PlayerData.Data.Loadouts.GetPlayerLoadout(PlayerId.PlayerTwo);
                Weapon savedP2Primary = p2Loadout != null ? p2Loadout.primaryWeapon : Weapon.level_weapon_peashot;
                Weapon savedP2Secondary = p2Loadout != null ? p2Loadout.secondaryWeapon : Weapon.None;
                Super savedP2Super = p2Loadout != null ? p2Loadout.super : Super.None;
                Charm savedP2Charm = p2Loadout != null ? p2Loadout.charm : Charm.None;

                int clampedSlot = Mathf.Clamp((int)slotIdx, 0, 2);
                FieldInfo idxField = typeof(PlayerData).GetField("_CurrentSaveFileIndex", AllFlags);
                if (idxField != null)
                    idxField.SetValue(null, clampedSlot);

                PlayerData targetSlot = PlayerData.GetDataForSlot(clampedSlot);
                if (targetSlot != null && !string.IsNullOrEmpty(slotJson))
                {
                    JsonUtility.FromJsonOverwrite(slotJson, targetSlot);
                }

                PlayerData.inGame = true;
                NormalizeAllMapPlayerPositions();

                // Restore PlayerTwo's equipped loadout
                PlayerData.PlayerLoadouts.PlayerLoadout newP2Loadout = PlayerData.Data.Loadouts.GetPlayerLoadout(PlayerId.PlayerTwo);
                if (newP2Loadout != null && savedP2Primary != Weapon.None && (int)savedP2Primary != 0)
                {
                    newP2Loadout.primaryWeapon = savedP2Primary;
                    newP2Loadout.secondaryWeapon = savedP2Secondary;
                    newP2Loadout.super = savedP2Super;
                    newP2Loadout.charm = savedP2Charm;
                    newP2Loadout.HasEquippedSecondaryRegularWeapon = (savedP2Secondary != Weapon.None && (int)savedP2Secondary != 0);
                }

                if (!string.IsNullOrEmpty(dialoguerXml) && Dialoguer.ready)
                {
                    Dialoguer.SetGlobalVariablesState(dialoguerXml);
                }

                MirrorAndSyncPlayerInventories(false);
                if (Map.Current != null)
                {
                    EnforceMapPlayersAndCameraTether(true);
                    if (!BothPlayersHaveDlc)
                    {
                        DisableDlcBoatmanOnMap();
                    }
                    else
                    {
                        RefreshDlcBoatmanOnMapIfUnlocked();
                    }
                    bool winTransitionActive = Level.Won
                        || Map.Current.CurrentState != Map.State.Ready
                        || (AbstractMapLevelDependentEntity.RegisteredEntities != null && AbstractMapLevelDependentEntity.RegisteredEntities.Count > 0);
                    if (winTransitionActive)
                    {
                        _pendingMapObstacleRefresh = true;
                    }
                    else
                    {
                        RefreshMapObstacles();
                    }
                }
                _worldSaveMirrorsAppliedCount++;
                CupheadCoopBootstrapper.Log("Applied Host WorldSaveMirror in RAM (slot=" + clampedSlot + ", Client disk save protected).");
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("ApplyWorldSaveMirrorBytes warning: " + ex.Message);
            }
        }

        /// <summary>
        /// On saves progressed in singleplayer, CurrentMapData.playerOnePosition is updated at the latest boss while
        /// CurrentMapData.playerTwoPosition remains back at the island entrance (or (0,0)). When loaded in Multiplayer,
        /// CupheadMapCamera centers at (P1 + P2) / 2, placing both players off-screen outside CupheadMapCamera.edgeCollider!
        /// This method ensures playerTwoPosition is always right next to playerOnePosition across all map data objects.
        /// </summary>
        public static bool NormalizeAllMapPlayerPositions()
        {
            if (!PlayerData.Initialized || PlayerData.Data == null)
                return false;

            bool normalizedAny = false;
            try
            {
                Scenes[] mapScenes = new Scenes[]
                {
                    Scenes.scene_map_world_1,
                    Scenes.scene_map_world_2,
                    Scenes.scene_map_world_3,
                    Scenes.scene_map_world_4,
                    Scenes.scene_map_world_DLC
                };

                for (int i = 0; i < mapScenes.Length; i++)
                {
                    PlayerData.MapData md = PlayerData.Data.GetMapData(mapScenes[i]);
                    if (md == null || !md.sessionStarted)
                        continue;

                    Vector3 p1 = md.playerOnePosition;
                    Vector3 p2 = md.playerTwoPosition;
                    if (p1 != Vector3.zero && (p2 == Vector3.zero || Vector2.Distance(new Vector2(p1.x, p1.y), new Vector2(p2.x, p2.y)) > 3.0f))
                    {
                        md.playerTwoPosition = new Vector3(p1.x + 0.6f, p1.y, p1.z);
                        normalizedAny = true;
                    }
                }
            }
            catch { }
            return normalizedAny;
        }

        public static void SyncMapReturnPositionsFromActivePlayers()
        {
            if (Map.Current == null || Map.Current.players == null || !PlayerData.Initialized || PlayerData.Data == null)
                return;

            try
            {
                PlayerData.MapData md = PlayerData.Data.CurrentMapData;
                if (md == null)
                    return;

                MapPlayerController p0 = Map.Current.players.Length > 0 ? Map.Current.players[0] : null;
                MapPlayerController p1 = Map.Current.players.Length > 1 ? Map.Current.players[1] : null;
                MapPlayerController anchor = p0 != null ? p0 : p1;
                if (anchor != null)
                {
                    Vector3 pos = anchor.transform.position;
                    md.sessionStarted = true;
                    md.playerOnePosition = pos;
                    md.playerTwoPosition = new Vector3(pos.x + 0.6f, pos.y, pos.z);
                }
            }
            catch { }
        }

        public bool EnforceMapPlayersAndCameraTether(bool snapToSavedDataPosition)
        {
            if (Map.Current == null || Map.Current.players == null || Map.Current.players.Length < 2)
                return false;

            bool adjusted = false;
            try
            {
                MapPlayerController p0 = Map.Current.players[0];
                MapPlayerController p1 = Map.Current.players[1];
                if (p0 == null || p1 == null)
                    return false;

                // Ensure sprite renderers are visible when not in a mid-join portal jump
                for (int i = 0; i < 2; i++)
                {
                    MapPlayerController mp = Map.Current.players[i];
                    if (mp != null && mp.animationController != null && mp.animationController.spriteRenderer != null && !mp.animationController.spriteRenderer.enabled)
                    {
                        mp.animationController.spriteRenderer.enabled = true;
                    }
                }

                if (snapToSavedDataPosition && PlayerData.Initialized && PlayerData.Data != null && PlayerData.Data.CurrentMapData != null)
                {
                    PlayerData.MapData md = PlayerData.Data.CurrentMapData;
                    if (md.sessionStarted && md.playerOnePosition != Vector3.zero)
                    {
                        Vector3 savedP1 = md.playerOnePosition;
                        if (Vector2.Distance(new Vector2(p0.transform.position.x, p0.transform.position.y), new Vector2(savedP1.x, savedP1.y)) > 3.5f)
                        {
                            p0.transform.position = new Vector3(savedP1.x, savedP1.y, p0.transform.position.z);
                            adjusted = true;
                        }
                        if (Vector2.Distance(new Vector2(p1.transform.position.x, p1.transform.position.y), new Vector2(savedP1.x, savedP1.y)) > 3.5f)
                        {
                            p1.transform.position = new Vector3(savedP1.x + 0.6f, savedP1.y, p1.transform.position.z);
                            adjusted = true;
                        }
                    }
                }

                // Continuous tether: CupheadMapCamera centers at (P1 + P2) / 2 and puts an edgeCollider around the screen.
                // If P1 and P2 ever get > 9.5 units apart on the Map, both players end up outside the camera viewport!
                float dist = Vector2.Distance(
                    new Vector2(p0.transform.position.x, p0.transform.position.y),
                    new Vector2(p1.transform.position.x, p1.transform.position.y));
                if (dist > 9.5f)
                {
                    Vector3 anchor = p0.transform.position;
                    p1.transform.position = new Vector3(anchor.x + 0.6f, anchor.y, p1.transform.position.z);
                    adjusted = true;
                }

                if (adjusted && CupheadMapCamera.Current != null)
                {
                    Vector3 center = (p0.transform.position + p1.transform.position) * 0.5f;
                    Vector3 camPos = CupheadMapCamera.Current.transform.position;
                    CupheadMapCamera.Current.transform.position = new Vector3(center.x, center.y, camPos.z);
                    MethodInfo updateCols = typeof(CupheadMapCamera).GetMethod("UpdateColliders", AllFlags);
                    if (updateCols != null)
                    {
                        updateCols.Invoke(CupheadMapCamera.Current, null);
                    }
                }

                if ((snapToSavedDataPosition || adjusted) && (Time.unscaledTime - _lastTetherLogTime) > 1.5f)
                {
                    _lastTetherLogTime = Time.unscaledTime;
                    CupheadCoopBootstrapper.Log(string.Format(
                        "[CoopDiag] MapPosition/Tether: P1=({0:F1},{1:F1}), P2=({2:F1},{3:F1}), dist={4:F1}, adjusted={5}",
                        p0.transform.position.x, p0.transform.position.y,
                        p1.transform.position.x, p1.transform.position.y,
                        dist, adjusted));
                }
            }
            catch { }
            return adjusted;
        }

        public static int RefreshDlcBoatmanOnMapIfUnlocked()
        {
            int enabledCount = 0;
            try
            {
                if (!PlayerData.Initialized || PlayerData.Data == null)
                    return 0;

                bool boatUnlocked = PlayerData.Data.hasUnlockedBoatman
                    || PlayerData.Data.hasUnlockedFirstSuper
                    || (PlayerData.Data.GetLevelData(Levels.Mausoleum) != null && PlayerData.Data.GetLevelData(Levels.Mausoleum).completed);
                if (!boatUnlocked)
                    return 0;

                BoatmanEnabler[] boatmen = UnityEngine.Object.FindObjectsOfType<BoatmanEnabler>();
                if (boatmen == null || boatmen.Length == 0)
                    return 0;

                MethodInfo onAlreadyMet = typeof(AbstractMapLevelDependentEntity).GetMethod("OnConditionAlreadyMet", AllFlags);
                FieldInfo toEnableField = typeof(MapLevelDependentObstacle).GetField("ToEnable", AllFlags);
                FieldInfo toDisableField = typeof(MapLevelDependentObstacle).GetField("ToDisable", AllFlags);

                for (int i = 0; i < boatmen.Length; i++)
                {
                    BoatmanEnabler b = boatmen[i];
                    if (b == null) continue;
                    GameObject enGo = toEnableField != null ? toEnableField.GetValue(b) as GameObject : null;
                    GameObject disGo = toDisableField != null ? toDisableField.GetValue(b) as GameObject : null;
                    if (enGo != null && !enGo.activeSelf)
                    {
                        if (onAlreadyMet != null)
                        {
                            try { onAlreadyMet.Invoke(b, null); } catch { }
                        }
                        enGo.SetActive(true);
                        if (disGo != null && disGo.activeSelf) disGo.SetActive(false);
                        enabledCount++;
                    }
                }
            }
            catch { }
            return enabledCount;
        }

        public static int DisableDlcBoatmanOnMap()
        {
            int disabledCount = 0;
            try
            {
                BoatmanEnabler[] boatmen = UnityEngine.Object.FindObjectsOfType<BoatmanEnabler>();
                if (boatmen == null || boatmen.Length == 0)
                    return 0;

                MethodInfo onNotMet = typeof(AbstractMapLevelDependentEntity).GetMethod("OnConditionNotMet", AllFlags);
                FieldInfo toEnableField = typeof(MapLevelDependentObstacle).GetField("ToEnable", AllFlags);
                FieldInfo toDisableField = typeof(MapLevelDependentObstacle).GetField("ToDisable", AllFlags);

                for (int i = 0; i < boatmen.Length; i++)
                {
                    BoatmanEnabler b = boatmen[i];
                    if (b == null) continue;
                    b.StopAllCoroutines();
                    if (onNotMet != null)
                    {
                        try { onNotMet.Invoke(b, null); } catch { }
                    }
                    GameObject enGo = toEnableField != null ? toEnableField.GetValue(b) as GameObject : null;
                    GameObject disGo = toDisableField != null ? toDisableField.GetValue(b) as GameObject : null;
                    if (enGo != null && enGo.activeSelf) enGo.SetActive(false);
                    if (disGo != null && !disGo.activeSelf) disGo.SetActive(true);
                    disabledCount++;
                }
            }
            catch { }
            return disabledCount;
        }

        private void BackupClientOriginalSavesOnce()
        {
            if (_clientOriginalSavesBackedUp || !PlayerData.Initialized)
                return;

            try
            {
                _clientOriginalSlotIndex = Mathf.Clamp(PlayerData.CurrentSaveFileIndex, 0, 2);
                for (int i = 0; i < 3; i++)
                {
                    PlayerData slotData = PlayerData.GetDataForSlot(i);
                    _clientOriginalSavesJson[i] = slotData != null ? JsonUtility.ToJson(slotData) : string.Empty;
                }
                if (Dialoguer.ready)
                {
                    _clientOriginalDialoguerXml = Dialoguer.GetGlobalVariablesState() ?? string.Empty;
                }
                _clientOriginalSavesBackedUp = true;
                CoopOnlineInterface.SuppressClientDiskSave = true;
                CupheadCoopBootstrapper.Log("Backed up Client's original 3 save slots in memory; SuppressClientDiskSave=true.");
            }
            catch { }
        }

        private void RestoreClientOriginalSavesIfBackedUp()
        {
            if (!_clientOriginalSavesBackedUp)
                return;

            try
            {
                for (int i = 0; i < 3; i++)
                {
                    PlayerData slotData = PlayerData.GetDataForSlot(i);
                    if (slotData != null && !string.IsNullOrEmpty(_clientOriginalSavesJson[i]))
                    {
                        JsonUtility.FromJsonOverwrite(_clientOriginalSavesJson[i], slotData);
                    }
                }
                FieldInfo idxField = typeof(PlayerData).GetField("_CurrentSaveFileIndex", AllFlags);
                if (idxField != null)
                    idxField.SetValue(null, _clientOriginalSlotIndex);

                if (Dialoguer.ready && !string.IsNullOrEmpty(_clientOriginalDialoguerXml))
                {
                    Dialoguer.SetGlobalVariablesState(_clientOriginalDialoguerXml);
                }
            }
            catch { }
            finally
            {
                _clientOriginalSavesBackedUp = false;
                CoopOnlineInterface.SuppressClientDiskSave = false;
                CupheadCoopBootstrapper.Log("Restored Client's original save slots in memory; SuppressClientDiskSave=false.");
            }
        }

        public void MonitorMapPostWinAndObstacles()
        {
            if (Map.Current == null)
            {
                _lastTrackedMapInstanceId = 0;
                return;
            }

            try
            {
                int mapInstId = Map.Current.GetInstanceID();
                if (mapInstId != _lastTrackedMapInstanceId)
                {
                    _lastTrackedMapInstanceId = mapInstId;
                    _mapSceneEnteredTime = Time.unscaledTime;
                }

                float elapsedOnMap = Time.unscaledTime - _mapSceneEnteredTime;
                bool hasRegisteredEntities = AbstractMapLevelDependentEntity.RegisteredEntities != null
                    && AbstractMapLevelDependentEntity.RegisteredEntities.Count > 0;

                if (_pendingMapObstacleRefresh && !Level.Won && !hasRegisteredEntities && Map.Current.CurrentState == Map.State.Ready && elapsedOnMap > 0.25f)
                {
                    _pendingMapObstacleRefresh = false;
                    RefreshMapObstacles();
                }

                if (_transport.IsConnected)
                {
                    EnforceMapPlayersAndCameraTether(false);
                    if (Time.unscaledTime >= _nextMapBoatmanCheckTime)
                    {
                        _nextMapBoatmanCheckTime = Time.unscaledTime + 1.0f;
                        if (!BothPlayersHaveDlc)
                        {
                            DisableDlcBoatmanOnMap();
                        }
                        else
                        {
                            RefreshDlcBoatmanOnMapIfUnlocked();
                        }
                    }
                }

                // Issue #12 (v1.3.2): When entering or exiting a non-won location on the World Map (or joining),
                // ensure neither player gets stuck spinning in the "Jump" animation state!
                if (!Level.Won && Map.Current.players != null && elapsedOnMap > 0.2f)
                {
                    for (int i = 0; i < Map.Current.players.Length; i++)
                    {
                        MapPlayerController mp = Map.Current.players[i];
                        if (mp == null || mp.animator == null)
                            continue;
                        AnimatorStateInfo st = mp.animator.GetCurrentAnimatorStateInfo(0);
                        if (st.IsName("Jump") || st.IsName("WinChalice_Loop"))
                        {
                            if (mp.animator.GetInteger("X") == 0 && mp.animator.GetInteger("Y") == 0)
                            {
                                mp.animator.SetInteger("Y", -1);
                            }
                            mp.animator.SetTrigger("OnJumpComplete");
                            if (mp.state == MapPlayerController.State.Stationary && Map.Current.CurrentState == Map.State.Ready)
                            {
                                mp.Enable();
                            }
                        }
                    }
                }

                // Safety monitor: ensure players can NEVER get stuck in the Overworld victory dancing animation
                // ("Jump" / "WinChalice_Loop" with MapPlayerController.State.Stationary) after returning from a level.
                if (Map.Current.players != null && elapsedOnMap > 1.8f)
                {
                    bool notificationShowing = MapEventNotification.Current != null && MapEventNotification.Current.showing;
                    if (!notificationShowing)
                    {
                        bool anyStuckInWinDance = false;
                        for (int i = 0; i < Map.Current.players.Length; i++)
                        {
                            MapPlayerController mp = Map.Current.players[i];
                            if (mp == null || mp.state != MapPlayerController.State.Stationary)
                                continue;

                            bool isWinDanceAnim = true;
                            if (mp.animator != null)
                            {
                                AnimatorStateInfo animState = mp.animator.GetCurrentAnimatorStateInfo(0);
                                isWinDanceAnim = animState.IsName("Jump") || animState.IsName("WinChalice_Loop");
                            }

                            if (isWinDanceAnim)
                            {
                                anyStuckInWinDance = true;
                                break;
                            }
                        }

                        bool mapReadyButPlayerStillDancing = anyStuckInWinDance && Map.Current.CurrentState == Map.State.Ready && !hasRegisteredEntities;
                        bool winSequenceTimedOut = anyStuckInWinDance && elapsedOnMap > 5.0f;

                        if (mapReadyButPlayerStillDancing || winSequenceTimedOut)
                        {
                            ReleaseStuckMapWinAnimation(Map.Current);
                        }
                    }
                }
            }
            catch { }
        }

        public static void ReleaseStuckMapWinAnimation(Map map)
        {
            if (map == null)
                return;

            try
            {
                if (AbstractMapLevelDependentEntity.RegisteredEntities != null && AbstractMapLevelDependentEntity.RegisteredEntities.Count > 0)
                {
                    PropertyInfo curStateProp = typeof(AbstractMapLevelDependentEntity).GetProperty("CurrentState", AllFlags);
                    MethodInfo onAlreadyMet = typeof(AbstractMapLevelDependentEntity).GetMethod("OnConditionAlreadyMet", AllFlags);
                    for (int i = 0; i < AbstractMapLevelDependentEntity.RegisteredEntities.Count; i++)
                    {
                        AbstractMapLevelDependentEntity ent = AbstractMapLevelDependentEntity.RegisteredEntities[i];
                        if (ent == null) continue;
                        if (onAlreadyMet != null)
                        {
                            try { onAlreadyMet.Invoke(ent, null); } catch { }
                        }
                        if (curStateProp != null)
                        {
                            try { curStateProp.SetValue(ent, AbstractMapLevelDependentEntity.State.Complete, null); } catch { }
                        }
                    }
                    AbstractMapLevelDependentEntity.RegisteredEntities.Clear();
                }

                map.CurrentState = Map.State.Ready;
                Level.ResetPreviousLevelInfo();
                InterruptingPrompt.SetCanInterrupt(true);

                if (map.players != null)
                {
                    for (int i = 0; i < map.players.Length; i++)
                    {
                        MapPlayerController mp = map.players[i];
                        if (mp == null)
                            continue;

                        try { mp.OnWinComplete(); } catch { }
                        try { mp.Enable(); } catch { }
                        if (mp.animator != null)
                        {
                            try
                            {
                                mp.animator.SetTrigger("OnJumpComplete");
                                mp.animator.Play("Idle", 0, 0f);
                            }
                            catch { }
                        }
                    }
                }

                RefreshMapObstacles();
                CupheadCoopBootstrapper.Log("Released players from Overworld victory animation and restored Map.State.Ready.");
            }
            catch { }
        }

        public static void RefreshMapObstacles(bool allowWithoutMapForTest = false)
        {
            if ((!allowWithoutMapForTest && Map.Current == null) || !PlayerData.Initialized || PlayerData.Data == null)
                return;

            if (!allowWithoutMapForTest)
            {
                // Never interfere with Map.start_cr() while a post-level victory celebration / flagpole raise is running!
                if (Level.Won || (AbstractMapLevelDependentEntity.RegisteredEntities != null && AbstractMapLevelDependentEntity.RegisteredEntities.Count > 0))
                    return;
            }

            try
            {
                MethodInfo validateSuccess = typeof(AbstractMapLevelDependentEntity).GetMethod("ValidateSucess", AllFlags);
                MethodInfo onAlreadyMet = typeof(AbstractMapLevelDependentEntity).GetMethod("OnConditionAlreadyMet", AllFlags);
                MethodInfo onNotMet = typeof(AbstractMapLevelDependentEntity).GetMethod("OnConditionNotMet", AllFlags);
                FieldInfo levelsField = typeof(AbstractMapLevelDependentEntity).GetField("_levels", AllFlags);
                FieldInfo toEnableField = typeof(MapLevelDependentObstacle).GetField("ToEnable", AllFlags);
                FieldInfo toDisableField = typeof(MapLevelDependentObstacle).GetField("ToDisable", AllFlags);

                MapShmupTutorialBridgeActivator[] shmupBridges = UnityEngine.Object.FindObjectsOfType<MapShmupTutorialBridgeActivator>();
                HashSet<int> shmupManagedIds = new HashSet<int>();
                if (shmupBridges != null)
                {
                    FieldInfo bpField = typeof(MapShmupTutorialBridgeActivator).GetField("blueprintObstacle", AllFlags);
                    for (int i = 0; i < shmupBridges.Length; i++)
                    {
                        if (shmupBridges[i] == null || !shmupBridges[i].enabled || !shmupBridges[i].gameObject.activeInHierarchy || bpField == null)
                            continue;
                        MapLevelDependentObstacle bp = bpField.GetValue(shmupBridges[i]) as MapLevelDependentObstacle;
                        if (bp != null)
                        {
                            shmupManagedIds.Add(bp.GetInstanceID());
                            if (PlayerData.Data.IsFlyingTutorialCompleted)
                            {
                                if (onAlreadyMet != null) onAlreadyMet.Invoke(bp, null);
                            }
                            else
                            {
                                if (onNotMet != null) onNotMet.Invoke(bp, null);
                            }
                        }
                    }
                }

                // IMPORTANT: Only inspect MapLevelDependentObstacle (never MapFlagpole, whose Animator state machine
                // breaks if OnConditionAlreadyMet/OnConditionNotMet is invoked outside MapFlagpole.Start()!).
                MapLevelDependentObstacle[] obstacles = UnityEngine.Object.FindObjectsOfType<MapLevelDependentObstacle>();
                if (obstacles == null || validateSuccess == null || onAlreadyMet == null || onNotMet == null)
                    return;

                for (int i = 0; i < obstacles.Length; i++)
                {
                    MapLevelDependentObstacle ent = obstacles[i];
                    if (ent == null || ent is BoatmanEnabler || shmupManagedIds.Contains(ent.GetInstanceID()))
                        continue;

                    // CRITICAL FIX FOR WORLD 1 INITIAL BRIDGE ("Bridge 1"):
                    // In scene_map_world_1, Studio MDHR left a MapLevelDependentObstacle component on "Bridge 1"
                    // with _levels = [Platforming_Level_1_1] and MonoBehaviour.enabled = false (compEn = False)
                    // so that "Bridge 1" is always active from the very start of the game, whereas "Bridge 2"
                    // has MonoBehaviour.enabled = true. FindObjectsOfType returns disabled MonoBehaviours on active
                    // GameObjects, so we MUST skip any obstacle with !ent.enabled!
                    if (!ent.enabled || !ent.gameObject.activeInHierarchy || string.Equals(ent.name, "Bridge 1", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(ent.name, "Bridge 1", StringComparison.OrdinalIgnoreCase))
                        {
                            GameObject enGo = toEnableField != null ? toEnableField.GetValue(ent) as GameObject : null;
                            GameObject disGo = toDisableField != null ? toDisableField.GetValue(ent) as GameObject : null;
                            if (enGo != null && !enGo.activeSelf) enGo.SetActive(true);
                            if (disGo != null && disGo.activeSelf) disGo.SetActive(false);
                        }
                        continue;
                    }

                    if (levelsField != null)
                    {
                        Array lvls = levelsField.GetValue(ent) as Array;
                        if (lvls == null || lvls.Length == 0)
                            continue;
                    }

                    bool met = (bool)validateSuccess.Invoke(ent, null);
                    if (met)
                    {
                        onAlreadyMet.Invoke(ent, null);
                    }
                    else
                    {
                        onNotMet.Invoke(ent, null);
                    }
                }
            }
            catch { }
        }

        // =====================================================================
        // 5. DLC & VERSION VERIFICATION (Prevent Infinite DLC Loading / Crashes)
        // =====================================================================

        public static bool IsDlcSceneOrLevel(string sceneName, int levelId)
        {
            if (!string.IsNullOrEmpty(sceneName))
            {
                if (sceneName.IndexOf("_dlc", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sceneName.IndexOf("saltbaker", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sceneName.IndexOf("chalice_tutorial", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sceneName.IndexOf("chess_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sceneName.IndexOf("graveyard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sceneName.IndexOf("kitchen", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            if (levelId != 0 && Enum.IsDefined(typeof(Levels), levelId))
            {
                Levels lvl = (Levels)levelId;
                if (lvl == Levels.Kitchen || lvl == Levels.ChaliceTutorial || lvl == Levels.Graveyard || lvl == Levels.Saltbaker)
                    return true;
                if (Level.worldDLCBossLevelsWithSaltbaker != null && Array.IndexOf(Level.worldDLCBossLevelsWithSaltbaker, lvl) >= 0)
                    return true;
                if (Level.kingOfGamesLevelsWithCastle != null && Array.IndexOf(Level.kingOfGamesLevelsWithCastle, lvl) >= 0)
                    return true;
            }

            return false;
        }

        public static bool IsDlcWeapon(int weaponId)
        {
            if (weaponId == 0 || PlayerData.WeaponsDLC == null)
                return false;
            return Array.IndexOf(PlayerData.WeaponsDLC, (Weapon)weaponId) >= 0;
        }

        public static bool IsDlcCharm(int charmId)
        {
            if (charmId == 0 || PlayerData.CharmsDLC == null)
                return false;
            return Array.IndexOf(PlayerData.CharmsDLC, (Charm)charmId) >= 0;
        }

        public bool SanitizeLoadoutForDlc(ref int primaryWep, ref int secondaryWep, ref int superId, ref int charmId)
        {
            if (BothPlayersHaveDlc)
                return false;

            bool sanitized = false;
            if (IsDlcWeapon(primaryWep))
            {
                primaryWep = (int)Weapon.level_weapon_peashot;
                sanitized = true;
            }
            if (IsDlcWeapon(secondaryWep))
            {
                secondaryWep = (int)Weapon.None;
                sanitized = true;
            }
            if (IsDlcCharm(charmId))
            {
                charmId = (int)Charm.None;
                sanitized = true;
            }

            if (sanitized)
            {
                _lastDlcWarning = "AVISO: Arma/Amuleto da DLC substituido pois um dos jogadores nao possui a DLC.";
                CupheadCoopBootstrapper.Log(_lastDlcWarning);
            }
            return sanitized;
        }

        // =====================================================================
        // 8. BOSS HEALTH & KNOCKOUT GATE (LevelOutcomeSync)
        // =====================================================================

        private bool EnsureBossProperties()
        {
            Level current = Level.Current;
            if (current == null)
            {
                _cachedBossPropsLevel = null;
                _cachedBossProps = null;
                return false;
            }

            if (_cachedBossPropsLevel == current && _cachedBossProps != null)
                return true;

            _cachedBossPropsLevel = current;
            _cachedBossProps = null;

            try
            {
                FieldInfo propsField = GetFieldInHierarchy(current.GetType(), "properties");
                if (propsField == null)
                    return false;

                object propsObj = propsField.GetValue(current);
                if (propsObj == null)
                    return false;

                Type propsType = propsObj.GetType();
                _bossCurrentHealthProp = propsType.GetProperty("CurrentHealth", AllFlags);
                _bossCurrentHealthBackingField = GetFieldInHierarchy(propsType, "<CurrentHealth>k__BackingField");
                _bossTotalHealthField = GetFieldInHierarchy(propsType, "TotalHealth");
                _bossDealDamageMethod = propsType.GetMethod("DealDamage", AllFlags, null, new Type[] { typeof(float) }, null);
                _bossGetNextStateHealthTriggerMethod = propsType.GetMethod("GetNextStateHealthTrigger", AllFlags);
                _bossWinInstantlyMethod = propsType.GetMethod("WinInstantly", AllFlags);
                _bossStateIndexField = GetFieldInHierarchy(propsType, "stateIndex");
                _bossStatesArrayField = GetFieldInHierarchy(propsType, "states");
                _bossOnStateChangeField = GetFieldInHierarchy(propsType, "OnStateChange");
                _bossStateHealthTriggerField = null;
                if (_bossStatesArrayField != null && _bossStatesArrayField.FieldType.IsArray)
                {
                    Type elemType = _bossStatesArrayField.FieldType.GetElementType();
                    if (elemType != null)
                    {
                        _bossStateHealthTriggerField = GetFieldInHierarchy(elemType, "healthTrigger");
                    }
                }

                if (_bossCurrentHealthProp != null && _bossDealDamageMethod != null)
                {
                    _cachedBossProps = propsObj;
                    return true;
                }
            }
            catch { }

            return false;
        }

        private float GetBossPropertiesHealth()
        {
            if (!EnsureBossProperties())
                return -1f;
            try
            {
                return (float)_bossCurrentHealthProp.GetValue(_cachedBossProps, null);
            }
            catch
            {
                return -1f;
            }
        }

        public int GetBossPropertiesStateIndex()
        {
            if (!EnsureBossProperties() || _bossStateIndexField == null)
                return 0;
            try
            {
                return (int)_bossStateIndexField.GetValue(_cachedBossProps);
            }
            catch
            {
                return 0;
            }
        }

        private float GetBossNextPhaseTriggerHealth()
        {
            if (!EnsureBossProperties() || _bossGetNextStateHealthTriggerMethod == null || _bossTotalHealthField == null)
                return 0f;
            try
            {
                float triggerFraction = (float)_bossGetNextStateHealthTriggerMethod.Invoke(_cachedBossProps, null);
                float totalHp = (float)_bossTotalHealthField.GetValue(_cachedBossProps);
                if (triggerFraction <= 0f || totalHp <= 0f)
                    return 0f;
                return triggerFraction * totalHp;
            }
            catch
            {
                return 0f;
            }
        }

        private float ComputeClientMinAllowedBossHealth()
        {
            float minAllowedHp = 1f;
            int localStateIdx = GetBossPropertiesStateIndex();
            if (localStateIdx >= _lastHostBossStateIndex)
            {
                float nextTriggerHp = GetBossNextPhaseTriggerHealth();
                if (nextTriggerHp > 1f)
                {
                    minAllowedHp = Mathf.Max(minAllowedHp, nextTriggerHp + 0.5f);
                }
            }
            return minAllowedHp;
        }

        /// <summary>
        /// Advances an AbstractLevelProperties object strictly 1 stateIndex step at a time up to hostStateIdx,
        /// placing CurrentHealth cleanly below each step's healthTrigger while strictly >= 1f so States.Generic
        /// phases are never skipped and WinInstantly() is never triggered prematurely before LevelWin.
        /// </summary>
        public static bool AdvanceBossPropertiesStateIndex(
            object propsObj,
            int hostStateIdx,
            float hostHp,
            FieldInfo stateIndexField,
            FieldInfo statesArrayField,
            FieldInfo totalHealthField,
            FieldInfo currentHealthBackingField,
            FieldInfo onStateChangeField,
            FieldInfo stateHealthTriggerField)
        {
            if (propsObj == null || stateIndexField == null || statesArrayField == null)
                return false;

            bool advanced = false;
            try
            {
                Array states = statesArrayField.GetValue(propsObj) as Array;
                if (states == null || states.Length == 0)
                    return false;

                int targetIdx = Mathf.Clamp(hostStateIdx, 0, states.Length - 1);
                int localStateIdx = (int)stateIndexField.GetValue(propsObj);
                if (localStateIdx >= targetIdx)
                    return false;

                float totalHp = totalHealthField != null ? (float)totalHealthField.GetValue(propsObj) : 0f;

                while (localStateIdx < targetIdx)
                {
                    int nextIdx = localStateIdx + 1;
                    object nextStateObj = states.GetValue(nextIdx);

                    if (currentHealthBackingField != null && totalHp > 0f && nextStateObj != null && stateHealthTriggerField != null)
                    {
                        float nextTriggerFrac = (float)stateHealthTriggerField.GetValue(nextStateObj);
                        float nextTriggerHp = nextTriggerFrac * totalHp;

                        float lowerFloorHp = 1f;
                        if (nextIdx + 1 < states.Length)
                        {
                            object followingStateObj = states.GetValue(nextIdx + 1);
                            if (followingStateObj != null)
                            {
                                float followingFrac = (float)stateHealthTriggerField.GetValue(followingStateObj);
                                float followingHp = followingFrac * totalHp;
                                if (followingHp > 0f)
                                {
                                    lowerFloorHp = Mathf.Max(1f, followingHp + 0.5f);
                                }
                            }
                        }

                        float desiredHp;
                        if (nextIdx == targetIdx && hostHp >= 1f)
                        {
                            float upperCap = nextTriggerHp > lowerFloorHp ? (nextTriggerHp - 0.05f) : lowerFloorHp;
                            desiredHp = Mathf.Clamp(hostHp, lowerFloorHp, Mathf.Max(lowerFloorHp, upperCap));
                        }
                        else
                        {
                            float belowTrigger = nextTriggerHp - 0.25f;
                            if (belowTrigger < lowerFloorHp)
                            {
                                belowTrigger = (nextTriggerHp + lowerFloorHp) * 0.5f;
                            }
                            desiredHp = Mathf.Max(1f, belowTrigger);
                        }

                        currentHealthBackingField.SetValue(propsObj, desiredHp);
                    }

                    stateIndexField.SetValue(propsObj, nextIdx);
                    localStateIdx = nextIdx;
                    advanced = true;

                    if (onStateChangeField != null)
                    {
                        Action onStateChange = onStateChangeField.GetValue(propsObj) as Action;
                        if (onStateChange != null)
                        {
                            onStateChange();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("AdvanceBossPropertiesStateIndex warning: " + ex.Message);
            }
            return advanced;
        }

        public static bool AdvanceBossPropertiesStateIndexForTest(object propsObj, int hostStateIdx, float hostHp)
        {
            if (propsObj == null)
                return false;
            Type propsType = propsObj.GetType();
            FieldInfo stateIdxF = GetFieldInHierarchy(propsType, "stateIndex");
            FieldInfo statesF = GetFieldInHierarchy(propsType, "states");
            FieldInfo totalHpF = GetFieldInHierarchy(propsType, "TotalHealth");
            FieldInfo curHpBf = GetFieldInHierarchy(propsType, "<CurrentHealth>k__BackingField");
            FieldInfo onChangeF = GetFieldInHierarchy(propsType, "OnStateChange");
            FieldInfo trigF = null;
            if (statesF != null && statesF.FieldType.IsArray && statesF.FieldType.GetElementType() != null)
            {
                trigF = GetFieldInHierarchy(statesF.FieldType.GetElementType(), "healthTrigger");
            }
            return AdvanceBossPropertiesStateIndex(propsObj, hostStateIdx, hostHp, stateIdxF, statesF, totalHpF, curHpBf, onChangeF, trigF);
        }

        public bool SyncClientBossPhaseIndex(int hostStateIdx, float hostHp)
        {
            if (hostStateIdx > _lastHostBossStateIndex)
            {
                _lastHostBossStateIndex = hostStateIdx;
            }

            if (!EnsureBossProperties())
                return false;

            return AdvanceBossPropertiesStateIndex(
                _cachedBossProps,
                hostStateIdx,
                hostHp,
                _bossStateIndexField,
                _bossStatesArrayField,
                _bossTotalHealthField,
                _bossCurrentHealthBackingField,
                _bossOnStateChangeField,
                _bossStateHealthTriggerField);
        }

        private void MonitorBossHealthAndKnockoutGate()
        {
            if (Level.Current == null)
                return;

            if (_transport.Role == CoopRole.Host)
            {
                float currentDmg = Level.Current.timeline != null ? Level.Current.timeline.damage : 0f;
                float bossHp = GetBossPropertiesHealth();
                int stateIdx = GetBossPropertiesStateIndex();

                bool lethalDrop = bossHp >= 0f && bossHp <= 0f && _lastSentBossPropertiesHp > 0f;
                bool periodicReconcile = (_localTick % 20 == 0) && (currentDmg > 0f || bossHp >= 0f);

                if (lethalDrop || periodicReconcile)
                {
                    _lastSentBossDamage = currentDmg;
                    _lastSentBossPropertiesHp = bossHp;
                    byte[] dmgPkt = CoopProtocol.BuildLevelEvent(
                        LevelEventType.BossDamage,
                        (byte)PlayerId.PlayerOne,
                        currentDmg,
                        bossHp,
                        stateIdx);
                    _transport.Send(dmgPkt, lethalDrop);
                }
            }
            else if (_transport.Role == CoopRole.Client && !_hostConfirmedLevelWin && !Level.Current.Ending && !Level.Won)
            {
                // Client Knockout & Phase Gate (Issue #4 + v1.3.5 pre-gate backup): prevent unconfirmed local bullets
                // from killing the boss OR prematurely crossing a phase threshold before Host confirmation!
                if (EnsureBossProperties() && _bossCurrentHealthBackingField != null)
                {
                    float localHp = GetBossPropertiesHealth();
                    float minAllowedHp = ComputeClientMinAllowedBossHealth();
                    if (localHp >= 0f && localHp < minAllowedHp)
                    {
                        float safeHp = _lastHostBossCurrentHealth > minAllowedHp ? _lastHostBossCurrentHealth : minAllowedHp;
                        _bossCurrentHealthBackingField.SetValue(_cachedBossProps, safeHp);
                    }
                }

                // Client Knockout Gate for final sub-HP boss entities (VeggiesLevelCarrot, TrainLevelEngineBoss,
                // TrainLevelLollipopGhoul on Easy, BaronessLevelCastle on Easy).
                // v1.3.5: Uses _bossEntitiesCachePopulated so empty cache windows never bypass the 0.35s TTL!
                if ((Level.Current is VeggiesLevel) || (Level.Current is TrainLevel) || (Level.Current is BaronessLevel))
                {
                    if (!_bossEntitiesCachePopulated || Time.unscaledTime >= _nextBossEntitiesRefreshTime)
                    {
                        CollectActiveBossEntities(_scratchBossEntities, false);
                    }
                    for (int i = 0; i < _cachedBossEntities.Count; i++)
                    {
                        MonoBehaviour mb = _cachedBossEntities[i];
                        if (mb == null || !IsFinalSubHpBossEntity(mb))
                            continue;
                        float fhp;
                        if (TryReadEntitySubHp(mb, out fhp) && fhp > 0f && fhp < 1f)
                        {
                            TryWriteEntitySubHp(mb, 1f);
                        }
                    }
                }
            }
        }

        public void ForceClientLevelWinKnockout()
        {
            _hostConfirmedLevelWin = true;
            if (Level.Current == null || Level.Current.Ending || Level.Won)
                return;

            try
            {
                if (Level.Current is VeggiesLevel)
                {
                    VeggiesLevelCarrot[] carrots = UnityEngine.Object.FindObjectsOfType<VeggiesLevelCarrot>();
                    if (carrots != null)
                    {
                        for (int i = 0; i < carrots.Length; i++)
                        {
                            if (carrots[i] != null)
                            {
                                TryInvokeEntityDie(carrots[i]);
                            }
                        }
                    }
                }
                else if (Level.Current is TrainLevel)
                {
                    TrainLevelEngineBoss[] engines = UnityEngine.Object.FindObjectsOfType<TrainLevelEngineBoss>();
                    if (engines != null)
                    {
                        for (int i = 0; i < engines.Length; i++)
                        {
                            if (engines[i] != null)
                            {
                                TryInvokeEntityDie(engines[i]);
                            }
                        }
                    }
                    if (Level.Current.mode == Level.Mode.Easy)
                    {
                        TrainLevelLollipopGhoul[] ghouls = UnityEngine.Object.FindObjectsOfType<TrainLevelLollipopGhoul>();
                        if (ghouls != null)
                        {
                            for (int i = 0; i < ghouls.Length; i++)
                            {
                                if (ghouls[i] != null)
                                {
                                    TryInvokeEntityDie(ghouls[i]);
                                }
                            }
                        }
                    }
                }
                // Issue #5 (v1.3.0 / v1.3.2): If inside MausoleumLevel, stop ghost wave spawning, clean up ghosts,
                // and ensure MausoleumLevel.OnPreWin() -> legendarychaliceappear_cr() triggers Ms. Chalice dialogue!
                MausoleumLevel mausoleum = Level.Current as MausoleumLevel;
                if (mausoleum != null)
                {
                    FieldInfo spawnCounterField = typeof(MausoleumLevel).GetField("SPAWNCOUNTER", AllFlags);
                    if (spawnCounterField != null)
                    {
                        spawnCounterField.SetValue(null, 9999);
                    }

                    MausoleumLevelGhostBase[] ghosts = UnityEngine.Object.FindObjectsOfType<MausoleumLevelGhostBase>();
                    if (ghosts != null)
                    {
                        for (int i = 0; i < ghosts.Length; i++)
                        {
                            if (ghosts[i] != null && !ghosts[i].isDead)
                            {
                                try { ghosts[i].OnBossDeath(); } catch { }
                            }
                        }
                    }

                    FieldInfo isOverField = typeof(MausoleumLevel).GetField("isLevelOver", AllFlags);
                    bool alreadyOver = isOverField != null && (bool)isOverField.GetValue(mausoleum);
                    if (!alreadyOver)
                    {
                        MethodInfo onPreWin = typeof(MausoleumLevel).GetMethod("OnPreWin", AllFlags);
                        if (onPreWin != null)
                        {
                            onPreWin.Invoke(mausoleum, null);
                        }
                    }
                }

                if (EnsureBossProperties() && _bossWinInstantlyMethod != null)
                {
                    _bossWinInstantlyMethod.Invoke(_cachedBossProps, null);
                }
                if (!Level.Current.Ending && !Level.Won)
                {
                    MethodInfo zHackWin = typeof(Level).GetMethod("zHack_OnWin", AllFlags);
                    if (zHackWin != null) zHackWin.Invoke(Level.Current, null);
                }
                CupheadCoopBootstrapper.Log("[CoopDiag] LevelOutcome: Triggered synchronized KNOCKOUT (LevelWin) on Client for " + Level.Current.CurrentLevel);
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("ForceClientLevelWinKnockout warning: " + ex.Message);
            }
        }

        // =====================================================================
        // 9. NPC DIALOGUE AUTO-POSITIONING & INTERACTION SYNC (Issue #1 & #5)
        // =====================================================================

        /// <summary>
        /// In Cuphead (DialogueInteractionPoint.CutScene_cr and OnDrawGizmosSelected),
        /// playerOneDialoguePosition and playerTwoDialoguePosition are WORLD coordinates, NOT local offsets!
        /// Adding dip.transform.position.x shifted the target X off-position and stalled CutScene_cr.
        /// </summary>
        public static float ResolveDialogueWorldX(DialogueInteractionPoint dip, Vector2 dlgPos)
        {
            if (Mathf.Abs(dlgPos.x) > 0.001f || dip == null)
                return dlgPos.x;
            return dip.transform.position.x;
        }

        /// <summary>
        /// Snaps both the remote puppet and (after a short grace window) the local player to their exact
        /// world dialogue X coordinates (playerOneDialoguePosition.x / playerTwoDialoguePosition.x) with Grounded=true
        /// so DialogueInteractionPoint.move_cr finishes without stalling, and synchronizes dialogue start/end across PCs.
        /// </summary>
        public bool MonitorActiveDialoguesAndInteractions(bool scanAllEntities)
        {
            bool snappedRemote = false;
            try
            {
                bool isActiveNonMausoleumLevel = (Level.Current != null) && !(Level.Current is MausoleumLevel) && Map.Current == null;
                if (scanAllEntities || _cachedDialoguePoints == null || Time.unscaledTime >= _nextDialogueCacheRefreshTime)
                {
                    _cachedDialoguePoints = UnityEngine.Object.FindObjectsOfType<DialogueInteractionPoint>();
                    // During active boss fights with no dialogue points, back off TTL to 30s (0 scans during combat)
                    bool noDialoguesInBossLevel = isActiveNonMausoleumLevel && (_cachedDialoguePoints == null || _cachedDialoguePoints.Length == 0);
                    _nextDialogueCacheRefreshTime = Time.unscaledTime + (noDialoguesInBossLevel ? 30.0f : 0.5f);
                }
                DialogueInteractionPoint[] points = _cachedDialoguePoints;
                if (points != null && points.Length > 0)
                {
                    EnsureFastReflectionHandles();
                    FieldInfo convActiveField = _dlgConvActiveField;
                    FieldInfo p1PosField = _dlgP1PosField;
                    FieldInfo p2PosField = _dlgP2PosField;
                    FieldInfo groundedBf = _motorGroundedBf;
                    FieldInfo lockedBf = _motorLockedBf;

                    PlayerId localId = GetLocalPlayerId();
                    PlayerId remoteId = GetRemotePlayerId();
                    AbstractPlayerController localCtrl = PlayerManager.GetPlayer(localId);
                    AbstractPlayerController remoteCtrl = PlayerManager.GetPlayer(remoteId);

                    for (int i = 0; i < points.Length; i++)
                    {
                        DialogueInteractionPoint dip = points[i];
                        if (dip == null)
                            continue;

                        if (dip.interactor != AbstractLevelInteractiveEntity.Interactor.Either)
                        {
                            dip.interactor = AbstractLevelInteractiveEntity.Interactor.Either;
                        }

                        int dipId = dip.GetInstanceID();
                        bool isConvActive = convActiveField != null && (bool)convActiveField.GetValue(dip);
                        Vector2 p1Vec = p1PosField != null ? (Vector2)p1PosField.GetValue(dip) : Vector2.zero;
                        Vector2 p2Vec = p2PosField != null ? (Vector2)p2PosField.GetValue(dip) : Vector2.zero;
                        float p1TargetX = ResolveDialogueWorldX(dip, p1Vec);
                        float p2TargetX = ResolveDialogueWorldX(dip, p2Vec);

                        if (isConvActive)
                        {
                            if (_activeDialogueInstanceIds.Add(dipId))
                            {
                                _dialogueStartTimeByInstanceId[dipId] = Time.unscaledTime;
                                CupheadCoopBootstrapper.Log(string.Format(
                                    "[CoopDiag] Dialogue started: {0} (id={1}, P1TargetX={2:F1}, P2TargetX={3:F1})",
                                    dip.name, (int)dip.dialogueInteraction, p1TargetX, p2TargetX));

                                if (!_applyingRemoteDialogue && _transport.IsConnected)
                                {
                                    byte[] dlgStartPkt = CoopProtocol.BuildDialogueSync(
                                        1,
                                        (int)dip.dialogueInteraction,
                                        dip.transform.position.x,
                                        p1TargetX,
                                        p2TargetX);
                                    _transport.Send(dlgStartPkt, true);
                                }
                            }

                            if (remoteCtrl != null)
                            {
                                float remoteTargetX = (remoteId == PlayerId.PlayerTwo) ? p2TargetX : p1TargetX;
                                Vector3 curPos = remoteCtrl.transform.position;
                                if (Mathf.Abs(curPos.x - remoteTargetX) > 0.01f)
                                {
                                    remoteCtrl.transform.position = new Vector3(remoteTargetX, curPos.y, curPos.z);
                                }

                                LevelPlayerController remoteLvl = remoteCtrl as LevelPlayerController;
                                if (remoteLvl != null && remoteLvl.motor != null)
                                {
                                    if (groundedBf != null) groundedBf.SetValue(remoteLvl.motor, true);
                                    if (lockedBf != null) lockedBf.SetValue(remoteLvl.motor, false);
                                }
                                snappedRemote = true;
                            }

                            // Also ensure the local player reaches their dialogue target X within 0.2s (or immediately in Mausoleum)
                            // so LevelPlayerMotor.MoveToX_cr never hangs if blocked by stage geometry or camera bounds!
                            float startedAt;
                            bool shouldSnapLocal = (dip is MausoleumDialogueInteraction)
                                || (_dialogueStartTimeByInstanceId.TryGetValue(dipId, out startedAt) && (Time.unscaledTime - startedAt) >= 0.2f);
                            if (shouldSnapLocal && localCtrl != null)
                            {
                                float localTargetX = (localId == PlayerId.PlayerTwo) ? p2TargetX : p1TargetX;
                                Vector3 localPos = localCtrl.transform.position;
                                if (Mathf.Abs(localPos.x - localTargetX) > 2.0f)
                                {
                                    localCtrl.transform.position = new Vector3(localTargetX, localPos.y, localPos.z);
                                }
                                LevelPlayerController localLvl = localCtrl as LevelPlayerController;
                                if (localLvl != null && localLvl.motor != null && groundedBf != null)
                                {
                                    groundedBf.SetValue(localLvl.motor, true);
                                }
                            }
                        }
                        else if (_activeDialogueInstanceIds.Contains(dipId))
                        {
                            _activeDialogueInstanceIds.Remove(dipId);
                            _dialogueStartTimeByInstanceId.Remove(dipId);
                            CupheadCoopBootstrapper.Log("[CoopDiag] Dialogue ended: " + dip.name + " (id=" + (int)dip.dialogueInteraction + ")");

                            if (!_applyingRemoteDialogue && _transport.IsConnected)
                            {
                                byte[] dlgEndPkt = CoopProtocol.BuildDialogueSync(
                                    2,
                                    (int)dip.dialogueInteraction,
                                    dip.transform.position.x,
                                    0f,
                                    0f);
                                _transport.Send(dlgEndPkt, true);
                            }
                        }
                    }
                }

                if (scanAllEntities)
                {
                    if (Level.Current != null)
                    {
                        AbstractLevelInteractiveEntity[] lvlEntities = UnityEngine.Object.FindObjectsOfType<AbstractLevelInteractiveEntity>();
                        if (lvlEntities != null)
                        {
                            for (int i = 0; i < lvlEntities.Length; i++)
                            {
                                if (lvlEntities[i] != null && lvlEntities[i].interactor != AbstractLevelInteractiveEntity.Interactor.Either)
                                {
                                    lvlEntities[i].interactor = AbstractLevelInteractiveEntity.Interactor.Either;
                                }
                            }
                        }
                    }

                    if (Map.Current != null)
                    {
                        AbstractMapInteractiveEntity[] mapEntities = UnityEngine.Object.FindObjectsOfType<AbstractMapInteractiveEntity>();
                        if (mapEntities != null)
                        {
                            for (int i = 0; i < mapEntities.Length; i++)
                            {
                                if (mapEntities[i] != null && mapEntities[i].interactor != AbstractMapInteractiveEntity.Interactor.Either)
                                {
                                    mapEntities[i].interactor = AbstractMapInteractiveEntity.Interactor.Either;
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return snappedRemote;
        }

        private bool TryGetActiveDialogueTargetX(PlayerId playerId, out float targetX)
        {
            targetX = 0f;
            if (Level.Current == null || _activeDialogueInstanceIds.Count == 0)
                return false;

            try
            {
                DialogueInteractionPoint[] points = _cachedDialoguePoints ?? UnityEngine.Object.FindObjectsOfType<DialogueInteractionPoint>();
                if (points == null || points.Length == 0)
                    return false;

                FieldInfo convActiveField = typeof(DialogueInteractionPoint).GetField("conversationIsActive", AllFlags);
                FieldInfo p1PosField = typeof(DialogueInteractionPoint).GetField("playerOneDialoguePosition", AllFlags);
                FieldInfo p2PosField = typeof(DialogueInteractionPoint).GetField("playerTwoDialoguePosition", AllFlags);
                if (convActiveField == null)
                    return false;

                for (int i = 0; i < points.Length; i++)
                {
                    DialogueInteractionPoint dip = points[i];
                    if (dip == null || !(bool)convActiveField.GetValue(dip))
                        continue;

                    Vector2 dlgPos = (playerId == PlayerId.PlayerTwo)
                        ? (p2PosField != null ? (Vector2)p2PosField.GetValue(dip) : Vector2.zero)
                        : (p1PosField != null ? (Vector2)p1PosField.GetValue(dip) : Vector2.zero);
                    targetX = ResolveDialogueWorldX(dip, dlgPos);
                    return true;
                }
            }
            catch { }
            return false;
        }

        private void HandleDialogueSync(BinaryReader br)
        {
            byte action = br.ReadByte();
            int dialogueId = br.ReadInt32();
            float pointX = br.ReadSingle();
            float p1TargetX = br.ReadSingle();
            float p2TargetX = br.ReadSingle();
            ApplyRemoteDialogueSync(action, dialogueId, pointX, p1TargetX, p2TargetX);
        }

        public void ApplyRemoteDialogueSync(byte action, int dialogueId, float pointX, float p1TargetX, float p2TargetX)
        {
            _applyingRemoteDialogue = true;
            try
            {
                DialogueInteractionPoint[] points = UnityEngine.Object.FindObjectsOfType<DialogueInteractionPoint>();
                DialogueInteractionPoint best = null;
                float bestDist = float.MaxValue;

                if (points != null)
                {
                    for (int i = 0; i < points.Length; i++)
                    {
                        DialogueInteractionPoint p = points[i];
                        if (p == null) continue;
                        if ((int)p.dialogueInteraction == dialogueId)
                        {
                            best = p;
                            break;
                        }
                        float d = Mathf.Abs(p.transform.position.x - pointX);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            best = p;
                        }
                    }
                }

                FieldInfo convActiveField = typeof(DialogueInteractionPoint).GetField("conversationIsActive", AllFlags);
                FieldInfo groundedBf = typeof(LevelPlayerMotor).GetField("<Grounded>k__BackingField", AllFlags);
                FieldInfo lockedBf = typeof(LevelPlayerMotor).GetField("<Locked>k__BackingField", AllFlags);

                if (action == 1)
                {
                    AbstractPlayerController p1 = PlayerManager.GetPlayer(PlayerId.PlayerOne);
                    AbstractPlayerController p2 = PlayerManager.GetPlayer(PlayerId.PlayerTwo);
                    if (p1 != null)
                    {
                        p1.transform.position = new Vector3(p1TargetX, p1.transform.position.y, p1.transform.position.z);
                        LevelPlayerController l1 = p1 as LevelPlayerController;
                        if (l1 != null && l1.motor != null)
                        {
                            if (groundedBf != null) groundedBf.SetValue(l1.motor, true);
                            if (lockedBf != null) lockedBf.SetValue(l1.motor, false);
                        }
                    }
                    if (p2 != null)
                    {
                        p2.transform.position = new Vector3(p2TargetX, p2.transform.position.y, p2.transform.position.z);
                        LevelPlayerController l2 = p2 as LevelPlayerController;
                        if (l2 != null && l2.motor != null)
                        {
                            if (groundedBf != null) groundedBf.SetValue(l2.motor, true);
                            if (lockedBf != null) lockedBf.SetValue(l2.motor, false);
                        }
                    }

                    if (best != null)
                    {
                        int dipId = best.GetInstanceID();
                        _activeDialogueInstanceIds.Add(dipId);
                        _dialogueStartTimeByInstanceId[dipId] = Time.unscaledTime;
                        bool isConvActive = convActiveField != null && (bool)convActiveField.GetValue(best);
                        if (!isConvActive)
                        {
                            MausoleumDialogueInteraction mdi = best as MausoleumDialogueInteraction;
                            if (mdi != null)
                            {
                                mdi.BeginDialogue();
                            }
                            else
                            {
                                MethodInfo actMethod = typeof(DialogueInteractionPoint).GetMethod("Activate", AllFlags);
                                if (actMethod != null) actMethod.Invoke(best, null);
                            }
                        }
                    }
                    CupheadCoopBootstrapper.Log("[CoopDiag] Applied remote DialogueStart (id=" + dialogueId + ", P1X=" + p1TargetX + ", P2X=" + p2TargetX + ")");
                }
                else if (action == 2)
                {
                    if (best != null)
                    {
                        int dipId = best.GetInstanceID();
                        _activeDialogueInstanceIds.Remove(dipId);
                        _dialogueStartTimeByInstanceId.Remove(dipId);
                        bool isConvActive = convActiveField != null && (bool)convActiveField.GetValue(best);
                        if (isConvActive)
                        {
                            try { Dialoguer.EndDialogue(); } catch { }
                            MethodInfo endHandler = typeof(DialogueInteractionPoint).GetMethod("OnDialogueEndedHandler", AllFlags);
                            if (endHandler != null)
                            {
                                try { endHandler.Invoke(best, null); } catch { }
                            }
                        }
                    }
                    CupheadCoopBootstrapper.Log("[CoopDiag] Applied remote DialogueEnd (id=" + dialogueId + ")");
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("ApplyRemoteDialogueSync warning: " + ex.Message);
            }
            finally
            {
                _applyingRemoteDialogue = false;
            }
        }

        // =====================================================================
        // 10. MAUSOLEUM GHOST, PARRY & AUTHORITATIVE URN SYNC (Issue #5)
        // =====================================================================

        private static byte GetMausoleumGhostTypeByte(MausoleumLevelGhostBase g)
        {
            if (g is MausoleumLevelBigGhost) return 1;
            if (g is MausoleumLevelCircleGhost) return 2;
            if (g is MausoleumLevelDelayGhost) return 3;
            if (g is MausoleumLevelSineGhost) return 4;
            return 0; // MausoleumLevelRegularGhost
        }

        private MausoleumLevelGhostBase[] GetCachedMausoleumGhosts(bool forceRefresh = false)
        {
            if (forceRefresh || _cachedMausoleumGhosts == null || Time.unscaledTime >= _nextMausoleumGhostsRefreshTime)
            {
                _cachedMausoleumGhosts = UnityEngine.Object.FindObjectsOfType<MausoleumLevelGhostBase>();
                _nextMausoleumGhostsRefreshTime = Time.unscaledTime + 0.12f;
            }
            return _cachedMausoleumGhosts;
        }

        public void MonitorMausoleumLevel()
        {
            MausoleumLevel mausoleum = Level.Current as MausoleumLevel;
            if (mausoleum == null)
                return;

            try
            {
                int instId = mausoleum.GetInstanceID();
                if (_hookedMausoleumInstanceId != instId)
                {
                    _hookedMausoleumInstanceId = instId;
                    _sentMausoleumLose = false;
                    _parriedMausoleumGhostIds.Clear();
                    _clientBoundMausoleumGhosts.Clear();

                    FieldInfo loseGameField = typeof(MausoleumLevel).GetField("LoseGame", AllFlags);
                    if (loseGameField != null)
                    {
                        if (_transport.Role == CoopRole.Client)
                        {
                            // Prevent unparried ghosts on Client from unilaterally triggering a fake Game Over!
                            // Only the Host's urn triggers LevelEventType.LevelLose.
                            loseGameField.SetValue(mausoleum, new Action(OnClientIgnoredMausoleumLose));
                        }
                        else if (_transport.Role == CoopRole.Host)
                        {
                            Action existing = loseGameField.GetValue(mausoleum) as Action;
                            loseGameField.SetValue(mausoleum, (Action)Delegate.Combine(existing, new Action(OnHostMausoleumFailure)));
                        }
                    }
                }

                // Keep Client's LoseGame delegate suppressed in case anything resets it
                if (_transport.Role == CoopRole.Client && !_hostConfirmedLevelWin)
                {
                    FieldInfo loseGameField = typeof(MausoleumLevel).GetField("LoseGame", AllFlags);
                    if (loseGameField != null)
                    {
                        Action cur = loseGameField.GetValue(mausoleum) as Action;
                        if (cur == null || cur.Method.Name != "OnClientIgnoredMausoleumLose")
                        {
                            loseGameField.SetValue(mausoleum, new Action(OnClientIgnoredMausoleumLose));
                        }
                    }
                }

                // Sync parried ghosts across both screens (cached array, 0.12s TTL)
                MausoleumLevelGhostBase[] ghosts = GetCachedMausoleumGhosts(false);
                if (ghosts != null && ghosts.Length > 0)
                {
                    for (int i = 0; i < ghosts.Length; i++)
                    {
                        MausoleumLevelGhostBase g = ghosts[i];
                        if (g == null || !g.isDead)
                            continue;

                        int gId = g.GetInstanceID();
                        if (_parriedMausoleumGhostIds.Add(gId) && _transport.IsConnected)
                        {
                            Vector3 gPos = g.transform.position;
                            int isBig = (g is MausoleumLevelBigGhost) ? 1 : 0;
                            byte[] pkt = CoopProtocol.BuildLevelEvent(
                                LevelEventType.MausoleumGhostParried,
                                (byte)GetLocalPlayerId(),
                                gPos.x,
                                gPos.y,
                                isBig);
                            _transport.Send(pkt, true);
                        }
                    }
                }

                // Issue #5 (v1.3.2): Host broadcasts authoritative alive ghost positions & angles every 5 ticks (~12 Hz)
                // so the Client's ghosts never drift out of sync even if Random.Range diverges mid-wave!
                if (_transport.Role == CoopRole.Host && _transport.IsConnected && !Level.Current.Ending && !Level.Won && (_localTick % 5 == 0))
                {
                    int aliveCount = 0;
                    if (ghosts != null)
                    {
                        for (int i = 0; i < ghosts.Length; i++)
                        {
                            if (ghosts[i] != null && !ghosts[i].isDead)
                                aliveCount++;
                        }
                    }

                    int sendCount = Math.Min(aliveCount, 24);
                    MausoleumGhostEntry[] entries = new MausoleumGhostEntry[sendCount];
                    int idx = 0;
                    if (ghosts != null)
                    {
                        for (int i = 0; i < ghosts.Length && idx < sendCount; i++)
                        {
                            MausoleumLevelGhostBase g = ghosts[i];
                            if (g == null || g.isDead) continue;
                            entries[idx++] = new MausoleumGhostEntry
                            {
                                GhostId = g.GetInstanceID(),
                                GhostType = GetMausoleumGhostTypeByte(g),
                                PosX = g.transform.position.x,
                                PosY = g.transform.position.y,
                                AngleZ = g.transform.eulerAngles.z,
                                Speed = 0f
                            };
                        }
                    }

                    byte[] ghostSyncPkt = CoopProtocol.BuildMausoleumGhostSync(entries, idx);
                    _transport.Send(ghostSyncPkt, false);
                }
            }
            catch { }
        }

        private void HandleMausoleumGhostSync(BinaryReader br)
        {
            ushort count = br.ReadUInt16();
            MausoleumGhostEntry[] entries = new MausoleumGhostEntry[count];
            for (int i = 0; i < count; i++)
            {
                entries[i].GhostId = br.ReadInt32();
                entries[i].GhostType = br.ReadByte();
                entries[i].PosX = br.ReadSingle();
                entries[i].PosY = br.ReadSingle();
                entries[i].AngleZ = br.ReadSingle();
                entries[i].Speed = br.ReadSingle();
            }
            ApplyRemoteMausoleumGhostSync(entries);
        }

        public void ApplyRemoteMausoleumGhostSync(MausoleumGhostEntry[] entries)
        {
            if (_transport.Role != CoopRole.Client || !(Level.Current is MausoleumLevel) || Level.Current.Ending || Level.Won)
                return;

            try
            {
                MausoleumLevelGhostBase[] localGhosts = GetCachedMausoleumGhosts(false);
                if (localGhosts == null)
                    return;

                HashSet<int> usedLocalIds = new HashSet<int>();
                for (int i = 0; i < entries.Length; i++)
                {
                    MausoleumGhostEntry e = entries[i];
                    MausoleumLevelGhostBase matched = null;

                    if (_clientBoundMausoleumGhosts.TryGetValue(e.GhostId, out matched))
                    {
                        if (matched == null || matched.isDead)
                        {
                            matched = null;
                            _clientBoundMausoleumGhosts.Remove(e.GhostId);
                        }
                    }

                    if (matched == null)
                    {
                        float bestDist = float.MaxValue;
                        for (int j = 0; j < localGhosts.Length; j++)
                        {
                            MausoleumLevelGhostBase lg = localGhosts[j];
                            if (lg == null || lg.isDead || usedLocalIds.Contains(lg.GetInstanceID()))
                                continue;
                            if (GetMausoleumGhostTypeByte(lg) != e.GhostType)
                                continue;

                            float d = Vector2.Distance(new Vector2(lg.transform.position.x, lg.transform.position.y), new Vector2(e.PosX, e.PosY));
                            if (d < bestDist)
                            {
                                bestDist = d;
                                matched = lg;
                            }
                        }

                        if (matched != null)
                        {
                            _clientBoundMausoleumGhosts[e.GhostId] = matched;
                        }
                    }

                    if (matched != null)
                    {
                        usedLocalIds.Add(matched.GetInstanceID());
                        Vector3 targetPos = new Vector3(e.PosX, e.PosY, matched.transform.position.z);
                        if (Vector3.Distance(matched.transform.position, targetPos) > 120f)
                            matched.transform.position = targetPos;
                        else
                            matched.transform.position = Vector3.Lerp(matched.transform.position, targetPos, 0.7f);

                        matched.transform.eulerAngles = new Vector3(0f, 0f, e.AngleZ);
                    }
                }

                // If Host has 0 alive ghosts while Client still has leftover ghosts at wave end, clean them up
                if (entries.Length == 0 && localGhosts.Length > 0)
                {
                    for (int j = 0; j < localGhosts.Length; j++)
                    {
                        if (localGhosts[j] != null && !localGhosts[j].isDead)
                        {
                            try { localGhosts[j].OnBossDeath(); } catch { }
                        }
                    }
                }
            }
            catch { }
        }

        private void OnClientIgnoredMausoleumLose()
        {
            // Intentionally ignored on Client; Mausoleum urn failure is Host-authoritative via LevelEventType.LevelLose.
        }

        private void OnHostMausoleumFailure()
        {
            if (_sentMausoleumLose || !_transport.IsConnected || _transport.Role != CoopRole.Host)
                return;
            _sentMausoleumLose = true;
            CupheadCoopBootstrapper.Log("[CoopDiag] LevelOutcome: Host urn failed in Mausoleum; broadcasting LevelLose.");
            byte[] losePkt = CoopProtocol.BuildLevelEvent(LevelEventType.LevelLose, (byte)PlayerId.PlayerOne, 0f, 0f, (int)Levels.Mausoleum);
            _transport.Send(losePkt, true);
        }

        public void ApplyRemoteMausoleumGhostParried(Vector2 pos, bool isBigGhost)
        {
            if (Level.Current == null)
                return;

            try
            {
                MausoleumLevelGhostBase[] ghosts = GetCachedMausoleumGhosts(false);
                if (ghosts == null || ghosts.Length == 0)
                {
                    ghosts = GetCachedMausoleumGhosts(true);
                    if (ghosts == null || ghosts.Length == 0)
                        return;
                }

                MausoleumLevelGhostBase best = null;
                float bestDist = float.MaxValue;

                for (int pass = 0; pass < 2; pass++)
                {
                    best = null;
                    bestDist = float.MaxValue;
                    for (int i = 0; i < ghosts.Length; i++)
                    {
                        MausoleumLevelGhostBase g = ghosts[i];
                        if (g == null || g.isDead)
                            continue;

                        bool gIsBig = g is MausoleumLevelBigGhost;
                        if (gIsBig != isBigGhost)
                            continue;

                        float d = Vector2.Distance(new Vector2(g.transform.position.x, g.transform.position.y), pos);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            best = g;
                        }
                    }

                    if (best != null && bestDist <= 500f)
                        break;
                    if (pass == 0)
                    {
                        ghosts = GetCachedMausoleumGhosts(true) ?? new MausoleumLevelGhostBase[0];
                    }
                }

                if (best != null && bestDist <= 500f)
                {
                    _parriedMausoleumGhostIds.Add(best.GetInstanceID());
                    MethodInfo onParry = best.GetType().GetMethod("OnParry", AllFlags);
                    if (onParry != null)
                    {
                        onParry.Invoke(best, new object[] { PlayerManager.GetPlayer(GetRemotePlayerId()) });
                    }
                }
            }
            catch { }
        }

        public void ForceClientMausoleumLose()
        {
            MausoleumLevel mausoleum = Level.Current as MausoleumLevel;
            if (mausoleum == null || Level.Current.Ending || Level.Won)
                return;

            try
            {
                MethodInfo failMethod = typeof(MausoleumLevel).GetMethod("Failure", AllFlags);
                if (failMethod != null)
                {
                    failMethod.Invoke(mausoleum, null);
                }
                CupheadCoopBootstrapper.Log("[CoopDiag] LevelOutcome: Client applied authoritative MausoleumLose.");
            }
            catch { }
        }

        // =====================================================================
        // 11. MAP LEVEL BADGE & DIFFICULTY SELECTION SYNC (Issue #7)
        // =====================================================================

        private static bool IsMapStartUiActiveOrLoading(AbstractMapSceneStartUI ui)
        {
            if (ui == null)
                return false;
            return ui.CurrentState == AbstractMapSceneStartUI.State.Active
                || ui.CurrentState == AbstractMapSceneStartUI.State.Loading;
        }

        private static bool AreAllMapStartUisInactive()
        {
            if (MapDifficultySelectStartUI.Current != null && MapDifficultySelectStartUI.Current.CurrentState != AbstractMapSceneStartUI.State.Inactive)
                return false;
            if (MapConfirmStartUI.Current != null && MapConfirmStartUI.Current.CurrentState != AbstractMapSceneStartUI.State.Inactive)
                return false;
            if (MapBasicStartUI.Current != null && MapBasicStartUI.Current.CurrentState != AbstractMapSceneStartUI.State.Inactive)
                return false;
            return true;
        }

        private void MonitorMapLevelSelectSync()
        {
            if (Map.Current == null)
            {
                _wasLocalMapStartUiOpen = false;
                _isRemoteMapStartUiOpen = false;
                _remoteMapStartUiKind = 0;
                _lastSentMapStartUiKind = 0;
                return;
            }

            if (_applyingRemoteMapStartUi)
                return;

            try
            {
                // Issue #7 (v1.3.2): Only consider a UI open for local monitoring when CurrentState is Active or Loading!
                // Never treat State.Animating (which persists during Out() fade_cr) as open, preventing the infinite In()/Out() flash loop!
                byte activeKind = 0;
                AbstractMapSceneStartUI activeUi = null;

                if (IsMapStartUiActiveOrLoading(MapDifficultySelectStartUI.Current))
                {
                    activeKind = 1;
                    activeUi = MapDifficultySelectStartUI.Current;
                }
                else if (IsMapStartUiActiveOrLoading(MapConfirmStartUI.Current))
                {
                    activeKind = 2;
                    activeUi = MapConfirmStartUI.Current;
                }
                else if (IsMapStartUiActiveOrLoading(MapBasicStartUI.Current))
                {
                    activeKind = 3;
                    activeUi = MapBasicStartUI.Current;
                }

                if (_isRemoteMapStartUiOpen)
                {
                    if (AreAllMapStartUisInactive())
                    {
                        _isRemoteMapStartUiOpen = false;
                        _remoteMapStartUiKind = 0;
                    }
                    else if (activeUi != null && ReInput.isReady)
                    {
                        RouteMapStartUiInputToLocalPlayer(activeUi, ReInput.players.GetPlayer(1));
                    }
                    return;
                }

                if (Time.unscaledTime < _ignoreLocalMapStartUiOpenUntilTime)
                    return;

                if (activeKind != 0 && activeUi != null)
                {
                    string lvlName = activeUi.level ?? string.Empty;
                    int diffMode = (int)Level.CurrentMode;
                    int cursorIdx = GetMapDifficultyUiCursorIndex();

                    if (!_wasLocalMapStartUiOpen
                        || activeKind != _lastSentMapStartUiKind
                        || lvlName != _lastSentMapStartLevel
                        || diffMode != _lastSentMapStartDiff
                        || cursorIdx != _lastSentMapStartCursor)
                    {
                        _wasLocalMapStartUiOpen = true;
                        _lastSentMapStartUiKind = activeKind;
                        _lastSentMapStartLevel = lvlName;
                        _lastSentMapStartDiff = diffMode;
                        _lastSentMapStartCursor = cursorIdx;

                        byte[] pkt = CoopProtocol.BuildMapLevelSelectSync(activeKind, true, lvlName, diffMode, cursorIdx);
                        _transport.Send(pkt, true);
                    }
                }
                else if (_wasLocalMapStartUiOpen && AreAllMapStartUisInactive())
                {
                    _wasLocalMapStartUiOpen = false;
                    _ignoreLocalMapStartUiOpenUntilTime = Time.unscaledTime + 0.35f;
                    byte[] pkt = CoopProtocol.BuildMapLevelSelectSync(_lastSentMapStartUiKind, false, _lastSentMapStartLevel, _lastSentMapStartDiff, _lastSentMapStartCursor);
                    _transport.Send(pkt, true);
                    _lastSentMapStartUiKind = 0;
                }
            }
            catch { }
        }

        private static int GetMapDifficultyUiCursorIndex()
        {
            if (MapDifficultySelectStartUI.Current == null)
                return 0;
            try
            {
                FieldInfo idxField = typeof(MapDifficultySelectStartUI).GetField("index", AllFlags);
                if (idxField != null)
                    return (int)idxField.GetValue(MapDifficultySelectStartUI.Current);
            }
            catch { }
            return (int)Level.CurrentMode;
        }

        private void HandleMapLevelSelectSync(BinaryReader br)
        {
            byte uiKind = br.ReadByte();
            bool isOpen = br.ReadBoolean();
            string levelName = br.ReadString();
            int diffMode = br.ReadInt32();
            int cursorIndex = br.ReadInt32();

            ApplyRemoteMapLevelSelectSync(uiKind, isOpen, levelName, diffMode, cursorIndex);
        }

        public void ApplyRemoteMapLevelSelectSync(byte uiKind, bool isOpen, string levelName, int difficultyMode, int cursorIndex)
        {
            if (Map.Current == null)
                return;

            _applyingRemoteMapStartUi = true;
            try
            {
                AbstractMapSceneStartUI targetUi = null;
                if (uiKind == 1) targetUi = MapDifficultySelectStartUI.Current;
                else if (uiKind == 2) targetUi = MapConfirmStartUI.Current;
                else if (uiKind == 3) targetUi = MapBasicStartUI.Current;

                if (targetUi == null)
                    return;

                if (isOpen)
                {
                    _isRemoteMapStartUiOpen = true;
                    _wasLocalMapStartUiOpen = false;
                    _remoteMapStartUiKind = uiKind;
                    targetUi.level = levelName ?? string.Empty;

                    if (Enum.IsDefined(typeof(Level.Mode), difficultyMode))
                    {
                        Level.SetCurrentMode((Level.Mode)difficultyMode);
                    }

                    if (targetUi.CurrentState == AbstractMapSceneStartUI.State.Inactive)
                    {
                        MapPlayerController remoteMp = null;
                        PlayerId remoteId = GetRemotePlayerId();
                        if (Map.Current.players != null && Map.Current.players.Length > (int)remoteId)
                        {
                            remoteMp = Map.Current.players[(int)remoteId];
                        }
                        if (remoteMp == null && Map.Current.players != null && Map.Current.players.Length > 0)
                        {
                            remoteMp = Map.Current.players[0];
                        }

                        if (remoteMp != null)
                        {
                            targetUi.In(remoteMp);
                        }
                    }

                    if (ReInput.isReady)
                    {
                        RouteMapStartUiInputToLocalPlayer(targetUi, ReInput.players.GetPlayer(1));
                    }

                    if (uiKind == 1 && MapDifficultySelectStartUI.Current != null)
                    {
                        FieldInfo idxField = typeof(MapDifficultySelectStartUI).GetField("index", AllFlags);
                        FieldInfo optionsField = typeof(MapDifficultySelectStartUI).GetField("options", AllFlags);
                        MethodInfo updateCursorMethod = typeof(MapDifficultySelectStartUI).GetMethod("UpdateCursor", AllFlags);
                        FieldInfo diffTextsField = typeof(MapDifficultySelectStartUI).GetField("difficulyTexts", AllFlags);
                        FieldInfo selColorField = typeof(MapDifficultySelectStartUI).GetField("selectedColor", AllFlags);
                        FieldInfo unselColorField = typeof(MapDifficultySelectStartUI).GetField("unselectedColor", AllFlags);

                        if (idxField != null && optionsField != null)
                        {
                            Array opts = optionsField.GetValue(MapDifficultySelectStartUI.Current) as Array;
                            if (opts != null && opts.Length > 0)
                            {
                                int clampedIdx = Mathf.Clamp(cursorIndex, 0, opts.Length - 1);
                                idxField.SetValue(MapDifficultySelectStartUI.Current, clampedIdx);
                            }
                        }

                        if (updateCursorMethod != null)
                        {
                            updateCursorMethod.Invoke(MapDifficultySelectStartUI.Current, null);
                        }

                        if (diffTextsField != null && selColorField != null && unselColorField != null)
                        {
                            Array texts = diffTextsField.GetValue(MapDifficultySelectStartUI.Current) as Array;
                            Color selCol = (Color)selColorField.GetValue(MapDifficultySelectStartUI.Current);
                            Color unselCol = (Color)unselColorField.GetValue(MapDifficultySelectStartUI.Current);
                            if (texts != null)
                            {
                                for (int i = 0; i < texts.Length; i++)
                                {
                                    object txtObj = texts.GetValue(i);
                                    if (txtObj == null) continue;
                                    PropertyInfo colProp = txtObj.GetType().GetProperty("color", AllFlags);
                                    if (colProp != null)
                                    {
                                        colProp.SetValue(txtObj, (i == difficultyMode) ? selCol : unselCol, null);
                                    }
                                }
                            }
                        }
                    }
                }
                else
                {
                    _isRemoteMapStartUiOpen = false;
                    _wasLocalMapStartUiOpen = false;
                    _remoteMapStartUiKind = 0;
                    _lastSentMapStartUiKind = 0;
                    _ignoreLocalMapStartUiOpenUntilTime = Time.unscaledTime + 0.5f;

                    if (targetUi.CurrentState != AbstractMapSceneStartUI.State.Inactive)
                    {
                        targetUi.Out();
                    }
                    FieldInfo hasPopupField = typeof(AbstractMapInteractiveEntity).GetField("HasPopupOpened", AllFlags);
                    if (hasPopupField != null)
                    {
                        hasPopupField.SetValue(null, false);
                    }
                    if (ReInput.isReady)
                    {
                        RouteMapStartUiInputToLocalPlayer(targetUi, ReInput.players.GetPlayer(0));
                    }
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("ApplyRemoteMapLevelSelectSync warning: " + ex.Message);
            }
            finally
            {
                _applyingRemoteMapStartUi = false;
            }
        }

        // =====================================================================
        // CORE MULTIPLAYER CONTROLLERS & INPUT ROUTING
        // =====================================================================

        public void ForceMultiplayerPlayerTwoJoined(bool forceCleanup = true)
        {
            try
            {
                EnsureFastReflectionHandles();
                PlayerManager.Multiplayer = true;

                // Prevent "Remove Player 2" in Pause Menu (which sets slot 1 joinState = Leaving = 4)
                // and keep PlayerTwo slot marked as Joined (3) + UsingController (1) with canJoin = false
                // so PlayerManager.Update() never triggers a duplicate "PLAYER TWO JOINED" spawn on button press.
                if (_playerSlotsField != null)
                {
                    Array slots = _playerSlotsField.GetValue(null) as Array;
                    if (slots != null && slots.Length > 1)
                    {
                        object slot1 = slots.GetValue(1);
                        if (slot1 != null)
                        {
                            if (_slotCanJoinField != null)
                                _slotCanJoinField.SetValue(slot1, BoxedFalse);
                            if (_slotPromptField != null)
                                _slotPromptField.SetValue(slot1, BoxedFalse);
                            if (_slotJoinStateField != null && _boxedSlotJoined != null)
                                _slotJoinStateField.SetValue(slot1, _boxedSlotJoined); // Joined = 3
                            if (_slotCtrlStateField != null && _boxedSlotController != null)
                                _slotCtrlStateField.SetValue(slot1, _boxedSlotController); // UsingController = 1
                        }
                    }
                }

                bool spawnedAny = false;

                // If in Map and PlayerTwo does not exist yet, spawn PlayerTwo on the Map
                if (Map.Current != null && Map.Current.players != null && Map.Current.players.Length > 1 && Map.Current.players[1] == null && Map.Current.players[0] != null)
                {
                    MethodInfo mapJoin = typeof(Map).GetMethod("OnPlayerJoined", AllFlags);
                    if (mapJoin != null)
                    {
                        mapJoin.Invoke(Map.Current, new object[] { PlayerId.PlayerTwo });
                        spawnedAny = true;
                    }
                }

                // IMPORTANT: Use PlayerManager.GetPlayer(...) == null instead of !PlayerManager.DoesPlayerExist(...)!
                // DoesPlayerExist() returns false whenever a player is dead (IsDead == true), which previously caused
                // Level.OnPlayerJoined(PlayerTwo) to spawn duplicate clones of PlayerTwo upon dying!
                if (Level.Current != null && Level.Current.PlayersCreated && !Level.Current.Ending &&
                    PlayerManager.GetPlayer(PlayerId.PlayerTwo) == null && PlayerManager.GetPlayer(PlayerId.PlayerOne) != null)
                {
                    MethodInfo lvlJoin = typeof(Level).GetMethod("OnPlayerJoined", AllFlags);
                    if (lvlJoin != null)
                    {
                        lvlJoin.Invoke(Level.Current, new object[] { PlayerId.PlayerTwo });
                        spawnedAny = true;
                    }
                }

                if (forceCleanup || spawnedAny)
                {
                    CleanupDuplicatePlayerControllers();
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("ForceMultiplayerPlayerTwoJoined warning: " + ex.Message);
            }
        }

        public static int CleanupDuplicatePlayerControllers()
        {
            int removed = 0;
            try
            {
                AbstractPlayerController canonicalP1 = PlayerManager.GetPlayer(PlayerId.PlayerOne);
                AbstractPlayerController canonicalP2 = PlayerManager.GetPlayer(PlayerId.PlayerTwo);
                if (canonicalP1 == null && canonicalP2 == null)
                    return 0;

                AbstractPlayerController[] allControllers = UnityEngine.Object.FindObjectsOfType<AbstractPlayerController>();
                if (allControllers == null || allControllers.Length <= 2)
                    return 0;

                for (int i = 0; i < allControllers.Length; i++)
                {
                    AbstractPlayerController ctrl = allControllers[i];
                    if (ctrl == null)
                        continue;

                    if (ctrl.id == PlayerId.PlayerOne && canonicalP1 != null && ctrl != canonicalP1)
                    {
                        UnityEngine.Object.Destroy(ctrl.gameObject);
                        removed++;
                    }
                    else if (ctrl.id == PlayerId.PlayerTwo && canonicalP2 != null && ctrl != canonicalP2)
                    {
                        UnityEngine.Object.Destroy(ctrl.gameObject);
                        removed++;
                    }
                }
            }
            catch { }
            return removed;
        }

        private static void SetPlayerInputActions(PlayerInput pInput, Player rewiredPlayer)
        {
            if (pInput == null)
                return;
            EnsureFastReflectionHandles();
            if (_playerInputActionsBf != null)
                _playerInputActionsBf.SetValue(pInput, rewiredPlayer);
        }

        private static void DetachRemotePuppetFromMovingPlatform(AbstractPlayerController remoteCtrl)
        {
            if (remoteCtrl == null || remoteCtrl.transform.parent == null)
                return;

            try
            {
                EnsureFastReflectionHandles();
                LevelPlayerController lvl = remoteCtrl as LevelPlayerController;
                if (lvl != null && lvl.motor != null && _motorClearParentMethod != null)
                {
                    _motorClearParentMethod.Invoke(lvl.motor, null);
                }
                if (remoteCtrl.transform.parent != null)
                {
                    remoteCtrl.transform.SetParent(null, true);
                }
            }
            catch { }
        }

        /// <summary>
        /// Routes inputs across Level, Plane, World Map, Map Start Prompts (MapDifficultySelectStartUI /
        /// MapConfirmStartUI / MapBasicStartUI), Equip Menu, and Porkrind's Shop so each player controls
        /// their own character/card/drawer with 0ms local latency.
        /// </summary>
        public void ConfigureLocalAndRemoteInputs()
        {
            try
            {
                if (!ReInput.isReady)
                    return;

                Player localRewiredPlayer = ReInput.players.GetPlayer(0);
                Player unassignedRewiredPlayer = ReInput.players.GetPlayer(1);

                PlayerId localId = GetLocalPlayerId();
                PlayerId remoteId = GetRemotePlayerId();

                // 1. Level / Plane Controllers
                AbstractPlayerController localCtrl = PlayerManager.GetPlayer(localId);
                AbstractPlayerController remoteCtrl = PlayerManager.GetPlayer(remoteId);

                if (localCtrl != null && localCtrl.input != null)
                {
                    SetPlayerInputActions(localCtrl.input, localRewiredPlayer);
                    HookLocalPlayerEvents(localCtrl);

                    if (localCtrl.damageReceiver != null && !localCtrl.damageReceiver.enabled)
                        localCtrl.damageReceiver.enabled = true;
                    if (localCtrl.stats != null)
                        SetPlayerHardInvincibility(localCtrl.stats, false);

                    LevelPlayerController localLvl = localCtrl as LevelPlayerController;
                    if (localLvl != null)
                    {
                        if (localLvl.motor != null && !localLvl.motor.enabled)
                            localLvl.motor.enabled = true;
                        if (localLvl.weaponManager != null)
                        {
                            EnsureFastReflectionHandles();
                            if (_lvlWepAllowInputField != null) _lvlWepAllowInputField.SetValue(localLvl.weaponManager, BoxedTrue);
                        }
                    }

                    PlanePlayerController localPlane = localCtrl as PlanePlayerController;
                    if (localPlane != null)
                    {
                        if (localPlane.motor != null && !localPlane.motor.enabled)
                            localPlane.motor.enabled = true;
                        if (localPlane.weaponManager != null && !localPlane.weaponManager.enabled)
                            localPlane.weaponManager.enabled = true;
                    }
                }

                if (remoteCtrl != null && remoteCtrl.input != null)
                {
                    SetPlayerInputActions(remoteCtrl.input, unassignedRewiredPlayer);

                    // Prevent the remote puppet from taking fake local collision/pit damage and dying locally
                    // while the partner is still alive on their screen! Remote health & death are synced from the owner.
                    if (remoteCtrl.damageReceiver != null && remoteCtrl.damageReceiver.enabled)
                        remoteCtrl.damageReceiver.enabled = false;
                    if (remoteCtrl.stats != null)
                        SetPlayerHardInvincibility(remoteCtrl.stats, true);

                    LevelPlayerController remoteLvl = remoteCtrl as LevelPlayerController;
                    if (remoteLvl != null)
                    {
                        DetachRemotePuppetFromMovingPlatform(remoteCtrl);
                        if (remoteLvl.motor != null)
                        {
                            remoteLvl.motor.DisableInput();
                            if (remoteLvl.motor.enabled)
                                remoteLvl.motor.enabled = false;
                        }
                        if (remoteLvl.weaponManager != null)
                        {
                            EnsureFastReflectionHandles();
                            if (_lvlWepAllowInputField != null) _lvlWepAllowInputField.SetValue(remoteLvl.weaponManager, BoxedFalse);
                        }
                    }

                    PlanePlayerController remotePlane = remoteCtrl as PlanePlayerController;
                    if (remotePlane != null)
                    {
                        if (remotePlane.motor != null && remotePlane.motor.enabled)
                            remotePlane.motor.enabled = false;
                        if (remotePlane.weaponManager != null)
                        {
                            // Issue #9 (v1.3.2): Ensure PlanePlayerWeaponManager.Start() (which runs weapons.Init()
                            // and starts AbstractPlaneWeapon.fireWeapon_cr()) has initialized before disabling FixedUpdate!
                            EnsurePlaneWeaponsInitialized(remotePlane.weaponManager);
                            if (remotePlane.weaponManager.enabled)
                                remotePlane.weaponManager.enabled = false;
                        }
                    }
                }

                // 2. World Map Controllers & Map Level Start Prompts (so Client P2 can enter levels too!)
                if (Map.Current != null && Map.Current.players != null && Map.Current.players.Length > 1)
                {
                    MapPlayerController mapLocal = Map.Current.players[(int)localId];
                    MapPlayerController mapRemote = Map.Current.players[(int)remoteId];

                    if (mapLocal != null)
                    {
                        if (mapLocal.input != null)
                            SetPlayerInputActions(mapLocal.input, localRewiredPlayer);
                        if (mapLocal.motor != null && !mapLocal.motor.enabled)
                            mapLocal.motor.enabled = true;
                        if (mapLocal.animationController != null && !mapLocal.animationController.enabled)
                            mapLocal.animationController.enabled = true;
                    }

                    if (mapRemote != null)
                    {
                        if (mapRemote.input != null)
                            SetPlayerInputActions(mapRemote.input, unassignedRewiredPlayer);
                        if (mapRemote.motor != null && mapRemote.motor.enabled)
                            mapRemote.motor.enabled = false;
                        if (mapRemote.animationController != null && mapRemote.animationController.enabled)
                            mapRemote.animationController.enabled = false;
                    }

                    if (_isRemoteMapStartUiOpen)
                    {
                        RouteMapStartUiInputToLocalPlayer(MapDifficultySelectStartUI.Current, unassignedRewiredPlayer);
                        RouteMapStartUiInputToLocalPlayer(MapConfirmStartUI.Current, unassignedRewiredPlayer);
                        RouteMapStartUiInputToLocalPlayer(MapBasicStartUI.Current, unassignedRewiredPlayer);
                    }
                    else if (_transport.Role == CoopRole.Client)
                    {
                        RouteMapStartUiInputToLocalPlayer(MapDifficultySelectStartUI.Current, localRewiredPlayer);
                        RouteMapStartUiInputToLocalPlayer(MapConfirmStartUI.Current, localRewiredPlayer);
                        RouteMapStartUiInputToLocalPlayer(MapBasicStartUI.Current, localRewiredPlayer);
                    }
                }

                // 3. Equip Menu (MapEquipUI on World Map AND LevelEquipUI on Game Over screen!)
                // Issue #8 (v1.3.2): Do NOT force ReadyAndWaiting=true on remoteCard; let MonitorEquipMenuSync
                // synchronize both cards' selections, rotations, and ReadyAndWaiting states!
                if (AbstractEquipUI.Current != null)
                {
                    FieldInfo p1CardField = typeof(AbstractEquipUI).GetField("playerOne", AllFlags);
                    FieldInfo p2CardField = typeof(AbstractEquipUI).GetField("playerTwo", AllFlags);
                    if (p1CardField != null && p2CardField != null)
                    {
                        MapEquipUICard cardP1 = p1CardField.GetValue(AbstractEquipUI.Current) as MapEquipUICard;
                        MapEquipUICard cardP2 = p2CardField.GetValue(AbstractEquipUI.Current) as MapEquipUICard;

                        MapEquipUICard localCard = (_transport.Role == CoopRole.Client) ? cardP2 : cardP1;
                        MapEquipUICard remoteCard = (_transport.Role == CoopRole.Client) ? cardP1 : cardP2;

                        FieldInfo cardInputField = typeof(MapEquipUICard).GetField("playerInput", AllFlags);
                        FieldInfo inputEnabledField = typeof(MapEquipUICard).GetField("inputEnabled", AllFlags);

                        if (localCard != null)
                        {
                            if (cardInputField != null) cardInputField.SetValue(localCard, localRewiredPlayer);
                            if (inputEnabledField != null) inputEnabledField.SetValue(localCard, true);
                        }

                        if (remoteCard != null)
                        {
                            if (cardInputField != null) cardInputField.SetValue(remoteCard, unassignedRewiredPlayer);
                            if (inputEnabledField != null) inputEnabledField.SetValue(remoteCard, false);
                        }
                    }
                }

                // 4. Porkrind's Emporium (ShopScene)
                // Issue #11 (v1.3.2): Do NOT force remoteShop to Exited when localShop exits!
                // Vanilla ShopScene.OnExit() waits until BOTH players have exited; MonitorShopSceneSync syncs each player's state.
                if (ShopScene.Current != null)
                {
                    FieldInfo s1Field = typeof(ShopScene).GetField("playerOne", AllFlags);
                    FieldInfo s2Field = typeof(ShopScene).GetField("playerTwo", AllFlags);
                    if (s1Field != null && s2Field != null)
                    {
                        ShopScenePlayer shopP1 = s1Field.GetValue(ShopScene.Current) as ShopScenePlayer;
                        ShopScenePlayer shopP2 = s2Field.GetValue(ShopScene.Current) as ShopScenePlayer;

                        ShopScenePlayer localShop = (_transport.Role == CoopRole.Client) ? shopP2 : shopP1;
                        ShopScenePlayer remoteShop = (_transport.Role == CoopRole.Client) ? shopP1 : shopP2;

                        FieldInfo shopInputField = typeof(ShopScenePlayer).GetField("input", AllFlags);

                        if (localShop != null && shopInputField != null)
                        {
                            shopInputField.SetValue(localShop, localRewiredPlayer);
                        }

                        if (remoteShop != null && shopInputField != null)
                        {
                            shopInputField.SetValue(remoteShop, unassignedRewiredPlayer);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("ConfigureLocalAndRemoteInputs warning: " + ex.Message);
            }
        }

        public static void EnsurePlaneWeaponsInitialized(PlanePlayerWeaponManager wm)
        {
            if (wm == null)
                return;

            try
            {
                EnsureFastReflectionHandles();
                if (_planeWepStatesProp != null && _planeWepStatesProp.GetValue(wm, null) == null)
                {
                    if (_planeWepStartMethod != null)
                    {
                        _planeWepStartMethod.Invoke(wm, null);
                    }
                }

                if (_planeWepCurrentField != null)
                {
                    Weapon curWep = (Weapon)_planeWepCurrentField.GetValue(wm);
                    if (curWep == Weapon.None || (int)curWep == 0)
                    {
                        PlanePlayerController p = wm.GetComponent<PlanePlayerController>();
                        bool isChalice = (p != null && p.stats != null && p.stats.isChalice);
                        Weapon defaultPlaneWep = isChalice ? Weapon.plane_chalice_weapon_3way : Weapon.plane_weapon_peashot;
                        _planeWepCurrentField.SetValue(wm, defaultPlaneWep);
                    }
                }

                if (_planeWepStateProp != null && _boxedPlaneWepReady != null)
                {
                    int curState = Convert.ToInt32(_planeWepStateProp.GetValue(wm, null));
                    if (curState == 0) // Inactive = 0 -> Ready = 1
                    {
                        _planeWepStateProp.SetValue(wm, _boxedPlaneWepReady, null);
                    }
                }
            }
            catch { }
        }

        // =====================================================================
        // 12. MAP EQUIP MENU & SHOP CO-WAIT SYNC (Issues #8 & #11)
        // =====================================================================

        private void MonitorEquipMenuSync()
        {
            if (AbstractEquipUI.Current == null)
            {
                _wasLocalEquipMenuOpen = false;
                _isRemoteEquipMenuOpen = false;
                _lastSentEquipSide = 255;
                return;
            }

            if (_applyingRemoteEquipMenu)
                return;

            try
            {
                if (AbstractEquipUI.Current.state == AbstractPauseGUI.State.Animating)
                    return;

                bool isOpen = (AbstractEquipUI.Current.CurrentState == AbstractEquipUI.ActiveState.Active
                    || AbstractEquipUI.Current.state == AbstractPauseGUI.State.Paused);

                FieldInfo p1CardField = typeof(AbstractEquipUI).GetField("playerOne", AllFlags);
                FieldInfo p2CardField = typeof(AbstractEquipUI).GetField("playerTwo", AllFlags);
                if (p1CardField == null || p2CardField == null)
                    return;

                MapEquipUICard cardP1 = p1CardField.GetValue(AbstractEquipUI.Current) as MapEquipUICard;
                MapEquipUICard cardP2 = p2CardField.GetValue(AbstractEquipUI.Current) as MapEquipUICard;
                MapEquipUICard localCard = (_transport.Role == CoopRole.Client) ? cardP2 : cardP1;

                if (isOpen && localCard != null)
                {
                    if (Time.unscaledTime < _ignoreLocalEquipMenuUntilTime && !_wasLocalEquipMenuOpen && !_isRemoteEquipMenuOpen)
                        return;

                    FieldInfo sideField = typeof(MapEquipUICard).GetField("side", AllFlags);
                    FieldInfo backField = typeof(MapEquipUICard).GetField("back", AllFlags);
                    FieldInfo frontCardField = typeof(MapEquipUICard).GetField("front", AllFlags);
                    FieldInfo backSelectCardField = typeof(MapEquipUICard).GetField("backSelect", AllFlags);
                    FieldInfo frontIdxField = typeof(MapEquipUICardFront).GetField("index", AllFlags);
                    FieldInfo backIdxField = typeof(MapEquipUICardBackSelect).GetField("index", AllFlags);

                    MapEquipUICardFront localFront = frontCardField != null ? frontCardField.GetValue(localCard) as MapEquipUICardFront : null;
                    MapEquipUICardBackSelect localBackSelect = backSelectCardField != null ? backSelectCardField.GetValue(localCard) as MapEquipUICardBackSelect : null;

                    byte side = sideField != null ? (byte)Convert.ToInt32(sideField.GetValue(localCard)) : (byte)0;
                    byte backMode = backField != null ? (byte)Convert.ToInt32(backField.GetValue(localCard)) : (byte)0;
                    byte slot = (localFront != null) ? (byte)Convert.ToInt32(localFront.Slot) : (byte)0;
                    int frontIdx = (localFront != null && frontIdxField != null) ? (int)frontIdxField.GetValue(localFront) : 0;
                    int backIdx = (localBackSelect != null && backIdxField != null) ? (int)backIdxField.GetValue(localBackSelect) : 0;
                    bool ready = localCard.ReadyAndWaiting;

                    PlayerId localId = GetLocalPlayerId();
                    int pWep = 0, sWep = 0, sup = 0, chm = 0;
                    if (PlayerData.Initialized && PlayerData.Data != null)
                    {
                        PlayerData.PlayerLoadouts.PlayerLoadout ld = PlayerData.Data.Loadouts.GetPlayerLoadout(localId);
                        if (ld != null)
                        {
                            pWep = (int)ld.primaryWeapon;
                            sWep = (int)ld.secondaryWeapon;
                            sup = (int)ld.super;
                            chm = (int)ld.charm;
                            SanitizeLoadoutForDlc(ref pWep, ref sWep, ref sup, ref chm);
                        }
                    }

                    if (!_wasLocalEquipMenuOpen
                        || side != _lastSentEquipSide
                        || backMode != _lastSentEquipBack
                        || slot != _lastSentEquipSlot
                        || frontIdx != _lastSentEquipFrontIdx
                        || backIdx != _lastSentEquipBackIdx
                        || ready != _lastSentEquipReady
                        || pWep != _lastSentPrimaryWep
                        || sWep != _lastSentSecondaryWep
                        || sup != _lastSentSuper
                        || chm != _lastSentCharm)
                    {
                        if (!_wasLocalEquipMenuOpen)
                        {
                            CupheadCoopBootstrapper.Log("[CoopDiag] EquipUI opened locally; syncing to partner.");
                        }

                        _wasLocalEquipMenuOpen = true;
                        _lastSentEquipSide = side;
                        _lastSentEquipBack = backMode;
                        _lastSentEquipSlot = slot;
                        _lastSentEquipFrontIdx = frontIdx;
                        _lastSentEquipBackIdx = backIdx;
                        _lastSentEquipReady = ready;

                        byte[] pkt = CoopProtocol.BuildEquipMenuSync(
                            true,
                            (byte)localId,
                            side,
                            backMode,
                            slot,
                            frontIdx,
                            backIdx,
                            ready,
                            pWep,
                            sWep,
                            sup,
                            chm);
                        _transport.Send(pkt, true);
                    }
                }
                else if (!isOpen && (_wasLocalEquipMenuOpen || _isRemoteEquipMenuOpen))
                {
                    _wasLocalEquipMenuOpen = false;
                    _isRemoteEquipMenuOpen = false;
                    _lastSentEquipSide = 255;
                    _ignoreLocalEquipMenuUntilTime = Time.unscaledTime + 0.4f;

                    CupheadCoopBootstrapper.Log("[CoopDiag] EquipUI closed locally; syncing close and loadout to partner.");
                    byte[] pkt = CoopProtocol.BuildEquipMenuSync(
                        false,
                        (byte)GetLocalPlayerId(),
                        0, 0, 0, 0, 0, false, 0, 0, 0, 0);
                    _transport.Send(pkt, true);
                    SendLocalLoadout(true);

                    if (Map.Current != null)
                    {
                        if (_transport.Role == CoopRole.Host)
                        {
                            SendWorldSaveMirror();
                        }
                        if (BothPlayersHaveDlc)
                        {
                            RefreshDlcBoatmanOnMapIfUnlocked();
                        }
                    }
                }
            }
            catch { }
        }

        private void HandleEquipMenuSync(BinaryReader br)
        {
            bool isOpen = br.ReadBoolean();
            byte playerId = br.ReadByte();
            byte side = br.ReadByte();
            byte backMode = br.ReadByte();
            byte slot = br.ReadByte();
            int frontIdx = br.ReadInt32();
            int backIdx = br.ReadInt32();
            bool ready = br.ReadBoolean();
            int pWep = br.ReadInt32();
            int sWep = br.ReadInt32();
            int sup = br.ReadInt32();
            int chm = br.ReadInt32();

            ApplyRemoteEquipMenuSync(isOpen, playerId, side, backMode, slot, frontIdx, backIdx, ready, pWep, sWep, sup, chm);
        }

        public void ApplyRemoteEquipMenuSync(
            bool isOpen,
            byte playerId,
            byte side,
            byte backMode,
            byte slot,
            int frontIndex,
            int backIndex,
            bool readyAndWaiting,
            int primaryWep,
            int secondaryWep,
            int superId,
            int charmId)
        {
            if (AbstractEquipUI.Current == null)
                return;

            _applyingRemoteEquipMenu = true;
            try
            {
                FieldInfo p1CardField = typeof(AbstractEquipUI).GetField("playerOne", AllFlags);
                FieldInfo p2CardField = typeof(AbstractEquipUI).GetField("playerTwo", AllFlags);
                FieldInfo stateBf = typeof(AbstractPauseGUI).GetField("<state>k__BackingField", AllFlags);
                PropertyInfo curStateProp = typeof(AbstractEquipUI).GetProperty("CurrentState", AllFlags);
                MethodInfo showImm = typeof(AbstractPauseGUI).GetMethod("ShowImmediate", AllFlags);
                MethodInfo hideImm = typeof(AbstractPauseGUI).GetMethod("HideImmediate", AllFlags);

                MapEquipUICard cardP1 = p1CardField != null ? p1CardField.GetValue(AbstractEquipUI.Current) as MapEquipUICard : null;
                MapEquipUICard cardP2 = p2CardField != null ? p2CardField.GetValue(AbstractEquipUI.Current) as MapEquipUICard : null;
                MapEquipUICard localCard = (_transport.Role == CoopRole.Client) ? cardP2 : cardP1;
                MapEquipUICard remoteCard = (_transport.Role == CoopRole.Client) ? cardP1 : cardP2;

                if (isOpen)
                {
                    _isRemoteEquipMenuOpen = true;
                    _wasLocalEquipMenuOpen = true;

                    SanitizeLoadoutForDlc(ref primaryWep, ref secondaryWep, ref superId, ref charmId);
                    ApplyRemoteLoadout(GetRemotePlayerId(), primaryWep, secondaryWep, superId, charmId);

                    if (AbstractEquipUI.Current.CurrentState != AbstractEquipUI.ActiveState.Active
                        && AbstractEquipUI.Current.state != AbstractPauseGUI.State.Paused)
                    {
                        PauseManager.state = PauseManager.State.Unpaused;
                        MethodInfo pauseMethod = typeof(AbstractPauseGUI).GetMethod("Pause", AllFlags);
                        if (pauseMethod != null) pauseMethod.Invoke(AbstractEquipUI.Current, null);

                        if (AbstractEquipUI.Current.state == AbstractPauseGUI.State.Unpaused)
                        {
                            if (stateBf != null) stateBf.SetValue(AbstractEquipUI.Current, AbstractPauseGUI.State.Paused);
                            if (curStateProp != null) curStateProp.SetValue(AbstractEquipUI.Current, AbstractEquipUI.ActiveState.Active, null);
                            MethodInfo onPause = typeof(AbstractEquipUI).GetMethod("OnPause", AllFlags);
                            if (onPause != null) onPause.Invoke(AbstractEquipUI.Current, null);
                            if (showImm != null) showImm.Invoke(AbstractEquipUI.Current, null);
                        }
                        if (PauseManager.state != PauseManager.State.Paused)
                        {
                            PauseManager.Pause();
                        }
                        CupheadCoopBootstrapper.Log("[CoopDiag] Opened EquipUI via remote EquipMenuSync.");
                    }

                    FieldInfo frontCardField = typeof(MapEquipUICard).GetField("front", AllFlags);
                    FieldInfo backSelectCardField = typeof(MapEquipUICard).GetField("backSelect", AllFlags);
                    FieldInfo checkListCardField = typeof(MapEquipUICard).GetField("checkList", AllFlags);

                    MapEquipUICardFront p1Front = (cardP1 != null && frontCardField != null) ? frontCardField.GetValue(cardP1) as MapEquipUICardFront : null;
                    MapEquipUICardFront p2Front = (cardP2 != null && frontCardField != null) ? frontCardField.GetValue(cardP2) as MapEquipUICardFront : null;
                    if (p1Front != null) p1Front.Refresh();
                    if (p2Front != null) p2Front.Refresh();

                    if (remoteCard != null)
                    {
                        remoteCard.CanRotate = true;
                        FieldInfo sideField = typeof(MapEquipUICard).GetField("side", AllFlags);
                        FieldInfo backField = typeof(MapEquipUICard).GetField("back", AllFlags);
                        FieldInfo readyBf = typeof(MapEquipUICard).GetField("<ReadyAndWaiting>k__BackingField", AllFlags);

                        MapEquipUICardFront remFront = frontCardField != null ? frontCardField.GetValue(remoteCard) as MapEquipUICardFront : null;
                        MapEquipUICardBackSelect remBackSelect = backSelectCardField != null ? backSelectCardField.GetValue(remoteCard) as MapEquipUICardBackSelect : null;
                        MapEquipUIChecklist remCheckList = checkListCardField != null ? checkListCardField.GetValue(remoteCard) as MapEquipUIChecklist : null;

                        if (remFront != null)
                        {
                            MethodInfo setFrontCursor = typeof(MapEquipUICardFront).GetMethod("SetCursorPosition", AllFlags);
                            if (setFrontCursor != null)
                            {
                                setFrontCursor.Invoke(remFront, new object[] { frontIndex });
                            }
                            remFront.Refresh();
                        }

                        byte curSide = sideField != null ? (byte)Convert.ToInt32(sideField.GetValue(remoteCard)) : (byte)0;
                        byte curBack = backField != null ? (byte)Convert.ToInt32(backField.GetValue(remoteCard)) : (byte)0;

                        if (side == 0)
                        {
                            if (curSide != 0 || remoteCard.ReadyAndWaiting)
                            {
                                MethodInfo rotFront = typeof(MapEquipUICard).GetMethod("RotateToFront", AllFlags);
                                if (rotFront != null) rotFront.Invoke(remoteCard, null);
                            }
                        }
                        else
                        {
                            if (backMode == 0) // Select
                            {
                                MethodInfo rotBackSelect = typeof(MapEquipUICard).GetMethod("RotateToBackSelect", AllFlags);
                                if (rotBackSelect != null)
                                {
                                    object slotEnum = Enum.ToObject(typeof(MapEquipUICard.Slot), slot);
                                    rotBackSelect.Invoke(remoteCard, new object[] { slotEnum });
                                }
                                if (remBackSelect != null)
                                {
                                    FieldInfo backIdxField = typeof(MapEquipUICardBackSelect).GetField("index", AllFlags);
                                    MethodInfo setBackCursor = typeof(MapEquipUICardBackSelect).GetMethod("SetCursorPosition", AllFlags);
                                    MethodInfo updateText = typeof(MapEquipUICardBackSelect).GetMethod("UpdateText", AllFlags);
                                    if (backIdxField != null) backIdxField.SetValue(remBackSelect, backIndex);
                                    if (setBackCursor != null) setBackCursor.Invoke(remBackSelect, new object[] { backIndex });
                                    if (updateText != null) updateText.Invoke(remBackSelect, null);
                                }
                            }
                            else if (backMode == 1) // Ready
                            {
                                if (curSide != 1 || curBack != 1)
                                {
                                    MethodInfo rotReady = typeof(MapEquipUICard).GetMethod("RotateToBackReady", AllFlags);
                                    if (rotReady != null) rotReady.Invoke(remoteCard, null);
                                }
                            }
                            else if (backMode == 2) // Checklist
                            {
                                if (curSide != 1 || curBack != 2)
                                {
                                    MethodInfo rotCheck = typeof(MapEquipUICard).GetMethod("RotateToCheckList", AllFlags);
                                    if (rotCheck != null) rotCheck.Invoke(remoteCard, null);
                                }
                                if (remCheckList != null)
                                {
                                    remCheckList.SetCursorPosition(backIndex, false);
                                }
                            }
                        }

                        if (readyBf != null)
                        {
                            readyBf.SetValue(remoteCard, readyAndWaiting);
                        }

                        if (readyAndWaiting && localCard != null && localCard.ReadyAndWaiting)
                        {
                            MethodInfo closeMethod = typeof(AbstractEquipUI).GetMethod("Close", AllFlags);
                            if (closeMethod != null) closeMethod.Invoke(AbstractEquipUI.Current, null);
                        }
                    }
                }
                else
                {
                    _isRemoteEquipMenuOpen = false;
                    _wasLocalEquipMenuOpen = false;
                    _lastSentEquipSide = 255;
                    _ignoreLocalEquipMenuUntilTime = Time.unscaledTime + 0.45f;

                    FieldInfo readyBf = typeof(MapEquipUICard).GetField("<ReadyAndWaiting>k__BackingField", AllFlags);
                    if (readyBf != null)
                    {
                        if (cardP1 != null) readyBf.SetValue(cardP1, true);
                        if (cardP2 != null) readyBf.SetValue(cardP2, true);
                    }

                    MethodInfo closeMethod = typeof(AbstractEquipUI).GetMethod("Close", AllFlags);
                    if (closeMethod != null) closeMethod.Invoke(AbstractEquipUI.Current, null);

                    if (AbstractEquipUI.Current.state != AbstractPauseGUI.State.Unpaused)
                    {
                        if (stateBf != null) stateBf.SetValue(AbstractEquipUI.Current, AbstractPauseGUI.State.Unpaused);
                        if (curStateProp != null) curStateProp.SetValue(AbstractEquipUI.Current, AbstractEquipUI.ActiveState.Inactive, null);
                        if (hideImm != null) hideImm.Invoke(AbstractEquipUI.Current, null);
                    }
                    if (PauseManager.state == PauseManager.State.Paused && !_waitingAtLevelReadyGate && !_isPausedByPauseSync)
                    {
                        PauseManager.Unpause();
                    }

                    if (Map.Current != null && BothPlayersHaveDlc)
                    {
                        RefreshDlcBoatmanOnMapIfUnlocked();
                    }
                    CupheadCoopBootstrapper.Log("[CoopDiag] Closed EquipUI via remote EquipMenuSync.");
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("ApplyRemoteEquipMenuSync warning: " + ex.Message);
            }
            finally
            {
                _applyingRemoteEquipMenu = false;
            }
        }

        private void MonitorShopSceneSync()
        {
            if (ShopScene.Current == null)
            {
                _lastSentShopState = 255;
                _lastSentShopItemIdx = -1;
                _lastSentShopExiting = false;
                return;
            }

            if (_applyingRemoteShopState)
                return;

            try
            {
                FieldInfo s1Field = typeof(ShopScene).GetField("playerOne", AllFlags);
                FieldInfo s2Field = typeof(ShopScene).GetField("playerTwo", AllFlags);
                if (s1Field == null || s2Field == null)
                    return;

                ShopScenePlayer shopP1 = s1Field.GetValue(ShopScene.Current) as ShopScenePlayer;
                ShopScenePlayer shopP2 = s2Field.GetValue(ShopScene.Current) as ShopScenePlayer;
                ShopScenePlayer localShop = (_transport.Role == CoopRole.Client) ? shopP2 : shopP1;
                if (localShop == null)
                    return;

                FieldInfo stateField = typeof(ShopScenePlayer).GetField("state", AllFlags);
                FieldInfo idxField = typeof(ShopScenePlayer).GetField("index", AllFlags);
                FieldInfo exitingField = typeof(ShopScenePlayer).GetField("exitingShop", AllFlags);
                if (stateField == null)
                    return;

                byte curState = (byte)Convert.ToInt32(stateField.GetValue(localShop));
                int curIdx = idxField != null ? (int)idxField.GetValue(localShop) : 0;
                bool curExiting = exitingField != null && (bool)exitingField.GetValue(localShop);

                if (curState != _lastSentShopState || curIdx != _lastSentShopItemIdx || curExiting != _lastSentShopExiting)
                {
                    _lastSentShopState = curState;
                    _lastSentShopItemIdx = curIdx;
                    _lastSentShopExiting = curExiting;

                    byte[] pkt = CoopProtocol.BuildShopStateSync((byte)GetLocalPlayerId(), curState, curIdx, curExiting);
                    _transport.Send(pkt, true);
                }
            }
            catch { }
        }

        private void HandleShopStateSync(BinaryReader br)
        {
            byte playerId = br.ReadByte();
            byte shopState = br.ReadByte();
            int itemIndex = br.ReadInt32();
            bool exitingShop = br.ReadBoolean();

            ApplyRemoteShopStateSync(playerId, shopState, itemIndex, exitingShop);
        }

        public void ApplyRemoteShopStateSync(byte playerId, byte shopState, int itemIndex, bool exitingShop)
        {
            if (ShopScene.Current == null)
                return;

            _applyingRemoteShopState = true;
            try
            {
                FieldInfo s1Field = typeof(ShopScene).GetField("playerOne", AllFlags);
                FieldInfo s2Field = typeof(ShopScene).GetField("playerTwo", AllFlags);
                if (s1Field == null || s2Field == null)
                    return;

                ShopScenePlayer shopP1 = s1Field.GetValue(ShopScene.Current) as ShopScenePlayer;
                ShopScenePlayer shopP2 = s2Field.GetValue(ShopScene.Current) as ShopScenePlayer;
                ShopScenePlayer remoteShop = (_transport.Role == CoopRole.Client) ? shopP1 : shopP2;
                if (remoteShop == null)
                    return;

                FieldInfo stateField = typeof(ShopScenePlayer).GetField("state", AllFlags);
                FieldInfo idxField = typeof(ShopScenePlayer).GetField("index", AllFlags);
                FieldInfo itemsField = typeof(ShopScenePlayer).GetField("items", AllFlags);
                FieldInfo exitingField = typeof(ShopScenePlayer).GetField("exitingShop", AllFlags);
                MethodInfo updateSelMethod = typeof(ShopScenePlayer).GetMethod("UpdateSelection", AllFlags);
                MethodInfo exitMethod = typeof(ShopScenePlayer).GetMethod("Exit", AllFlags);
                MethodInfo onStartMethod = typeof(ShopScenePlayer).GetMethod("OnStart", AllFlags);
                MethodInfo shopOnExitMethod = typeof(ShopScene).GetMethod("OnExit", AllFlags);

                if (exitingField != null)
                {
                    exitingField.SetValue(remoteShop, exitingShop);
                }

                if (idxField != null && itemsField != null)
                {
                    IList itemsList = itemsField.GetValue(remoteShop) as IList;
                    if (itemsList != null && itemsList.Count > 0)
                    {
                        int clampedIdx = Mathf.Clamp(itemIndex, 0, itemsList.Count - 1);
                        idxField.SetValue(remoteShop, clampedIdx);
                        if ((shopState == 1 || shopState == 2 || shopState == 3) && updateSelMethod != null)
                        {
                            updateSelMethod.Invoke(remoteShop, null);
                        }
                    }
                }

                int curRemoteState = stateField != null ? Convert.ToInt32(stateField.GetValue(remoteShop)) : 0;
                if (shopState == 4 || shopState == 5) // Exiting = 4, Exited = 5
                {
                    if (curRemoteState != 4 && curRemoteState != 5 && exitMethod != null)
                    {
                        exitMethod.Invoke(remoteShop, null);
                    }
                    if (shopState == 5 && stateField != null)
                    {
                        stateField.SetValue(remoteShop, Enum.ToObject(stateField.FieldType, 5));
                        if (shopOnExitMethod != null)
                        {
                            // Vanilla ShopScene.OnExit() checks BOTH playerOne.state and playerTwo.state
                            // and only starts exit_cr() if BOTH players have exited!
                            shopOnExitMethod.Invoke(ShopScene.Current, null);
                        }
                    }
                    CupheadCoopBootstrapper.Log("[CoopDiag] Shop: Partner state=" + shopState + " (waiting for both players to press Exit).");
                }
                else if (shopState == 1 && (curRemoteState == 4 || curRemoteState == 5))
                {
                    if (stateField != null)
                    {
                        stateField.SetValue(remoteShop, Enum.ToObject(stateField.FieldType, 1));
                    }
                    if (onStartMethod != null)
                    {
                        onStartMethod.Invoke(remoteShop, null);
                    }
                    CupheadCoopBootstrapper.Log("[CoopDiag] Shop: Partner canceled Exit and returned to browsing.");
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("ApplyRemoteShopStateSync warning: " + ex.Message);
            }
            finally
            {
                _applyingRemoteShopState = false;
            }
        }

        private static void RouteMapStartUiInputToLocalPlayer(AbstractMapSceneStartUI startUi, Player localRewiredPlayer)
        {
            if (startUi == null || localRewiredPlayer == null)
                return;
            FieldInfo playerField = typeof(AbstractMapSceneStartUI).GetField("player", AllFlags);
            if (playerField != null)
            {
                playerField.SetValue(startUi, localRewiredPlayer);
            }
        }

        public static void StopAllResidualPlayerMovement()
        {
            try
            {
                PlayerId[] ids = new PlayerId[] { PlayerId.PlayerOne, PlayerId.PlayerTwo };
                for (int i = 0; i < ids.Length; i++)
                {
                    AbstractPlayerController ctrl = PlayerManager.GetPlayer(ids[i]);
                    if (ctrl == null) continue;

                    Rigidbody2D rb = ctrl.GetComponent<Rigidbody2D>();
                    if (rb != null) rb.velocity = Vector2.zero;

                    LevelPlayerController lvl = ctrl as LevelPlayerController;
                    if (lvl != null)
                    {
                        if (lvl.motor != null)
                        {
                            lvl.motor.DisableInput();
                            lvl.motor.EnableInput();
                        }
                        if (lvl.weaponManager != null && lvl.weaponManager.IsShooting)
                        {
                            lvl.weaponManager.IsShooting = false;
                            MethodInfo endBasic = typeof(LevelPlayerWeaponManager).GetMethod("EndBasic", AllFlags);
                            if (endBasic != null) endBasic.Invoke(lvl.weaponManager, null);
                        }
                    }

                    PlanePlayerController pl = ctrl as PlanePlayerController;
                    if (pl != null && pl.weaponManager != null && pl.weaponManager.IsShooting)
                    {
                        pl.weaponManager.IsShooting = false;
                        MethodInfo endBasic = typeof(PlanePlayerWeaponManager).GetMethod("EndBasic", AllFlags);
                        if (endBasic != null) endBasic.Invoke(pl.weaponManager, null);
                    }
                }

                if (Map.Current != null && Map.Current.players != null)
                {
                    FieldInfo axisField = typeof(MapPlayerMotor).GetField("axis", AllFlags);
                    PropertyInfo velProp = typeof(MapPlayerMotor).GetProperty("velocity", AllFlags);
                    for (int i = 0; i < Map.Current.players.Length; i++)
                    {
                        MapPlayerController mp = Map.Current.players[i];
                        if (mp == null) continue;
                        Rigidbody2D mrb = mp.GetComponent<Rigidbody2D>();
                        if (mrb != null) mrb.velocity = Vector2.zero;
                        if (mp.motor != null)
                        {
                            if (axisField != null) axisField.SetValue(mp.motor, Vector2.zero);
                            if (velProp != null) velProp.SetValue(mp.motor, Vector2.zero, null);
                        }
                        if (mp.animator != null)
                        {
                            mp.animator.SetInteger("Speed", 0);
                            if (mp.animator.GetInteger("X") == 0 && mp.animator.GetInteger("Y") == 0)
                            {
                                mp.animator.SetInteger("Y", -1);
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private void RestoreDefaultInputs()
        {
            try
            {
                if (!ReInput.isReady)
                    return;

                StopAllResidualPlayerMovement();

                AbstractPlayerController p1 = PlayerManager.GetPlayer(PlayerId.PlayerOne);
                if (p1 != null)
                {
                    if (p1.input != null)
                        SetPlayerInputActions(p1.input, ReInput.players.GetPlayer(0));
                    if (p1.damageReceiver != null)
                        p1.damageReceiver.enabled = true;
                    if (p1.stats != null)
                        SetPlayerHardInvincibility(p1.stats, false);

                    LevelPlayerController l1 = p1 as LevelPlayerController;
                    if (l1 != null)
                    {
                        if (l1.motor != null)
                        {
                            l1.motor.enabled = true;
                            l1.motor.EnableInput();
                        }
                        if (l1.weaponManager != null)
                        {
                            l1.weaponManager.enabled = true;
                            FieldInfo allowField = typeof(LevelPlayerWeaponManager).GetField("allowInput", AllFlags);
                            if (allowField != null) allowField.SetValue(l1.weaponManager, true);
                        }
                    }

                    PlanePlayerController pl1 = p1 as PlanePlayerController;
                    if (pl1 != null)
                    {
                        if (pl1.motor != null) pl1.motor.enabled = true;
                        if (pl1.weaponManager != null) pl1.weaponManager.enabled = true;
                    }
                }

                AbstractPlayerController p2 = PlayerManager.GetPlayer(PlayerId.PlayerTwo);
                if (p2 != null)
                {
                    if (p2.input != null)
                        SetPlayerInputActions(p2.input, ReInput.players.GetPlayer(1));
                    if (p2.damageReceiver != null)
                        p2.damageReceiver.enabled = true;
                    if (p2.stats != null)
                        SetPlayerHardInvincibility(p2.stats, false);
                }

                // Issue #12 (v1.3.2): Also restore World Map PlayerOne input, motor, and animationController!
                if (Map.Current != null && Map.Current.players != null && Map.Current.players.Length > 0)
                {
                    MapPlayerController mapP1 = Map.Current.players[0];
                    if (mapP1 != null)
                    {
                        if (mapP1.input != null)
                            SetPlayerInputActions(mapP1.input, ReInput.players.GetPlayer(0));
                        if (mapP1.motor != null)
                            mapP1.motor.enabled = true;
                        if (mapP1.animationController != null)
                            mapP1.animationController.enabled = true;
                    }
                }
            }
            catch { }
        }

        public static void SetPlayerHardInvincibility(PlayerStatsManager stats, bool invincible)
        {
            if (stats == null)
                return;
            EnsureFastReflectionHandles();
            if (_statsHardInvincField != null)
                _statsHardInvincField.SetValue(stats, invincible ? BoxedTrue : BoxedFalse);
        }

        public static bool GetPlayerHardInvincibility(PlayerStatsManager stats)
        {
            if (stats == null)
                return false;
            EnsureFastReflectionHandles();
            return _statsHardInvincField != null && (bool)_statsHardInvincField.GetValue(stats);
        }

        public void SendLocalLoadout(bool force)
        {
            try
            {
                if (!_transport.IsConnected || !PlayerData.Initialized || PlayerData.Data == null)
                    return;

                PlayerId localId = GetLocalPlayerId();
                PlayerData.PlayerLoadouts.PlayerLoadout loadout = PlayerData.Data.Loadouts.GetPlayerLoadout(localId);
                if (loadout == null)
                    return;

                int pWep = (int)loadout.primaryWeapon;
                int sWep = (int)loadout.secondaryWeapon;
                int sup = (int)loadout.super;
                int chm = (int)loadout.charm;

                if (SanitizeLoadoutForDlc(ref pWep, ref sWep, ref sup, ref chm))
                {
                    loadout.primaryWeapon = (Weapon)pWep;
                    loadout.secondaryWeapon = (Weapon)sWep;
                    loadout.super = (Super)sup;
                    loadout.charm = (Charm)chm;
                    loadout.HasEquippedSecondaryRegularWeapon = (sWep != (int)Weapon.None && sWep != 0);
                }

                if (!force &&
                    pWep == _lastSentPrimaryWep &&
                    sWep == _lastSentSecondaryWep &&
                    sup == _lastSentSuper &&
                    chm == _lastSentCharm)
                {
                    return;
                }

                _lastSentPrimaryWep = pWep;
                _lastSentSecondaryWep = sWep;
                _lastSentSuper = sup;
                _lastSentCharm = chm;

                byte[] pkt = CoopProtocol.BuildLoadoutSync((byte)localId, pWep, sWep, sup, chm);
                _transport.Send(pkt, true);
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("SendLocalLoadout warning: " + ex.Message);
            }
        }

        public static void SetPlayerCurrencyExact(PlayerId player, int targetCoins)
        {
            if (!PlayerData.Initialized || PlayerData.Data == null)
                return;
            int clamped = Math.Max(0, targetCoins);
            int current = PlayerData.Data.GetCurrency(player);
            if (current != clamped)
            {
                PlayerData.Data.AddCurrency(player, clamped - current);
            }
        }

        public void MirrorAndSyncPlayerInventories(bool forceSend)
        {
            try
            {
                if (!PlayerData.Initialized || PlayerData.Data == null)
                    return;

                EnsureFastReflectionHandles();
                if (_pdInventoriesField == null || _invsP1Field == null || _invsP2Field == null)
                    return;
                if (_invWepsField == null || _invSupsField == null || _invChmsField == null)
                    return;

                object inventories = _pdInventoriesField.GetValue(PlayerData.Data);
                if (inventories == null)
                    return;

                object invP1 = _invsP1Field.GetValue(inventories);
                object invP2 = _invsP2Field.GetValue(inventories);
                if (invP1 == null || invP2 == null)
                    return;

                IList w1 = _invWepsField.GetValue(invP1) as IList;
                IList w2 = _invWepsField.GetValue(invP2) as IList;
                IList s1 = _invSupsField.GetValue(invP1) as IList;
                IList s2 = _invSupsField.GetValue(invP2) as IList;
                IList c1 = _invChmsField.GetValue(invP1) as IList;
                IList c2 = _invChmsField.GetValue(invP2) as IList;

                int p1ItemsBefore = (w1 != null ? w1.Count : 0) + (s1 != null ? s1.Count : 0) + (c1 != null ? c1.Count : 0);

                MirrorList(w1, w2);
                MirrorList(s1, s2);
                MirrorList(c1, c2);

                int p1ItemsAfter = (w1 != null ? w1.Count : 0) + (s1 != null ? s1.Count : 0) + (c1 != null ? c1.Count : 0);
                int coinsP1 = PlayerData.Data.GetCurrency(PlayerId.PlayerOne);
                int coinsP2 = PlayerData.Data.GetCurrency(PlayerId.PlayerTwo);

                // In singleplayer Cuphead, every collected coin adds +1 to BOTH PlayerOne and PlayerTwo, while only
                // PlayerOne spends coins in Porkrind's Shop - leaving PlayerTwo with up to 33+ unspent coins!
                // Because we mirror all unlocked weapons/supers/charms from PlayerOne to PlayerTwo, PlayerOne's coin
                // balance is authoritative unless PlayerTwo just bought a new item inside ShopScene.
                bool p2BoughtInShop = (ShopScene.Current != null && p1ItemsAfter > p1ItemsBefore && coinsP2 < coinsP1);
                int authoritativeCoins = p2BoughtInShop ? coinsP2 : coinsP1;
                SetPlayerCurrencyExact(PlayerId.PlayerOne, authoritativeCoins);
                SetPlayerCurrencyExact(PlayerId.PlayerTwo, authoritativeCoins);

                int totalCount = p1ItemsAfter + authoritativeCoins * 2;

                // CRITICAL: Only the Host (or a Client who just purchased an item in Porkrind's Shop) may broadcast
                // InventorySync! Otherwise a Client with 33 coins on their local save slot before WorldSaveMirror arrives
                // would overwrite the Host's fresh save with 33 coins!
                bool canBroadcastInventory = (_transport.Role == CoopRole.Host) || p2BoughtInShop;
                if (_transport.IsConnected && canBroadcastInventory && (forceSend || totalCount != _lastSyncedInventoryCount))
                {
                    _lastSyncedInventoryCount = totalCount;
                    int[] weps = ListToIntArray(w1);
                    int[] sups = ListToIntArray(s1);
                    int[] chms = ListToIntArray(c1);
                    byte[] pkt = CoopProtocol.BuildInventorySync(
                        weps,
                        sups,
                        chms,
                        authoritativeCoins,
                        authoritativeCoins);
                    _transport.Send(pkt, true);
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("MirrorAndSyncPlayerInventories warning: " + ex.Message);
            }
        }

        private static void MirrorList(IList a, IList b)
        {
            if (a == null || b == null) return;
            for (int i = 0; i < a.Count; i++)
            {
                object item = a[i];
                if (!b.Contains(item)) b.Add(item);
            }
            for (int i = 0; i < b.Count; i++)
            {
                object item = b[i];
                if (!a.Contains(item)) a.Add(item);
            }
        }

        private static int[] ListToIntArray(IList list)
        {
            if (list == null) return new int[0];
            int[] arr = new int[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                arr[i] = Convert.ToInt32(list[i]);
            }
            return arr;
        }

        private void HookLocalPlayerEvents(AbstractPlayerController localCtrl)
        {
            if (_hookedLocalPlayer == localCtrl || localCtrl == null)
                return;

            _hookedLocalPlayer = localCtrl;

            if (localCtrl.stats != null)
            {
                localCtrl.stats.OnPlayerDeathEvent += OnLocalPlayerDeath;
                localCtrl.stats.OnPlayerReviveEvent += OnLocalPlayerRevive;
            }

            LevelPlayerController lvlCtrl = localCtrl as LevelPlayerController;
            if (lvlCtrl != null && lvlCtrl.weaponManager != null)
            {
                HookComponentActionField(lvlCtrl.weaponManager, "OnExStart", new Action(OnLocalExStarted));
                HookComponentActionField(lvlCtrl.weaponManager, "OnSuperStart", new Action(OnLocalSuperStarted));
            }

            PlanePlayerController planeCtrl = localCtrl as PlanePlayerController;
            if (planeCtrl != null && planeCtrl.weaponManager != null)
            {
                HookComponentActionField(planeCtrl.weaponManager, "OnExStartEvent", new Action(OnLocalExStarted));
                HookComponentActionField(planeCtrl.weaponManager, "OnSuperStartEvent", new Action(OnLocalSuperStarted));
            }
        }

        private static void HookComponentActionField(object target, string fieldName, Action handler)
        {
            if (target == null) return;
            FieldInfo fi = target.GetType().GetField(fieldName, AllFlags);
            if (fi == null) return;
            Action current = fi.GetValue(target) as Action;
            fi.SetValue(target, (Action)Delegate.Combine(current, handler));
        }

        private void OnLocalExStarted()
        {
            if (!_transport.IsConnected || _applyingRemoteWeaponAction)
                return;
            PlayerId localId = GetLocalPlayerId();
            AbstractPlayerController ctrl = PlayerManager.GetPlayer(localId);
            LevelPlayerController lvl = ctrl as LevelPlayerController;
            float ax = lvl != null && lvl.motor != null ? lvl.motor.LookDirection.x.Value : 1f;
            float ay = lvl != null && lvl.motor != null ? lvl.motor.LookDirection.y.Value : 0f;
            byte[] pkt = CoopProtocol.BuildWeaponAction((byte)localId, WeaponActionType.ExStart, 0, ax, ay);
            _transport.Send(pkt, true);
        }

        private void OnLocalSuperStarted()
        {
            if (!_transport.IsConnected || _applyingRemoteWeaponAction)
                return;
            PlayerId localId = GetLocalPlayerId();
            byte[] pkt = CoopProtocol.BuildWeaponAction((byte)localId, WeaponActionType.SuperStart, 0, 1f, 0f);
            _transport.Send(pkt, true);
        }

        private void OnLocalPlayerDeath(PlayerId playerId)
        {
            if (!_transport.IsConnected || _applyingRemoteDeath)
                return;
            AbstractPlayerController p = PlayerManager.GetPlayer(playerId);
            Vector3 pos = p != null ? p.transform.position : Vector3.zero;
            byte[] pkt = CoopProtocol.BuildLevelEvent(LevelEventType.PlayerDeath, (byte)playerId, pos.x, pos.y, 0);
            _transport.Send(pkt, true);
        }

        private void OnLocalPlayerRevive(PlayerId playerId)
        {
            if (!_transport.IsConnected)
                return;
            AbstractPlayerController p = PlayerManager.GetPlayer(playerId);
            Vector3 pos = p != null ? p.transform.position : Vector3.zero;
            byte[] pkt = CoopProtocol.BuildLevelEvent(LevelEventType.PlayerRevive, (byte)playerId, pos.x, pos.y, 0);
            _transport.Send(pkt, true);
        }

        private void MonitorDeathEffectsAndRevives()
        {
            if (Level.Current == null)
                return;

            AbstractPlayerController p1 = PlayerManager.GetPlayer(PlayerId.PlayerOne);
            AbstractPlayerController p2 = PlayerManager.GetPlayer(PlayerId.PlayerTwo);
            bool anyDead = (p1 != null && p1.IsDead) || (p2 != null && p2.IsDead);
            if (anyDead)
            {
                _lastAnyPlayerDeadTime = Time.unscaledTime;
            }
            else if ((Time.unscaledTime - _lastAnyPlayerDeadTime) > 1.5f)
            {
                return;
            }

            if (_localTick % 6 != 0)
                return;

            try
            {
                PlayerDeathEffect[] effects = UnityEngine.Object.FindObjectsOfType<PlayerDeathEffect>();
                if (effects == null || effects.Length == 0)
                    return;

                FieldInfo exitingField = typeof(PlayerDeathEffect).GetField("exiting", AllFlags);
                FieldInfo playerIdField = typeof(PlayerDeathEffect).GetField("playerId", AllFlags);
                FieldInfo parrySwitchField = typeof(PlayerDeathEffect).GetField("parrySwitch", AllFlags);
                if (exitingField == null || playerIdField == null)
                    return;

                for (int i = 0; i < effects.Length; i++)
                {
                    PlayerDeathEffect eff = effects[i];
                    if (eff == null) continue;

                    int instId = eff.GetInstanceID();
                    bool isExiting = (bool)exitingField.GetValue(eff);
                    if (!isExiting || _processedDeathEffects.Contains(instId))
                        continue;

                    _processedDeathEffects.Add(instId);
                    PlayerId deadPlayerId = (PlayerId)playerIdField.GetValue(eff);
                    Component parrySwitch = parrySwitchField != null ? parrySwitchField.GetValue(eff) as Component : null;
                    bool wasParried = parrySwitch != null && !parrySwitch.gameObject.activeSelf;

                    Vector3 pos = eff.transform.position;
                    LevelEventType evtType = wasParried ? LevelEventType.PlayerRevive : LevelEventType.PlayerStealHealthRevive;
                    byte[] pkt = CoopProtocol.BuildLevelEvent(evtType, (byte)deadPlayerId, pos.x, pos.y, 1);
                    _transport.Send(pkt, true);
                }
            }
            catch { }
        }

        private void MonitorKingDiceBoard()
        {
            if (Level.Current == null || !Level.IsDicePalaceMain)
                return;

            try
            {
                DicePalaceMainLevel diceLvl = Level.Current as DicePalaceMainLevel;
                if (diceLvl == null)
                    return;

                FieldInfo gmField = typeof(DicePalaceMainLevel).GetField("gameManager", AllFlags);
                if (gmField == null)
                    return;

                DicePalaceMainLevelGameManager gm = gmField.GetValue(diceLvl) as DicePalaceMainLevelGameManager;
                if (gm == null)
                    return;

                if (_transport.Role == CoopRole.Host && !_sentKingDiceBoardInit)
                {
                    _sentKingDiceBoardInit = true;
                    int[] hearts = DicePalaceMainLevelGameInfo.HEART_INDEXES;
                    int packedHearts = 0;
                    if (hearts != null && hearts.Length >= 3)
                    {
                        packedHearts = (hearts[0] & 0xFF) | ((hearts[1] & 0xFF) << 8) | ((hearts[2] & 0xFF) << 16);
                    }
                    byte[] boardPkt = CoopProtocol.BuildLevelEvent(
                        LevelEventType.KingDiceBoardSync,
                        0,
                        DicePalaceMainLevelGameInfo.PLAYER_SPACES_MOVED,
                        DicePalaceMainLevelGameInfo.TURN_COUNTER,
                        packedHearts);
                    _transport.Send(boardPkt, true);
                }

                FieldInfo diceField = typeof(DicePalaceMainLevelGameManager).GetField("dice", AllFlags);
                if (diceField == null)
                    return;

                DicePalaceMainLevelDice dice = diceField.GetValue(gm) as DicePalaceMainLevelDice;
                if (dice == null)
                    return;

                if (!dice.waitingToRoll && dice.GetInstanceID() != _lastSyncedDiceInstanceId)
                {
                    _lastSyncedDiceInstanceId = dice.GetInstanceID();
                    int rolledVal = (int)dice.roll;
                    byte[] rollPkt = CoopProtocol.BuildLevelEvent(
                        LevelEventType.KingDiceRoll,
                        (byte)GetLocalPlayerId(),
                        DicePalaceMainLevelGameInfo.PLAYER_SPACES_MOVED,
                        0f,
                        rolledVal);
                    _transport.Send(rollPkt, true);
                }
            }
            catch { }
        }

        private void MonitorLevelCoins()
        {
            if (Level.Current == null)
                return;

            try
            {
                if (_cachedLevelCoins == null)
                {
                    _cachedLevelCoins = UnityEngine.Object.FindObjectsOfType<LevelCoin>() ?? new LevelCoin[0];
                }
                LevelCoin[] coins = _cachedLevelCoins;
                if (coins.Length == 0)
                    return;

                FieldInfo collectedField = typeof(LevelCoin).GetField("_collected", AllFlags);
                if (collectedField == null)
                    return;

                for (int i = 0; i < coins.Length; i++)
                {
                    LevelCoin coin = coins[i];
                    if (coin == null) continue;
                    bool isCollected = (bool)collectedField.GetValue(coin);
                    if (!isCollected) continue;

                    int hash = GetStableStringHash(coin.GlobalID);
                    if (_syncedCoinHashes.Add(hash))
                    {
                        byte[] pkt = CoopProtocol.BuildLevelEvent(
                            LevelEventType.CoinCollected,
                            (byte)GetLocalPlayerId(),
                            0f,
                            0f,
                            hash);
                        _transport.Send(pkt, true);
                    }
                }
            }
            catch { }
        }

        private void MonitorMapDjimmiWish()
        {
            if (Map.Current == null || !PlayerData.Initialized || PlayerData.Data == null)
                return;

            try
            {
                bool active = PlayerData.Data.DjimmiActivatedCurrentRegion();
                if (active && !_lastDjimmiState)
                {
                    _lastDjimmiState = true;
                    byte[] pkt = CoopProtocol.BuildLevelEvent(LevelEventType.DjimmiActivated, (byte)GetLocalPlayerId(), 0f, 0f, 1);
                    _transport.Send(pkt, true);
                }
                else if (!active)
                {
                    _lastDjimmiState = false;
                }
            }
            catch { }
        }

        private static int GetStableStringHash(string str)
        {
            if (string.IsNullOrEmpty(str)) return 0;
            unchecked
            {
                int hash = 23;
                for (int i = 0; i < str.Length; i++)
                {
                    hash = hash * 31 + str[i];
                }
                return hash;
            }
        }

        // =====================================================================
        // 13. UNIVERSAL DAMAGE RECEIVER SYNC, BOSS ENTITY SYNC & ENEMY SYNC (v1.3.3)
        // =====================================================================

        private static readonly string[] SubHpCandidateFieldNames = new string[]
        {
            "hp", "health", "currentHP", "HP", "Health", "boxHealth"
        };

        private static FieldInfo GetCachedSubHpField(Type type)
        {
            if (type == null) return null;
            FieldInfo cached;
            if (_subHpFieldCache.TryGetValue(type, out cached))
                return cached;

            FieldInfo found = null;
            for (int i = 0; i < SubHpCandidateFieldNames.Length; i++)
            {
                FieldInfo cand = GetFieldInHierarchy(type, SubHpCandidateFieldNames[i]);
                if (cand != null && cand.FieldType == typeof(float))
                {
                    found = cand;
                    break;
                }
            }

            _subHpFieldCache[type] = found;
            return found;
        }

        private static bool IsFinalSubHpBossEntity(Component comp)
        {
            if (comp is VeggiesLevelCarrot || comp is TrainLevelEngineBoss)
                return true;
            if (comp is TrainLevelLollipopGhoul)
                return Level.Current != null && Level.Current.mode == Level.Mode.Easy;
            if (comp is BaronessLevelCastle)
                return Level.Current != null && Level.Current.mode == Level.Mode.Easy;
            return false;
        }

        public static bool TryReadEntitySubHp(Component comp, out float hp)
        {
            hp = -1f;
            if (comp == null) return false;

            AbstractPlatformingLevelEnemy plat = comp as AbstractPlatformingLevelEnemy;
            if (plat != null)
            {
                hp = plat.Dead ? 0f : plat.Health;
                return true;
            }

            RobotLevelRobotBodyPart robotPart = comp as RobotLevelRobotBodyPart;
            if (robotPart != null)
            {
                EnsureFastReflectionHandles();
                if (_robotPartHealthArrField != null && _robotPartCurrentField != null)
                {
                    try
                    {
                        float[] arr = _robotPartHealthArrField.GetValue(robotPart) as float[];
                        int idx = Convert.ToInt32(_robotPartCurrentField.GetValue(robotPart));
                        if (arr != null && idx >= 0 && idx < arr.Length)
                        {
                            hp = arr[idx];
                            return true;
                        }
                    }
                    catch { }
                }
                return false;
            }

            FieldInfo fi = GetCachedSubHpField(comp.GetType());
            if (fi == null) return false;
            try
            {
                hp = (float)fi.GetValue(comp);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryWriteEntitySubHp(Component comp, float hp)
        {
            if (comp == null) return false;

            AbstractPlatformingLevelEnemy plat = comp as AbstractPlatformingLevelEnemy;
            if (plat != null)
            {
                EnsureFastReflectionHandles();
                if (_platEnemyHpBf != null)
                {
                    _platEnemyHpBf.SetValue(plat, hp);
                    return true;
                }
                return false;
            }

            RobotLevelRobotBodyPart robotPart = comp as RobotLevelRobotBodyPart;
            if (robotPart != null)
            {
                EnsureFastReflectionHandles();
                if (_robotPartHealthArrField != null && _robotPartCurrentField != null)
                {
                    try
                    {
                        float[] arr = _robotPartHealthArrField.GetValue(robotPart) as float[];
                        int idx = Convert.ToInt32(_robotPartCurrentField.GetValue(robotPart));
                        if (arr != null && idx >= 0 && idx < arr.Length)
                        {
                            arr[idx] = hp;
                            return true;
                        }
                    }
                    catch { }
                }
                return false;
            }

            FieldInfo fi = GetCachedSubHpField(comp.GetType());
            if (fi == null) return false;
            try
            {
                fi.SetValue(comp, hp);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsEntityExplicitlyMarkedDead(Component comp)
        {
            if (comp == null) return true;

            AbstractPlatformingLevelEnemy plat = comp as AbstractPlatformingLevelEnemy;
            if (plat != null) return plat.Dead || plat.Health <= 0f;

            Type t = comp.GetType();
            FieldInfo df;
            if (!_deadBoolFieldCache.TryGetValue(t, out df))
            {
                df = GetFieldInHierarchy(t, "dead");
                if (df == null || df.FieldType != typeof(bool))
                    df = GetFieldInHierarchy(t, "isDead");
                if (df == null || df.FieldType != typeof(bool))
                    df = GetFieldInHierarchy(t, "isDying");
                if (df != null && df.FieldType != typeof(bool))
                    df = null;
                _deadBoolFieldCache[t] = df;
            }

            if (df != null)
            {
                try
                {
                    if ((bool)df.GetValue(comp))
                        return true;
                }
                catch { }
            }

            return false;
        }

        private static bool IsEntityMarkedDead(Component comp)
        {
            if (IsEntityExplicitlyMarkedDead(comp))
                return true;

            float subHp;
            if (TryReadEntitySubHp(comp, out subHp) && subHp <= 0f)
                return true;

            return false;
        }

        private static bool TryInvokeEntityDie(Component comp)
        {
            if (comp == null) return false;
            Type t = comp.GetType();
            MethodInfo dm;
            if (!_dieMethodCache.TryGetValue(t, out dm))
            {
                dm = t.GetMethod("Die", AllFlags, null, Type.EmptyTypes, null);
                _dieMethodCache[t] = dm;
            }

            if (dm != null)
            {
                try
                {
                    dm.Invoke(comp, null);
                    return true;
                }
                catch { }
            }

            DamageReceiver dr = comp.GetComponent<DamageReceiver>();
            if (dr == null) dr = comp.GetComponentInChildren<DamageReceiver>();
            if (dr != null && dr.enabled)
            {
                try
                {
                    dr.TakeDamage(new DamageDealer.DamageInfo(9999f, DamageDealer.Direction.Neutral, comp.transform.position, DamageDealer.DamageSource.Neutral));
                    return true;
                }
                catch { }
            }
            return false;
        }

        private static void NeutralizeSuperDamageDealer(object superComponent)
        {
            if (superComponent == null) return;
            Type st = superComponent.GetType();
            FieldInfo sddField;
            if (!_superDealerFieldCache.TryGetValue(st, out sddField))
            {
                sddField = GetFieldInHierarchy(st, "damageDealer");
                _superDealerFieldCache[st] = sddField;
            }
            DamageDealer sdd = sddField != null ? sddField.GetValue(superComponent) as DamageDealer : null;
            if (sdd != null)
            {
                sdd.SetDamage(0f);
                sdd.SetDamageFlags(false, false, false);
            }
        }

        private void RecordKnownLocalProjectile(int goId)
        {
            if (_knownLocalProjectiles.Count > 512)
                _knownLocalProjectiles.Clear();
            _knownLocalProjectiles.Add(goId);
        }

        private void RecordNeutralizedRemoteProjectile(int goId)
        {
            if (_neutralizedRemoteProjectiles.Count > 1024)
                _neutralizedRemoteProjectiles.Clear();
            _neutralizedRemoteProjectiles.Add(goId);
        }

        /// <summary>
        /// Ensures projectiles, Effect-derived explosions, and supers spawned by the remote puppet on our local screen
        /// remain 100% visual (keeping hit sparks and animations) without dealing duplicate or off-position local damage.
        /// Each player deals 100% real authoritative damage with their own shots on their own screen via EntityDamageSync.
        /// </summary>
        public int NeutralizeRemotePuppetProjectiles(bool forceScan = false)
        {
            if (!_transport.IsConnected || Level.Current == null)
                return 0;

            int neutralizedNow = 0;
            try
            {
                EnsureFastReflectionHandles();
                PlayerId remoteId = GetRemotePlayerId();
                AbstractPlayerController remoteCtrl = PlayerManager.GetPlayer(remoteId);
                LevelPlayerController remoteLvl = remoteCtrl as LevelPlayerController;
                PlanePlayerController remotePlane = remoteCtrl as PlanePlayerController;

                bool remoteActivelyFiring = (remoteLvl != null && remoteLvl.weaponManager != null && remoteLvl.weaponManager.IsShooting)
                    || (remotePlane != null && remotePlane.weaponManager != null && remotePlane.weaponManager.IsShooting);
                if (remoteActivelyFiring)
                {
                    _lastRemoteWeaponActivityTime = Time.unscaledTime;
                }

                bool shouldScanProjectiles = forceScan
                    || remoteActivelyFiring
                    || (Time.unscaledTime - _lastRemoteWeaponActivityTime) < 3.0f;

                if (shouldScanProjectiles)
                {
                    if (_projDamageField == null)
                        _projDamageField = typeof(AbstractProjectile).GetField("Damage", AllFlags);
                    if (_projDealerField == null)
                        _projDealerField = typeof(AbstractProjectile).GetField("damageDealer", AllFlags);

                    // Use Unity's O(k) native tag bucket and cache local bullet IDs so GetComponent runs at most ONCE per bullet!
                    GameObject[] projObjs = GameObject.FindGameObjectsWithTag("PlayerProjectile");
                    if (projObjs != null)
                    {
                        for (int i = 0; i < projObjs.Length; i++)
                        {
                            GameObject go = projObjs[i];
                            if (go == null) continue;
                            int goId = go.GetInstanceID();
                            if (_neutralizedRemoteProjectiles.Contains(goId) || _knownLocalProjectiles.Contains(goId))
                                continue;

                            AbstractProjectile p = go.GetComponent<AbstractProjectile>();
                            if (p != null)
                            {
                                if (p.PlayerId != remoteId)
                                {
                                    RecordKnownLocalProjectile(goId);
                                    continue;
                                }

                                if (_projDamageField != null)
                                    _projDamageField.SetValue(p, BoxedZeroFloat);

                                DamageDealer dd = _projDealerField != null ? _projDealerField.GetValue(p) as DamageDealer : null;
                                if (dd != null)
                                {
                                    dd.SetDamage(0f);
                                    dd.SetDamageFlags(false, false, false);
                                    RecordNeutralizedRemoteProjectile(goId);
                                    neutralizedNow++;
                                }
                                continue;
                            }

                            // Also neutralize Effect-derived explosions if tagged PlayerProjectile
                            WeaponArcProjectileExplosion arcExp = go.GetComponent<WeaponArcProjectileExplosion>();
                            if (arcExp != null && _arcExplosionDealerField != null)
                            {
                                DamageDealer dd = _arcExplosionDealerField.GetValue(arcExp) as DamageDealer;
                                if (dd != null)
                                {
                                    if (dd.PlayerId == remoteId)
                                    {
                                        dd.SetDamage(0f);
                                        dd.SetDamageFlags(false, false, false);
                                        RecordNeutralizedRemoteProjectile(goId);
                                        neutralizedNow++;
                                    }
                                    else
                                    {
                                        RecordKnownLocalProjectile(goId);
                                    }
                                }
                                continue;
                            }

                            RecordKnownLocalProjectile(goId);
                        }
                    }

                    // Neutralize untagged Effect-derived explosions ONLY when the remote player has the matching weapon active
                    if (remoteLvl != null && remoteLvl.weaponManager != null && _lvlWepCurrentField != null)
                    {
                        Weapon remoteWep = (Weapon)_lvlWepCurrentField.GetValue(remoteLvl.weaponManager);
                        if (remoteWep == Weapon.level_weapon_arc || forceScan)
                        {
                            WeaponArcProjectileExplosion[] arcExps = UnityEngine.Object.FindObjectsOfType<WeaponArcProjectileExplosion>();
                            if (arcExps != null && _arcExplosionDealerField != null)
                            {
                                for (int i = 0; i < arcExps.Length; i++)
                                {
                                    WeaponArcProjectileExplosion exp = arcExps[i];
                                    if (exp == null) continue;
                                    int eid = exp.gameObject.GetInstanceID();
                                    if (_neutralizedRemoteProjectiles.Contains(eid) || _knownLocalProjectiles.Contains(eid))
                                        continue;
                                    DamageDealer dd = _arcExplosionDealerField.GetValue(exp) as DamageDealer;
                                    if (dd != null && dd.PlayerId == remoteId)
                                    {
                                        dd.SetDamage(0f);
                                        dd.SetDamageFlags(false, false, false);
                                        RecordNeutralizedRemoteProjectile(eid);
                                        neutralizedNow++;
                                    }
                                    else
                                    {
                                        RecordKnownLocalProjectile(eid);
                                    }
                                }
                            }
                        }

                        if (remoteWep == Weapon.level_weapon_exploder || remoteWep == Weapon.level_weapon_bouncer || forceScan)
                        {
                            WeaponExploderProjectileExplosion[] exploderExps = UnityEngine.Object.FindObjectsOfType<WeaponExploderProjectileExplosion>();
                            if (exploderExps != null && _exploderExplosionDealerField != null && _exploderExplosionWeaponField != null && _abstractLvlWepPlayerField != null)
                            {
                                for (int i = 0; i < exploderExps.Length; i++)
                                {
                                    WeaponExploderProjectileExplosion exp = exploderExps[i];
                                    if (exp == null) continue;
                                    int eid = exp.gameObject.GetInstanceID();
                                    if (_neutralizedRemoteProjectiles.Contains(eid) || _knownLocalProjectiles.Contains(eid))
                                        continue;
                                    object wepObj = _exploderExplosionWeaponField.GetValue(exp);
                                    LevelPlayerController ownerPlayer = wepObj != null ? _abstractLvlWepPlayerField.GetValue(wepObj) as LevelPlayerController : null;
                                    if (ownerPlayer != null && ownerPlayer.id == remoteId)
                                    {
                                        DamageDealer dd = _exploderExplosionDealerField.GetValue(exp) as DamageDealer;
                                        if (dd != null)
                                        {
                                            dd.SetDamage(0f);
                                            dd.SetDamageFlags(false, false, false);
                                        }
                                        RecordNeutralizedRemoteProjectile(eid);
                                        neutralizedNow++;
                                    }
                                    else
                                    {
                                        RecordKnownLocalProjectile(eid);
                                    }
                                }
                            }
                        }
                    }

                    if (remotePlane != null && remotePlane.weaponManager != null && _planeWepCurrentField != null)
                    {
                        Weapon remotePlaneWep = (Weapon)_planeWepCurrentField.GetValue(remotePlane.weaponManager);
                        bool remoteUsingBomb = (remotePlaneWep == Weapon.plane_weapon_bomb || remotePlaneWep == Weapon.plane_chalice_weapon_bomb);
                        if (remoteUsingBomb)
                        {
                            PlanePlayerController localPlane = PlayerManager.GetPlayer(GetLocalPlayerId()) as PlanePlayerController;
                            bool localUsingBomb = false;
                            if (localPlane != null && localPlane.weaponManager != null)
                            {
                                Weapon localPlaneWep = (Weapon)_planeWepCurrentField.GetValue(localPlane.weaponManager);
                                localUsingBomb = (localPlaneWep == Weapon.plane_weapon_bomb || localPlaneWep == Weapon.plane_chalice_weapon_bomb);
                            }

                            if (!localUsingBomb && _planeBombExplosionDealerField != null)
                            {
                                PlaneWeaponBombExplosion[] bombExps = UnityEngine.Object.FindObjectsOfType<PlaneWeaponBombExplosion>();
                                if (bombExps != null)
                                {
                                    for (int i = 0; i < bombExps.Length; i++)
                                    {
                                        PlaneWeaponBombExplosion exp = bombExps[i];
                                        if (exp == null) continue;
                                        int eid = exp.gameObject.GetInstanceID();
                                        if (_neutralizedRemoteProjectiles.Contains(eid))
                                            continue;
                                        DamageDealer dd = _planeBombExplosionDealerField.GetValue(exp) as DamageDealer;
                                        if (dd != null)
                                        {
                                            dd.SetDamage(0f);
                                            dd.SetDamageFlags(false, false, false);
                                        }
                                        RecordNeutralizedRemoteProjectile(eid);
                                        neutralizedNow++;
                                    }
                                }
                            }
                        }
                    }
                }

                if (remoteLvl != null && remoteLvl.weaponManager != null && remoteLvl.weaponManager.activeSuper != null)
                {
                    NeutralizeSuperDamageDealer(remoteLvl.weaponManager.activeSuper);
                }

                if (remotePlane != null && remotePlane.weaponManager != null)
                {
                    if (_planeWepSuperField != null)
                        NeutralizeSuperDamageDealer(_planeWepSuperField.GetValue(remotePlane.weaponManager));

                    if (_planeWepChaliceSuperField != null)
                        NeutralizeSuperDamageDealer(_planeWepChaliceSuperField.GetValue(remotePlane.weaponManager));
                }
            }
            catch { }
            return neutralizedNow;
        }

        public static Component ResolveDamageReceiverOwner(DamageReceiver r)
        {
            if (r == null) return null;

            AbstractLevelEntity ale = r.GetComponent<AbstractLevelEntity>();
            if (ale != null) return ale;

            BaronessLevelMiniBossBase bmb = r.GetComponent<BaronessLevelMiniBossBase>();
            if (bmb != null) return bmb;

            VeggiesLevelCarrotHomingProjectile chp = r.GetComponent<VeggiesLevelCarrotHomingProjectile>();
            if (chp != null) return chp;

            AbstractCollidableObject aco = r.GetComponent<AbstractCollidableObject>();
            if (aco != null) return aco;

            if (r.transform.parent != null)
            {
                ale = r.GetComponentInParent<AbstractLevelEntity>();
                if (ale != null) return ale;

                bmb = r.GetComponentInParent<BaronessLevelMiniBossBase>();
                if (bmb != null) return bmb;

                aco = r.GetComponentInParent<AbstractCollidableObject>();
                if (aco != null) return aco;
            }

            return r;
        }

        private void PreGateClientEnemyDamage(DamageReceiver r, DamageDealer.DamageInfo info)
        {
            if (_transport.Role != CoopRole.Client || Level.Current == null || _hostConfirmedLevelWin || Level.Current.Ending || Level.Won)
                return;
            if (r == null || info == null || info.damage <= 0.001f)
                return;

            try
            {
                float incomingDmg = info.damage;

                // 1. Pre-gate AbstractLevelProperties so high-damage hits (e.g. Charge 46 dmg, Supers)
                // cannot pierce phase triggers or drop HP <= 0 -> WinInstantly() inside TakeDamage()!
                if (!_preGateBossHpActive && EnsureBossProperties() && _bossCurrentHealthBackingField != null)
                {
                    float localHp = GetBossPropertiesHealth();
                    float minAllowedHp = ComputeClientMinAllowedBossHealth();
                    if (localHp >= 0f && (localHp - incomingDmg) < minAllowedHp)
                    {
                        _preGateBossHpActive = true;
                        _preGateSavedBossHp = localHp;
                        _preGateMinAllowedBossHp = minAllowedHp;
                        _preGateLiftedBossHp = minAllowedHp + incomingDmg;
                        _bossCurrentHealthBackingField.SetValue(_cachedBossProps, _preGateLiftedBossHp);
                    }
                }

                // 2. Pre-gate final sub-HP boss entities (VeggiesLevelCarrot, TrainLevelEngineBoss, Easy TrainLevelLollipopGhoul)
                if (_preGateSubHpOwner == null)
                {
                    CachedEnemyReceiverEntry cached;
                    Component owner = _cachedEnemyReceiverById.TryGetValue(r.GetInstanceID(), out cached)
                        ? cached.Owner
                        : ResolveDamageReceiverOwner(r);
                    if (owner != null && IsFinalSubHpBossEntity(owner))
                    {
                        float subHp;
                        if (TryReadEntitySubHp(owner, out subHp) && subHp > 0f && (subHp - incomingDmg) < 1f)
                        {
                            _preGateSubHpOwner = owner;
                            _preGateSavedSubHp = subHp;
                            _preGateLiftedSubHp = 1f + incomingDmg;
                            TryWriteEntitySubHp(owner, _preGateLiftedSubHp);
                        }
                    }
                }
            }
            catch { }
        }

        private void PostRestoreClientEnemyDamage()
        {
            try
            {
                if (_preGateBossHpActive)
                {
                    _preGateBossHpActive = false;
                    if (EnsureBossProperties() && _bossCurrentHealthBackingField != null)
                    {
                        float afterHp = GetBossPropertiesHealth();
                        if (afterHp > _preGateSavedBossHp)
                        {
                            // Receiver was a minion or partial-damage target that did not subtract full incomingDmg from properties
                            float dealtToProps = Mathf.Max(0f, _preGateLiftedBossHp - afterHp);
                            float restoredHp = Mathf.Max(_preGateMinAllowedBossHp, _preGateSavedBossHp - dealtToProps);
                            _bossCurrentHealthBackingField.SetValue(_cachedBossProps, restoredHp);
                        }
                    }
                }

                if (_preGateSubHpOwner != null)
                {
                    Component owner = _preGateSubHpOwner;
                    _preGateSubHpOwner = null;
                    float afterSubHp;
                    if (TryReadEntitySubHp(owner, out afterSubHp) && afterSubHp > _preGateSavedSubHp)
                    {
                        float dealt = Mathf.Max(0f, _preGateLiftedSubHp - afterSubHp);
                        TryWriteEntitySubHp(owner, Mathf.Max(1f, _preGateSavedSubHp - dealt));
                    }
                }
            }
            catch { }
        }

        public int HookEnemyDamageReceivers()
        {
            if (Level.Current == null && !CoopOnlineInterface.TestModeNoSteamWrite)
                return 0;

            int newlyHooked = 0;
            try
            {
                EnsureFastReflectionHandles();
                DamageReceiver[] receivers = UnityEngine.Object.FindObjectsOfType<DamageReceiver>();
                _cachedEnemyReceivers.Clear();
                _cachedEnemyReceiverById.Clear();
                if (receivers == null) return 0;

                for (int i = 0; i < receivers.Length; i++)
                {
                    DamageReceiver r = receivers[i];
                    if (r == null || r.type != DamageReceiver.Type.Enemy)
                        continue;

                    int id = r.GetInstanceID();
                    Component owner = ResolveDamageReceiverOwner(r);
                    int typeHash = GetTypeStableHash(owner != null ? owner.GetType() : r.GetType());

                    _cachedEnemyReceivers.Add(new CachedEnemyReceiverEntry
                    {
                        Receiver = r,
                        Owner = owner,
                        InstanceId = id,
                        OwnerTypeHash = typeHash,
                        InstanceOrder = 0
                    });

                    if (_hookedDamageReceivers.ContainsKey(id))
                        continue;

                    _hookedDamageReceivers[id] = r;
                    DamageReceiver captured = r;
                    DamageReceiver.OnDamageTakenHandler preGate = delegate(DamageDealer.DamageInfo info)
                    {
                        PreGateClientEnemyDamage(captured, info);
                    };
                    DamageReceiver.OnDamageTakenHandler postHandler = delegate(DamageDealer.DamageInfo info)
                    {
                        PostRestoreClientEnemyDamage();
                        OnLocalEnemyDamageTaken(captured, info);
                    };

                    if (_damageReceiverOnDamageTakenField != null)
                    {
                        DamageReceiver.OnDamageTakenHandler existing =
                            _damageReceiverOnDamageTakenField.GetValue(r) as DamageReceiver.OnDamageTakenHandler;
                        Delegate combined = Delegate.Combine(preGate, existing);
                        combined = Delegate.Combine(combined, postHandler);
                        _damageReceiverOnDamageTakenField.SetValue(r, (DamageReceiver.OnDamageTakenHandler)combined);
                    }
                    else
                    {
                        r.OnDamageTaken += postHandler;
                    }
                    newlyHooked++;
                }

                // Pre-compute InstanceOrder once per refresh using pure integer comparisons (eliminates O(M^2) GetComponent per hit!)
                int count = _cachedEnemyReceivers.Count;
                for (int i = 0; i < count; i++)
                {
                    CachedEnemyReceiverEntry entry = _cachedEnemyReceivers[i];
                    int order = 0;
                    for (int j = 0; j < count; j++)
                    {
                        if (i == j) continue;
                        CachedEnemyReceiverEntry other = _cachedEnemyReceivers[j];
                        if (other.OwnerTypeHash == entry.OwnerTypeHash && other.InstanceId < entry.InstanceId)
                            order++;
                    }
                    entry.InstanceOrder = (byte)Mathf.Clamp(order, 0, 255);
                    _cachedEnemyReceivers[i] = entry;
                    _cachedEnemyReceiverById[entry.InstanceId] = entry;
                }
            }
            catch { }
            return newlyHooked;
        }

        private void OnLocalEnemyDamageTaken(DamageReceiver r, DamageDealer.DamageInfo info)
        {
            if (_applyingRemoteEntityDamage || !_transport.IsConnected || r == null || info == null)
                return;
            if (info.damage <= 0.001f)
                return;

            try
            {
                int id = r.GetInstanceID();
                int typeHash;
                byte instOrder = 0;
                CachedEnemyReceiverEntry cached;
                if (_cachedEnemyReceiverById.TryGetValue(id, out cached))
                {
                    typeHash = cached.OwnerTypeHash;
                    instOrder = cached.InstanceOrder;
                }
                else
                {
                    Component owner = ResolveDamageReceiverOwner(r);
                    typeHash = GetTypeStableHash(owner != null ? owner.GetType() : r.GetType());
                }

                EntityDamageEntry existing;
                if (_pendingOutboundEntityDamage.TryGetValue(id, out existing))
                {
                    existing.Damage += info.damage;
                    existing.PosX = r.transform.position.x;
                    existing.PosY = r.transform.position.y;
                    _pendingOutboundEntityDamage[id] = existing;
                }
                else
                {
                    _pendingOutboundEntityDamage[id] = new EntityDamageEntry
                    {
                        TypeHash = typeHash,
                        InstanceOrder = instOrder,
                        DamageSourceByte = (byte)info.damageSource,
                        Damage = info.damage,
                        PosX = r.transform.position.x,
                        PosY = r.transform.position.y
                    };
                }
            }
            catch { }
        }

        public int FlushPendingOutboundEntityDamage()
        {
            if (_pendingOutboundEntityDamage.Count == 0)
                return 0;

            if (!_transport.IsConnected)
            {
                _pendingOutboundEntityDamage.Clear();
                return 0;
            }

            int count = _pendingOutboundEntityDamage.Count;
            EntityDamageEntry[] arr = new EntityDamageEntry[count];
            int idx = 0;
            foreach (KeyValuePair<int, EntityDamageEntry> kvp in _pendingOutboundEntityDamage)
            {
                arr[idx++] = kvp.Value;
            }
            _pendingOutboundEntityDamage.Clear();

            byte[] pkt = CoopProtocol.BuildEntityDamageSync((byte)GetLocalPlayerId(), arr, idx);
            _transport.SendBufferedDamage(pkt);
            return idx;
        }

        private void HandleEntityDamageSync(BinaryReader br)
        {
            byte attackerId = br.ReadByte();
            ushort count = br.ReadUInt16();
            EntityDamageEntry[] entries = new EntityDamageEntry[count];
            for (int i = 0; i < count; i++)
            {
                entries[i].TypeHash = br.ReadInt32();
                entries[i].InstanceOrder = br.ReadByte();
                entries[i].DamageSourceByte = br.ReadByte();
                entries[i].Damage = br.ReadSingle();
                entries[i].PosX = br.ReadSingle();
                entries[i].PosY = br.ReadSingle();
            }
            ApplyRemoteEntityDamageSync(attackerId, entries);
        }

        private DamageReceiver FindBestMatchingEnemyReceiver(EntityDamageEntry e)
        {
            DamageReceiver best = null;
            float bestScore = float.MaxValue;

            for (int j = 0; j < _cachedEnemyReceivers.Count; j++)
            {
                CachedEnemyReceiverEntry cached = _cachedEnemyReceivers[j];
                DamageReceiver r = cached.Receiver;
                if (r == null || !r.enabled || r.type != DamageReceiver.Type.Enemy || !r.gameObject.activeInHierarchy)
                    continue;

                if (cached.OwnerTypeHash != e.TypeHash)
                    continue;

                Vector3 pos = r.transform.position;
                float dx = pos.x - e.PosX;
                float dy = pos.y - e.PosY;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float score = dist + (cached.InstanceOrder == e.InstanceOrder ? 0f : 75f);

                if (score < bestScore)
                {
                    bestScore = score;
                    best = r;
                }
            }

            return (bestScore < 1200f) ? best : null;
        }

        public int ApplyRemoteEntityDamageSync(byte attackerId, EntityDamageEntry[] entries)
        {
            if (entries == null || entries.Length == 0)
                return 0;
            if (Level.Current != null && (Level.Current.Ending || Level.Won))
                return 0;

            int applied = 0;
            _applyingRemoteEntityDamage = true;
            try
            {
                if (_cachedEnemyReceivers.Count == 0 && Time.unscaledTime >= _nextDamageMissRefreshTime)
                {
                    _nextDamageMissRefreshTime = Time.unscaledTime + 0.5f;
                    HookEnemyDamageReceivers();
                }

                bool refreshedOnMiss = false;
                for (int i = 0; i < entries.Length; i++)
                {
                    EntityDamageEntry e = entries[i];
                    if (e.Damage <= 0.001f)
                        continue;

                    DamageReceiver best = FindBestMatchingEnemyReceiver(e);
                    if (best == null && !refreshedOnMiss && Time.unscaledTime >= _nextDamageMissRefreshTime)
                    {
                        refreshedOnMiss = true;
                        _nextDamageMissRefreshTime = Time.unscaledTime + 0.5f;
                        HookEnemyDamageReceivers();
                        best = FindBestMatchingEnemyReceiver(e);
                    }

                    if (best != null)
                    {
                        DamageDealer.DamageInfo remoteInfo = new DamageDealer.DamageInfo(
                            e.Damage,
                            DamageDealer.Direction.Neutral,
                            new Vector2(e.PosX, e.PosY),
                            (DamageDealer.DamageSource)e.DamageSourceByte);
                        best.TakeDamage(remoteInfo);
                        applied++;
                        _entityDamagePacketsAppliedCount++;
                    }
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("ApplyRemoteEntityDamageSync warning: " + ex.Message);
            }
            finally
            {
                _applyingRemoteEntityDamage = false;
            }
            return applied;
        }

        private void MonitorSpecialBossDeterminism()
        {
            if (Level.Current == null || Level.Current.Ending || Level.Won)
                return;

            try
            {
                if (_transport.Role == CoopRole.Host)
                {
                    // 1. Baroness Von Bon Bon mini-boss selection sync (PICKED_BOSSES)
                    if (Level.Current is BaronessLevel)
                    {
                        List<string> picked = BaronessLevel.PICKED_BOSSES;
                        if (picked != null && picked.Count > 0)
                        {
                            string key = string.Join(",", picked.ToArray());
                            if (key != _lastSyncedBaronessPickedKey)
                            {
                                _lastSyncedBaronessPickedKey = key;
                                int count = Mathf.Min(picked.Count, 6);
                                int packed = count & 0xF;
                                for (int i = 0; i < count; i++)
                                {
                                    int bossNum;
                                    if (int.TryParse(picked[i], out bossNum))
                                    {
                                        packed |= ((bossNum & 0xF) << ((i + 1) * 4));
                                    }
                                }
                                byte[] pkt = CoopProtocol.BuildLevelEvent(
                                    LevelEventType.BaronessMiniBossSync,
                                    (byte)PlayerId.PlayerOne,
                                    0f,
                                    0f,
                                    packed);
                                _transport.Send(pkt, true);
                                CupheadCoopBootstrapper.Log("[CoopDiag] BaronessMiniBossSync sent: " + key);
                            }
                        }
                    }

                    // 2. The Root Pack (VeggiesLevelOnion) Crying vs Secret HappyLeave branch sync (cached lookup)
                    if (Level.Current is VeggiesLevel && _lastSyncedVeggiesOnionState < 2)
                    {
                        if (_cachedVeggiesOnion == null && Time.unscaledTime >= _nextVeggiesOnionRefreshTime)
                        {
                            _cachedVeggiesOnion = UnityEngine.Object.FindObjectOfType<VeggiesLevelOnion>();
                            _nextVeggiesOnionRefreshTime = Time.unscaledTime + 0.5f;
                        }
                        VeggiesLevelOnion onion = _cachedVeggiesOnion;
                        if (onion != null)
                        {
                            if (onion.HappyLeave && _lastSyncedVeggiesOnionState != 2)
                            {
                                _lastSyncedVeggiesOnionState = 2;
                                byte[] pkt = CoopProtocol.BuildLevelEvent(
                                    LevelEventType.VeggiesStateSync,
                                    (byte)PlayerId.PlayerOne,
                                    0f,
                                    0f,
                                    2);
                                _transport.Send(pkt, true);
                            }
                            else if (!onion.HappyLeave && Convert.ToInt32(onion.state) != 0 && _lastSyncedVeggiesOnionState == 0)
                            {
                                _lastSyncedVeggiesOnionState = 1;
                                byte[] pkt = CoopProtocol.BuildLevelEvent(
                                    LevelEventType.VeggiesStateSync,
                                    (byte)PlayerId.PlayerOne,
                                    0f,
                                    0f,
                                    1);
                                _transport.Send(pkt, true);
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private void ApplyBaronessMiniBossSync(int packed)
        {
            try
            {
                int count = packed & 0xF;
                if (count <= 0 || count > 6)
                    return;

                List<string> syncedList = new List<string>(count);
                for (int i = 0; i < count; i++)
                {
                    int bossNum = (packed >> ((i + 1) * 4)) & 0xF;
                    syncedList.Add(bossNum.ToString());
                }

                PropertyInfo pickedProp = typeof(BaronessLevel).GetProperty("PICKED_BOSSES", AllFlags);
                if (pickedProp != null)
                {
                    pickedProp.SetValue(null, syncedList, null);
                }

                // v1.3.5: Rebuild Baroness timeline directly WITHOUT invoking BaronessLevel.SetUpTimeline(),
                // which would re-call castle.StartIntro() and spawn a duplicate update_current_boss_cr() coroutine!
                BaronessLevel baroness = Level.Current as BaronessLevel;
                if (baroness != null)
                {
                    EnsureFastReflectionHandles();
                    LevelProperties.Baroness props = (_baronessPropsField != null)
                        ? (_baronessPropsField.GetValue(baroness) as LevelProperties.Baroness)
                        : null;
                    if (props != null && props.CurrentState != null)
                    {
                        float prevDamage = (baroness.timeline != null) ? baroness.timeline.damage : 0f;
                        if (baroness.timeline != null)
                        {
                            props.OnBossDamaged -= baroness.timeline.DealDamage;
                        }

                        Level.Timeline newTimeline = new Level.Timeline();
                        newTimeline.health = 0f;
                        List<int> miniBossHps = new List<int>(syncedList.Count);
                        for (int i = 0; i < syncedList.Count; i++)
                        {
                            int bossHp = 0;
                            switch (syncedList[i])
                            {
                                case "1": bossHp = props.CurrentState.gumball.HP; break;
                                case "2": bossHp = props.CurrentState.waffle.HP; break;
                                case "3": bossHp = props.CurrentState.candyCorn.HP; break;
                                case "4": bossHp = props.CurrentState.cupcake.HP; break;
                                case "5": bossHp = props.CurrentState.jawbreaker.jawbreakerHomingHP; break;
                            }
                            newTimeline.health += bossHp;
                            miniBossHps.Add(bossHp);
                        }
                        newTimeline.health += props.CurrentHealth;
                        for (int i = 0; i < syncedList.Count && i < miniBossHps.Count; i++)
                        {
                            newTimeline.AddEventAtHealth(syncedList[i], newTimeline.GetHealthOfLastEvent() + miniBossHps[i]);
                        }
                        if (prevDamage > 0f && newTimeline.health > 1f)
                        {
                            newTimeline.DealDamage(Mathf.Min(prevDamage, newTimeline.health - 1f));
                        }

                        if (_levelTimelineBf != null)
                        {
                            _levelTimelineBf.SetValue(baroness, newTimeline);
                        }
                        props.OnBossDamaged += newTimeline.DealDamage;
                    }
                }
                CupheadCoopBootstrapper.Log("[CoopDiag] Client applied BaronessMiniBossSync: " + string.Join(",", syncedList.ToArray()));
            }
            catch { }
        }

        private void ApplyVeggiesStateSync(int onionMode)
        {
            try
            {
                VeggiesLevelOnion onion = UnityEngine.Object.FindObjectOfType<VeggiesLevelOnion>();
                if (onion == null)
                    return;

                if (onionMode == 1)
                {
                    // Host's Onion started crying; ensure Client's Onion never takes the HappyLeave secret route!
                    if (!onion.HappyLeave && Convert.ToInt32(onion.state) == 0)
                    {
                        DamageReceiver dr = onion.GetComponent<DamageReceiver>();
                        if (dr != null)
                        {
                            _applyingRemoteEntityDamage = true;
                            try
                            {
                                dr.TakeDamage(new DamageDealer.DamageInfo(0.01f, DamageDealer.Direction.Neutral, onion.transform.position, DamageDealer.DamageSource.Neutral));
                            }
                            finally
                            {
                                _applyingRemoteEntityDamage = false;
                            }
                        }
                    }
                }
                else if (onionMode == 2 && !onion.HappyLeave)
                {
                    FieldInfo hlBf = typeof(VeggiesLevelOnion).GetField("<HappyLeave>k__BackingField", AllFlags);
                    if (hlBf != null) hlBf.SetValue(onion, true);
                    if (onion.animator != null)
                        onion.animator.SetTrigger("HappyExit");
                    VeggiesLevel veg = Level.Current as VeggiesLevel;
                    if (veg != null)
                    {
                        MethodInfo ohl = typeof(VeggiesLevel).GetMethod("OnionHappyLeave", AllFlags);
                        if (ohl != null) ohl.Invoke(veg, null);
                    }
                }
            }
            catch { }
        }

        private static int GetTypeStableHash(Type t)
        {
            if (t == null) return 0;
            int h;
            if (_typeNameHashCache.TryGetValue(t, out h))
                return h;
            h = GetStableStringHash(t.Name);
            _typeNameHashCache[t] = h;
            return h;
        }

        private AbstractPlatformingLevelEnemy[] GetCachedPlatformingEnemies(bool forceRefresh = false)
        {
            // v1.3.5: Strictly restricted to PlatformingLevel (0 FindObjectsOfType calls in Boss Fights!)
            if (!(Level.Current is PlatformingLevel))
                return null;

            if (forceRefresh || _cachedPlatformingEnemies == null || Time.unscaledTime >= _nextPlatEnemiesRefreshTime)
            {
                _cachedPlatformingEnemies = UnityEngine.Object.FindObjectsOfType<AbstractPlatformingLevelEnemy>();
                _nextPlatEnemiesRefreshTime = Time.unscaledTime + 0.45f;
            }
            return _cachedPlatformingEnemies;
        }

        private VeggiesLevelCarrotHomingProjectile[] GetCachedCarrotProjectiles(bool forceRefresh = false)
        {
            if (!(Level.Current is VeggiesLevel))
                return null;

            if (forceRefresh || _cachedCarrotProjectiles == null || Time.unscaledTime >= _nextCarrotProjectilesRefreshTime)
            {
                _cachedCarrotProjectiles = UnityEngine.Object.FindObjectsOfType<VeggiesLevelCarrotHomingProjectile>();
                _nextCarrotProjectilesRefreshTime = Time.unscaledTime + 0.25f;
            }
            return _cachedCarrotProjectiles;
        }

        private void AddActiveBossEntitiesOfType<T>() where T : MonoBehaviour
        {
            T[] found = UnityEngine.Object.FindObjectsOfType<T>();
            if (found == null)
                return;
            for (int i = 0; i < found.Length; i++)
            {
                T item = found[i];
                if (item != null && item.gameObject.activeInHierarchy)
                    _cachedBossEntities.Add(item);
            }
        }

        private void CollectActiveBossEntities(List<MonoBehaviour> outEntities, bool forceRefresh = false)
        {
            outEntities.Clear();
            if (Level.Current is PlatformingLevel)
                return;

            // v1.3.5: Use _bossEntitiesCachePopulated so 0-entity transition windows never bypass the 0.35s TTL!
            if (forceRefresh || !_bossEntitiesCachePopulated || Time.unscaledTime >= _nextBossEntitiesRefreshTime)
            {
                _cachedBossEntities.Clear();
                AbstractLevelEntity[] levelEntities = UnityEngine.Object.FindObjectsOfType<AbstractLevelEntity>();
                if (levelEntities != null)
                {
                    for (int i = 0; i < levelEntities.Length; i++)
                    {
                        AbstractLevelEntity e = levelEntities[i];
                        if (e == null || !e.gameObject.activeInHierarchy)
                            continue;
                        if (e is AbstractPlatformingLevelEnemy)
                            continue;
                        _cachedBossEntities.Add(e);
                    }
                }

                // v1.3.5: Expand tracking to major non-AbstractLevelEntity boss entities (strictly gated by active Level type)
                if (Level.Current is BaronessLevel)
                {
                    AddActiveBossEntitiesOfType<BaronessLevelMiniBossBase>();
                    AddActiveBossEntitiesOfType<BaronessLevelBaroness>();
                }
                else if (Level.Current is RobotLevel)
                {
                    AddActiveBossEntitiesOfType<RobotLevelHelihead>();
                    AddActiveBossEntitiesOfType<RobotLevelRobotBodyPart>();
                }
                else if (Level.Current is RumRunnersLevel)
                {
                    AddActiveBossEntitiesOfType<RumRunnersLevelMobBoss>();
                    AddActiveBossEntitiesOfType<RumRunnersLevelSnout>();
                }
                else if (Level.Current is SaltbakerLevel)
                {
                    AddActiveBossEntitiesOfType<SaltbakerLevelHeart>();
                }
                else if (Level.Current is ChessPawnLevel)
                {
                    AddActiveBossEntitiesOfType<ChessPawnLevelPawn>();
                }

                _bossEntitiesCachePopulated = true;
                _nextBossEntitiesRefreshTime = Time.unscaledTime + 0.35f;
            }

            for (int i = 0; i < _cachedBossEntities.Count; i++)
            {
                MonoBehaviour mb = _cachedBossEntities[i];
                if (mb != null && mb.gameObject.activeInHierarchy)
                    outEntities.Add(mb);
            }
        }

        public void MonitorBossEntitiesSync(bool forceImmediateReliable)
        {
            if (Level.Current == null || Level.Current.Ending || Level.Won || Level.Current is MausoleumLevel || Level.Current is PlatformingLevel)
                return;

            if (_transport.Role != CoopRole.Host)
                return;

            if (!forceImmediateReliable && (_localTick % 3 != 0))
                return;

            try
            {
                CollectActiveBossEntities(_scratchBossEntities, forceImmediateReliable);
                if (_scratchBossEntities.Count == 0 && _hostBossTypeByInstance.Count == 0)
                    return;

                _scratchBossSyncEntries.Clear();
                _scratchIntSetA.Clear();

                for (int i = 0; i < _scratchBossEntities.Count && _scratchBossSyncEntries.Count < 16; i++)
                {
                    MonoBehaviour ent = _scratchBossEntities[i];
                    if (ent == null) continue;

                    int id = ent.GetInstanceID();
                    int typeHash = GetTypeStableHash(ent.GetType());
                    float subHp;
                    bool hasSubHp = TryReadEntitySubHp(ent, out subHp);
                    bool explicitlyDead = IsEntityExplicitlyMarkedDead(ent);
                    bool wasInitializedAliveOnHost = _hostBossSubHpByInstance.ContainsKey(id);

                    // Guard against pre-placed future-phase boss entities (e.g. TrainLevelSkeleton, TrainLevelLollipopGhoul,
                    // TrainLevelEngineBoss, AirplaneLevelSecretTerrier) whose float hp/health starts at 0f before their phase begins!
                    if (hasSubHp && subHp <= 0f && !wasInitializedAliveOnHost && !explicitlyDead)
                    {
                        hasSubHp = false;
                        subHp = -1f;
                    }

                    bool isDead = explicitlyDead || (hasSubHp && subHp <= 0f && wasInitializedAliveOnHost);

                    byte flags = 0;
                    if (isDead) flags |= 1;
                    if (hasSubHp) flags |= 4;

                    VeggiesLevelOnion onion = ent as VeggiesLevelOnion;
                    if (onion != null && onion.HappyLeave)
                        flags |= 2;

                    if (!isDead)
                    {
                        _scratchIntSetA.Add(id);
                        _hostBossTypeByInstance[id] = typeHash;
                        _hostBossPosByInstance[id] = new Vector2(ent.transform.position.x, ent.transform.position.y);
                        if (hasSubHp && subHp > 0f)
                            _hostBossSubHpByInstance[id] = subHp;
                    }
                    else
                    {
                        _hostBossTypeByInstance.Remove(id);
                        _hostBossPosByInstance.Remove(id);
                        _hostBossSubHpByInstance.Remove(id);
                        if (!_killedBossEntityInstances.Add(id))
                            continue;
                    }

                    // v1.3.5: Dropped dead 20Hz GetProperty("state") + GetComponent<Animator>() reflection (0 CPU overhead)
                    _scratchBossSyncEntries.Add(new BossEntitySyncEntry
                    {
                        EntityKey = id,
                        TypeHash = typeHash,
                        PosX = ent.transform.position.x,
                        PosY = ent.transform.position.y,
                        ScaleX = ent.transform.localScale.x,
                        SubHp = hasSubHp ? subHp : -1f,
                        AnimStateHash = 0,
                        StateByte = 0,
                        Flags = flags
                    });
                }

                // Emit explicit death notice if a tracked sub-boss entity vanished/destroyed on Host
                if (_hostBossTypeByInstance.Count > _scratchIntSetA.Count)
                {
                    _scratchIntList.Clear();
                    foreach (KeyValuePair<int, int> kvp in _hostBossTypeByInstance)
                    {
                        if (!_scratchIntSetA.Contains(kvp.Key))
                            _scratchIntList.Add(kvp.Key);
                    }
                    for (int i = 0; i < _scratchIntList.Count; i++)
                    {
                        int vid = _scratchIntList[i];
                        int tHash = _hostBossTypeByInstance[vid];
                        Vector2 lastPos = _hostBossPosByInstance.ContainsKey(vid) ? _hostBossPosByInstance[vid] : Vector2.zero;
                        bool hadSubHp = _hostBossSubHpByInstance.ContainsKey(vid);
                        if (hadSubHp && _scratchBossSyncEntries.Count < 18 && _killedBossEntityInstances.Add(vid))
                        {
                            _scratchBossSyncEntries.Add(new BossEntitySyncEntry
                            {
                                EntityKey = vid,
                                TypeHash = tHash,
                                PosX = lastPos.x,
                                PosY = lastPos.y,
                                ScaleX = 1f,
                                SubHp = 0f,
                                AnimStateHash = 0,
                                StateByte = 0,
                                Flags = 5 // Dead (1) + HasSubHp (4)
                            });
                        }
                        _hostBossTypeByInstance.Remove(vid);
                        _hostBossPosByInstance.Remove(vid);
                        _hostBossSubHpByInstance.Remove(vid);
                    }
                }

                if (_scratchBossSyncEntries.Count > 0)
                {
                    uint snapTick = forceImmediateReliable ? uint.MaxValue : _localTick;
                    byte[] pkt = CoopProtocol.BuildBossEntitySync(snapTick, _scratchBossSyncEntries.ToArray(), _scratchBossSyncEntries.Count);
                    _transport.Send(pkt, forceImmediateReliable);
                }
            }
            catch { }
        }

        private void HandleBossEntitySync(BinaryReader br)
        {
            uint tick = br.ReadUInt32();
            ushort count = br.ReadUInt16();
            BossEntitySyncEntry[] entries = new BossEntitySyncEntry[count];
            for (int i = 0; i < count; i++)
            {
                entries[i].EntityKey = br.ReadInt32();
                entries[i].TypeHash = br.ReadInt32();
                entries[i].PosX = br.ReadSingle();
                entries[i].PosY = br.ReadSingle();
                entries[i].ScaleX = br.ReadSingle();
                entries[i].SubHp = br.ReadSingle();
                entries[i].AnimStateHash = br.ReadInt32();
                entries[i].StateByte = br.ReadByte();
                entries[i].Flags = br.ReadByte();
            }
            ApplyRemoteBossEntitySync(tick, entries);
        }

        public int ApplyRemoteBossEntitySync(uint hostTick, BossEntitySyncEntry[] entries)
        {
            if (entries == null || entries.Length == 0)
                return 0;
            if (_transport.Role != CoopRole.Client && !CoopOnlineInterface.TestModeNoSteamWrite)
                return 0;
            if (Level.Current != null && (Level.Current.Ending || Level.Won))
                return 0;

            // v1.3.5: Monotonic hostTick out-of-order rejection (except forced resync uint.MaxValue)
            bool isForcedResync = (hostTick == uint.MaxValue);
            if (!isForcedResync && hostTick != 0 && _lastRemoteBossSyncTick != 0)
            {
                if ((int)(hostTick - _lastRemoteBossSyncTick) <= 0)
                    return 0;
            }
            if (!isForcedResync && hostTick != 0)
            {
                _lastRemoteBossSyncTick = hostTick;
            }

            int reconciled = 0;
            try
            {
                bool forceRefresh = isForcedResync || CoopOnlineInterface.TestModeNoSteamWrite;
                CollectActiveBossEntities(_scratchBossEntities, forceRefresh);
                if (_scratchBossEntities.Count == 0)
                    return 0;

                _scratchIntSetA.Clear();
                for (int i = 0; i < entries.Length; i++)
                {
                    BossEntitySyncEntry e = entries[i];
                    MonoBehaviour best = null;
                    float bestDist = float.MaxValue;

                    for (int j = 0; j < _scratchBossEntities.Count; j++)
                    {
                        MonoBehaviour cand = _scratchBossEntities[j];
                        if (cand == null || _scratchIntSetA.Contains(cand.GetInstanceID()))
                            continue;
                        if (GetTypeStableHash(cand.GetType()) != e.TypeHash)
                            continue;

                        Vector3 cPos = cand.transform.position;
                        float dx = cPos.x - e.PosX;
                        float dy = cPos.y - e.PosY;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            best = cand;
                        }
                    }

                    if (best == null)
                        continue;

                    _scratchIntSetA.Add(best.GetInstanceID());
                    bool hostDead = (e.Flags & 1) != 0;
                    bool hostHappyLeave = (e.Flags & 2) != 0;
                    bool hasSubHp = (e.Flags & 4) != 0;

                    if (hostHappyLeave && best is VeggiesLevelOnion)
                    {
                        ApplyVeggiesStateSync(2);
                        reconciled++;
                        continue;
                    }

                    if (hostDead)
                    {
                        if (hasSubHp && !(IsFinalSubHpBossEntity(best) && !_hostConfirmedLevelWin))
                        {
                            float curSubHp;
                            if (TryReadEntitySubHp(best, out curSubHp) && curSubHp > 0f && !IsEntityExplicitlyMarkedDead(best))
                            {
                                _applyingRemoteEntityDamage = true;
                                try
                                {
                                    TryWriteEntitySubHp(best, 0f);
                                    TryInvokeEntityDie(best);
                                }
                                finally
                                {
                                    _applyingRemoteEntityDamage = false;
                                }
                            }
                        }
                        reconciled++;
                        continue;
                    }

                    // v1.3.5: Do NOT overwrite transform.position or localScale.x on running boss coroutines!
                    // Reconcile authoritative sub-HP, deaths, and special states cleanly without visual rubberbanding.
                    if (hasSubHp && e.SubHp >= 0f)
                    {
                        float targetSubHp = e.SubHp;
                        if (IsFinalSubHpBossEntity(best) && !_hostConfirmedLevelWin)
                        {
                            targetSubHp = Mathf.Max(1f, targetSubHp);
                        }

                        float localSubHp;
                        float subHpThreshold = isForcedResync ? 0.5f : 25.0f;
                        if (TryReadEntitySubHp(best, out localSubHp) && Mathf.Abs(localSubHp - targetSubHp) > subHpThreshold)
                        {
                            TryWriteEntitySubHp(best, targetSubHp);
                        }
                    }

                    reconciled++;
                }

                if (reconciled > 0)
                {
                    _bossEntitySnapshotsAppliedCount++;
                }
            }
            catch { }
            return reconciled;
        }

        private void CollectAuxiliaryDamageableEnemies(List<AbstractCollidableObject> outList)
        {
            outList.Clear();
            if (_cachedEnemyReceivers.Count == 0 && Time.unscaledTime >= _nextDamageMissRefreshTime)
            {
                _nextDamageMissRefreshTime = Time.unscaledTime + 0.5f;
                HookEnemyDamageReceivers();
            }

            _scratchIntSetA.Clear();
            for (int i = 0; i < _cachedEnemyReceivers.Count; i++)
            {
                CachedEnemyReceiverEntry cached = _cachedEnemyReceivers[i];
                DamageReceiver r = cached.Receiver;
                if (r == null || r.type != DamageReceiver.Type.Enemy || !r.gameObject.activeInHierarchy)
                    continue;

                AbstractCollidableObject owner = cached.Owner as AbstractCollidableObject;
                if (owner == null)
                    continue;

                if (owner is AbstractPlatformingLevelEnemy
                    || owner is AbstractLevelEntity
                    || owner is BaronessLevelMiniBossBase
                    || owner is BaronessLevelBaroness
                    || owner is RobotLevelHelihead
                    || owner is RobotLevelRobotBodyPart
                    || owner is RumRunnersLevelMobBoss
                    || owner is RumRunnersLevelSnout
                    || owner is SaltbakerLevelHeart
                    || owner is ChessPawnLevelPawn
                    || owner is VeggiesLevelCarrotHomingProjectile
                    || owner is MausoleumLevelGhostBase)
                    continue;

                float hp;
                if (!TryReadEntitySubHp(owner, out hp))
                    continue;

                if (_scratchIntSetA.Add(owner.GetInstanceID()))
                    outList.Add(owner);
            }
        }

        private static int GetSpawnerStableHash(PlatformingLevelEnemySpawner spawner)
        {
            if (spawner == null) return 0;
            int posHash = ((int)Mathf.Round(spawner.transform.position.x * 0.5f) * 73856093)
                ^ ((int)Mathf.Round(spawner.transform.position.y * 0.5f) * 19349663);
            return GetTypeStableHash(spawner.GetType()) ^ posHash;
        }

        private void MonitorEnemiesAndSpawners(bool forceImmediateReliable)
        {
            if (_transport.Role != CoopRole.Host)
                return;

            if (Level.Current == null || Level.Current.Ending || Level.Won || Level.Current is MausoleumLevel)
                return;

            if (!forceImmediateReliable && (_localTick % 5 != 0))
                return;

            try
            {
                // 1. PlatformingLevelEnemySpawner trigger synchronization (static scene triggers cached once per PlatformingLevel)
                EnsureFastReflectionHandles();
                if (Level.Current is PlatformingLevel)
                {
                    if (_cachedLevelSpawners == null)
                    {
                        _cachedLevelSpawners = UnityEngine.Object.FindObjectsOfType<PlatformingLevelEnemySpawner>() ?? new PlatformingLevelEnemySpawner[0];
                    }
                    PlatformingLevelEnemySpawner[] spawners = _cachedLevelSpawners;
                    if (spawners.Length > 0 && _spawnerStartedField != null && _spawnerEndedField != null)
                    {
                        for (int i = 0; i < spawners.Length; i++)
                        {
                            PlatformingLevelEnemySpawner sp = spawners[i];
                            if (sp == null) continue;
                            int spHash = GetSpawnerStableHash(sp);

                            bool isStarted = (bool)_spawnerStartedField.GetValue(sp);
                            bool isEnded = (bool)_spawnerEndedField.GetValue(sp);

                            if (isStarted && (_startedSpawnerHashes.Add(spHash) || forceImmediateReliable))
                            {
                                byte[] pkt = CoopProtocol.BuildLevelEvent(
                                    LevelEventType.SpawnerTriggerSync,
                                    (byte)PlayerId.PlayerOne,
                                    1f,
                                    0f,
                                    spHash);
                                _transport.Send(pkt, true);
                            }
                            if (isEnded && (_endedSpawnerHashes.Add(spHash) || forceImmediateReliable))
                            {
                                byte[] pkt = CoopProtocol.BuildLevelEvent(
                                    LevelEventType.SpawnerTriggerSync,
                                    (byte)PlayerId.PlayerOne,
                                    2f,
                                    0f,
                                    spHash);
                                _transport.Send(pkt, true);
                            }
                        }
                    }
                }

                // 2. Active enemies & boss summons (Platforming + Homing Carrots + Airplane/Summon Damageable Enemies)
                AbstractPlatformingLevelEnemy[] platEnemies = GetCachedPlatformingEnemies(forceImmediateReliable);
                VeggiesLevelCarrotHomingProjectile[] carrotProjectiles = GetCachedCarrotProjectiles(forceImmediateReliable);
                CollectAuxiliaryDamageableEnemies(_scratchAuxEnemies);

                int platLen = platEnemies != null ? platEnemies.Length : 0;
                int carrotLen = carrotProjectiles != null ? carrotProjectiles.Length : 0;
                if (platLen == 0 && carrotLen == 0 && _scratchAuxEnemies.Count == 0 && _hostEnemyLastKnownHp.Count == 0)
                    return;

                FieldInfo carrotHpField = _carrotHpField;
                FieldInfo platStartedBf = _platEnemyStartedBf;

                AbstractPlayerController p1Ref = PlayerManager.GetPlayer(PlayerId.PlayerOne);
                AbstractPlayerController p2Ref = PlayerManager.GetPlayer(PlayerId.PlayerTwo);

                _scratchEnemySyncEntries.Clear();
                List<EnemySyncEntry> entries = _scratchEnemySyncEntries;
                List<AbstractCollidableObject> auxEnemies = _scratchAuxEnemies;
                _scratchIntSetA.Clear();
                HashSet<int> currentAliveIds = _scratchIntSetA;

                for (int i = 0; i < platLen; i++)
                {
                    AbstractPlatformingLevelEnemy e = platEnemies[i];
                    if (e == null) continue;
                    int id = e.GetInstanceID();
                    int typeHash = GetTypeStableHash(e.GetType());

                    if (e.Dead || e.Health <= 0f)
                    {
                        if (_hostEnemyLastKnownHp.ContainsKey(id) && _killedEnemyKeys.Add(id))
                        {
                            if (entries.Count < 28)
                            {
                                entries.Add(new EnemySyncEntry
                                {
                                    EnemyKey = id,
                                    TypeHash = typeHash,
                                    PosX = e.transform.position.x,
                                    PosY = e.transform.position.y,
                                    Health = 0f,
                                    ScaleX = (sbyte)(e.transform.localScale.x < 0f ? -1 : 1),
                                    StateFlags = 2 // Dead
                                });
                            }
                            _hostEnemyLastKnownHp.Remove(id);
                            _hostEnemyLastKnownPos.Remove(id);
                            _hostEnemyLastKnownType.Remove(id);
                        }
                        continue;
                    }

                    // Always mark alive enemies in currentAliveIds BEFORE distance/capacity filtering so alive offscreen
                    // enemies are never misidentified as destroyed in vanishedIds!
                    currentAliveIds.Add(id);

                    bool isEnemyStarted = platStartedBf == null || (bool)platStartedBf.GetValue(e);
                    if (!isEnemyStarted || entries.Count >= 24)
                        continue;

                    // Prioritize active enemies within 1800px of either player so distant enemies don't crowd out nearby ones
                    float ex = e.transform.position.x;
                    bool nearEitherPlayer = (p1Ref == null && p2Ref == null)
                        || (p1Ref != null && Mathf.Abs(ex - p1Ref.transform.position.x) <= 1800f)
                        || (p2Ref != null && Mathf.Abs(ex - p2Ref.transform.position.x) <= 1800f);
                    if (!nearEitherPlayer)
                        continue;

                    _hostEnemyLastKnownHp[id] = e.Health;
                    _hostEnemyLastKnownPos[id] = new Vector2(e.transform.position.x, e.transform.position.y);
                    _hostEnemyLastKnownType[id] = typeHash;

                    entries.Add(new EnemySyncEntry
                    {
                        EnemyKey = id,
                        TypeHash = typeHash,
                        PosX = e.transform.position.x,
                        PosY = e.transform.position.y,
                        Health = e.Health,
                        ScaleX = (sbyte)(e.transform.localScale.x < 0f ? -1 : 1),
                        StateFlags = 1 // Alive
                    });
                }

                int carrotTypeHash = GetTypeStableHash(typeof(VeggiesLevelCarrotHomingProjectile));
                for (int i = 0; i < carrotLen; i++)
                {
                    VeggiesLevelCarrotHomingProjectile c = carrotProjectiles[i];
                    if (c == null) continue;
                    int id = c.GetInstanceID();
                    float hp = carrotHpField != null ? (float)carrotHpField.GetValue(c) : 10f;
                    if (hp <= 0f)
                        continue;

                    currentAliveIds.Add(id);
                    if (entries.Count >= 26)
                        continue;

                    _hostEnemyLastKnownHp[id] = hp;
                    _hostEnemyLastKnownPos[id] = new Vector2(c.transform.position.x, c.transform.position.y);
                    _hostEnemyLastKnownType[id] = carrotTypeHash;

                    entries.Add(new EnemySyncEntry
                    {
                        EnemyKey = id,
                        TypeHash = carrotTypeHash,
                        PosX = c.transform.position.x,
                        PosY = c.transform.position.y,
                        Health = hp,
                        ScaleX = 1,
                        StateFlags = 1 // Alive
                    });
                }

                for (int i = 0; i < auxEnemies.Count; i++)
                {
                    AbstractCollidableObject ae = auxEnemies[i];
                    if (ae == null) continue;
                    int id = ae.GetInstanceID();
                    int typeHash = GetTypeStableHash(ae.GetType());
                    float hp;
                    if (!TryReadEntitySubHp(ae, out hp) || hp <= 0f || IsEntityMarkedDead(ae))
                        continue;

                    currentAliveIds.Add(id);
                    if (entries.Count >= 28)
                        continue;
                    _hostEnemyLastKnownHp[id] = hp;
                    _hostEnemyLastKnownPos[id] = new Vector2(ae.transform.position.x, ae.transform.position.y);
                    _hostEnemyLastKnownType[id] = typeHash;

                    entries.Add(new EnemySyncEntry
                    {
                        EnemyKey = id,
                        TypeHash = typeHash,
                        PosX = ae.transform.position.x,
                        PosY = ae.transform.position.y,
                        Health = hp,
                        ScaleX = (sbyte)(ae.transform.localScale.x < 0f ? -1 : 1),
                        StateFlags = 1 // Alive
                    });
                }

                // Emit Death notices for any previously tracked enemy that was Destroyed since last snapshot
                if (_hostEnemyLastKnownHp.Count > currentAliveIds.Count)
                {
                    List<int> vanishedIds = new List<int>();
                    foreach (KeyValuePair<int, float> kvp in _hostEnemyLastKnownHp)
                    {
                        if (!currentAliveIds.Contains(kvp.Key))
                            vanishedIds.Add(kvp.Key);
                    }
                    for (int i = 0; i < vanishedIds.Count; i++)
                    {
                        int vid = vanishedIds[i];
                        Vector2 lastPos = _hostEnemyLastKnownPos.ContainsKey(vid) ? _hostEnemyLastKnownPos[vid] : Vector2.zero;
                        int tHash = _hostEnemyLastKnownType.ContainsKey(vid) ? _hostEnemyLastKnownType[vid] : 0;
                        if (entries.Count < 30 && _killedEnemyKeys.Add(vid))
                        {
                            entries.Add(new EnemySyncEntry
                            {
                                EnemyKey = vid,
                                TypeHash = tHash,
                                PosX = lastPos.x,
                                PosY = lastPos.y,
                                Health = 0f,
                                ScaleX = 1,
                                StateFlags = 2 // Dead
                            });
                        }
                        _hostEnemyLastKnownHp.Remove(vid);
                        _hostEnemyLastKnownPos.Remove(vid);
                        _hostEnemyLastKnownType.Remove(vid);
                    }
                }

                if (entries.Count > 0)
                {
                    byte[] pkt = CoopProtocol.BuildEnemySync(true, entries.ToArray(), entries.Count);
                    _transport.Send(pkt, forceImmediateReliable);
                }
            }
            catch { }
        }

        private void HandleEnemySync(BinaryReader br)
        {
            bool isHostSnapshot = br.ReadBoolean();
            ushort count = br.ReadUInt16();
            EnemySyncEntry[] entries = new EnemySyncEntry[count];
            for (int i = 0; i < count; i++)
            {
                entries[i].EnemyKey = br.ReadInt32();
                entries[i].TypeHash = br.ReadInt32();
                entries[i].PosX = br.ReadSingle();
                entries[i].PosY = br.ReadSingle();
                entries[i].Health = br.ReadSingle();
                entries[i].ScaleX = br.ReadSByte();
                entries[i].StateFlags = br.ReadByte();
            }
            ApplyRemoteEnemySync(isHostSnapshot, entries);
        }

        public static bool ShouldDestroyUnmatchedClientPlatformingEnemy(string gameObjectName, float firstSeenAgeSeconds, bool seenOnHostRecently)
        {
            if (seenOnHostRecently || firstSeenAgeSeconds <= 1.75f)
                return false;
            if (string.IsNullOrEmpty(gameObjectName) || gameObjectName.IndexOf("(Clone)", StringComparison.Ordinal) < 0)
                return false;
            return true;
        }

        public void ApplyRemoteEnemySync(bool isHostSnapshot, EnemySyncEntry[] entries)
        {
            if (Level.Current == null || Level.Current.Ending || Level.Won || entries == null)
                return;

            try
            {
                EnsureFastReflectionHandles();
                AbstractPlatformingLevelEnemy[] platEnemies = GetCachedPlatformingEnemies(false);
                VeggiesLevelCarrotHomingProjectile[] carrotProjectiles = GetCachedCarrotProjectiles(false);
                CollectAuxiliaryDamageableEnemies(_scratchAuxEnemies);
                List<AbstractCollidableObject> auxEnemies = _scratchAuxEnemies;
                FieldInfo platHpBf = _platEnemyHpBf;
                FieldInfo platStartedBf = _platEnemyStartedBf;
                MethodInfo platDieMethod = _platEnemyDieMethod;
                MethodInfo platOnStartMethod = _platEnemyOnStartMethod;
                FieldInfo carrotHpField = _carrotHpField;
                MethodInfo carrotDieMethod = _carrotDieMethod;
                int carrotTypeHash = GetTypeStableHash(typeof(VeggiesLevelCarrotHomingProjectile));

                if (isHostSnapshot && _transport.Role == CoopRole.Client)
                {
                    _scratchIntSetA.Clear();
                    HashSet<int> matchedLocalIds = _scratchIntSetA;

                    for (int i = 0; i < entries.Length; i++)
                    {
                        EnemySyncEntry e = entries[i];
                        bool isDeadEntry = (e.StateFlags & 2) != 0;

                        if (e.TypeHash == carrotTypeHash)
                        {
                            if (carrotProjectiles == null) continue;
                            VeggiesLevelCarrotHomingProjectile bestCarrot = null;
                            float bestDist = float.MaxValue;
                            for (int j = 0; j < carrotProjectiles.Length; j++)
                            {
                                VeggiesLevelCarrotHomingProjectile c = carrotProjectiles[j];
                                if (c == null || matchedLocalIds.Contains(c.GetInstanceID())) continue;
                                float d = Vector2.Distance(new Vector2(c.transform.position.x, c.transform.position.y), new Vector2(e.PosX, e.PosY));
                                if (d < bestDist)
                                {
                                    bestDist = d;
                                    bestCarrot = c;
                                }
                            }

                            if (bestCarrot != null && bestDist <= 650f)
                            {
                                int cid = bestCarrot.GetInstanceID();
                                matchedLocalIds.Add(cid);
                                _clientEnemyLastHostSeenTime[cid] = Time.unscaledTime;
                                if (isDeadEntry || e.Health <= 0f)
                                {
                                    _applyingRemoteEntityDamage = true;
                                    try
                                    {
                                        if (carrotDieMethod != null) carrotDieMethod.Invoke(bestCarrot, null);
                                    }
                                    finally
                                    {
                                        _applyingRemoteEntityDamage = false;
                                    }
                                }
                                else
                                {
                                    Vector3 targetPos = new Vector3(e.PosX, e.PosY, bestCarrot.transform.position.z);
                                    if (bestDist > 160f)
                                        bestCarrot.transform.position = targetPos;
                                    else
                                        bestCarrot.transform.position = Vector3.Lerp(bestCarrot.transform.position, targetPos, 0.65f);

                                    if (carrotHpField != null)
                                    {
                                        float curCHp = (float)carrotHpField.GetValue(bestCarrot);
                                        if (Mathf.Abs(curCHp - e.Health) > 15f)
                                        {
                                            carrotHpField.SetValue(bestCarrot, e.Health);
                                        }
                                        _clientEnemyLastReportedHp[cid] = e.Health;
                                    }
                                }
                            }
                            continue;
                        }

                        if (platEnemies != null)
                        {
                            AbstractPlatformingLevelEnemy bestEnemy = null;
                            float bestEnemyDist = float.MaxValue;
                            for (int j = 0; j < platEnemies.Length; j++)
                            {
                                AbstractPlatformingLevelEnemy pe = platEnemies[j];
                                if (pe == null || pe.Dead || matchedLocalIds.Contains(pe.GetInstanceID()))
                                    continue;
                                if (GetTypeStableHash(pe.GetType()) != e.TypeHash)
                                    continue;

                                float d = Vector2.Distance(new Vector2(pe.transform.position.x, pe.transform.position.y), new Vector2(e.PosX, e.PosY));
                                if (d < bestEnemyDist)
                                {
                                    bestEnemyDist = d;
                                    bestEnemy = pe;
                                }
                            }

                            if (bestEnemy != null && bestEnemyDist <= 650f)
                            {
                                int pid = bestEnemy.GetInstanceID();
                                matchedLocalIds.Add(pid);
                                _clientEnemyLastHostSeenTime[pid] = Time.unscaledTime;

                                if (isDeadEntry || e.Health <= 0f)
                                {
                                    _clientEnemySmoothTargets.Remove(pid);
                                    _applyingRemoteEntityDamage = true;
                                    try
                                    {
                                        if (platDieMethod != null) platDieMethod.Invoke(bestEnemy, null);
                                    }
                                    finally
                                    {
                                        _applyingRemoteEntityDamage = false;
                                    }
                                }
                                else
                                {
                                    bool isEnemyStarted = platStartedBf != null && (bool)platStartedBf.GetValue(bestEnemy);
                                    if (!isEnemyStarted && platOnStartMethod != null)
                                    {
                                        try { platOnStartMethod.Invoke(bestEnemy, null); } catch { }
                                    }

                                    // v1.3.4 anti-rubberband: Path, Shooting, Big, and direct AbstractPlatformingLevelEnemy subclasses
                                    // (Acorn, Chomper, Balloon, Flamer, Starfish, Fish, Duck, Dragonfly, etc.) drive transform.position
                                    // via internal per-frame coroutines/Bezier tweens; NEVER fight their transform on snapshots!
                                    // Only incremental ground-physics walkers (PlatformingLevelGroundMovementEnemy, excluding Rocket's
                                    // vertical launch_cr) get smooth per-frame drift correction when > 75px apart.
                                    bool isIncrementalGroundWalker = (bestEnemy is PlatformingLevelGroundMovementEnemy)
                                        && !(bestEnemy is FunhousePlatformingLevelRocket);
                                    if (isIncrementalGroundWalker)
                                    {
                                        Vector3 targetPos = new Vector3(e.PosX, e.PosY, bestEnemy.transform.position.z);
                                        if (bestEnemyDist > 260f)
                                        {
                                            bestEnemy.transform.position = targetPos;
                                            _clientEnemySmoothTargets.Remove(pid);
                                        }
                                        else if (bestEnemyDist > 75f)
                                        {
                                            _clientEnemySmoothTargets[pid] = targetPos;
                                        }
                                        else
                                        {
                                            _clientEnemySmoothTargets.Remove(pid);
                                        }
                                    }

                                    if (platHpBf != null)
                                    {
                                        if (Mathf.Abs(bestEnemy.Health - e.Health) > 15f)
                                        {
                                            platHpBf.SetValue(bestEnemy, e.Health);
                                        }
                                        _clientEnemyLastReportedHp[pid] = e.Health;
                                    }
                                }
                                continue;
                            }
                        }

                        // Auxiliary Airplane / Boss Summon Enemy reconciliation
                        AbstractCollidableObject bestAux = null;
                        float bestAuxDist = float.MaxValue;
                        for (int j = 0; j < auxEnemies.Count; j++)
                        {
                            AbstractCollidableObject ae = auxEnemies[j];
                            if (ae == null || IsEntityMarkedDead(ae) || matchedLocalIds.Contains(ae.GetInstanceID()))
                                continue;
                            if (GetTypeStableHash(ae.GetType()) != e.TypeHash)
                                continue;
                            float d = Vector2.Distance(new Vector2(ae.transform.position.x, ae.transform.position.y), new Vector2(e.PosX, e.PosY));
                            if (d < bestAuxDist)
                            {
                                bestAuxDist = d;
                                bestAux = ae;
                            }
                        }

                        if (bestAux != null && bestAuxDist <= 650f)
                        {
                            int aid = bestAux.GetInstanceID();
                            matchedLocalIds.Add(aid);
                            _clientEnemyLastHostSeenTime[aid] = Time.unscaledTime;
                            if (isDeadEntry || e.Health <= 0f)
                            {
                                _applyingRemoteEntityDamage = true;
                                try
                                {
                                    TryWriteEntitySubHp(bestAux, 0f);
                                    TryInvokeEntityDie(bestAux);
                                }
                                finally
                                {
                                    _applyingRemoteEntityDamage = false;
                                }
                            }
                            else
                            {
                                Vector3 targetPos = new Vector3(e.PosX, e.PosY, bestAux.transform.position.z);
                                if (bestAuxDist > 200f)
                                    bestAux.transform.position = targetPos;
                                else if (bestAuxDist > 40f)
                                    bestAux.transform.position = Vector3.Lerp(bestAux.transform.position, targetPos, 0.35f);
                                float curAuxHp;
                                if (TryReadEntitySubHp(bestAux, out curAuxHp) && Mathf.Abs(curAuxHp - e.Health) > 15f)
                                {
                                    TryWriteEntitySubHp(bestAux, e.Health);
                                }
                            }
                        }
                    }

                    // Clean up phantom Client-only dynamically spawned "(Clone)" enemies never seen on Host after 1.75s
                    // (NEVER destroy pre-placed Run-and-Gun scene enemies!)
                    if (platEnemies != null)
                    {
                        for (int j = 0; j < platEnemies.Length; j++)
                        {
                            AbstractPlatformingLevelEnemy pe = platEnemies[j];
                            if (pe == null || pe.Dead) continue;
                            if (pe.name == null || pe.name.IndexOf("(Clone)", StringComparison.Ordinal) < 0)
                                continue;
                            bool isEnemyStarted = platStartedBf == null || (bool)platStartedBf.GetValue(pe);
                            if (!isEnemyStarted) continue;
                            int pid = pe.GetInstanceID();
                            if (matchedLocalIds.Contains(pid)) continue;

                            float firstSeen;
                            if (!_clientEnemySpawnGraceTime.TryGetValue(pid, out firstSeen))
                            {
                                _clientEnemySpawnGraceTime[pid] = Time.unscaledTime;
                                continue;
                            }

                            float lastHostSeen;
                            bool seenOnHostRecently = _clientEnemyLastHostSeenTime.TryGetValue(pid, out lastHostSeen)
                                && (Time.unscaledTime - lastHostSeen) < 1.75f;
                            if (ShouldDestroyUnmatchedClientPlatformingEnemy(pe.name, Time.unscaledTime - firstSeen, seenOnHostRecently))
                            {
                                _clientEnemySmoothTargets.Remove(pid);
                                UnityEngine.Object.Destroy(pe.gameObject);
                            }
                        }
                    }
                }
                else if (!isHostSnapshot && _transport.Role == CoopRole.Host)
                {
                    // Apply Client damage reports onto Host authoritative enemies
                    for (int i = 0; i < entries.Length; i++)
                    {
                        EnemySyncEntry e = entries[i];
                        bool clientKilled = (e.StateFlags & 2) != 0;
                        float dmg = Mathf.Max(0f, e.Health);

                        if (e.TypeHash == carrotTypeHash)
                        {
                            if (carrotProjectiles == null) continue;
                            VeggiesLevelCarrotHomingProjectile bestCarrot = null;
                            float bestDist = float.MaxValue;
                            for (int j = 0; j < carrotProjectiles.Length; j++)
                            {
                                VeggiesLevelCarrotHomingProjectile c = carrotProjectiles[j];
                                if (c == null) continue;
                                float d = Vector2.Distance(new Vector2(c.transform.position.x, c.transform.position.y), new Vector2(e.PosX, e.PosY));
                                if (d < bestDist) { bestDist = d; bestCarrot = c; }
                            }
                            if (bestCarrot != null && bestDist <= 500f && carrotHpField != null)
                            {
                                float curHp = (float)carrotHpField.GetValue(bestCarrot) - dmg;
                                carrotHpField.SetValue(bestCarrot, curHp);
                                if ((clientKilled || curHp <= 0f) && carrotDieMethod != null)
                                {
                                    carrotDieMethod.Invoke(bestCarrot, null);
                                }
                            }
                            continue;
                        }

                        if (platEnemies == null) continue;
                        AbstractPlatformingLevelEnemy bestEnemy = null;
                        float bestEnemyDist = float.MaxValue;
                        for (int j = 0; j < platEnemies.Length; j++)
                        {
                            AbstractPlatformingLevelEnemy pe = platEnemies[j];
                            if (pe == null || pe.Dead || GetTypeStableHash(pe.GetType()) != e.TypeHash)
                                continue;
                            float d = Vector2.Distance(new Vector2(pe.transform.position.x, pe.transform.position.y), new Vector2(e.PosX, e.PosY));
                            if (d < bestEnemyDist) { bestEnemyDist = d; bestEnemy = pe; }
                        }
                        if (bestEnemy != null && bestEnemyDist <= 500f && platHpBf != null)
                        {
                            float curHp = bestEnemy.Health - dmg;
                            platHpBf.SetValue(bestEnemy, curHp);
                            if ((clientKilled || curHp <= 0f) && platDieMethod != null)
                            {
                                platDieMethod.Invoke(bestEnemy, null);
                            }
                        }
                    }
                }
            }
            catch { }
        }

        public void ApplyRemoteSpawnerTriggerSync(int spawnerHash, bool isStart)
        {
            if (Level.Current == null)
                return;

            try
            {
                if (_cachedLevelSpawners == null)
                {
                    _cachedLevelSpawners = UnityEngine.Object.FindObjectsOfType<PlatformingLevelEnemySpawner>();
                }
                PlatformingLevelEnemySpawner[] spawners = _cachedLevelSpawners;
                if (spawners == null) return;

                EnsureFastReflectionHandles();
                FieldInfo startedField = _spawnerStartedField;
                FieldInfo endedField = _spawnerEndedField;
                MethodInfo startSpawningMethod = _spawnerStartMethod;
                MethodInfo endSpawningMethod = _spawnerEndMethod;

                for (int i = 0; i < spawners.Length; i++)
                {
                    PlatformingLevelEnemySpawner sp = spawners[i];
                    if (sp == null || GetSpawnerStableHash(sp) != spawnerHash)
                        continue;

                    if (isStart)
                    {
                        bool alreadyStarted = startedField != null && (bool)startedField.GetValue(sp);
                        if (!alreadyStarted)
                        {
                            if (startedField != null) startedField.SetValue(sp, true);
                            if (startSpawningMethod != null) startSpawningMethod.Invoke(sp, null);
                        }
                    }
                    else
                    {
                        bool alreadyEnded = endedField != null && (bool)endedField.GetValue(sp);
                        if (!alreadyEnded)
                        {
                            if (endedField != null) endedField.SetValue(sp, true);
                            if (endSpawningMethod != null) endSpawningMethod.Invoke(sp, null);
                        }
                    }
                    break;
                }
            }
            catch { }
        }

        private void EnsureLevelHooks()
        {
            if (Level.Current == null || _hookedLevel == Level.Current)
                return;

            int newInstanceId = Level.Current.GetInstanceID();
            bool isSameSceneReload = (_hookedLevel != null && _lastHookedLevelInstanceId != 0 && _lastHookedLevelInstanceId != newInstanceId);

            _hookedLevel = Level.Current;
            _lastHookedLevelInstanceId = newInstanceId;
            _lastSentBossDamage = 0f;
            _lastSentBossPropertiesHp = -1f;
            _lastHostBossCurrentHealth = -1f;
            _lastHostBossStateIndex = 0;
            _hostConfirmedLevelWin = false;
            _wasLocalShooting = false;
            _wasRemoteParrying = false;
            _wasRemotePlaneShrunk = false;
            _wasRemotePlaneShooting = false;
            _lastSentPlaneWeaponId = 0;
            _processedDeathEffects.Clear();
            _syncedCoinHashes.Clear();
            _parriedMausoleumGhostIds.Clear();
            _clientBoundMausoleumGhosts.Clear();
            _startedSpawnerHashes.Clear();
            _endedSpawnerHashes.Clear();
            _clientEnemyLastHostSeenTime.Clear();
            _clientEnemySpawnGraceTime.Clear();
            _hostEnemyLastKnownHp.Clear();
            _hostEnemyLastKnownPos.Clear();
            _hostEnemyLastKnownType.Clear();
            _killedEnemyKeys.Clear();
            _clientEnemyLastReportedHp.Clear();
            _neutralizedRemoteProjectiles.Clear();
            _knownLocalProjectiles.Clear();
            _hookedDamageReceivers.Clear();
            _cachedEnemyReceivers.Clear();
            _cachedEnemyReceiverById.Clear();
            _nextDamageMissRefreshTime = 0f;
            _cachedDialoguePoints = null;
            _nextDialogueCacheRefreshTime = 0f;
            _cachedLevelSpawners = null;
            _cachedPlatformingEnemies = null;
            _nextPlatEnemiesRefreshTime = 0f;
            _cachedBossEntities.Clear();
            _bossEntitiesCachePopulated = false;
            _nextBossEntitiesRefreshTime = 0f;
            _cachedCarrotProjectiles = null;
            _nextCarrotProjectilesRefreshTime = 0f;
            _cachedVeggiesOnion = null;
            _nextVeggiesOnionRefreshTime = 0f;
            _cachedMausoleumGhosts = null;
            _nextMausoleumGhostsRefreshTime = 0f;
            _nextMapBoatmanCheckTime = 0f;
            _nextPauseGuiLookupTime = 0f;
            _cachedLevelCoins = null;
            _lastAnyPlayerDeadTime = -100f;
            _clientEnemySmoothTargets.Clear();
            _hasPrevLocalLevelPos = false;
            _lastRemotePlayerTick = 0;
            _lastRemoteBossSyncTick = 0;
            _hasRemoteLevelTarget = false;
            _hasRemoteMapTarget = false;
            _consecutiveRemoteNotShootingPackets = 0;
            _lastSyncedRemoteHealth = -1;
            _lastRemoteWeaponActivityTime = -100f;
            _pendingOutboundEntityDamage.Clear();
            _hostBossSubHpByInstance.Clear();
            _hostBossTypeByInstance.Clear();
            _hostBossPosByInstance.Clear();
            _killedBossEntityInstances.Clear();
            _lastSyncedBaronessPickedKey = string.Empty;
            _lastSyncedVeggiesOnionState = 0;
            _hookedMausoleumInstanceId = 0;
            _sentMausoleumLose = false;
            _preGateBossHpActive = false;
            _preGateSubHpOwner = null;
            SetIgnoreRemoteDeathWindow(2.5f);

            try
            {
                HookLevelActionField(_hookedLevel, "OnPreWinEvent", new Action(OnLocalLevelPreWin));
                HookLevelActionField(_hookedLevel, "OnWinEvent", new Action(OnLocalLevelWin));
                HookLevelActionField(_hookedLevel, "OnStateChangedEvent", new Action(OnLocalBossPhaseChanged));
                HookEnemyDamageReceivers();

                if (isSameSceneReload && !_applyingRemoteSceneLoad)
                {
                    ResetSceneEndTransitionDelay();
                    _syncedRngForLevelInstanceId = 0;
                    _rngSyncCountForCurrentLevel = 0;
                    _levelReadySentCountForCurrentLevel = 0;
                    _remoteReadyForLevelId = -1;
                    _remoteReadyForSeq = -1;
                    _levelReadyGoSentForCurrentSeq = false;

                    if (_transport.Role == CoopRole.Host)
                    {
                        _sceneLoadSequence++;
                        _currentRngSeed = NormalizeRngSeed(Environment.TickCount ^ (_sceneLoadSequence * 7919));
                        SynchronizeBossPropertiesRng(_currentRngSeed);
                        int encodedModeAndSeq = ((_sceneLoadSequence & 0xFFFFF) << 4) | (((int)Level.Current.mode) & 0xF);
                        byte[] reloadPkt = CoopProtocol.BuildLevelEvent(
                            LevelEventType.LevelReload,
                            0,
                            (int)Level.Current.CurrentLevel,
                            (float)encodedModeAndSeq,
                            _currentRngSeed);
                        _transport.Send(reloadPkt, true);
                        BeginLevelReadyGate((int)Level.Current.CurrentLevel);
                    }
                    else if (_transport.Role == CoopRole.Client)
                    {
                        _clientInitiatedReload = true;
                        _clientInitiatedReloadTime = Time.unscaledTime;
                        BeginLevelReadyGate((int)Level.Current.CurrentLevel);
                        byte[] reqPkt = CoopProtocol.BuildSceneRequest(
                            SceneRequestKind.ReloadLevel,
                            SceneManager.GetActiveScene().name,
                            (int)Level.Current.CurrentLevel,
                            (int)Level.Current.mode);
                        _transport.Send(reqPkt, true);
                    }
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("EnsureLevelHooks warning: " + ex.Message);
            }
        }

        private static void HookLevelActionField(Level level, string fieldName, Action handler)
        {
            FieldInfo fi = typeof(Level).GetField(fieldName, AllFlags);
            if (fi == null)
                return;
            Action current = fi.GetValue(level) as Action;
            fi.SetValue(level, (Action)Delegate.Combine(current, handler));
        }

        private void OnLocalBossPhaseChanged()
        {
            _bossEntitiesCachePopulated = false;
            _nextBossEntitiesRefreshTime = 0f;
            if (!_transport.IsConnected || _transport.Role != CoopRole.Host || Level.Current == null)
                return;

            // v1.3.5: Use 23-bit masked seed so Host and Client apply the exact same UnityEngine.Random.InitState
            int phaseSeed = NormalizeRngSeed(_currentRngSeed ^ (((int)_localTick + 1) * 0x45D9F));
            _currentRngSeed = phaseSeed;
            UnityEngine.Random.InitState(_currentRngSeed);
            float dmg = Level.Current.timeline != null ? Level.Current.timeline.damage : 0f;
            float bossHp = GetBossPropertiesHealth();
            byte stateIdxByte = (byte)Mathf.Clamp(GetBossPropertiesStateIndex(), 0, 255);
            byte[] pkt = CoopProtocol.BuildLevelEvent(LevelEventType.BossPhaseChange, stateIdxByte, dmg, bossHp, _currentRngSeed);
            _transport.Send(pkt, true);
        }

        private void OnLocalLevelPreWin()
        {
            if (!_transport.IsConnected || _transport.Role != CoopRole.Host || Level.Current == null)
                return;

            // Immediately notify Client to trigger synchronized KNOCKOUT!
            byte[] winPkt = CoopProtocol.BuildLevelEvent(
                LevelEventType.LevelWin,
                (byte)PlayerId.PlayerOne,
                Level.Current.timeline != null ? Level.Current.timeline.health : 0f,
                0f,
                (int)Level.Current.CurrentLevel);
            _transport.Send(winPkt, true);
        }

        private void OnLocalLevelWin()
        {
            MirrorAndSyncPlayerInventories(true);

            if (_onlineWrapper != null)
            {
                _onlineWrapper.AuditCoopPostWinAchievements();
            }

            if (!_transport.IsConnected || _transport.Role != CoopRole.Host)
                return;

            OnLocalLevelPreWin();
            SendSaveProgressForCurrentLevel();
            SendWorldSaveMirror();
        }

        public void SendSaveProgressForCurrentLevel()
        {
            try
            {
                if (!PlayerData.Initialized || PlayerData.Data == null || Level.Current == null)
                    return;

                Levels lvl = Level.Current.CurrentLevel;
                PlayerData.PlayerLevelDataObject lvlData = PlayerData.Data.GetLevelData(lvl);
                if (lvlData == null)
                    return;

                byte[] pkt = CoopProtocol.BuildSaveProgressSync(
                    (int)lvl,
                    lvlData.completed,
                    (int)lvlData.grade,
                    (int)lvlData.difficultyBeaten,
                    lvlData.bestTime,
                    lvlData.completedAsChaliceP1,
                    lvlData.completedAsChaliceP2,
                    lvlData.curseCharmP1,
                    lvlData.curseCharmP2,
                    PlayerData.Data.IsHardModeAvailable,
                    PlayerData.Data.IsHardModeAvailableDLC,
                    PlayerData.Data.GetCurrency(PlayerId.PlayerOne),
                    PlayerData.Data.GetCurrency(PlayerId.PlayerTwo));

                _transport.Send(pkt, true);
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("SendSaveProgressForCurrentLevel error: " + ex.Message);
            }
        }

        private void SendLocalPlayerState()
        {
            PlayerId localId = GetLocalPlayerId();

            if (Map.Current != null && Map.Current.players != null && Map.Current.players.Length > (int)localId)
            {
                MapPlayerController mapCtrl = Map.Current.players[(int)localId];
                if (mapCtrl != null)
                {
                    sbyte mx = 0, my = 0;
                    PlayerStateFlags mapFlags = PlayerStateFlags.MapScene;
                    bool isStationaryOrTransition = (mapCtrl.state != MapPlayerController.State.Walking)
                        || (Map.Current.CurrentState != Map.State.Ready);
                    if (isStationaryOrTransition)
                    {
                        mapFlags |= PlayerStateFlags.MapStationary;
                    }
                    else if (mapCtrl.input != null)
                    {
                        mx = (sbyte)mapCtrl.input.GetAxisInt(PlayerInput.Axis.X, false, false);
                        my = (sbyte)mapCtrl.input.GetAxisInt(PlayerInput.Axis.Y, false, false);
                    }

                    PlayerStatePacket mapPkt = new PlayerStatePacket
                    {
                        Tick = _localTick,
                        PlayerIdByte = (byte)localId,
                        PosX = mapCtrl.transform.position.x,
                        PosY = mapCtrl.transform.position.y,
                        VelX = mapCtrl.Velocity.x,
                        VelY = mapCtrl.Velocity.y,
                        MoveX = mx,
                        MoveY = my,
                        Flags = mapFlags,
                        Health = 3,
                        HealthMax = 3
                    };
                    _transport.Send(mapPkt.Serialize(), false);
                    return;
                }
            }

            AbstractPlayerController ctrl = PlayerManager.GetPlayer(localId);
            if (ctrl == null)
                return;

            PlayerStatePacket pkt = new PlayerStatePacket
            {
                Tick = _localTick,
                PlayerIdByte = (byte)localId,
                PosX = ctrl.transform.position.x,
                PosY = ctrl.transform.position.y,
                Health = (byte)(ctrl.stats != null ? Mathf.Clamp(ctrl.stats.Health, 0, 255) : 3),
                HealthMax = (byte)(ctrl.stats != null ? Mathf.Clamp(ctrl.stats.HealthMax, 0, 255) : 3),
                SuperMeter = ctrl.stats != null ? ctrl.stats.SuperMeter : 0f
            };

            PlayerStateFlags flags = PlayerStateFlags.None;
            if (ctrl.IsDead && !IsRemoteDeathCurrentlyIgnored && (Level.Current == null || !Level.Current.Ending))
                flags |= PlayerStateFlags.IsDead;
            if (ctrl.stats != null && ctrl.stats.isChalice) flags |= PlayerStateFlags.IsChalice;

            LevelPlayerController lvlCtrl = ctrl as LevelPlayerController;
            if (lvlCtrl != null)
            {
                Vector2 curLevelPos = new Vector2(ctrl.transform.position.x, ctrl.transform.position.y);
                float nowUnscaled = Time.unscaledTime;
                if (_hasPrevLocalLevelPos)
                {
                    float dt = nowUnscaled - _prevLocalLevelPosTime;
                    if (dt >= 0.004f && dt < 0.25f && Vector2.Distance(curLevelPos, _prevLocalLevelPos) < 140f)
                    {
                        pkt.VelX = Mathf.Clamp((curLevelPos.x - _prevLocalLevelPos.x) / dt, -1400f, 1400f);
                        pkt.VelY = Mathf.Clamp((curLevelPos.y - _prevLocalLevelPos.y) / dt, -1800f, 1800f);
                    }
                }
                _prevLocalLevelPos = curLevelPos;
                _prevLocalLevelPosTime = nowUnscaled;
                _hasPrevLocalLevelPos = true;

                if (lvlCtrl.motor != null)
                {
                    if (lvlCtrl.motor.Grounded && lvlCtrl.motor.Locked)
                    {
                        pkt.VelX = 0f;
                    }
                    pkt.LookX = (sbyte)lvlCtrl.motor.LookDirection.x.Value;
                    pkt.LookY = (sbyte)lvlCtrl.motor.LookDirection.y.Value;
                    int trueLookX = lvlCtrl.motor.TrueLookDirection.x.Value;
                    pkt.MoveX = (sbyte)(trueLookX != 0 ? trueLookX : 1);
                    pkt.MoveY = (sbyte)lvlCtrl.motor.MoveDirection.y.Value;

                    if (lvlCtrl.motor.Grounded) flags |= PlayerStateFlags.Grounded;
                    if (lvlCtrl.motor.Ducking) flags |= PlayerStateFlags.Ducking;
                    if (lvlCtrl.motor.Dashing) flags |= PlayerStateFlags.Dashing;
                    if (lvlCtrl.motor.Parrying) flags |= PlayerStateFlags.Parrying;
                    if (lvlCtrl.motor.Locked) flags |= PlayerStateFlags.Locked;
                    if (lvlCtrl.motor.IsUsingSuperOrEx) flags |= PlayerStateFlags.UsingSuperOrEx;
                }

                if (lvlCtrl.weaponManager != null)
                {
                    bool isShooting = lvlCtrl.weaponManager.IsShooting;
                    if (isShooting) flags |= PlayerStateFlags.Shooting;

                    EnsureFastReflectionHandles();
                    if (_lvlWepCurrentField != null)
                    {
                        pkt.CurrentWeaponId = (int)_lvlWepCurrentField.GetValue(lvlCtrl.weaponManager);
                    }

                    if (isShooting != _wasLocalShooting)
                    {
                        _wasLocalShooting = isShooting;
                        byte[] wPkt = CoopProtocol.BuildWeaponAction(
                            (byte)localId,
                            isShooting ? WeaponActionType.BasicStart : WeaponActionType.BasicEnd,
                            pkt.CurrentWeaponId,
                            pkt.LookX,
                            pkt.LookY);
                        _transport.Send(wPkt, true);
                    }
                }
            }
            else
            {
                PlanePlayerController planeCtrl = ctrl as PlanePlayerController;
                if (planeCtrl != null)
                {
                    flags |= PlayerStateFlags.PlaneScene;
                    if (planeCtrl.Shrunk) flags |= PlayerStateFlags.PlaneShrunk;
                    if (planeCtrl.Parrying) flags |= PlayerStateFlags.Parrying;
                    if (planeCtrl.motor != null)
                    {
                        pkt.VelX = planeCtrl.motor.Velocity.x;
                        pkt.VelY = planeCtrl.motor.Velocity.y;
                        pkt.MoveX = (sbyte)planeCtrl.motor.MoveDirection.x.Value;
                        pkt.MoveY = (sbyte)planeCtrl.motor.MoveDirection.y.Value;
                    }
                    if (planeCtrl.weaponManager != null)
                    {
                        bool isShooting = planeCtrl.weaponManager.IsShooting;
                        if (isShooting) flags |= PlayerStateFlags.Shooting;
                        EnsureFastReflectionHandles();
                        if (_planeWepCurrentField != null)
                        {
                            pkt.CurrentWeaponId = (int)_planeWepCurrentField.GetValue(planeCtrl.weaponManager);
                        }

                        // Issue #9 (v1.3.2): Broadcast reliable WeaponAction packets for PlanePlayerController
                        // weapon switches and basic start/end just like LevelPlayerController!
                        if (pkt.CurrentWeaponId != 0 && pkt.CurrentWeaponId != _lastSentPlaneWeaponId)
                        {
                            _lastSentPlaneWeaponId = pkt.CurrentWeaponId;
                            byte[] swPkt = CoopProtocol.BuildWeaponAction(
                                (byte)localId,
                                WeaponActionType.SwitchWeapon,
                                pkt.CurrentWeaponId,
                                1f,
                                0f);
                            _transport.Send(swPkt, true);
                        }

                        if (isShooting != _wasLocalShooting)
                        {
                            _wasLocalShooting = isShooting;
                            byte[] wPkt = CoopProtocol.BuildWeaponAction(
                                (byte)localId,
                                isShooting ? WeaponActionType.BasicStart : WeaponActionType.BasicEnd,
                                pkt.CurrentWeaponId,
                                1f,
                                0f);
                            _transport.Send(wPkt, true);
                        }
                    }
                }
            }

            pkt.Flags = flags;
            _transport.Send(pkt.Serialize(), false);
        }

        private void OnPacketReceived(byte[] data, int length)
        {
            if (data == null || length <= 0 || length > data.Length)
                return;

            try
            {
                // Zero-allocation fast path for 60Hz PlayerState packets
                if ((PacketType)data[0] == PacketType.PlayerState && length >= PlayerStatePacket.WireSize)
                {
                    HandlePlayerState(PlayerStatePacket.DeserializeFromBytes(data));
                    return;
                }

                using (MemoryStream ms = new MemoryStream(data, 0, length, false))
                using (BinaryReader br = new BinaryReader(ms))
                {
                    PacketType type = (PacketType)br.ReadByte();
                    switch (type)
                    {
                        case PacketType.Handshake:
                            HandleHandshake(br);
                            break;
                        case PacketType.HandshakeReject:
                            HandleHandshakeReject(br);
                            break;
                        case PacketType.PlayerState:
                            HandlePlayerState(PlayerStatePacket.Deserialize(br));
                            break;
                        case PacketType.WeaponAction:
                            HandleWeaponAction(br);
                            break;
                        case PacketType.LevelEvent:
                            HandleLevelEvent(br);
                            break;
                        case PacketType.SceneSync:
                            HandleSceneSync(br);
                            break;
                        case PacketType.SceneRequest:
                            HandleSceneRequest(br);
                            break;
                        case PacketType.WorldSaveMirrorChunk:
                            HandleWorldSaveMirrorChunk(br);
                            break;
                        case PacketType.AchievementSync:
                            HandleAchievementSync(br);
                            break;
                        case PacketType.SaveProgressSync:
                            HandleSaveProgressSync(br);
                            break;
                        case PacketType.LoadoutSync:
                            HandleLoadoutSync(br);
                            break;
                        case PacketType.InventorySync:
                            HandleInventorySync(br);
                            break;
                        case PacketType.MapLevelSelectSync:
                            HandleMapLevelSelectSync(br);
                            break;
                        case PacketType.DialogueSync:
                            HandleDialogueSync(br);
                            break;
                        case PacketType.EquipMenuSync:
                            HandleEquipMenuSync(br);
                            break;
                        case PacketType.ShopStateSync:
                            HandleShopStateSync(br);
                            break;
                        case PacketType.MausoleumGhostSync:
                            HandleMausoleumGhostSync(br);
                            break;
                        case PacketType.EnemySync:
                            HandleEnemySync(br);
                            break;
                        case PacketType.BossEntitySync:
                            HandleBossEntitySync(br);
                            break;
                        case PacketType.EntityDamageSync:
                            HandleEntityDamageSync(br);
                            break;
                        case PacketType.FullResyncRequest:
                            HandleFullResyncRequest(br);
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("OnPacketReceived parse error: " + ex.Message);
            }
        }

        private void HandleHandshake(BinaryReader br)
        {
            uint protoVer = br.ReadUInt32();
            uint epoch = br.ReadUInt32();
            int rngSeed = br.ReadInt32();
            int primaryWep = br.ReadInt32();
            int secondaryWep = br.ReadInt32();
            int superId = br.ReadInt32();
            int charmId = br.ReadInt32();

            bool remoteDlc = true;
            HandshakeStage stage = HandshakeStage.Hello;
            string remoteVer = "1.0.0";

            if (br.BaseStream.Position < br.BaseStream.Length)
                remoteDlc = br.ReadBoolean();
            if (br.BaseStream.Position < br.BaseStream.Length)
                stage = (HandshakeStage)br.ReadByte();
            if (br.BaseStream.Position < br.BaseStream.Length)
                remoteVer = br.ReadString();

            if (protoVer != CoopProtocol.ProtocolVersion)
            {
                string rejectReason = string.Format(
                    "Versao incompativel! Voce tem v{0} (proto {1}) e o parceiro tem v{2} (proto {3}). Atualizem o mod!",
                    CoopProtocol.ModVersion, CoopProtocol.ProtocolVersion, remoteVer, protoVer);
                _lastVersionMismatchError = rejectReason;
                byte[] rejectPkt = CoopProtocol.BuildHandshakeReject(CoopProtocol.ProtocolVersion, CoopProtocol.ModVersion, rejectReason);
                _transport.Send(rejectPkt, true);
                _transport.RejectIncompatiblePeer(rejectReason);
                return;
            }

            _nextDlcCheckTime = 0f;
            _remoteHasDlc = remoteDlc;
            _remoteModVersion = remoteVer;
            _handshakeCompleted = true;

            if (_transport.Role == CoopRole.Client)
            {
                _sessionEpoch = epoch;
                _currentRngSeed = NormalizeRngSeed(rngSeed);
                SynchronizeBossPropertiesRng(_currentRngSeed);
            }

            SanitizeLoadoutForDlc(ref primaryWep, ref secondaryWep, ref superId, ref charmId);
            ApplyRemoteLoadout(GetRemotePlayerId(), primaryWep, secondaryWep, superId, charmId);

            if (stage == HandshakeStage.Hello)
            {
                SendHandshakeStage(HandshakeStage.Welcome);
                if (_transport.Role == CoopRole.Host)
                {
                    SendWorldSaveMirror();
                    string activeScene = SceneManager.GetActiveScene().name;
                    if (!string.IsNullOrEmpty(activeScene)
                        && activeScene != "scene_title"
                        && activeScene != "scene_start"
                        && activeScene != "scene_slot_select"
                        && activeScene != "scene_load_helper")
                    {
                        int lvlId = (int)SceneLoader.CurrentLevel;
                        int diff = Level.Current != null ? (int)Level.Current.mode : (int)Level.CurrentMode;
                        if (!IsDlcSceneOrLevel(activeScene, lvlId) || BothPlayersHaveDlc)
                        {
                            _transport.Send(CoopProtocol.BuildSceneSync(activeScene, lvlId, diff, _currentRngSeed, _sceneLoadSequence), true);
                        }
                    }
                }
            }
            else if (stage == HandshakeStage.Welcome)
            {
                SendHandshakeStage(HandshakeStage.Ready);
            }

            if (Map.Current != null && !BothPlayersHaveDlc)
            {
                DisableDlcBoatmanOnMap();
            }

            CupheadCoopBootstrapper.Log(string.Format(
                "Handshake stage={0} ok (proto={1}, ver={2}, remoteDlc={3}, bothHaveDlc={4}, seed={5}).",
                stage, protoVer, remoteVer, remoteDlc, BothPlayersHaveDlc, rngSeed));
        }

        private void HandleHandshakeReject(BinaryReader br)
        {
            uint remoteProto = br.ReadUInt32();
            string remoteVer = br.ReadString();
            string reason = br.ReadString();
            _lastVersionMismatchError = reason;
            _transport.RejectIncompatiblePeer(reason);
            CupheadCoopBootstrapper.Log("Handshake rejected by peer (ver=" + remoteVer + ", proto=" + remoteProto + "): " + reason);
        }

        private void HandleLoadoutSync(BinaryReader br)
        {
            byte playerIdByte = br.ReadByte();
            int primaryWep = br.ReadInt32();
            int secondaryWep = br.ReadInt32();
            int superId = br.ReadInt32();
            int charmId = br.ReadInt32();

            SanitizeLoadoutForDlc(ref primaryWep, ref secondaryWep, ref superId, ref charmId);

            PlayerId remoteId = GetRemotePlayerId();
            if (playerIdByte == (byte)remoteId)
            {
                ApplyRemoteLoadout(remoteId, primaryWep, secondaryWep, superId, charmId);
            }
        }

        private static void ApplyRemoteLoadout(PlayerId targetId, int primaryWep, int secondaryWep, int superId, int charmId)
        {
            if (!PlayerData.Initialized || PlayerData.Data == null || primaryWep == 0)
                return;

            PlayerData.PlayerLoadouts.PlayerLoadout remoteLoadout = PlayerData.Data.Loadouts.GetPlayerLoadout(targetId);
            if (remoteLoadout != null)
            {
                remoteLoadout.primaryWeapon = (Weapon)primaryWep;
                remoteLoadout.secondaryWeapon = (Weapon)secondaryWep;
                remoteLoadout.super = (Super)superId;
                remoteLoadout.charm = (Charm)charmId;
                remoteLoadout.HasEquippedSecondaryRegularWeapon = (secondaryWep != (int)Weapon.None && secondaryWep != 0);
            }

            // Issue #8 (v1.3.2) & v1.3.4: Only refresh Equip Menu card front icons when the Equip UI is actually open
            // and active in hierarchy (calling Refresh() on an inactive LevelEquipUI inside a level logs 4 Unity coroutine errors!)
            if (AbstractEquipUI.Current != null
                && AbstractEquipUI.Current.gameObject.activeInHierarchy
                && (AbstractEquipUI.Current.CurrentState == AbstractEquipUI.ActiveState.Active
                    || AbstractEquipUI.Current.state == AbstractPauseGUI.State.Paused))
            {
                try
                {
                    FieldInfo cardField = typeof(AbstractEquipUI).GetField(targetId == PlayerId.PlayerTwo ? "playerTwo" : "playerOne", AllFlags);
                    FieldInfo frontCardField = typeof(MapEquipUICard).GetField("front", AllFlags);
                    if (cardField != null && frontCardField != null)
                    {
                        MapEquipUICard card = cardField.GetValue(AbstractEquipUI.Current) as MapEquipUICard;
                        if (card != null && card.gameObject.activeInHierarchy)
                        {
                            MapEquipUICardFront cardFront = frontCardField.GetValue(card) as MapEquipUICardFront;
                            if (cardFront != null && cardFront.gameObject.activeInHierarchy)
                            {
                                cardFront.Refresh();
                            }
                        }
                    }
                }
                catch { }
            }
        }

        private void HandleInventorySync(BinaryReader br)
        {
            if (!PlayerData.Initialized || PlayerData.Data == null)
                return;

            // Host save is authoritative; only accept InventorySync on Host if we are inside Porkrind's Shop
            // (where Player 2 can purchase an item) or running automated self-tests.
            if (_transport.Role == CoopRole.Host && ShopScene.Current == null && !CoopOnlineInterface.TestModeNoSteamWrite)
                return;

            int coinsP1 = br.ReadInt32();
            int coinsP2 = br.ReadInt32();

            ushort wLen = br.ReadUInt16();
            for (int i = 0; i < wLen; i++)
            {
                Weapon w = (Weapon)br.ReadInt32();
                if (!BothPlayersHaveDlc && IsDlcWeapon((int)w))
                    continue;
                if (!PlayerData.Data.IsUnlocked(PlayerId.PlayerOne, w))
                    PlayerData.Data.Gift(PlayerId.PlayerOne, w);
                if (!PlayerData.Data.IsUnlocked(PlayerId.PlayerTwo, w))
                    PlayerData.Data.Gift(PlayerId.PlayerTwo, w);
            }

            ushort sLen = br.ReadUInt16();
            for (int i = 0; i < sLen; i++)
            {
                Super s = (Super)br.ReadInt32();
                if (!PlayerData.Data.IsUnlocked(PlayerId.PlayerOne, s))
                    PlayerData.Data.Gift(PlayerId.PlayerOne, s);
                if (!PlayerData.Data.IsUnlocked(PlayerId.PlayerTwo, s))
                    PlayerData.Data.Gift(PlayerId.PlayerTwo, s);
            }

            ushort cLen = br.ReadUInt16();
            for (int i = 0; i < cLen; i++)
            {
                Charm c = (Charm)br.ReadInt32();
                if (!BothPlayersHaveDlc && IsDlcCharm((int)c))
                    continue;
                if (!PlayerData.Data.IsUnlocked(PlayerId.PlayerOne, c))
                    PlayerData.Data.Gift(PlayerId.PlayerOne, c);
                if (!PlayerData.Data.IsUnlocked(PlayerId.PlayerTwo, c))
                    PlayerData.Data.Gift(PlayerId.PlayerTwo, c);
            }

            int authoritativeCoins = Math.Max(0, coinsP1);
            SetPlayerCurrencyExact(PlayerId.PlayerOne, authoritativeCoins);
            SetPlayerCurrencyExact(PlayerId.PlayerTwo, authoritativeCoins);

            if (ShopScene.Current != null)
            {
                MethodInfo checkAll = typeof(ShopScene).GetMethod("HasBoughtEverythingForAchievement", AllFlags);
                if (checkAll != null)
                {
                    bool boughtAll = (bool)checkAll.Invoke(ShopScene.Current, new object[] { PlayerId.PlayerOne });
                    if (boughtAll && OnlineManager.Instance != null && OnlineManager.Instance.Interface != null)
                    {
                        OnlineManager.Instance.Interface.UnlockAchievement(PlayerId.Any, "BoughtAllItems");
                    }
                }
            }
        }

        /// <summary>
        /// Advances the remote player puppet and drifted ground enemies smoothly every rendered Update() frame
        /// using velocity dead-reckoning and frame-rate-independent exponential smoothing, eliminating camera
        /// ratchet stutter in CupheadLevelCamera.UpdatePath() during Run & Gun stages and P2P packet bursts.
        /// </summary>
        public void InterpolateRemoteEntitiesSmoothly()
        {
            float dt = Time.deltaTime;
            if (dt <= 0.0001f || PauseManager.state == PauseManager.State.Paused)
                return;

            PlayerId remoteId = GetRemotePlayerId();

            // 1. World Map Puppet per-frame interpolation
            if (Map.Current != null && _hasRemoteMapTarget && Map.Current.players != null && Map.Current.players.Length > (int)remoteId)
            {
                MapPlayerController mapRemote = Map.Current.players[(int)remoteId];
                if (mapRemote != null)
                {
                    float age = Mathf.Clamp(Time.unscaledTime - _lastRemoteMapPacketTime, 0f, 0.08f);
                    Vector3 predicted = new Vector3(
                        _remoteMapTargetPos.x + _remoteMapTargetVel.x * age,
                        _remoteMapTargetPos.y + _remoteMapTargetVel.y * age,
                        mapRemote.transform.position.z);
                    float dist = Vector3.Distance(mapRemote.transform.position, predicted);
                    if (dist > 10f)
                    {
                        mapRemote.transform.position = predicted;
                    }
                    else if (dist > 0.001f)
                    {
                        float alpha = 1f - Mathf.Exp(-20f * dt);
                        mapRemote.transform.position = Vector3.Lerp(mapRemote.transform.position, predicted, alpha);
                    }
                }
            }

            // 2. Level / Run & Gun / Plane Puppet per-frame velocity-predicted interpolation
            if (Level.Current != null && _hasRemoteLevelTarget)
            {
                AbstractPlayerController remoteCtrl = PlayerManager.GetPlayer(remoteId);
                if (remoteCtrl != null && !remoteCtrl.IsDead)
                {
                    DetachRemotePuppetFromMovingPlatform(remoteCtrl);
                    float dlgX;
                    if (!TryGetActiveDialogueTargetX(remoteId, out dlgX))
                    {
                        float age = Mathf.Clamp(Time.unscaledTime - _lastRemoteStatePacketTime, 0f, 0.10f);
                        Vector3 predicted = new Vector3(
                            _remoteLevelTargetPos.x + _remoteLevelTargetVel.x * age,
                            _remoteLevelTargetPos.y + _remoteLevelTargetVel.y * age,
                            remoteCtrl.transform.position.z);
                        float dist = Vector3.Distance(remoteCtrl.transform.position, predicted);
                        if (dist > 160f)
                        {
                            remoteCtrl.transform.position = predicted;
                        }
                        else if (dist > 0.05f)
                        {
                            float alpha = 1f - Mathf.Exp(-22f * dt);
                            remoteCtrl.transform.position = Vector3.Lerp(remoteCtrl.transform.position, predicted, alpha);
                        }
                    }
                }
            }

            // 3. Smoothly blend any drifted non-path ground enemies on Guest without 12 Hz rubberbanding
            if (_clientEnemySmoothTargets.Count > 0 && _cachedPlatformingEnemies != null)
            {
                float enemyAlpha = 1f - Mathf.Exp(-10f * dt);
                for (int i = 0; i < _cachedPlatformingEnemies.Length; i++)
                {
                    AbstractPlatformingLevelEnemy pe = _cachedPlatformingEnemies[i];
                    if (pe == null) continue;
                    int pid = pe.GetInstanceID();
                    Vector3 targetPos;
                    if (!_clientEnemySmoothTargets.TryGetValue(pid, out targetPos))
                        continue;

                    if (pe.Dead)
                    {
                        _clientEnemySmoothTargets.Remove(pid);
                        continue;
                    }

                    Vector3 cur = pe.transform.position;
                    targetPos.z = cur.z;
                    float d = Vector3.Distance(cur, targetPos);
                    if (d <= 4f)
                    {
                        _clientEnemySmoothTargets.Remove(pid);
                    }
                    else
                    {
                        pe.transform.position = Vector3.Lerp(cur, targetPos, enemyAlpha);
                    }
                }
            }
        }

        private void HandlePlayerState(PlayerStatePacket pkt)
        {
            // Discard out-of-order unreliable UDP PlayerState packets so delayed older ticks never yank the puppet
            // or camera path backward! Allow large wrap/reset jumps (>= 1000 ticks) on reconnect.
            if (_lastRemotePlayerTick != 0 && pkt.Tick != 0 && pkt.Tick < _lastRemotePlayerTick && (_lastRemotePlayerTick - pkt.Tick) < 1000)
                return;
            if (pkt.Tick != 0)
                _lastRemotePlayerTick = pkt.Tick;

            PlayerId remoteId = GetRemotePlayerId();

            // 1. World Map Puppet Sync (Position + Animator X/Y/Speed)
            if ((pkt.Flags & PlayerStateFlags.MapScene) != 0)
            {
                if (Map.Current != null && Map.Current.players != null && Map.Current.players.Length > (int)remoteId)
                {
                    MapPlayerController mapRemote = Map.Current.players[(int)remoteId];
                    if (mapRemote != null)
                    {
                        Vector3 targetPos = new Vector3(pkt.PosX, pkt.PosY, mapRemote.transform.position.z);
                        if (!_hasRemoteMapTarget || Vector3.Distance(mapRemote.transform.position, targetPos) > 10f)
                        {
                            mapRemote.transform.position = targetPos;
                        }
                        _remoteMapTargetPos = targetPos;
                        _remoteMapTargetVel = ((pkt.Flags & PlayerStateFlags.MapStationary) != 0)
                            ? Vector2.zero
                            : new Vector2(pkt.VelX, pkt.VelY);
                        _lastRemoteMapPacketTime = Time.unscaledTime;
                        _hasRemoteMapTarget = true;

                        if (mapRemote.animator != null)
                        {
                            // Issue #12 (v1.3.2): Never leave the remote puppet stuck spinning in the "Jump" state
                            // when entering or exiting a non-won location on the World Map, and never set (X=0, Y=0)
                            // on the 8-way directional Animator (preserve last facing direction, defaulting to (0, -1))!
                            if (!Level.Won)
                            {
                                AnimatorStateInfo st = mapRemote.animator.GetCurrentAnimatorStateInfo(0);
                                if (st.IsName("Jump") || st.IsName("WinChalice_Loop"))
                                {
                                    mapRemote.animator.SetTrigger("OnJumpComplete");
                                }
                            }

                            bool isStationary = (pkt.Flags & PlayerStateFlags.MapStationary) != 0
                                || mapRemote.state != MapPlayerController.State.Walking;
                            int mx = isStationary ? 0 : pkt.MoveX;
                            int my = isStationary ? 0 : pkt.MoveY;
                            int speed = (mx != 0 || my != 0) ? 1 : 0;

                            if (mx != 0 || my != 0)
                            {
                                _lastRemoteMapFacingX = (sbyte)mx;
                                _lastRemoteMapFacingY = (sbyte)my;
                            }
                            else if (_lastRemoteMapFacingX == 0 && _lastRemoteMapFacingY == 0)
                            {
                                _lastRemoteMapFacingY = -1;
                            }

                            mapRemote.animator.SetInteger("X", _lastRemoteMapFacingX);
                            mapRemote.animator.SetInteger("Y", _lastRemoteMapFacingY);
                            mapRemote.animator.SetInteger("Speed", speed);

                            if (mx != 0 && mapRemote.animationController != null && mapRemote.animationController.spriteRenderer != null)
                            {
                                Vector3 sc = mapRemote.animationController.spriteRenderer.transform.localScale;
                                sc.x = mx < 0 ? -Mathf.Abs(sc.x) : Mathf.Abs(sc.x);
                                mapRemote.animationController.spriteRenderer.transform.localScale = sc;
                            }
                        }
                    }
                }
                return;
            }

            // 2. Level / Plane Puppet Sync
            AbstractPlayerController remoteCtrl = PlayerManager.GetPlayer(remoteId);
            if (remoteCtrl == null)
                return;

            EnsureFastReflectionHandles();
            DetachRemotePuppetFromMovingPlatform(remoteCtrl);

            // Issue #1 & #5 (v1.3.0): While an NPC / Ms. Chalice dialogue is active, keep the remote puppet at
            // its dialogue target X and Grounded so DialogueInteractionPoint.move_cr finishes without waiting!
            float dlgTargetX;
            bool hasDlgTarget = TryGetActiveDialogueTargetX(remoteId, out dlgTargetX);
            if (hasDlgTarget)
            {
                pkt.PosX = dlgTargetX;
                pkt.Flags |= PlayerStateFlags.Grounded;
                pkt.Flags &= ~PlayerStateFlags.Locked;
            }

            Vector3 newPos = new Vector3(pkt.PosX, pkt.PosY, remoteCtrl.transform.position.z);

            // Issue #3 (v1.3.0): Discard stale death packets after Retry / during LevelReadyGate,
            // and clear _hasRemoteLevelTarget while dead so revive never snaps back to pre-death pit coordinates!
            if ((pkt.Flags & PlayerStateFlags.IsDead) != 0)
            {
                _hasRemoteLevelTarget = false;
                _consecutiveRemoteAlivePacketsWhileDead = 0;
                if (!remoteCtrl.IsDead && !IsRemoteDeathCurrentlyIgnored)
                {
                    if (_lastSyncedRemoteHealth > 0 && Level.ScoringData != null)
                    {
                        Level.ScoringData.numTimesHit += _lastSyncedRemoteHealth;
                    }
                    _lastSyncedRemoteHealth = 0;
                    ApplyRemoteDeathEvent(remoteId, newPos);
                }
                return;
            }
            else if (pkt.Health > 0)
            {
                if (remoteCtrl.IsDead)
                {
                    _consecutiveRemoteAlivePacketsWhileDead++;
                    if (IsRemoteDeathCurrentlyIgnored || _consecutiveRemoteAlivePacketsWhileDead >= 8)
                    {
                        _consecutiveRemoteAlivePacketsWhileDead = 0;
                        ForceRestoreAliveRemotePuppet(remoteCtrl, pkt.Health, newPos);
                    }
                }
                else
                {
                    _consecutiveRemoteAlivePacketsWhileDead = 0;
                }
            }

            if (hasDlgTarget || !_hasRemoteLevelTarget || Vector3.Distance(remoteCtrl.transform.position, newPos) > 140f)
            {
                remoteCtrl.transform.position = newPos;
            }
            _remoteLevelTargetPos = newPos;
            _remoteLevelTargetVel = hasDlgTarget ? Vector2.zero : new Vector2(pkt.VelX, pkt.VelY);
            _lastRemoteStatePacketTime = Time.unscaledTime;
            _hasRemoteLevelTarget = true;

            if (remoteCtrl.stats != null && pkt.Health > 0)
            {
                int desiredMax = Mathf.Max((int)pkt.HealthMax, (int)pkt.Health);
                if (desiredMax > 0 && remoteCtrl.stats.HealthMax != desiredMax && _statsHealthMaxBf != null)
                {
                    _statsHealthMaxBf.SetValue(remoteCtrl.stats, desiredMax);
                }

                if (remoteCtrl.stats.Health != pkt.Health)
                {
                    if (_lastSyncedRemoteHealth > 0 && pkt.Health < _lastSyncedRemoteHealth && Level.ScoringData != null && !IsRemoteDeathCurrentlyIgnored)
                    {
                        Level.ScoringData.numTimesHit += (_lastSyncedRemoteHealth - pkt.Health);
                    }
                    if (_statsHealthBf != null && _statsOnHealthChangedMethod != null)
                    {
                        _statsHealthBf.SetValue(remoteCtrl.stats, (int)pkt.Health);
                        _statsOnHealthChangedMethod.Invoke(remoteCtrl.stats, null);
                    }
                    else
                    {
                        remoteCtrl.stats.SetHealth(pkt.Health);
                    }
                }
                _lastSyncedRemoteHealth = pkt.Health;
            }

            if (remoteCtrl.stats != null && pkt.SuperMeter >= 0f && Mathf.Abs(remoteCtrl.stats.SuperMeter - pkt.SuperMeter) >= 0.25f)
            {
                try
                {
                    if (_statsSuperMeterBf != null)
                        _statsSuperMeterBf.SetValue(remoteCtrl.stats, pkt.SuperMeter);
                    if (_statsOnSuperChangedMethod != null)
                        _statsOnSuperChangedMethod.Invoke(remoteCtrl.stats, BoxedTrueArgArray);
                }
                catch { }
            }

            bool isParrying = (pkt.Flags & PlayerStateFlags.Parrying) != 0;
            bool parryStarted = isParrying && !_wasRemoteParrying;
            _wasRemoteParrying = isParrying;
            if ((pkt.Flags & (PlayerStateFlags.Shooting | PlayerStateFlags.UsingSuperOrEx)) != 0)
            {
                _lastRemoteWeaponActivityTime = Time.unscaledTime;
            }

            LevelPlayerController lvlRemote = remoteCtrl as LevelPlayerController;
            if (lvlRemote != null)
            {
                if (lvlRemote.motor != null)
                {
                    bool isGrounded = (pkt.Flags & PlayerStateFlags.Grounded) != 0;
                    bool isLocked = (pkt.Flags & PlayerStateFlags.Locked) != 0;
                    bool isDashing = (pkt.Flags & PlayerStateFlags.Dashing) != 0;
                    int facingX = pkt.MoveX != 0 ? pkt.MoveX : 1;

                    if (_motorGroundedBf != null) _motorGroundedBf.SetValue(lvlRemote.motor, isGrounded ? BoxedTrue : BoxedFalse);
                    if (_motorLockedBf != null) _motorLockedBf.SetValue(lvlRemote.motor, isLocked ? BoxedTrue : BoxedFalse);
                    if (_motorParryingBf != null) _motorParryingBf.SetValue(lvlRemote.motor, isParrying ? BoxedTrue : BoxedFalse);
                    if (_motorLookBf != null) _motorLookBf.SetValue(lvlRemote.motor, new Trilean2(pkt.LookX, pkt.LookY));
                    if (_motorTrueLookBf != null) _motorTrueLookBf.SetValue(lvlRemote.motor, new Trilean2(facingX, pkt.LookY));
                    if (_motorMoveBf != null) _motorMoveBf.SetValue(lvlRemote.motor, new Trilean2(pkt.LookX, pkt.MoveY));

                    if (_motorDashMgrField != null)
                    {
                        object dm = _motorDashMgrField.GetValue(lvlRemote.motor);
                        if (dm != null)
                        {
                            if (_dashMgrDirField != null) _dashMgrDirField.SetValue(dm, facingX);
                            object dashStateObj = isDashing ? _boxedDashActive : _boxedDashReady;
                            if (_dashMgrStateField != null && dashStateObj != null) _dashMgrStateField.SetValue(dm, dashStateObj);
                        }
                    }
                }
                if (lvlRemote.weaponManager != null)
                {
                    if (_lvlWepUpdateAimMethod != null) _lvlWepUpdateAimMethod.Invoke(lvlRemote.weaponManager, null);

                    // Self-heal ground shooting start & stop across Retry or delayed/dropped edge packets
                    if ((pkt.Flags & PlayerStateFlags.Shooting) != 0)
                    {
                        _consecutiveRemoteNotShootingPackets = 0;
                        if (!lvlRemote.weaponManager.IsShooting)
                        {
                            lvlRemote.weaponManager.IsShooting = true;
                            if (_lvlWepStartBasicMethod != null) _lvlWepStartBasicMethod.Invoke(lvlRemote.weaponManager, null);
                        }
                    }
                    else if (lvlRemote.weaponManager.IsShooting)
                    {
                        _consecutiveRemoteNotShootingPackets++;
                        if (_consecutiveRemoteNotShootingPackets >= 4)
                        {
                            _consecutiveRemoteNotShootingPackets = 0;
                            lvlRemote.weaponManager.IsShooting = false;
                            if (_lvlWepEndBasicMethod != null) _lvlWepEndBasicMethod.Invoke(lvlRemote.weaponManager, null);
                        }
                    }
                    else
                    {
                        _consecutiveRemoteNotShootingPackets = 0;
                    }
                }
                if (parryStarted && lvlRemote.parryController != null)
                {
                    MethodInfo sp = typeof(LevelPlayerParryController).GetMethod("StartParry", AllFlags);
                    if (sp != null) sp.Invoke(lvlRemote.parryController, null);
                }
            }
            else
            {
                PlanePlayerController planeRemote = remoteCtrl as PlanePlayerController;
                if (planeRemote != null)
                {
                    if (parryStarted && planeRemote.parryController != null)
                    {
                        MethodInfo sp = typeof(PlanePlayerParryController).GetMethod("StartParry", AllFlags);
                        if (sp != null) sp.Invoke(planeRemote.parryController, null);
                    }

                    bool isShrunk = (pkt.Flags & PlayerStateFlags.PlaneShrunk) != 0;
                    if (isShrunk != _wasRemotePlaneShrunk && planeRemote.animationController != null)
                    {
                        _wasRemotePlaneShrunk = isShrunk;
                        EnsureFastReflectionHandles();
                        if (_planeAnimShrinkStateField != null)
                        {
                            _planeAnimShrinkStateField.SetValue(planeRemote.animationController, Enum.ToObject(_planeAnimShrinkStateField.FieldType, isShrunk ? 1 : 0));
                        }
                        if (planeRemote.animator != null)
                        {
                            planeRemote.animator.SetLayerWeight(1, isShrunk ? 1f : 0f);
                            planeRemote.animator.Play(isShrunk ? "Shrink_In" : "Shrink_Out");
                        }
                    }

                    bool isPlaneShooting = (pkt.Flags & PlayerStateFlags.Shooting) != 0;
                    if (planeRemote.weaponManager != null)
                    {
                        EnsurePlaneWeaponsInitialized(planeRemote.weaponManager);

                        if (pkt.CurrentWeaponId != 0 && _planeWepCurrentField != null)
                        {
                            Weapon cur = (Weapon)_planeWepCurrentField.GetValue(planeRemote.weaponManager);
                            if (cur != (Weapon)pkt.CurrentWeaponId)
                            {
                                if (_planeWepSwitchMethod != null)
                                    _planeWepSwitchMethod.Invoke(planeRemote.weaponManager, new object[] { (Weapon)pkt.CurrentWeaponId });
                                else
                                    _planeWepCurrentField.SetValue(planeRemote.weaponManager, (Weapon)pkt.CurrentWeaponId);
                            }
                        }

                        // Issue #9 (v1.3.2): Self-heal plane shooting state if edge was missed across Retry!
                        if (isPlaneShooting != _wasRemotePlaneShooting || (isPlaneShooting && !planeRemote.weaponManager.IsShooting))
                        {
                            _wasRemotePlaneShooting = isPlaneShooting;
                            planeRemote.weaponManager.IsShooting = isPlaneShooting;
                            MethodInfo m = isPlaneShooting ? _planeWepStartBasicMethod : _planeWepEndBasicMethod;
                            if (m != null) m.Invoke(planeRemote.weaponManager, null);
                        }
                    }
                }
            }
        }

        private void HandleWeaponAction(BinaryReader br)
        {
            byte playerIdByte = br.ReadByte();
            WeaponActionType action = (WeaponActionType)br.ReadByte();
            int weaponId = br.ReadInt32();
            float aimX = br.ReadSingle();
            float aimY = br.ReadSingle();

            if (!BothPlayersHaveDlc && IsDlcWeapon(weaponId))
            {
                weaponId = (int)Weapon.level_weapon_peashot;
            }

            PlayerId remoteId = GetRemotePlayerId();
            if (playerIdByte != (byte)remoteId)
                return;

            AbstractPlayerController remoteCtrl = PlayerManager.GetPlayer(remoteId);
            if (remoteCtrl == null)
                return;

            _applyingRemoteWeaponAction = true;
            try
            {
                LevelPlayerController lvlRemote = remoteCtrl as LevelPlayerController;
                if (lvlRemote != null && lvlRemote.weaponManager != null)
                {
                    if (lvlRemote.motor != null)
                    {
                        lvlRemote.motor.ForceLooking(new Trilean2((int)aimX, (int)aimY));
                    }

                    FieldInfo cwField = typeof(LevelPlayerWeaponManager).GetField("currentWeapon", AllFlags);
                    if (cwField != null && weaponId != 0)
                    {
                        Weapon cur = (Weapon)cwField.GetValue(lvlRemote.weaponManager);
                        if (cur != (Weapon)weaponId)
                        {
                            MethodInfo switchMethod = typeof(LevelPlayerWeaponManager).GetMethod("SwitchWeapon", AllFlags);
                            if (switchMethod != null)
                                switchMethod.Invoke(lvlRemote.weaponManager, new object[] { (Weapon)weaponId });
                        }
                    }

                    switch (action)
                    {
                        case WeaponActionType.BasicStart:
                            _consecutiveRemoteNotShootingPackets = 0;
                            lvlRemote.weaponManager.IsShooting = true;
                            MethodInfo startBasic = typeof(LevelPlayerWeaponManager).GetMethod("StartBasic", AllFlags);
                            if (startBasic != null) startBasic.Invoke(lvlRemote.weaponManager, null);
                            break;
                        case WeaponActionType.BasicEnd:
                            _consecutiveRemoteNotShootingPackets = 0;
                            lvlRemote.weaponManager.IsShooting = false;
                            MethodInfo endBasic = typeof(LevelPlayerWeaponManager).GetMethod("EndBasic", AllFlags);
                            if (endBasic != null) endBasic.Invoke(lvlRemote.weaponManager, null);
                            break;
                        case WeaponActionType.ExStart:
                            MethodInfo startEx = typeof(LevelPlayerWeaponManager).GetMethod("StartEx", AllFlags);
                            if (startEx != null) startEx.Invoke(lvlRemote.weaponManager, null);
                            break;
                        case WeaponActionType.SuperStart:
                            MethodInfo startSuper = typeof(LevelPlayerWeaponManager).GetMethod("StartSuper", AllFlags);
                            if (startSuper != null) startSuper.Invoke(lvlRemote.weaponManager, null);
                            break;
                    }
                    return;
                }

                PlanePlayerController planeRemote = remoteCtrl as PlanePlayerController;
                if (planeRemote != null && planeRemote.weaponManager != null)
                {
                    EnsurePlaneWeaponsInitialized(planeRemote.weaponManager);

                    FieldInfo cwField = typeof(PlanePlayerWeaponManager).GetField("currentWeapon", AllFlags);
                    if (cwField != null && weaponId != 0)
                    {
                        Weapon cur = (Weapon)cwField.GetValue(planeRemote.weaponManager);
                        if (cur != (Weapon)weaponId)
                        {
                            MethodInfo switchMethod = typeof(PlanePlayerWeaponManager).GetMethod("SwitchWeapon", AllFlags);
                            if (switchMethod != null)
                                switchMethod.Invoke(planeRemote.weaponManager, new object[] { (Weapon)weaponId });
                            else
                                cwField.SetValue(planeRemote.weaponManager, (Weapon)weaponId);
                        }
                    }

                    switch (action)
                    {
                        case WeaponActionType.BasicStart:
                            _wasRemotePlaneShooting = true;
                            planeRemote.weaponManager.IsShooting = true;
                            MethodInfo startPlaneBasic = typeof(PlanePlayerWeaponManager).GetMethod("StartBasic", AllFlags);
                            if (startPlaneBasic != null) startPlaneBasic.Invoke(planeRemote.weaponManager, null);
                            break;
                        case WeaponActionType.BasicEnd:
                            _wasRemotePlaneShooting = false;
                            planeRemote.weaponManager.IsShooting = false;
                            MethodInfo endPlaneBasic = typeof(PlanePlayerWeaponManager).GetMethod("EndBasic", AllFlags);
                            if (endPlaneBasic != null) endPlaneBasic.Invoke(planeRemote.weaponManager, null);
                            break;
                        case WeaponActionType.ExStart:
                            MethodInfo startPlaneEx = typeof(PlanePlayerWeaponManager).GetMethod("StartEx", AllFlags);
                            if (startPlaneEx != null) startPlaneEx.Invoke(planeRemote.weaponManager, null);
                            break;
                        case WeaponActionType.SuperStart:
                            MethodInfo startPlaneSuper = typeof(PlanePlayerWeaponManager).GetMethod("StartSuper", AllFlags);
                            if (startPlaneSuper != null) startPlaneSuper.Invoke(planeRemote.weaponManager, null);
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("HandleWeaponAction warning: " + ex.Message);
            }
            finally
            {
                _applyingRemoteWeaponAction = false;
                _lastRemoteWeaponActivityTime = Time.unscaledTime;
                NeutralizeRemotePuppetProjectiles(true);
            }
        }

        private void HandleFullResyncRequest(BinaryReader br)
        {
            byte requesterId = br.ReadByte();
            int clientActiveLevelId = br.ReadInt32();
            CupheadCoopBootstrapper.Log("[CoopDiag] Received FullResyncRequest from Player " + (PlayerId)requesterId + " (clientLevel=" + clientActiveLevelId + ")");
            if (_transport.Role == CoopRole.Host && _transport.IsConnected)
            {
                TriggerManualFullResync(true);
            }
        }

        public void TriggerManualFullResync(bool requestedByRemote = false)
        {
            _manualResyncCount++;
            try
            {
                _lastRemotePlayerTick = 0;
                _lastRemoteBossSyncTick = 0;
                _hasRemoteLevelTarget = false;
                _hasRemoteMapTarget = false;
                _clientEnemySmoothTargets.Clear();
                ForceMultiplayerPlayerTwoJoined(true);
                ConfigureLocalAndRemoteInputs();
                HookEnemyDamageReceivers();
                SendLocalLoadout(true);

                string activeScene = SceneManager.GetActiveScene().name;
                CupheadCoopBootstrapper.Log(string.Format(
                    "[CoopDiag] TriggerManualFullResync executed (role={0}, requestedByRemote={1}, scene={2}, connected={3})",
                    _transport.Role, requestedByRemote, activeScene, _transport.IsConnected));

                if (!_transport.IsConnected)
                    return;

                if (_transport.Role == CoopRole.Client && !requestedByRemote)
                {
                    int curLvl = Level.Current != null ? (int)Level.Current.CurrentLevel : -1;
                    byte[] reqPkt = CoopProtocol.BuildFullResyncRequest((byte)GetLocalPlayerId(), curLvl);
                    _transport.Send(reqPkt, true);
                    SendLocalPlayerState();
                    return;
                }

                if (_transport.Role == CoopRole.Host)
                {
                    MirrorAndSyncPlayerInventories(true);

                    if (!string.IsNullOrEmpty(activeScene)
                        && activeScene != "scene_title"
                        && activeScene != "scene_start"
                        && activeScene != "scene_slot_select"
                        && activeScene != "scene_load_helper"
                        && activeScene != "scene_cutscene_load")
                    {
                        int lvlId = Level.Current != null ? (int)Level.Current.CurrentLevel : (int)SceneLoader.CurrentLevel;
                        int diff = Level.Current != null ? (int)Level.Current.mode : (int)Level.CurrentMode;
                        if (!IsDlcSceneOrLevel(activeScene, lvlId) || BothPlayersHaveDlc)
                        {
                            byte[] scenePkt = CoopProtocol.BuildSceneSync(activeScene, lvlId, diff, _currentRngSeed, _sceneLoadSequence);
                            _transport.Send(scenePkt, true);
                        }
                    }

                    if (Map.Current != null)
                    {
                        EnforceMapPlayersAndCameraTether(true);
                        SendWorldSaveMirror();
                    }

                    if (Level.Current != null)
                    {
                        float currentDmg = Level.Current.timeline != null ? Level.Current.timeline.damage : 0f;
                        float bossHp = GetBossPropertiesHealth();
                        int stateIdx = GetBossPropertiesStateIndex();
                        // playerIdByte = 99 marks an explicit forced full resync (0.5f precision instead of 30f drift threshold)
                        byte[] dmgPkt = CoopProtocol.BuildLevelEvent(
                            LevelEventType.BossDamage,
                            99,
                            currentDmg,
                            bossHp,
                            stateIdx);
                        _transport.Send(dmgPkt, true);

                        _lastSyncedBaronessPickedKey = string.Empty;
                        _lastSyncedVeggiesOnionState = 0;
                        MonitorSpecialBossDeterminism();
                        MonitorBossEntitiesSync(true);
                        MonitorEnemiesAndSpawners(true);
                    }

                    SendLocalPlayerState();
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("TriggerManualFullResync warning: " + ex.Message);
            }
        }

        private void HandleLevelEvent(BinaryReader br)
        {
            LevelEventType evtType = (LevelEventType)br.ReadByte();
            byte playerIdByte = br.ReadByte();
            float valA = br.ReadSingle();
            float valB = br.ReadSingle();
            int intVal = br.ReadInt32();

            switch (evtType)
            {
                case LevelEventType.BossDamage:
                    if ((_transport.Role == CoopRole.Client || playerIdByte == 99) && Level.Current != null)
                    {
                        bool isForcedResync = (playerIdByte == 99);
                        float reconcileThreshold = isForcedResync ? 0.5f : 30.0f;

                        if (_transport.Role == CoopRole.Client)
                        {
                            SyncClientBossPhaseIndex(intVal, valB);
                        }

                        if (valB >= 0f && _transport.Role == CoopRole.Client)
                        {
                            _lastHostBossCurrentHealth = valB;
                            if (EnsureBossProperties())
                            {
                                float localHp = GetBossPropertiesHealth();
                                // Keep 1 HP Knockout Gate until LevelEventType.LevelWin arrives
                                float targetHp = _hostConfirmedLevelWin ? valB : Mathf.Max(1f, valB);
                                if (localHp > targetHp + reconcileThreshold)
                                {
                                    _applyingRemoteEntityDamage = true;
                                    try { _bossDealDamageMethod.Invoke(_cachedBossProps, new object[] { localHp - targetHp }); }
                                    catch { }
                                    finally { _applyingRemoteEntityDamage = false; }
                                }
                                else if (localHp >= 0f && localHp < targetHp - reconcileThreshold && _bossCurrentHealthBackingField != null)
                                {
                                    _bossCurrentHealthBackingField.SetValue(_cachedBossProps, targetHp);
                                }
                            }
                        }

                        if (Level.Current.timeline != null && _transport.Role == CoopRole.Client)
                        {
                            float maxSafeDmg = _hostConfirmedLevelWin
                                ? Level.Current.timeline.health
                                : Mathf.Max(0f, Level.Current.timeline.health - 1f);
                            float targetDmg = Mathf.Min(valA, maxSafeDmg);
                            float delta = targetDmg - Level.Current.timeline.damage;
                            if (delta > reconcileThreshold)
                            {
                                Level.Current.timeline.DealDamage(delta);
                            }
                        }
                    }
                    break;

                case LevelEventType.BossPhaseChange:
                    _bossEntitiesCachePopulated = false;
                    _nextBossEntitiesRefreshTime = 0f;
                    if (_transport.Role == CoopRole.Client)
                    {
                        // v1.3.5: Do NOT call SynchronizeBossPropertiesRng() on phase change (which re-shuffles Client
                        // patterns[] / string[]!). Apply identical masked seed to UnityEngine.Random.InitState only!
                        _currentRngSeed = NormalizeRngSeed(intVal);
                        UnityEngine.Random.InitState(_currentRngSeed);
                        if (valB >= 0f)
                        {
                            _lastHostBossCurrentHealth = valB;
                        }
                        SyncClientBossPhaseIndex(playerIdByte, valB);
                        if (Level.Current != null && Level.Current.timeline != null)
                        {
                            float maxSafeDmg = _hostConfirmedLevelWin
                                ? Level.Current.timeline.health
                                : Mathf.Max(0f, Level.Current.timeline.health - 1f);
                            float targetDmg = Mathf.Min(valA, maxSafeDmg);
                            float delta = targetDmg - Level.Current.timeline.damage;
                            if (delta > 0f)
                                Level.Current.timeline.DealDamage(delta);
                        }
                        CupheadCoopBootstrapper.Log("[CoopDiag] BossPhase: Client synced to phase stateIndex=" + playerIdByte + " (hp=" + valB + ", seed=" + _currentRngSeed + ")");
                    }
                    break;

                case LevelEventType.SpawnerTriggerSync:
                    if (_transport.Role == CoopRole.Client)
                    {
                        ApplyRemoteSpawnerTriggerSync(intVal, valA < 1.5f);
                    }
                    break;

                case LevelEventType.BaronessMiniBossSync:
                    if (_transport.Role == CoopRole.Client || CoopOnlineInterface.TestModeNoSteamWrite)
                    {
                        ApplyBaronessMiniBossSync(intVal);
                    }
                    break;

                case LevelEventType.VeggiesStateSync:
                    if (_transport.Role == CoopRole.Client || CoopOnlineInterface.TestModeNoSteamWrite)
                    {
                        ApplyVeggiesStateSync(intVal);
                    }
                    break;

                case LevelEventType.LevelWin:
                    if (_transport.Role == CoopRole.Client)
                    {
                        ForceClientLevelWinKnockout();
                    }
                    break;

                case LevelEventType.LevelLose:
                    if (_transport.Role == CoopRole.Client)
                    {
                        ForceClientMausoleumLose();
                    }
                    break;

                case LevelEventType.MausoleumGhostParried:
                    ApplyRemoteMausoleumGhostParried(new Vector2(valA, valB), intVal != 0);
                    break;

                case LevelEventType.LevelReady:
                {
                    bool isGoPacket = (playerIdByte & CoopProtocol.LevelReadyGoFlag) != 0;
                    int recvSeq = (int)Mathf.Round(valA);
                    int recvSeed = (int)Mathf.Round(valB);

                    // Ignore stale LevelReady packets from a dying pre-retry scene!
                    if (recvSeq > 0 && _sceneLoadSequence > 0 && recvSeq < _sceneLoadSequence)
                    {
                        break;
                    }

                    bool localSceneLoading = SceneLoader.Exists && SceneLoader.CurrentlyLoading;

                    if (recvSeq > _sceneLoadSequence)
                    {
                        _sceneLoadSequence = recvSeq;
                        if (_waitingAtLevelReadyGate)
                            _levelReadyGateSeq = recvSeq;
                    }

                    _remoteReadyForLevelId = intVal;
                    _remoteReadyForSeq = recvSeq;

                    if (_transport.Role == CoopRole.Client && recvSeed != 0)
                    {
                        _currentRngSeed = NormalizeRngSeed(recvSeed);
                        // Internally guarded: runs at most ONCE per Level instance and NEVER after Level.Current.Started
                        SynchronizeBossPropertiesRng(_currentRngSeed);
                    }

                    if (_waitingAtLevelReadyGate
                        && _levelReadyGateLevelId == intVal
                        && (recvSeq == 0 || _levelReadyGateSeq <= 0 || recvSeq == _levelReadyGateSeq)
                        && !localSceneLoading)
                    {
                        if (_transport.Role == CoopRole.Host && !_levelReadyGoSentForCurrentSeq && _transport.IsConnected)
                        {
                            _levelReadyGoSentForCurrentSeq = true;
                            SendLevelReadyPacket(intVal, true);
                        }
                        CupheadCoopBootstrapper.Log("LevelReadyGate released via remote LevelReady event for level " + (Levels)intVal + " (seq=" + recvSeq + ", go=" + isGoPacket + ")");
                        ReleaseLevelReadyGate();
                    }
                    else if (_transport.Role == CoopRole.Host
                        && !isGoPacket
                        && !_levelReadyGoSentForCurrentSeq
                        && !localSceneLoading
                        && Level.Current != null
                        && (int)Level.Current.CurrentLevel == intVal
                        && (recvSeq == 0 || recvSeq == _sceneLoadSequence)
                        && _transport.IsConnected)
                    {
                        // One-shot GO reply only if Host never sent GO for this sequence; ZERO echo loop possible!
                        _levelReadyGoSentForCurrentSeq = true;
                        SendLevelReadyPacket(intVal, true);
                    }
                    break;
                }

                case LevelEventType.PauseSync:
                    CupheadCoopBootstrapper.Log("[CoopDiag] PauseSync: Partner toggled pause=" + (intVal != 0));
                    ApplyRemotePauseSync(intVal != 0);
                    break;

                case LevelEventType.PlayerDeath:
                    CupheadCoopBootstrapper.Log("[CoopDiag] PlayerDeath: Partner (" + (PlayerId)playerIdByte + ") died at (" + valA.ToString("F1") + "," + valB.ToString("F1") + ")");
                    ApplyRemoteDeathEvent((PlayerId)playerIdByte, new Vector3(valA, valB, 0f));
                    break;

                case LevelEventType.PlayerRevive:
                case LevelEventType.PlayerStealHealthRevive:
                    CupheadCoopBootstrapper.Log("[CoopDiag] PlayerRevive: (" + evtType + ") for " + (PlayerId)playerIdByte + " at (" + valA.ToString("F1") + "," + valB.ToString("F1") + ")");
                    ApplyRemoteReviveEvent(evtType, (PlayerId)playerIdByte, new Vector3(valA, valB, 0f));
                    break;

                case LevelEventType.LevelReload:
                    if (_transport.Role == CoopRole.Client)
                    {
                        int encodedModeSeq = (int)Mathf.Round(valB);
                        int reloadMode = encodedModeSeq & 0xF;
                        int reloadSeq = encodedModeSeq >> 4;
                        if (reloadSeq > 0)
                            _sceneLoadSequence = reloadSeq;
                        else
                            _sceneLoadSequence++;

                        if (_waitingAtLevelReadyGate)
                            _levelReadyGateSeq = _sceneLoadSequence;

                        _currentRngSeed = NormalizeRngSeed(intVal);
                        CupheadCoopBootstrapper.Log("[CoopDiag] LevelOutcome: Client applying LevelReload (Retry) for level=" + (Levels)(int)valA + " (seq=" + _sceneLoadSequence + ", seed=" + _currentRngSeed + ")");
                        _remoteReadyForLevelId = -1;
                        _remoteReadyForSeq = -1;
                        _levelReadyGoSentForCurrentSeq = false;
                        SetIgnoreRemoteDeathWindow(2.5f);

                        if (_clientInitiatedReload && (Time.unscaledTime - _clientInitiatedReloadTime) < 8.0f)
                        {
                            // Client already initiated this reload locally; adopt Host's seq & RNG seed once before Started!
                            _clientInitiatedReload = false;
                            SynchronizeBossPropertiesRng(_currentRngSeed);
                            break;
                        }

                        _wasSceneLoaderLoading = true;
                        _ignoreClientSceneRequestUntilTime = Time.unscaledTime + 3.5f;
                        _applyingRemoteSceneLoad = true;
                        try
                        {
                            Level.SetCurrentMode((Level.Mode)reloadMode);
                            if (Level.IsDicePalace || Level.IsDicePalaceMain)
                            {
                                DicePalaceMainLevelGameInfo.CleanUpRetry();
                            }
                            SceneLoader.ReloadLevel();
                        }
                        finally
                        {
                            _applyingRemoteSceneLoad = false;
                        }
                    }
                    break;

                case LevelEventType.KingDiceBoardSync:
                    if (_transport.Role == CoopRole.Client)
                    {
                        DicePalaceMainLevelGameInfo.PLAYER_SPACES_MOVED = (int)valA;
                        DicePalaceMainLevelGameInfo.TURN_COUNTER = (int)valB;
                        if (DicePalaceMainLevelGameInfo.HEART_INDEXES != null && DicePalaceMainLevelGameInfo.HEART_INDEXES.Length >= 3)
                        {
                            DicePalaceMainLevelGameInfo.HEART_INDEXES[0] = intVal & 0xFF;
                            DicePalaceMainLevelGameInfo.HEART_INDEXES[1] = (intVal >> 8) & 0xFF;
                            DicePalaceMainLevelGameInfo.HEART_INDEXES[2] = (intVal >> 16) & 0xFF;
                        }
                    }
                    break;

                case LevelEventType.KingDiceRoll:
                    ApplyRemoteKingDiceRoll(intVal);
                    break;

                case LevelEventType.CoinCollected:
                    ApplyRemoteCoinCollected(intVal);
                    break;

                case LevelEventType.DjimmiActivated:
                    if (PlayerData.Initialized && PlayerData.Data != null && !PlayerData.Data.DjimmiActivatedCurrentRegion())
                    {
                        _lastDjimmiState = true;
                        PlayerData.Data.TryActivateDjimmi();
                    }
                    break;
            }
        }

        private void ApplyRemoteDeathEvent(PlayerId deadPlayerId, Vector3 pos)
        {
            if (deadPlayerId != GetRemotePlayerId() || IsRemoteDeathCurrentlyIgnored)
                return;

            _applyingRemoteDeath = true;
            try
            {
                AbstractPlayerController p = PlayerManager.GetPlayer(deadPlayerId);
                if (p == null || p.IsDead)
                    return;

                if (pos != Vector3.zero)
                {
                    p.transform.position = new Vector3(pos.x, pos.y, p.transform.position.z);
                }

                if (p.stats != null)
                {
                    p.stats.SetHealth(0);
                    MethodInfo onStatsDeath = typeof(PlayerStatsManager).GetMethod("OnStatsDeath", AllFlags);
                    if (onStatsDeath != null)
                    {
                        onStatsDeath.Invoke(p.stats, null);
                    }
                }
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("ApplyRemoteDeathEvent warning: " + ex.Message);
            }
            finally
            {
                _applyingRemoteDeath = false;
            }
        }

        private void ForceRestoreAliveRemotePuppet(AbstractPlayerController remoteCtrl, int health, Vector3 pos)
        {
            if (remoteCtrl == null)
                return;

            _hasRemoteLevelTarget = false;

            try
            {
                // Destroy any lingering death effect ghost for this player
                PlayerDeathEffect[] effects = UnityEngine.Object.FindObjectsOfType<PlayerDeathEffect>();
                if (effects != null)
                {
                    FieldInfo pidField = typeof(PlayerDeathEffect).GetField("playerId", AllFlags);
                    for (int i = 0; i < effects.Length; i++)
                    {
                        if (effects[i] != null && pidField != null && (PlayerId)pidField.GetValue(effects[i]) == remoteCtrl.id)
                        {
                            UnityEngine.Object.Destroy(effects[i].gameObject);
                        }
                    }
                }

                if (remoteCtrl.stats != null)
                {
                    remoteCtrl.stats.SetHealth(Mathf.Max(1, health));
                }

                FieldInfo isDeadBf = typeof(AbstractPlayerController).GetField("<IsDead>k__BackingField", AllFlags);
                if (isDeadBf != null)
                {
                    isDeadBf.SetValue(remoteCtrl, false);
                }

                if (!remoteCtrl.gameObject.activeSelf)
                {
                    remoteCtrl.gameObject.SetActive(true);
                }

                MethodInfo onRevive = typeof(AbstractPlayerController).GetMethod("OnRevive", AllFlags);
                if (onRevive != null)
                {
                    onRevive.Invoke(remoteCtrl, new object[] { pos });
                }

                ConfigureLocalAndRemoteInputs();
                CupheadCoopBootstrapper.Log("Self-healed desynced dead state on remote puppet (" + remoteCtrl.id + ").");
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("ForceRestoreAliveRemotePuppet warning: " + ex.Message);
            }
        }

        private void ApplyRemoteReviveEvent(LevelEventType evtType, PlayerId revivedId, Vector3 pos)
        {
            if (revivedId == GetRemotePlayerId())
            {
                _hasRemoteLevelTarget = false;
            }
            try
            {
                PlayerDeathEffect[] effects = UnityEngine.Object.FindObjectsOfType<PlayerDeathEffect>();
                if (effects != null)
                {
                    FieldInfo pidField = typeof(PlayerDeathEffect).GetField("playerId", AllFlags);
                    FieldInfo exitingField = typeof(PlayerDeathEffect).GetField("exiting", AllFlags);
                    for (int i = 0; i < effects.Length; i++)
                    {
                        PlayerDeathEffect eff = effects[i];
                        if (eff == null || pidField == null) continue;
                        PlayerId pid = (PlayerId)pidField.GetValue(eff);
                        if (pid != revivedId) continue;

                        _processedDeathEffects.Add(eff.GetInstanceID());
                        bool alreadyExiting = exitingField != null && (bool)exitingField.GetValue(eff);
                        if (!alreadyExiting)
                        {
                            string methodName = (evtType == LevelEventType.PlayerStealHealthRevive)
                                ? "ReviveOutOfFrame"
                                : "OnParrySwitch";
                            MethodInfo m = typeof(PlayerDeathEffect).GetMethod(methodName, AllFlags);
                            if (m != null)
                            {
                                m.Invoke(eff, null);
                                return;
                            }
                        }
                    }
                }

                AbstractPlayerController p = PlayerManager.GetPlayer(revivedId);
                if (p != null && p.IsDead)
                {
                    if (evtType == LevelEventType.PlayerStealHealthRevive)
                    {
                        PlayerId partnerId = (revivedId == PlayerId.PlayerOne) ? PlayerId.PlayerTwo : PlayerId.PlayerOne;
                        AbstractPlayerController partner = PlayerManager.GetPlayer(partnerId);
                        if (partner != null && partner.stats != null && partner.stats.PartnerCanSteal)
                        {
                            partner.stats.OnPartnerStealHealth();
                        }
                    }
                    MethodInfo onRevive = typeof(AbstractPlayerController).GetMethod("OnRevive", AllFlags);
                    if (onRevive != null)
                        onRevive.Invoke(p, new object[] { pos });
                }
            }
            catch { }
        }

        private void ApplyRemoteKingDiceRoll(int rolledVal)
        {
            if (Level.Current == null || !Level.IsDicePalaceMain)
                return;

            try
            {
                DicePalaceMainLevel diceLvl = Level.Current as DicePalaceMainLevel;
                if (diceLvl == null) return;

                FieldInfo gmField = typeof(DicePalaceMainLevel).GetField("gameManager", AllFlags);
                if (gmField == null) return;

                DicePalaceMainLevelGameManager gm = gmField.GetValue(diceLvl) as DicePalaceMainLevelGameManager;
                if (gm == null) return;

                FieldInfo diceField = typeof(DicePalaceMainLevelGameManager).GetField("dice", AllFlags);
                if (diceField == null) return;

                DicePalaceMainLevelDice dice = diceField.GetValue(gm) as DicePalaceMainLevelDice;
                if (dice == null) return;

                _lastSyncedDiceInstanceId = dice.GetInstanceID();
                dice.roll = (DicePalaceMainLevelDice.Roll)Mathf.Clamp(rolledVal, 0, 2);
                dice.waitingToRoll = false;
            }
            catch { }
        }

        private void ApplyRemoteCoinCollected(int coinGlobalIdHash)
        {
            if (Level.Current == null)
                return;

            try
            {
                _syncedCoinHashes.Add(coinGlobalIdHash);
                if (_cachedLevelCoins == null)
                {
                    _cachedLevelCoins = UnityEngine.Object.FindObjectsOfType<LevelCoin>() ?? new LevelCoin[0];
                }
                LevelCoin[] coins = _cachedLevelCoins;
                if (coins.Length == 0) return;

                FieldInfo collectedField = typeof(LevelCoin).GetField("_collected", AllFlags);
                MethodInfo collectMethod = typeof(LevelCoin).GetMethod("Collect", AllFlags);
                if (collectedField == null || collectMethod == null) return;

                for (int i = 0; i < coins.Length; i++)
                {
                    LevelCoin coin = coins[i];
                    if (coin == null) continue;
                    if (GetStableStringHash(coin.GlobalID) == coinGlobalIdHash)
                    {
                        bool already = (bool)collectedField.GetValue(coin);
                        if (!already)
                        {
                            collectMethod.Invoke(coin, new object[] { GetRemotePlayerId() });
                        }
                        break;
                    }
                }
            }
            catch { }
        }

        private void HandleSceneSync(BinaryReader br)
        {
            string sceneName = br.ReadString();
            int levelId = br.ReadInt32();
            int diffMode = br.ReadInt32();
            int rngSeed = br.ReadInt32();
            int loadSeq = 0;
            if (br.BaseStream.Position + 4 <= br.BaseStream.Length)
            {
                loadSeq = br.ReadInt32();
            }

            if (IsDlcSceneOrLevel(sceneName, levelId) && !BothPlayersHaveDlc)
            {
                _lastDlcWarning = "BLOQUEADO: O Host tentou carregar uma fase da DLC (" + sceneName + "), mas voce nao possui a DLC! Carregamento bloqueado para evitar tela infinita.";
                CupheadCoopBootstrapper.Log(_lastDlcWarning);
                return;
            }

            _currentRngSeed = NormalizeRngSeed(rngSeed);

            if (_transport.Role == CoopRole.Client && !string.IsNullOrEmpty(sceneName))
            {
                if (sceneName == "scene_slot_select" || sceneName == "scene_title" || sceneName == "scene_start")
                    return;

                string activeScene = SceneManager.GetActiveScene().name;
                bool isNewLoad = (activeScene != sceneName)
                    || ((loadSeq != 0) ? (loadSeq != _lastReceivedSceneLoadSeq) : (sceneName != _lastSyncedScene));
                if (isNewLoad)
                {
                    _lastReceivedSceneLoadSeq = loadSeq;
                    if (loadSeq > 0)
                    {
                        _sceneLoadSequence = loadSeq;
                        if (_waitingAtLevelReadyGate)
                            _levelReadyGateSeq = loadSeq;
                    }
                    _lastSyncedScene = sceneName;
                    _remoteReadyForLevelId = -1;
                    _remoteReadyForSeq = -1;
                    _levelReadyGoSentForCurrentSeq = false;

                    // If the Client itself requested this exact scene transition recently, don't reload it a second time!
                    if (activeScene == sceneName && _lastClientRequestedScene == sceneName && (Time.unscaledTime - _lastClientRequestTime) < 12.0f)
                    {
                        _lastClientRequestedScene = string.Empty;
                        SynchronizeBossPropertiesRng(_currentRngSeed);
                        CupheadCoopBootstrapper.Log("Client adopted Host RNG seed for Client-requested scene: " + sceneName + " (seq=" + _sceneLoadSequence + ")");
                        return;
                    }

                    if (Map.Current != null)
                    {
                        SyncMapReturnPositionsFromActivePlayers();
                    }

                    _wasSceneLoaderLoading = true;
                    _ignoreClientSceneRequestUntilTime = Time.unscaledTime + 3.5f;
                    _applyingRemoteSceneLoad = true;
                    try
                    {
                        Level.SetCurrentMode((Level.Mode)diffMode);
                        SceneLoader.SetCurrentLevel((Levels)levelId);
                        if (activeScene == sceneName && Level.Current != null)
                        {
                            SceneLoader.ReloadLevel();
                        }
                        else
                        {
                            SceneLoader.LoadScene(
                                sceneName,
                                SceneLoader.Transition.Iris,
                                SceneLoader.Transition.Iris,
                                SceneLoader.Icon.Hourglass,
                                null);
                        }
                        CupheadCoopBootstrapper.Log("Client syncing to Host scene: " + sceneName + " (seq=" + loadSeq + ", seed=" + rngSeed + ")");
                    }
                    finally
                    {
                        _applyingRemoteSceneLoad = false;
                    }
                }
            }
        }

        private void HandleAchievementSync(BinaryReader br)
        {
            AchievementSyncKind kind = (AchievementSyncKind)br.ReadByte();
            string id = br.ReadString();
            int intVal = br.ReadInt32();
            float floatVal = br.ReadSingle();

            EnsureOnlineWrapper();
            if (_onlineWrapper != null)
            {
                _onlineWrapper.ApplyRemoteAchievementPacket(kind, id, intVal, floatVal);
            }
        }

        private void HandleSaveProgressSync(BinaryReader br)
        {
            int levelId = br.ReadInt32();
            bool completed = br.ReadBoolean();
            int grade = br.ReadInt32();
            int difficultyBeaten = br.ReadInt32();
            float bestTime = br.ReadSingle();
            bool chaliceP1 = br.ReadBoolean();
            bool chaliceP2 = br.ReadBoolean();
            bool curseP1 = br.ReadBoolean();
            bool curseP2 = br.ReadBoolean();
            bool hardModeBase = br.ReadBoolean();
            bool hardModeDlc = br.ReadBoolean();
            int coinsP1 = br.ReadInt32();
            int coinsP2 = br.ReadInt32();

            if (!PlayerData.Initialized || PlayerData.Data == null)
                return;

            PlayerData.PlayerLevelDataObject lvlObj = PlayerData.Data.GetLevelData((Levels)levelId);
            if (lvlObj != null)
            {
                lvlObj.played = true;
                if (completed) lvlObj.completed = true;
                if (grade > (int)lvlObj.grade) lvlObj.grade = (LevelScoringData.Grade)grade;
                if (difficultyBeaten > (int)lvlObj.difficultyBeaten) lvlObj.difficultyBeaten = (Level.Mode)difficultyBeaten;
                if (bestTime < lvlObj.bestTime || lvlObj.bestTime <= 0f) lvlObj.bestTime = bestTime;
                if (chaliceP1 || chaliceP2)
                {
                    lvlObj.completedAsChaliceP1 = true;
                    lvlObj.completedAsChaliceP2 = true;
                }
                if (curseP1 || curseP2)
                {
                    lvlObj.curseCharmP1 = true;
                    lvlObj.curseCharmP2 = true;
                }
            }

            if (hardModeBase) PlayerData.Data.IsHardModeAvailable = true;
            if (hardModeDlc) PlayerData.Data.IsHardModeAvailableDLC = true;

            int authoritativeCoins = Math.Max(0, coinsP1);
            SetPlayerCurrencyExact(PlayerId.PlayerOne, authoritativeCoins);
            SetPlayerCurrencyExact(PlayerId.PlayerTwo, authoritativeCoins);

            PlayerData.SaveCurrentFile();
            if (_onlineWrapper != null)
            {
                _onlineWrapper.AuditCoopPostWinAchievements();
            }

            CupheadCoopBootstrapper.Log("Synced Save Progress & Achievements for level " + (Levels)levelId);
        }
    }
}
