using System.Collections.Generic;
using UnityEngine;

namespace CoForma.MRUI
{
    [DefaultExecutionOrder(60)]
    internal sealed partial class OnSiteRestoration : MonoBehaviour
    {
        const string ColumnName = "Column C-03";
        const string AssetPath = "OnSiteRestoration/";
        static readonly (string meshName, string author, string finish, string notes)[] Versions =
        {
            ("MinhouHall_Column", "MJ", "Weathered red",
                "The narrow post has a nearly straight profile. Check the faded finish and the gap around the foot."),
            ("MinhouHall_Column_V2", "SG", "Deep red",
                "The middle profile tapers toward the beam. Compare the dark red grain with the adjacent timber."),
            ("MinhouHall_Column_V3", "EC", "Vermilion",
                "The widest post has a fresh vermilion finish. Check the fit at the base and under the beam.")
        };

        enum Page { Closed, Notes, Versions, Placement }

        sealed class ModelPoint
        {
            public WallPoint marker;
            public bool demoViewpoint, useCapturedPhoto;
            public string modelId, viewpointId;
            public SessionRoleManager.Role role;
            public bool inWim, following, shared;
            public ModelPreviewGraphic eye;
            public Canvas canvas;
            public int canvasOrder;
            public Spring eyeReveal = new Spring(.42f, .85f);
            public RestorationColumn column;
            public int version = Versions.Length - 1;
        }

        readonly Dictionary<WallPoint, ModelPoint> m_Points = new();
        readonly Material[] m_Materials = new Material[Versions.Length];
        SessionRoleManager m_Session;
        WallPointManager m_WallPoints;
        BackTraceUIController m_Window;
        ControllerRayPointer m_Pointer;
        GameObject m_Root, m_DemoRoot;
        RemoteFollowMock m_Voice;
        readonly Mesh[] m_Meshes = new Mesh[Versions.Length];
        Material m_OutlineMaterial;
        ModelPoint m_Selected;
        Page m_Page;

        internal void Initialize(SessionRoleManager session)
        {
            m_Session = session;
            m_WallPoints = session.wallPoints;
            m_Pointer = m_WallPoints.pointer;
            if (session.uiRoots != null && session.uiRoots.Length > 0 && session.uiRoots[0])
                session.uiRoots[0].TryGetComponent(out m_Window);
            for (int i = 0; i < Versions.Length; i++)
            {
                var asset = Resources.Load<GameObject>(AssetPath + Versions[i].meshName);
                if (asset && asset.GetComponentInChildren<MeshFilter>() is MeshFilter filter)
                    m_Meshes[i] = filter.sharedMesh;
                m_Materials[i] = Resources.Load<Material>(AssetPath + "Column_V" + (i + 1));
                if (m_Meshes[i] && m_Materials[i] && m_Materials[i].mainTexture) continue;
                Debug.LogError($"[OnSiteRestoration] Missing mesh, material or texture for column V{i + 1}.");
                enabled = false;
                return;
            }

            var outline = Resources.Load<Shader>(AssetPath + "ColumnOutline");
            if (outline) m_OutlineMaterial = new Material(outline);
            else Debug.LogError("[OnSiteRestoration] Missing column outline shader.");
            m_Root = new GameObject("On-site restoration");
            m_Root.transform.SetParent(transform, false);
            m_DemoRoot = new GameObject("Demo model points");
            m_DemoRoot.transform.SetParent(m_Root.transform, false);
            m_Voice = GetComponent<RemoteFollowMock>();
            BuildPanels();
            BuildViewpoint();
            m_Voice.JournalChanged += JournalChanged;
            m_Session.WimChanged += ModeChanged;
            m_Session.RoleChanged += OnRoleChanged;
            OnRoleChanged(m_Session.CurrentRole);
        }

        void Update()
        {
            if (!m_Root || !m_Root.activeInHierarchy) return;
            if (m_Selected != null && (!m_Selected.marker || !m_Selected.marker.gameObject.activeInHierarchy))
                ClosePoint();
            if (m_Editing)
            {
                UpdateNoteEditor();
                return;
            }
            bool blocked = InputBlocked;
            if (m_Selected?.column)
                m_Selected.column.SetEditable(m_Page == Page.Placement && !blocked);
            if (blocked || !m_Pointer.IsActive) return;
            bool back = OVRInput.GetDown(OVRInput.RawButton.B, OVRInput.Controller.RTouch) || DesktopSimulator.BButtonDown;
            if (m_CameraOpen)
            {
                if (back) EndCamera();
                return;
            }
            if (m_Voice.Recording) return;
            if (back && m_Selected != null)
            {
                if (TryDeleteHovered()) return;
                if (m_Page == Page.Placement) Open(Page.Versions);
                else if (m_Page == Page.Versions) Open(Page.Notes);
                else if (m_ShowTakes) ShowTakes(false);
                else ClosePoint();
                return;
            }
            if (m_Pointer.SelectHeld || !(OVRInput.GetDown(OVRInput.RawButton.A, OVRInput.Controller.RTouch) ||
                DesktopSimulator.AButtonDown)) return;
            if (m_Pointer.Hovered is WallPoint target && m_Points.TryGetValue(target, out var demo))
            {
                ToggleDemo(demo);
                if (demo.shared) m_WallPoints.PublishDemoLabel(target);
            }
            else if (!m_Voice.FollowingLive && !m_Pointer.Hovered && m_Selected == null) PlacePoint(m_Pointer.CurrentRay);
        }

