using System;
using System.IO;
using System.Text;

namespace CupheadCoop
{
    public enum CoopRole : byte
    {
        None = 0,
        Host = 1,
        Client = 2
    }

    public enum PacketType : byte
    {
        Handshake = 1,
        Ping = 2,
        Pong = 3,
        PlayerState = 4,
        WeaponAction = 5,
        LevelEvent = 6,
        SceneSync = 7,
        AchievementSync = 8,
        SaveProgressSync = 9,
        LoadoutSync = 10,
        InventorySync = 11,
        HandshakeReject = 12,
        SceneRequest = 13,
        WorldSaveMirrorChunk = 14,
        MapLevelSelectSync = 15,
        DialogueSync = 16,
        EquipMenuSync = 17,
        ShopStateSync = 18,
        MausoleumGhostSync = 19,
        EnemySync = 20,
        BossEntitySync = 21,
        EntityDamageSync = 22,
        FullResyncRequest = 23,
        ShopPurchase = 24,
        MapDialogueSync = 25,
        BossPatternSync = 26,
        UdpAck = 250
    }

    public enum MapDialogueSyncAction : byte
    {
        MapStart = 1,
        Advance = 2,
        ChoiceCursor = 3,
        End = 4,
        BarbershopStop = 5,
        NotificationDismiss = 6
    }

    public enum BossPatternKind : byte
    {
        Baroness = 1,
        Clown = 2
    }

    public enum BaronessPatternSubOp : byte
    {
        JellybeanSpawn = 1,
        BaronessShotgun = 2,
        PeppermintTrigger = 3,
        HeadToss = 4,
        HeadRedirect = 5,
        CastlePhaseGate = 6,
        MiniBossDying = 7,
        WaffleSync = 8,
        CandyCornSync = 9,
        GumballSync = 10,
        CupcakeSync = 11,
        JawbreakerSync = 12
    }

    public enum ClownPatternSubOp : byte
    {
        CoasterSpawn = 1,
        CoasterLeft = 2,
        BumperPose = 3,
        DuckSpawn = 4,
        DuckBombDrop = 5,
        StartHelium = 6,
        DogSpawn = 7,
        HorsePose = 8,
        HorseshoeSpawn = 9,
        StartSwing = 10,
        PenguinShot = 11
    }

    public enum HandshakeStage : byte
    {
        Hello = 0,
        Welcome = 1,
        Ready = 2
    }

    public enum SceneRequestKind : byte
    {
        LoadScene = 1,
        LoadLevel = 2,
        ReloadLevel = 3,
        LoadLastMap = 4
    }

    public enum WeaponActionType : byte
    {
        BasicStart = 1,
        BasicEnd = 2,
        ExStart = 3,
        SuperStart = 4,
        SwitchWeapon = 5
    }

    public enum LevelEventType : byte
    {
        PlayerDeath = 1,
        PlayerRevive = 2,
        BossDamage = 3,
        BossPhaseChange = 4,
        LevelWin = 5,
        LevelLose = 6,
        PlayerJoined = 7,
        PlayerStealHealthRevive = 8,
        LevelReload = 9,
        KingDiceRoll = 10,
        KingDiceBoardSync = 11,
        CoinCollected = 12,
        DjimmiActivated = 13,
        LevelReady = 14,
        PauseSync = 15,
        MausoleumGhostParried = 16,
        SpawnerTriggerSync = 17,
        BaronessMiniBossSync = 18,
        VeggiesStateSync = 19
    }

    public enum AchievementSyncKind : byte
    {
        UnlockAchievement = 1,
        SetStatInt = 2,
        SetStatFloat = 3,
        IncrementStatInt = 4,
        SyncStats = 5
    }

    [Flags]
    public enum PlayerStateFlags : ushort
    {
        None = 0,
        Grounded = 1 << 0,
        Ducking = 1 << 1,
        Dashing = 1 << 2,
        Parrying = 1 << 3,
        Locked = 1 << 4,
        Shooting = 1 << 5,
        UsingSuperOrEx = 1 << 6,
        IsDead = 1 << 7,
        IsChalice = 1 << 8,
        PlaneShrunk = 1 << 9,
        MapScene = 1 << 10,
        PlaneScene = 1 << 11,
        MapStationary = 1 << 12,
        MapSecretPath = 1 << 13
    }

