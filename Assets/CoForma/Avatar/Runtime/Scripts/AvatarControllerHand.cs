using UnityEngine;

namespace CoForma.Avatar
{
    /// <summary>
    /// Root of a "hand holding a controller" avatar piece. Place it under OVRCameraRig's Left/RightControllerAnchor
    /// (local identity) and nest the ControllerHand_L/R prefab under it.
    ///
    /// - Shows the Touch Plus model only while the controller is held, and drives its trigger/grip/button
    ///   bones via the SDK's MetaQuestTouchPlus*Animation controller (same parameters as OVRControllerHelper).
    /// - The hand itself normally comes from Meta's controller-driven hand poses (OVRManager
    ///   controllerDrivenHandPosesType = ConformingToController) and is drawn by the ISDK HandVisual.
    ///   If that data is unavailable (or Mode = ForceFallbackHand), the static fitted hand from
    ///   ControllerHand_L/R is shown instead and its fingers are driven by <see cref="AvatarControllerHandPoser"/>.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class AvatarControllerHand : MonoBehaviour
    {
        public enum Side { Left, Right }
        public enum HandMode { Auto, ForceFallbackHand }

        [SerializeField] private Side _side;
        [SerializeField] private HandMode _mode = HandMode.Auto;

        [Header("Nested ControllerHand prefab (found by name when empty)")]
        [SerializeField] private GameObject _controllerModel;   // "Controller"
        [SerializeField] private GameObject _fallbackHand;      // "Hand"
        [SerializeField] private RuntimeAnimatorController _controllerAnimation;
        [SerializeField] private AvatarControllerHandPoser _fallbackPoser;

        [Header("Tracked hand (scene references)")]
        [Tooltip("OVRHand feeding the ISDK hand data source for this side.")]
        [SerializeField] private OVRHand _trackedHandSource;
        [Tooltip("ISDK HandVisual object for this side. Disabled only in ForceFallbackHand mode while holding.")]
        [SerializeField] private GameObject _trackedHandVisual;

        [Header("Switching")]
        [Tooltip("Seconds a new held/not-held state must persist before the visuals switch (avoids flicker).")]
        [SerializeField] private float _switchDelay = 0.1f;

        private Animator _animator;
        private bool _held;
        private bool _pendingHeld;
        private float _pendingSince;

        private static readonly int Button1 = Animator.StringToHash("Button 1");
        private static readonly int Button2 = Animator.StringToHash("Button 2");
        private static readonly int Button3 = Animator.StringToHash("Button 3");
        private static readonly int JoyX = Animator.StringToHash("Joy X");
        private static readonly int JoyY = Animator.StringToHash("Joy Y");
        private static readonly int TriggerParam = Animator.StringToHash("Trigger");
        private static readonly int GripParam = Animator.StringToHash("Grip");

        public bool IsHeld => _held;
        public bool IsShowingFallbackHand => _fallbackHand != null && _fallbackHand.activeSelf;

        private OVRInput.Controller Controller =>
            _side == Side.Left ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;

        private OVRInput.Hand InputHand =>
            _side == Side.Left ? OVRInput.Hand.HandLeft : OVRInput.Hand.HandRight;

        private void Awake()
        {
            if (_controllerModel == null) _controllerModel = FindDescendant(transform, "Controller")?.gameObject;
            if (_fallbackHand == null) _fallbackHand = FindDescendant(transform, "Hand")?.gameObject;
            if (_fallbackPoser == null) _fallbackPoser = GetComponent<AvatarControllerHandPoser>();

            if (_controllerModel != null)
            {
                _animator = _controllerModel.GetComponent<Animator>();
                if (_animator != null)
                {
                    if (_animator.runtimeAnimatorController == null && _controllerAnimation != null)
                    {
                        _animator.runtimeAnimatorController = _controllerAnimation;
                    }
                    // Only 2 tiny rigs; avoid button bones freezing when the controller is off-screen
                    // for the eye cameras but visible in a mirror / spectator view.
                    _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
            }

            _held = _pendingHeld = false;
            ApplyVisibility(false, false);
        }

        private void Update()
        {
            OVRInput.Controller ctrl = Controller;

            bool connected = OVRInput.IsControllerConnected(ctrl);
            bool tracked = OVRInput.GetControllerPositionTracked(ctrl) || OVRInput.GetControllerOrientationTracked(ctrl);
            var inHand = OVRInput.GetControllerIsInHandState(InputHand);
            bool heldNow = connected && tracked && inHand != OVRInput.ControllerInHandState.ControllerNotInHand;

            // Debounce state changes.
            if (heldNow != _pendingHeld)
            {
                _pendingHeld = heldNow;
                _pendingSince = Time.unscaledTime;
            }
            if (_pendingHeld != _held && Time.unscaledTime - _pendingSince >= _switchDelay)
            {
                _held = _pendingHeld;
            }

            bool handDriven = _trackedHandSource != null
                              && _trackedHandSource.IsDataValid
                              && _trackedHandSource.IsTracked
                              && OVRPlugin.IsControllerDrivenHandPosesEnabled();
            bool showFallback = _held && (_mode == HandMode.ForceFallbackHand || !handDriven);

            ApplyVisibility(_held, showFallback);

            if (!_held) return;

            float trigger = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, ctrl);
            float grip = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, ctrl);

            if (_animator != null && _animator.isActiveAndEnabled && _animator.runtimeAnimatorController != null)
            {
                Vector2 stick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, ctrl);
                _animator.SetFloat(Button1, OVRInput.Get(OVRInput.Button.One, ctrl) ? 1f : 0f);
                _animator.SetFloat(Button2, OVRInput.Get(OVRInput.Button.Two, ctrl) ? 1f : 0f);
                _animator.SetFloat(Button3, OVRInput.Get(OVRInput.Button.Start, ctrl) ? 1f : 0f);
                _animator.SetFloat(JoyX, stick.x);
                _animator.SetFloat(JoyY, stick.y);
                _animator.SetFloat(TriggerParam, trigger);
                _animator.SetFloat(GripParam, grip);
            }

            if (showFallback && _fallbackPoser != null)
            {
                bool thumbTouch = OVRInput.Get(OVRInput.Touch.One, ctrl)
                                  || OVRInput.Get(OVRInput.Touch.Two, ctrl)
                                  || OVRInput.Get(OVRInput.Touch.PrimaryThumbstick, ctrl)
                                  || OVRInput.Get(OVRInput.Touch.PrimaryThumbRest, ctrl);
                _fallbackPoser.SetInputs(trigger, grip, thumbTouch);
            }
        }

        private void ApplyVisibility(bool held, bool showFallback)
        {
            SetActive(_controllerModel, held);
            SetActive(_fallbackHand, showFallback);
            if (_trackedHandVisual != null)
            {
                SetActive(_trackedHandVisual, !(held && _mode == HandMode.ForceFallbackHand));
            }
        }

        private static void SetActive(GameObject go, bool active)
        {
            if (go != null && go.activeSelf != active) go.SetActive(active);
        }

        private static Transform FindDescendant(Transform root, string name)
        {
            foreach (Transform child in root)
            {
                if (child.name == name) return child;
                Transform found = FindDescendant(child, name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
