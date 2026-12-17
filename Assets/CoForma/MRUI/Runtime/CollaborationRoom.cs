using System;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

namespace CoForma.MRUI
{
    [DisallowMultipleComponent, RequireComponent(typeof(SessionRoleManager))]
    public sealed class CollaborationRoom : MonoBehaviour
    {
        const string PoseMessage = "CoForma.AvatarPose.v1";
        const string RelayProtocol = "dtls";
        const float ConnectionTimeout = 25f;
        const float PoseInterval = 1f / 30f;

        public GameObject headPrefab;
        public GameObject leftHandPrefab;
        public GameObject rightHandPrefab;

        enum RoomState { Idle, Connecting, Hosting, Joined }

        SessionRoleManager m_Roles;
        NetworkManager m_Network;
        UnityTransport m_Transport;
        CollaborationRoomPanel m_Panel;
        CollaborationAvatar m_Avatar;
        internal string LocalHands => m_Avatar.LocalHands;
        internal string PeerHands => m_Avatar.PeerHands;
        DevMenu.Item m_MenuItem, m_ModelItem;
        RoomState m_State;
        ulong? m_Peer;
        int m_Attempt;
        float m_Deadline, m_NextSend;
        bool m_ServiceRequestPending;
        string m_DisconnectStatus;

        internal bool Busy => m_State == RoomState.Connecting;
        internal bool InRoom => m_State == RoomState.Hosting || m_State == RoomState.Joined;
        internal bool CanConnect => m_State == RoomState.Idle && !m_ServiceRequestPending &&
                                    (!m_Network || !m_Network.ShutdownInProgress);
        internal string Status { get; private set; } = "创建房间，或输入加入码";
        internal string JoinCode { get; private set; }
        internal OnSiteVideoFeed VideoFeed { get; private set; }
        internal RoomComms Comms { get; private set; }
        internal bool Transferring => m_Roles && m_Roles.wallPoints && m_Roles.wallPoints.Transferring;
        SharedMiniature m_Miniature;

        void Start()
        {
            m_Roles = GetComponent<SessionRoleManager>();
            m_Avatar = new CollaborationAvatar(m_Roles, headPrefab, leftHandPrefab, rightHandPrefab);
            m_Panel = new CollaborationRoomPanel(this, m_Roles.eye);
            VideoFeed = gameObject.AddComponent<OnSiteVideoFeed>();
            Comms = gameObject.AddComponent<RoomComms>();
            m_Miniature = new SharedMiniature(m_Roles);
            m_MenuItem = DevMenu.AddButton("多人联机", m_Panel.Open, -120);
            m_ModelItem = DevMenu.AddChoice("切换协作者模型", new[] { "Quest 3S", "微缩小人" },
                () => m_Avatar.UseMarker ? 1 : 0, i => m_Avatar.UseMarker = i == 1, -110);
        }

        internal async void Connect(bool host, string code = null, bool resume = false)
        {
            if (!CanConnect) return;
            if (!headPrefab || !leftHandPrefab || !rightHandPrefab || !m_Roles.eye || !m_Roles.rig ||
                !m_Roles.tracker || !m_Roles.worldModel)
            {
                Status = "场景缺少 Avatar 或 XR 设置";
                return;
            }

            // Record the doorway before Relay awaits can let the host walk or turn away.
            Pose openingPose = m_Roles.EntrancePose();
            int attempt = ++m_Attempt;
            m_State = RoomState.Connecting;
            DevMenu.RefreshRows();
            Status = host ? "正在创建房间…" : "正在连接房主…";
            m_Deadline = Time.unscaledTime + ConnectionTimeout;
            m_ServiceRequestPending = true;
            try
            {
                if (UnityServices.State != ServicesInitializationState.Initialized)
                    await UnityServices.InitializeAsync();
                if (!IsCurrent(attempt)) return;
                if (!AuthenticationService.Instance.IsSignedIn)
                    await AuthenticationService.Instance.SignInAnonymouslyAsync();
                if (!IsCurrent(attempt)) return;

                EnsureNetwork();
                if (host)
                {
                    var allocation = await RelayService.Instance.CreateAllocationAsync(1);
                    if (!IsCurrent(attempt)) return;
                    code = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
                    if (!IsCurrent(attempt)) return;
                    m_Transport.SetRelayServerData(AllocationUtils.ToRelayServerData(allocation, RelayProtocol));
                }
                else
                {
                    var allocation = await RelayService.Instance.JoinAllocationAsync(code);
                    if (!IsCurrent(attempt)) return;
                    m_Transport.SetRelayServerData(AllocationUtils.ToRelayServerData(allocation, RelayProtocol));
                }

                if (!(host ? m_Network.StartHost() : m_Network.StartClient()))
                    throw new InvalidOperationException("Could not start Netcode with Relay.");
                m_Network.CustomMessagingManager.RegisterNamedMessageHandler(PoseMessage, OnPose);
                JoinCode = code;
                if (host)
                {
                    m_Roles.BeginCollaboration(SessionRoleManager.Role.OnSite, openingPose);
                    if (resume && m_Roles.wallPoints) m_Roles.wallPoints.RestoreProject();
                    m_State = RoomState.Hosting;
                    Status = "等待远程加入";
                }
            }
            catch (Exception exception)
            {
                if (!IsCurrent(attempt)) return;
                Debug.LogException(exception, this);
                EndRoom(host ? "建房失败，请检查网络和 Relay 配置" : "加入失败，请检查网络和加入码");
            }
            finally
            {
                m_ServiceRequestPending = false;
            }
        }

