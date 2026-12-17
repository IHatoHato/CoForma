using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Meta.XR;
using Unity.Collections;
using Unity.Netcode;
using Unity.WebRTC;
using UnityEngine;
using UnityEngine.Android;

namespace CoForma.MRUI
{
    // Room preview stays available independently of ICE until WebRTC is actually visible.
    [DisallowMultipleComponent, DefaultExecutionOrder(-10)]
    public sealed partial class OnSiteVideoFeed : MonoBehaviour
    {
        const string Channel = "CoForma.SiteView.WebRTC.v1";
        const string CameraPermission = OVRPermissionsRequester.PassthroughCameraAccessPermission;
        const int MaxSignal = 48000;
        internal readonly struct Quality
        {
            // Size is the transmitted frame. The lens is always opened at a native size.
            public readonly Vector2Int Size;
            public Vector2Int CaptureSize => Size == new Vector2Int(1600, 900) ||
                (Size.x == 1728 && (Size.y == 972 || Size.y == 1296)) ? new Vector2Int(1728, 1728) : Size;
            public bool CanUse60 => Allows60(Size);
            static bool Allows60(Vector2Int size) => size.x <= 1280 || size.y <= 972;
            public readonly int Fps, Mbps;
            public Quality(Vector2Int size, int fps, int mbps)
            {
                Size = size;
                Mbps = mbps;
                Fps = Allows60(size) ? fps : 30;
            }
        }
        internal static readonly Quality[] Presets = {
            new(new Vector2Int(1280, 960), 30, 10),
            new(new Vector2Int(1280, 1280), 30, 12),
            new(new Vector2Int(1280, 960), 60, 16),
            new(new Vector2Int(1728, 1728), 30, 20),
            new(new Vector2Int(1728, 972), 60, 20)
        };
        internal Quality Selected { get; private set; } = Presets[4];
        internal string VideoStats { get; private set; } = "";
        internal string CaptureInfo { get; private set; } = "";
        internal Vector2Int[] Resolutions { get; private set; } = Array.Empty<Vector2Int>();
        internal bool Supports(Vector2Int size) => Resolutions.Contains(size);
        internal bool CanConfigure => CanShare && !RoomOnly && phase != Phase.Permission;
        float reopenAt;
        string rtt = "";
        bool standardFallback;
        ulong BitrateCap => (ulong)Selected.Mbps * 1_000_000;
        enum Phase { Waiting, Stopped, Permission, Camera, Connecting, FirstFrame, Live, Room, Failed }
        [Serializable]
        sealed class Signal
        {
            public string kind, value, mid;
            public int session, line;
        }

