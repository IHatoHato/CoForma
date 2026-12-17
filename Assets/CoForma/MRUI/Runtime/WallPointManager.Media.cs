using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CoForma.MRUI
{
    public partial class WallPointManager
    {
        const string Media = "CoForma.Journal1", Ack = "CoForma.JournalAck1";
        const int Chunk = 8192, MaxFile = 24*1024*1024;
        const int PrefixLength = 4+32, OwnerLength = PrefixLength+32;
        const byte Note = 0, Audio = 1, TranscriptFile = 2, Photo = 3;
        static readonly string[] Extensions = { ".note", ".pcm", ".txt", ".jpg" };
        [Serializable] sealed class EditedNote { public string text, included; }
        struct AssetKey
        {
            public string id;
            public bool view;
            public long stamp;
            public byte kind;
            public string Owner(string key) => "room"+key+id+(view?"e":"");
            public string Name(string key) => Owner(key)+(stamp==0?"":"_"+stamp.ToString("D19"));
        }
        readonly Queue<AssetKey> m_Queue = new();
        readonly HashSet<AssetKey> m_Queued = new();
        AssetKey m_Sending, m_Receiving;
        byte[] m_Out, m_In;
        int m_Offset, m_Received, m_Sent, m_Acked;
        float m_NextChunk;
        internal bool Transferring => m_Backlog.Count > 0 || m_Queue.Count > 0 || m_In != null ||
            m_Out != null || m_Sent != m_Acked;
        void ConnectMedia()
        {
            var bus = m_PointNetwork.CustomMessagingManager;
            bus.RegisterNamedMessageHandler(Media, ReceiveAsset);
            bus.RegisterNamedMessageHandler(Ack, (sender,r) =>
            {
                if (sender != m_PointPeer || r.Length-r.Position != 4) return;
                r.ReadValueSafe(out int seq);
                if (seq > m_Acked && seq <= m_Sent) m_Acked = seq;
            });
        }

        void DisconnectMedia()
        {
            if (m_PointNetwork && m_PointNetwork.CustomMessagingManager != null)
            {
                m_PointNetwork.CustomMessagingManager.UnregisterNamedMessageHandler(Media);
                m_PointNetwork.CustomMessagingManager.UnregisterNamedMessageHandler(Ack);
            }
            m_Queue.Clear();
            m_Queued.Clear();
            m_Out = m_In = null;
            m_Sent = m_Acked = m_Offset = m_Received = 0;
        }

        void QueueArchive()
        {
            foreach (var packet in m_Packets.Values)
            {
                QueueJournal(JournalId(packet));
                if (packet.demo) QueueJournal(JournalId(packet)+"e");
            }
        }

        void QueueJournal(string id)
        {
            if (File.Exists(PointJournal.PathFor(id,".note"))) QueueChange(id,".included");
            foreach (var photo in PointJournal.Photos(id)) QueueChange(photo,".jpg");
            foreach (var take in PointJournal.Takes(id))
            {
                QueueChange(take,".pcm");
                if (File.Exists(PointJournal.PathFor(take,".txt"))) QueueChange(take,".txt");
            }
        }

        void QueueChange(string name, string ext)
        {
            if (!m_PointNetwork || !name.StartsWith("room"+m_Key,StringComparison.Ordinal)) return;
            // The editor writes .included last. Send the two fields as one revision.
            if (ext == ".note") return;
            int kind = ext == ".included" ? Note : Array.IndexOf(Extensions,ext);
            if (kind < 0 || name.Length < OwnerLength) return;
            var key = new AssetKey { id = name.Substring(PrefixLength,32), kind = (byte)kind };
            if (!m_ById.ContainsKey(key.id)) return;
            key.view = name.Length>OwnerLength && name[OwnerLength]=='e';
            int split = name.IndexOf('_');
            if (split>=0 && !long.TryParse(name.Substring(split+1),out key.stamp)) return;
            if (key.Name(m_Key)==name && m_Queued.Add(key)) m_Queue.Enqueue(key);
        }

        byte[] ReadAsset(AssetKey key)
        {
            if (!m_ById.ContainsKey(key.id)) return null;
            string name = key.Name(m_Key);
            if (key.kind == Note)
            {
                string reference = PointJournal.Read(name,".included");
                return Encoding.UTF8.GetBytes(JsonUtility.ToJson(new EditedNote {
                    text = PointJournal.Read(name,".note"),
                    included = reference.StartsWith(name+"_",StringComparison.Ordinal) ? reference.Substring(name.Length) : ""
                }));
            }
            string path = PointJournal.PathFor(name,Extensions[key.kind]);
            if (!File.Exists(path) || new FileInfo(path).Length > MaxFile) return null;
            return File.ReadAllBytes(path);
        }

        void PumpMedia()
        {
            if (m_Sent-m_Acked >= 4 || Time.unscaledTime < m_NextChunk) return;
            if (m_Out == null)
            {
                if (m_Queue.Count==0) return;
                m_Sending = m_Queue.Dequeue();
                m_Queued.Remove(m_Sending);
                m_Offset = 0;
                try { m_Out = ReadAsset(m_Sending); }
                catch (IOException e) { Debug.LogWarning(e.Message); return; }
                if (m_Out==null) return;
            }
            int n = Math.Min(Chunk,m_Out.Length-m_Offset);
            using var w = new FastBufferWriter(Chunk+128,Allocator.Temp);
            w.WriteValueSafe(++m_Sent);
            w.WriteValueSafe(m_Sending.id);
            w.WriteValueSafe(m_Sending.view);
            w.WriteValueSafe(m_Sending.stamp);
            w.WriteValueSafe(m_Sending.kind);
            w.WriteValueSafe(m_Out.Length);
            w.WriteValueSafe(m_Offset);
            if (n>0) w.WriteBytesSafe(m_Out,n,m_Offset);
            m_PointNetwork.CustomMessagingManager.SendNamedMessage(Media,m_PointPeer,w,NetworkDelivery.ReliableFragmentedSequenced);
            m_NextChunk = Time.unscaledTime + .018f;
            m_Offset += n;
            if (m_Offset == m_Out.Length) m_Out = null;
        }

        void ReceiveAsset(ulong sender, FastBufferReader r)
        {
            if (!m_PointNetwork || sender != m_PointPeer || r.Length-r.Position > Chunk+128) return;
            r.ReadValueSafe(out int seq);
            using var ack = new FastBufferWriter(4,Allocator.Temp);
            ack.WriteValueSafe(seq);
            m_PointNetwork.CustomMessagingManager.SendNamedMessage(Ack,sender,ack,NetworkDelivery.ReliableSequenced);
            AssetKey key = default;
            r.ReadValueSafe(out key.id);
            r.ReadValueSafe(out key.view);
            r.ReadValueSafe(out key.stamp);
            r.ReadValueSafe(out key.kind);
            r.ReadValueSafe(out int length);
            r.ReadValueSafe(out int offset);
            int n = r.Length-r.Position;
            if (offset==0) m_In = null;
            if (key.kind >= Extensions.Length || key.stamp < 0 || length<0 || length>MaxFile ||
                (key.kind == Note && key.stamp != 0) || offset<0 || offset>length || n!=Math.Min(Chunk,length-offset) ||
                !m_ById.TryGetValue(key.id,out var marker) || !marker || (key.view && !m_Packets[marker].demo))
            {
                m_In = null;
                return;
            }
            if (offset==0)
            {
                m_In = new byte[length];
                m_Received = 0;
                m_Receiving = key;
            }
            if (m_In==null || m_In.Length!=length || m_Received!=offset || !key.Equals(m_Receiving)) return;
            if (n>0) r.ReadBytesSafe(ref m_In,n,offset);
            m_Received += n;
            if (m_Received != length) return;
            try
            {
                string name = key.Name(m_Key);
                if (key.kind == Note)
                {
                    var note = JsonUtility.FromJson<EditedNote>(Encoding.UTF8.GetString(m_In));
                    if (note==null) return;
                    PointJournal.Write(name,".note",Encoding.UTF8.GetBytes(note.text ?? ""),false);
                    PointJournal.Write(name,".included",Encoding.UTF8.GetBytes(string.IsNullOrEmpty(note.included)?"":name+note.included),false);
                    // Host serializes competing edits. Only the host echoes the committed value.
                    if (m_Owner) QueueChange(name,".included");
                }
                else PointJournal.Write(name,Extensions[key.kind],m_In,false);
                if (marker.VoiceId == key.Owner(m_Key)) Restoration?.JournalChanged(marker);
            }
            catch (Exception e) { Debug.LogWarning(e.Message); }
            finally { m_In = null; }
        }
    }
}
