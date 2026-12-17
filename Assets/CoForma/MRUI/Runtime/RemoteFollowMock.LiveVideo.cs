using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    public sealed partial class RemoteFollowMock
    {
        float VideoWidth => m_Window.panelBig.width;
        float VideoHeight => m_Window.panelBig.height;
        const float DockGap = .035f;
        const float SnapDistance = .18f;

        CollaborationRoom m_LiveRoom;
        RectTransform m_VideoWindow;
        WindowGrabBar m_VideoGrabBar;
        FigmaRect m_TileVideo, m_LargeVideo;
        Text m_TileMessage, m_WindowMessage;
        Text m_StreamBadge;
        FigmaRect m_StreamIndicator;
        Texture2D m_DemoFrame;
        GameObject m_FollowAction;


        internal bool FollowingLive { get; private set; }
        Texture LiveFrame => m_LiveRoom && m_LiveRoom.InRoom && m_LiveRoom.VideoFeed
            ? m_LiveRoom.VideoFeed.FrameTexture : null;
        bool CanFollow => !IsFollowing && !m_Session.InWim &&
            (!m_LiveRoom || (!m_LiveRoom.Busy && (!m_LiveRoom.InRoom || LiveFrame)));

        bool VideoWindowOpen => m_VideoWindow && m_VideoWindow.gameObject.activeSelf;

        void UpdateLiveVideo()
        {
            if (m_Session.CurrentRole != SessionRoleManager.Role.Remote) return;
            bool connected = m_LiveRoom && m_LiveRoom.InRoom;
            var feed = connected ? m_LiveRoom.VideoFeed : null;
            Texture frame = connected ? (feed ? feed.FrameTexture : null) : m_DemoFrame;
            string message = frame ? "" : !connected ? "Mock preview unavailable" :
                feed ? feed.Status : "Waiting for the on-site display";
            ShowFrame(m_TileVideo, m_TileMessage, frame, message);
            if (VideoWindowOpen)
            {
                // Show the full camera frame in the detached window.
                var available = new Vector2(VideoWidth - 28, VideoHeight - 28);
                var size = available;
                if (connected && frame)
                    size = new Vector2(frame.width, frame.height) *
                        Mathf.Min(available.x / frame.width, available.y / frame.height);
                if (m_LargeVideo.rectTransform.sizeDelta != size)
                    BackTraceUIController.SetRect(m_LargeVideo.rectTransform,
                        new Rect((VideoWidth - size.x) / 2, (VideoHeight - size.y) / 2, size.x, size.y));
                ShowFrame(m_LargeVideo, m_WindowMessage, frame, message);
                m_FollowAction.SetActive(CanFollow);
            }
            m_StreamBadge.text = !connected ? "Mock" : feed && feed.UsingPreview ? "Relay" : "Live";
            m_StreamIndicator.color = connected ? new Color32(139, 226, 124, 255) : new Color32(255, 192, 92, 255);
            m_StreamIndicator.transform.parent.gameObject.SetActive(frame != null);
        }

        void BuildLiveTiles()
        {
            m_DemoFrame = Resources.Load<Texture2D>("RemoteFollow/Renan");
            Shape("Panel", m_Participants, new Rect(2587, 39, 360, 446), new Color(.30f, .30f, .30f, .48f), 40);
            var tile = Button("Expand On-site Camera", m_Participants, new Rect(2602, 54, 330, 200), OpenLiveWindow);
            tile.hoverScale = 1.015f;
            var tileRect = new Rect(0, 0, 330, 200);
            Shape("Camera Backing", tile.transform, tileRect, new Color(.13f, .14f, .16f, .91f), 25);
            m_TileVideo = Shape("Camera Image", tile.transform, tileRect, Color.white, 25);
            m_TileMessage = Label("Camera Status", tile.transform, new Rect(18, 12, 294, 138), "", 22,
                Light, TextAnchor.MiddleCenter, true);
            NamePill(tile.transform, new Rect(213, 163, 103, 25), SessionRoleManager.SiteName, SessionRoleManager.SiteInitials, new Color32(137, 223, 255, 255));
            var badge = Shape("Live Badge", tile.transform, new Rect(13, 163, 79, 25),
                new Color(.08f, .09f, .10f, .68f), 13);
            m_StreamIndicator = Shape("Live Indicator", badge.transform, new Rect(8, 7, 11, 11), new Color32(139, 226, 124, 255), 6);
            m_StreamBadge = Label("Live", badge.transform, new Rect(25, 0, 52, 25), "Live", 15, Color.white);


            // The AI participant is already authored in the same location in the on-site HUD.
            foreach (Transform part in m_OriginalParticipants.transform)
                if (part.name.StartsWith("Cell2_", System.StringComparison.Ordinal))
                    Instantiate(part.gameObject, m_Participants, false);
        }

        static Rect FrameCrop(Texture frame, Vector2 size)
        {
            float crop = (float)frame.width / frame.height * size.y / size.x;
            return crop > 1f ? new Rect((1f - 1f / crop) * .5f, 0f, 1f / crop, 1f)
                : new Rect(0f, (1f - crop) * .5f, 1f, crop);
        }

        void ShowFrame(FigmaRect image, Text label, Texture frame, string message)
        {
            if (image.enabled != (frame != null)) image.enabled = frame != null;
            image.texture = frame;
            if (frame && frame.height > 0)
            {
                Rect uv = FrameCrop(frame, image.rectTransform.rect.size);
                if (frame == LiveFrame) uv = m_LiveRoom.VideoFeed.DisplayRect(uv);
                if (image.uvRect != uv) image.uvRect = uv;
            }
            if (label.text != message) label.text = message;
        }

        void CreateLiveWindow()
        {
            m_VideoWindow = CreateDetachedCanvas("Expanded On-site Camera", new Vector2(VideoWidth, VideoHeight));
            Shape("Camera Glass", m_VideoWindow, new Rect(0, 0, VideoWidth, VideoHeight),
                new Color(.12f, .13f, .15f, .94f), 48);
            m_LargeVideo = Shape("Live Camera", m_VideoWindow, new Rect(14, 14, VideoWidth - 28, VideoHeight - 28),
                Color.white, 38);
            m_WindowMessage = Label("Camera Status", m_VideoWindow, new Rect(80, 100, VideoWidth - 160, VideoHeight - 200), "",
                38, Light, TextAnchor.MiddleCenter, true);
            var close = Button("Collapse Camera", m_VideoWindow, new Rect(30, 30, 80, 80), CloseLiveWindow);
            Shape("Backing", close.transform, new Rect(0, 0, 80, 80), new Color(.12f, .13f, .15f, .78f), 40);
            Label("Close", close.transform, new Rect(0, 0, 80, 80), "×", 52, Color.white, TextAnchor.MiddleCenter);
            var follow = Button("Follow", m_VideoWindow, new Rect(138, 32, 168, 76), EnterFollowing);
            m_FollowAction = follow.gameObject;
            Shape("Backing", follow.transform, new Rect(0, 0, 168, 76), new Color32(0, 116, 218, 181), 38);
            Label("Follow", follow.transform, new Rect(0, 0, 168, 76), "Follow", 36, Color.white, TextAnchor.MiddleCenter);
            NamePill(m_VideoWindow, new Rect(VideoWidth - 137, VideoHeight - 60, 103, 25),
                SessionRoleManager.SiteName, SessionRoleManager.SiteInitials, new Color32(137, 223, 255, 255));
            if (!m_GrabBar) return;
            m_VideoGrabBar = CreatePanelGrabBar("Camera Move Bar", m_VideoWindow, VideoWidth * .5f, VideoHeight);
            ConfigureDockBar(m_VideoGrabBar, m_VideoWindow);
        }

        void OpenLiveWindow()
        {
            if (FollowingLive) return;
            if (m_Session.CurrentRole != SessionRoleManager.Role.Remote) return;
            if (VideoWindowOpen)
            {
                CloseLiveWindow();
                return;
            }
            if (!m_VideoWindow) CreateLiveWindow();
            FinishMotion();
            if (m_VideoGrabBar) m_VideoGrabBar.StopSettling();
            m_VideoWindow.gameObject.SetActive(true);
            var tile = m_TileVideo.rectTransform;
            m_VideoWindow.localScale = tile.lossyScale * (tile.rect.width / VideoWidth);
            m_VideoWindow.SetPositionAndRotation(tile.TransformPoint(tile.rect.center), tile.rotation);
            if (!DockOpened(m_VideoWindow)) StartMotion(new WindowMotion(m_VideoWindow, m_Canvas.position + m_Canvas.forward * .22f,
                m_Canvas.rotation, m_Canvas.lossyScale, Vector3.zero));
        }

        void CloseLiveWindow()
        {
            RemovePanel(m_VideoWindow);
            if (m_VideoWindow) m_VideoWindow.gameObject.SetActive(false);
        }

        // The authored miniature is offset within its full HUD canvas.
        Vector3 MiniatureOffset => new Vector3(m_Window.panelBig.center.x - BackTraceUIController.FrameW * .5f,
            BackTraceUIController.FrameH * .5f - m_Window.panelBig.center.y, 0f);
        Vector3 MiniatureCentre => m_MiniatureWindow.TransformPoint(MiniatureOffset);

        struct WindowMotion
        {
            Transform root;
            Pose from, to;
            Vector3 startScale, endScale;

            public WindowMotion(Transform root, Vector3 centre, Quaternion rotation, Vector3 scale, Vector3 offset)
            {
                this.root = root;
                from = new Pose(root.position, root.rotation);
                to = new Pose(centre - rotation * Vector3.Scale(offset, scale), rotation);
                startScale = root.localScale;
                endScale = scale;
            }

            public void Apply(float t)
            {
                if (!root) return;
                root.localScale = Vector3.Lerp(startScale, endScale, t);
                root.SetPositionAndRotation(Vector3.Lerp(from.position, to.position, t),
                    Quaternion.Slerp(from.rotation, to.rotation, t));
            }
        }

        readonly System.Collections.Generic.List<RectTransform> m_Docked = new();
        WindowMotion[] m_Motions;
        float m_MotionStart;
        bool m_AnimatingWindows;
        Transform m_DockRoot;
        RectTransform m_GroupCanvas;
        WindowGrabBar m_GroupBar;
        bool m_PulledFromDock;
        const float WingAngle = 15f;

        void StartMotion(params WindowMotion[] motions)
        {
            m_Motions = motions;
            m_MotionStart = Time.unscaledTime;
            m_AnimatingWindows = true;
        }

        void AnimateWindows()
        {
            if (!m_AnimatingWindows) return;
            float t = Mathf.Clamp01((Time.unscaledTime - m_MotionStart) / .32f);
            t = t * t * (3f - 2f * t);
            foreach (var motion in m_Motions) motion.Apply(t);
            if (t >= 1f) FinishMotion();
        }

        void FinishMotion()
        {
            if (!m_AnimatingWindows) return;
            foreach (var motion in m_Motions) motion.Apply(1f);
            m_AnimatingWindows = false;
            SetDockControls();
        }

        void ConfigureDockBar(WindowGrabBar bar, RectTransform panel)
        {
            bar.CanGrab = () => !m_AnimatingWindows && !CarryingPanel;
            bar.PreserveYawOffset = true;
            bar.GrabStarted += () =>
            {
                m_PulledFromDock = m_Docked.Contains(panel);
                RemovePanel(panel);
            };
            bar.Dropped += () => TryDock(panel);
        }

        void CreateGroupBar()
        {
            // Keep all three world-space canvases independent under a unit-scale pivot.
            m_DockRoot = new GameObject("Docked windows").transform;
            m_DockRoot.SetParent(transform, false);
            m_GroupCanvas = CreateDetachedCanvas("Group move handle", new Vector2(1100f, 200f));
            m_GroupCanvas.SetParent(m_DockRoot, false);
            m_GroupBar = CreatePanelGrabBar("Move grouped windows", m_GroupCanvas, 550f, 34f);
            m_GroupBar.window = m_DockRoot;
            m_GroupBar.PreserveYawOffset = true;
            m_GroupBar.CanGrab = () => !m_AnimatingWindows && !CarryingPanel;
            m_GroupBar.pillSize = new Vector2(640f, 28f);
            m_GroupBar.hoverWidth = 780f;
            m_GroupBar.idleAlpha = .72f;
            m_GroupBar.GetComponent<BoxCollider>().size = new Vector3(920f, 170f, 28f);
        }

        void SetDockControls()
        {
            if (m_Docked.Count < 2) return;
            m_DockRoot.gameObject.SetActive(true);
            foreach (var panel in m_Docked) panel.SetParent(m_DockRoot, true);
            m_GroupCanvas.localScale = m_Docked[0].localScale;
            float bottom = (VideoHeight * .5f + 260f) * m_GroupCanvas.localScale.y;
            m_GroupCanvas.localPosition = new Vector3(0f, -bottom, -.08f);
        }

        bool CarryingPanel => (m_GroupBar && m_GroupBar.IsCarrying) ||
                              (m_VideoGrabBar && m_VideoGrabBar.IsCarrying) ||
                              (m_PhotoBar && m_PhotoBar.IsCarrying) ||
                              (m_MiniatureGrabBar && m_MiniatureGrabBar.IsCarrying);

        WindowGrabBar Bar(RectTransform panel) => panel == m_MiniatureWindow ? m_MiniatureGrabBar :
            panel == m_PhotoWindow ? m_PhotoBar : m_VideoGrabBar;
        Vector3 Centre(RectTransform panel) => panel == m_MiniatureWindow ? MiniatureCentre : panel.position;

        System.Collections.Generic.IEnumerable<RectTransform> OpenPanels()
        {
            if (m_DetachedMiniature && !m_ReturningMiniature) yield return m_MiniatureWindow;
            if (VideoWindowOpen) yield return m_VideoWindow;
            if (PhotoWindowOpen) yield return m_PhotoWindow;
        }

        bool DockOpened(RectTransform opened)
        {
            if (!m_GrabBar || CarryingPanel) return false;
            FinishMotion();
            foreach (var other in OpenPanels())
            {
                if (other == opened || m_Docked.Count > 0 && !m_Docked.Contains(other)) continue;
                bool grouped = m_Docked.Count > 0;
                if (!grouped) m_Docked.Add(other);
                m_Docked.Add(opened);
                Arrange(grouped ? m_DockRoot.position : Centre(other), grouped ? m_DockRoot.rotation : other.rotation);
                return true;
            }
            return false;
        }

        void Arrange(Vector3 centre, Quaternion facing)
        {
            if (!m_DockRoot) CreateGroupBar();
            m_GroupBar.StopSettling();
            foreach (var panel in m_Docked)
            {
                panel.SetParent(transform, true);
                Bar(panel).StopSettling();
            }
            m_DockRoot.gameObject.SetActive(false);
            m_DockRoot.SetPositionAndRotation(centre, facing);
            int count = m_Docked.Count;
            var scale = m_Canvas.lossyScale;
            float available = BackTraceUIController.FrameW * scale.x * .94f - (count - 1) * DockGap;
            scale *= Mathf.Clamp(available / (count * VideoWidth * scale.x), .1f, 1f);
            var motions = new WindowMotion[count];
            for (int i = 0; i < count; ++i)
            {
                var panel = m_Docked[i];
                int side = System.Math.Sign(2*i - count + 1);
                var rotation = facing * Quaternion.Euler(0, side * (count == 2 ? WingAngle : 22f), 0);
                float half = VideoWidth * scale.x * .5f;
                float offset = count == 2 ? DockGap * .5f : half + DockGap;
                var pos = centre + side * (facing * Vector3.right * offset + rotation * Vector3.right * half);
                motions[i] = new WindowMotion(panel, pos, rotation, scale,
                    panel == m_MiniatureWindow ? MiniatureOffset : Vector3.zero);
            }
            StartMotion(motions);
        }

        void TryDock(RectTransform moved)
        {
            if (CarryingPanel || !moved.gameObject.activeSelf) return;
            FinishMotion();
            foreach (var other in OpenPanels())
            {
                if (other == moved || m_Docked.Count > 0 && !m_Docked.Contains(other)) continue;
                var bar = Bar(moved);
                int side = Vector3.Dot(other.right, bar.DropPoint(Centre(moved)) - Centre(other)) < 0 ? -1 : 1;
                Vector3 edge = Centre(other) + other.right * (side * VideoWidth * .5f * other.lossyScale.x);
                Vector3 movingEdge = Centre(moved) - moved.right * (side * VideoWidth * .5f * moved.lossyScale.x);
                if (Vector3.Distance(edge, bar.DropPoint(movingEdge)) > (m_PulledFromDock ? DockGap + .045f : SnapDistance)) continue;
                bool grouped = m_Docked.Count > 0;
                if (!grouped) m_Docked.Add(other);
                int index = m_Docked.IndexOf(other) + (side > 0 ? 1 : 0);
                m_Docked.Insert(index, moved);
                Arrange(grouped ? m_DockRoot.position : edge + other.right * (side * DockGap * .5f),
                    grouped ? m_DockRoot.rotation : other.rotation * Quaternion.Euler(0, side * WingAngle, 0));
                break;
            }
        }

        void RemovePanel(RectTransform panel)
        {
            if (!panel) return;
            FinishMotion();
            if (!m_Docked.Remove(panel)) return;
            panel.SetParent(transform, true);
            if (m_Docked.Count > 1)
            {
                Arrange(m_DockRoot.position, m_DockRoot.rotation);
                return;
            }
            foreach (var remaining in m_Docked) remaining.SetParent(transform, true);
            m_Docked.Clear();
            m_DockRoot.gameObject.SetActive(false);
        }
    }
}