        NetworkManager network;
        ulong peer;
        bool source, ready, remoteSet;
        int session;
        Phase phase;
        float deadline, nextHello, lastCapture, nextStats, lastDecode, nextLog;
        uint decoded;
        PassthroughCameraAccess cameraAccess;
        RenderTexture input;
        ulong receivedBytes;
        RTCRtpSender videoSender;
        bool confirmed;
        uint captures, previousFrames;
        ulong previousBytes;
        float sampleStart;
        Texture output;
        RTCPeerConnection pc;
        VideoStreamTrack video;
        RTCStatsReportAsyncOperation stats;
        readonly Queue<Signal> candidates = new();
        readonly Queue<Signal> inbox = new();
        string failure;
        int localIce, acceptedIce, rejectedIce;
        RoomVideoPreview preview;
        internal bool RoomOnly { get; private set; }
        internal bool UsingPreview => !source && !RtcVisible && preview?.Frame != null;
        bool RtcVisible => phase == Phase.Live && output && Time.realtimeSinceStartup - lastDecode < 3f;
        readonly HashSet<string> remoteAddresses = new();
        // Quest's logcat ring can roll over before a headset is plugged in.
        // Keep only state transitions and counts, never SDP, candidates or room codes.
        internal static void Trace(string message)
        {
            Debug.Log("[SiteView] " + message);
            try
            {
                var path = System.IO.Path.Combine(Application.persistentDataPath, "SiteView.log");
                var file = new System.IO.FileInfo(path);
                string line = $"{DateTime.UtcNow:O} {message}\n";
                if (file.Exists && file.Length >= 65536) System.IO.File.WriteAllText(path, line);
                else System.IO.File.AppendAllText(path, line);
            }
            catch (System.IO.IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        string Progress => $"session={session} phase={phase} remoteSet={remoteSet} localICE={localIce} acceptedICE={acceptedIce} rejectedICE={rejectedIce}";
        internal bool CanShare => network && source;
        internal bool ShareFailed => phase == Phase.Failed;
        internal bool Sharing => phase is Phase.Permission or Phase.Camera or Phase.Connecting or Phase.FirstFrame or Phase.Live or Phase.Room;
        public Texture FrameTexture => network && !source && Sharing ? (RtcVisible ? output : preview?.Frame) : null;
        public string Status => phase switch
        {
            Phase.Stopped => "等待现场端点击共享现场视角",
            Phase.Permission => "等待现场端授权头显摄像头",
            Phase.Camera => "正在打开现场摄像头",
            Phase.Connecting => "房间预览中，正在连接高清视频",
            Phase.Room => source ? (preview.HasAck ? "正在通过房间中继共享" : "等待远端确认中继画面") :
                FrameTexture ? "房间中继" : "正在接收房间中继画面",
            Phase.FirstFrame => decoded > 0 ? "已解码，等待画面显示" :
                receivedBytes > 0 ? "已收到视频，正在解码" : "已连接，等待视频数据",
            Phase.Live => source ? (standardFallback ? "已回退至标准画质" : "正在共享现场摄像头") : FrameTexture ? "Live" : "等待视频恢复",
            Phase.Failed => failure,
            _ => "正在连接现场端"
        };

        internal void Connect(NetworkManager manager, ulong peerId)
        {
            Disconnect();
            network = manager;
            peer = peerId;
            source = manager.IsHost;
            if (source) RefreshResolutions();
            if (!source) session = 0; // The host assigns IDs, including after a role change.
            phase = source ? Phase.Stopped : Phase.Waiting;
            nextHello = 0;
            network.CustomMessagingManager.RegisterNamedMessageHandler(Channel, Receive);
            network.CustomMessagingManager.RegisterNamedMessageHandler(ProjectionChannel, ReceiveProjection);
            preview = new RoomVideoPreview(manager, peerId);
            Trace(source ? "Room peer joined, on-site" : "Joined room, remote");
        }

        void RefreshResolutions()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(CameraPermission)) return;
            try
            {
                Resolutions = PassthroughCameraAccess.GetSupportedResolutions(PassthroughCameraAccess.CameraPositionType.Left)
                    .Where(s => s.x > 0 && s.y > 0 && s.x <= 1728 && s.y <= 1728)
                    .Distinct().OrderBy(s => s.x * s.y).ToArray();
            }
            catch (Exception e) { Debug.LogWarning("[SiteView] Camera capabilities: " + e.Message); }
            if (Resolutions.Length == 0) Resolutions = new[] { Presets[0].Size };
            if (Supports(Presets[3].Size))
            {
                Resolutions = Resolutions.Concat(new[] { new Vector2Int(1600, 900), Presets[4].Size,
                    new Vector2Int(1728, 1296) }).Distinct().OrderBy(s => s.x * s.y).ToArray();
            }
            else if (Selected.Size == Presets[4].Size && Supports(Presets[1].Size))
                Selected = Presets[1];
            if (!Supports(Selected.Size))
            {
                Selected = Supports(Presets[0].Size) ? Presets[0] : new Quality(Resolutions[0], 30, 10);
                standardFallback = true;
            }
#endif
        }

        internal void ApplyQuality(Quality choice)
        {
            if (!CanConfigure || !Supports(choice.Size)) return;
            standardFallback = false;
            bool sameCamera = choice.Size == Selected.Size && choice.Fps == Selected.Fps;
            Selected = choice;
            if (!Sharing) return;
            if (sameCamera && phase == Phase.Live && UpdateBitrate()) return;
            RestartCapture();
        }

