using System;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;
using Projection = CoForma.MRUI.OnSiteVideoFeed.Projection;

namespace CoForma.MRUI
{
    // Independently decodable images on the existing reliable Relay transport.
    // A small acknowledgement window bounds queued data on slow connections.
    sealed class RoomVideoPreview : IDisposable
    {
        const string Channel = "CoForma.RoomPreview.v1";
        const int Width = 640, MaxBytes = 48 * 1024;
        readonly NetworkManager network;
        readonly ulong peer;
        readonly bool host;
        int session, sent, acknowledged, received, quality;
        float nextFrame, lastAck, lastFrame;
        bool pending, useCpu, active;
        RenderTexture target;
        Texture2D cpu, display;
        byte[] queued;
        int queuedId, queuedSession;
        readonly int[] captureIds = new int[32];
        Projection? queuedProjection;
        internal Projection? DisplayedProjection { get; private set; }
        internal int DisplayedSequence { get; private set; }

        internal int CaptureId(int sequence) =>
            sequence > 0 && sequence <= sent && sent - sequence < captureIds.Length
                ? captureIds[sequence % captureIds.Length] : 0;

        public RoomVideoPreview(NetworkManager manager, ulong peerId)
        {
            network = manager;
            peer = peerId;
            host = manager.IsHost;
            useCpu = !SystemInfo.supportsAsyncGPUReadback;
            network.CustomMessagingManager.RegisterNamedMessageHandler(Channel, Receive);
        }

        public void Start(int id)
        {
            if (active && session == id) return;
            active = true;
            session = id;
            sent = acknowledged = received = 0;
            quality = 68;
            nextFrame = 0;
            lastFrame = float.NegativeInfinity;
            lastAck = Time.realtimeSinceStartup;
        }

        public Texture Frame => active && Time.realtimeSinceStartup - lastFrame < 3f ? display : null;
        public bool HasAck => acknowledged > 0 && Time.realtimeSinceStartup - lastAck < 4f;

