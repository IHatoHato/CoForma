using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>One local MR session. A room assigns roles and supplies peer data.</summary>
    [AddComponentMenu("CoForma/UI/Session Role Manager")]
    public class SessionRoleManager : MonoBehaviour, DevMenu.IDevMenuProvider
    {
        public enum Role { OnSite = 0, Remote = 1 }

        internal const string SiteName = "Soy Guo", SiteInitials = "SG";
        internal const string RemoteName = "Renan", RemoteInitials = "RG";
        internal string PeerInitials => CurrentRole == Role.Remote ? SiteInitials : RemoteInitials;

        public static SessionRoleManager Instance { get; private set; }
        public Role CurrentRole { get; private set; } = Role.OnSite;
        public event System.Action<Role> RoleChanged;
        public bool IsCollaborating { get; private set; }
        public bool InWim { get; private set; }
        internal HallCalibration Calibration { get; private set; }
        internal bool Calibrating => Calibration && Calibration.Editing;
        internal bool SiteHost => IsCollaborating && CurrentRole == Role.OnSite;
        internal bool LocatedInHall => IsCollaborating && worldModel && tracker && tracker.Calibrated &&
            (SiteHost ? Calibration && Calibration.Aligned && !Calibrating : InWim);
        public event System.Action<bool> WimChanged;

        [Header("Start")]
        public Role startRole = Role.OnSite;

        [Header("Rig")]
        public Transform rig;
        public Camera eye;
        public OVRPassthroughLayer passthrough;
        public RemoteLocomotion locomotion;

        [Header("WIM")]
        [Tooltip("Inactive storage for the hall and legacy scenery. Only the hall enters WIM.")]
        public GameObject remoteWorld;
        public Transform worldModel;

        [Header("Shared")]
        public MiniatureUserTracker tracker;
        public Transform[] uiRoots;
        public WallPointManager wallPoints;

        Role m_RoleBeforeRoom;
        Transform m_HallParent;
        Pose m_HallBeforeWim;
        const string OfficeKey = "CoForma.Office";
        internal const float OfficeHoldSeconds = .8f;
        float m_HoldStart;
        bool m_HoldingX;
        const string VideoSurroundKey = "CoForma.Remote.VideoPassthrough";
        bool VideoPassthrough => passthrough && !DesktopSimulator.Active && PlayerPrefs.GetInt(VideoSurroundKey, 1) != 0;
        const string ZoomKey = "CoForma.Remote.ProjectionZoom";
        const float MaxVideoZoom = 3.5f;
        RecordedSite m_Video;
        bool m_VideoSelected, m_OfficeOverVideo;
        internal bool VideoBackgroundActive => m_VideoSelected && !m_OfficeOverVideo;
        float VideoZoom => Mathf.Clamp(PlayerPrefs.GetFloat(ZoomKey, 1f), 1f, MaxVideoZoom);
        RemoteOffice m_Office;
        DesktopSimulator m_Desktop;
        Pose m_ReturnRig;
        internal RemoteOffice ActiveOffice { get; private set; }
        bool OfficeSelected => m_VideoSelected ? m_OfficeOverVideo : PlayerPrefs.GetInt(OfficeKey, 0) == 1;

        void Awake()
        {
            Instance = this;
            Calibration = gameObject.AddComponent<HallCalibration>();
            Calibration.Initialize(this);
            if (remoteWorld) remoteWorld.SetActive(false);
            if (locomotion) locomotion.enabled = false;
        }

        void Start()
        {
            gameObject.AddComponent<RemoteFollowMock>().Initialize(this);
            if (wallPoints && wallPoints.pointer && eye)
                gameObject.AddComponent<OnSiteRestoration>().Initialize(this);
            if (tracker && worldModel)
            {
                tracker.worldModel = worldModel;
                tracker.CalibrationChanged += OnCalibration;
            }
            ApplyRole(startRole);
        }

        void OnDestroy()
        {
            if (Instance == this) WimForeground.SetActive(false);
            m_Video?.Dispose();
            m_Office?.Dispose();
            if (tracker) tracker.CalibrationChanged -= OnCalibration;
            if (Instance == this) Instance = null;
        }

        public void AddDevMenuItems()
        {
            DevMenu.AddButton("校准现场建筑", () => Calibration.Open(), -119).visible = () => SiteHost;
            DevMenu.AddChoice("切换角色", new[] { "现场", "远程" }, () => (int)CurrentRole,
                i => SetRole((Role)i), -100).visible =
                () => !TryGetComponent<CollaborationRoom>(out var room) || (!room.InRoom && !room.Busy);
            DevMenu.AddChoice("远程视频背景", new[] { "关闭", "开启" },
                () => m_VideoSelected ? 1 : 0, i => SetVideoBackground(i == 1), -97).visible =
                () => CurrentRole == Role.Remote && !InWim && !Calibrating;
            DevMenu.AddChoice("视频周边", new[] { "沉浸", "真实透视" },
                () => VideoPassthrough ? 1 : 0, i =>
                {
                    PlayerPrefs.SetInt(VideoSurroundKey, i);
                    RefreshOffice();
                }, -96).visible = () => VideoBackgroundActive && passthrough && !DesktopSimulator.Active;
            DevMenu.AddSlider("透视放大倍数", () => Mathf.InverseLerp(1f, MaxVideoZoom, VideoZoom), value =>
                {
                    float zoom = Mathf.Lerp(1f, MaxVideoZoom, value);
                    PlayerPrefs.SetFloat(ZoomKey, zoom);
                    m_Video?.SetZoom(zoom);
                }, value => $"{Mathf.Lerp(1f, MaxVideoZoom, value):0.00}×", () => VideoBackgroundActive, -96);
            DevMenu.AddChoice("背景（长按 X）", new[] { "透视", "沉浸式办公室" },
                () => OfficeSelected ? 1 : 0, i => SetOffice(i == 1), -99).visible = () => !InWim && !Calibrating && !m_VideoSelected;
            DevMenu.AddChoice("背景（长按 X）", new[] { "远程视频", "沉浸式办公室" },
                () => OfficeSelected ? 1 : 0, i => SetOffice(i == 1), -99).visible = () => !InWim && !Calibrating && m_VideoSelected;
            DevMenu.AddButton("回到办公桌", () => ActiveOffice?.Show(EntrancePose()), -98).visible =
                () => ActiveOffice != null && !InWim && !InMockView;
            DevMenu.AddChoice("UI样式", new[] { "空间固定UI", "自定义跟随UI" },
                () => RemoteFollowMock.RoleFollows(CurrentRole) ? 1 : 0,
                i =>
                {
                    RemoteFollowMock.SetRoleFollows(CurrentRole, i == 1);
                    ApplyUiLayout();
                }, -90);
            DevMenu.AddSlider("紧凑度", () => RemoteFollowMock.SavedCompactness, value =>
                {
                    RemoteFollowMock.SavedCompactness = value;
                    RefreshCustomLayout();
                }, value => $"{Mathf.RoundToInt(value * 100f)}%", CustomLayoutSelected, -89);
            DevMenu.AddSlider("跟随距离", () => Mathf.InverseLerp(RemoteFollowMock.MinDistanceOffset,
                    RemoteFollowMock.MaxDistanceOffset, RemoteFollowMock.SavedDistanceOffset),
                value =>
                {
                    RemoteFollowMock.SavedDistanceOffset = Mathf.Lerp(RemoteFollowMock.MinDistanceOffset,
                        RemoteFollowMock.MaxDistanceOffset, value);
                    RefreshCustomLayout();
                }, FormatFollowDistance, CustomLayoutSelected, -88);
            DevMenu.AddChoice("View Viewpoint", new[] { "窗口式", "沉浸式" },
                () => RemoteFollowMock.ImmersiveViewpoint ? 1 : 0,
                i =>
                {
                    RemoteFollowMock.ImmersiveViewpoint = i == 1;
                    if (TryGetComponent<RemoteFollowMock>(out var viewer)) viewer.RefreshViewpoint();
                }, -87);
            DevMenu.AddButton("窗口回到面前", RecallWindow, 10);
        }

        bool InMockView => TryGetComponent<RemoteFollowMock>(out var follow) && follow.IsFollowing;

        bool CustomLayoutSelected() => RemoteFollowMock.RoleFollows(CurrentRole);

        void ApplyUiLayout()
        {
            if (TryGetComponent<RemoteFollowMock>(out var follow)) follow.ApplyLayout();
            DevMenu.RefreshRows();
        }

        void RefreshCustomLayout()
        {
            if (TryGetComponent<RemoteFollowMock>(out var follow)) follow.ApplyCustomLayout();
        }

        float FollowBaseDistance() => uiRoots != null && uiRoots.Length > 0 && uiRoots[0] &&
            uiRoots[0].TryGetComponent<BackTraceUIController>(out var window) ? window.viewDistance : 1.8f;

        string FormatFollowDistance(float value)
        {
            float offset = Mathf.Lerp(RemoteFollowMock.MinDistanceOffset, RemoteFollowMock.MaxDistanceOffset, value);
            return $"{FollowBaseDistance() + offset:0.00} m";
        }

        static void RecallWindow()
        {
            var ctl = FindAnyObjectByType<BackTraceUIController>();
            if (ctl && ctl.TryGetComponent<MRPanelPlacer>(out var placer)) placer.Place();
        }

        public void SetRole(Role role)
        {
            if (!IsCollaborating && role != CurrentRole) ApplyRole(role);
        }

        void ApplyRole(Role role)
        {
            if (TryGetComponent<RemoteFollowMock>(out var follow)) follow.StopFollowing();
            if (InWim) ToggleWim();
            if (role != Role.Remote && m_VideoSelected) SetVideoBackground(false);
            CurrentRole = role;
            if (wallPoints) wallPoints.author = role == Role.Remote ? RemoteName : SiteName;
            var composer = FindAnyObjectByType<MessageComposer>(FindObjectsInactive.Include);
            if (composer)
            {
                composer.author = role == Role.Remote ? RemoteName : SiteName;
                composer.authorInitials = role == Role.Remote ? RemoteInitials : SiteInitials;
            }
            RefreshOffice();
            if (tracker) tracker.Calibrate();
            RoleChanged?.Invoke(role);
            DevMenu.RefreshRows();
            DevMenu.Refresh();
            Debug.Log("[SessionRole] " + role);
        }

        void Update()
        {
            if (ActiveOffice != null && Head)
                ActiveOffice.UpdateFocus(InWim, Head.position, Time.unscaledDeltaTime);
            if (DesktopSimulator.Active) return;
            bool down = OVRInput.GetDown(OVRInput.RawButton.X, OVRInput.Controller.LTouch);
            bool held = OVRInput.Get(OVRInput.RawButton.X, OVRInput.Controller.LTouch);
            HandleOfficeInput(down, held, Time.unscaledTime);
        }

        internal void HandleOfficeInput(bool down, bool held, float now)
        {
            if (InWim || Calibrating || !held)
            {
                m_HoldingX = false;
                return;
            }
            if (down)
            {
                m_HoldingX = true;
                m_HoldStart = now;
            }
            if (!m_HoldingX || now - m_HoldStart < OfficeHoldSeconds) return;
            m_HoldingX = false;
            SetOffice(!OfficeSelected);
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused) m_HoldingX = false;
        }

        void SetOffice(bool show)
        {
            if (show == OfficeSelected) return;
            // X temporarily covers the video without changing the normal passthrough preference.
            if (m_VideoSelected)
            {
                m_OfficeOverVideo = show;
                m_Video.SetCovered(show);
            }
            else PlayerPrefs.SetInt(OfficeKey, show ? 1 : 0);
            RefreshOffice();
            DevMenu.RefreshRows();
        }

        void LateUpdate()
        {
            if (VideoBackgroundActive && eye)
                m_Video.UpdateFocus(InWim, eye.transform.position, Time.unscaledDeltaTime);
        }

        void SetVideoBackground(bool active)
        {
            if (active == m_VideoSelected) return;
            if (active && (CurrentRole != Role.Remote || !eye || (m_Video ??= RecordedSite.Load()) == null)) return;
            m_VideoSelected = active;
            m_OfficeOverVideo = false;
            m_HoldingX = false;
            RefreshOffice();
            if (active) m_Video.Show(eye.transform, VideoZoom);
            else m_Video.Hide();
            DevMenu.RefreshRows();
        }

        internal void RefreshOffice()
        {
            bool show = !VideoBackgroundActive && OfficeSelected && !Calibrating && rig && Head && locomotion;
            bool mixedVideo = VideoBackgroundActive && VideoPassthrough;
            if (passthrough) passthrough.enabled = !show && (!VideoBackgroundActive || mixedVideo);
            if (VideoBackgroundActive) m_Video.SetPassthrough(mixedVideo, eye.transform.position);
            if (DesktopSimulator.Active)
            {
                if (!m_Desktop) m_Desktop = FindAnyObjectByType<DesktopSimulator>();
                if (m_Desktop && m_Desktop.simRoom) m_Desktop.simRoom.SetActive(!show && !VideoBackgroundActive);
            }
            if (show == (ActiveOffice != null)) return;
            if (show)
            {
                m_ReturnRig = new Pose(rig.position, rig.rotation);
                ActiveOffice = m_Office ??= new RemoteOffice();
                ActiveOffice.Show(EntrancePose());
                locomotion.BeginOffice(ActiveOffice);
                if (InMockView) locomotion.enabled = false;
            }
            else
            {
                locomotion.EndOffice();
                ActiveOffice.Hide();
                ActiveOffice = null;
                rig.SetPositionAndRotation(m_ReturnRig.position, m_ReturnRig.rotation);
                if (m_Desktop) m_Desktop.AlignLook(m_ReturnRig.rotation);
            }
        }

        internal void BeginCollaboration(Role role, Pose? openingPose = null)
        {
            if (IsCollaborating) return;
            if (InWim) ToggleWim();
            m_RoleBeforeRoom = CurrentRole;
            IsCollaborating = true;
            if (role != CurrentRole) ApplyRole(role);
            else if (TryGetComponent<RemoteFollowMock>(out var follow)) follow.StopFollowing();
            AlignEntrance(openingPose ?? EntrancePose());
            if (wallPoints) wallPoints.BeginRoomPoints();
            if (SiteHost) Calibration.BeginHost();
            DevMenu.RefreshRows();
        }

        internal void EndCollaboration()
        {
            if (!IsCollaborating) return;
            if (Calibrating) Calibration.Finish(false);
            if (InWim) ToggleWim();
            if (SiteHost) Calibration.EndHost();
            if (wallPoints) wallPoints.EndRoomPoints();
            IsCollaborating = false;
            if (CurrentRole == m_RoleBeforeRoom && tracker) tracker.Calibrate();
            SetRole(m_RoleBeforeRoom);
            DevMenu.RefreshRows();
        }

        public void ToggleWim()
        {
            if (!tracker || !worldModel || !Head || !locomotion || Calibrating) return;
            if (TryGetComponent<RemoteFollowMock>(out var follow)) follow.StopFollowing();
            if (!InWim)
            {
                InWim = true;
                m_HallBeforeWim = new Pose(worldModel.position, worldModel.rotation);
                m_HallParent = worldModel.parent;
                // Only reveal the building. The demo ground remains under its inactive root.
                worldModel.SetParent(transform, true);
                worldModel.gameObject.SetActive(true);
                if (SiteHost) Calibration.ShowHall(true);
                // The host may already have walked away from the recorded doorway.
                if (!IsCollaborating || CurrentRole == Role.Remote) PlaceSharedHall(EntrancePose());
                Physics.SyncTransforms();
                if (wallPoints) wallPoints.SetModelSpace(worldModel);
                locomotion.BeginWim(worldModel, FloorY(), wallPoints);
            }
            else
            {
                locomotion.EndWim();
                worldModel.SetParent(m_HallParent, true);
                worldModel.SetPositionAndRotation(m_HallBeforeWim.position, m_HallBeforeWim.rotation);
                if (SiteHost) Calibration.ShowHall(false);
                if (wallPoints) wallPoints.SetModelSpace(SiteHost ? worldModel : null);
                Physics.SyncTransforms();
                InWim = false;
                if (ActiveOffice != null) locomotion.BeginOffice(ActiveOffice);
            }
            WimForeground.SetActive(InWim);
            WimChanged?.Invoke(InWim);
            DevMenu.RefreshRows();
        }

        void OnCalibration()
        {
            if (!Head || !worldModel) return;
            if (SiteHost && (Calibrating || Calibration.Aligned)) return;
            AlignEntrance(EntrancePose());
        }

        void AlignEntrance(Pose origin)
        {
            PlaceSharedHall(origin);
            if (!InWim) return;
            m_HallBeforeWim = new Pose(worldModel.position, worldModel.rotation);
            Physics.SyncTransforms();
            if (wallPoints) wallPoints.RefreshModelPointPoses();
            locomotion.BeginWim(worldModel, FloorY(), wallPoints);
        }

        internal Pose EntrancePose()
        {
            var h = Head;
            Vector3 facing = Vector3.ProjectOnPlane(h.forward, Vector3.up);
            if (facing.sqrMagnitude < .0001f) facing = Vector3.Cross(h.right, Vector3.up);
            return new Pose(new Vector3(h.position.x, FloorY(), h.position.z), Quaternion.LookRotation(facing));
        }

        void PlaceSharedHall(Pose origin)
        {
            Quaternion rotation = origin.rotation * Quaternion.Euler(0f, -tracker.startYaw, 0f);
            // Scale the hall frame itself so the building, colliders and tracked poses agree.
            Vector3 scale = tracker.HallScale;
            worldModel.localScale = scale;
            Vector3 entrance = Vector3.Scale(Vector3.ProjectOnPlane(tracker.startPoint, Vector3.up), scale);
            worldModel.SetPositionAndRotation(origin.position - rotation * entrance, rotation);
        }

        Transform Head => eye ? eye.transform : Camera.main ? Camera.main.transform : null;

        internal float FloorY()
        {
            if (DesktopSimulator.Active || !rig) return 0f;
            var ts = rig.Find("TrackingSpace");
            return ts ? ts.position.y : rig.position.y;
        }
    }
}
