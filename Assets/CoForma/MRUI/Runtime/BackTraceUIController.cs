using System.Collections.Generic;
using UnityEngine;

namespace CoForma.MRUI
{
    /// <summary>
    /// UI states of the BackTrace call screen and their spring-driven transitions:
    /// <list type="bullet">
    /// <item>Miniature panel: mini (Figma "Frame 7") &lt;-&gt; expanded (Figma "Frame 10"). The resize arc toggles it,
    /// the panel's close button collapses it. Expanding auto-collapses the message toolbar.</item>
    /// <item>Message toolbar: open (search field + close) &lt;-&gt; collapsed chat button. The search capsule melts
    /// into the round button as one piece of glass (<see cref="GlassBlob"/> smooth union) while the × turns
    /// into the chat icon.</item>
    /// </list>
    /// All rects are Figma frame coordinates (top-left origin, y down) on RectTransforms anchored top-left.
    /// </summary>
    [AddComponentMenu("CoForma/UI/BackTrace UI Controller")]
    public class BackTraceUIController : MonoBehaviour
    {
        public const float FrameW = 2992f, FrameH = 1684f;

        [Header("Springs (SwiftUI-style response / damping)")]
        public Spring panelSpring = new Spring(0.62f, 0.86f);
        public Spring toolbarSpring = new Spring(0.55f, 0.82f);

        [Header("Buttons")]
        public RayButton resizeButton;
        public RayButton panelCloseButton;
        public RayButton toolbarButton;

        [Header("Miniature panel")]
        public Transform uiRoot;
        public float viewDistance = 1.8f;
        public RectTransform panelGlass;
        public FigmaRect panelGlassRect;
        public Rect panelMini, panelBig, panelClosed;
        public float radiusOpen = 60f, radiusClosed = 36f;
        public RectTransform closeRoot;
        public CanvasGroup closeGroup;
        public Vector2 closeMini, closeBig;      // centres
        public RectTransform resizeRoot;
        public Vector2 resizeMini, resizeBig, resizeClosed; // centres
        public RectTransform innHolder;
        public Rect innMini, innBig, innClosed;
        public Transform innPivot;
        public Vector3 pivotMiniPos, pivotBigPos, pivotClosedPos; // holder-local (Figma px, holder centre)
        public float pivotMiniScale = 1f, pivotBigScale = 1f, pivotClosedScale = 1f;
        public CanvasGroup expandedOverlay;
        public CanvasGroup closedOverlay;
        public CanvasGroup topBar;
        public Vector2 topBarCenter = new Vector2(1496f, 268.5f);

        [Header("Message toolbar")]
        public GlassBlob toolbarGlass;
        public Rect capsuleOpen = new Rect(2157, 1473, 572, 96);
        public Rect circle = new Rect(2753, 1473, 96, 96);
        public Color openTint = new Color(0.96f, 0.96f, 0.96f, 0.8f);
        public Color closedTint = new Color(0.42f, 0.42f, 0.42f, 0.45f);
        public FigmaRect searchShadow;
        public FigmaRect circleShadow;
        public float shadowAlpha = 0.12f;
        public CanvasGroup searchContent;
        public Vector2 searchContentCenter = new Vector2(2443f, 1521f);
        public CanvasGroup closeIcon;
        public CanvasGroup chatIcon;

        /// <summary>Closed = small "Overview" card (Figma Frame 9), Mini = Frame 7, Expanded = Frame 10.</summary>
        public enum PanelState { Closed = -1, Mini = 0, Expanded = 1 }

        public PanelState Panel { get; private set; } = PanelState.Mini;
        public bool Expanded => Panel == PanelState.Expanded;
        public bool ToolbarOpen { get; private set; } = true;
        bool m_DetachExpanded;
        bool m_RestorationFocused;
        PanelState m_PreviousPanel;
        bool m_PreviousToolbar;
        CanvasGroup m_RestorationParticipants;
        FigmaRect m_OverviewShade;
        Material m_OverviewShadeMaterial;
        Spring m_RestorationFocus = new Spring(.45f, .92f);
        readonly List<Collider> m_LockedColliders = new();

        bool m_Dirty = true;

        void Awake()
        {
            if (resizeButton) resizeButton.onClick.AddListener(OnResizeClicked);
            if (panelCloseButton) panelCloseButton.onClick.AddListener(OnCloseClicked);
            if (toolbarButton) toolbarButton.onClick.AddListener(() => SetToolbarOpen(!ToolbarOpen));
            panelSpring.Snap((float)Panel);
            toolbarSpring.Snap(ToolbarOpen ? 1f : 0f);
            Apply(panelSpring.value, toolbarSpring.value);
        }

