using System.Collections;
using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>
    /// Shows the user inside the 3D miniature: a glassy head pearl with a view cone (built at runtime as children
    /// of the miniature model, so it turns and scales with the miniature) that follows the headset.
    /// When tracking starts (and after every headset recenter) the user's current spot is mapped to
    /// <see cref="startPoint"/> facing <see cref="startYaw"/> (in front of the hall's -Z long side, looking at it);
    /// from then on real walking moves the marker 1:1 with the real hall (real size <see cref="realSize"/>,
    /// model size <see cref="modelSize"/>) and turning / looking up-down turns the cone.
    /// Optionally keeps a "Current Position" label next to the marker on the panel.
    /// </summary>
    [AddComponentMenu("CoForma/UI/Miniature User Tracker")]
    public class MiniatureUserTracker : MonoBehaviour, DevMenu.IDevMenuProvider
    {
        [Header("Model")]
        [Tooltip("Miniature model root. Its local frame is the hall frame: metres, Y up, long axis X, big door on +Z.")]
        public Transform model;
        [Tooltip("Footprint of the model in its local units (X = length, Y = width along Z).")]
        public Vector2 modelSize = new Vector2(31.12f, 17.02f);
        [Tooltip("Footprint of the real hall in metres (X = length, Y = width).")]
        public Vector2 realSize = new Vector2(32f, 18f);

        [Header("Start pose (model frame)")]
        [Tooltip("Where the user starts: in front of the -Z long side (entrance hall), on the centre line.")]
        public Vector3 startPoint = new Vector3(0f, 0f, -8.5f);
        [Tooltip("Facing at the start, degrees around Y (0 = towards +Z, i.e. looking at the hall).")]
        public float startYaw = 0f;

        [Header("Tracking")]
        [Tooltip("Shared hall frame for both roles, also used while the building is hidden.")]
        public Transform worldModel;
        [Tooltip("Head; empty = main camera.")]
        public Transform head;
        [Tooltip("Height of the head pearl above the model ground, in real metres (scaled like walking).")]
        public float eyeHeight = 1.6f;
        [Tooltip("Follow the real head height change since calibration (crouching etc.).")]
        public bool followHeight = true;
        [Tooltip("Frames to wait so the headset pose is valid before the first calibration.")]
        public int waitFrames = 5;
        [Tooltip("Smoothing speed (1/s). 0 = no smoothing.")]
        public float smoothing = 18f;
        public float maxPitch = 60f;

        [Header("Look (model units)")]
        public float headRadius = 0.55f;
        public float coneLength = 4.2f;
        public float coneHalfAngle = 30f;
        [Tooltip("Vertical squash of the cone (1 = round, < 1 = fan-like).")]
        public float coneFlatten = 0.55f;
        public float groundDiscRadius = 0.9f;
        public Material headMaterial;
        public Material coneMaterial;

        [Header("Panel label (optional)")]
        [Tooltip("Pill that follows the marker on the panel; its sibling 'label' keeps its offset to it.")]
        public RectTransform labelPill;
        public RectTransform labelText;
        [Tooltip("Pill centre relative to the marker, in the pill parent's local units (Figma px, Y up).")]
        public Vector2 labelOffset = new Vector2(-150f, -70f);

        Transform m_Root, m_Look, m_Disc;
        Vector3 m_OriginPos;
        float m_OriginYaw;
        bool m_Calibrated, m_Subscribed, m_Snap;
        Vector3 m_LabelDelta;

        public bool Calibrated => m_Calibrated;
        internal event System.Action CalibrationChanged;
        public Transform Marker => m_Root;

        internal Vector3 HallScale
        {
            get
            {
                float x = modelSize.x > 0f && realSize.x > 0f ? realSize.x / modelSize.x : 1f;
                float z = modelSize.y > 0f && realSize.y > 0f ? realSize.y / modelSize.y : 1f;
                // No independent height measurement. Keep the original length-to-height ratio.
                return new Vector3(x, x, z);
            }
        }

        void Awake()
        {
            BuildMarker();
            if (labelPill && labelText)
                m_LabelDelta = labelText.localPosition - labelPill.localPosition;
        }

        IEnumerator Start()
        {
            for (int i = 0; i < waitFrames; i++)
                yield return null;
            Calibrate();
            Subscribe();
        }

        void OnEnable() { if (didStart) Subscribe(); }

        void OnDisable()
        {
            if (m_Subscribed && OVRManager.display != null)
                OVRManager.display.RecenteredPose -= OnRecentered;
            m_Subscribed = false;
        }

        void Subscribe()
        {
            if (m_Subscribed || OVRManager.display == null) return;
            OVRManager.display.RecenteredPose += OnRecentered;
            m_Subscribed = true;
        }

        void OnRecentered() => StartCoroutine(CalibrateNextFrame());

        IEnumerator CalibrateNextFrame()
        {
            yield return null; // let the rig pick up the new head pose first
            Calibrate();
        }

        Transform Head
        {
            get
            {
                if (head) return head;
                var cam = Camera.main;
                return cam ? cam.transform : null;
            }
        }

        static float Yaw(Vector3 fwd) => Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;

        /// <summary>Maps the user's current real pose to the start pose (in front of the hall, facing it).</summary>
        [ContextMenu("Calibrate Now")]
        public void Calibrate()
        {
            var h = Head;
            if (!h) return;
            m_OriginPos = h.position;
            m_OriginYaw = Yaw(h.forward);
            m_Calibrated = true;
            m_Snap = true;
            CalibrationChanged?.Invoke();
        }

        public void AddDevMenuItems()
        {
            DevMenu.AddButton("重新校准位置标记（现场）", Calibrate, 0).visible =
                () => !SessionRoleManager.Instance || !SessionRoleManager.Instance.SiteHost;
        }

        void LateUpdate()
        {
            var h = Head;
            if (!h || !model || !m_Root)
                return;
            var session = SessionRoleManager.Instance;
            bool visible = !session || !session.IsCollaborating || session.LocatedInHall;
            if (m_Root.gameObject.activeSelf != visible)
            {
                m_Root.gameObject.SetActive(visible);
                if (labelPill) labelPill.gameObject.SetActive(visible);
                if (labelText) labelText.gameObject.SetActive(visible);
                m_Snap = true;
            }
            if (!visible) return;
            if (worldModel)
            {
                FollowWorldModel(h);
                return;
            }
            if (!m_Calibrated)
                return;

            // Real displacement in the user's start frame (x = right, z = forward at calibration), in metres.
            Vector3 d = Quaternion.Euler(0f, -m_OriginYaw, 0f) * (h.position - m_OriginPos);
            // Into the model frame: start facing = startYaw, then real metres -> model units per axis.
            Vector3 o = Quaternion.Euler(0f, startYaw, 0f) * new Vector3(d.x, 0f, d.z);
            float kx = realSize.x > 0f ? modelSize.x / realSize.x : 1f;
            float kz = realSize.y > 0f ? modelSize.y / realSize.y : 1f;
            float k = 0.5f * (kx + kz);
            o.x *= kx;
            o.z *= kz;
            float height = Mathf.Max(0.2f, eyeHeight + (followHeight ? d.y : 0f)) * k;

            Vector3 targetPos = startPoint + o;
            Vector3 fwd = h.forward;
            float yaw = startYaw + Mathf.DeltaAngle(m_OriginYaw, Yaw(fwd));
            float pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg, -maxPitch, maxPitch);
            Quaternion targetYaw = Quaternion.Euler(0f, yaw, 0f);
            Quaternion targetLook = Quaternion.Euler(pitch, 0f, 0f);

            float t = m_Snap || smoothing <= 0f ? 1f : 1f - Mathf.Exp(-smoothing * Time.deltaTime);
            m_Snap = false;
            m_Root.localPosition = Vector3.Lerp(m_Root.localPosition, targetPos, t);
            m_Root.localRotation = Quaternion.Slerp(m_Root.localRotation, targetYaw, t);
            m_Look.localPosition = Vector3.Lerp(m_Look.localPosition, new Vector3(0f, height, 0f), t);
            m_Look.localRotation = Quaternion.Slerp(m_Look.localRotation, targetLook, t);

            UpdateLabel();
        }

        // Read the head pose in the same frame as the peer marker.
        void FollowWorldModel(Transform h)
        {
            Vector3 p = worldModel.InverseTransformPoint(h.position);
            Vector3 f = worldModel.InverseTransformDirection(h.forward);
            float yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f)) * Mathf.Rad2Deg, -maxPitch, maxPitch);
            float t = m_Snap || smoothing <= 0f ? 1f : 1f - Mathf.Exp(-smoothing * Time.deltaTime);
            m_Snap = false;
            m_Root.localPosition = Vector3.Lerp(m_Root.localPosition, new Vector3(p.x, 0f, p.z), t);
            m_Root.localRotation = Quaternion.Slerp(m_Root.localRotation, Quaternion.Euler(0f, yaw, 0f), t);
            m_Look.localPosition = Vector3.Lerp(m_Look.localPosition, new Vector3(0f, Mathf.Max(0.2f, p.y), 0f), t);
            m_Look.localRotation = Quaternion.Slerp(m_Look.localRotation, Quaternion.Euler(pitch, 0f, 0f), t);
            UpdateLabel();
        }

        // Keeps the "Current Position" pill next to the marker as the viewer sees it (eye ray onto the panel plane).
        void UpdateLabel()
        {
            if (!labelPill) return;
            var parent = labelPill.parent;
            var cam = Camera.main;
            if (!parent || !cam) return;
            Vector3 p = parent.InverseTransformPoint(m_Look.position);
            Vector3 e = parent.InverseTransformPoint(cam.transform.position);
            float z0 = labelPill.localPosition.z;
            Vector3 dir = p - e;
            if (Mathf.Abs(dir.z) > 1e-5f)
            {
                float s = (z0 - e.z) / dir.z;
                if (s > 0f) p = e + dir * s;
            }
            var pill = new Vector3(p.x + labelOffset.x, p.y + labelOffset.y, z0);
            labelPill.localPosition = pill;
            if (labelText) labelText.localPosition = pill + m_LabelDelta;
        }

        // ---- Marker meshes ------------------------------------------------------------------------------------

        void BuildMarker()
        {
            if (!model || m_Root) return;
            m_Root = new GameObject("UserMarker").transform;
            m_Root.SetParent(model, false);
            m_Root.localPosition = startPoint;
            m_Root.localRotation = Quaternion.Euler(0f, startYaw, 0f);
            int layer = model.gameObject.layer;
            m_Root.gameObject.layer = layer;

            m_Disc = Part("GroundDisc", m_Root, Disc(groundDiscRadius, 40), coneMaterial, layer);
            m_Disc.localPosition = new Vector3(0f, 0.06f, 0f);

            m_Look = new GameObject("Look").transform;
            m_Look.SetParent(m_Root, false);
            m_Look.localPosition = new Vector3(0f, eyeHeight, 0f);
            m_Look.gameObject.layer = layer;

            var cone = Part("ViewCone", m_Look, Cone(coneLength, coneHalfAngle, 32, 6), coneMaterial, layer);
            cone.localScale = new Vector3(1f, coneFlatten, 1f);
            var pearl = Part("Head", m_Look, Sphere(headRadius, 24, 16), headMaterial, layer);
            pearl.localPosition = Vector3.zero;
        }

        internal static Transform Part(string name, Transform parent, Mesh mesh, Material mat, int layer)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)) { layer = layer };
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return go.transform;
        }

        internal static Mesh Sphere(float r, int seg, int rings)
        {
            var v = new Vector3[(seg + 1) * (rings + 1)];
            var n = new Vector3[v.Length];
            for (int j = 0; j <= rings; j++)
            {
                float th = Mathf.PI * j / rings;
                for (int i = 0; i <= seg; i++)
                {
                    float ph = 2f * Mathf.PI * i / seg;
                    var d = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                    v[j * (seg + 1) + i] = d * r;
                    n[j * (seg + 1) + i] = d;
                }
            }
            var t = new int[seg * rings * 6];
            int k = 0;
            for (int j = 0; j < rings; j++)
                for (int i = 0; i < seg; i++)
                {
                    int a = j * (seg + 1) + i, b = a + seg + 1;
                    t[k++] = a; t[k++] = a + 1; t[k++] = b;
                    t[k++] = a + 1; t[k++] = b + 1; t[k++] = b;
                }
            return Make("MarkerSphere", v, n, t);
        }

        // Cone with its apex at the origin opening along +Z, closed by a spherical cap of radius 'len'.
        static Mesh Cone(float len, float halfAngle, int seg, int capRings)
        {
            float a = halfAngle * Mathf.Deg2Rad;
            var verts = new System.Collections.Generic.List<Vector3>();
            var norms = new System.Collections.Generic.List<Vector3>();
            var tris = new System.Collections.Generic.List<int>();
            float sa = Mathf.Sin(a), ca = Mathf.Cos(a);
            // Side: one apex vertex per segment so each strip gets its own normal.
            for (int i = 0; i <= seg; i++)
            {
                float ph = 2f * Mathf.PI * i / seg;
                float c = Mathf.Cos(ph), s = Mathf.Sin(ph);
                var nrm = new Vector3(ca * c, ca * s, -sa);
                verts.Add(Vector3.zero); norms.Add(nrm);
                verts.Add(new Vector3(sa * c, sa * s, ca) * len); norms.Add(nrm);
            }
            for (int i = 0; i < seg; i++)
            {
                int p = i * 2;
                tris.Add(p); tris.Add(p + 3); tris.Add(p + 1);
            }
            // Cap: rings from the axis (theta 0) out to the rim (theta = a).
            int baseIdx = verts.Count;
            for (int j = 0; j <= capRings; j++)
            {
                float th = a * j / capRings;
                for (int i = 0; i <= seg; i++)
                {
                    float ph = 2f * Mathf.PI * i / seg;
                    var d = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Sin(th) * Mathf.Sin(ph), Mathf.Cos(th));
                    verts.Add(d * len); norms.Add(d);
                }
            }
            for (int j = 0; j < capRings; j++)
                for (int i = 0; i < seg; i++)
                {
                    int p = baseIdx + j * (seg + 1) + i, q = p + seg + 1;
                    // Clockwise seen from outside (+Z), i.e. front-facing: the cap must stay visible when the cone
                    // points at the viewer (its side faces are back faces then).
                    tris.Add(p); tris.Add(q); tris.Add(p + 1);
                    tris.Add(p + 1); tris.Add(q); tris.Add(q + 1);
                }
            return Make("MarkerCone", verts.ToArray(), norms.ToArray(), tris.ToArray());
        }

        static Mesh Disc(float r, int seg)
        {
            var v = new Vector3[seg + 1];
            var n = new Vector3[seg + 1];
            v[0] = Vector3.zero; n[0] = Vector3.up;
            for (int i = 0; i < seg; i++)
            {
                float ph = 2f * Mathf.PI * i / seg;
                v[i + 1] = new Vector3(Mathf.Cos(ph), 0f, Mathf.Sin(ph)) * r;
                n[i + 1] = Vector3.up;
            }
            var t = new int[seg * 3];
            for (int i = 0; i < seg; i++)
            {
                t[i * 3] = 0;
                t[i * 3 + 1] = 1 + (i + 1) % seg;
                t[i * 3 + 2] = 1 + i;
            }
            return Make("MarkerDisc", v, n, t);
        }

        static Mesh Make(string name, Vector3[] v, Vector3[] n, int[] t)
        {
            var m = new Mesh { name = name };
            m.vertices = v;
            m.normals = n;
            m.triangles = t;
            m.RecalculateBounds();
            return m;
        }
    }
}
