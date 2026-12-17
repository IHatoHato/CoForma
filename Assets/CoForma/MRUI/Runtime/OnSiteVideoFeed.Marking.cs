using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

namespace CoForma.MRUI
{
    public sealed partial class OnSiteVideoFeed
    {
        const string ProjectionChannel = "CoForma.SiteProjection.v1";

        // The overlay may be newer than the video. Never use it as the placement pose.
        internal struct Projection : INetworkSerializeByMemcpy
        {
            public int session;
            public Matrix4x4 hallToCamera;
            public Vector2 center, focal;
        }

        [System.Serializable]
        struct Mark
        {
            public Vector2 uv;
            public int previewSequence;
            public int frameWord;
        }

        struct Capture
        {
            public int id;
            public float time;
            public Pose pose;
            public Vector2 scale;
        }

        readonly Capture[] history = new Capture[180];
        Projection projection;
        bool peerFollowing;
        int nextRequest, localRequest, peerRequest, captureCounter, firstValid;
        Material stampMaterial;
        float previewDeadline, projectionUntil, nextProjection;
        WallPoint peerPreview;
        internal Vector3? LockedPosition { get; private set; }
        Matrix4x4 lastHall;
        Transform trackingSpace;
        internal string MarkResult { get; private set; }
        internal bool CanMark => FrameTexture && (UsingPreview
            ? preview.DisplayedProjection.HasValue && preview.DisplayedSequence > 0
            : Time.realtimeSinceStartup < projectionUntil);

        internal void SetFollowing(bool active)
        {
            if (source || !network || !Sharing) return;
            projectionUntil = 0;
            Send(active ? "follow" : "unfollow");
        }

        internal void BeginMark(Vector2 uv)
        {
            if (!CanMark) return;
            localRequest = ++nextRequest;
            MarkResult = null;
            LockedPosition = null;
            int request = localRequest;
            if (UsingPreview)
            {
                var mark = new Mark { uv = uv, previewSequence = preview.DisplayedSequence };
                Send("markLock", JsonUtility.ToJson(mark), line: request);
                return;
            }
            ReadFrameWord(output, word =>
            {
                if (!this || request != localRequest) return;
                if (word < 0)
                {
                    MarkResult = "Frame unavailable. Try Relay mode.";
                    return;
                }
                var mark = new Mark { uv = uv, frameWord = word };
                Send("markLock", JsonUtility.ToJson(mark), line: request);
            });
        }

        internal void ConfirmMark()
        {
            if (localRequest > 0 && LockedPosition.HasValue)
                Send("markConfirm", line: localRequest);
        }

        internal void ClearMark()
        {
            if (localRequest > 0 && MarkResult == null && network && Sharing)
                Send("markCancel", line: localRequest);
            localRequest = 0;
            LockedPosition = null;
            MarkResult = null;
        }

        void ResetMarking()
        {
            ClearMark();
            peerFollowing = false;
            InvalidateCaptures();
            projectionUntil = nextProjection = 0;
        }

        bool HandleMark(Signal message)
        {
            if (source && Sharing && (message.kind == "follow" || message.kind == "unfollow"))
            {
                peerFollowing = message.kind == "follow";
                InvalidateCaptures();
                return true;
            }
            if (message.line <= 0) return false;
            if (!source && message.kind == "markLocked")
            {
                if (message.line == localRequest && MarkResult == null)
                    LockedPosition = JsonUtility.FromJson<Vector3>(message.value);
                return true;
            }
            if (!source && message.kind == "markResult")
            {
                if (message.line == localRequest) MarkResult = message.value;
                return true;
            }
            if (!source || !Sharing || !peerFollowing) return false;
            if (message.kind == "markCancel")
            {
                if (message.line == peerRequest) DiscardPreview();
                return true;
            }
            var roles = SessionRoleManager.Instance;
            if (message.kind == "markConfirm")
            {
                if (peerRequest != message.line) return true;
                string name = null;
                if (CameraAligned(roles) && roles.worldModel.localToWorldMatrix == lastHall &&
                    Time.realtimeSinceStartup < previewDeadline)
                    name = roles.wallPoints.CommitCameraPoint(peerPreview);
                if (name != null) peerPreview = null;
                DiscardPreview();
                Send("markResult", name == null ? "View changed. Try again." : name + " shared", line: message.line);
                return true;
            }
            if (message.kind != "markLock") return false;
            DiscardPreview();
            Mark mark;
            try { mark = JsonUtility.FromJson<Mark>(message.value); }
            catch (System.ArgumentException) { return true; }
            Vector2 uv = mark.uv;
            if (!(uv.x >= 0 && uv.x <= 1 && uv.y >= 0 && uv.y <= 1)) return true;
            if (!CameraAligned(roles) || roles.worldModel.localToWorldMatrix != lastHall ||
                !cameraAccess || !cameraAccess.IsPlaying ||
                !TryMatch(mark, out var capture))
            {
                Send("markResult", "Could not match the view. Try again.", line: message.line);
                return true;
            }
            var sensor = Vector2.one * .5f + Vector2.Scale(uv - Vector2.one * .5f, capture.scale);
            var ray = cameraAccess.ViewportPointToRay(sensor, capture.pose);
            peerPreview = roles.wallPoints.PreviewFromCamera(ray, out var position);
            // Small gaps between model colliders should not require a second hold.
            // Only retry a miss, with the same captured pose and a real surface hit.
            for (int i = 0; !peerPreview && i < 4; i++)
            {
                var offset = i < 2 ? Vector2.right : Vector2.up;
                var nearby = uv + offset * (i % 2 == 0 ? .003f : -.003f);
                if (nearby.x < 0 || nearby.x > 1 || nearby.y < 0 || nearby.y > 1) continue;
                ray = cameraAccess.ViewportPointToRay(sensor + Vector2.Scale(nearby - uv, capture.scale), capture.pose);
                peerPreview = roles.wallPoints.PreviewFromCamera(ray, out position);
            }
            if (!peerPreview)
            {
                Send("markResult", "No building surface. Try again.", line: message.line);
                return true;
            }
            peerRequest = message.line;
            previewDeadline = Time.realtimeSinceStartup + 8f;
            Send("markLocked", JsonUtility.ToJson(position), line: peerRequest);
            return true;
        }

