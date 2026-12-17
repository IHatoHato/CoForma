using UnityEngine;
using UnityEngine.Events;

namespace CoForma.MRUI
{
    /// <summary>
    /// Ray-clickable UI button with a visionOS-like response: on hover it lifts slightly and a soft highlight
    /// fades in; while pressed it sinks; release over the button fires <see cref="onClick"/>.
    /// The collider lives on this object (sized to its RectTransform by the builder).
    /// </summary>
    [AddComponentMenu("CoForma/UI/Ray Button")]
    public class RayButton : RayInteractable
    {
        public UnityEvent onClick = new UnityEvent();
        [Tooltip("Scaled for the hover/press response (defaults to this transform).")]
        public Transform visual;
        [Tooltip("Optional overlay whose alpha fades in on hover.")]
        public CanvasGroup highlight;
        public float hoverScale = 1.06f;
        public float pressScale = 0.93f;
        public bool interactable = true;

        Spring m_Scale = new Spring(0.3f, 0.7f, 1f);
        Spring m_Glow = new Spring(0.25f, 1f, 0f);
        bool m_Pressed;
        Vector3 m_BaseScale = Vector3.one;

        void Awake()
        {
            if (visual == null) visual = transform;
            m_BaseScale = visual.localScale;
            m_Scale.Snap(1f);
            if (highlight) highlight.alpha = 0f;
        }

        protected override void OnHoverChanged(bool hovered) => Retarget();

        public override bool OnPress(object pointer, Ray ray, Vector3 hitPoint)
        {
            if (!interactable) return false;
            m_Pressed = true;
            Retarget();
            return true;
        }

        public override void OnRelease(object pointer, bool over)
        {
            bool click = m_Pressed && over && interactable;
            m_Pressed = false;
            Retarget();
            if (click) onClick.Invoke();
        }

        void Retarget()
        {
            bool live = interactable;
            m_Scale.target = !live ? 1f : m_Pressed ? pressScale : IsHovered ? hoverScale : 1f;
            m_Glow.target = live && (IsHovered || m_Pressed) ? 1f : 0f;
        }

        void Update()
        {
            if (!interactable && (m_Pressed || m_Glow.target > 0f)) { m_Pressed = false; Retarget(); }
            float s = m_Scale.Step(Time.deltaTime);
            if (visual) visual.localScale = m_BaseScale * s;
            float g = m_Glow.Step(Time.deltaTime);
            if (highlight) highlight.alpha = Mathf.Clamp01(g);
        }
    }
}
