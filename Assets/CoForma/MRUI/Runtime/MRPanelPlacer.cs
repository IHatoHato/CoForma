using System.Collections;
using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>
    /// Places this UI root in front of the user's head once tracking has started
    /// (world-locked afterwards, level with the horizon). No interaction logic.
    /// When the user recenters the headset (hold the Meta button), the UI is placed in front of them again,
    /// like recentering windows on visionOS.
    /// </summary>
    [AddComponentMenu("CoForma/UI/MR Panel Placer")]
    public class MRPanelPlacer : MonoBehaviour
    {
        [Tooltip("Distance from the eyes to the UI plane, in metres.")]
        public float distance = 1.8f;
        [Tooltip("Vertical offset of the UI centre relative to eye height, in metres.")]
        public float heightOffset;
        [Tooltip("Frames to wait so the headset pose is valid before placing.")]
        public int waitFrames = 3;
        [Tooltip("Place the UI in front of the user again after a headset recenter.")]
        public bool placeOnRecenter = true;

        bool m_Subscribed;

        IEnumerator Start()
        {
            for (int i = 0; i < waitFrames; i++)
                yield return null;
            Place();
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
            if (m_Subscribed || !placeOnRecenter || OVRManager.display == null) return;
            OVRManager.display.RecenteredPose += OnRecentered;
            m_Subscribed = true;
        }

        void OnRecentered() => StartCoroutine(PlaceNextFrame());

        IEnumerator PlaceNextFrame()
        {
            yield return null; // let the rig pick up the new head pose first
            Place();
        }

        public void Place()
        {
            Camera cam = Camera.main;
            if (cam == null)
                return;
            Vector3 fwd = cam.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f)
                fwd = Vector3.forward;
            fwd.Normalize();
            transform.SetPositionAndRotation(
                cam.transform.position + fwd * distance + Vector3.up * heightOffset,
                Quaternion.LookRotation(fwd, Vector3.up));
        }
    }
}