        static bool CameraAligned(SessionRoleManager roles) =>
            roles && roles.SiteHost && roles.LocatedInHall && !roles.InWim && roles.wallPoints &&
            roles.wallPoints.SharedSurface && OVRManager.hasVrFocus;

        void InvalidateCaptures()
        {
            firstValid = captureCounter + 1;
            DiscardPreview();
        }

        void DiscardPreview()
        {
            if (peerPreview)
            {
                peerPreview.gameObject.SetActive(false);
                Destroy(peerPreview.gameObject);
            }
            peerPreview = null;
            peerRequest = 0;
        }

        void CheckPreview(float now)
        {
            if (peerRequest == 0) return;
            var roles = SessionRoleManager.Instance;
            if (now < previewDeadline && CameraAligned(roles) &&
                roles.worldModel.localToWorldMatrix == lastHall) return;
            Send("markResult", "Alignment changed or point expired. Try again.", line: peerRequest);
            DiscardPreview();
        }

        int UpdateMarkCamera(Texture frame, float now, Vector2Int size, out Projection? metadata)
        {
            metadata = null;
            if (!peerFollowing) return 0;
            var roles = SessionRoleManager.Instance;
            if (!CameraAligned(roles))
            {
                InvalidateCaptures();
                return 0;
            }
            if (!trackingSpace && roles.rig.TryGetComponent<OVRCameraRig>(out var rig))
                trackingSpace = rig.trackingSpace;
            if (!trackingSpace) return 0;
            var pose = cameraAccess.GetCameraPose();
            if (!(Quaternion.Dot(pose.rotation, pose.rotation) > .9f)) return 0;
            pose.position = trackingSpace.TransformPoint(pose.position);
            pose.rotation = trackingSpace.rotation * pose.rotation;
            var scale = ViewScale(frame, size);
            var hall = roles.worldModel.localToWorldMatrix;
            if (lastHall != hall)
            {
                InvalidateCaptures();
                lastHall = hall;
            }
            int id = ++captureCounter;
            int slot = id % history.Length;
            history[slot] = new Capture { id = id, pose = pose, time = now, scale = scale };
            if (confirmed && now < nextProjection) return id;
            var center = cameraAccess.WorldToViewportPoint(Vector3.forward, Pose.identity);
            var corner = cameraAccess.WorldToViewportPoint(Vector3.one, Pose.identity);
            var view = new Projection
            {
                session = session,
                hallToCamera = Matrix4x4.TRS(pose.position, pose.rotation, Vector3.one).inverse * hall,
                center = (center - Vector2.one * .5f) / scale + Vector2.one * .5f,
                focal = (corner - center) / scale
            };
            metadata = view;
            if (pc == null || now < nextProjection) return id;
            nextProjection = now + .05f;
            using var writer = new FastBufferWriter(96, Allocator.Temp);
            writer.WriteValueSafe(view);
            network.CustomMessagingManager.SendNamedMessage(ProjectionChannel, peer, writer, NetworkDelivery.UnreliableSequenced);
            return id;
        }

