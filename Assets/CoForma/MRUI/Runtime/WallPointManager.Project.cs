using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CoForma.MRUI
{
    public partial class WallPointManager
    {
        [Serializable]
        sealed class Archive
        {
            public string key;
            public List<PointPacket> points = new(), chat = new();
        }

        const string Latest = "LastHallProject";
        internal static bool HasProject => File.Exists(PointJournal.PathFor(Latest, ".json"));
        string m_Key;
        bool m_Dirty, m_Owner;
        float m_SaveAfter;
        readonly List<PointPacket> m_History = new();
        MessageComposer m_Composer;
        internal bool RoomChat => m_RoomActive;
        internal IReadOnlyList<WallPoint> ChatPoints => RoomChat ? m_RoomPoints : Points;
        string JournalId(PointPacket p) => "room" + m_Key + p.id;

        void StartProject()
        {
            m_Key = Guid.NewGuid().ToString("N");
            m_Owner = SessionRoleManager.Instance.SiteHost;
            m_Dirty = false;
            m_Composer = FindAnyObjectByType<MessageComposer>(FindObjectsInactive.Include);
            if (m_Composer) m_Composer.ClearCards();
            PointJournal.Changed += QueueChange;
        }

        internal void RestoreProject()
        {
            if (!m_Owner) return;
            var data = JsonUtility.FromJson<Archive>(PointJournal.Read(Latest, ".json"));
            if (data == null || !Guid.TryParseExact(data.key,"N",out _) || data.points == null || data.chat == null)
                throw new IOException("Invalid project");
            m_Key = data.key;
            foreach (var point in data.points) ApplyPacket(point);
            foreach (var chat in data.chat) AddChat(chat);
            m_Dirty = false;
        }

        void ChangedProject()
        {
            if (!m_Owner || m_Dirty) return;
            m_Dirty = true;
            m_SaveAfter = Time.unscaledTime + .55f;
        }

        void TickProject()
        {
            if (m_Dirty && Time.unscaledTime >= m_SaveAfter) FlushProject();
            if (!m_PointNetwork || !m_PointNetwork.IsListening || m_PointNetwork.ShutdownInProgress) return;
            if (m_Backlog.Count > 0) TransmitPoint(m_Backlog.Dequeue());
            else PumpMedia();
        }

        void OnApplicationQuit() => FlushProject();

        void FlushProject()
        {
            if (!m_RoomActive || !m_Dirty || !m_Owner) return;
            var data = new Archive { key = m_Key, chat = m_History };
            foreach (var marker in m_RoomPoints)
                if (marker && m_Packets.TryGetValue(marker, out var packet)) data.points.Add(packet);
            try
            {
                PointJournal.WriteText(Latest, ".json", JsonUtility.ToJson(data));
                m_Dirty = false;
            }
            catch (IOException e) { Debug.LogWarning(e.Message); m_SaveAfter = Time.unscaledTime + 5; }
        }

        internal void SendChat(string body, List<WallPoint> points)
        {
            var ids = new List<string>();
            foreach (var p in points)
                if (m_Packets.TryGetValue(p, out var entry)) ids.Add(entry.id);
            var chat = new PointPacket { op = "chat", id = Guid.NewGuid().ToString("N"),
                text = body, author = m_Owner ? "OS" : "RE", attachments = ids.ToArray() };
            AddChat(chat);
            SendPoint(chat);
        }

        void AddChat(PointPacket chat)
        {
            if (string.IsNullOrWhiteSpace(chat.text) || chat.text.Length > 1024 ||
                chat.attachments == null || chat.attachments.Length > 32 || m_History.Exists(c=>c.id == chat.id)) return;
            var list = new List<WallPoint>();
            foreach (var id in chat.attachments)
                if (id != null && m_ById.TryGetValue(id, out var p) && p) list.Add(p);
            m_History.Add(chat);
            if (m_History.Count > 50) m_History.RemoveAt(0);
            if (m_Composer) m_Composer.PostCard(chat.text, list, chat.author == "OS" ? SessionRoleManager.SiteInitials : SessionRoleManager.RemoteInitials);
            ChangedProject();
        }

        internal void PublishColumn(WallPoint marker, int version, RestorationColumn column)
        {
            if (!m_Packets.TryGetValue(marker,out var state)) return;
            state.version = version;
            state.placed = column != null;
            if (column)
            {
                state.column = column.transform.localPosition;
                state.orientation = column.transform.localRotation;
                state.size = column.transform.localScale.x;
            }
            ChangedProject();
            SendPoint(new PointPacket { op="column", id=state.id, version=version, placed=state.placed,
                column=state.column, orientation=state.orientation, size=state.size });
        }

        void AcceptColumn(WallPoint marker, PointPacket change)
        {
            if ((uint)change.version >= 3 || (change.placed &&
                (!(change.column.sqrMagnitude < 1e6f) || !(change.size >= .1f && change.size <= 10f) ||
                 !(Mathf.Abs(Quaternion.Dot(change.orientation,change.orientation)-1)<.01f)))) return;
            var state = m_Packets[marker];
            state.version = change.version;
            state.placed = change.placed;
            if (change.placed)
            {
                state.column = change.column;
                state.orientation = change.orientation.normalized;
                state.size = change.size;
            }
            Restoration?.ApplySharedColumn(marker,state.version,state.placed,state.column,state.orientation,state.size);
            ChangedProject();
        }
    }
}
