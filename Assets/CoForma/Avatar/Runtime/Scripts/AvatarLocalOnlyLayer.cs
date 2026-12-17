using UnityEngine;

namespace CoForma.Avatar
{
    /// <summary>
    /// Puts this object (and all children) on a layer the local player's eye cameras don't render,
    /// so the local player never sees their own head while mirrors / spectator cameras / remote views still can.
    /// Done at runtime so the nested Head prefab needs no overrides (Rebuild Avatar Models stays safe).
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class AvatarLocalOnlyLayer : MonoBehaviour
    {
        [SerializeField] private string _layerName = "LocalAvatarHidden";
        [Tooltip("Cameras that must NOT see this object (the rig's eye cameras).")]
        [SerializeField] private Camera[] _hideFromCameras;

        private void Awake()
        {
            int layer = LayerMask.NameToLayer(_layerName);
            if (layer < 0)
            {
                Debug.LogError($"{name}: layer '{_layerName}' does not exist (Project Settings > Tags and Layers).", this);
                return;
            }

            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.layer = layer;
            }

            if (_hideFromCameras == null) return;
            foreach (Camera cam in _hideFromCameras)
            {
                if (cam != null) cam.cullingMask &= ~(1 << layer);
            }
        }
    }
}