        // WebRTC delivers a mutable texture without a capture timestamp. Reserve a narrow
        // band outside the displayed image so even identical views have distinct IDs.
        const float VideoInset = 1f / 48f;
        const int FrameMask = 4095;

        internal Rect DisplayRect(Rect uv)
        {
            if (!RtcVisible) return uv;
            return new Rect(uv.x, VideoInset + uv.y * (1 - VideoInset), uv.width, uv.height * (1 - VideoInset));
        }

        static int FrameWord(int id)
        {
            int code = id & FrameMask;
            int check = (code ^ (code >> 4) ^ (code >> 8) ^ 10) & 15;
            return code | (check << 12);
        }

        void CopyVideo(Texture frame, int id)
        {
            if (!stampMaterial)
            {
                stampMaterial = new Material(Resources.Load<Shader>("RemoteFollow/StampedVideo"));
                stampMaterial.SetFloat("_Inset", VideoInset);
            }
            var scale = ViewScale(frame, Selected.Size);
            stampMaterial.SetVector("_ViewScale", new Vector4(scale.x, scale.y, 0, 0));
            stampMaterial.SetFloat("_Word", id > 0 ? FrameWord(id) : -1);
            Graphics.Blit(frame, input, stampMaterial);
        }

        static int DecodeWord(NativeArray<Color32> samples, int start)
        {
            int word = 0;
            for (int i = 0; i < 16; i++)
            {
                int offset = start + 2 * i;
                int contrast = samples[offset].g - samples[offset + 1].g;
                if (Mathf.Abs(contrast) < 48) return -1;
                if (contrast > 0) word |= 1 << i;
            }
            return FrameWord(word) == word ? word : -1;
        }

        static int DecodeFrame(NativeArray<Color32> pixels)
        {
            int a = DecodeWord(pixels, 0), b = DecodeWord(pixels, 32);
            if (a < 0) return b;
            return b < 0 || a == b ? a : -1;
        }

        static void ReadFrameWord(Texture texture, System.Action<int> complete)
        {
            // Only read back the 64 cell centers on the trigger-down frame.
            var small = RenderTexture.GetTemporary(64, 1, 0, RenderTextureFormat.ARGB32);
            try
            {
                Graphics.Blit(texture, small, new Vector2(1, 0), new Vector2(0, VideoInset * .5f));
                if (!SystemInfo.supportsAsyncGPUReadback)
                {
                    var previous = RenderTexture.active;
                    var strip = new Texture2D(64, 1, TextureFormat.RGBA32, false);
                    try
                    {
                        RenderTexture.active = small;
                        strip.ReadPixels(new Rect(0, 0, 64, 1), 0, 0, false);
                        complete(DecodeFrame(strip.GetRawTextureData<Color32>()));
                    }
                    finally
                    {
                        RenderTexture.active = previous;
                        Destroy(strip);
                    }
                    RenderTexture.ReleaseTemporary(small);
                    return;
                }
                AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, result =>
                {
                    RenderTexture.ReleaseTemporary(small);
                    complete(result.hasError ? -1 : DecodeFrame(result.GetData<Color32>()));
                });
            }
            catch (System.Exception e)
            {
                RenderTexture.ReleaseTemporary(small);
                Debug.LogWarning(e.Message);
                complete(-1);
            }
        }

        bool TryMatch(Mark mark, out Capture match)
        {
            match = default;
            int id;
            if (mark.previewSequence > 0) id = preview.CaptureId(mark.previewSequence);
            else
            {
                if (FrameWord(mark.frameWord) != mark.frameWord) return false;
                id = captureCounter - ((captureCounter - mark.frameWord) & FrameMask);
            }
            if (id <= 0 || id < firstValid) return false;
            match = history[id % history.Length];
            return match.id == id && match.time >= Time.realtimeSinceStartup - 2f;
        }

        void ReceiveProjection(ulong sender, FastBufferReader reader)
        {
            if (source || sender != peer || reader.Length - reader.Position != FastBufferWriter.GetWriteSize<Projection>()) return;
            reader.ReadValueSafe(out Projection view);
            if (view.session != session || !Sharing) return;
            projection = view;
            projectionUntil = Time.realtimeSinceStartup + .6f;
        }

        internal bool ProjectPoint(Vector3 local, out Vector2 uv)
        {
            uv = default;
            var view = UsingPreview ? preview.DisplayedProjection.GetValueOrDefault() : projection;
            var p = view.hallToCamera.MultiplyPoint3x4(local);
            if (p.z <= .05f) return false;
            uv = view.center + Vector2.Scale(new Vector2(p.x, p.y) / p.z, view.focal);
            return uv.x >= 0 && uv.x <= 1 && uv.y >= 0 && uv.y <= 1;
        }
    }
}
