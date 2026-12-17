using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CoForma.MRUI
{
    public partial class WallPointManager
    {
        const string RoomChannel = "CoForma.HallPoints.v2";
        // A room owns its own set. Neither headset's private PlayerPrefs are sent to a peer.
        [Serializable]
        sealed class PointPacket
        {
            public string op, id, label, author;
            public Vector3 position;
            public Quaternion rotation;
            public bool demo;
            public int version = 2;
            public bool placed;
            public Vector3 column;
            public Quaternion orientation;
            public float size;
            public string text;
            public string[] attachments;
        }

        readonly List<WallPoint> m_RoomPoints = new();
        readonly Dictionary<string, WallPoint> m_ById = new();
        readonly Dictionary<WallPoint, PointPacket> m_Packets = new();
        readonly Queue<PointPacket> m_Backlog = new();
        NetworkManager m_PointNetwork;
        ulong m_PointPeer;
        bool m_RoomActive;
        internal bool SharedSurface => m_RoomActive && m_ModelSpace;
        internal bool TryRoomPosition(WallPoint point, out Vector3 position)
        {
            position = default;
            if (!m_ModelLocal.TryGetValue(point, out var pose)) return false;
            position = pose.position;
            return true;
        }

        internal WallPoint PreviewFromCamera(Ray ray, out Vector3 position)
        {
            position = default;
            if (!m_Owner || !SharedSurface) return null;
            var point = PreviewPoint(ray, "+");
            if (point) position = m_ModelSpace.InverseTransformPoint(point.transform.position);
            return point;
        }

        internal string CommitCameraPoint(WallPoint point)
        {
            if (!m_Owner || !SharedSurface || !point || !point.isGhost) return null;
            int number = m_RoomPoints.Count + 1;
            string name;
            do { name = "Point " + number++; }
            while (m_RoomPoints.Exists(p => p && p.pointName == name));
            point.SetName(name);
            CommitModelPoint(point, placedBy: SessionRoleManager.RemoteName);
            return name;
        }
        float ModelRange => m_RoomActive ? Mathf.Max(modelMaxDistance, 80f) : modelMaxDistance;
        OnSiteRestoration Restoration => SessionRoleManager.Instance
            ? SessionRoleManager.Instance.GetComponent<OnSiteRestoration>() : null;

        internal void BeginRoomPoints()
        {
            m_RoomActive = true;
            StartProject();
            SetModelSpace(null);
        }

        internal void ConnectRoomPoints(NetworkManager network, ulong peer)
        {
            DisconnectRoomPoints();
            m_PointNetwork = network;
            m_PointPeer = peer;
            network.CustomMessagingManager.RegisterNamedMessageHandler(RoomChannel, ReceiveRoomPoint);
            ConnectMedia();
            if (!network.IsHost) SendPoint(new PointPacket { op = "snapshot" });
        }

        internal void DisconnectRoomPoints()
        {
            m_Backlog.Clear();
            DisconnectMedia();
            if (m_PointNetwork && m_PointNetwork.CustomMessagingManager != null)
                m_PointNetwork.CustomMessagingManager.UnregisterNamedMessageHandler(RoomChannel);
            m_PointNetwork = null;
        }

        internal void EndRoomPoints()
        {
            FlushProject();
            PointJournal.Changed -= QueueChange;
            m_History.Clear();
            if (m_Composer) m_Composer.ClearCards();
            DisconnectRoomPoints();
            SetModelSpace(null);
            foreach (var p in m_RoomPoints)
            {
                m_ModelLocal.Remove(p);
                if (!p) continue;
                Restoration?.ForgetPoint(p);
                Destroy(p.gameObject);
            }
            m_RoomPoints.Clear();
            m_Packets.Clear();
            m_ById.Clear();
            m_RoomActive = false;
            PointsChanged?.Invoke();
        }

        void SendPoint(PointPacket packet)
        {
            if (!m_PointNetwork || !m_PointNetwork.IsListening || m_PointNetwork.ShutdownInProgress) return;
            if (m_Backlog.Count > 0) { m_Backlog.Enqueue(packet); return; }
            TransmitPoint(packet);
        }

        void TransmitPoint(PointPacket packet)
        {
            string json = JsonUtility.ToJson(packet);
            using var buffer = new FastBufferWriter(FastBufferWriter.GetWriteSize(json), Allocator.Temp);
            buffer.WriteValueSafe(json);
            m_PointNetwork.CustomMessagingManager.SendNamedMessage(RoomChannel, m_PointPeer, buffer,
                NetworkDelivery.ReliableFragmentedSequenced);
        }

        void PublishPoint(WallPoint marker, bool demo)
        {
            var local = m_ModelLocal[marker];
            var packet = new PointPacket
            {
                op = "add", id = Guid.NewGuid().ToString("N"), label = marker.pointName,
                author = marker.author, position = local.position, rotation = local.rotation, demo = demo
            };
            m_ById.Add(packet.id, marker);
            m_Packets.Add(marker, packet);
            marker.VoiceId = JournalId(packet);
            ChangedProject();
            if (demo) Restoration?.AttachRoomDemo(marker);
            SendPoint(packet);
        }

        internal void PublishDemoLabel(WallPoint marker)
        {
            if (!m_Packets.TryGetValue(marker, out var packet) || !packet.demo) return;
            packet.label = marker.pointName;
            ChangedProject();
            SendPoint(new PointPacket { op = "label", id = packet.id, label = packet.label });
        }

        void DeleteRoomPoint(WallPoint marker)
        {
            if (!m_Packets.TryGetValue(marker, out var packet)) return;
            SendPoint(new PointPacket { op = "delete", id = packet.id });
            RemoveRoomPoint(marker);
        }

        void RemoveRoomPoint(WallPoint marker)
        {
            ChangedProject();
            m_ById.Remove(m_Packets[marker].id);
            m_Packets.Remove(marker);
            m_RoomPoints.Remove(marker);
            m_ModelLocal.Remove(marker);
            Restoration?.ForgetPoint(marker);
            if (m_PendingDelete == marker)
            {
                m_PendingDelete = null;
                if (popup && popup.IsOpen) popup.Close(false);
            }
            marker.gameObject.SetActive(false);
            Destroy(marker.gameObject);
            PointsChanged?.Invoke();
        }

        void ReceiveRoomPoint(ulong sender, FastBufferReader reader)
        {
            if (!m_RoomActive || !m_PointNetwork || sender != m_PointPeer ||
                reader.Length - reader.Position > 16384) return;
            reader.ReadValueSafe(out string json);
            ApplyPacket(JsonUtility.FromJson<PointPacket>(json));
        }

        void ApplyPacket(PointPacket packet)
        {
            if (packet == null) return;
            if (packet.op == "snapshot" && m_PointNetwork && m_PointNetwork.IsHost)
            {
                if (m_Backlog.Count != 0) return;
                foreach (var marker in m_RoomPoints)
                    if (marker) m_Backlog.Enqueue(m_Packets[marker]);
                foreach (var chat in m_History) m_Backlog.Enqueue(chat);
                QueueArchive();
                return;
            }
            if (!Guid.TryParseExact(packet.id, "N", out _)) return;
            if (packet.op == "chat")
            {
                if (m_Owner && m_PointNetwork) packet.author = SessionRoleManager.RemoteName;
                AddChat(packet);
                return;
            }
            if (m_ById.TryGetValue(packet.id, out var existing))
            {
                if (packet.op == "delete") RemoveRoomPoint(existing);
                else if (packet.op == "column" && m_Packets[existing].demo)
                {
                    AcceptColumn(existing, packet);
                    if (m_Owner) SendPoint(packet);
                }
                else if (packet.op == "label" && m_Packets[existing].demo &&
                    (packet.label == "Point E" || packet.label == "Point F"))
                {
                    m_Packets[existing].label = packet.label;
                    ChangedProject();
                    Restoration?.SetRoomDemoLabel(existing, packet.label);
                }
                return;
            }
            if (packet.op != "add" || string.IsNullOrEmpty(packet.label) || packet.label.Length > 256 ||
                !(packet.position.sqrMagnitude < 1000000f) ||
                !(Mathf.Abs(Quaternion.Dot(packet.rotation, packet.rotation) - 1f) < .01f)) return;
            var local = new Pose(packet.position, packet.rotation.normalized);
            var hall = SessionRoleManager.Instance.worldModel;
            var point = SpawnMarker(hall.TransformPoint(local.position), hall.rotation * local.rotation,
                packet.label, false);
            point.author = packet.author;
            point.VoiceId = JournalId(packet);
            point.Clicked += OpenDetails;
            m_ModelLocal.Add(point, local);
            m_RoomPoints.Add(point);
            m_ById.Add(packet.id, point);
            m_Packets.Add(point, packet);
            if (packet.demo) Restoration?.AttachRoomDemo(point);
            if (packet.demo) AcceptColumn(point, packet);
            ChangedProject();
            point.gameObject.SetActive(m_ModelSpace != null);
            PointsChanged?.Invoke();
        }
    }
}
