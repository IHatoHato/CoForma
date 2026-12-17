using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>
    /// Thumbstick locomotion for the remote role (moves the OVRCameraRig), game style:
    /// <list type="bullet">
    /// <item>Left stick walks relative to where the head looks (on the ground, no flying), eased start / stop.</item>
    /// <item>Right stick looks around: left/right turns a full 360° around the head, up/down tilts the view
    /// (clamped to ±<see cref="maxPitch"/>). Smooth by default: a response curve for fine control near the centre
    /// and eased acceleration / braking. Clicking the right stick levels the view again. Snap turning is optional.</item>
    /// </list>
    /// Looking pauses while the right ray is carrying the window (its stick pushes / pulls it then).
    /// <para>Floor following: the rig rises and sinks with the 1:1 hall's floor under the head (platform, steps),
    /// so the user stands on the model instead of walking "inside" a 0.5 m platform.</para>
    /// Enabled by <see cref="SessionRoleManager"/> during WIM for either role.
    /// </summary>
    [AddComponentMenu("CoForma/UI/Remote Locomotion")]
    public class RemoteLocomotion : MonoBehaviour
    {
        public enum TurnMode { Snap, Smooth }

        [Tooltip("Rig root moved by the sticks (OVRCameraRig). Defaults to this transform.")]
        public Transform rig;
        [Tooltip("Head; empty = main camera.")]
        public Transform head;

        [Header("Move (left stick)")]
        public float moveSpeed = 1.6f;
        [Range(0f, 0.5f)] public float deadZone = 0.15f;
        [Tooltip("Seconds to reach the stick's walking speed / to stop (eases start and stop).")]
        [Range(0f, 0.5f)] public float moveEase = 0.12f;

        [Header("Floor following")]
        [Tooltip("The 1:1 hall; its upward-facing surfaces under the head are the floor. Set by SessionRoleManager.")]
        public Transform floorModel;
        [Tooltip("World height of the open ground around the hall (where the user starts). Set by SessionRoleManager.")]
        public float groundY;
        [Tooltip("Highest step the user can walk up (m); anything taller (cabinets, tables) is not floor.")]
        public float maxStep = 0.6f;
        [Tooltip("How fast the view follows a floor height change (1/s).")]
        public float floorFollowSpeed = 12f;

        [Header("Look (right stick)")]
        public TurnMode turnMode = TurnMode.Smooth;
        [Tooltip("Smooth: left/right turning speed at full stick deflection, degrees per second.")]
        public float smoothSpeed = 60f;
        [Tooltip("Right stick up/down tilts the view.")]
        public bool allowPitch = true;
        [Tooltip("Up/down tilting speed at full stick deflection, degrees per second.")]
        public float pitchSpeed = 45f;
        [Tooltip("Maximum stick-driven tilt up or down, degrees.")]
        [Range(0f, 89f)] public float maxPitch = 80f;
        [Tooltip("Smooth: response curve exponent (1 = linear; higher = finer control for small pushes).")]
        [Range(1f, 3f)] public float turnCurve = 1.7f;
        [Tooltip("Smooth: seconds to speed up to / slow down from the stick's turning speed.")]
        [Range(0f, 0.5f)] public float turnEase = 0.1f;
        [Tooltip("Snap: degrees per flick.")]
        public float snapAngle = 30f;
        [Range(0.3f, 1f)] public float snapThreshold = 0.7f;

        bool m_SnapArmed = true;
        float m_TurnVel;     // current yaw speed, degrees / s
        float m_PitchVel;    // current tilt speed, degrees / s
        float m_Pitch;       // stick-driven tilt applied to the rig so far, degrees (+ = down)
        Vector3 m_MoveVel;   // current walking velocity, m / s
        float m_Floor;       // floor height the rig currently stands on (world y)
        static readonly RaycastHit[] s_FloorHits = new RaycastHit[16];
        WimFlight m_WimFlight;
        RemoteOffice m_Office;

        internal void BeginOffice(RemoteOffice office)
        {
            m_Office = office;
            floorModel = null;
            enabled = !DesktopSimulator.Active;
        }

        internal void EndOffice()
        {
            enabled = false;
            m_Office = null;
        }

        internal void BeginWim(Transform hall, float floor, WallPointManager points)
        {
            // Only switch input ownership. The office keeps rendering at its original pose.
            m_Office = null;
            floorModel = hall;
            groundY = floor;
            m_WimFlight = new WimFlight(hall, Head, floor, points);
            m_TurnVel = m_PitchVel = m_Pitch = 0f;
            m_MoveVel = Vector3.zero;
            enabled = true;
        }

        internal void MoveDesktopWim(Vector3 delta)
        {
            if (m_WimFlight != null && Head) m_WimFlight.Move(Head.position, delta);
        }

        internal void EndWim()
        {
            enabled = false;
            m_WimFlight = null;
        }

        void OnEnable()
        {
            if (!rig) rig = transform;
            m_SnapArmed = true;
            m_TurnVel = m_PitchVel = 0f;
            m_MoveVel = Vector3.zero;
            m_Pitch = 0f;
            m_Floor = groundY;
        }

        /// <summary>Floor height under <paramref name="p"/>: the highest upward-facing hall surface below
        /// <paramref name="maxY"/> (or <see cref="groundY"/> when there is none).</summary>
        public float FloorAt(Vector3 p, float maxY)
        {
            float best = groundY;
            if (!floorModel) return best;
            Vector3 origin = new Vector3(p.x, maxY, p.z);
            int n = Physics.RaycastNonAlloc(origin, Vector3.down, s_FloorHits, maxY - groundY + 1f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var h = s_FloorHits[i];
                if (h.normal.y < 0.6f || !h.collider.transform.IsChildOf(floorModel)) continue;
                if (h.point.y > best) best = h.point.y;
            }
            return best;
        }

        void FollowFloor(Transform h, float dt)
        {
            if (!floorModel) return;
            // Floor candidates: well below the eyes and at most one step above the current floor.
            float target = FloorAt(h.position, Mathf.Min(h.position.y - 0.8f, m_Floor + maxStep));
            float next = Mathf.Lerp(m_Floor, target, 1f - Mathf.Exp(-floorFollowSpeed * dt));
            if (Mathf.Abs(target - next) < 0.002f) next = target;
            if (next != m_Floor)
            {
                rig.position += Vector3.up * (next - m_Floor);
                m_Floor = next;
            }
        }

        /// <summary>Removes the stick-driven tilt (keeps the heading).</summary>
        public void LevelView()
        {
            var h = Head;
            if (!rig || !h) return;
            m_Pitch = m_PitchVel = 0f;
            if (m_WimFlight != null) return;
            Quaternion fix = Quaternion.FromToRotation(rig.up, Vector3.up);
            fix.ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 0.01f) rig.RotateAround(h.position, axis, angle);
        }

        // Stick value past the dead zone, rescaled to 0..1 and shaped by an exponent, sign kept.
        static float Shape(float v, float dead, float exponent)
        {
            float a = Mathf.Abs(v);
            if (a <= dead) return 0f;
            return Mathf.Sign(v) * Mathf.Pow(Mathf.Clamp01((a - dead) / (1f - dead)), exponent);
        }

        // Frame-rate independent approach of current to target with time constant tau.
        static float Ease(float dt, float tau) => tau <= 0f ? 1f : 1f - Mathf.Exp(-dt / tau);

        Transform Head
        {
            get
            {
                if (head) return head;
                var cam = Camera.main;
                return cam ? cam.transform : null;
            }
        }

        void Update()
        {
            if (m_Office != null && DevMenu.IsOpen)
            {
                m_MoveVel = Vector3.zero;
                m_TurnVel = 0;
                return;
            }
            if (ControllerRayPointer.ModalRoot || RestorationColumn.AnyCarried) return;
            var h = Head;
            if (!rig || !h) return;

            float dt = Time.deltaTime;

            // Look: right stick (paused while it pushes / pulls a carried window).
            bool carrying = WindowGrabBar.AnyCarried;
            Vector2 look = OVRInput.Get(OVRInput.RawAxis2D.RThumbstick, OVRInput.Controller.RTouch);
#if ENABLE_INPUT_SYSTEM
            var keys = UnityEngine.InputSystem.Keyboard.current;
            if (DesktopSimulator.Active && keys != null && !DesktopSimulator.KeyboardCaptured)
                look = new Vector2(keys.rightArrowKey.ReadValue() - keys.leftArrowKey.ReadValue(),
                    keys.upArrowKey.ReadValue() - keys.downArrowKey.ReadValue());
#endif
            if (carrying)
            {
                look = Vector2.zero;
                m_TurnVel = m_PitchVel = 0f;
            }
            if (OVRInput.GetDown(OVRInput.Button.PrimaryThumbstick, OVRInput.Controller.RTouch))
                LevelView();

            // Left / right: around the head and world up, so a full 360° turn never drifts sideways.
            if (m_WimFlight == null && turnMode == TurnMode.Snap)
            {
                m_TurnVel = 0f;
                if (m_SnapArmed && Mathf.Abs(look.x) > snapThreshold)
                {
                    Turn(h, Mathf.Sign(look.x) * snapAngle);
                    m_SnapArmed = false;
                }
                else if (Mathf.Abs(look.x) < 0.3f) m_SnapArmed = true;
            }
            else
            {
                float target = Shape(look.x, deadZone, turnCurve) * smoothSpeed;
                m_TurnVel = Mathf.Lerp(m_TurnVel, target, Ease(dt, turnEase));
                if (Mathf.Abs(m_TurnVel) < 0.05f && target == 0f) m_TurnVel = 0f;
                if (m_TurnVel != 0f)
                    Turn(h, m_TurnVel * dt);
            }

            // Up / down: around the head's level right axis; stick up looks up (like a game camera).
            {
                float target = allowPitch && m_Office == null ? -Shape(look.y, deadZone, turnCurve) * pitchSpeed : 0f;
                m_PitchVel = Mathf.Lerp(m_PitchVel, target, Ease(dt, turnEase));
                if (Mathf.Abs(m_PitchVel) < 0.05f && target == 0f) m_PitchVel = 0f;
                if (m_PitchVel != 0f)
                {
                    float next = Mathf.Clamp(m_Pitch + m_PitchVel * dt, -maxPitch, maxPitch);
                    float d = next - m_Pitch;
                    if (Mathf.Abs(d) > 1e-5f)
                    {
                        Vector3 f = h.forward; f.y = 0f;
                        if (f.sqrMagnitude < 1e-4f) { f = h.up; f.y = 0f; }
                        f.Normalize();
                        if (m_WimFlight == null) rig.RotateAround(h.position, new Vector3(f.z, 0f, -f.x), d);
                        m_Pitch = next;
                    }
                    else m_PitchVel = 0f;
                }
            }

            // Move: left stick, on the ground plane relative to the head yaw.
            Vector3 wish = Vector3.zero;
            {
                Vector2 m = carrying ? Vector2.zero : OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.LTouch);
                float mag = m.magnitude;
                if (mag > deadZone)
                {
                    m *= Mathf.Clamp01((mag - deadZone) / (1f - deadZone)) / mag;
                    Vector3 fwd = h.forward; fwd.y = 0f;
                    if (fwd.sqrMagnitude < 1e-4f) { fwd = h.up; fwd.y = 0f; }
                    fwd.Normalize();
                    Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
                    wish = (fwd * m.y + right * m.x) * moveSpeed;
                }
            }
            if (m_WimFlight != null)
            {
                bool up = OVRInput.Get(OVRInput.RawButton.Y, OVRInput.Controller.LTouch);
                bool down = OVRInput.Get(OVRInput.RawButton.X, OVRInput.Controller.LTouch);
                wish.y = ((up ? 1 : 0) - (down ? 1 : 0)) * moveSpeed;
                wish = Vector3.ClampMagnitude(wish, moveSpeed);
            }
            m_MoveVel = Vector3.Lerp(m_MoveVel, wish, Ease(dt, moveEase));
            if (wish == Vector3.zero && m_MoveVel.sqrMagnitude < 1e-4f) m_MoveVel = Vector3.zero;
            if (m_WimFlight != null)
            {
                m_WimFlight.Move(h.position, m_MoveVel * dt);
                m_WimFlight.ApplyLook(h, m_Pitch);
                return;
            }
            if (m_MoveVel != Vector3.zero)
                rig.position += m_Office?.Walk(h.position, m_MoveVel * dt) ?? m_MoveVel * dt;

            FollowFloor(h, dt);
        }

        void Turn(Transform h, float degrees)
        {
            if (m_WimFlight != null) m_WimFlight.Turn(degrees);
            else rig.RotateAround(h.position, Vector3.up, degrees);
        }
    }
}

