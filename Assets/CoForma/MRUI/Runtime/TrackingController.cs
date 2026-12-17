using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    /// <summary>
    /// "Track The Marks" (Figma "Frame 23"): following one wall point.
    /// <list type="bullet">
    /// <item>The top location card cross-fades to "Tracking the &lt;name&gt;"; the back button stops tracking.</item>
    /// <item>The tracked point gets a rippling halo and a small distance tag under it.</item>
    /// <item>When the point is outside your view, an arrow at the edge of your view points the way, with
    /// "&lt;name&gt; · 2.4 m".</item>
    /// </list>
    /// Started from the point chips on message cards.
    /// </summary>
    [AddComponentMenu("CoForma/UI/Tracking Controller")]
    [DefaultExecutionOrder(900)]
    public class TrackingController : MonoBehaviour
    {
        public static TrackingController Instance { get; private set; }

        [Header("Top bar")]
        public CanvasGroup cardNormal;
        public CanvasGroup cardTracking;
        public Text cardTrackingText;
        public RayButton backButton;

        [Header("Guides")]
        public WallPointManager points;
        public Transform edgeGuide;        // head-placed arrow (off-screen)
        public CanvasGroup edgeGroup;
        public RectTransform edgeArrow;    // the direction cone, pivot at its pearl
        [Tooltip("Angle the cone image points at when not rotated (deg, CCW from +x), negated.")]
        public float coneAngleOffset;
        public RectTransform edgeLabelRoot; // "name · distance" pill, kept on the inner side of the cone
        public float labelOffset = 200f;    // canvas px from the pearl towards the view centre
        public Text edgeLabel;
        public Transform distanceTag;      // under the point (on-screen)
        public CanvasGroup tagGroup;
        public Text tagLabel;

        [Header("Behaviour")]
        [Tooltip("Half-angle (deg) around the gaze inside which the point counts as 'in view'.")]
        public float inViewAngle = 24f;
        [Tooltip("Edge guide: distance in front of the eyes and radius around the gaze (m).")]
        public float edgeDistance = 1.0f, edgeRadius = 0f;
        [Tooltip("How far below the gaze line the guide sits (m).")]
        public float edgeDrop = 0.06f;
        [Tooltip("Label on the inner side of the arrow (follows its direction) or at a fixed spot under it.")]
        public bool labelFollowsDirection;
        public Vector2 labelFixed = new Vector2(0f, -260f);
        [Tooltip("Arrow nudges back and forth along its direction (canvas px), like a \"this way\" hint.")]
        public float nudge = 22f;
        [Tooltip("Mirror (rather than rotate upside down) when pointing left. For a right-pointing arrow image.")]
        public bool mirrorWhenLeft = true;

        public WallPoint Tracked { get; private set; }

        Spring m_Mode = new Spring(0.4f, 1f, 0f);       // card: 0 normal, 1 tracking
        Spring m_Edge = new Spring(0.3f, 1f, 0f);
        Spring m_Tag = new Spring(0.3f, 1f, 0f);
        Vector2 m_EdgeDir = Vector2.right;
        Vector3 m_EdgeScale = Vector3.one; // the guide canvas' own (tiny) world scale; the pop-in multiplies it
        Vector3 m_TagScale = Vector3.one;  // tag canvas scale at 1.5 m; grows with distance to stay readable

        void Awake()
        {
            Instance = this;
            if (edgeGroup) m_EdgeScale = edgeGroup.transform.localScale;
            if (tagGroup) m_TagScale = tagGroup.transform.localScale;
            if (backButton) backButton.onClick.AddListener(Stop);
            if (points) points.PointsChanged += OnPointsChanged;
            Apply(0f, 0f, 0f);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (points) points.PointsChanged -= OnPointsChanged;
        }

        /// <summary>Track this point; tracking it again stops.</summary>
        public void Toggle(WallPoint p)
        {
            if (p == null) return;
            if (Tracked == p) Stop();
            else Track(p);
        }

        public void Track(WallPoint p)
        {
            if (Tracked) Tracked.SetTracked(false);
            Tracked = p;
            p.SetTracked(true);
            p.Pulse();
            if (cardTrackingText) cardTrackingText.text = "Tracking the " + p.pointName;
            m_Mode.target = 1f;
        }

        public void Stop()
        {
            if (Tracked) Tracked.SetTracked(false);
            Tracked = null;
            m_Mode.target = 0f;
        }

        void OnPointsChanged()
        {
            if (Tracked == null || points == null) return;
            foreach (var p in points.Points) if (p == Tracked) return;
            Stop(); // the tracked point was deleted
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            var cam = Camera.main;
            bool tracking = Tracked != null && cam != null;
            bool inView = false;
            float dist = 0f;

            if (tracking)
            {
                Transform c = cam.transform;
                Vector3 toPoint = Tracked.transform.position - c.position;
                dist = toPoint.magnitude;
                inView = Vector3.Angle(c.forward, toPoint) < inViewAngle;

                // Edge guide: on a ring around the gaze, towards the point (behind you: towards the nearer side).
                Vector3 local = c.InverseTransformDirection(toPoint);
                Vector2 d = new Vector2(local.x, local.y);
                if (local.z < 0f && Mathf.Abs(d.x) < 0.2f) d.x = d.x >= 0f ? 1f : -1f;
                if (d.sqrMagnitude > 1e-6f) m_EdgeDir = Vector2.Lerp(m_EdgeDir, d.normalized, 1f - Mathf.Exp(-dt * 12f)).normalized;
                if (edgeGuide)
                {
                    Vector3 offset = c.right * m_EdgeDir.x + c.up * m_EdgeDir.y;
                    edgeGuide.SetPositionAndRotation(c.position + c.forward * edgeDistance + offset * edgeRadius - c.up * edgeDrop,
                        Quaternion.LookRotation(c.forward, c.up));
                }
                if (edgeArrow)
                {
                    // Pointing left: mirror the arrow instead of turning it upside down, so its glass highlights
                    // stay on top like in the Figma artwork.
                    float ang = Mathf.Atan2(m_EdgeDir.y, m_EdgeDir.x) * Mathf.Rad2Deg + coneAngleOffset;
                    bool flip = mirrorWhenLeft && Mathf.Abs(Mathf.DeltaAngle(0f, ang)) > 90f;
                    edgeArrow.localScale = new Vector3(flip ? -1f : 1f, 1f, 1f);
                    edgeArrow.localRotation = Quaternion.Euler(0f, 0f, flip ? ang - 180f : ang);
                }
                if (edgeLabelRoot) edgeLabelRoot.anchoredPosition = labelFollowsDirection ? -m_EdgeDir * labelOffset : labelFixed;
                if (edgeArrow) edgeArrow.anchoredPosition = m_EdgeDir * (nudge * (0.5f + 0.5f * Mathf.Sin(Time.time * 4f)));
                if (edgeLabel) edgeLabel.text = Tracked.pointName + " · " + FormatDistance(dist);

                // Tag under the point, facing the user.
                if (distanceTag)
                {
                    // Lies flat on the wall just under the marker (same orientation as the marker), so it never cuts
                    // into the real surface; the gap grows with the tag size so they never overlap.
                    Transform pt = Tracked.transform;
                    float k = Mathf.Max(1f, dist / 1.5f);
                    Vector3 pos = pt.position - pt.up * (0.065f + 0.02f * k) - pt.forward * 0.004f;
                    distanceTag.SetPositionAndRotation(pos, pt.rotation);
                }
                if (tagLabel) tagLabel.text = FormatDistance(dist);
                if (tagGroup) tagGroup.transform.localScale = m_TagScale * Mathf.Max(1f, dist / 1.5f); // constant apparent size
            }

            m_Edge.target = tracking && !inView ? 1f : 0f;
            m_Tag.target = tracking && inView ? 1f : 0f;
            Apply(m_Mode.Step(dt), m_Edge.Step(dt), m_Tag.Step(dt));
        }

        void Apply(float mode, float edge, float tagA)
        {
            if (cardNormal) cardNormal.alpha = 1f - Mathf.Clamp01(mode);
            if (cardTracking)
            {
                cardTracking.alpha = Mathf.Clamp01(mode);
                cardTracking.transform.localScale = Vector3.one * Mathf.LerpUnclamped(0.94f, 1f, mode);
            }
            if (edgeGroup)
            {
                edgeGroup.alpha = Mathf.Clamp01(edge);
                edgeGroup.gameObject.SetActive(edge > 0.001f);
                edgeGroup.transform.localScale = m_EdgeScale * Mathf.LerpUnclamped(0.8f, 1f, edge);
            }
            if (tagGroup)
            {
                tagGroup.alpha = Mathf.Clamp01(tagA);
                tagGroup.gameObject.SetActive(tagA > 0.001f);
            }
        }

        static string FormatDistance(float m) => m < 1f ? Mathf.RoundToInt(m * 100f) + " cm" : m.ToString("0.0") + " m";
    }
}