    public struct BossPatternSyncPacket
    {
        public byte BossKind;
        public byte SubOp;
        public byte Flags;
        public byte ExtraByte;
        public int Int0;
        public int Int1;
        public float Float0;
        public float Float1;
        public float Float2;
        public float Float3;
        public float Float4;
        public byte FieldMask;

        public static bool TryDeserializeFromBytes(byte[] data, int length, out BossPatternSyncPacket pkt)
        {
            pkt = new BossPatternSyncPacket();
            if (data == null || length < 6 || data[0] != (byte)PacketType.BossPatternSync)
                return false;

            pkt.BossKind = data[1];
            pkt.SubOp = data[2];
            pkt.Flags = data[3];
            pkt.ExtraByte = data[4];
            byte mask = data[5];
            pkt.FieldMask = mask;

            int pos = 6;
            if ((mask & 1) != 0)
            {
                if (pos + 4 > length) return false;
                pkt.Int0 = BitConverter.ToInt32(data, pos);
                pos += 4;
            }
            if ((mask & 2) != 0)
            {
                if (pos + 4 > length) return false;
                pkt.Int1 = BitConverter.ToInt32(data, pos);
                pos += 4;
            }
            int floatCount = (mask >> 2) & 0x7;
            if (floatCount > 5 || pos + floatCount * 4 > length)
                return false;
            if (floatCount >= 1) { pkt.Float0 = BitConverter.ToSingle(data, pos); pos += 4; }
            if (floatCount >= 2) { pkt.Float1 = BitConverter.ToSingle(data, pos); pos += 4; }
            if (floatCount >= 3) { pkt.Float2 = BitConverter.ToSingle(data, pos); pos += 4; }
            if (floatCount >= 4) { pkt.Float3 = BitConverter.ToSingle(data, pos); pos += 4; }
            if (floatCount >= 5) { pkt.Float4 = BitConverter.ToSingle(data, pos); pos += 4; }
            return true;
        }
    }

    public struct MausoleumGhostEntry
    {
        public int GhostId;
        public byte GhostType;
        public float PosX;
        public float PosY;
        public float AngleZ;
        public float Speed;
    }

    public struct EnemySyncEntry
    {
        public int EnemyKey;
        public int TypeHash;
        public float PosX;
        public float PosY;
        public float Health;
        public sbyte ScaleX;
        public byte StateFlags;
    }

    public struct BossEntitySyncEntry
    {
        public int EntityKey;
        public int TypeHash;
        public float PosX;
        public float PosY;
        public float ScaleX;
        public float SubHp;
        public int AnimStateHash;
        public byte StateByte;
        public byte Flags;
    }

    public struct EntityDamageEntry
    {
        public int TypeHash;
        public byte InstanceOrder;
        public byte DamageSourceByte;
        public float Damage;
        public float PosX;
        public float PosY;
    }

    public struct PlayerStatePacket
    {
        public uint Tick;
        public byte PlayerIdByte;
        public float PosX;
        public float PosY;
        public float VelX;
        public float VelY;
        public sbyte LookX;
        public sbyte LookY;
        public sbyte MoveX;
        public sbyte MoveY;
        public PlayerStateFlags Flags;
        public byte Health;
        public byte HealthMax;
        public float SuperMeter;
        public int CurrentWeaponId;

        public const int WireSize = 38;

        [ThreadStatic]
        private static MemoryStream _sharedStream;
        [ThreadStatic]
        private static BinaryWriter _sharedWriter;