        void RestartCapture()
        {
            CloseMedia();
            session++;
            phase = Phase.Permission;
            // Release the old camera before requesting a new stream on the same lens.
            reopenAt = Time.realtimeSinceStartup + .35f;
            deadline = reopenAt + 12f;
            Send("camera");
        }

        bool TryStandard()
        {
            if (!source || RoomOnly || standardFallback || !Supports(Presets[0].Size) ||
                (Selected.Size == Presets[0].Size && Selected.Fps == 30)) return false;
            Trace("Retrying at 1280x960 30 fps");
            Selected = Presets[0];
            standardFallback = true;
            RestartCapture();
            return true;
        }

        internal void ToggleRoomOnly()
        {
            if (!CanShare) return;
            RoomOnly = !RoomOnly;
            // Manual mode changes can change both the capture size and preview aspect ratio.
            if (Sharing && phase != Phase.Permission) RestartCapture();
        }

        // Keep the entire horizontal view and crop the top and bottom during format conversion.
        // Both WebRTC and the temporary room preview use the same source rectangle.
        static Vector2 ViewScale(Texture frame, Vector2Int outputSize)
        {
            float ratio = frame.width * (float)outputSize.y / (frame.height * (float)outputSize.x);
            return new Vector2(Mathf.Min(1f, 1f / ratio), Mathf.Min(1f, ratio));
        }

        internal static void CopyView(Texture frame, RenderTexture target, Vector2Int outputSize)
        {
            var scale = ViewScale(frame, outputSize);
            Graphics.Blit(frame, target, scale, (Vector2.one - scale) * .5f);
        }

        void StartVideo(Texture frame)
        {
            preview.Start(session);
            phase = Phase.Room;
            Send("begin", RoomOnly ? "room" : null);
            if (RoomOnly) return;
            phase = Phase.Connecting;
            if (!input)
            {
                var format = WebRTC.GetSupportedGraphicsFormat(SystemInfo.graphicsDeviceType);
                input = new RenderTexture(Selected.Size.x, Selected.Size.y, 0, format)
                    { name = "Site WebRTC input", useMipMap = false };
                if (!input.Create()) throw new InvalidOperationException("Video texture creation failed");
            }
            CopyVideo(frame, 0);
            BeginPeer();
        }

        void UseRoom(string reason, bool notify = true)
        {
            if (phase == Phase.Room) return;
            Trace($"Using room preview: {reason} {Progress}");
            CloseTransport();
            phase = Phase.Room;
            preview.Start(session);
            if (notify) Send("room");
        }

        internal void ToggleShare()
        {
            if (!CanShare) return;
            CloseMedia();
            session++;
            if (Sharing)
            {
                phase = Phase.Stopped;
                Send("stop");
                return;
            }
            try
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                if (!PassthroughCameraAccess.IsSupported)
                {
                    Fail("当前设备不支持现场摄像头");
                    return;
                }
                phase = Phase.Permission;
                reopenAt = 0;
                Send("start");
                deadline = Time.realtimeSinceStartup + 45f;
                if (!Permission.HasUserAuthorizedPermission(CameraPermission))
                {
                    int current = session;
                    var callbacks = new PermissionCallbacks();
                    callbacks.PermissionDenied += _ =>
                    {
                        if (network && session == current && phase == Phase.Permission)
                            Fail("请在系统设置中允许头显摄像头");
                    };
                    Permission.RequestUserPermission(CameraPermission, callbacks);
                }
#else
                Fail("请使用 Quest 真机共享现场");
#endif
            }
            catch (Exception e) { Fail("摄像头授权失败", e); }
        }

