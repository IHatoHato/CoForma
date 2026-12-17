using UnityEngine;
using UnityEngine.Video;

namespace CoForma.MRUI
{
    // Session background only. The recording keeps playing across UI and WIM changes.
    internal sealed class RecordedSite
    {
        const float ProjectionDistance = 5.5f;
        const float HorizontalFov = 76f;
        readonly float aspect;
        float width;
        float focus;
        bool passthrough;
        Vector3 lastHead;
        float opacity;
        static readonly int OpacityId = Shader.PropertyToID("_MixedOpacity");
        static readonly int ViewId = Shader.PropertyToID("_VideoView");
        readonly GameObject backdrop;
        readonly VideoPlayer player;
        readonly MeshRenderer renderer;
        readonly Material material;
        readonly Texture2D poster;
        readonly Mesh shell;
        readonly RenderTexture target;
        internal bool Failed { get; private set; }

        internal static RecordedSite Load()
        {
            var poster = Resources.Load<Texture2D>("RemoteFollow/SitePoster");
            var shader = Resources.Load<Shader>("RemoteFollow/RecordedSite");
            var clip = Resources.Load<VideoClip>("RemoteFollow/SiteLoop");
            if (!poster || !shader || !shader.isSupported)
            {
                Debug.LogError("[RecordedSite] Missing mock poster or backdrop shader.");
                return null;
            }
            return new RecordedSite(poster, shader, clip);
        }

        RecordedSite(Texture2D still, Shader shader, VideoClip clip)
        {
            poster = still;
            backdrop = new GameObject("Recorded site backdrop");
            backdrop.SetActive(false);
            material = new Material(shader);
            aspect = clip ? (float)clip.width / clip.height : (float)poster.width / poster.height;
            material.SetTexture("_Poster", poster);
            material.mainTexture = poster;
            shell = new Mesh { name = "Video background" };
            shell.vertices = new[] { new Vector3(-1,-1,0), new Vector3(3,-1,0), new Vector3(-1,3,0) };
            shell.triangles = new[] { 0,1,2 };
            // The vertex shader draws in clip space. Keep the renderer in the camera frustum.
            shell.bounds = new Bounds(Vector3.zero, Vector3.one * 100f);
            shell.UploadMeshData(true);
            backdrop.AddComponent<MeshFilter>().sharedMesh = shell;
            renderer = backdrop.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.allowOcclusionWhenDynamic = false;

            if (!clip) return;
            target = new RenderTexture((int)clip.width, (int)clip.height, 0, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB) { name = "Recorded site frames", wrapMode = TextureWrapMode.Clamp };
            player = backdrop.AddComponent<VideoPlayer>();
            player.playOnAwake = false;
            player.source = VideoSource.VideoClip;
            player.clip = clip;
            player.audioOutputMode = VideoAudioOutputMode.None;
            player.renderMode = VideoRenderMode.RenderTexture;
            player.targetTexture = target;
            player.waitForFirstFrame = true;
            player.isLooping = true;
            player.errorReceived += OnError;
            player.frameReady += FirstFrame;
        }

        // Scale the world projection about its optical axis. Its pose and depth
        // stay fixed, so a head turn changes the viewing ray at every zoom level.
        internal void SetZoom(float value)
        {
            width = 2f * ProjectionDistance * Mathf.Tan(HorizontalFov * Mathf.Deg2Rad * .5f) * Mathf.Max(1f, value);
            ApplyProjection();
        }

        void ApplyProjection()
        {
            material.SetVector(ViewId, new Vector4(width, width / aspect, ProjectionDistance, focus));
        }

        internal void SetPassthrough(bool enabled, Vector3 head)
        {
            passthrough = enabled;
            lastHead = head;
            opacity = enabled ? .9f : -1f;
            material.SetFloat(OpacityId, opacity);
        }

        internal void UpdateFocus(bool inWim, Vector3 head, float delta)
        {
            if (passthrough && delta > 0)
            {
                // Fade quickly when walking, then ease the image back in when stationary.
                float speed = Vector3.Distance(lastHead, head) / delta;
                lastHead = head;
                float desired = Mathf.Lerp(.9f, .18f, Mathf.InverseLerp(.12f, .55f, speed));
                opacity = Mathf.MoveTowards(opacity, desired, delta * (desired < opacity ? 6f : 1.5f));
                material.SetFloat(OpacityId, opacity);
            }
            float next = Mathf.MoveTowards(focus, inWim ? 1f : 0f, delta * 4f);
            if (focus == next) return;
            focus = next;
            ApplyProjection();
        }

        internal void Show(Transform head, float value)
        {
            backdrop.transform.SetPositionAndRotation(head.position, Quaternion.Euler(0f, head.eulerAngles.y, 0f));
            focus = 0;
            SetZoom(value);
            renderer.enabled = true;
            backdrop.SetActive(true);
            Failed = !player || !target.Create();
            if (Failed) return;
            player.sendFrameReadyEvents = true;
            player.Play();
        }

        void FirstFrame(VideoPlayer source, long index)
        {
            if (!backdrop.activeSelf || Failed) return;
            source.sendFrameReadyEvents = false;
            material.mainTexture = target;
        }

        void OnError(VideoPlayer source, string error)
        {
            Debug.LogWarning("[RecordedSite] Using saved frame: " + error);
            Failed = true;
            material.mainTexture = poster;
        }

        internal void SetCovered(bool covered)
        {
            renderer.enabled = !covered;
            if (!player || Failed) return;
            if (covered) player.Pause();
            else player.Play();
        }

        internal void Hide()
        {
            backdrop.SetActive(false);
            material.mainTexture = poster;
            if (player) player.Stop();
            if (target) target.Release();
        }

        internal void Dispose()
        {
            if (player)
            {
                player.errorReceived -= OnError;
                player.frameReady -= FirstFrame;
                player.Stop();
                player.targetTexture = null;
            }
            Object.Destroy(backdrop);
            Object.Destroy(material);
            Object.Destroy(shell);
            if (target) Object.Destroy(target);
        }
    }
}