        public int SerializeInto(byte[] dst)
        {
            if (dst == null || dst.Length < WireSize)
                return 0;

            if (_sharedStream == null || _sharedWriter == null)
            {
                _sharedStream = new MemoryStream(48);
                _sharedWriter = new BinaryWriter(_sharedStream);
            }
            _sharedStream.Position = 0;
            _sharedWriter.Write((byte)PacketType.PlayerState);
            _sharedWriter.Write(Tick);
            _sharedWriter.Write(PlayerIdByte);
            _sharedWriter.Write(PosX);
            _sharedWriter.Write(PosY);
            _sharedWriter.Write(VelX);
            _sharedWriter.Write(VelY);
            _sharedWriter.Write(LookX);
            _sharedWriter.Write(LookY);
            _sharedWriter.Write(MoveX);
            _sharedWriter.Write(MoveY);
            _sharedWriter.Write((ushort)Flags);
            _sharedWriter.Write(Health);
            _sharedWriter.Write(HealthMax);
            _sharedWriter.Write(SuperMeter);
            _sharedWriter.Write(CurrentWeaponId);

            int len = (int)_sharedStream.Position;
            Buffer.BlockCopy(_sharedStream.GetBuffer(), 0, dst, 0, len);
            return len;
        }

        public byte[] Serialize()
        {
            byte[] result = new byte[WireSize];
            SerializeInto(result);
            return result;
        }

        public static PlayerStatePacket DeserializeFromBytes(byte[] data)
        {
            if (data == null || data.Length < WireSize)
                return new PlayerStatePacket();

            PlayerStatePacket pkt = new PlayerStatePacket();
            pkt.Tick = BitConverter.ToUInt32(data, 1);
            pkt.PlayerIdByte = data[5];
            pkt.PosX = BitConverter.ToSingle(data, 6);
            pkt.PosY = BitConverter.ToSingle(data, 10);
            pkt.VelX = BitConverter.ToSingle(data, 14);
            pkt.VelY = BitConverter.ToSingle(data, 18);
            pkt.LookX = (sbyte)data[22];
            pkt.LookY = (sbyte)data[23];
            pkt.MoveX = (sbyte)data[24];
            pkt.MoveY = (sbyte)data[25];
            pkt.Flags = (PlayerStateFlags)BitConverter.ToUInt16(data, 26);
            pkt.Health = data[28];
            pkt.HealthMax = data[29];
            pkt.SuperMeter = BitConverter.ToSingle(data, 30);
            pkt.CurrentWeaponId = BitConverter.ToInt32(data, 34);
            return pkt;
        }

        public static PlayerStatePacket Deserialize(BinaryReader br)
        {
            PlayerStatePacket pkt = new PlayerStatePacket();
            pkt.Tick = br.ReadUInt32();
            pkt.PlayerIdByte = br.ReadByte();
            pkt.PosX = br.ReadSingle();
            pkt.PosY = br.ReadSingle();
            pkt.VelX = br.ReadSingle();
            pkt.VelY = br.ReadSingle();
            pkt.LookX = br.ReadSByte();
            pkt.LookY = br.ReadSByte();
            pkt.MoveX = br.ReadSByte();
            pkt.MoveY = br.ReadSByte();
            pkt.Flags = (PlayerStateFlags)br.ReadUInt16();
            pkt.Health = br.ReadByte();
            pkt.HealthMax = br.ReadByte();
            pkt.SuperMeter = br.ReadSingle();
            pkt.CurrentWeaponId = br.ReadInt32();
            return pkt;
        }
    }

    public static class CoopProtocol
    {
        public const uint ProtocolVersion = 4;
        public const string ModVersion = "2.0.0";
        public const byte LevelReadyGoFlag = 0x80;

        public static byte[] BuildHandshake(
            uint epoch,
            int rngSeed,
            int primaryWeapon,
            int secondaryWeapon,
            int superId,
            int charmId,
            bool hasDlc = true,
            HandshakeStage stage = HandshakeStage.Hello,
            string modVersion = ModVersion)
        {
            using (MemoryStream ms = new MemoryStream(48))
            using (BinaryWriter bw = new BinaryWriter(ms, Encoding.UTF8))
            {
                bw.Write((byte)PacketType.Handshake);
                bw.Write(ProtocolVersion);
                bw.Write(epoch);
                bw.Write(rngSeed);
                bw.Write(primaryWeapon);
                bw.Write(secondaryWeapon);
                bw.Write(superId);
                bw.Write(charmId);
                bw.Write(hasDlc);
                bw.Write((byte)stage);
                bw.Write(modVersion ?? ModVersion);
                return ms.ToArray();
            }
        }