        void OpenCamera(float now)
        {
            RefreshResolutions();
            var settings = RoomOnly ? Presets[0] : Selected;
            var obj = new GameObject("WebRTC site camera");
            obj.SetActive(false);
            obj.transform.SetParent(transform, false);
            cameraAccess = obj.AddComponent<PassthroughCameraAccess>();
            cameraAccess.enabled = false;
            cameraAccess.CameraPosition = PassthroughCameraAccess.CameraPositionType.Left;
            cameraAccess.RequestedResolution = settings.CaptureSize;
            cameraAccess.MaxFramerate = settings.Fps;
            cameraAccess.enabled = true;
            obj.SetActive(true);
            phase = Phase.Camera;
            deadline = now + 12f;
            Send("camera");
        }

        void LateUpdate()
        {
            if (!network) return;
            try
            {
                while (inbox.Count > 0) Handle(inbox.Dequeue());
                float now = Time.realtimeSinceStartup;
                // The host's start/camera message can arrive before our first LateUpdate.
                // Keep announcing readiness until acknowledged, even during camera startup.
                if (!source && !ready && now >= nextHello)
                {
                    nextHello = now + 2f;
                    Send("hello");
                }
                if (!Sharing) return;
                if (source) CheckPreview(now);
                if (!source) preview.Decode();
                if (source && phase == Phase.Permission && now >= reopenAt && Permission.HasUserAuthorizedPermission(CameraPermission))
                    OpenCamera(now);
                if (cameraAccess && cameraAccess.IsPlaying && cameraAccess.IsUpdatedThisFrame)
                {
                    var frame = cameraAccess.GetTexture();
                    if (frame && ready)
                    {
                        bool first = phase == Phase.Camera;
                        lastCapture = now;
                        captures++;
                        if (first)
                        {
                            CaptureInfo = $"采集 {frame.width}×{frame.height}   上限 {cameraAccess.MaxFramerate} FPS";
                            Trace($"Camera {frame.width}x{frame.height} output={(RoomOnly ? Presets[0].Size : Selected.Size)} roomOnly={RoomOnly} max {cameraAccess.MaxFramerate} fps");
                            StartVideo(frame);
                        }
                        var size = RoomOnly ? Presets[0].Size : Selected.Size;
                        int captureId = UpdateMarkCamera(frame, now, size, out var metadata);
                        if (!first && input && pc != null) CopyVideo(frame, captureId);
                        if (!confirmed) preview.Capture(frame, now, size, captureId, metadata);
                    }
                }
                if (source && phase != Phase.Camera && phase != Phase.Permission && now - lastCapture > 6f)
                {
                    Fail("现场摄像头中断，请重新共享");
                    return;
                }
                if (pc != null)
                {
                    var state = pc.ConnectionState;
                    if (state == RTCPeerConnectionState.Failed)
                    {
                        Fail("WebRTC 传输连接失败");
                        return;
                    }
                    if (state == RTCPeerConnectionState.Disconnected && phase != Phase.Connecting)
                    {
                        UseRoom("WebRTC disconnected");
                        return;
                    }
                    if (state == RTCPeerConnectionState.Connected && phase == Phase.Connecting)
                    {
                        phase = Phase.FirstFrame;
                        deadline = now + 12f;
                    }
                    if (state == RTCPeerConnectionState.Connected)
                    {
                        CheckFrames(now);
                        if (phase == Phase.FirstFrame && (source ? confirmed : output != null))
                        {
                            phase = Phase.Live;
                            if (!confirmed)
                            {
                                confirmed = true;
                                Send("shown");
                            }
                        }
                    }
                }
                if (Sharing && phase != Phase.Live && phase != Phase.Room && now > deadline)
                    Fail(phase switch
                    {
                        Phase.Permission => "摄像头授权超时，请重新共享",
                        Phase.Camera when source && !ready => "等待远端视频就绪超时",
                        Phase.Camera => "摄像头未就绪，请重新共享",
                        Phase.FirstFrame when decoded > 0 => "视频已解码，显示纹理未就绪",
                        Phase.FirstFrame when receivedBytes > 0 => "视频已收到，首帧解码超时",
                        Phase.FirstFrame => "WebRTC 已连接，未收到视频数据",
                        _ when !remoteSet => "视频协商超时，未完成参数交换",
                        _ when remoteAddresses.Count == 0 => "未收到远端视频连接地址",
                        _ => "视频直连超时，未建立传输通道"
                    });
            }
            catch (Exception e) { Fail("视频初始化失败，请重新共享", e); }
        }

