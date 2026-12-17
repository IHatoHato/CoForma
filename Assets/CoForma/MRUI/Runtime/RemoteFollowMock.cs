using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>Shared HUD and site viewer with an offline annotation demo.</summary>
    public sealed partial class RemoteFollowMock : MonoBehaviour
    {
        SessionRoleManager m_Session;
        WallPointManager m_Points;
        BackTraceUIController m_Window;
        HeadLockedFollow m_HeadLock;
        DesktopSimulator m_Desktop;
        WindowGrabBar m_GrabBar;
        RayButton m_BackButton;
        WallPoint m_Point;
        bool m_GrabBarWasEnabled;

        public bool IsFollowing { get; private set; }

        internal void Initialize(SessionRoleManager session)
        {
            m_Session = session;
            m_Points = session.wallPoints;
            if (!m_Points || session.uiRoots == null || session.uiRoots.Length == 0 ||
                !session.uiRoots[0] || !session.uiRoots[0].TryGetComponent(out m_Window) || !BuildUI())
            {
                enabled = false;
                return;
            }

            m_Desktop = FindAnyObjectByType<DesktopSimulator>();
            m_GrabBar = m_Window.GetComponentInChildren<WindowGrabBar>(true);
            TryGetComponent(out m_LiveRoom);
            if (m_GrabBar) m_GrabBarWasEnabled = m_GrabBar.gameObject.activeSelf;
            PrepareMiniatureWindow();
            BuildWimControls();
            m_BackButton = m_Window.topBar.transform.Find("BackButton").GetComponent<RayButton>();
            m_BackButton.onClick.AddListener(StopFollowing);
            m_Points.PlacementConfirmed += ShowMarkCompleted;
            session.RoleChanged += OnRoleChanged;
            session.WimChanged += RefreshModeExit;
            ApplyLayout();
        }

        void OnRoleChanged(SessionRoleManager.Role role)
        {
            if (Recording) EndPointVoice(m_RecordingPoint, false);
            CloseViewpoint();
            StopNotePlayback();
            bool remote = role == SessionRoleManager.Role.Remote;
            ResetAnimation();
            ReattachMiniature();
            m_PeerName.text = remote ? SessionRoleManager.SiteName : SessionRoleManager.RemoteName;
            m_PeerInitials.text = m_Session.PeerInitials;
            m_Participants.gameObject.SetActive(remote);
            m_OriginalParticipants.SetActive(!remote);
            if (!remote) CloseLiveWindow();
            if (remote) FitWindow();
            else m_Canvas.localScale = m_OriginalCanvasScale;
            ApplyLayout();
        }

        void EnterFollowing()
        {
            if (!isActiveAndEnabled || IsFollowing || m_Session.InWim || m_Session.CurrentRole != SessionRoleManager.Role.Remote || !m_Session.eye ||
                !CanFollow ||
                m_Points.popup.IsOpen || (m_GrabBar && m_GrabBar.IsCarrying)) return;
            bool live = m_LiveRoom && m_LiveRoom.InRoom;
            if (!live && !ShowFeed()) return;

            CloseViewpoint();
            CloseLiveWindow();
            m_Points.CancelPlacement();
            if (m_Session.locomotion) m_Session.locomotion.enabled = false;

            if (m_Desktop && DesktopSimulator.Active) m_Desktop.MovementLocked = true;

            ClosePointDetails();
            IsFollowing = true;
            FollowingLive = live;
            if (live)
            {
                m_LiveRoom.VideoFeed.SetFollowing(true);
                RefreshMiniatureRenderers();
                ShowLiveBackground(LiveFrame);
            }
            else GetComponent<OnSiteRestoration>()?.RefreshDemoPoints();
            DevMenu.RefreshRows();
            RefreshLabels();
            RefreshModeExit(m_Session.InWim);
            ResetAnimation();
        }

        internal void StopFollowing()
        {
            if (!IsFollowing) return;
            m_Points.CancelPlacement();
            if (FollowingLive)
            {
                if (m_LiveRoom && m_LiveRoom.VideoFeed) m_LiveRoom.VideoFeed.SetFollowing(false);
                EndLiveMark();
                HideLiveBackground();
                FollowingLive = false;
                RefreshMiniatureRenderers();
            }
            CloseViewpoint();
            IsFollowing = false;
            ResetVoiceAndDetails();
            GetComponent<OnSiteRestoration>()?.RefreshDemoPoints();
            m_Point = null;
            RefreshLabels();
            ResetAnimation();
            RefreshModeExit(m_Session.InWim);
            HideFeed();
            if (m_Desktop && DesktopSimulator.Active) m_Desktop.MovementLocked = false;
            if (m_Session.locomotion) m_Session.locomotion.enabled = m_Session.ActiveOffice != null && !DesktopSimulator.Active;
            DevMenu.RefreshRows();
        }

        void OnDestroy()
        {
            if (m_Session)
            {
                m_Session.RoleChanged -= OnRoleChanged;
                m_Session.WimChanged -= RefreshModeExit;
            }
            if (m_Points) m_Points.PlacementConfirmed -= ShowMarkCompleted;
            if (m_BackButton) m_BackButton.onClick.RemoveListener(StopFollowing);
            if (m_ImmersiveCanvas) Destroy(m_ImmersiveCanvas.gameObject);
            if (m_LiveCanvas) Destroy(m_LiveCanvas.gameObject);
            if (m_LiveMaterial) Destroy(m_LiveMaterial);
            if (m_AimPoint) Destroy(m_AimPoint.gameObject);
            if (m_ImmersiveMaterial) Destroy(m_ImmersiveMaterial);
            if (m_PhotoWindow) Destroy(m_PhotoWindow.gameObject);
            if (m_MapPin) Destroy(m_MapPin.gameObject);
            if (m_OwnedPhoto) Destroy(m_OwnedPhoto);
            if (m_VideoWindow) Destroy(m_VideoWindow.gameObject);
            if (m_MiniatureWindow) Destroy(m_MiniatureWindow.gameObject);
            if (m_DockRoot) Destroy(m_DockRoot.gameObject);
            ReleaseForeground();
            foreach (var material in m_LowerMaterials.Values) Destroy(material);
            foreach (var material in m_LiveMiniatureMaterials.Values) Destroy(material);
            foreach (var material in m_ForegroundMaterials.Values) Destroy(material);
            if (m_FeedPlane) Destroy(m_FeedPlane.gameObject);
            DisposeVoice();
        }

        internal WallPoint BeginPlacement(Ray ray)
        {
            return IsFollowing && !FollowingLive && !m_RecordingPoint ? CreateFeedPreview(ray) : null;
        }

        internal void DiscardPlacement(WallPoint preview)
        {
            m_FeedMarkers.Remove(preview);
            Destroy(preview.gameObject);
        }

        internal void CompletePlacement(WallPoint preview)
        {
            preview.Solidify();
            m_FeedPoints.points.Add(m_FeedMarkers[preview]);
            SaveFeedPoints();
            ClosePointDetails();
            SelectPoint(preview);
            ShowMarkCompleted(preview);
        }

        string NextPointName()
        {
            for (char c = 'E'; c <= 'Z'; c++)
            {
                string name = "Point " + c;
                if (!NameInUse(name)) return name;
            }
            int next = m_FeedPoints.points.Count + 1;
            while (NameInUse("Point " + next)) next++;
            return "Point " + next;
        }

        bool NameInUse(string name)
        {
            foreach (var point in m_FeedPoints.points)
                if (point.name == name) return true;
            return false;
        }

        internal void CancelPointInteraction()
        {
            if (m_RecordingPoint) EndPointVoice(m_RecordingPoint, false);
            else ClosePointDetails();
        }

        void Update()
        {
            if (m_Session.CurrentRole == SessionRoleManager.Role.Remote || HeadFollows) FitWindow();
            if (!IsFollowing) return;
            if (!FollowingLive) RefreshFeed(Time.unscaledDeltaTime);
        }

        void LateUpdate()
        {
            if (FollowingLive) UpdateLiveFollow();
            UpdateLiveVideo();
            AnimateWindows();
            UpdateCompactMiniature();
            UpdateDetachedMiniature();
            UpdatePhotoLocation();
            float dt = Time.unscaledDeltaTime;
            AnimateHeader(dt);
            RefreshWimControls();
            TickVoice(dt);
            UpdatePointOverlays(dt);
        }
    }
}