        bool IsCurrent(int attempt) => this && m_Attempt == attempt;

        void EnsureNetwork()
        {
            if (m_Network) return;
            var root = new GameObject("CoForma Relay Network");
            root.SetActive(false);
            m_Transport = root.AddComponent<UnityTransport>();
            m_Transport.MaxPacketQueueSize = 512;
            m_Network = root.AddComponent<NetworkManager>();
            m_Network.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = m_Transport,
                EnableSceneManagement = false,
                TickRate = 30
            };
            root.SetActive(true);
            m_Network.OnClientConnectedCallback += OnConnected;
            m_Network.OnClientDisconnectCallback += OnDisconnected;
            m_Network.OnTransportFailure += OnTransportFailure;
        }

        void OnConnected(ulong id)
        {
            if (m_Network.IsHost)
            {
                if (id == NetworkManager.ServerClientId) return;
                m_Peer = id;
            }
            else
            {
                if (!Busy || id != m_Network.LocalClientId) return;
                m_Roles.BeginCollaboration(SessionRoleManager.Role.Remote);
                m_Peer = NetworkManager.ServerClientId;
                m_State = RoomState.Joined;
            }
            m_NextSend = 0f;
            m_Miniature.Connect(m_Network, m_Peer.Value);
            if (m_Roles.wallPoints) m_Roles.wallPoints.ConnectRoomPoints(m_Network, m_Peer.Value);
            VideoFeed.Connect(m_Network, m_Peer.Value);
            Comms.Connect(m_Network, m_Peer.Value, m_Avatar);
            Status = "对方已连接";
        }

        void OnDisconnected(ulong id)
        {
            OnSiteVideoFeed.Trace($"Room disconnected state={m_State} event={m_Network.DisconnectEvent}");
            if (m_Network.IsHost && id != NetworkManager.ServerClientId)
            {
                if (m_Peer != id) return;
                m_Peer = null;
                if (m_Roles.wallPoints) m_Roles.wallPoints.DisconnectRoomPoints();
                VideoFeed.Disconnect();
                Comms.Disconnect();
                m_Miniature.Disconnect();
                m_Avatar.Hide();
                Status = "对方已离开，等待加入";
            }
            else if (Busy || InRoom)
                m_DisconnectStatus = Busy ? "未能连接房主，请重试" : "房间连接已断开";
        }

        void OnTransportFailure()
        {
            OnSiteVideoFeed.Trace($"Room transport failure state={m_State}");
            if (Busy || InRoom) m_DisconnectStatus = "网络连接出错，请重新联机";
        }

        internal void Leave() => EndRoom(Busy ? "已取消连接" : "已离开房间");

        void EndRoom(string status)
        {
            ++m_Attempt;
            m_State = RoomState.Idle;
            DevMenu.RefreshRows();
            m_Peer = null;
            m_DisconnectStatus = null;
            JoinCode = null;
            Status = status;
            m_Avatar?.Hide();
            if (VideoFeed) VideoFeed.Disconnect();
            if (Comms) Comms.Disconnect();
            m_Miniature?.Disconnect();
            if (m_Roles && m_Roles.IsCollaborating) m_Roles.EndCollaboration();
            if (!m_Network) return;
            m_Network.CustomMessagingManager?.UnregisterNamedMessageHandler(PoseMessage);
            if (m_Network.IsListening && !m_Network.ShutdownInProgress) m_Network.Shutdown();
        }

        void LateUpdate()
        {
            float now = Time.unscaledTime;
            if (m_DisconnectStatus != null) EndRoom(m_DisconnectStatus);
            else if (Busy && now >= m_Deadline)
            {
                OnSiteVideoFeed.Trace($"Room timeout listening={(m_Network && m_Network.IsListening)}");
                EndRoom("房间连接超时，请重试");
            }

            if (InRoom && m_Peer.HasValue)
            {
                if (now >= m_NextSend)
                {
                    m_NextSend = now + PoseInterval;
                    using var writer = new FastBufferWriter(CollaborationAvatar.PacketSize, Allocator.Temp);
                    if (m_Avatar.WritePose(writer))
                        m_Network.CustomMessagingManager.SendNamedMessage(PoseMessage, m_Peer.Value,
                            writer, NetworkDelivery.UnreliableSequenced);
                }
                m_Avatar.Render(now);
                m_Miniature.Tick(m_Avatar);
            }
            m_Panel?.Refresh();
        }

        void OnPose(ulong sender, FastBufferReader reader)
        {
            if (InRoom && sender == m_Peer && reader.Length > reader.Position)
                m_Avatar.ReadPose(reader, Time.unscaledTime);
        }

        void OnDestroy()
        {
            EndRoom("");
            m_MenuItem?.Remove();
            m_ModelItem?.Remove();
            m_Panel?.Dispose();
            m_Avatar?.Dispose();
            m_Miniature?.Dispose();
            if (!m_Network) return;
            m_Network.OnClientConnectedCallback -= OnConnected;
            m_Network.OnClientDisconnectCallback -= OnDisconnected;
            m_Network.OnTransportFailure -= OnTransportFailure;
            Destroy(m_Network.gameObject);
        }
    }
}