        void LogRate(float now, uint width, uint height, uint frames, ulong bytes)
        {
            if (sampleStart > 0 && frames >= previousFrames && bytes >= previousBytes)
            {
                float seconds = Mathf.Max(.01f, now - sampleStart);
                if (source && cameraAccess) CaptureInfo = $"采集 {cameraAccess.CurrentResolution.x}×{cameraAccess.CurrentResolution.y}   {captures / seconds:F1} FPS";
                string stage = source ? "编码" : "解码";
                VideoStats = $"{stage} {width}×{height}   {(frames - previousFrames) / seconds:F1} FPS   {(bytes - previousBytes) * 8e-6 / seconds:F2} Mbps{rtt}";
                Debug.Log($"[SiteView] {CaptureInfo} {VideoStats}");
            }
            captures = 0;
            previousFrames = frames;
            previousBytes = bytes;
            sampleStart = now;
            nextLog = now + 2f;
        }

        // OnVideoReceived fires on texture creation/resize, not for each decoded frame.
        void CheckFrames(float now)
        {
            if (stats == null && now >= nextStats)
            {
                stats = pc.GetStats();
                nextStats = now + 1f;
            }
            if (stats != null && stats.IsDone)
            {
                using var report = stats.Value;
                stats = null;
                if (report != null)
                {
                    rtt = "";
                    // The transport report may omit the selected pair on some Android builds.
                    try
                    {
                        foreach (var item in report.Stats.Values)
                            if (item is RTCTransportStats transport && !string.IsNullOrEmpty(transport.selectedCandidatePairId) &&
                                report.Stats.TryGetValue(transport.selectedCandidatePairId, out var selected) &&
                                selected is RTCIceCandidatePairStats pair && pair.currentRoundTripTime > 0)
                                rtt = $"   RTT {pair.currentRoundTripTime * 1000:F0} ms";
                    }
                    catch (KeyNotFoundException) { rtt = ""; }
                    foreach (var item in report.Stats.Values)
                        if (item is RTCOutboundRTPStreamStats sent && source && now >= nextLog)
                        {
                            LogRate(now, sent.frameWidth, sent.frameHeight, sent.framesEncoded, sent.bytesSent);
                        }
                        else if (item is RTCInboundRTPStreamStats inbound && !source)
                        {
                            receivedBytes = inbound.bytesReceived;
                            if (inbound.framesDecoded != decoded)
                            {
                                decoded = inbound.framesDecoded;
                                lastDecode = now;
                            }
                            if (now >= nextLog)
                            {
                                LogRate(now, inbound.frameWidth, inbound.frameHeight, decoded, inbound.bytesReceived);
                            }
                        }
                }
            }
            if (!source && output && now - lastDecode > 3f) UseRoom("Video stalled");
        }

        [Serializable]
        sealed class TurnConfig
        {
            public string[] urls = Array.Empty<string>();
            public string username = "";
            public string credential = "";
        }

        // Provision short-lived TURN credentials separately from the APK, on either headset.
        // Never log addresses or credentials. Re-read when starting a new peer.
        static RTCIceServer[] ReadServers()
        {
            var stun = new RTCIceServer
                { urls = new[] { "stun:stun.cloudflare.com:3478", "stun:stun.l.google.com:19302" } };
            var path = System.IO.Path.Combine(Application.persistentDataPath, "SiteTurn.json");
            if (System.IO.File.Exists(path))
            {
                try
                {
                    var turn = JsonUtility.FromJson<TurnConfig>(System.IO.File.ReadAllText(path));
                    if (turn?.urls != null && turn.urls.Length > 0 &&
                        turn.urls.All(s => !string.IsNullOrEmpty(s) && (s.StartsWith("turn:") || s.StartsWith("turns:"))) &&
                        !string.IsNullOrEmpty(turn.username) && !string.IsNullOrEmpty(turn.credential))
                    {
                        Trace("TURN configuration loaded");
                        return new[] { stun, new RTCIceServer { urls = turn.urls, username = turn.username,
                            credential = turn.credential, credentialType = RTCIceCredentialType.Password } };
                    }
                }
                catch (Exception) { /* Optional provisioning must not disable the room preview. */ }
                Trace("Invalid TURN configuration ignored");
            }
            return new[] { stun };
        }