        public void Capture(Texture frame, float now, Vector2Int outputSize, int captureId, Projection? metadata)
        {
            if (!active || pending || now < nextFrame) return;
            if (sent - acknowledged >= 3)
            {
                if (now - lastAck < 3f) return;
                // A driver can accept a readback and still fail to deliver a usable image.
                // Recheck using the independent CPU path on the next probe.
                useCpu = true;
                quality = 45;
                lastAck = now;
            }
            if (!target)
            {
                int height = Mathf.RoundToInt(Width * (float)outputSize.y / outputSize.x);
                target = new RenderTexture(Width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                if (!target.Create()) throw new InvalidOperationException("Room preview texture unavailable");
            }
            nextFrame = now + .1f;
            var previous = RenderTexture.active;
            try
            {
                OnSiteVideoFeed.CopyView(frame, target, outputSize);
                if (useCpu)
                {
                    if (!cpu) cpu = new Texture2D(Width, target.height, TextureFormat.RGB24, false);
                    RenderTexture.active = target;
                    cpu.ReadPixels(new Rect(0, 0, Width, target.height), 0, 0, false);
                    Publish(cpu.EncodeToJPG(quality), captureId, metadata);
                    return;
                }
                int id = session;
                pending = true;
                try
                {
                    AsyncGPUReadback.Request(target, 0, TextureFormat.RGBA32, readback =>
                    {
                        pending = false;
                        if (!active || session != id || !network || !network.IsListening) return;
                        if (readback.hasError) { useCpu = true; return; }
                        try
                        {
                            using var jpg = ImageConversion.EncodeNativeArrayToJPG(readback.GetData<byte>(),
                                UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                                Width, (uint)readback.height, 0, quality);
                            Publish(jpg.ToArray(), captureId, metadata);
                        }
                        catch (Exception) { useCpu = true; }
                    });
                }
                catch (Exception) { pending = false; useCpu = true; }
            }
            finally { RenderTexture.active = previous; }
        }

        void Publish(byte[] jpg, int captureId, Projection? metadata)
        {
            if (jpg == null || jpg.Length == 0) return;
            if (jpg.Length > MaxBytes)
            {
                quality = Mathf.Max(8, quality - 12);
                return;
            }
            if (jpg.Length > 32000) quality = Mathf.Max(8, quality - 4);
            else if (jpg.Length < 20000) quality = Mathf.Min(72, quality + 2);
            // Target at most ~2 Mbit/s of JPEG payload, excluding retransmits.
            nextFrame = Mathf.Max(nextFrame, Time.realtimeSinceStartup + jpg.Length / 250000f);
            int extra = metadata.HasValue ? FastBufferWriter.GetWriteSize<Projection>() : 0;
            using var writer = new FastBufferWriter(8 + extra + jpg.Length, Allocator.Temp);
            writer.WriteValueSafe(session);
            // Only Follow frames carry a projection. ACKs always use the positive sequence.
            sent++;
            writer.WriteValueSafe(metadata.HasValue ? -sent : sent);
            if (metadata.HasValue) writer.WriteValueSafe(metadata.Value);
            captureIds[sent % captureIds.Length] = captureId;
            writer.WriteBytesSafe(jpg);
            network.CustomMessagingManager.SendNamedMessage(Channel, peer, writer,
                NetworkDelivery.ReliableFragmentedSequenced);
        }

        void Receive(ulong sender, FastBufferReader reader)
        {
            int size = reader.Length - reader.Position - 8;
            if (sender != peer || size < 0) return;
            reader.ReadValueSafe(out int id);
            reader.ReadValueSafe(out int seq);
            if (host)
            {
                if (active && id == session && size == 0 && seq > acknowledged && seq <= sent)
                {
                    if (acknowledged == 0) OnSiteVideoFeed.Trace("Room preview acknowledged");
                    acknowledged = seq;
                    lastAck = Time.realtimeSinceStartup;
                }
                return;
            }
            Projection? metadata = null;
            if (seq < 0)
            {
                size -= FastBufferWriter.GetWriteSize<Projection>();
                if (size < 4 || seq == int.MinValue) return;
                reader.ReadValueSafe(out Projection view);
                if (view.session != id) return;
                metadata = view;
                seq = -seq;
            }
            // Signaling is processed in LateUpdate. Keep only the latest image in a burst.
            if (size < 4 || size > MaxBytes || id < session || (id == session && seq <= received)) return;
            queuedProjection = metadata;
            queued = new byte[size];
            reader.ReadBytesSafe(ref queued, size);
            queuedId = seq;
            queuedSession = id;
        }

        public void Decode()
        {
            // The press sampled this frame refers to the image rendered before this LateUpdate.
            DisplayedSequence = DisplayedProjection.HasValue ? received : 0;
            var jpg = queued;
            queued = null;
            if (!active || jpg == null || queuedSession != session || jpg[0] != 255 || jpg[1] != 216) return;
            if (!display) display = new Texture2D(2, 2, TextureFormat.RGB24, false);
            if (!display.LoadImage(jpg)) return;
            if (received == 0) OnSiteVideoFeed.Trace("Room preview displayed");
            received = queuedId;
            DisplayedProjection = queuedProjection;
            lastFrame = Time.realtimeSinceStartup;
            using var ack = new FastBufferWriter(8, Allocator.Temp);
            ack.WriteValueSafe(session);
            ack.WriteValueSafe(received);
            network.CustomMessagingManager.SendNamedMessage(Channel, peer, ack, NetworkDelivery.ReliableSequenced);
        }

        public void Stop()
        {
            queuedProjection = DisplayedProjection = null;
            DisplayedSequence = 0;
            active = false;
            queued = null;
            if (target) UnityEngine.Object.Destroy(target);
            if (cpu) UnityEngine.Object.Destroy(cpu);
            if (display) UnityEngine.Object.Destroy(display);
            target = null;
            cpu = display = null;
        }

        public void Dispose()
        {
            Stop();
            if (network && network.CustomMessagingManager != null)
                network.CustomMessagingManager.UnregisterNamedMessageHandler(Channel);
        }
    }
}