        bool InputBlocked => m_Session.Calibrating || m_Voice.InImmersiveViewpoint || DevMenu.IsOpen || DesktopSimulator.KeyboardCaptured ||
            m_WallPoints.IsPlacing || (m_WallPoints.popup && m_WallPoints.popup.IsOpen);

        internal bool TryDeleteHovered()
        {
            if (!isActiveAndEnabled || !m_Root || InputBlocked || m_CameraOpen || m_Voice.Recording ||
                ControllerRayPointer.ModalRoot || m_Pointer.SelectHeld) return false;

            if (m_Pointer.Hovered is RestorationColumn column)
            {
                foreach (var point in m_Points.Values)
                {
                    if (point.column != column) continue;
                    m_WallPoints.popup.OpenDelete(ColumnName, point.marker.author, (confirmed, _) =>
                    {
                        if (!confirmed || !column || point.column != column || !point.marker) return;
                        RemoveColumn(point);
                        if (point.shared) m_WallPoints.PublishColumn(point.marker, point.version, null);
                    }, model: true);
                    return true;
                }
            }

            if (m_Pointer.Hovered is not WallPoint marker || !m_Points.TryGetValue(marker, out var demo)) return false;
            if (demo.shared) m_WallPoints.AskDelete(marker);
            else m_WallPoints.popup.OpenDelete(marker.pointName, marker.author, (confirmed, _) =>
            {
                if (!confirmed || !marker || !m_Points.ContainsKey(marker)) return;
                ForgetPoint(marker);
                RemoteFollowMock.DeleteVoice(marker);
                try { PointJournal.Delete(demo.demoViewpoint ? demo.modelId : demo.viewpointId); }
                catch (System.IO.IOException error) { Debug.LogWarning(error.Message); }
                marker.Remove(() => Destroy(marker.gameObject));
            });
            return true;
        }

        void RemoveColumn(ModelPoint point)
        {
            if (!point.column) return;
            point.column.Changed = null;
            point.column.gameObject.SetActive(false);
            Destroy(point.column.gameObject);
            point.column = null;
            if (m_Selected == point && m_Page == Page.Placement) Open(Page.Versions);
        }

        void ToggleDemo(ModelPoint demo)
        {
            bool selected = m_Selected == demo;
            if (selected) ClosePoint();
            var marker = demo.marker;
            m_Voice.CloseViewpoint(marker);
            demo.demoViewpoint = !demo.demoViewpoint;
            marker.VoiceId = demo.demoViewpoint ? demo.viewpointId : demo.modelId;
            marker.Transcript = "";
            marker.SetName(demo.demoViewpoint ? "Point E" : "Point F");
            if (demo.column) demo.column.gameObject.SetActive(!demo.demoViewpoint);
            marker.VoiceFeedback("");
            marker.Pulse();
            if (selected) SelectPoint(marker);
        }

        void PlacePoint(Ray ray)
        {
            if (m_WallPoints.SharedSurface)
            {
                var shared = m_WallPoints.PreviewPoint(ray, "Point F");
                if (shared) m_WallPoints.CommitModelPoint(shared, true);
                return;
            }
            Vector3 position = ray.GetPoint(m_WallPoints.editorWallDistance);
            if (m_WallPoints.TryOnSiteSurface(ray, out var hit, out var normal))
                position = hit + normal * m_WallPoints.wallOffset;

            var marker = m_WallPoints.SpawnMarker(position, Quaternion.LookRotation(ray.direction), "Point F", false);
            marker.name = "Restoration point " + ColumnName;
            marker.transform.SetParent(m_DemoRoot.transform, true);
            marker.author = m_WallPoints.author;
            marker.gameObject.AddComponent<FaceUserBillboard>();
            marker.Clicked += SelectPoint;
            RegisterDemo(marker, false);
        }

        internal void AttachRoomDemo(WallPoint marker)
        {
            if (!m_Root) return;
            RegisterDemo(marker, true);
            SetRoomDemoLabel(marker, marker.pointName);
        }

        internal void SetRoomDemoLabel(WallPoint marker, string label)
        {
            if (m_Points.TryGetValue(marker, out var demo) && demo.shared && demo.demoViewpoint != (label == "Point E"))
                ToggleDemo(demo);
        }

