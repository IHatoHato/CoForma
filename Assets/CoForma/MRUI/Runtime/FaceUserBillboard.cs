using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>
    /// World-locked element (e.g. a hotspot) that stays at its position and always turns its front
    /// (the UI face, looking along -Z) towards the user's head.
    /// </summary>
    [AddComponentMenu("CoForma/UI/Face User Billboard")]
    [DefaultExecutionOrder(1000)]
    public class FaceUserBillboard : MonoBehaviour
    {
        [Tooltip("Only turn around the vertical axis (stays upright, no tilt up/down).")]
        public bool yawOnly;

        Camera m_Cam;

        void OnEnable() => Application.onBeforeRender += Face;
        void OnDisable() => Application.onBeforeRender -= Face;
        void LateUpdate() => Face();

        void Face()
        {
            if (m_Cam == null || !m_Cam.isActiveAndEnabled)
                m_Cam = Camera.main;
            if (m_Cam == null)
                return;
            Vector3 dir = transform.position - m_Cam.transform.position;
            if (yawOnly)
                dir.y = 0f;
            if (dir.sqrMagnitude < 1e-6f)
                return;
            transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
        }
    }
}
