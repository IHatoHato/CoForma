using System;
using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    /// <summary>
    /// A named point stuck flat on a real wall (BackTrace "button_interactive" look, but showing the first
    /// character of its name instead of an icon). Lives on a spatial-anchor GameObject; the visual faces out of
    /// the wall (canvas front = -Z towards the room). Hover lifts it slightly; B on hover asks to delete it.
    /// </summary>
    [AddComponentMenu("CoForma/UI/Wall Point")]
    public class WallPoint : RayInteractable
    {
        public Text initialLabel;
        public Transform visual;
        public CanvasGroup group;
        [Tooltip("Ring that ripples outwards while the point is being tracked.")]
        public FigmaRect halo;

        [NonSerialized] public string pointName = "";
        [NonSerialized] public string author = "";
        [NonSerialized] public Guid uuid;
        [NonSerialized] public bool isGhost;

        Spring m_Scale = new Spring(0.32f, 0.72f, 0f);
        Spring m_Alpha = new Spring(0.3f, 1f, 0f);
        bool m_Removing;
        Action m_OnRemoved;
        RemoteMarkProgressRing m_PlacementRing;

        public static string InitialOf(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "+";
            name = name.Trim();
            // First text element (keeps surrogate pairs / CJK intact), Latin upper-cased.
            int len = char.IsHighSurrogate(name[0]) && name.Length > 1 ? 2 : 1;
            return name.Substring(0, len).ToUpperInvariant();
        }

        public void SetName(string name)
        {
            pointName = name ?? "";
            if (initialLabel) initialLabel.text = MarkerLabel(pointName);
        }

        internal static string MarkerLabel(string name)
        {
            if (name != null && name.StartsWith("Point ", StringComparison.Ordinal))
            {
                if (name.Length == 7 && name[6] >= 'A' && name[6] <= 'Z') return name.Substring(6);
                if (int.TryParse(name.AsSpan(6), out int number) && number > 0) return number.ToString();
            }
            return InitialOf(name);
        }

        internal event Action<WallPoint> Clicked;
        internal string VoiceId = Guid.NewGuid().ToString("N");
        internal string Transcript;
        internal int VoiceRevision;
        Text m_Feedback;
        float m_FeedbackUntil;

        internal void VoiceFeedback(string message, float seconds = 6f)
        {
            if (!m_Feedback)
            {
                m_Feedback = Instantiate(initialLabel, initialLabel.transform.parent);
                m_Feedback.name = "Voice note";
                m_Feedback.supportRichText = false;
                m_Feedback.raycastTarget = false;
                m_Feedback.fontSize = 18;
                m_Feedback.color = Color.white;
                m_Feedback.alignment = TextAnchor.LowerCenter;
                m_Feedback.horizontalOverflow = HorizontalWrapMode.Wrap;
                m_Feedback.verticalOverflow = VerticalWrapMode.Overflow;
                var rect = m_Feedback.rectTransform;
                rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
                rect.pivot = new Vector2(.5f, 0);
                rect.sizeDelta = new Vector2(370, 120);
                rect.anchoredPosition = new Vector2(0, 52);
                m_Feedback.gameObject.AddComponent<Outline>().effectColor = Color.black;
            }
            m_Feedback.text = message;
            m_Feedback.enabled = !string.IsNullOrEmpty(message);
            m_FeedbackUntil = Time.unscaledTime + seconds;
        }

        protected override void OnDisable()
        {
            OnCancel(null);
            base.OnDisable();
        }

        internal event Action<WallPoint> Held;
        internal event Action<WallPoint, bool> HoldReleased;
        bool m_Pressed;
        bool m_HoldStarted;
        float m_PressTime;

        public override bool OnPress(object pointer, Ray ray, Vector3 hitPoint)
        {
            m_Pressed = !isGhost && !m_Removing && (Clicked != null || Held != null);
            m_PressTime = Time.unscaledTime;
            m_HoldStarted = false;
            return m_Pressed;
        }

        public override void OnDrag(object pointer, Ray ray)
        {
            if (!m_Pressed || m_HoldStarted || Held == null || Time.unscaledTime - m_PressTime < .32f) return;
            m_HoldStarted = true;
            Held.Invoke(this);
        }

        public override void OnRelease(object pointer, bool over)
        {
            if (m_HoldStarted) HoldReleased?.Invoke(this, true);
            else if (m_Pressed && over) Clicked?.Invoke(this);
            m_Pressed = false;
            m_HoldStarted = false;
        }

        public override void OnCancel(object pointer)
        {
            if (m_HoldStarted) HoldReleased?.Invoke(this, false);
            m_Pressed = m_HoldStarted = false;
        }

        /// <summary>Pops in (scale from 0.4 with a small bounce).</summary>
        public void Appear(bool ghost)
        {
            isGhost = ghost;
            if (ghost && TryGetComponent<Collider>(out var collider)) collider.enabled = false;
            m_Scale.Snap(0.4f);
            m_Scale.target = 1f;
            m_Alpha.Snap(0f);
            m_Alpha.target = ghost ? 0.6f : 1f;
        }

        public void Solidify()
        {
            isGhost = false;
            if (TryGetComponent<Collider>(out var collider)) collider.enabled = true;
            m_Alpha.target = 1f;
            m_Scale.velocity += 2.5f; // tiny "placed" pulse
        }

        internal void ShowPlacementProgress(float progress)
        {
            if (!initialLabel) return;
            if (!m_PlacementRing)
            {
                var ring = new GameObject("Hold Progress", typeof(RectTransform)) { layer = initialLabel.gameObject.layer };
                var rect = (RectTransform)ring.transform;
                rect.SetParent(initialLabel.transform.parent, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                rect.localPosition -= Vector3.forward * .5f;
                m_PlacementRing = ring.AddWorldGraphic<RemoteMarkProgressRing>();
                m_PlacementRing.material = initialLabel.material;
                m_PlacementRing.raycastTarget = false;
                m_PlacementRing.color = new Color32(0, 136, 255, 255);
                initialLabel.enabled = false;
            }
            m_PlacementRing.SetProgress(progress);
        }

        internal void ClearPlacementProgress()
        {
            if (!m_PlacementRing) return;
            m_PlacementRing.gameObject.SetActive(false);
            Destroy(m_PlacementRing.gameObject);
            m_PlacementRing = null;
            if (initialLabel) initialLabel.enabled = true;
        }

        /// <summary>"Here I am": a few quick bounces (used by "Track The Marks" chips in messages).</summary>
        public void Pulse()
        {
            if (m_Removing) return;
            m_PulseTime = 1.2f;
        }

        float m_PulseTime;
        bool m_Tracked;
        float m_HaloPhase;

        /// <summary>Tracking highlight: a ring keeps rippling out from the point (radar ping).</summary>
        public void SetTracked(bool on)
        {
            m_Tracked = on;
            m_HaloPhase = 0f;
            if (!on && halo) halo.color = new Color(1f, 1f, 1f, 0f);
        }

        void UpdateHalo(float dt)
        {
            if (!halo || !m_Tracked) return;
            m_HaloPhase = Mathf.Repeat(m_HaloPhase + dt / 1.5f, 1f);
            float e = 1f - (1f - m_HaloPhase) * (1f - m_HaloPhase); // ease-out
            halo.rectTransform.localScale = Vector3.one * Mathf.Lerp(1f, 2.3f, e);
            halo.color = new Color(1f, 1f, 1f, 0.85f * (1f - m_HaloPhase));
        }

        /// <summary>Shrinks away, then calls back (the manager destroys the anchor object).</summary>
        public void Remove(Action onRemoved)
        {
            m_Removing = true;
            m_OnRemoved = onRemoved;
            m_Scale.target = 0.3f;
            m_Alpha.target = 0f;
        }

        protected override void OnHoverChanged(bool hovered)
        {
            if (!m_Removing) m_Scale.target = hovered ? 1.15f : 1f;
        }

        void Update()
        {
            if (m_Feedback && Time.unscaledTime >= m_FeedbackUntil) m_Feedback.enabled = false;
            float dt = Time.deltaTime;
            if (m_PulseTime > 0f)
            {
                m_PulseTime -= dt;
                if (Mathf.Repeat(m_PulseTime, 0.4f) > 0.4f - dt) m_Scale.velocity += 6f; // kick every 0.4 s
            }
            UpdateHalo(dt);
            float s = m_Scale.Step(dt);
            float a = m_Alpha.Step(dt);
            if (visual) visual.localScale = Vector3.one * Mathf.Max(0.01f, s);
            if (group) group.alpha = Mathf.Clamp01(a);
            if (m_Removing && a < 0.02f)
            {
                m_Removing = false;
                var cb = m_OnRemoved;
                m_OnRemoved = null;
                cb?.Invoke();
            }
        }
    }
}
