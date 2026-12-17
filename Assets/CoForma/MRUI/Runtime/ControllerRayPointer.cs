using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CoForma.MRUI
{
    /// <summary>
    /// Quest Touch controller ray (attach to Left/RightControllerAnchor of OVRCameraRig). Hovers
    /// <see cref="RayInteractable"/>s; the index trigger presses / drags them (buttons click on release,
    /// the miniature rotates while dragged). In the Editor without a headset, the right-hand pointer
    /// falls back to the mouse (left button).
    /// </summary>
    [AddComponentMenu("CoForma/UI/Controller Ray Pointer")]
    public class ControllerRayPointer : MonoBehaviour
    {
        public enum Hand { Left, Right }

        public Hand hand = Hand.Right;
        public float maxDistance = 5f;
        public LayerMask layers = ~0;
        public LineRenderer line;
        public Transform reticle;
        [Range(0f, 1f)] public float triggerThreshold = 0.55f;
        public Color idleColor = new Color(1f, 1f, 1f, 0.35f);
        public Color hoverColor = new Color(1f, 1f, 1f, 0.9f);
        [Tooltip("Editor only: use the mouse when this controller is not connected (right hand only).")]
        public bool editorMouseFallback = true;

        internal static Transform ModalRoot;
        internal static RemoteFollowMock LiveView;
        internal Collider LiveHitCollider { get; private set; }

        Material m_RayOriginal, m_DotOriginal, m_UiPointer;
        Renderer m_Dot;
        int m_RayOrder, m_DotOrder;
        bool m_OverUi;
        RayInteractable m_Hover;
        RayInteractable m_Pressed;
        bool m_WasPressed;
        readonly System.Collections.Generic.List<BoxCollider> m_ModalHits = new();
        readonly RaycastHit[] m_BackgroundHits = new RaycastHit[32];

        /// <summary>Thumbstick of this controller (zero for the editor mouse).</summary>
        public Vector2 Thumbstick { get; private set; }
        /// <summary>What the ray is currently on (null if nothing interactable).</summary>
        public RayInteractable Hovered => m_Hover;
        /// <summary>This frame's pointing ray (controller, or the mouse in the editor).</summary>
        public Ray CurrentRay { get; private set; }
        internal Vector3 WorldTip { get; private set; }
        /// <summary>True while a controller or the editor mouse drives this pointer.</summary>
        public bool IsActive { get; private set; }
        public bool SelectHeld { get; private set; }
        public bool SelectPressedThisFrame { get; private set; }
        public OVRInput.Controller ControllerId => Controller;

        OVRInput.Controller Controller => hand == Hand.Right ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch;

        void Update()
        {
            bool connected = OVRInput.IsControllerConnected(Controller);
            Ray ray;
            bool pressed;
            bool mouse = false;

            if (connected)
            {
                ray = new Ray(transform.position, transform.forward);
                pressed = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, Controller) > triggerThreshold;
                Thumbstick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, Controller);
            }
            else if (!TryMouse(out ray, out pressed))
            {
                SetUiPointer(false);
                IsActive = false;
                SetVisible(false);
                SetHover(null);
                CancelPress();
                return;
            }
            else { mouse = true; Thumbstick = Vector2.zero; }

            if (m_Pressed && ModalRoot && !m_Pressed.transform.IsChildOf(ModalRoot)) CancelPress();
            CurrentRay = ray;
            IsActive = true;
            SelectHeld = pressed;
            SelectPressedThisFrame = pressed && !m_WasPressed;
            bool hit = ModalRoot ? ModalHit(ray, out var info) :
                LiveView ? LiveHit(ray, out info) :
                Physics.Raycast(ray, out info, maxDistance, layers, QueryTriggerInteraction.Collide);
            LiveHitCollider = LiveView && !ModalRoot && hit ? info.collider : null;
            var target = hit ? info.collider.GetComponentInParent<RayInteractable>() : null;
            if (target != null && !target.isActiveAndEnabled) target = null;
            bool wim = SessionRoleManager.Instance && SessionRoleManager.Instance.InWim;
            if (wim && hit && !ModalRoot && (!IsControl(target) || target.BackgroundPriority || target is MiniatureRotator))
                PreferWimControls(ray, ref info, ref target);
            else if (!ModalRoot && !LiveView && target != null && (target.BackgroundPriority || target is MiniatureRotator))
                PreferForeground(ray, ref info, ref target);

            // While something is held, it keeps the focus (no hover changes).
            if (m_Pressed == null)
                SetHover(target);

            if (SelectPressedThisFrame && target != null && target.OnPress(this, ray, info.point))
                m_Pressed = target;
            else if (pressed && m_Pressed != null)
                m_Pressed.OnDrag(this, ray);
            else if (!pressed && m_Pressed != null)
            {
                // The on-site camera can move a point out from under a stationary pointer.
                bool capturedPin = LiveView && m_Pressed is WallPoint pin && LiveView.IsLivePin(pin);
                Release(target == m_Pressed || capturedPin);
            }
            m_WasPressed = pressed;

            // Visuals (the mouse fallback needs none: the cursor is the pointer).
            SetUiPointer(!mouse && (ModalRoot || LiveView || (wim && (IsControl(target) || IsControl(m_Pressed)))));
            SetVisible(!mouse);
            WorldTip = ray.GetPoint(hit ? info.distance : maxDistance);
            if (mouse)
                return;
            float len = hit ? info.distance : maxDistance;
            bool active = target != null || m_Pressed != null;
            if (line)
            {
                line.SetPosition(0, ray.origin);
                line.SetPosition(1, ray.origin + ray.direction * len);
                Color c = active ? hoverColor : idleColor;
                line.startColor = c;
                line.endColor = new Color(c.r, c.g, c.b, hit ? c.a : 0f);
            }
            if (reticle)
            {
                reticle.gameObject.SetActive(hit);
                if (hit)
                {
                    reticle.position = info.point - ray.direction * 0.002f;
                    reticle.localScale = Vector3.one * (m_Pressed != null ? 0.008f : 0.012f);
                }
            }
        }

        static bool IsControl(RayInteractable target) =>
            target && target is not RestorationColumn && target is not WallPoint;

        void PreferWimControls(Ray ray, ref RaycastHit hit, ref RayInteractable target)
        {
            // Query UI triggers separately so a dense wall mesh cannot fill the hit buffer.
            int count = Physics.RaycastNonAlloc(ray, m_BackgroundHits, maxDistance, layers.value & (1 << 5),
                QueryTriggerInteraction.Collide);
            float nearest = float.PositiveInfinity;
            bool behind = true;
            for (int i = 0; i < count; i++)
            {
                var candidate = m_BackgroundHits[i];
                var control = candidate.collider.GetComponentInParent<RayInteractable>();
                if (!IsControl(control) || !control.isActiveAndEnabled) continue;
                bool lower = control.BackgroundPriority || control is MiniatureRotator;
                if (lower && !behind || lower == behind && candidate.distance >= nearest) continue;
                behind = lower;
                nearest = candidate.distance;
                target = control;
                hit = candidate;
            }
        }

        void SetUiPointer(bool over)
        {
            if (m_OverUi == over) return;
            if (over)
            {
                if (!m_UiPointer)
                {
                    var shader = Resources.Load<Shader>("RemoteFollow/ForegroundGraphic");
                    if (!shader) return;
                    m_UiPointer = new Material(shader) { renderQueue = 4000 };
                }
                if (reticle) m_Dot = reticle.GetComponent<Renderer>();
                if (line)
                {
                    m_RayOriginal = line.sharedMaterial;
                    m_RayOrder = line.sortingOrder;
                }
                if (m_Dot)
                {
                    m_DotOriginal = m_Dot.sharedMaterial;
                    m_DotOrder = m_Dot.sortingOrder;
                }
            }
            // Transparent sorting order takes priority over material queue for world-space canvases.
            if (line)
            {
                line.sharedMaterial = over ? m_UiPointer : m_RayOriginal;
                line.sortingOrder = over ? short.MaxValue - 1 : m_RayOrder;
            }
            if (m_Dot)
            {
                m_Dot.sharedMaterial = over ? m_UiPointer : m_DotOriginal;
                m_Dot.sortingOrder = over ? short.MaxValue : m_DotOrder;
            }
            m_OverUi = over;
        }

        void OnDestroy()
        {
            if (m_UiPointer) Destroy(m_UiPointer);
        }

        void OnDisable()
        {
            SetUiPointer(false);
            IsActive = false;
            SetHover(null);
            CancelPress();
        }

        bool LiveHit(Ray ray, out RaycastHit hit)
        {
            // Normal controls (including notes and detached windows) sit above the video.
            // The background itself is only actionable when no control or point was hit.
            hit = default;
            int best = 0;
            int count = Physics.RaycastNonAlloc(ray, m_BackgroundHits, maxDistance, layers, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count; i++)
            {
                var candidate = m_BackgroundHits[i];
                var control = candidate.collider.GetComponentInParent<RayInteractable>();
                if (!control || !control.isActiveAndEnabled) continue;
                if (DevMenu.IsOpen && (!DevMenu.Instance.canvas || !control.transform.IsChildOf(DevMenu.Instance.canvas.transform))) continue;
                int priority = control.BackgroundPriority || control is MiniatureRotator ? 2 : 3;
                if (control is WallPoint point)
                {
                    if (!LiveView.IsLivePin(point)) continue;
                    priority = 1;
                }
                if (priority < best || (priority == best && candidate.distance >= hit.distance)) continue;
                best = priority;
                hit = candidate;
            }
            return best > 0 || (!DevMenu.IsOpen && LiveView.HitVideo(ray, out hit, maxDistance));
        }

        bool ModalHit(Ray ray, out RaycastHit hit)
        {
            hit = default;
            float distance = maxDistance;
            ModalRoot.GetComponentsInChildren(false, m_ModalHits);
            foreach (var box in m_ModalHits)
            {
                if (!box.enabled || !box.Raycast(ray, out var candidate, distance)) continue;
                distance = candidate.distance;
                hit = candidate;
            }
            return hit.collider;
        }

        void PreferForeground(Ray ray, ref RaycastHit hit, ref RayInteractable target)
        {
            int count = Physics.RaycastNonAlloc(ray, m_BackgroundHits, maxDistance, layers, QueryTriggerInteraction.Collide);
            float firstSolid = float.PositiveInfinity;
            float nearestControl = float.PositiveInfinity;
            var foregroundHit = hit;
            RayInteractable foreground = null;
            for (int i = 0; i < count; i++)
            {
                var candidate = m_BackgroundHits[i];
                var control = candidate.collider.GetComponentInParent<RayInteractable>();
                // A tilted roof may project over the WIM button or grab bar.
                if (control is MiniatureRotator || (control && control.BackgroundPriority)) continue;
                if (!candidate.collider.isTrigger) firstSolid = Mathf.Min(firstSolid, candidate.distance);
                if (!control || !control.isActiveAndEnabled || candidate.distance >= nearestControl) continue;
                nearestControl = candidate.distance;
                foreground = control;
                foregroundHit = candidate;
            }
            if (!foreground || nearestControl > firstSolid + .001f) return;
            target = foreground;
            hit = foregroundHit;
        }

        void SetHover(RayInteractable t)
        {
            if (t == m_Hover) return;
            if (m_Hover != null) m_Hover.SetHover(this, false);
            m_Hover = t;
            if (m_Hover != null) m_Hover.SetHover(this, true);
        }

        void Release(bool over)
        {
            if (m_Pressed != null)
                m_Pressed.OnRelease(this, over);
            m_Pressed = null;
            m_WasPressed = false;
        }

        void CancelPress()
        {
            SelectHeld = SelectPressedThisFrame = false;
            if (m_Pressed != null) m_Pressed.OnCancel(this);
            m_Pressed = null;
            m_WasPressed = false;
        }

        void SetVisible(bool v)
        {
            if (line && line.enabled != v) line.enabled = v;
            if (reticle && !v && reticle.gameObject.activeSelf) reticle.gameObject.SetActive(false);
        }

        bool TryMouse(out Ray ray, out bool pressed)
        {
            ray = default;
            pressed = false;
#if ENABLE_INPUT_SYSTEM
            // Mouse = right controller in the Editor, and in a PC build when the desktop simulator is on.
            bool allowed = Application.isEditor ? editorMouseFallback : DesktopSimulator.Active;
            if (!allowed || hand != Hand.Right || Mouse.current == null)
                return false;
            var cam = Camera.main;
            if (cam == null)
                return false;
            ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
            // Right-dragging can block a new press, but an existing hold lasts until left-button release.
            pressed = Mouse.current.leftButton.isPressed && (m_WasPressed || !Mouse.current.rightButton.isPressed);
            return true;
#else
            return false;
#endif
        }
    }
}