        internal void ForgetPoint(WallPoint marker)
        {
            if (m_Selected?.marker == marker) ClosePoint();
            if (m_Voice) m_Voice.CloseViewpoint(marker);
            if (m_Points.TryGetValue(marker, out var demo)) RemoveColumn(demo);
            m_Points.Remove(marker);
        }

        void RegisterDemo(WallPoint marker, bool shared)
        {
            var eye = AddEye(marker);
            var canvas = marker.initialLabel.canvas;
            m_Points.Add(marker, new ModelPoint
            {
                marker = marker, eye = eye, canvas = canvas, canvasOrder = canvas.sortingOrder, shared = shared,
                modelId = marker.VoiceId, viewpointId = shared ? marker.VoiceId+"e" : System.Guid.NewGuid().ToString("N"),
                role = m_Session.CurrentRole, inWim = m_Session.InWim, following = m_Voice.IsFollowing
            });
        }

        internal void SelectPoint(WallPoint marker) => OpenPointNotes(marker, toggle: true);

        internal void OpenPointNotes(WallPoint marker, bool toggle = false)
        {
            if (!m_Root || !marker || marker.isGhost || InputBlocked || m_Voice.Recording || m_CameraOpen) return;
            if (m_Selected?.marker == marker)
            {
                if (toggle) ClosePoint();
                else Open(Page.Notes);
                return;
            }
            ClearSelection();
            if (!m_Points.TryGetValue(marker, out var point))
                point = new ModelPoint { marker = marker };
            m_Selected = point;
            m_LayoutPoint = point;
            SetEye(point, true);
            m_WindowPlaced = false;
            var head = m_Session.eye.transform;
            Vector3 toPoint = marker.transform.position - head.position;
            Vector3 forward = toPoint.sqrMagnitude > .01f ? toPoint.normalized : head.forward;
            m_PanelRoot.SetPositionAndRotation(
                head.position + forward * Mathf.Clamp(toPoint.magnitude - .04f, .75f, m_Pointer.maxDistance - .65f),
                Quaternion.LookRotation(forward, Vector3.up));
            m_PanelRoot.localScale = Vector3.one * (.00062f * Vector3.Distance(m_PanelRoot.position, head.position));
            Open(Page.Notes);
        }

        void Open(Page page)
        {
            m_Page = page;
            if (page == Page.Notes) ShowTakes(false);
            bool showWindow = page == Page.Versions || page == Page.Placement;
            if (showWindow && !m_WindowPlaced) PlaceModelWindow();
            m_ModelGrabBar.enabled = showWindow;
            m_WallPoints.RestorationFocused = page != Page.Closed;
            if (m_Window) m_Window.SetRestorationFocus(showWindow, m_ShapeMaterial);
            if (m_Selected?.column)
                m_Selected.column.SetEditable(page == Page.Placement && !InputBlocked);
            RefreshPanels();
        }

        void ChooseVersion(int version)
        {
            if (!HasModel || InputBlocked) return;
            m_Selected.version = version;
            if (m_Selected.shared) m_WallPoints.PublishColumn(m_Selected.marker,version,m_Selected.column);
            if (m_Selected.column)
                m_Selected.column.SetVersion(m_Meshes[version], m_Materials[version]);
            RefreshVersions();
        }

        internal void ApplySharedColumn(WallPoint marker, int version, bool placed, Vector3 position, Quaternion rotation, float size)
        {
            if (!m_Points.TryGetValue(marker, out var point) || !point.shared) return;
            if (placed && point.column && point.column.Dragging) return;
            point.version = version;
            if (!placed) RemoveColumn(point);
            else
            {
                if (!point.column)
                {
                    var go = new GameObject("Shared " + ColumnName);
                    go.transform.SetParent(m_Session.worldModel, false);
                    point.column = go.AddComponent<RestorationColumn>();
                    point.column.Initialize(m_OutlineMaterial);
                    point.column.Changed = () => m_WallPoints.PublishColumn(marker,point.version,point.column);
                }
                var t = point.column.transform;
                t.SetLocalPositionAndRotation(position,rotation);
                t.localScale = Vector3.one * size;
                point.column.SetVersion(m_Meshes[version],m_Materials[version]);
                point.column.gameObject.SetActive(m_WallPoints.SharedSurface && !point.demoViewpoint);
            }
            if (m_Selected == point) RefreshVersions();
        }