        // Arc: closed card -> back to the original mini panel; mini <-> expanded.
        void OnResizeClicked() => SetPanel(Panel == PanelState.Mini ? PanelState.Expanded : PanelState.Mini);

        // ×: expanded -> mini; mini -> closed card.
        void OnCloseClicked() => SetPanel(Panel == PanelState.Expanded ? PanelState.Mini : PanelState.Closed);

        public void ToggleExpanded() => SetPanel(Expanded ? PanelState.Mini : PanelState.Expanded);

        public void SetExpanded(bool on) => SetPanel(on ? PanelState.Expanded : PanelState.Mini);

        public void SetPanel(PanelState state)
        {
            if (m_RestorationFocused && state != PanelState.Closed) return;
            Panel = state;
            panelSpring.target = (float)state;
            if (state == PanelState.Expanded && ToolbarOpen && !m_DetachExpanded)
                SetToolbarOpen(false); // the big panel needs the room: put the message bar away
            m_Dirty = true;
        }

        internal void SetDetachedPresentation(bool enabled)
        {
            if (m_DetachExpanded == enabled) return;
            m_DetachExpanded = enabled;
            if (!enabled && Expanded) SetToolbarOpen(false);
            m_Dirty = true;
        }

        public void SetToolbarOpen(bool open)
        {
            if (m_RestorationFocused && open) return;
            ToolbarOpen = open;
            toolbarSpring.target = open ? 1f : 0f;
            m_Dirty = true;
        }

        internal void SetRestorationFocus(bool focused, Material shape)
        {
            if (m_RestorationFocused == focused) return;
            m_RestorationFocused = focused;
            m_RestorationFocus.target = focused ? 1f : 0f;
            if (focused)
            {
                var canvas = GetComponentInChildren<Canvas>();
                var participants = canvas ? canvas.transform.Find("RemoteParticipants") : null;
                if (participants && !m_RestorationParticipants)
                    m_RestorationParticipants = participants.gameObject.AddComponent<CanvasGroup>();
                if (panelGlass && !m_OverviewShade)
                {
                    var overlay = new GameObject("Overview disabled shade", typeof(RectTransform));
                    var rect = (RectTransform)overlay.transform;
                    rect.SetParent(panelGlass, false);
                    rect.anchorMin = Vector2.zero;
                    rect.anchorMax = Vector2.one;
                    rect.offsetMin = rect.offsetMax = Vector2.zero;
                    m_OverviewShadeMaterial = new Material(shape) { renderQueue = 3005 };
                    m_OverviewShadeMaterial.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
                    m_OverviewShade = overlay.AddWorldGraphic<FigmaRect>();
                    m_OverviewShade.material = m_OverviewShadeMaterial;
                    m_OverviewShade.color = Color.clear;
                    m_OverviewShade.raycastTarget = false;
                }

                m_PreviousPanel = Panel;
                m_PreviousToolbar = ToolbarOpen;
                LockColliders(panelGlass ? panelGlass.parent : null);
                LockColliders(toolbarGlass ? toolbarGlass.transform.parent : null);
                LockColliders(participants);
                SetPanel(PanelState.Closed);
                SetToolbarOpen(false);
            }
            else
            {
                foreach (var collider in m_LockedColliders)
                    if (collider) collider.enabled = true;
                m_LockedColliders.Clear();
                SetPanel(m_PreviousPanel);
                SetToolbarOpen(m_PreviousToolbar);
            }
            m_Dirty = true;
        }

        void LockColliders(Transform root)
        {
            if (!root) return;
            foreach (var collider in root.GetComponentsInChildren<Collider>(true))
            {
                if (!collider.enabled) continue;
                collider.enabled = false;
                m_LockedColliders.Add(collider);
            }
        }

        void OnDestroy()
        {
            if (m_OverviewShadeMaterial) Destroy(m_OverviewShadeMaterial);
        }

        void Update()
        {
            if (!m_Dirty && panelSpring.IsSettled && toolbarSpring.IsSettled && m_RestorationFocus.IsSettled)
                return;
            float dt = Time.deltaTime;
            panelSpring.Step(dt);
            if (m_DetachExpanded && Panel == PanelState.Mini && panelSpring.value < 0f)
                panelSpring.Snap(0f);
            toolbarSpring.Step(dt);
            float focus = Mathf.Clamp01(m_RestorationFocus.Step(dt));
            bool settled = panelSpring.IsSettled && toolbarSpring.IsSettled && m_RestorationFocus.IsSettled;
            if (settled)
            {
                // Land exactly on the Figma layout.
                panelSpring.Snap(panelSpring.target);
                toolbarSpring.Snap(toolbarSpring.target);
            }
            Apply(panelSpring.value, toolbarSpring.value);
            if (m_RestorationParticipants) m_RestorationParticipants.alpha = 1f - focus;
            if (m_OverviewShade)
            {
                m_OverviewShade.enabled = focus > .001f;
                m_OverviewShade.radius = panelGlassRect ? panelGlassRect.radius : radiusClosed;
                m_OverviewShade.color = new Color(0f, 0f, 0f, .43f * focus);
            }
            m_Dirty = !settled;
        }

