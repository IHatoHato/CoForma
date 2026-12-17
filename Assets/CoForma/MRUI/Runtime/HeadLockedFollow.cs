using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>
    /// Keeps this UI root locked in front of the user's head: it moves and turns together with the
    /// camera (roll removed so the UI stays level). With smoothTime 0 it is rigidly head-locked;
    /// a small value gives a soft "lazy follow".
    /// </summary>
    [AddComponentMenu("CoForma/UI/Head Locked Follow")]
    [DefaultExecutionOrder(1000)]
    public class HeadLockedFollow : MonoBehaviour
    {
        [Tooltip("Distance from the eyes to the UI plane, in metres.")]
        public float distance = 1.8f;
        [Tooltip("Vertical offset of the UI centre relative to the gaze line, in metres.")]
        public float heightOffset;
        [Tooltip("Follow pitch (looking up/down). Off = only yaw, the UI stays upright at eye height.")]
        public bool followPitch = true;
        [Tooltip("0 = moves in sync with the head. > 0 = seconds to catch up (soft follow).")]
        public float smoothTime;

        Camera m_Cam;

        void OnEnable()
        {
            Application.onBeforeRender += OnBeforeRender;
            Snap();
        }

        void OnDisable() => Application.onBeforeRender -= OnBeforeRender;

        void LateUpdate() => Follow(Time.deltaTime);

        // OVRCameraRig updates the head pose again right before rendering; follow it so the UI never lags a frame.
        void OnBeforeRender() => Follow(0f);

        public void Snap()
        {
            if (TryGetTarget(out var pos, out var rot))
                transform.SetPositionAndRotation(pos, rot);
        }

        void Follow(float dt)
        {
            if (!TryGetTarget(out var pos, out var rot))
                return;
            if (smoothTime <= 0f || dt <= 0f)
            {
                if (smoothTime <= 0f) transform.SetPositionAndRotation(pos, rot);
                return;
            }
            float k = 1f - Mathf.Exp(-dt / smoothTime);
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, pos, k), Quaternion.Slerp(transform.rotation, rot, k));
        }

        bool TryGetTarget(out Vector3 pos, out Quaternion rot)
        {
            if (m_Cam == null || !m_Cam.isActiveAndEnabled)
                m_Cam = Camera.main;
            if (m_Cam == null)
            {
                pos = default;
                rot = default;
                return false;
            }
            Transform c = m_Cam.transform;
            Vector3 fwd = c.forward;
            if (!followPitch)
                fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-6f)
                fwd = Vector3.ProjectOnPlane(c.up, Vector3.up);
            if (fwd.sqrMagnitude < 1e-6f)
                fwd = Vector3.forward;
            fwd.Normalize();
            rot = Quaternion.LookRotation(fwd, Vector3.up);
            pos = c.position + fwd * distance + rot * Vector3.up * heightOffset;
            return true;
        }
    }
}
