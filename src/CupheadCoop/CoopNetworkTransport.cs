using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Steamworks;

namespace CupheadCoop
{
    public struct SteamFriendLobbyInfo
    {
        public string FriendName;
        public ulong FriendSteamId;
        public ulong LobbyId;
    }

    public class CoopNetworkTransport
    {
        private const int SteamChannelUnreliable = 0;
        private const int SteamChannelReliable = 1;
        private const int SteamChannelDamage = 2;
        public const int DamageChannelId = SteamChannelDamage;
        public const EP2PSend DamageChannelSendType = EP2PSend.k_EP2PSendReliable;
        private const int MaxPacketsPerChannelPerFrame = 64;
        private const int MaxTrackedReliableSeqs = 2048;
        private const byte UdpFlagReliable = 0x80;
        private const byte UdpFlagUnreliable = 0x00;

        private static int MaxAutoReconnectAttempts { get { return CoopConfig.AutoReconnectAttempts; } }
        private const double AutoReconnectIntervalSeconds = 3.0;
        private const double SteamTimeoutSeconds = 15.0;

        public CoopRole Role { get; private set; }
        public bool IsConnected { get; private set; }
        public bool UsingSteamP2P { get; private set; }
        public CSteamID CurrentLobbyId { get; private set; }
        public CSteamID RemoteSteamId { get; private set; }
        public IPEndPoint RemoteUdpEndPoint { get; private set; }
        public float LastRttMs { get; private set; }
        public string StatusMessage { get; set; }
        public ulong PendingInviteLobbyId { get { return _pendingLobbyJoinId; } }
        public int AutoReconnectAttemptsLeft { get { return _autoReconnectAttemptsLeft; } }
        public int TrackedReliableSeqCount { get { return _receivedReliableSeqs.Count; } }

        public event Action<byte[], int> OnPacketReceived;
        public event Action OnPeerConnected;
        public event Action OnPeerDisconnected;

        private UdpClient _udpClient;
        private uint _nextReliableSeq = 1;
        private uint _highestReceivedReliableSeq;
        private readonly HashSet<uint> _receivedReliableSeqs = new HashSet<uint>();
        private readonly Queue<uint> _receivedReliableSeqOrder = new Queue<uint>();
        private readonly Dictionary<uint, PendingReliablePacket> _pendingReliables = new Dictionary<uint, PendingReliablePacket>();

        // Reusable zero-allocation receive and per-frame snapshot coalescing buffers (v1.3.5)
        private byte[] _steamRecvBuffer = new byte[4096];
        private byte[] _udpRecvBuffer = new byte[4096];
        private byte[] _coalescedPlayerStateBuf = new byte[64];
        private int _coalescedPlayerStateLen;
        private uint _coalescedPlayerStateTick;
        private byte[] _coalescedBossSyncBuf = new byte[1024];
        private int _coalescedBossSyncLen;
        private uint _coalescedBossSyncTick;
        private byte[] _coalescedEnemySyncBuf = new byte[1024];
        private int _coalescedEnemySyncLen;
        private uint _coalescedEnemySyncTick;
        private byte[] _udpUnreliableScratch = new byte[128];

        // Cold-launch (+connect_lobby) & Save-Init Guard state
        private ulong _pendingLobbyJoinId;
        private string _pendingLobbyJoinSource = string.Empty;

        // Auto-reconnect state
        private ulong _lastJoinedLobbyId;
        private int _autoReconnectAttemptsLeft;
        private DateTime _nextAutoReconnectUtc = DateTime.MinValue;
        private bool _suppressAutoReconnect;
        private DateTime _lastPacketReceivedUtc = DateTime.UtcNow;

        // Steamworks callbacks (kept alive as fields so GC never collects them)
        private CallResult<LobbyCreated_t> _lobbyCreatedCallResult;
        private Callback<LobbyEnter_t> _lobbyEnterCallback;
        private Callback<LobbyChatUpdate_t> _lobbyChatUpdateCallback;
        private Callback<GameLobbyJoinRequested_t> _gameLobbyJoinRequestedCallback;
        private Callback<P2PSessionRequest_t> _p2pSessionRequestCallback;
        private Callback<P2PSessionConnectFail_t> _p2pConnectFailCallback;
        private bool _steamCallbacksRegistered;
        private static System.Reflection.FieldInfo _steamInstanceField;
        private static System.Reflection.FieldInfo _steamInitField;
        private static bool _steamInitializedCached;
        private static int _nextSteamInitCheckTick;

