using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>
    /// visionOS-style window bar: the window is world-locked and stays where it is; grab this bar with the
    /// controller ray (hold the index trigger) to carry the window. While carried, the grabbed point stays on the
    /// ray at the grab distance, the window turns to face the user (upright, yaw only) and follows with a soft
    /// spring. Push / pull the thumbstick to move it farther / closer. Release to drop it in place.
    /// </summary>
    [AddComponentMenu("CoForma/UI/Window Grab Bar")]
    public class WindowGrabBar : RayInteractable
    {
        [Tooltip("The window root that gets moved (world-locked UI root).")]
        public Transform window;
        [Tooltip("Pill graphic of the bar (hover / grab feedback).")]
        public FigmaRect pill;
        public Vector2 pillSize = new Vector2(220f, 20f);
        public float hoverWidth = 280f;
        public float idleAlpha = 0.45f, hoverAlpha = 0.8f, grabAlpha = 1f;

        [Header("Carrying")]
        [Tooltip("Seconds to catch up with the ray (0 = rigid).")]
        public float followTime = 0.07f;
        [Tooltip("Thumbstick push / pull speed (m/s at full tilt).")]
        public float pushSpeed = 1.5f;
        public float minDistance = 0.5f, maxDistance = 4f;

        object m_Owner;
        float m_RayDistance;
        Vector3 m_Offset;        // window position relative to the grab point, in window-yaw space
        Vector3 m_TargetPos;
        Quaternion m_TargetRot;
        bool m_HasTarget;
        Spring m_Width = new Spring(0.3f, 0.75f, 0f);
        Spring m_Alpha = new Spring(0.25f, 1f, 0f);

        public bool IsCarrying => m_Owner != null;
        static int s_CarriedWindows;
        internal static bool AnyCarried => s_CarriedWindows > 0;
        internal event System.Action GrabStarted, Dropped;
        internal System.Func<bool> CanGrab;
        internal bool PreserveYawOffset { get; set; }
        Quaternion m_GrabYawOffset = Quaternion.identity;

        // A freshly docked or detached window should not ease back to its old drop target.
        internal void StopSettling() => m_HasTarget = false;

        // The window lags behind a fast drag. Use the intended release position for snapping.
        internal Vector3 DropPoint(Vector3 point) => m_HasTarget
            ? m_TargetPos + m_TargetRot * (Quaternion.Inverse(window.rotation) * (point - window.position))
            : point;

        void OnEnable()
        {
            m_Width.Snap(pillSize.x);
            m_Alpha.Snap(idleAlpha);
            if (pill) pill.rectTransform.sizeDelta = pillSize;
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            if (IsCarrying) s_CarriedWindows--;
            m_Owner = null;
            m_HasTarget = false;
        }

        protected override void OnHoverChanged(bool hovered) => Retarget();

        public override bool OnPress(object pointer, Ray ray, Vector3 hitPoint)
        {
            if (window == null || (CanGrab != null && !CanGrab()) || (m_Owner != null && m_Owner != pointer))
                return false;
            if (!IsCarrying) s_CarriedWindows++;
            m_Owner = pointer;
            GrabStarted?.Invoke();
            m_GrabYawOffset = Quaternion.identity;
            if (PreserveYawOffset)
            {
                var direction = hitPoint - (Camera.main ? Camera.main.transform.position : ray.origin);
                direction.y = 0f;
                if (direction.sqrMagnitude > .0001f)
                    m_GrabYawOffset = Quaternion.Inverse(Quaternion.LookRotation(direction)) * YawOf(window.rotation);
            }
            m_RayDistance = Vector3.Distance(ray.origin, hitPoint);
            m_Offset = Quaternion.Inverse(YawOf(window.rotation)) * (window.position - hitPoint);
            m_TargetPos = window.position;
            m_TargetRot = window.rotation;
            m_HasTarget = true;
            Retarget();
            return true;
        }

        public override void OnDrag(object pointer, Ray ray)
        {
            if (pointer != m_Owner || window == null)
                return;
            if (pointer is ControllerRayPointer crp)
                m_RayDistance += crp.Thumbstick.y * pushSpeed * Time.deltaTime;
            m_RayDistance += DesktopSimulator.ScrollNotches * 0.15f; // mouse wheel in the desktop simulator
            m_RayDistance = Mathf.Clamp(m_RayDistance, minDistance, maxDistance);

            Vector3 grab = ray.origin + ray.direction * m_RayDistance;
            // Face the user: the window's forward points from the head towards the window (UI faces -Z).
            Vector3 head = Camera.main ? Camera.main.transform.position : ray.origin;
            Vector3 fwd = grab - head;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = window.forward;
            m_TargetRot = Quaternion.LookRotation(fwd.normalized, Vector3.up) * m_GrabYawOffset;
            m_TargetPos = grab + m_TargetRot * m_Offset;
        }

        public override void OnRelease(object pointer, bool over)
        {
            if (!IsCarrying || pointer != m_Owner) return;
            s_CarriedWindows--;
            m_Owner = null;
            Retarget();
            Dropped?.Invoke();
        }

        void Retarget()
        {
            m_Width.target = IsCarrying || IsHovered ? hoverWidth : pillSize.x;
            m_Alpha.target = IsCarrying ? grabAlpha : IsHovered ? hoverAlpha : idleAlpha;
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            // Keep easing in for a moment after release, so dropping the window never snaps.
            if (window != null && m_HasTarget)
            {
                float k = followTime <= 0f ? 1f : 1f - Mathf.Exp(-dt / followTime);
                window.SetPositionAndRotation(Vector3.Lerp(window.position, m_TargetPos, k), Quaternion.Slerp(window.rotation, m_TargetRot, k));
                if (!IsCarrying && (window.position - m_TargetPos).sqrMagnitude < 1e-8f && Quaternion.Angle(window.rotation, m_TargetRot) < 0.01f)
                    m_HasTarget = false; // settled: the window is world-locked again
            }

            if (pill)
            {
                float wdt = m_Width.Step(dt);
                float a = m_Alpha.Step(dt);
                var rt = pill.rectTransform;
                if (Mathf.Abs(rt.sizeDelta.x - wdt) > 0.01f) rt.sizeDelta = new Vector2(wdt, pillSize.y);
                var c = pill.color;
                if (Mathf.Abs(c.a - a) > 0.001f) pill.color = new Color(c.r, c.g, c.b, a);
            }
        }

        static Quaternion YawOf(Quaternion q)
        {
            Vector3 f = q * Vector3.forward;
            f.y = 0f;
            return f.sqrMagnitude < 1e-6f ? Quaternion.identity : Quaternion.LookRotation(f.normalized, Vector3.up);
        }
    }
}
