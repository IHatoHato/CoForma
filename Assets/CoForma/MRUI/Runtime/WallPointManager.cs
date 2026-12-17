using System;
using System.Collections.Generic;
using Meta.XR;
using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>
    /// Named points stuck on real walls.
    /// <list type="bullet">
    /// <item>Hold the right index trigger on a surface to place a point and open the "New Point" dialog.</item>
    /// <item>B (right controller) while the ray is on a point: the delete dialog confirms removing it.</item>
    /// </list>
    /// Each point is a Meta spatial anchor (fixed to the real place), saved with its name so it comes back in the
    /// same spot next launch. In the Editor (no headset) points go on a virtual wall 2 m away and are saved by pose.
    /// <para>Remote role (<see cref="SetModelSpace"/>): the ray is cast against the 1:1 hall model's colliders
    /// instead of the real room, and points belong to the model: a separate set, saved in model coordinates
    /// (no spatial anchors), shown only while in model space. Real-room points are hidden meanwhile.</para>
    /// </summary>
    [AddComponentMenu("CoForma/UI/Wall Point Manager")]
    [DefaultExecutionOrder(50)]
    public partial class WallPointManager : MonoBehaviour
    {
        [Header("Scene refs")]
        public ControllerRayPointer pointer;      // right-hand ray
        public PointPopup popup;
        public GameObject markerTemplate;         // inactive WallPoint template
        public EnvironmentRaycastManager environment;
        [Tooltip("EnvironmentDepthManager (Depth API); enabled at runtime only on supported headsets.")]
        public Behaviour depthManager;

        [Header("Behaviour")]
        public string author = "Soy Guo";
        public float maxDistance = 6f;
        [Min(0.1f), Tooltip("Seconds to hold the select trigger before placing a point.")]
        public float placementHoldTime = 0.8f;
        [Tooltip("Gap between the marker and the wall (m), so it never z-fights with the real surface.")]
        public float wallOffset = 0.008f;
        [Tooltip("Editor only: distance of the virtual wall used when there is no depth sensor.")]
        public float editorWallDistance = 2f;

        [Header("Remote (1:1 model)")]
        [Tooltip("Layers of the 1:1 model's colliders used for placing points in the remote role.")]
        public LayerMask modelLayers = ~0;
        [Tooltip("Marking range on the model (m). The virtual hall is walked by stick, so walls can be far away; " +
                 "the right ray is lengthened to match while in model space.")]
        public float modelMaxDistance = 30f;

        const string PrefsKey = "CoForma.WallPoints.v1";
        const string ModelPrefsKey = "CoForma.WallPoints.Model.v1";

        [Serializable] class Saved { public string uuid, voiceId, transcript; public string name; public string author; public Vector3 pos; public Quaternion rot; }
        [Serializable] class SavedList { public List<Saved> items = new List<Saved>(); }

        readonly List<WallPoint> m_RealPoints = new List<WallPoint>();
        readonly List<WallPoint> m_ModelPoints = new List<WallPoint>();
        readonly Dictionary<WallPoint, Pose> m_ModelLocal = new Dictionary<WallPoint, Pose>();
        Transform m_ModelSpace;
        bool m_ModelLoaded;
        float m_PointerRange = -1f;

        List<WallPoint> m_Points => m_ModelSpace ? (m_RoomActive ? m_RoomPoints : m_ModelPoints) : m_RealPoints;

        /// <summary>The points of the current space (real room on-site, the model in the remote role), in placement order.</summary>
        public IReadOnlyList<WallPoint> Points => m_Points;
        /// <summary>True while points are placed on / shown for the 1:1 model (remote role).</summary>
        public bool InModelSpace => m_ModelSpace != null;
        /// <summary>Raised after a point is added or removed.</summary>
        public event Action PointsChanged;
        /// <summary>Set while another text field has the keyboard to block point input.</summary>
        public static bool InputBlocked;
        internal bool RestorationFocused { get; set; }
        internal bool IsPlacing => m_PlacementPreview != null;
        internal WallPoint PlacementPreview => m_PlacementPreview;
        internal float PlacementProgress => Mathf.Clamp01((Time.unscaledTime - m_PlacementStart) / Mathf.Max(.1f, placementHoldTime));
        internal event Action<WallPoint> PlacementConfirmed;
        WallPoint m_PlacementPreview;
        Pose m_PlacementLocal;
        RemoteFollowMock m_PlacementFollow;
        float m_PlacementStart;
        WallPoint m_Ghost;
        WallPoint m_PendingDelete;
        bool m_Busy;

        bool UseAnchors => !Application.isEditor && OVRManager.isHmdPresent;

        void Start()
        {
            if (markerTemplate) markerTemplate.SetActive(false);
            // Depth API: enabling these on unsupported devices (or in the Editor) only logs errors.
            if (EnvironmentRaycastManager.IsSupported)
            {
                if (depthManager) depthManager.enabled = true;
                if (environment) environment.enabled = true;
            }
            if (!OVRPermissionsRequester.IsPermissionGranted(OVRPermissionsRequester.Permission.Scene))
                OVRPermissionsRequester.Request(new[] { OVRPermissionsRequester.Permission.Scene });
            LoadSaved();
        }

        void Update()
        {
            if (m_PlacementPreview)
            {
                if (!pointer || !pointer.IsActive || !pointer.SelectHeld) CancelPlacement();
                else AdvancePlacement();
                return;
            }

            if (ControllerRayPointer.ModalRoot) return;
            if (!pointer || !popup || m_Busy || popup.IsOpen || !pointer.IsActive || InputBlocked || DevMenu.IsOpen || RestorationFocused)
                return;

            bool bDown = OVRInput.GetDown(OVRInput.RawButton.B, OVRInput.Controller.RTouch) || DesktopSimulator.BButtonDown;
            RemoteFollowMock follow = null;
            var session = SessionRoleManager.Instance;
            if (session && session.TryGetComponent<RemoteFollowMock>(out var remote) && remote.IsFollowing)
                follow = remote;

            if (bDown)
            {
                if (Voice && Voice.Recording) Voice.CancelPointInteraction();
                else if (Voice && Voice.PhotoOpen) Voice.CloseViewpoint();
                else if (Restoration && Restoration.TryDeleteHovered()) return;
                else if (follow && follow.FollowingLive)
                {
                    if (pointer.Hovered is WallPoint pin && follow.IsLivePin(pin)) AskDelete(pin);
                    else follow.StopFollowing();
                }
                else if (follow) follow.CancelPointInteraction();
                else if (pointer.Hovered is WallPoint wp && m_Points.Contains(wp)) AskDelete(wp);
                return;
            }

            if ((follow && follow.FollowingLive) || !pointer.SelectPressedThisFrame || pointer.Hovered) return;
            Ray ray = pointer.CurrentRay;
            m_PlacementPreview = follow ? follow.BeginPlacement(ray) : PreviewPoint(ray, "");
            if (!m_PlacementPreview) return;
            m_PlacementFollow = follow;
            if (SharedSurface && !follow) m_PlacementLocal = ToModel(m_PlacementPreview.transform);
            m_PlacementStart = Time.unscaledTime;
            m_PlacementPreview.ShowPlacementProgress(0f);
        }

        void AdvancePlacement()
        {
            float progress = PlacementProgress;
            if (progress < 1f)
            {
                m_PlacementPreview.ShowPlacementProgress(progress);
                return;
            }

            var preview = m_PlacementPreview;
            var follow = m_PlacementFollow;
            m_PlacementPreview = null;
            m_PlacementFollow = null;
            preview.ClearPlacementProgress();
            if (follow) follow.CompletePlacement(preview);
            else
            {
                m_Ghost = preview;
                popup.OpenAdd(author, OnAddClosed);
            }
        }

        internal void CancelPlacement()
        {
            if (m_PlacementPreview)
            {
                if (m_PlacementFollow) m_PlacementFollow.DiscardPlacement(m_PlacementPreview);
                else Destroy(m_PlacementPreview.gameObject);
            }
            m_PlacementPreview = null;
            m_PlacementFollow = null;
        }

        void OnDisable() => CancelPlacement();

        void OnApplicationFocus(bool focused)
        {
            if (!focused) CancelPlacement();
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) CancelPlacement();
            if (paused) FlushProject();
        }

        // ------------------------------------------------------------------ space (real room / 1:1 model)

        /// <summary>
        /// Remote role: place and show points on <paramref name="model"/> (the 1:1 hall). null = back to the real room.
        /// Model points keep their model-local pose, so they follow the model wherever it is placed.
        /// </summary>
        public void SetModelSpace(Transform model)
        {
            CancelPlacement();
            if (popup && popup.IsOpen) popup.Close(false);
            m_ModelSpace = model;
            if (pointer)
            {
                if (m_PointerRange < 0f) m_PointerRange = pointer.maxDistance;
                pointer.maxDistance = model ? Mathf.Max(m_PointerRange, ModelRange) : m_PointerRange;
            }
            foreach (var p in m_RealPoints) if (p) p.gameObject.SetActive(model == null);
            if (m_RoomActive)
            {
                foreach (var p in m_ModelPoints) if (p) p.gameObject.SetActive(false);
                RefreshModelPointPoses();
                foreach (var p in m_RoomPoints) if (p) p.gameObject.SetActive(model != null);
                PointsChanged?.Invoke();
                return;
            }
            if (model != null)
            {
                if (!m_ModelLoaded) LoadModelSaved();
                foreach (var p in m_ModelPoints)
                {
                    if (!p) continue;
                    p.gameObject.SetActive(true);
                }
                RefreshModelPointPoses();
            }
            else foreach (var p in m_ModelPoints) if (p) p.gameObject.SetActive(false);
            PointsChanged?.Invoke();
        }

        internal void RefreshModelPointPoses()
        {
            if (!m_ModelSpace) return;
            if (SharedSurface && !m_PlacementFollow)
            {
                // A user may fly or turn in WIM while naming the point.
                var pending = m_PlacementPreview ? m_PlacementPreview : m_Ghost;
                if (pending) pending.transform.SetPositionAndRotation(
                    m_ModelSpace.TransformPoint(m_PlacementLocal.position), m_ModelSpace.rotation * m_PlacementLocal.rotation);
            }
            foreach (var p in m_Points)
                if (p && m_ModelLocal.TryGetValue(p, out var local))
                    p.transform.SetPositionAndRotation(m_ModelSpace.TransformPoint(local.position),
                        m_ModelSpace.rotation * local.rotation);
        }

        // ------------------------------------------------------------------ add

        internal WallPoint PreviewPoint(Ray ray, string name, bool useModel = true)
        {
            if (!markerTemplate || !FindWall(ray, out Vector3 point, out Vector3 normal, useModel)) return null;
            return SpawnMarker(point + normal * wallOffset, WallRotation(normal), name, true);
        }

        internal bool TryOnSiteSurface(Ray ray, out Vector3 point, out Vector3 normal) =>
            FindWall(ray, out point, out normal, false);

        internal void CommitModelPoint(WallPoint point, bool demo = false, string placedBy = null)
        {
            if (!m_ModelSpace || !point || !point.isGhost) return;
            point.Clicked += OpenDetails;
            point.author = placedBy ?? author;
            point.Solidify();
            m_Points.Add(point);
            m_ModelLocal[point] = ToModel(point.transform);
            if (m_RoomActive) PublishPoint(point, demo);
            else SaveModel();
            PointsChanged?.Invoke();
        }

        internal void ShowModelPoints(bool visible)
        {
            if (!m_ModelSpace) return;
            foreach (var point in m_Points)
                if (point) point.gameObject.SetActive(visible);
        }

        void Update2Ghost()
        {
            if (m_Ghost != null && popup.IsOpen && popup.CurrentMode == PointPopup.Mode.Add)
                m_Ghost.SetName(popup.EnteredName);
        }

        void LateUpdate()
        {
            Update2Ghost();
            if (m_RoomActive) TickProject();
        }

        async void OnAddClosed(bool confirmed, string name)
        {
            var ghost = m_Ghost;
            m_Ghost = null;
            if (ghost == null) return;
            if (!confirmed)
            {
                ghost.Remove(() => Destroy(ghost.gameObject));
                return;
            }
            if (string.IsNullOrWhiteSpace(name)) name = "Point " + (m_Points.Count + 1);
            ghost.SetName(name.Trim());
            if (m_ModelSpace)
            {
                CommitModelPoint(ghost);
                PlacementConfirmed?.Invoke(ghost);
                return;
            }
            ghost.Clicked += OpenDetails;
            ghost.author = author;
            ghost.Solidify();
            m_Points.Add(ghost);
            PointsChanged?.Invoke();
            PlacementConfirmed?.Invoke(ghost);

            if (UseAnchors)
            {
                m_Busy = true;
                try
                {
                    var anchor = ghost.gameObject.AddComponent<OVRSpatialAnchor>();
                    if (await anchor.WhenLocalizedAsync())
                    {
                        var res = await anchor.SaveAnchorAsync();
                        if (res.Success) ghost.uuid = anchor.Uuid;
                        else Debug.LogWarning("[WallPoints] Saving anchor failed: " + res.Status);
                    }
                    else Debug.LogWarning("[WallPoints] Anchor could not be localized.");
                }
                finally { m_Busy = false; }
            }
            SaveAll();
        }

        // ------------------------------------------------------------------ delete

        internal void AskDelete(WallPoint wp)
        {
            m_PendingDelete = wp;
            popup.OpenDelete(wp.pointName, string.IsNullOrEmpty(wp.author) ? author : wp.author, OnDeleteClosed);
        }

        async void OnDeleteClosed(bool confirmed, string _)
        {
            var wp = m_PendingDelete;
            m_PendingDelete = null;
            if (!confirmed || wp == null) return;
            if (m_RoomPoints.Contains(wp))
            {
                DeleteRoomPoint(wp);
                return;
            }
            RemoteFollowMock.DeleteVoice(wp);
            if (m_ModelPoints.Remove(wp))
            {
                m_ModelLocal.Remove(wp);
                PointsChanged?.Invoke();
                SaveModel();
                wp.Remove(() => Destroy(wp.gameObject));
                return;
            }
            m_RealPoints.Remove(wp);
            PointsChanged?.Invoke();
            SaveAll();
            var anchor = wp.GetComponent<OVRSpatialAnchor>();
            if (anchor != null && anchor.Created)
            {
                var res = await anchor.EraseAnchorAsync();
                if (!res.Success) Debug.LogWarning("[WallPoints] Erasing anchor failed: " + res.Status);
            }
            if (wp) wp.Remove(() => Destroy(wp.gameObject));
        }

        // ------------------------------------------------------------------ placement

        bool FindWall(Ray ray, out Vector3 point, out Vector3 normal, bool useModel)
        {
            point = normal = default;
            if (useModel && m_ModelSpace)
            {
                // Remote role: stick to the 1:1 model's surfaces (the nearest model collider along the ray).
                var hits = Physics.RaycastAll(ray, ModelRange,
                    modelLayers, QueryTriggerInteraction.Ignore);
                float best = float.MaxValue;
                foreach (var h in hits)
                {
                    if (h.distance >= best || !h.collider.transform.IsChildOf(m_ModelSpace)) continue;
                    best = h.distance;
                    point = h.point;
                    normal = h.normal;
                }
                if (best == float.MaxValue) return false;
                if (Vector3.Dot(normal, ray.direction) > 0f) normal = -normal; // back face hit: face the user
                return true;
            }
            if (DesktopSimulator.Active)
            {
                // Desktop simulation: the stand-in room has real colliders (UI colliders are triggers, so ignored).
                if (Physics.Raycast(ray, out var simHit, maxDistance, ~0, QueryTriggerInteraction.Ignore))
                {
                    point = simHit.point;
                    normal = simHit.normal;
                    return true;
                }
                return false;
            }
            if (EnvironmentRaycastManager.IsSupported && environment != null && environment.isActiveAndEnabled)
            {
                if (environment.Raycast(ray, out var hit, maxDistance) && hit.status == EnvironmentRaycastHitStatus.Hit)
                {
                    point = hit.point;
                    normal = hit.normalConfidence > 0.2f ? hit.normal : -ray.direction;
                    return true;
                }
                return false;
            }
            if (Application.isEditor)
            {
                // No depth sensor: a virtual wall facing the user.
                point = ray.origin + ray.direction * editorWallDistance;
                normal = -ray.direction;
                normal.y = 0f;
                normal = normal.sqrMagnitude > 1e-4f ? normal.normalized : Vector3.back;
                return true;
            }
            return false;
        }

        // Marker lies flat on the surface: its front (-Z) looks out of the wall, upright where possible.
        static Quaternion WallRotation(Vector3 normal)
        {
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, normal);
            if (up.sqrMagnitude < 1e-3f) // floor / ceiling: keep it readable from the user's side
                up = Vector3.ProjectOnPlane(Camera.main ? Camera.main.transform.forward : Vector3.forward, normal);
            return Quaternion.LookRotation(-normal, up.normalized);
        }

        internal WallPoint SpawnMarker(Vector3 pos, Quaternion rot, string name, bool ghost)
        {
            var go = Instantiate(markerTemplate, pos, rot);
            go.name = "WallPoint";
            go.SetActive(true);
            var wp = go.GetComponent<WallPoint>();
            wp.Held += BeginVoice;
            wp.HoldReleased += EndVoice;
            wp.SetName(name);
            wp.Appear(ghost);
            return wp;
        }

        // ------------------------------------------------------------------ persistence

        static RemoteFollowMock Voice => SessionRoleManager.Instance
            ? SessionRoleManager.Instance.GetComponent<RemoteFollowMock>() : null;

        static void BeginVoice(WallPoint point) => Voice?.BeginPointVoice(point);
        static void EndVoice(WallPoint point, bool save) => Voice?.EndPointVoice(point, save);
        static void OpenDetails(WallPoint point)
        {
            if (SessionRoleManager.Instance)
                SessionRoleManager.Instance.GetComponent<OnSiteRestoration>()?.SelectPoint(point);
        }

        static void RestoreVoice(WallPoint point, Saved saved)
        {
            if (Guid.TryParseExact(saved.voiceId, "N", out _)) point.VoiceId = saved.voiceId;
            point.Transcript = saved.transcript;
            point.Clicked += OpenDetails;
        }

        internal bool SaveVoice(WallPoint point)
        {
            if (m_RoomPoints.Contains(point)) return true;
            if (m_ModelPoints.Contains(point)) SaveModel();
            else if (m_RealPoints.Contains(point)) SaveAll();
            else return false;
            return true;
        }

        void SaveAll()
        {
            var list = new SavedList();
            foreach (var p in m_RealPoints)
            {
                if (p == null) continue;
                list.items.Add(new Saved
                {
                    voiceId = p.VoiceId, transcript = p.Transcript,
                    uuid = p.uuid == Guid.Empty ? "" : p.uuid.ToString(),
                    name = p.pointName,
                    author = p.author,
                    pos = p.transform.position,
                    rot = p.transform.rotation,
                });
            }
            PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(list));
            PlayerPrefs.Save();
        }

        Pose ToModel(Transform t)
        {
            return new Pose(m_ModelSpace.InverseTransformPoint(t.position), Quaternion.Inverse(m_ModelSpace.rotation) * t.rotation);
        }

        // Model points: pose in the model's local frame (the model is re-placed every time the remote role starts).
        void SaveModel()
        {
            var list = new SavedList();
            foreach (var p in m_ModelPoints)
            {
                if (p == null || !m_ModelLocal.TryGetValue(p, out var lp)) continue;
                list.items.Add(new Saved { voiceId = p.VoiceId, transcript = p.Transcript, uuid = "", name = p.pointName, author = p.author, pos = lp.position, rot = lp.rotation });
            }
            PlayerPrefs.SetString(ModelPrefsKey, JsonUtility.ToJson(list));
            PlayerPrefs.Save();
        }

        void LoadModelSaved()
        {
            m_ModelLoaded = true;
            var json = PlayerPrefs.GetString(ModelPrefsKey, "");
            if (string.IsNullOrEmpty(json) || !m_ModelSpace) return;
            var list = JsonUtility.FromJson<SavedList>(json);
            if (list == null) return;
            foreach (var s in list.items)
            {
                var wp = SpawnMarker(m_ModelSpace.TransformPoint(s.pos), m_ModelSpace.rotation * s.rot, s.name, false);
                wp.author = s.author;
                RestoreVoice(wp, s);
                m_ModelPoints.Add(wp);
                m_ModelLocal[wp] = new Pose(s.pos, s.rot);
            }
        }

        async void LoadSaved()
        {
            var json = PlayerPrefs.GetString(PrefsKey, "");
            if (string.IsNullOrEmpty(json)) return;
            var list = JsonUtility.FromJson<SavedList>(json);
            if (list == null || list.items.Count == 0) return;

            if (!UseAnchors)
            {
                foreach (var s in list.items) Restore(s, null);
                return;
            }

            var byId = new Dictionary<Guid, Saved>();
            foreach (var s in list.items)
                if (Guid.TryParse(s.uuid, out var g)) byId[g] = s;
            if (byId.Count == 0) return;

            m_Busy = true;
            try
            {
                var unbound = new List<OVRSpatialAnchor.UnboundAnchor>();
                var res = await OVRSpatialAnchor.LoadUnboundAnchorsAsync(byId.Keys, unbound);
                if (!res.Success) { Debug.LogWarning("[WallPoints] Loading anchors failed: " + res.Status); return; }
                foreach (var u in unbound)
                {
                    if (!byId.TryGetValue(u.Uuid, out var s)) continue;
                    if (!await u.LocalizeAsync()) { Debug.LogWarning("[WallPoints] Anchor not found in this space: " + s.name); continue; }
                    Restore(s, u);
                }
            }
            finally { m_Busy = false; }
        }

        void Restore(Saved s, OVRSpatialAnchor.UnboundAnchor? unbound)
        {
            Vector3 pos = s.pos;
            Quaternion rot = s.rot;
            if (unbound.HasValue && unbound.Value.TryGetPose(out var pose)) { pos = pose.position; rot = pose.rotation; }
            var wp = SpawnMarker(pos, rot, s.name, false);
            wp.author = s.author;
            RestoreVoice(wp, s);
            if (unbound.HasValue)
            {
                var anchor = wp.gameObject.AddComponent<OVRSpatialAnchor>();
                unbound.Value.BindTo(anchor);
                wp.uuid = unbound.Value.Uuid;
            }
            m_RealPoints.Add(wp);
            if (m_ModelSpace) wp.gameObject.SetActive(false); // loaded while remote: real-room points stay hidden
            PointsChanged?.Invoke();
        }
    }
}