        /// <summary>
        /// Poses the UI for panel progress e (-1 closed card, 0 mini, 1 expanded) and toolbar progress
        /// q (0 collapsed, 1 open).
        /// </summary>
        public void Apply(float e, float q)
        {
            ApplyPanel(e);
            ApplyToolbar(q);
            if (panelCloseButton) panelCloseButton.interactable = Panel != PanelState.Closed;
        }

        // ------------------------------------------------------------------ miniature panel

        void ApplyPanel(float e)
        {
            // e >= 0: mini -> expanded. e < 0: mini -> closed card (c = 0..1).
            bool toClosed = e < 0f;
            float c = toClosed ? -e : 0f;
            float x = toClosed ? 0f : e;

            Rect panel = toClosed ? LerpRect(panelMini, panelClosed, c) : LerpRect(panelMini, panelBig, x);
            if (panelGlass) SetRect(panelGlass, panel);
            if (panelGlassRect) panelGlassRect.radius = Mathf.Max(0f, Mathf.LerpUnclamped(radiusOpen, radiusClosed, c));

            if (closeRoot)
            {
                // Expanding: the × travels with the panel corner. Closing: it rides the shrinking corner and fades.
                Vector2 cm = Vector2.LerpUnclamped(closeMini, closeBig, x);
                if (toClosed) cm = panel.position + (closeMini - panelMini.position) * Mathf.Clamp(panel.height / panelMini.height, 0.2f, 1.5f);
                SetCenter(closeRoot, cm);
                if (closeGroup)
                {
                    float a = 1f - Ease.Step(0f, 0.45f, c);
                    closeGroup.alpha = a;
                    closeGroup.gameObject.SetActive(a > 0.001f);
                }
            }
            if (resizeRoot)
                SetCenter(resizeRoot, toClosed ? Vector2.LerpUnclamped(resizeMini, resizeClosed, c) : Vector2.LerpUnclamped(resizeMini, resizeBig, x));

            if (innHolder)
            {
                SetRect(innHolder, toClosed ? LerpRect(innMini, innClosed, c) : LerpRect(innMini, innBig, x));
                if (innPivot)
                {
                    innPivot.localPosition = toClosed ? Vector3.LerpUnclamped(pivotMiniPos, pivotClosedPos, c) : Vector3.LerpUnclamped(pivotMiniPos, pivotBigPos, x);
                    float s = toClosed ? Mathf.LerpUnclamped(pivotMiniScale, pivotClosedScale, c) : Mathf.LerpUnclamped(pivotMiniScale, pivotBigScale, x);
                    innPivot.localScale = Vector3.one * Mathf.Max(1e-4f, s);
                    // Panel-aligned (not turned towards the eye): edges parallel to the panel stay level on screen
                    // wherever the model sits in the field of view.
                    innPivot.localRotation = Quaternion.identity;
                }
            }

            // Detail layers of the expanded view ride on the panel and fade in late.
            RideOverlay(expandedOverlay, Ease.Step(0.55f, 1f, x), panel, panelBig);
            RideOverlay(closedOverlay, Ease.Step(0.5f, 1f, c), panel, panelClosed);

            if (topBar)
            {
                float inlineExpansion = m_DetachExpanded ? 0f : x;
                float a = 1f - Ease.Step(0f, 0.45f, inlineExpansion);
                topBar.alpha = a;
                topBar.gameObject.SetActive(a > 0.001f);
                ScaleAbout((RectTransform)topBar.transform, 1f - 0.05f * Mathf.Clamp01(inlineExpansion), topBarCenter);
            }
        }

        // Detail layer authored for one panel rect: fades with alpha a and stays pinned to the current panel's
        // top-left corner, scaled with its height, so it grows / shrinks with the glass.
        static void RideOverlay(CanvasGroup g, float a, Rect panel, Rect authored)
        {
            if (!g) return;
            g.alpha = a;
            g.gameObject.SetActive(a > 0.001f);
            var rt = (RectTransform)g.transform;
            float s = Mathf.Max(1e-3f, panel.height / authored.height);
            rt.localScale = new Vector3(s, s, 1f);
            rt.localPosition = (Vector3)(ToLocal(panel.position) - s * ToLocal(authored.position));
        }