        void BeginPeer()
        {
            phase = Phase.Connecting;
            deadline = Time.realtimeSinceStartup + 18f;
            var config = new RTCConfiguration
            {
                iceTransportPolicy = RTCIceTransportPolicy.All,
                iceServers = ReadServers()
            };
            var connection = pc = new RTCPeerConnection(ref config);
            connection.OnIceCandidate = ice =>
            {
                if (pc != connection || ice == null || string.IsNullOrEmpty(ice.Candidate)) return;
                localIce++;
                Send("ice", ice.Candidate, ice.SdpMid, ice.SdpMLineIndex ?? 0);
                Trace($"Local candidate {RouteType(ice.Candidate)} {Progress}");
            };
            connection.OnConnectionStateChange = state =>
            {
                if (pc == connection) Trace($"WebRTC {state} {Progress}");
            };
            connection.OnIceConnectionChange = state =>
            {
                if (pc == connection) Trace($"ICE {state} {Progress}");
            };
            connection.OnIceGatheringStateChange = state =>
            {
                if (pc == connection) Trace($"Gathering {state} {Progress}");
            };
            StartCoroutine(WebRTC.Update());
            if (source)
            {
                video = new VideoStreamTrack(input);
                var transceiver = connection.AddTransceiver(video, new RTCRtpTransceiverInit
                {
                    direction = RTCRtpTransceiverDirection.SendOnly,
                    sendEncodings = new[] { new RTCRtpEncodingParameters
                        { active = true, maxBitrate = Math.Min(BitrateCap, 6_000_000UL), maxFramerate = (uint)Selected.Fps } }
                });
                videoSender = transceiver.Sender;
                var codecs = RTCRtpSender.GetCapabilities(TrackKind.Video).codecs;
                if (codecs != null && codecs.Length > 0)
                {
                    var preferred = codecs.OrderByDescending(c =>
                        string.Equals(c.mimeType, "video/H264", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (transceiver.SetCodecPreferences(preferred) != RTCErrorType.None)
                        Debug.LogWarning("[SiteView] Using default video codec order");
                }
                StartCoroutine(Guard(Negotiate(null)));
            }
            else
            {
                connection.OnTrack = evt =>
                {
                    if (pc != connection || evt.Track is not VideoStreamTrack track) return;
                    video = track;
                    track.OnVideoReceived += texture =>
                    {
                        if (pc != connection) return;
                        output = texture;
                        lastDecode = Time.realtimeSinceStartup;
                    };
                };
            }
        }

        IEnumerator Guard(IEnumerator operation)
        {
            while (true)
            {
                bool more;
                try { more = operation.MoveNext(); }
                catch (Exception e) { Fail("视频协商失败，请重新共享", e); yield break; }
                if (!more) yield break;
                yield return operation.Current;
            }
        }

        IEnumerator Negotiate(string sdp)
        {
            if (sdp != null)
            {
                var remote = new RTCSessionDescription { type = source ? RTCSdpType.Answer : RTCSdpType.Offer, sdp = sdp };
                var apply = pc.SetRemoteDescription(ref remote);
                yield return apply;
                if (apply.IsError) throw new InvalidOperationException(apply.Error.message);
                remoteSet = true;
                foreach (string line in sdp.Split('\n'))
                    if (line.StartsWith("a=candidate:", StringComparison.Ordinal))
                        remoteAddresses.Add(line.Substring(2).TrimEnd());
                Trace($"Applied {remote.type} bundled={remoteAddresses.Count} {Progress}");
                while (candidates.Count > 0) AddCandidate(candidates.Dequeue());
                if (source) yield break;
            }
            var create = source ? pc.CreateOffer() : pc.CreateAnswer();
            yield return create;
            if (create.IsError) throw new InvalidOperationException(create.Error.message);
            var local = create.Desc;
            var set = pc.SetLocalDescription(ref local);
            yield return set;
            if (set.IsError) throw new InvalidOperationException(set.Error.message);
            // Include already gathered routes in SDP as well as trickling later candidates.
            // A slow STUN server must not block the initial exchange.
            float until = Time.realtimeSinceStartup + .35f;
            while (pc.GatheringState != RTCIceGatheringState.Complete && Time.realtimeSinceStartup < until)
                yield return null;
            Send(source ? "offer" : "answer", pc.LocalDescription.sdp);
            Trace($"Sent {local.type} {Progress}");
        }

        static string RouteType(string candidate)
        {
            if (candidate.Contains(" typ srflx")) return "srflx";
            if (candidate.Contains(" typ host")) return "host";
            if (candidate.Contains(" typ relay")) return "relay";
            return "other";
        }

        void AddCandidate(Signal message)
        {
            if (remoteAddresses.Contains(message.value)) return;
            using var ice = new RTCIceCandidate(new RTCIceCandidateInit
                { candidate = message.value, sdpMid = message.mid, sdpMLineIndex = message.line });
            if (pc.AddIceCandidate(ice))
            {
                remoteAddresses.Add(message.value);
                acceptedIce++;
            }
            else rejectedIce++;
            Trace($"Remote candidate {RouteType(message.value)} {Progress}");
        }

        void Send(string kind, string value = null, string mid = null, int line = 0)
        {
            if (!network || !network.IsListening || network.CustomMessagingManager == null) return;
            var message = new Signal { kind = kind, session = session, value = value, mid = mid, line = line };
            var json = JsonUtility.ToJson(message);
            int size = FastBufferWriter.GetWriteSize(json);
            if (size > MaxSignal) throw new InvalidOperationException("Oversized WebRTC signal");
            using var writer = new FastBufferWriter(size, Allocator.Temp);
            writer.WriteValueSafe(json);
            network.CustomMessagingManager.SendNamedMessage(Channel, peer, writer,
                NetworkDelivery.ReliableFragmentedSequenced);
        }

        void Receive(ulong sender, FastBufferReader reader)
        {
            if (sender != peer || reader.Length > MaxSignal || inbox.Count >= 128) return;
            reader.ReadValueSafe(out string json);
            var message = JsonUtility.FromJson<Signal>(json);
            if (message != null) inbox.Enqueue(message);
        }

        void Handle(Signal message)
        {
            if (source && message.kind == "hello")
            {
                ready = true;
                Send("ready");
                if (pc == null && phase != Phase.Room)
                    Send(phase switch {
                        Phase.Permission => "start", Phase.Camera => "camera",
                        Phase.Failed => "failed", _ => "stop"
                    });
                return;
            }
            if (!source && message.kind == "ready")
            {
                ready = true;
                return;
            }
            if (!source && message.session >= session)
            {
                switch (message.kind)
                {
                    case "start":
                    case "camera":
                    case "begin":
                    case "stop":
                        CloseMedia();
                        session = message.session;
                        phase = message.kind switch {
                            "start" => Phase.Permission, "camera" => Phase.Camera,
                            "begin" => Phase.Connecting, _ => Phase.Stopped
                        };
                        deadline = Time.realtimeSinceStartup + 55f;
                        if (message.kind == "begin")
                        {
                            ready = true;
                            preview.Start(session);
                            if (message.value == "room") phase = Phase.Room;
                            else BeginPeer();
                        }
                        return;
                    case "failed":
                        session = message.session;
                        break;
                }
            }
            if (message.session != session) return;
            if (HandleMark(message)) return;
            if (message.kind == "room" && phase is Phase.Connecting or Phase.FirstFrame or Phase.Live)
            {
                if (phase == Phase.FirstFrame && TryStandard()) return;
                UseRoom("Peer selected room preview", false);
                return;
            }
            if (message.kind == "failed" && (!source || Sharing))
            {
                Trace($"Peer reported failure {Progress}");
                CloseMedia();
                phase = Phase.Failed;
                failure = !string.IsNullOrEmpty(message.value) && message.value.Length <= 48
                    ? message.value : source ? "远程视频连接失败，请重试" : "现场共享失败，请现场端重试";
                return;
            }
            if (pc == null) return;
            if (source && message.kind == "shown" && !confirmed)
            {
                confirmed = true;
                UpdateBitrate();
                return;
            }
            if (message.kind == (source ? "answer" : "offer") && !remoteSet && !string.IsNullOrEmpty(message.value))
                StartCoroutine(Guard(Negotiate(message.value)));
            else if (message.kind == "ice")
            {
                if (remoteSet) AddCandidate(message);
                else if (candidates.Count < 64) candidates.Enqueue(message);
            }
        }

        bool UpdateBitrate()
        {
            try
            {
                var parameters = videoSender.GetParameters();
                foreach (var encoding in parameters.encodings) encoding.maxBitrate = BitrateCap;
                var result = videoSender.SetParameters(parameters);
                Trace($"Bitrate cap {Selected.Mbps} Mbps: {result.errorType}");
                return result.errorType == RTCErrorType.None;
            }
            catch (Exception e) { Debug.LogWarning("[SiteView] Keeping startup bitrate: " + e.Message); }
            return false;
        }

        void Fail(string reason, Exception error = null)
        {
            if ((phase == Phase.FirstFrame || (phase == Phase.Camera && ready)) && TryStandard()) return;
            if ((phase is Phase.Connecting or Phase.FirstFrame or Phase.Live) &&
                (!source || (cameraAccess && Time.realtimeSinceStartup - lastCapture <= 6f)))
            {
                UseRoom(reason);
                return;
            }
            Trace($"Failure {reason} {Progress}");
            Debug.LogWarning($"[SiteView] {reason} {error}");
            phase = Phase.Failed;
            failure = reason;
            CloseMedia();
            Send("failed", reason);
        }

        void CloseTransport()
        {
            VideoStats = "";
            if (pc != null) Trace($"Closing {Progress}");
            localIce = acceptedIce = rejectedIce = 0;
            StopAllCoroutines();
            candidates.Clear();
            remoteAddresses.Clear();
            remoteSet = false;
            output = null;
            decoded = 0;
            nextStats = nextLog = 0;
            if (stats != null && stats.IsDone) stats.Value?.Dispose();
            stats = null;
            var connection = pc;
            pc = null;
            connection?.Dispose();
            video?.Dispose();
            video = null;
            receivedBytes = 0;
            videoSender = null;
            confirmed = false;
            captures = 0;
            sampleStart = 0;
        }

        void CloseMedia()
        {
            ResetMarking();
            CaptureInfo = "";
            CloseTransport();
            preview?.Stop();
            if (cameraAccess)
            {
                cameraAccess.gameObject.SetActive(false);
                Destroy(cameraAccess.gameObject);
                cameraAccess = null;
            }
            if (input)
            {
                if (stampMaterial) Destroy(stampMaterial);
                stampMaterial = null;
                input.Release();
                Destroy(input);
                input = null;
            }
        }

        void OnApplicationPause(bool paused)
        {
            if (paused && CanShare && Sharing && phase != Phase.Permission) ToggleShare();
        }

        internal void Disconnect()
        {
            preview?.Dispose();
            preview = null;
            if (network && network.CustomMessagingManager != null)
            {
                network.CustomMessagingManager.UnregisterNamedMessageHandler(Channel);
                network.CustomMessagingManager.UnregisterNamedMessageHandler(ProjectionChannel);
            }
            network = null;
            ready = false;
            session++;
            phase = Phase.Waiting;
            inbox.Clear();
            CloseMedia();
        }

        void OnDestroy() => Disconnect();
    }
}