        public static byte[] BuildHandshakeReject(uint localProto, string localModVersion, string reason)
        {
            using (MemoryStream ms = new MemoryStream(96))
            using (BinaryWriter bw = new BinaryWriter(ms, Encoding.UTF8))
            {
                bw.Write((byte)PacketType.HandshakeReject);
                bw.Write(localProto);
                bw.Write(localModVersion ?? ModVersion);
                bw.Write(reason ?? "Incompatible mod version.");
                return ms.ToArray();
            }
        }

        public static byte[] BuildSceneRequest(SceneRequestKind kind, string sceneName, int levelId, int difficultyMode)
        {
            using (MemoryStream ms = new MemoryStream(64))
            using (BinaryWriter bw = new BinaryWriter(ms, Encoding.UTF8))
            {
                bw.Write((byte)PacketType.SceneRequest);
                bw.Write((byte)kind);
                bw.Write(sceneName ?? string.Empty);
                bw.Write(levelId);
                bw.Write(difficultyMode);
                return ms.ToArray();
            }
        }

        public static byte[] BuildMapLevelSelectSync(byte uiKind, bool isOpen, string levelName, int difficultyMode, int cursorIndex)
        {
            using (MemoryStream ms = new MemoryStream(64))
            using (BinaryWriter bw = new BinaryWriter(ms, Encoding.UTF8))
            {
                bw.Write((byte)PacketType.MapLevelSelectSync);
                bw.Write(uiKind);
                bw.Write(isOpen);
                bw.Write(levelName ?? string.Empty);
                bw.Write(difficultyMode);
                bw.Write(cursorIndex);
                return ms.ToArray();
            }
        }

