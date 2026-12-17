using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>
    /// Lets a ray pointer spin the 3D miniature: while the trigger is held on it, horizontal drag turns the
    /// building around its own vertical axis and vertical drag tilts it towards / away from the user.
    /// Needs a collider on this object (the hit area) and is driven by <see cref="ControllerRayPointer"/>.
    /// Drag distances are measured on the panel plane in this transform's local units (Figma px).
    /// </summary>
    [AddComponentMenu("CoForma/UI/Miniature Rotator")]
    public class MiniatureRotator : RayInteractable
    {
        [Tooltip("Child turned around its local Y axis (turntable).")]
        public Transform spin;
        [Tooltip("Parent of 'spin' tilted around its local X axis.")]
        public Transform tilt;

        public float yaw = 35f;
        public float pitch = -35f;
        [Tooltip("Degrees of turn per local unit (Figma px) of horizontal drag.")]
        public float yawPerUnit = 0.45f;
        [Tooltip("Degrees of tilt per local unit (Figma px) of vertical drag. 0 disables tilting.")]
        public float pitchPerUnit = 0.2f;
        public float minPitch = -80f;
        public float maxPitch = 10f;
        [Tooltip("Keeps turning after release and slows down (seconds to stop). 0 = no inertia.")]
        public float inertia = 0.35f;
        [HideInInspector] public int modelRevisionDate;
        internal int? HostRevisionDate { get; set; }
        internal int RevisionDate => HostRevisionDate ?? modelRevisionDate;

        object m_Owner;
        Vector2 m_Start;
        Vector3 m_PlanePoint;
        float m_StartYaw, m_StartPitch, m_YawVel, m_LastYaw;

        public bool IsDragging => m_Owner != null;

        void Awake() => PrepareHitSurface();

        // Also called during scene processing so the player can use baked mesh collision data.
        public void PrepareHitSurface()
        {
            // Older scenes used the entire bounding sphere, including empty space around the roof.
            if (!spin || !tilt) return;
            var hall = spin.Find("MinhouHall");
            if (!hall) return;
            if (tilt.parent && tilt.parent.TryGetComponent<SphereCollider>(out var sphere))
                sphere.enabled = false;
            var tracker = GetComponentInParent<MiniatureUserTracker>();
            foreach (var filter in hall.GetComponentsInChildren<MeshFilter>(true))
            {
                // The tracker also attaches marker geometry below the hall at runtime.
                if (!filter.sharedMesh || (tracker && tracker.Marker && filter.transform.IsChildOf(tracker.Marker))) continue;
                if (!filter.TryGetComponent<MeshCollider>(out var surface))
                    surface = filter.gameObject.AddComponent<MeshCollider>();
                if (surface.sharedMesh != filter.sharedMesh) surface.sharedMesh = filter.sharedMesh;
            }
        }

        void OnEnable() => Apply();

        protected override void OnDisable()
        {
            base.OnDisable();
            m_Owner = null;
        }

        public override bool OnPress(object owner, Ray ray, Vector3 hitPoint)
        {
            if (m_Owner != null && m_Owner != owner)
                return false;
            m_Owner = owner;
            m_PlanePoint = transform.InverseTransformPoint(hitPoint);
            m_Start = Project(ray);
            m_StartYaw = m_LastYaw = yaw;
            m_StartPitch = pitch;
            m_YawVel = 0f;
            return true;
        }

        public override void OnDrag(object owner, Ray ray)
        {
            if (owner != m_Owner)
                return;
            Vector2 d = Project(ray) - m_Start;
            // Drag right -> the side facing the user moves right; drag up -> the front rises.
            yaw = m_StartYaw - d.x * yawPerUnit;
            if (pitchPerUnit > 0f)
                pitch = Mathf.Clamp(m_StartPitch + d.y * pitchPerUnit, minPitch, maxPitch);
            if (Time.deltaTime > 0f)
                m_YawVel = Mathf.Lerp(m_YawVel, (yaw - m_LastYaw) / Time.deltaTime, 0.5f);
            m_LastYaw = yaw;
            Apply();
        }

        public override void OnRelease(object owner, bool over)
        {
            if (owner == m_Owner)
                m_Owner = null;
        }

        void Update()
        {
            if (m_Owner != null || inertia <= 0f || Mathf.Abs(m_YawVel) < 0.5f)
                return;
            yaw += m_YawVel * Time.deltaTime;
            m_YawVel *= Mathf.Exp(-Time.deltaTime * 3f / inertia);
            Apply();
        }

        void Apply()
        {
            yaw = Mathf.Repeat(yaw + 180f, 360f) - 180f;
            if (spin) spin.localRotation = Quaternion.AngleAxis(yaw, Vector3.up);
            if (tilt) tilt.localRotation = Quaternion.AngleAxis(pitch, Vector3.right);
        }

        // Ray -> point on the drag plane (parallel to the panel, through the first hit), in local units.
        Vector2 Project(Ray worldRay)
        {
            Vector3 o = transform.InverseTransformPoint(worldRay.origin);
            Vector3 dir = transform.InverseTransformDirection(worldRay.direction);
            float denom = dir.z;
            if (Mathf.Abs(denom) < 1e-5f)
                return m_Start;
            float t = (m_PlanePoint.z - o.z) / denom;
            if (t < 0f)
                return m_Start;
            Vector3 p = o + dir * t;
            return new Vector2(p.x, p.y);
        }
    }
}
