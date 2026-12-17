using UnityEngine;
using Unity.Collections;
using Unity.Netcode;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace CoForma.MRUI
{
    internal sealed class RoomComms : MonoBehaviour
    {
        const string Voice = "CoForma.Call1", Rays = "CoForma.Ray1";
        const int Rate = 16000, Frame = 320;
        NetworkManager net;
        CollaborationAvatar avatar;
        ulong peer;
        AudioSource speaker;
        AudioClip mic;
        string device;
        int cursor, seq, last, read, count;
        readonly float[] ring = new float[Rate];
        readonly float[] samples = new float[Frame];
        readonly byte[] pcm = new byte[Frame*2];
        bool enabledMic, playing, failed;
        int generation;
        RemoteFollowMock note;
        float nextRay, heard;
        float micStarted;
        ControllerRayPointer[] pointers;
        readonly LineRenderer[] lines = new LineRenderer[2];
        readonly Transform[] tips = new Transform[2];
        readonly Vector3[] from = new Vector3[2], to = new Vector3[2];
        readonly float[] until = new float[2];
        internal bool Connected => net && net.IsListening && !net.ShutdownInProgress;
        internal string Caption => !enabledMic ? (failed ? "重试麦克风" : "开启麦克风") :
            note && note.Recording ? "留言中·通话静音" : "关闭麦克风";

        internal void Connect(NetworkManager network, ulong id, CollaborationAvatar peerAvatar)
        {
            Disconnect();
            net = network;
            avatar = peerAvatar;
            peer = id;
            net.CustomMessagingManager.RegisterNamedMessageHandler(Voice, ReceiveVoice);
            net.CustomMessagingManager.RegisterNamedMessageHandler(Rays, ReceiveRay);
            pointers = FindObjectsByType<ControllerRayPointer>();
            note = FindAnyObjectByType<RemoteFollowMock>();
            var eye = SessionRoleManager.Instance.eye;
            if (eye && !FindAnyObjectByType<AudioListener>() && !eye.TryGetComponent<AudioListener>(out _))
                eye.gameObject.AddComponent<AudioListener>();
            if (!speaker)
            {
                speaker = gameObject.AddComponent<AudioSource>();
                speaker.playOnAwake = false;
                speaker.loop = true;
                speaker.spatialBlend = 0;
                speaker.clip = AudioClip.Create("Room voice", Rate, 1, Rate, true, Read);
            }
            speaker.Play();
        }

        internal void Disconnect()
        {
            generation++;
            if (net && net.CustomMessagingManager != null)
            {
                net.CustomMessagingManager.UnregisterNamedMessageHandler(Voice);
                net.CustomMessagingManager.UnregisterNamedMessageHandler(Rays);
            }
            net = null;
            avatar = null;
            enabledMic = failed = false;
            StopMic();
            if (speaker) speaker.Stop();
            lock (ring) { count = 0; playing = false; }
            last = seq = 0;
            for (int i=0;i<2;i++)
            {
                until[i] = 0;
                if (lines[i]) lines[i].gameObject.SetActive(false);
            }
        }

        void OnDestroy()
        {
            Disconnect();
            if (speaker) Destroy(speaker.clip);
            foreach (var line in lines) if (line) Destroy(line.gameObject);
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) { enabledMic = false; StopMic(); }
        }

        internal static void PauseForNote(RemoteFollowMock owner)
        {
            var call = FindAnyObjectByType<RoomComms>();
            if (!call) return;
            call.note = owner;
            call.StopMic();
        }

        internal void Toggle()
        {
            if (!Connected) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!enabledMic && !Permission.HasUserAuthorizedPermission(Permission.Microphone))
            {
                var session = net;
                var id = peer;
                int request = ++generation;
                var callbacks = new PermissionCallbacks();
                callbacks.PermissionGranted += _ =>
                {
                    if (!this || !Connected || net != session || peer != id || generation != request) return;
                    enabledMic = true;
                    failed = false;
                };
                Permission.RequestUserPermission(Permission.Microphone, callbacks);
                failed = true;
                return;
            }
#endif
            enabledMic = !enabledMic;
            failed = false;
            if (!enabledMic) StopMic();
        }

        void StopMic()
        {
            if (!mic) return;
            Microphone.End(device);
            Destroy(mic);
            mic = null;
        }

        void Capture()
        {
            if (!enabledMic || (note && note.Recording)) return;
            if (!mic)
            {
                try
                {
                    device = Microphone.devices[0];
                    mic = Microphone.Start(device, true, 1, Rate);
                    micStarted = Time.unscaledTime;
                    cursor = 0;
                    if (mic && mic.channels == 1 && mic.frequency == Rate) return;
                }
                catch (System.Exception e) { Debug.LogWarning(e.Message); }
                StopMic();
                failed = true;
                enabledMic = false;
                return;
            }
            if (Time.unscaledTime-micStarted > 1 && !Microphone.IsRecording(device))
            {
                StopMic();
                failed = true;
                enabledMic = false;
                return;
            }
            int position = Microphone.GetPosition(device);
            if (position < 0) return;
            int pending = (position - cursor + Rate) % Rate;
            if (pending > Frame*4) { cursor = (cursor + pending - Frame) % Rate; pending = Frame; }
            while (pending >= Frame)
            {
                if (!mic.GetData(samples, cursor)) break;
                pending -= Frame;
                cursor = (cursor + Frame) % Rate;
                for (int i=0;i<Frame;i++)
                {
                    short value = (short)(Mathf.Clamp(samples[i], -1, 1)*32767);
                    pcm[i*2] = (byte)value;
                    pcm[i*2+1] = (byte)(value >> 8);
                }
                using var w = new FastBufferWriter(4+pcm.Length, Allocator.Temp);
                w.WriteValueSafe(++seq);
                w.WriteBytesSafe(pcm);
                net.CustomMessagingManager.SendNamedMessage(Voice, peer, w, NetworkDelivery.Unreliable);
            }
        }

        void ReceiveVoice(ulong sender, FastBufferReader r)
        {
            if (sender != peer || r.Length-r.Position != 4+pcm.Length) return;
            r.ReadValueSafe(out int n);
            if (n <= last) return;
            r.ReadBytesSafe(ref pcmIn, pcmIn.Length);
            lock (ring)
            {
                if (Time.unscaledTime-heard > .3f || count > Frame*9) { playing = false; count = 0; }
                if (count > 0 && n == last+2)
                    for (int i=0;i<Frame;i++) ring[(read+count++)%Rate] = 0;
                for (int i=0;i<Frame;i++)
                    ring[(read+count++)%Rate] = (short)(pcmIn[2*i] | pcmIn[2*i+1]<<8)/32768f;
            }
            last = n;
            heard = Time.unscaledTime;
        }
        byte[] pcmIn = new byte[Frame*2];

        void Read(float[] data)
        {
            lock (ring)
            {
                if (!playing && count >= Frame*3) playing = true;
                int take = playing ? System.Math.Min(count,data.Length) : 0;
                for (int i=0;i<take;i++) data[i] = ring[(read+i)%Rate];
                System.Array.Clear(data,take,data.Length-take);
                read = (read+take)%Rate;
                count -= take;
                if (take < data.Length) playing = false;
            }
        }

        void ReceiveRay(ulong sender, FastBufferReader r)
        {
            if (sender != peer || r.Length-r.Position != 28) return;
            r.ReadValueSafe(out int i);
            r.ReadValueSafe(out Vector3 a);
            r.ReadValueSafe(out Vector3 b);
            if ((uint)i >= 2 || !(a.sqrMagnitude < 1e6f && b.sqrMagnitude < 1e6f)) return;
            from[i] = a; to[i] = b; until[i] = Time.unscaledTime+.22f;
        }

        void LateUpdate()
        {
            if (!Connected) return;
            Capture();
            var roles = SessionRoleManager.Instance;
            bool visible = roles && roles.LocatedInHall;
            bool showPeer = visible && avatar.TryGetPeerHeadInHall(out _);
            for (int i=0;i<2;i++)
            {
                if (!showPeer) until[i] = 0;
                bool show = showPeer && until[i]>Time.unscaledTime;
                if (show && !lines[i]) MakeLine(i);
                if (!lines[i]) continue;
                lines[i].gameObject.SetActive(show);
                if (!show) continue;
                lines[i].SetPosition(0,roles.worldModel.TransformPoint(from[i]));
                lines[i].SetPosition(1,tips[i].position = roles.worldModel.TransformPoint(to[i]));
            }
            if (!visible || Time.unscaledTime < nextRay) return;
            nextRay = Time.unscaledTime+.05f;
            foreach (var p in pointers)
            {
                if (!p || !p.isActiveAndEnabled || !p.IsActive ||
                    (p.Hovered && !(p.Hovered is WallPoint) && !(p.Hovered is RestorationColumn))) continue;
                using var w = new FastBufferWriter(28,Allocator.Temp);
                w.WriteValueSafe((int)p.hand);
                w.WriteValueSafe(roles.worldModel.InverseTransformPoint(p.CurrentRay.origin));
                w.WriteValueSafe(roles.worldModel.InverseTransformPoint(p.WorldTip));
                net.CustomMessagingManager.SendNamedMessage(Rays,peer,w,NetworkDelivery.Unreliable);
            }
        }

        void MakeLine(int i)
        {
            foreach (var p in pointers)
            {
                if (!p || !p.line) continue;
                var line = lines[i] = new GameObject("Peer pointer").AddComponent<LineRenderer>();
                line.sharedMaterial = p.line.sharedMaterial;
                line.positionCount = 2;
                line.widthMultiplier = .004f;
                line.startColor = line.endColor = Color.cyan;
                var tip = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                tip.GetComponent<Collider>().enabled = false;
                tip.GetComponent<Renderer>().sharedMaterial = p.line.sharedMaterial;
                tips[i] = tip.transform;
                tips[i].SetParent(line.transform,false);
                tips[i].localScale = Vector3.one*.028f;
                break;
            }
        }
    }
}