        public static byte[] BuildWorldSaveMirrorChunk(ushort mirrorId, byte slotIndex, ushort chunkIndex, ushort totalChunks, byte[] chunkData, int offset, int count)
        {
            using (MemoryStream ms = new MemoryStream(count + 16))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.WorldSaveMirrorChunk);
                bw.Write(mirrorId);
                bw.Write(slotIndex);
                bw.Write(chunkIndex);
                bw.Write(totalChunks);
                bw.Write((ushort)count);
                bw.Write(chunkData, offset, count);
                return ms.ToArray();
            }
        }

        public static byte[] BuildPingPong(PacketType type, long timestampTicks)
        {
            using (MemoryStream ms = new MemoryStream(12))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)type);
                bw.Write(timestampTicks);
                return ms.ToArray();
            }
        }

        public static byte[] BuildWeaponAction(byte playerId, WeaponActionType action, int weaponId, float aimX, float aimY)
        {
            using (MemoryStream ms = new MemoryStream(20))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.WeaponAction);
                bw.Write(playerId);
                bw.Write((byte)action);
                bw.Write(weaponId);
                bw.Write(aimX);
                bw.Write(aimY);
                return ms.ToArray();
            }
        }

        public static byte[] BuildLevelEvent(LevelEventType evtType, byte playerId, float valueA, float valueB, int intVal)
        {
            using (MemoryStream ms = new MemoryStream(20))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.LevelEvent);
                bw.Write((byte)evtType);
                bw.Write(playerId);
                bw.Write(valueA);
                bw.Write(valueB);
                bw.Write(intVal);
                return ms.ToArray();
            }
        }

        public static byte[] BuildSceneSync(string sceneName, int levelId, int difficultyMode, int rngSeed, int loadSequence = 0)
        {
            using (MemoryStream ms = new MemoryStream(68))
            using (BinaryWriter bw = new BinaryWriter(ms, Encoding.UTF8))
            {
                bw.Write((byte)PacketType.SceneSync);
                bw.Write(sceneName ?? string.Empty);
                bw.Write(levelId);
                bw.Write(difficultyMode);
                bw.Write(rngSeed);
                bw.Write(loadSequence);
                return ms.ToArray();
            }
        }

        public static byte[] BuildLoadoutSync(byte playerId, int primaryWeapon, int secondaryWeapon, int superId, int charmId)
        {
            using (MemoryStream ms = new MemoryStream(24))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.LoadoutSync);
                bw.Write(playerId);
                bw.Write(primaryWeapon);
                bw.Write(secondaryWeapon);
                bw.Write(superId);
                bw.Write(charmId);
                return ms.ToArray();
            }
        }

        public static byte[] BuildInventorySync(int[] weapons, int[] supers, int[] charms, int coinsP1, int coinsP2)
        {
            using (MemoryStream ms = new MemoryStream(128))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.InventorySync);
                bw.Write(coinsP1);
                bw.Write(coinsP2);

                int wLen = weapons != null ? weapons.Length : 0;
                bw.Write((ushort)wLen);
                for (int i = 0; i < wLen; i++) bw.Write(weapons[i]);

                int sLen = supers != null ? supers.Length : 0;
                bw.Write((ushort)sLen);
                for (int i = 0; i < sLen; i++) bw.Write(supers[i]);

                int cLen = charms != null ? charms.Length : 0;
                bw.Write((ushort)cLen);
                for (int i = 0; i < cLen; i++) bw.Write(charms[i]);

                return ms.ToArray();
            }
        }

        public static byte[] BuildInventorySync(
            int[] p1Weapons,
            int[] p1Supers,
            int[] p1Charms,
            int[] p2Weapons,
            int[] p2Supers,
            int[] p2Charms,
            int coinsP1,
            int coinsP2)
        {
            using (MemoryStream ms = new MemoryStream(256))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.InventorySync);
                bw.Write(coinsP1);
                bw.Write(coinsP2);

                int p1wLen = p1Weapons != null ? p1Weapons.Length : 0;
                bw.Write((ushort)p1wLen);
                for (int i = 0; i < p1wLen; i++) bw.Write(p1Weapons[i]);

                int p1sLen = p1Supers != null ? p1Supers.Length : 0;
                bw.Write((ushort)p1sLen);
                for (int i = 0; i < p1sLen; i++) bw.Write(p1Supers[i]);

                int p1cLen = p1Charms != null ? p1Charms.Length : 0;
                bw.Write((ushort)p1cLen);
                for (int i = 0; i < p1cLen; i++) bw.Write(p1Charms[i]);

                // Trailing flag + separate P2 inventory lists (v1.3.6 independent P1/P2 wallets & items)
                bw.Write((byte)1);

                int p2wLen = p2Weapons != null ? p2Weapons.Length : 0;
                bw.Write((ushort)p2wLen);
                for (int i = 0; i < p2wLen; i++) bw.Write(p2Weapons[i]);

                int p2sLen = p2Supers != null ? p2Supers.Length : 0;
                bw.Write((ushort)p2sLen);
                for (int i = 0; i < p2sLen; i++) bw.Write(p2Supers[i]);

                int p2cLen = p2Charms != null ? p2Charms.Length : 0;
                bw.Write((ushort)p2cLen);
                for (int i = 0; i < p2cLen; i++) bw.Write(p2Charms[i]);

                return ms.ToArray();
            }
        }

        public static byte[] BuildAchievementSync(AchievementSyncKind kind, string id, int intValue, float floatValue)
        {
            using (MemoryStream ms = new MemoryStream(64))
            using (BinaryWriter bw = new BinaryWriter(ms, Encoding.UTF8))
            {
                bw.Write((byte)PacketType.AchievementSync);
                bw.Write((byte)kind);
                bw.Write(id ?? string.Empty);
                bw.Write(intValue);
                bw.Write(floatValue);
                return ms.ToArray();
            }
        }

        public static byte[] BuildSaveProgressSync(
            int levelId,
            bool completed,
            int grade,
            int difficultyBeaten,
            float bestTime,
            bool chaliceP1,
            bool chaliceP2,
            bool curseP1,
            bool curseP2,
            bool hardModeBase,
            bool hardModeDlc,
            int coinsP1,
            int coinsP2)
        {
            using (MemoryStream ms = new MemoryStream(48))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.SaveProgressSync);
                bw.Write(levelId);
                bw.Write(completed);
                bw.Write(grade);
                bw.Write(difficultyBeaten);
                bw.Write(bestTime);
                bw.Write(chaliceP1);
                bw.Write(chaliceP2);
                bw.Write(curseP1);
                bw.Write(curseP2);
                bw.Write(hardModeBase);
                bw.Write(hardModeDlc);
                bw.Write(coinsP1);
                bw.Write(coinsP2);
                return ms.ToArray();
            }
        }

        public static byte[] BuildDialogueSync(byte action, int dialogueId, float pointX, float p1TargetX, float p2TargetX)
        {
            using (MemoryStream ms = new MemoryStream(28))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.DialogueSync);
                bw.Write(action);
                bw.Write(dialogueId);
                bw.Write(pointX);
                bw.Write(p1TargetX);
                bw.Write(p2TargetX);
                return ms.ToArray();
            }
        }

        public static byte[] BuildEquipMenuSync(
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
            using (MemoryStream ms = new MemoryStream(40))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.EquipMenuSync);
                bw.Write(isOpen);
                bw.Write(playerId);
                bw.Write(side);
                bw.Write(backMode);
                bw.Write(slot);
                bw.Write(frontIndex);
                bw.Write(backIndex);
                bw.Write(readyAndWaiting);
                bw.Write(primaryWep);
                bw.Write(secondaryWep);
                bw.Write(superId);
                bw.Write(charmId);
                return ms.ToArray();
            }
        }

        public static byte[] BuildShopStateSync(byte playerId, byte shopState, int itemIndex, bool exitingShop)
        {
            using (MemoryStream ms = new MemoryStream(16))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.ShopStateSync);
                bw.Write(playerId);
                bw.Write(shopState);
                bw.Write(itemIndex);
                bw.Write(exitingShop);
                return ms.ToArray();
            }
        }

        public static byte[] BuildMausoleumGhostSync(MausoleumGhostEntry[] entries, int count)
        {
            int safeCount = (entries != null) ? Math.Min(count, entries.Length) : 0;
            using (MemoryStream ms = new MemoryStream(8 + safeCount * 21))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.MausoleumGhostSync);
                bw.Write((ushort)safeCount);
                for (int i = 0; i < safeCount; i++)
                {
                    bw.Write(entries[i].GhostId);
                    bw.Write(entries[i].GhostType);
                    bw.Write(entries[i].PosX);
                    bw.Write(entries[i].PosY);
                    bw.Write(entries[i].AngleZ);
                    bw.Write(entries[i].Speed);
                }
                return ms.ToArray();
            }
        }

        public static byte[] BuildEnemySync(bool isHostSnapshot, EnemySyncEntry[] entries, int count, uint tick = 0)
        {
            int safeCount = (entries != null) ? Math.Min(count, entries.Length) : 0;
            using (MemoryStream ms = new MemoryStream(12 + safeCount * 22))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.EnemySync);
                bw.Write(tick);
                bw.Write(isHostSnapshot);
                bw.Write((ushort)safeCount);
                for (int i = 0; i < safeCount; i++)
                {
                    bw.Write(entries[i].EnemyKey);
                    bw.Write(entries[i].TypeHash);
                    bw.Write(entries[i].PosX);
                    bw.Write(entries[i].PosY);
                    bw.Write(entries[i].Health);
                    bw.Write(entries[i].ScaleX);
                    bw.Write(entries[i].StateFlags);
                }
                return ms.ToArray();
            }
        }

        public static byte[] BuildBossEntitySync(uint tick, BossEntitySyncEntry[] entries, int count)
        {
            int safeCount = (entries != null) ? Math.Min(count, entries.Length) : 0;
            using (MemoryStream ms = new MemoryStream(10 + safeCount * 30))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.BossEntitySync);
                bw.Write(tick);
                bw.Write((ushort)safeCount);
                for (int i = 0; i < safeCount; i++)
                {
                    bw.Write(entries[i].EntityKey);
                    bw.Write(entries[i].TypeHash);
                    bw.Write(entries[i].PosX);
                    bw.Write(entries[i].PosY);
                    bw.Write(entries[i].ScaleX);
                    bw.Write(entries[i].SubHp);
                    bw.Write(entries[i].AnimStateHash);
                    bw.Write(entries[i].StateByte);
                    bw.Write(entries[i].Flags);
                }
                return ms.ToArray();
            }
        }

        public static byte[] BuildEntityDamageSync(byte attackerPlayerId, EntityDamageEntry[] entries, int count)
        {
            int safeCount = (entries != null) ? Math.Min(count, entries.Length) : 0;
            using (MemoryStream ms = new MemoryStream(8 + safeCount * 18))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.EntityDamageSync);
                bw.Write(attackerPlayerId);
                bw.Write((ushort)safeCount);
                for (int i = 0; i < safeCount; i++)
                {
                    bw.Write(entries[i].TypeHash);
                    bw.Write(entries[i].InstanceOrder);
                    bw.Write(entries[i].DamageSourceByte);
                    bw.Write(entries[i].Damage);
                    bw.Write(entries[i].PosX);
                    bw.Write(entries[i].PosY);
                }
                return ms.ToArray();
            }
        }

        public static byte[] BuildFullResyncRequest(byte requesterPlayerId, int activeLevelId)
        {
            using (MemoryStream ms = new MemoryStream(8))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.FullResyncRequest);
                bw.Write(requesterPlayerId);
                bw.Write(activeLevelId);
                return ms.ToArray();
            }
        }

        public static byte[] BuildShopPurchase(byte playerId, byte itemType, int itemId, int remainingCoins)
        {
            using (MemoryStream ms = new MemoryStream(11))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.ShopPurchase);
                bw.Write(playerId);
                bw.Write(itemType);
                bw.Write(itemId);
                bw.Write(remainingCoins);
                return ms.ToArray();
            }
        }

        public static byte[] BuildMapDialogueSync(
            MapDialogueSyncAction action,
            int dialogueId,
            byte initiatorPlayerId,
            sbyte choiceIndex,
            float posX,
            float posY)
        {
            using (MemoryStream ms = new MemoryStream(16))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.MapDialogueSync);
                bw.Write((byte)action);
                bw.Write(dialogueId);
                bw.Write(initiatorPlayerId);
                bw.Write(choiceIndex);
                bw.Write(posX);
                bw.Write(posY);
                return ms.ToArray();
            }
        }

        public static byte[] BuildBossPatternSync(
            byte bossKind,
            byte subOp,
            byte flags = 0,
            byte extraByte = 0,
            bool hasInt0 = false,
            int int0 = 0,
            bool hasInt1 = false,
            int int1 = 0,
            int floatCount = 0,
            float f0 = 0f,
            float f1 = 0f,
            float f2 = 0f,
            float f3 = 0f,
            float f4 = 0f)
        {
            int clampedFloats = floatCount < 0 ? 0 : (floatCount > 5 ? 5 : floatCount);
            byte mask = (byte)((hasInt0 ? 1 : 0) | (hasInt1 ? 2 : 0) | ((clampedFloats & 0x7) << 2));
            int size = 6 + (hasInt0 ? 4 : 0) + (hasInt1 ? 4 : 0) + clampedFloats * 4;
            using (MemoryStream ms = new MemoryStream(size))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((byte)PacketType.BossPatternSync);
                bw.Write(bossKind);
                bw.Write(subOp);
                bw.Write(flags);
                bw.Write(extraByte);
                bw.Write(mask);
                if (hasInt0) bw.Write(int0);
                if (hasInt1) bw.Write(int1);
                if (clampedFloats >= 1) bw.Write(f0);
                if (clampedFloats >= 2) bw.Write(f1);
                if (clampedFloats >= 3) bw.Write(f2);
                if (clampedFloats >= 4) bw.Write(f3);
                if (clampedFloats >= 5) bw.Write(f4);
                return ms.ToArray();
            }
        }
    }
}