        public static bool IsSteamInitialized()
        {
            if (_steamInitializedCached)
                return true;

            int nowTick = Environment.TickCount;
            if (_nextSteamInitCheckTick != 0 && (nowTick - _nextSteamInitCheckTick) < 0)
                return false;
            _nextSteamInitCheckTick = nowTick + 250;

            try
            {
                if (_steamInstanceField == null || _steamInitField == null)
                {
                    Type smType = typeof(OnlineManager).Assembly.GetType("SteamManager");
                    if (smType != null)
                    {
                        _steamInstanceField = smType.GetField("s_instance",
                            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                        _steamInitField = smType.GetField("m_bInitialized",
                            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    }
                }
                if (_steamInstanceField != null && _steamInitField != null)
                {
                    object instance = _steamInstanceField.GetValue(null);
                    if (instance != null && (bool)_steamInitField.GetValue(instance))
                    {
                        _steamInitializedCached = true;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private class PendingReliablePacket
        {
            public uint Sequence;
            public byte[] FramedBytes;
            public DateTime LastSentUtc;
            public int Attempts;
        }

        public CoopNetworkTransport()
        {
            Role = CoopRole.None;
            StatusMessage = "Idle (Not Connected)";
        }

        public void EnsureSteamCallbacks()
        {
            if (_steamCallbacksRegistered || !IsSteamInitialized())
                return;

            try
            {
                _lobbyCreatedCallResult = CallResult<LobbyCreated_t>.Create(OnSteamLobbyCreated);
                _lobbyEnterCallback = Callback<LobbyEnter_t>.Create(OnSteamLobbyEntered);
                _lobbyChatUpdateCallback = Callback<LobbyChatUpdate_t>.Create(OnSteamLobbyChatUpdate);
                _gameLobbyJoinRequestedCallback = Callback<GameLobbyJoinRequested_t>.Create(OnSteamGameLobbyJoinRequested);
                _p2pSessionRequestCallback = Callback<P2PSessionRequest_t>.Create(OnSteamP2PSessionRequest);
                _p2pConnectFailCallback = Callback<P2PSessionConnectFail_t>.Create(OnSteamP2PConnectFail);
                SteamNetworking.AllowP2PPacketRelay(true);
                _steamCallbacksRegistered = true;
                CupheadCoopBootstrapper.Log("Steamworks P2P & Lobby callbacks registered.");
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("EnsureSteamCallbacks error: " + ex);
            }
        }

        /// <summary>
        /// Queues a Steam Lobby ID (from +connect_lobby command line or Steam Overlay invite)
        /// and waits until Steam is initialized and PlayerData.Initialized is true before joining.
        /// </summary>
        public void QueuePendingLobbyJoin(ulong lobbyIdULong, string source)
        {
            if (lobbyIdULong == 0)
                return;

            _pendingLobbyJoinId = lobbyIdULong;
            _pendingLobbyJoinSource = source ?? "Steam Invite";
            _suppressAutoReconnect = false;
            StatusMessage = "Convite recebido (" + _pendingLobbyJoinSource + ")! Aguardando saves carregarem...";
            CupheadCoopBootstrapper.Log("Queued pending lobby join: " + lobbyIdULong + " from " + _pendingLobbyJoinSource);
        }

        public void HostSteamLobby()
        {
            EnsureSteamCallbacks();
            if (!IsSteamInitialized())
            {
                StatusMessage = "Steam not initialized! Use Direct UDP or launch via Steam.";
                return;
            }

            _suppressAutoReconnect = false;
            _autoReconnectAttemptsLeft = 0;
            DisconnectInternal(false);
            Role = CoopRole.Host;
            UsingSteamP2P = true;
            StatusMessage = "Creating Steam Friend Lobby...";
            SteamAPICall_t handle = SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, 2);
            _lobbyCreatedCallResult.Set(handle, OnSteamLobbyCreated);
        }

        public void InviteSteamFriend()
        {
            if (!IsSteamInitialized() || !CurrentLobbyId.IsValid())
                return;

            SteamFriends.ActivateGameOverlayInviteDialog(CurrentLobbyId);
        }

        public void GetFriendsHostingCupheadLobbies(List<SteamFriendLobbyInfo> results)
        {
            if (results == null)
                return;
            results.Clear();

            if (!IsSteamInitialized())
                return;

            try
            {
                AppId_t localAppId = SteamUtils.GetAppID();
                int friendCount = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
                for (int i = 0; i < friendCount; i++)
                {
                    CSteamID friendId = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
                    FriendGameInfo_t gameInfo;
                    if (!SteamFriends.GetFriendGamePlayed(friendId, out gameInfo))
                        continue;
                    if (gameInfo.m_gameID.AppID() != localAppId)
                        continue;
                    if (!gameInfo.m_steamIDLobby.IsValid() || gameInfo.m_steamIDLobby.m_SteamID == 0)
                        continue;
                    if (CurrentLobbyId.IsValid() && gameInfo.m_steamIDLobby == CurrentLobbyId)
                        continue;

                    string persona = SteamFriends.GetFriendPersonaName(friendId);
                    if (string.IsNullOrEmpty(persona))
                        persona = "Steam Friend";

                    SteamFriendLobbyInfo entry;
                    entry.FriendName = persona;
                    entry.FriendSteamId = friendId.m_SteamID;
                    entry.LobbyId = gameInfo.m_steamIDLobby.m_SteamID;
                    results.Add(entry);
                }
            }
            catch { }
        }

        public void JoinSteamLobby(ulong lobbyIdULong)
        {
            if (lobbyIdULong == 0)
                return;

            if (!IsSteamInitialized() || !PlayerData.Initialized)
            {
                QueuePendingLobbyJoin(lobbyIdULong, "JoinSteamLobby");
                return;
            }

            EnsureSteamCallbacks();
            _suppressAutoReconnect = false;
            _lastJoinedLobbyId = lobbyIdULong;
            DisconnectInternal(false);
            Role = CoopRole.Client;
            UsingSteamP2P = true;
            CSteamID lobbyId = new CSteamID(lobbyIdULong);
            StatusMessage = "Joining Steam Lobby " + lobbyIdULong + "...";
            SteamMatchmaking.JoinLobby(lobbyId);
        }

        public void HostUdp(int port)
        {
            _suppressAutoReconnect = true;
            _autoReconnectAttemptsLeft = 0;
            DisconnectInternal(false);
            try
            {
                _udpClient = new UdpClient(new IPEndPoint(IPAddress.Any, port));
                _udpClient.Client.Blocking = false;
                Role = CoopRole.Host;
                UsingSteamP2P = false;
                IsConnected = false;
                StatusMessage = "Hosting UDP on port " + port + " (waiting for client)...";
                CupheadCoopBootstrapper.Log(StatusMessage);
            }
            catch (Exception ex)
            {
                StatusMessage = "UDP Host error: " + ex.Message;
                CupheadCoopBootstrapper.Log("HostUdp error: " + ex);
            }
        }

        public void JoinUdp(string hostIp, int port)
        {
            _suppressAutoReconnect = true;
            _autoReconnectAttemptsLeft = 0;
            DisconnectInternal(false);
            try
            {
                _udpClient = new UdpClient(0);
                _udpClient.Client.Blocking = false;
                RemoteUdpEndPoint = new IPEndPoint(IPAddress.Parse(hostIp.Trim()), port);
                Role = CoopRole.Client;
                UsingSteamP2P = false;
                IsConnected = true;
                _lastPacketReceivedUtc = DateTime.UtcNow;
                StatusMessage = "Connected (UDP Client -> " + RemoteUdpEndPoint + ")";
                CupheadCoopBootstrapper.Log(StatusMessage);
                if (OnPeerConnected != null)
                    OnPeerConnected();
            }
            catch (Exception ex)
            {
                StatusMessage = "UDP Join error: " + ex.Message;
                CupheadCoopBootstrapper.Log("JoinUdp error: " + ex);
            }
        }

        public void RejectIncompatiblePeer(string reason)
        {
            _suppressAutoReconnect = true;
            _autoReconnectAttemptsLeft = 0;
            DisconnectInternal(false);
            StatusMessage = reason;
            CupheadCoopBootstrapper.Log("Rejected incompatible peer: " + reason);
        }

        public void Disconnect()
        {
            _suppressAutoReconnect = true;
            _autoReconnectAttemptsLeft = 0;
            _pendingLobbyJoinId = 0;
            DisconnectInternal(true);
        }

        private void DisconnectInternal(bool updateStatusToDisconnected)
        {
            bool wasConnected = IsConnected;
            IsConnected = false;
            Role = CoopRole.None;

            if (UsingSteamP2P && IsSteamInitialized())
            {
                try
                {
                    if (RemoteSteamId.IsValid())
                        SteamNetworking.CloseP2PSessionWithUser(RemoteSteamId);
                    if (CurrentLobbyId.IsValid())
                        SteamMatchmaking.LeaveLobby(CurrentLobbyId);
                }
                catch { }
            }

            CurrentLobbyId = CSteamID.Nil;
            RemoteSteamId = CSteamID.Nil;
            RemoteUdpEndPoint = null;

            if (_udpClient != null)
            {
                try { _udpClient.Close(); } catch { }
                _udpClient = null;
            }

            _pendingReliables.Clear();
            ResetReliableSeqTracking();
            if (updateStatusToDisconnected)
                StatusMessage = "Disconnected";

            if (wasConnected && OnPeerDisconnected != null)
                OnPeerDisconnected();
        }

        private void ResetReliableSeqTracking()
        {
            _receivedReliableSeqs.Clear();
            _receivedReliableSeqOrder.Clear();
            _highestReceivedReliableSeq = 0;
        }

        public bool TrackReceivedReliableSeq(uint seq)
        {
            if (_highestReceivedReliableSeq > (uint)MaxTrackedReliableSeqs
                && seq <= _highestReceivedReliableSeq - (uint)MaxTrackedReliableSeqs)
            {
                return false;
            }

            if (!_receivedReliableSeqs.Add(seq))
                return false;

            _receivedReliableSeqOrder.Enqueue(seq);
            if (seq > _highestReceivedReliableSeq)
                _highestReceivedReliableSeq = seq;

            while (_receivedReliableSeqOrder.Count > MaxTrackedReliableSeqs)
            {
                uint oldest = _receivedReliableSeqOrder.Dequeue();
                _receivedReliableSeqs.Remove(oldest);
            }
            return true;
        }

        public void HandleUnexpectedPeerDrop(string reason)
        {
            bool wasConnected = IsConnected;
            CupheadCoopBootstrapper.Log(string.Format(
                "[NetDiag] Unexpected peer drop: reason='{0}', role={1}, wasConnected={2}, rttMs={3:F1}, pendingReliables={4}, lobby={5}",
                reason ?? "unknown",
                Role,
                wasConnected,
                LastRttMs,
                _pendingReliables.Count,
                CurrentLobbyId.m_SteamID));
            IsConnected = false;

            if (UsingSteamP2P && IsSteamInitialized() && RemoteSteamId.IsValid())
            {
                try { SteamNetworking.CloseP2PSessionWithUser(RemoteSteamId); } catch { }
            }
            RemoteSteamId = CSteamID.Nil;
            _pendingReliables.Clear();
            ResetReliableSeqTracking();

            if (Role == CoopRole.Host && UsingSteamP2P && CurrentLobbyId.IsValid())
            {
                // Host keeps the lobby open so the Client can auto-reconnect seamlessly
                StatusMessage = "Parceiro caiu (" + reason + "). Sala aberta aguardando reconexao...";
                CupheadCoopBootstrapper.Log(StatusMessage);
                if (wasConnected && OnPeerDisconnected != null)
                    OnPeerDisconnected();
                return;
            }

            int maxAttempts = MaxAutoReconnectAttempts;
            if (Role == CoopRole.Client && UsingSteamP2P && _lastJoinedLobbyId != 0 && !_suppressAutoReconnect && maxAttempts > 0)
            {
                _autoReconnectAttemptsLeft = maxAttempts;
                _nextAutoReconnectUtc = DateTime.UtcNow.AddSeconds(AutoReconnectIntervalSeconds);
                StatusMessage = "Conexao oscilou (" + reason + "). Reconectando sozinho (" + _autoReconnectAttemptsLeft + "x)...";
                CupheadCoopBootstrapper.Log(StatusMessage);
                if (wasConnected && OnPeerDisconnected != null)
                    OnPeerDisconnected();
                return;
            }

            if (wasConnected && OnPeerDisconnected != null)
                OnPeerDisconnected();
        }

        public void TriggerSimulatedDropForTest()
        {
            _suppressAutoReconnect = false;
            _lastJoinedLobbyId = 123456789UL;
            UsingSteamP2P = true;
            Role = CoopRole.Client;
            IsConnected = true;
            HandleUnexpectedPeerDrop("SimulatedDrop");
        }

        public void Send(byte[] payload, bool reliable)
        {
            if (payload == null || payload.Length == 0)
                return;
            SendInternal(payload, payload.Length, reliable, false);
        }

        public void Send(byte[] payload, int length, bool reliable)
        {
            if (payload == null || length <= 0 || length > payload.Length)
                return;
            SendInternal(payload, length, reliable, false);
        }

        public void SendBufferedDamage(byte[] payload)
        {
            if (payload == null || payload.Length == 0)
                return;
            SendInternal(payload, payload.Length, true, true);
        }

        private void SendInternal(byte[] payload, int length, bool reliable, bool bufferedDamageChannel)
        {
            if (payload == null || length <= 0 || length > payload.Length || Role == CoopRole.None)
                return;

            if (UsingSteamP2P)
            {
                if (!IsSteamInitialized() || !RemoteSteamId.IsValid())
                    return;

                EP2PSend sendType;
                int channel;
                if (bufferedDamageChannel)
                {
                    sendType = DamageChannelSendType;
                    channel = SteamChannelDamage;
                }
                else if (reliable)
                {
                    sendType = EP2PSend.k_EP2PSendReliable;
                    channel = SteamChannelReliable;
                }
                else
                {
                    sendType = EP2PSend.k_EP2PSendUnreliableNoDelay;
                    channel = SteamChannelUnreliable;
                }
                SteamNetworking.SendP2PPacket(RemoteSteamId, payload, (uint)length, sendType, channel);
                return;
            }

            if (_udpClient == null || RemoteUdpEndPoint == null)
                return;

            try
            {
                if (reliable)
                {
                    uint seq = _nextReliableSeq++;
                    byte[] framed = new byte[length + 5];
                    framed[0] = UdpFlagReliable;
                    framed[1] = (byte)(seq & 0xFF);
                    framed[2] = (byte)((seq >> 8) & 0xFF);
                    framed[3] = (byte)((seq >> 16) & 0xFF);
                    framed[4] = (byte)((seq >> 24) & 0xFF);
                    Buffer.BlockCopy(payload, 0, framed, 5, length);

                    _pendingReliables[seq] = new PendingReliablePacket
                    {
                        Sequence = seq,
                        FramedBytes = framed,
                        LastSentUtc = DateTime.UtcNow,
                        Attempts = 1
                    };
                    _udpClient.Send(framed, framed.Length, RemoteUdpEndPoint);
                }
                else
                {
                    int framedLen = length + 1;
                    EnsureBufferCapacity(ref _udpUnreliableScratch, framedLen);
                    _udpUnreliableScratch[0] = UdpFlagUnreliable;
                    Buffer.BlockCopy(payload, 0, _udpUnreliableScratch, 1, length);
                    _udpClient.Send(_udpUnreliableScratch, framedLen, RemoteUdpEndPoint);
                }
            }
            catch (SocketException)
            {
                // Non-blocking UDP socket buffer transient condition
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("UDP Send error: " + ex.Message);
            }
        }

        public void Poll()
        {
            EnsureSteamCallbacks();

            // 1. Process pending cold-launch (+connect_lobby) or Steam Overlay invite once PlayerData is initialized
            if (_pendingLobbyJoinId != 0 && IsSteamInitialized() && PlayerData.Initialized)
            {
                ulong targetLobby = _pendingLobbyJoinId;
                _pendingLobbyJoinId = 0;
                CupheadCoopBootstrapper.Log("PlayerData initialized! Executing queued lobby join for " + targetLobby);
                JoinSteamLobby(targetLobby);
            }

            // 2. Process Client Auto-Reconnect timer if a live Steam session dropped unexpectedly
            if (!IsConnected && _autoReconnectAttemptsLeft > 0 && !_suppressAutoReconnect && DateTime.UtcNow >= _nextAutoReconnectUtc)
            {
                int attemptNum = MaxAutoReconnectAttempts - _autoReconnectAttemptsLeft + 1;
                _autoReconnectAttemptsLeft--;
                _nextAutoReconnectUtc = DateTime.UtcNow.AddSeconds(AutoReconnectIntervalSeconds + 2.0);
                if (IsSteamInitialized() && _lastJoinedLobbyId != 0)
                {
                    int remaining = _autoReconnectAttemptsLeft;
                    StatusMessage = "Reconectando a sala Steam (tentativa " + attemptNum + "/" + MaxAutoReconnectAttempts + ")...";
                    CupheadCoopBootstrapper.Log(StatusMessage);
                    JoinSteamLobby(_lastJoinedLobbyId);
                    _autoReconnectAttemptsLeft = remaining;
                }
            }

            if (UsingSteamP2P && IsSteamInitialized())
            {
                PollSteamChannel(SteamChannelUnreliable);
                PollSteamChannel(SteamChannelReliable);
                PollSteamChannel(SteamChannelDamage);

                if (IsConnected && (DateTime.UtcNow - _lastPacketReceivedUtc).TotalSeconds > SteamTimeoutSeconds)
                {
                    HandleUnexpectedPeerDrop("Timeout 15s");
                }
            }
            else if (_udpClient != null)
            {
                PollUdp();
                RetransmitPendingReliables();
            }
        }

        private static void EnsureBufferCapacity(ref byte[] buf, int needed)
        {
            if (buf == null || buf.Length < needed)
            {
                int newLen = Math.Max(needed, buf != null ? buf.Length * 2 : 1024);
                buf = new byte[newLen];
            }
        }

        private bool TryCoalesceUnreliableSnapshot(byte[] buf, int len)
        {
            if (buf == null || len <= 0)
                return false;

            PacketType pType = (PacketType)buf[0];
            if (pType == PacketType.PlayerState && len >= PlayerStatePacket.WireSize)
            {
                uint tick = BitConverter.ToUInt32(buf, 1);
                if (_coalescedPlayerStateLen == 0 || (int)(tick - _coalescedPlayerStateTick) >= 0)
                {
                    EnsureBufferCapacity(ref _coalescedPlayerStateBuf, len);
                    Buffer.BlockCopy(buf, 0, _coalescedPlayerStateBuf, 0, len);
                    _coalescedPlayerStateLen = len;
                    _coalescedPlayerStateTick = tick;
                }
                return true;
            }
            if (pType == PacketType.BossEntitySync && len >= 7)
            {
                uint tick = BitConverter.ToUInt32(buf, 1);
                if (_coalescedBossSyncLen == 0
                    || tick == uint.MaxValue
                    || (_coalescedBossSyncTick != uint.MaxValue && (int)(tick - _coalescedBossSyncTick) >= 0))
                {
                    EnsureBufferCapacity(ref _coalescedBossSyncBuf, len);
                    Buffer.BlockCopy(buf, 0, _coalescedBossSyncBuf, 0, len);
                    _coalescedBossSyncLen = len;
                    _coalescedBossSyncTick = tick;
                }
                return true;
            }
            if (pType == PacketType.EnemySync && len >= 8)
            {
                uint tick = BitConverter.ToUInt32(buf, 1);
                if (_coalescedEnemySyncLen == 0
                    || tick == 0
                    || tick == uint.MaxValue
                    || (_coalescedEnemySyncTick != uint.MaxValue && (int)(tick - _coalescedEnemySyncTick) >= 0))
                {
                    EnsureBufferCapacity(ref _coalescedEnemySyncBuf, len);
                    Buffer.BlockCopy(buf, 0, _coalescedEnemySyncBuf, 0, len);
                    _coalescedEnemySyncLen = len;
                    _coalescedEnemySyncTick = tick;
                }
                return true;
            }
            return false;
        }

        private void FlushCoalescedSnapshots()
        {
            if (_coalescedPlayerStateLen > 0)
            {
                int len = _coalescedPlayerStateLen;
                _coalescedPlayerStateLen = 0;
                HandleRawPayload(_coalescedPlayerStateBuf, len);
            }
            if (_coalescedBossSyncLen > 0)
            {
                int len = _coalescedBossSyncLen;
                _coalescedBossSyncLen = 0;
                HandleRawPayload(_coalescedBossSyncBuf, len);
            }
            if (_coalescedEnemySyncLen > 0)
            {
                int len = _coalescedEnemySyncLen;
                _coalescedEnemySyncLen = 0;
                HandleRawPayload(_coalescedEnemySyncBuf, len);
            }
        }

        private void PollSteamChannel(int channel)
        {
            uint msgSize;
            int drained = 0;
            bool coalesceSnapshots = (channel == SteamChannelUnreliable);

            while (drained < MaxPacketsPerChannelPerFrame && SteamNetworking.IsP2PPacketAvailable(out msgSize, channel))
            {
                drained++;
                if (msgSize == 0)
                {
                    uint discardRead;
                    CSteamID discardSender;
                    SteamNetworking.ReadP2PPacket(_steamRecvBuffer, (uint)_steamRecvBuffer.Length, out discardRead, out discardSender, channel);
                    continue;
                }

                int needed = (int)msgSize;
                EnsureBufferCapacity(ref _steamRecvBuffer, needed);

                uint bytesRead;
                CSteamID senderId;
                if (SteamNetworking.ReadP2PPacket(_steamRecvBuffer, msgSize, out bytesRead, out senderId, channel))
                {
                    _lastPacketReceivedUtc = DateTime.UtcNow;
                    if (!RemoteSteamId.IsValid() && senderId != SteamUser.GetSteamID())
                    {
                        RemoteSteamId = senderId;
                        IsConnected = true;
                        _autoReconnectAttemptsLeft = 0;
                        StatusMessage = "Connected via Steam P2P (" + SteamFriends.GetFriendPersonaName(senderId) + ")";
                        if (OnPeerConnected != null)
                            OnPeerConnected();
                    }

                    int len = (int)bytesRead;
                    if (len > 0)
                    {
                        if (!coalesceSnapshots || !TryCoalesceUnreliableSnapshot(_steamRecvBuffer, len))
                        {
                            HandleRawPayload(_steamRecvBuffer, len);
                        }
                    }
                }
            }

            if (coalesceSnapshots)
            {
                FlushCoalescedSnapshots();
            }
        }

        private void PollUdp()
        {
            try
            {
                int drained = 0;
                while (drained < MaxPacketsPerChannelPerFrame && _udpClient != null && _udpClient.Available > 0)
                {
                    drained++;
                    IPEndPoint sender = new IPEndPoint(IPAddress.Any, 0);
                    byte[] datagram = _udpClient.Receive(ref sender);
                    if (datagram == null || datagram.Length < 2)
                        continue;

                    _lastPacketReceivedUtc = DateTime.UtcNow;

                    if (Role == CoopRole.Host && (RemoteUdpEndPoint == null || !RemoteUdpEndPoint.Equals(sender)))
                    {
                        RemoteUdpEndPoint = sender;
                        ResetReliableSeqTracking();
                        _pendingReliables.Clear();
                        if (!IsConnected)
                        {
                            IsConnected = true;
                            StatusMessage = "Connected (UDP Client " + sender + ")";
                            CupheadCoopBootstrapper.Log(StatusMessage);
                            if (OnPeerConnected != null)
                                OnPeerConnected();
                        }
                    }

                    byte header = datagram[0];
                    if (header == (byte)PacketType.UdpAck && datagram.Length >= 5)
                    {
                        uint ackSeq = BitConverter.ToUInt32(datagram, 1);
                        _pendingReliables.Remove(ackSeq);
                        continue;
                    }

                    if ((header & UdpFlagReliable) != 0)
                    {
                        if (datagram.Length < 6)
                            continue;
                        uint seq = BitConverter.ToUInt32(datagram, 1);
                        SendUdpAck(seq);

                        if (!TrackReceivedReliableSeq(seq))
                            continue; // Duplicate or expired reliable packet; ignore

                        int payloadLen = datagram.Length - 5;
                        EnsureBufferCapacity(ref _udpRecvBuffer, payloadLen);
                        Buffer.BlockCopy(datagram, 5, _udpRecvBuffer, 0, payloadLen);
                        HandleRawPayload(_udpRecvBuffer, payloadLen);
                    }
                    else
                    {
                        int payloadLen = datagram.Length - 1;
                        EnsureBufferCapacity(ref _udpRecvBuffer, payloadLen);
                        Buffer.BlockCopy(datagram, 1, _udpRecvBuffer, 0, payloadLen);
                        if (!TryCoalesceUnreliableSnapshot(_udpRecvBuffer, payloadLen))
                        {
                            HandleRawPayload(_udpRecvBuffer, payloadLen);
                        }
                    }
                }
                FlushCoalescedSnapshots();
            }
            catch (SocketException)
            {
                // Ignore non-blocking socket EWOULDBLOCK / WSAECONNRESET
            }
            catch (Exception ex)
            {
                CupheadCoopBootstrapper.Log("PollUdp error: " + ex.Message);
            }
        }

        private void SendUdpAck(uint seq)
        {
            if (_udpClient == null || RemoteUdpEndPoint == null)
                return;
            byte[] ack = new byte[5];
            ack[0] = (byte)PacketType.UdpAck;
            Buffer.BlockCopy(BitConverter.GetBytes(seq), 0, ack, 1, 4);
            try { _udpClient.Send(ack, ack.Length, RemoteUdpEndPoint); } catch { }
        }

        private void RetransmitPendingReliables()
        {
            if (_pendingReliables.Count == 0 || _udpClient == null || RemoteUdpEndPoint == null)
                return;

            DateTime now = DateTime.UtcNow;
            List<uint> expired = null;

            foreach (KeyValuePair<uint, PendingReliablePacket> kv in _pendingReliables)
            {
                PendingReliablePacket pkt = kv.Value;
                if ((now - pkt.LastSentUtc).TotalMilliseconds >= 120.0)
                {
                    if (pkt.Attempts >= 25)
                    {
                        if (expired == null) expired = new List<uint>();
                        expired.Add(kv.Key);
                        continue;
                    }
                    pkt.Attempts++;
                    pkt.LastSentUtc = now;
                    try { _udpClient.Send(pkt.FramedBytes, pkt.FramedBytes.Length, RemoteUdpEndPoint); } catch { }
                }
            }

            if (expired != null)
            {
                for (int i = 0; i < expired.Count; i++)
                    _pendingReliables.Remove(expired[i]);
            }
        }

        public void InjectTestPayload(byte[] payload)
        {
            _lastPacketReceivedUtc = DateTime.UtcNow;
            if (!IsConnected)
            {
                IsConnected = true;
                if (OnPeerConnected != null)
                    OnPeerConnected();
            }
            if (payload != null)
            {
                HandleRawPayload(payload, payload.Length);
            }
        }

        private void HandleRawPayload(byte[] payload, int length)
        {
            if (payload == null || length <= 0 || length > payload.Length)
                return;

            _lastPacketReceivedUtc = DateTime.UtcNow;

            PacketType pType = (PacketType)payload[0];
            if (pType == PacketType.Ping && length >= 9)
            {
                long sentTicks = BitConverter.ToInt64(payload, 1);
                Send(CoopProtocol.BuildPingPong(PacketType.Pong, sentTicks), false);
                return;
            }
            if (pType == PacketType.Pong && length >= 9)
            {
                long sentTicks = BitConverter.ToInt64(payload, 1);
                long elapsedTicks = DateTime.UtcNow.Ticks - sentTicks;
                LastRttMs = (float)(elapsedTicks / (double)TimeSpan.TicksPerMillisecond);
                return;
            }

            if (OnPacketReceived != null)
                OnPacketReceived(payload, length);
        }

        private void OnSteamLobbyCreated(LobbyCreated_t param, bool bIOFailure)
        {
            if (bIOFailure || param.m_eResult != EResult.k_EResultOK)
            {
                StatusMessage = "Failed to create Steam Lobby: " + param.m_eResult;
                return;
            }

            CurrentLobbyId = new CSteamID(param.m_ulSteamIDLobby);
            SteamMatchmaking.SetLobbyData(CurrentLobbyId, "cuphead_coop_ver", CoopProtocol.ProtocolVersion.ToString());
            StatusMessage = "Hosting Steam Lobby (" + CurrentLobbyId.m_SteamID + "). Invite your friend!";
            CupheadCoopBootstrapper.Log(StatusMessage);
        }

        private void OnSteamGameLobbyJoinRequested(GameLobbyJoinRequested_t param)
        {
            CupheadCoopBootstrapper.Log("Steam Overlay Join requested for lobby " + param.m_steamIDLobby.m_SteamID);
            if (!PlayerData.Initialized)
            {
                QueuePendingLobbyJoin(param.m_steamIDLobby.m_SteamID, "Steam Overlay Invite");
            }
            else
            {
                JoinSteamLobby(param.m_steamIDLobby.m_SteamID);
            }
        }

        private void OnSteamLobbyEntered(LobbyEnter_t param)
        {
            CurrentLobbyId = new CSteamID(param.m_ulSteamIDLobby);
            if (Role == CoopRole.Client)
            {
                CSteamID owner = SteamMatchmaking.GetLobbyOwner(CurrentLobbyId);
                if (owner.IsValid() && owner != SteamUser.GetSteamID())
                {
                    RemoteSteamId = owner;
                    IsConnected = true;
                    _autoReconnectAttemptsLeft = 0;
                    _lastPacketReceivedUtc = DateTime.UtcNow;
                    StatusMessage = "Connected to Host (" + SteamFriends.GetFriendPersonaName(owner) + ")";
                    CupheadCoopBootstrapper.Log(StatusMessage);
                    if (OnPeerConnected != null)
                        OnPeerConnected();
                }
            }
        }

        private void OnSteamLobbyChatUpdate(LobbyChatUpdate_t param)
        {
            CSteamID changedUser = new CSteamID(param.m_ulSteamIDUserChanged);
            if (changedUser == SteamUser.GetSteamID())
                return;

            uint change = param.m_rgfChatMemberStateChange;
            if ((change & (uint)EChatMemberStateChange.k_EChatMemberStateChangeEntered) != 0)
            {
                RemoteSteamId = changedUser;
                SteamNetworking.AcceptP2PSessionWithUser(changedUser);
                IsConnected = true;
                _autoReconnectAttemptsLeft = 0;
                _lastPacketReceivedUtc = DateTime.UtcNow;
                StatusMessage = "Friend joined (" + SteamFriends.GetFriendPersonaName(changedUser) + ")";
                CupheadCoopBootstrapper.Log(StatusMessage);
                if (OnPeerConnected != null)
                    OnPeerConnected();
            }
            else if ((change & (uint)(EChatMemberStateChange.k_EChatMemberStateChangeLeft | EChatMemberStateChange.k_EChatMemberStateChangeDisconnected)) != 0)
            {
                if (changedUser == RemoteSteamId)
                {
                    HandleUnexpectedPeerDrop("Parceiro saiu da sala");
                }
            }
        }

        private void OnSteamP2PSessionRequest(P2PSessionRequest_t param)
        {
            SteamNetworking.AcceptP2PSessionWithUser(param.m_steamIDRemote);
            if (!RemoteSteamId.IsValid() && Role != CoopRole.None)
            {
                RemoteSteamId = param.m_steamIDRemote;
                IsConnected = true;
                _autoReconnectAttemptsLeft = 0;
                _lastPacketReceivedUtc = DateTime.UtcNow;
                StatusMessage = "Connected via Steam P2P (" + SteamFriends.GetFriendPersonaName(RemoteSteamId) + ")";
                if (OnPeerConnected != null)
                    OnPeerConnected();
            }
        }

        private void OnSteamP2PConnectFail(P2PSessionConnectFail_t param)
        {
            string errName = ((EP2PSessionError)param.m_eP2PSessionError).ToString();
            CupheadCoopBootstrapper.Log("Steam P2P Error: " + errName);
            if (param.m_steamIDRemote == RemoteSteamId || !RemoteSteamId.IsValid())
            {
                HandleUnexpectedPeerDrop("P2P " + errName);
            }
        }
    }
}