        // ------------------------------------------------------------------ message toolbar

        void ApplyToolbar(float q)
        {
            float g = Mathf.Clamp(q, -0.02f, 1.06f);
            // The capsule keeps its height and slides/shrinks into the round button.
            var cap = new Rect(Mathf.LerpUnclamped(circle.x, capsuleOpen.x, g), capsuleOpen.y,
                               Mathf.LerpUnclamped(circle.width, capsuleOpen.width, g), capsuleOpen.height);
            // Surface tension: a neck forms just before they touch, and the button swells briefly as it absorbs.
            float smooth = 44f * Ease.Step(0.97f, 0.72f, q);
            float m = Mathf.Clamp01(1f - q / 0.7f);
            float swell = 1f + 0.07f * Mathf.Sin(Mathf.PI * m);
            Rect btn = ScaleRect(circle, swell);

            if (toolbarGlass)
            {
                toolbarGlass.SetShapes(cap, capsuleOpen.height * 0.5f, btn, btn.height * 0.5f, smooth);
                toolbarGlass.color = Color.LerpUnclamped(closedTint, openTint, Ease.Step(0.1f, 0.9f, q));
            }
            if (searchShadow)
            {
                SetRect(searchShadow.rectTransform, cap);
                searchShadow.color = new Color(0f, 0f, 0f, shadowAlpha * Ease.Step(0.25f, 0.9f, q));
            }
            if (circleShadow)
            {
                SetRect(circleShadow.rectTransform, btn);
                circleShadow.color = new Color(0f, 0f, 0f, shadowAlpha * Ease.Step(0f, 0.6f, q));
            }

            if (searchContent)
            {
                float a = Ease.Step(0.55f, 0.95f, q);
                searchContent.alpha = a;
                searchContent.gameObject.SetActive(a > 0.001f);
                var rt = (RectTransform)searchContent.transform;
                ScaleAbout(rt, 0.9f + 0.1f * a, searchContentCenter);
                rt.localPosition += new Vector3((cap.x - capsuleOpen.x) * 0.8f, 0f, 0f);
            }

            // × spins away, the chat bubbles pop in (cross-fade through the middle of the merge).
            if (closeIcon)
            {
                float a = Ease.Step(0.35f, 0.8f, q);
                closeIcon.alpha = a;
                var t = closeIcon.transform;
                t.localScale = Vector3.one * (0.55f + 0.45f * a);
                t.localRotation = Quaternion.Euler(0f, 0f, -90f * (1f - a));
            }
            if (chatIcon)
            {
                float a = Ease.Step(0.45f, 0.08f, q);
                chatIcon.alpha = a;
                var t = chatIcon.transform;
                t.localScale = Vector3.one * (0.55f + 0.45f * a) * swell;
                t.localRotation = Quaternion.Euler(0f, 0f, 25f * (1f - a));
            }
        }

        // ------------------------------------------------------------------ helpers

        static Rect LerpRect(Rect a, Rect b, float t) =>
            new Rect(Mathf.LerpUnclamped(a.x, b.x, t), Mathf.LerpUnclamped(a.y, b.y, t),
                     Mathf.Max(1f, Mathf.LerpUnclamped(a.width, b.width, t)), Mathf.Max(1f, Mathf.LerpUnclamped(a.height, b.height, t)));

        static Rect ScaleRect(Rect r, float s)
        {
            Vector2 c = r.center;
            Vector2 size = r.size * s;
            return new Rect(c - size * 0.5f, size);
        }

        static Vector2 ToLocal(Vector2 figma) => new Vector2(figma.x - FrameW * 0.5f, FrameH * 0.5f - figma.y);

        /// <summary>RectTransform anchored to its parent's top-left, pivot centre (builder's Place convention).</summary>
        public static void SetRect(RectTransform rt, Rect r)
        {
            rt.sizeDelta = r.size;
            rt.anchoredPosition = new Vector2(r.center.x, -r.center.y);
        }

        static void SetCenter(RectTransform rt, Vector2 c) => rt.anchoredPosition = new Vector2(c.x, -c.y);

        /// <summary>Scales a full-frame group (pivot at frame centre) about a Figma point.</summary>
        static void ScaleAbout(RectTransform rt, float s, Vector2 figmaPoint)
        {
            Vector2 p = ToLocal(figmaPoint);
            rt.localScale = new Vector3(s, s, 1f);
            rt.localPosition = (Vector3)((1f - s) * p);
        }
    }
}