        void TryOnBuilding()
        {
            if (!HasModel || InputBlocked) return;
            if (m_Voice.FollowingLive)
            {
                // A video projection has no physical depth. Restore the model pose before placement.
                var marker = m_Selected.marker;
                m_Session.ToggleWim();
                if (!m_Session.InWim || !marker) return;
                OpenPointNotes(marker);
                if (SelectedMarker != marker || !HasModel) return;
            }
            if (!m_Selected.column)
            {
                var head = m_Session.eye.transform;
                Vector3 towardEye = Vector3.ProjectOnPlane(head.position - m_Selected.marker.transform.position, Vector3.up).normalized;
                if (towardEye.sqrMagnitude < .01f) towardEye = -Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
                Vector3 start = m_Selected.marker.transform.position + towardEye * .35f - head.right * .34f;
                Vector3 floor = FloorPosition(start);
                if (m_Selected.shared)
                {
                    var local = m_Session.worldModel.InverseTransformPoint(start);
                    local.y = 0;
                    ApplySharedColumn(m_Selected.marker,m_Selected.version,true,local,Quaternion.identity,1);
                    m_WallPoints.PublishColumn(m_Selected.marker,m_Selected.version,m_Selected.column);
                    Open(Page.Placement);
                    return;
                }
                var go = new GameObject("Placed " + ColumnName);
                go.transform.SetParent(m_DemoRoot.transform, false);
                go.transform.position = floor;
                m_Selected.column = go.AddComponent<RestorationColumn>();
                m_Selected.column.Initialize(m_OutlineMaterial);
                var version = m_Selected.version;
                m_Selected.column.SetVersion(m_Meshes[version], m_Materials[version]);
            }

            Open(Page.Placement);
        }

        Vector3 FloorPosition(Vector3 near)
        {
            var ray = new Ray(near + Vector3.up * .1f, Vector3.down);
            if (m_WallPoints.TryOnSiteSurface(ray, out var floor, out var normal) && normal.y > .55f)
                return floor;

            var trackingSpace = m_Session.rig ? m_Session.rig.Find("TrackingSpace") : null;
            near.y = DesktopSimulator.Active || !trackingSpace ? 0f : trackingSpace.position.y;
            return near;
        }

        bool HasModel => m_Selected != null && m_Selected.eye && !m_Selected.demoViewpoint;
        internal void ClosePoint()
        {
            if (m_Selected == null) return;
            EndCamera();
            ClearSelection();
            Open(Page.Closed);
        }

        void ClearSelection()
        {
            if (m_Editing) EndNoteEdit();
            if (m_Selected != null)
            {
                if (m_Voice.IsRecording(m_Selected.marker)) m_Voice.EndPointVoice(m_Selected.marker, false);
                m_Voice.StopNotePlayback();
                SetEye(m_Selected, false);
                if (m_Selected.column) m_Selected.column.SetEditable(false);
            }
            m_Selected = null;
        }

        static void SetEye(ModelPoint point, bool selected)
        {
            if (!point.eye || !point.marker) return;
            point.eyeReveal.target = selected ? 1f : 0f;
            point.marker.initialLabel.enabled = true;
            point.eye.enabled = true;
            point.canvas.sortingOrder = selected ? FocusSortingOrder + 2 : point.canvasOrder;
        }

        void OnRoleChanged(SessionRoleManager.Role role)
        {
            ClosePoint();
            SnapRestorationTransitions();
            RefreshDemoPoints();
        }

        void ModeChanged(bool inWim)
        {
            m_Voice.CloseViewpoint();
            ClosePoint();
            SnapRestorationTransitions();
            RefreshDemoPoints();
        }

        internal void RefreshDemoPoints()
        {
            foreach (var demo in m_Points.Values)
            {
                bool active = demo.shared ? m_WallPoints.SharedSurface :
                    demo.role == m_Session.CurrentRole && demo.inWim == m_Session.InWim && demo.following == m_Voice.IsFollowing;
                demo.marker.gameObject.SetActive(active);
                if (demo.column) demo.column.gameObject.SetActive(active && !demo.demoViewpoint);
            }
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused && m_Selected?.column) m_Selected.column.CancelDrag();
        }

        void OnApplicationPause(bool paused)
        {
            if (paused && m_CameraOpen) EndCamera();
            if (paused && m_Selected?.column) m_Selected.column.CancelDrag();
        }

        void OnDisable()
        {
            if (m_Root) ClosePoint();
        }

        void OnDestroy()
        {
            if (m_Voice) m_Voice.JournalChanged -= JournalChanged;
            if (m_Session) m_Session.WimChanged -= ModeChanged;
            if (m_Session) m_Session.RoleChanged -= OnRoleChanged;
            if (m_Window && m_ShapeMaterial) m_Window.SetRestorationFocus(false, m_ShapeMaterial);
            if (m_WallPoints) m_WallPoints.RestorationFocused = false;
            if (m_OutlineMaterial) Destroy(m_OutlineMaterial);
            if (m_DimMaterial) Destroy(m_DimMaterial);
            if (m_InfoShapeMaterial) Destroy(m_InfoShapeMaterial);
        }
    }
}
