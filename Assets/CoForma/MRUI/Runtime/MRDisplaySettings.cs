using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>
    /// Headset-side display settings for the MR call scene (lives on the OVRCameraRig):
    /// - Suppresses the Guardian boundary while passthrough is showing, so the app keeps rendering when the
    ///   user walks out of the boundary. Needs OVRProjectConfig "Boundary Visibility Support" (set by the
    ///   scene builder). Meta requires the request to follow the passthrough state, so it is re-evaluated
    ///   every frame and released as soon as passthrough is off. The system may still show the boundary.
    /// - Sets the foveated rendering level once at start (the UI spans a wide field of view, so a
    ///   blurred periphery is very noticeable on text).
    /// </summary>
    [AddComponentMenu("CoForma/XR/MR Display Settings")]
    public class MRDisplaySettings : MonoBehaviour
    {
        [Tooltip("Hide the Guardian boundary while passthrough is active.")]
        public bool suppressBoundary = true;

        [Tooltip("Passthrough layer the boundary suppression follows. Found on this object if empty.")]
        public OVRPassthroughLayer passthroughLayer;

        [Tooltip("Fixed foveated rendering level. Off = sharpest periphery; raise to Low if the frame rate drops.")]
        public OVRManager.FoveatedRenderingLevel foveation = OVRManager.FoveatedRenderingLevel.Off;

        [Tooltip("Let the system lower/raise foveation by GPU load.")]
        public bool dynamicFoveation;

        void Start()
        {
            if (!passthroughLayer) passthroughLayer = GetComponentInChildren<OVRPassthroughLayer>(true);
            if (!OVRManager.isHmdPresent) return;
            OVRManager.useDynamicFoveatedRendering = dynamicFoveation;
            OVRManager.foveatedRenderingLevel = foveation;
        }

        void LateUpdate()
        {
            var mgr = OVRManager.instance;
            if (mgr == null) return;
            bool passthroughOn = mgr.isInsightPassthroughEnabled && OVRManager.IsInsightPassthroughInitialized()
                                 && passthroughLayer && passthroughLayer.isActiveAndEnabled && !passthroughLayer.hidden;
            // A full-screen Follow feed or immersive photo can cover an active underlay.
            var session = SessionRoleManager.Instance;
            bool covered = session && session.TryGetComponent<RemoteFollowMock>(out var viewer) &&
                           (viewer.FollowingLive || viewer.InImmersiveViewpoint);
            bool want = suppressBoundary && passthroughOn && !covered;
            if (mgr.shouldBoundaryVisibilityBeSuppressed != want)
                mgr.shouldBoundaryVisibilityBeSuppressed = want;
        }

        void OnDisable()
        {
            var mgr = OVRManager.instance;
            if (mgr) mgr.shouldBoundaryVisibilityBeSuppressed = false;
        }
    }
}
