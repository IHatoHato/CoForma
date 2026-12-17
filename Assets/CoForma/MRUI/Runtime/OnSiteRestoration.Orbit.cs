using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    internal sealed partial class OnSiteRestoration
    {
        const float InfoWidth = 670f;
        const float BodyHeight = 333f;
        const float FooterHeight = 82f;
        const float CompactFooterWidth = 224f;
        static readonly Vector2 BodySize = new(InfoWidth, BodyHeight);

        // The info window is its own window. It chases its dock beside the model window on a slightly
        // underdamped spring: it trails, catches up and settles with a little bounce.
        const float BodyFrequency = 2.1f;
        const float BodyDamping = .66f;
        // Passing through the point is a quick, decisive hop rather than a slow drift across it.
        const float CrossFrequency = 3.4f;
        const float CrossDamping = .82f;
        // How long the window may be held back by the point before it hops to the other side (beyond half
        // the hop, so it can never hop straight back).
        const float CrossMargin = 56f;
        // The point starts holding the window back slightly before it is actually beside it.
        const float BesideMargin = 64f;
        // The View Notes row is either attached to the info window or released onto its orbit; there is no
        // half-peeled state in between, only the short animation from one to the other.
        // Reach = distance (plane units, depth change included) between the attached card and the point.
        // An up/down pull lets go at the corner-to-corner limit (see HoldOnPoint); a sideways or depth pull,
        // which the slide can't absorb, lets go once the reach passes ReleaseReach.
        const float ReleaseReach = 300f;
        const float DepthReleaseMetres = .45f;
        const float DepthReturnMetres = .32f;
        const float MergeTouch = 96f;
        const float MergeReach = 72f;
        const float MinReleasedTime = .20f;
        // Distances in normalized eye viewport coordinates.
        const float VisualCaptureGap = .035f;
        readonly Vector2[] m_BodyOutline = new Vector2[4];
        readonly Vector2[] m_RowOutline = new Vector2[4];
        const float RightEdgeSlack = 24f;
        const float ReturnTravel = 22f;
        float m_ReleaseLimit = ReleaseReach;
        float m_RightEdgeLimit;
        Vector3 m_PullAxis, m_PreviousBody;
        float m_FurthestPull, m_ApproachTravel;
        bool m_LeftCaptureRange, m_Returning, m_DepthReleased;
        // The row shrinks to its compact width during the first part of a release (and widens during the last
        // part of a merge), so it can swing around the info window instead of sweeping across it.
        const float CompactShare = .4f;
        // The released row lies on the point's own surface, lifted this far (metres) towards the viewer so it never
        // sinks into the surface the point sits on.
        const float PointLift = .001f;
        // Turning between the info window's plane and the point's plane only takes this share of a move, at the
        // point's end of it: a merge first turns the row off the point's plane, right where it is, and only then
        // carries it flat to its slot; a release carries it out flat and lays it onto the point's plane on arrival.
        const float TiltShare = .3f;
        static readonly Vector2 CompactSize = new(CompactFooterWidth, FooterHeight);

        // While attached, the point holds the info window through the View Notes row: when the model card pulls
        // away, the info window lags and slides along the model card's edge. It lets go once it has slid so far
        // that only the corners still touch. SlideKeep is how much the two cards still overlap at that moment
        // (0 = exactly corner to corner).
        const float SlideKeep = 12f;
        // While held, the info window still gives a little to the model card (0 = stays put, 1 = no hold at all).
        // It reads as reluctantly being dragged along rather than frozen in place.
        const float HoldGive = .1f;
        // Letting go is a clear snap back to centre with a visible rebound.
        const float RecoilFrequency = 2.4f;
        const float RecoilDamping = .36f;

        const float OrbitClearance = 48f;
        readonly Vector2[] m_OrbitCard = new Vector2[4];
        bool m_RightPeel;
        Vector3 m_PeelStartWorld, m_LastFooterWorld;
        float m_ReverseSplit;
        bool m_RightEdgeRelease;

        RectTransform m_InfoCanvas, m_InfoFooter;
        readonly Vector3[] m_Corners = new Vector3[4];
        RectTransform[] m_WindowPieces;
        ModelPoint m_LayoutPoint;
        Vector2 m_FooterPosition, m_FooterVelocity;
        Vector3 m_BodyPosition, m_BodyVelocity, m_PreviousDock;
        int m_BodySide;
        bool m_Crossing, m_BodyClear;
        float m_Split;
        // Where the point is holding the info window (body centre Y). Not clamped: it is the grip, the slide
        // range decides how much of it the model card still allows.
        float m_HoldY;
        // Released: the info window has let go of the point and the View Notes row stays on its orbit.
        // Recoil: the snap back to centre right after letting go.
        bool m_Released, m_Recoil;
        float m_RecoilTime;
        // Depth at opening or the most recent capture, in the info canvas frame.
        float m_DepthBaseline;
        // Which way the row swings around the info window while moving between its slot and its orbit (0 = straight),
        // decided when a release or merge starts and kept for that whole move.
        int m_DetourSide;
        bool m_DetourForRelease;
        // The point's own plane (world space): origin, upright axes, normal, and plane units per world unit. The
        // released row is coplanar with the point in this plane, whatever the model window does.
        Vector3 m_PointOrigin, m_PointRight, m_PointUp, m_PointNormal;
        float m_PointScale = 1f;
        Matrix4x4 m_WorldToMarker;
        // That plane's orientation relative to the info window's plane: the row's rotation once released.
        Quaternion m_PointTilt = Quaternion.identity;
        BoxCollider m_FooterHitbox;
        RestorationTetherGraphic m_Tether;
        Material m_InfoShapeMaterial;
        // Critically damped: the row arrives on its orbit (or back in its slot) and stops, without overshooting
        // the end of its path and stalling there.
        Spring m_Separation = new(.5f, 1f);
        Spring m_TetherBend = new(.47f, .58f);
        float m_InfoScale, m_OrbitAngle, m_SeparationAllowance;

        bool m_OrbitHasPose;

        void BuildOrbitingInformation()
        {
            m_InfoCanvas = CreateCanvas("Orbiting point information", m_Root.transform, Vector2.one, FocusSortingOrder);
            var content = Rect("Model information and View Notes", m_InfoCanvas, new Rect(0, 0, 1, 1));
            m_InfoShapeMaterial = new Material(m_ShapeMaterial);
            m_InfoShapeMaterial.SetFloat("_ZTest", (float)CompareFunction.Always);
            m_Tether = Rect("Continuous glass surface", content, new Rect(0, 0, 1, 1))
                .gameObject.AddComponent<RestorationTetherGraphic>();
            m_Tether.Initialize();
            m_Tether.color = Glass;
            m_Info = Panel("Model information", content, new Rect(Vector2.zero, BodySize), Glass, 32);
            m_Info.GetChild(0).GetComponent<Graphic>().enabled = false;
            Label("Column", m_Info, new Rect(28, 17, 376, 52), ColumnName, 34, Ink, bold: true);
            m_InfoAuthor = Label("Version author", m_Info, new Rect(420, 19, 222, 46), "", 19, SecondaryInk,
                TextAnchor.MiddleRight);
            m_InfoHeight = Metric(28, "", "Post height");
            m_InfoDiameter = Metric(184, "", "Base dia.");
            Metric(340, "18-25 cm", "Repair width");
            Metric(496, "2-9 cm", "Repair depth");
            Shape("Divider", m_Info, new Rect(28, 187, 614, 2), Frost, 0);
            MaterialCard(28, "0.4 L", "NHL 3.5 lime grout", "Internal fill 3-6 cm");
            MaterialCard(343, "1.2 L", "NHL 2 lime mortar", "External fill 1-5 cm");

            m_InfoFooter = Panel("View Notes row", content, new Rect(0, BodyHeight, InfoWidth, FooterHeight), Glass, 31);
            m_InfoFooter.GetChild(0).GetComponent<Graphic>().enabled = false;
            m_FooterHitbox = m_InfoFooter.GetComponent<BoxCollider>();
            Button("View Notes", m_InfoFooter, new Rect(27, 10, 170, 55), Frost, Ink, () => Open(Page.Notes));
            foreach (var graphic in content.GetComponentsInChildren<Graphic>(true))
            {
                if (graphic is FigmaRect) graphic.material = m_InfoShapeMaterial;
                else if (graphic != m_Tether && m_DimMaterial) graphic.material = m_DimMaterial;
            }
            m_InfoMotion = new PanelMotion(content, Vector2.zero, Vector2.one, .52f);
        }

        void LateUpdate()
        {
            if (m_CameraOpen) { FitShutter(); return; }
            if (m_Root && m_Root.activeInHierarchy) AnimateRestoration(Time.unscaledDeltaTime);
        }

        void ResetOrbitingInformation()
        {
            m_OrbitHasPose = false;
            m_OrbitAngle = 0f;
            m_RightPeel = m_RightEdgeRelease = false;
            m_FooterVelocity = Vector2.zero;
            m_BodyVelocity = Vector3.zero;
            m_BodySide = 0;
            m_Crossing = false;
            m_BodyClear = true;
            m_Split = 0f;
            m_Released = m_Recoil = m_DetourForRelease = false;
            m_DetourSide = 0;
            m_ReleaseLimit = ReleaseReach;
            m_RightEdgeLimit = float.PositiveInfinity;
            m_Separation.Snap(0f);
            m_TetherBend.Snap(0f);
            m_InfoScale = Mathf.Clamp(m_ModelCanvas.localScale.x * 1.2f, .00058f, .00135f);
            m_InfoCanvas.localScale = Vector3.one * m_InfoScale;
            // Measured on the first placed frame, so the layout the user opened with counts as "attached".
            m_SeparationAllowance = -1f;
        }

        float DockDistance()
        {
            var frame = m_ModelCanvas.rect;
            Vector3 edge = m_ModelCanvas.TransformPoint(new Vector3(frame.xMin + 1752f, frame.yMax - 765f));
            return Vector3.Distance(edge, m_LayoutPoint.marker.transform.position);
        }

        // Work in one plane parallel to the world-locked window. A projected obstacle encloses its
        // footprint from both eyes, including the disparity when the window is closer than the point.
        void GetEyes(Transform plane, out Vector3 left, out Vector3 right)
        {
            var cam = m_Session.eye;
            if (cam.stereoEnabled)
            {
                left = plane.InverseTransformPoint(cam.GetStereoViewMatrix(Camera.StereoscopicEye.Left).inverse.GetColumn(3));
                right = plane.InverseTransformPoint(cam.GetStereoViewMatrix(Camera.StereoscopicEye.Right).inverse.GetColumn(3));
            }
            else
            {
                Vector3 halfBaseline = cam.transform.right * .032f;
                left = plane.InverseTransformPoint(cam.transform.position - halfBaseline);
                right = plane.InverseTransformPoint(cam.transform.position + halfBaseline);
            }
        }

        static Rect EmptyBounds => UnityEngine.Rect.MinMaxRect(1e6f, 1e6f, -1e6f, -1e6f);
        static Rect FreePlane => UnityEngine.Rect.MinMaxRect(-1e6f, -1e6f, 1e6f, 1e6f);

        static void IncludeProjection(ref Rect bounds, Vector3 corner, Vector3 eye, float planeDepth = 0f)
        {
            float depth = corner.z - eye.z;
            if (Mathf.Abs(depth) < .001f || (planeDepth - eye.z) / depth <= 0f) return;
            Vector2 p = eye + (corner - eye) * ((planeDepth - eye.z) / depth);
            bounds = UnityEngine.Rect.MinMaxRect(Mathf.Min(bounds.xMin, p.x), Mathf.Min(bounds.yMin, p.y),
                Mathf.Max(bounds.xMax, p.x), Mathf.Max(bounds.yMax, p.y));
        }

        void IncludeRect(ref Rect bounds, RectTransform rect, Transform plane, Vector3 left, Vector3 right, float depth = 0f)
        {
            rect.GetWorldCorners(m_Corners);
            foreach (Vector3 world in m_Corners)
            {
                Vector3 corner = plane.InverseTransformPoint(world);
                IncludeProjection(ref bounds, corner, left, depth);
                IncludeProjection(ref bounds, corner, right, depth);
            }
        }

        Rect MarkerBounds(Transform plane, Vector3 left, Vector3 right, float depth = 0f)
        {
            Rect bounds = EmptyBounds;
            var point = m_LayoutPoint.marker;
            IncludeRect(ref bounds, point.initialLabel.rectTransform.parent as RectTransform, plane, left, right, depth);
            if (point.halo) IncludeRect(ref bounds, point.halo.rectTransform, plane, left, right, depth);
            if (m_LayoutPoint.eye) IncludeRect(ref bounds, m_LayoutPoint.eye.rectTransform, plane, left, right, depth);
            if (bounds.width < 0) bounds = new Rect(0, 0, 0, 0);
            return bounds;
        }

        Rect WindowBounds(Transform plane, Vector3 left, Vector3 right, float depth = 0f)
        {
            Rect bounds = EmptyBounds;
            foreach (var piece in m_WindowPieces)
                if (piece.gameObject.activeSelf) IncludeRect(ref bounds, piece, plane, left, right, depth);
            return bounds;
        }

        static Rect Inflate(Rect r, float margin) => UnityEngine.Rect.MinMaxRect(r.xMin - margin, r.yMin - margin,
            r.xMax + margin, r.yMax + margin);

        static Rect Outside(Rect region, Rect obstacle, int side)
        {
            float x0 = region.xMin, x1 = region.xMax, y0 = region.yMin, y1 = region.yMax;
            switch (side)
            {
                case 0: x0 = Mathf.Max(x0, obstacle.xMax); break;
                case 1: x1 = Mathf.Min(x1, obstacle.xMin); break;
                case 2: y0 = Mathf.Max(y0, obstacle.yMax); break;
                case 3: y1 = Mathf.Min(y1, obstacle.yMin); break;
            }
            return UnityEngine.Rect.MinMaxRect(x0, y0, x1, y1);
        }

        static Vector2 Fit(Rect region, Vector2 target, Vector2 size)
        {
            Vector2 half = size * .5f;
            return new Vector2(Mathf.Clamp(target.x, region.xMin + half.x, region.xMax - half.x),
                Mathf.Clamp(target.y, region.yMin + half.y, region.yMax - half.y));
        }

        static float RectGap(Rect a, Rect b)
        {
            float dx = Mathf.Max(0f, Mathf.Max(a.xMin - b.xMax, b.xMin - a.xMax));
            float dy = Mathf.Max(0f, Mathf.Max(a.yMin - b.yMax, b.yMin - a.yMax));
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        static Vector2 Direction(float degrees)
        {
            float radians = degrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
        }

        // Damped spring, sub-stepped so it stays stable at any frame rate.
        static void Follow(ref float value, ref float velocity, float target, float frequency, float damping, float dt)
        {
            float omega = 2f * Mathf.PI * frequency;
            int steps = Mathf.Max(1, Mathf.CeilToInt(dt * 240f));
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                velocity += (omega * omega * (target - value) - 2f * damping * omega * velocity) * h;
                value += velocity * h;
            }
        }

        void UpdateOrbitingInformation(float dt)
        {
            if (m_LayoutPoint == null || !m_LayoutPoint.marker || !m_WindowPlaced || !m_InfoMotion.Visible) return;
            Vector3 marker = m_LayoutPoint.marker.transform.position;
            // Offset along the window's normal, not the gaze: the shared plane's origin stays put while the head moves.
            Vector3 normal = m_ModelCanvas.forward;
            if (Vector3.Dot(normal, m_Session.eye.transform.position - marker) < 0f) normal = -normal;
            m_InfoCanvas.SetPositionAndRotation(marker + normal * .025f, m_ModelCanvas.rotation);
            Transform plane = m_Info.parent;
            GetEyes(plane, out var left, out var right);
            float gap = 24f + .018f / m_InfoScale;
            if (WindowBounds(plane, left, right).width < 0) return;
            dt = Mathf.Min(dt, .05f);

            Vector3 body = UpdateBody(plane, left, right, gap, dt);

            UpdatePointPlane(plane);
            Rect markerFootprint = PointOnItsPlane();
            Rect point = Inflate(markerFootprint, gap);
            PlaceInfoRect(m_Info, body, BodySize, Quaternion.identity);
            float previousSplit = m_Split;
            float split = UpdateSplit(plane, left, right, gap, body, dt);

            // Enclose the marker and the compact row, including a diagonal approach.
            float radius = ((point.size + CompactSize) * .5f).magnitude + OrbitClearance;
            float goal = ClosestOrbitAngle(point.center, radius);
            float blend = !m_OrbitHasPose || split <= .001f ? 1f : 1f - Mathf.Exp(-14f * dt);
            m_OrbitAngle = Mathf.DeltaAngle(0f, Mathf.LerpAngle(m_OrbitAngle, goal, blend));
            Vector2 rowOnPoint = point.center + Direction(m_OrbitAngle) * radius;

            // The two ends of the row's move, both in the info window's plane coordinates:
            // attached = in its slot under the body, flat in the info window's plane;
            // released = on its orbit, flat on the point's plane (tilted by m_PointTilt).
            var joined = new Vector3(body.x, body.y - (BodyHeight + FooterHeight) * .5f, body.z);
            Vector3 orbit = plane.InverseTransformPoint(FromPointPlane(rowOnPoint));

            // Between them: straight when the way is clear, otherwise swinging around the side of the info window
            // away from the model window, so the row never sweeps across it.
            if (!m_OrbitHasPose)
            {
                m_DetourForRelease = m_Released;
                m_DetourSide = 0;
            }
            else if (m_Released != m_DetourForRelease)
            {
                m_DetourForRelease = m_Released;
                if (m_Released && previousSplit < .02f)
                {
                    m_RightPeel = m_RightEdgeRelease;
                    m_PeelStartWorld = m_LastFooterWorld;
                }
                if (!m_Released)
                {
                    m_ReverseSplit = previousSplit;
                    if (previousSplit > .98f) m_RightPeel = false;
                }
                // A move reversed half-way keeps its path, so it simply runs back along it.
                if (previousSplit < .02f || previousSplit > .98f)
                    m_DetourSide = DetourSide(orbit, joined, body, plane.InverseTransformPoint(m_ModelCanvas.position).x);
            }
            Vector3 footer = split <= 0f ? joined : split >= 1f ? orbit
                : m_DetourSide == 0 ? Vector3.Lerp(joined, orbit, split)
                : DetourPath(orbit, joined, body, CompactSize, m_DetourSide, split);
            if (m_RightPeel && split > 0f && split < 1f)
            {
                // Peel off the last visible slot. A moving dock would otherwise
                // carry the row right before it could travel back towards the point.
                Vector3 start = plane.InverseTransformPoint(m_PeelStartWorld);
                if (!m_Released)
                    start = Vector3.Lerp(joined, start, Mathf.Clamp01(split / Mathf.Max(.001f, m_ReverseSplit)));
                footer = Vector3.Lerp(start, orbit, split);
                // Slide along the underside before rising, without an outward X detour.
                if (orbit.y > start.y)
                    footer.y = Mathf.Lerp(start.y, orbit.y, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.35f, 1f, split)));
            }
            float tilt = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((split - (1f - TiltShare)) / TiltShare));
            Quaternion footerTilt = Quaternion.Slerp(Quaternion.identity, m_PointTilt, tilt);
            float compact = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(split / CompactShare));
            Vector2 footerSize = new(Mathf.Lerp(InfoWidth, CompactFooterWidth, compact), FooterHeight);

            m_FooterVelocity = m_OrbitHasPose && dt > 0f ? ((Vector2)footer - m_FooterPosition) / dt : Vector2.zero;
            m_FooterPosition = footer;
            m_OrbitHasPose = true;

            PlaceInfoRect(m_InfoFooter, footer, footerSize, footerTilt);
            m_LastFooterWorld = plane.TransformPoint(footer);
            m_FooterHitbox.center = m_InfoFooter.rect.center;
            m_FooterHitbox.size = new Vector3(footerSize.x, footerSize.y, 5f);
            Vector2 along = ((Vector2)body - (Vector2)footer).normalized;
            float transverseSpeed = Vector2.Dot(m_FooterVelocity - (Vector2)m_BodyVelocity, new Vector2(-along.y, along.x));
            m_TetherBend.target = Mathf.Clamp(transverseSpeed * .014f, -18f, 18f) * split;
            m_Tether.SetSurface(body, BodySize, footer, footerTilt, footerSize, m_TetherBend.Step(dt),
                Inflate(markerFootprint, 8f), m_WorldToMarker);
        }

        // The point's plane: its normal is the point's own facing (it sits fixed on the surface, like a label on
        // the column). Within that plane the row's up follows the info window's up as closely as the plane allows:
        // it reads upright whenever the model window does, and the row is never turned within its plane relative
        // to the info window, which is what would fold the glass between them. Units match the info window's.
        void UpdatePointPlane(Transform plane)
        {
            var point = m_LayoutPoint.marker;
            Transform face = point.initialLabel.rectTransform.parent;
            if (!face) face = point.transform;
            Vector3 n = face.forward;
            Vector3 up = Vector3.ProjectOnPlane(plane.up, n);
            if (up.sqrMagnitude < 1e-4f) up = Vector3.ProjectOnPlane(Vector3.up, n);
            if (up.sqrMagnitude < 1e-4f) up = Vector3.ProjectOnPlane(face.up, n);
            Quaternion upright = Quaternion.LookRotation(n, up.normalized);
            m_PointNormal = n.normalized;
            m_PointRight = upright * Vector3.right;
            m_PointUp = upright * Vector3.up;
            float side = Vector3.Dot(m_Session.eye.transform.position - face.position, m_PointNormal) >= 0f ? 1f : -1f;
            m_PointOrigin = face.position + m_PointNormal * (side * PointLift);
            m_PointScale = Mathf.Max(plane.lossyScale.x, 1e-6f);
            // Layout lifts the row slightly. The visibility mask belongs on the marker itself.
            m_WorldToMarker = Matrix4x4.Scale(Vector3.one / m_PointScale) *
                Matrix4x4.TRS(face.position, upright, Vector3.one).inverse;
            m_PointTilt = Quaternion.Inverse(plane.rotation) * upright;
        }

        Vector2 ToPointPlane(Vector3 world)
        {
            Vector3 d = world - m_PointOrigin;
            return new Vector2(Vector3.Dot(d, m_PointRight), Vector3.Dot(d, m_PointUp)) / m_PointScale;
        }

        Vector3 FromPointPlane(Vector2 p) => m_PointOrigin + (m_PointRight * p.x + m_PointUp * p.y) * m_PointScale;

        static void GrowToInclude(ref Rect bounds, Vector2 p) => bounds = UnityEngine.Rect.MinMaxRect(
            Mathf.Min(bounds.xMin, p.x), Mathf.Min(bounds.yMin, p.y), Mathf.Max(bounds.xMax, p.x), Mathf.Max(bounds.yMax, p.y));

        // The point's own pieces lie in its plane, so no projection is needed.
        Rect PointOnItsPlane()
        {
            Rect bounds = EmptyBounds;
            var point = m_LayoutPoint.marker;
            IncludeOwn(ref bounds, point.initialLabel.rectTransform.parent as RectTransform);
            if (point.halo) IncludeOwn(ref bounds, point.halo.rectTransform);
            if (m_LayoutPoint.eye) IncludeOwn(ref bounds, m_LayoutPoint.eye.rectTransform);
            if (bounds.width < 0f)
            {
                Vector2 c = ToPointPlane(point.transform.position);
                bounds = new Rect(c, Vector2.zero);
            }
            return bounds;
        }

        void IncludeOwn(ref Rect bounds, RectTransform rect)
        {
            if (!rect) return;
            rect.GetWorldCorners(m_Corners);
            foreach (Vector3 world in m_Corners) GrowToInclude(ref bounds, ToPointPlane(world));
        }

        // Does the straight move between orbit and slot cut through the info window? Then swing around it, on the
        // side facing away from the model window.
        static int DetourSide(Vector3 orbit, Vector3 joined, Vector3 body, float windowX)
        {
            var core = UnityEngine.Rect.MinMaxRect(body.x - InfoWidth * .5f + 40f, body.y - BodyHeight * .5f + 20f,
                body.x + InfoWidth * .5f - 40f, body.y + BodyHeight * .5f - 20f);
            for (int i = 1; i < 20; i++)
                if (core.Contains((Vector2)Vector3.Lerp(orbit, joined, i / 20f)))
                    return windowX < body.x ? 1 : -1;
            return 0;
        }

        // Quadratic curve from the orbit (split 1) to the slot (split 0) whose middle clears the info window's side.
        static Vector3 DetourPath(Vector3 orbit, Vector3 joined, Vector3 body, Vector2 size, int side, float split)
        {
            float clearX = body.x + side * (InfoWidth * .5f + size.x * .5f + 24f);
            Vector3 mid = (orbit + joined) * .5f;
            Vector3 control = mid;
            if ((clearX - mid.x) * side > 0f) control.x = mid.x + 2f * (clearX - mid.x);
            float u = 1f - split;
            return (1f - u) * (1f - u) * orbit + 2f * (1f - u) * u * control + u * u * joined;
        }

        // Where the info window wants to be: right of the model card, centred on its right edge, in its plane.
        // Also returns the bottom and top of the model card's right edge, which bound how far the info window may slide.
        Vector3 DockPose(Transform plane, out float edgeBottom, out float edgeTop)
        {
            m_VersionCard.GetWorldCorners(m_Corners);
            Vector3 bottomRight = plane.InverseTransformPoint(m_Corners[3]);
            Vector3 topRight = plane.InverseTransformPoint(m_Corners[2]);
            edgeBottom = Mathf.Min(bottomRight.y, topRight.y);
            edgeTop = Mathf.Max(bottomRight.y, topRight.y);
            Vector3 dock = (bottomRight + topRight) * .5f;
            dock.x += InfoWidth * .5f + 32f;
            return dock;
        }

        // The info window's footprint: the body plus whatever part of the View Notes row is still attached below it.
        static Rect CardRect(Vector3 body, float footerPart) => UnityEngine.Rect.MinMaxRect(
            body.x - InfoWidth * .5f, body.y - BodyHeight * .5f - footerPart,
            body.x + InfoWidth * .5f, body.y + BodyHeight * .5f);

        Vector3 UpdateBody(Transform plane, Vector3 left, Vector3 right, float gap, float dt)
        {
            Vector3 dock = DockPose(plane, out float edgeBottom, out float edgeTop);
            if (!m_OrbitHasPose)
            {
                m_BodyPosition = dock;
                m_BodyVelocity = Vector3.zero;
                m_PreviousDock = dock;
                m_HoldY = dock.y;
            }
            float footerPart = FooterHeight * (1f - m_Split);
            Rect raw = MarkerBounds(plane, left, right, m_BodyPosition.z);
            bool hasPoint = raw.width > 0f || raw.height > 0f;
            Rect point = Inflate(raw, gap);
            float targetY;
            if (hasPoint)
                targetY = HoldOnPoint(BodyTargetY(dock.y, point, footerPart), point, footerPart, edgeBottom, edgeTop,
                    dock - m_PreviousDock);
            else
            {
                m_Crossing = false;
                m_HoldY = targetY = dock.y;
            }

            if (!m_OrbitHasPose)
            {
                m_BodyPosition.y = targetY;
                m_HoldY = targetY;
            }
            else if (dt > 0f)
            {
                // The rebound lasts until the window settles (or at most ~1.2 s while the model card keeps moving).
                m_RecoilTime += dt;
                if (m_Recoil && (m_Crossing || m_RecoilTime > 1.2f ||
                    (Mathf.Abs(m_BodyPosition.y - targetY) < 1.5f && Mathf.Abs(m_BodyVelocity.y) < 15f)))
                    m_Recoil = false;
                float frequency = m_Crossing ? CrossFrequency : m_Recoil ? RecoilFrequency : BodyFrequency;
                float damping = m_Crossing ? CrossDamping : m_Recoil ? RecoilDamping : BodyDamping;
                Follow(ref m_BodyPosition.x, ref m_BodyVelocity.x, dock.x, BodyFrequency, BodyDamping, dt);
                Follow(ref m_BodyPosition.y, ref m_BodyVelocity.y, targetY, frequency, damping, dt);
                Follow(ref m_BodyPosition.z, ref m_BodyVelocity.z, dock.z, BodyFrequency, BodyDamping, dt);
                // The model card can push the info window but never slide under it: it may trail behind when the
                // model card moves away, and is carried along when the model card moves into it.
                if (m_BodyPosition.x < dock.x)
                {
                    m_BodyPosition.x = dock.x;
                    m_BodyVelocity.x = Mathf.Max(m_BodyVelocity.x, (dock.x - m_PreviousDock.x) / dt);
                }
                if (hasPoint) RestOnPoint(point, footerPart);
            }
            m_PreviousDock = dock;
            m_BodyClear = !hasPoint || !CardRect(m_BodyPosition, footerPart).Overlaps(point);
            return m_BodyPosition;
        }

        // Follow the model card up and down, but stay on the current side of the point. Held back by the
        // point, the window slides relative to the model card; once it has slid too far it hops across the
        // point and lines up again on the other side.
        float BodyTargetY(float aligned, Rect point, float footerPart)
        {
            float halfWidth = InfoWidth * .5f;
            float x = m_BodyPosition.x;
            bool beside = x + halfWidth + BesideMargin > point.xMin && x - halfWidth - BesideMargin < point.xMax;
            float cardCenter = m_BodyPosition.y + (BodyHeight * .5f - (BodyHeight * .5f + footerPart)) * .5f;
            if (!beside)
            {
                m_Crossing = false;
                m_BodySide = cardCenter >= point.center.y ? 1 : -1;
                return aligned;
            }
            if (m_BodySide == 0) m_BodySide = cardCenter >= point.center.y ? 1 : -1;
            float above = point.yMax + BodyHeight * .5f + footerPart; // lowest body centre with the card above the point
            float below = point.yMin - BodyHeight * .5f;              // highest body centre with the card below the point
            float stay = m_BodySide > 0 ? Mathf.Max(aligned, above) : Mathf.Min(aligned, below);
            float other = m_BodySide > 0 ? Mathf.Min(aligned, below) : Mathf.Max(aligned, above);
            float limit = Mathf.Max(BodyHeight * .75f, (above - below) * .5f + CrossMargin);
            if (Mathf.Abs(stay - aligned) > limit && Mathf.Abs(other - aligned) < Mathf.Abs(stay - aligned))
            {
                m_BodySide = -m_BodySide;
                m_Crossing = true;
                return other;
            }
            return stay;
        }

        // While the window sits beside the point it rests against it instead of sinking in; spring overshoot
        // turns into a small rebound. During a hop the point is deliberately passed through.
        void RestOnPoint(Rect point, float footerPart)
        {
            float above = point.yMax + BodyHeight * .5f + footerPart;
            float below = point.yMin - BodyHeight * .5f;
            if (m_Crossing)
            {
                if ((m_BodySide > 0 && m_BodyPosition.y >= above) || (m_BodySide < 0 && m_BodyPosition.y <= below))
                    m_Crossing = false;
                return;
            }
            float halfWidth = InfoWidth * .5f;
            bool overlapsX = m_BodyPosition.x + halfWidth > point.xMin && m_BodyPosition.x - halfWidth < point.xMax;
            if (!overlapsX || !m_BodyClear) return;
            if (m_BodySide > 0 && m_BodyPosition.y < above)
            {
                m_BodyPosition.y = above;
                if (m_BodyVelocity.y < 0f) m_BodyVelocity.y *= -.18f;
            }
            else if (m_BodySide < 0 && m_BodyPosition.y > below)
            {
                m_BodyPosition.y = below;
                if (m_BodyVelocity.y > 0f) m_BodyVelocity.y *= -.18f;
            }
        }

        // The attached info window is held by the point through the View Notes row. It follows the model card
        // freely towards the point, but when the model card pulls away it stays where the point holds it and
        // slides along the model card's edge instead (lower when the model card goes up, and vice versa). Once
        // it has slid so far that only the corners still touch, it can't hold on any more: it lets go, snaps
        // back to centre with a rebound, and the View Notes row stays behind on its orbit.
        float HoldOnPoint(float target, Rect point, float footerPart, float edgeBottom, float edgeTop, Vector3 dockMotion)
        {
            float half = BodyHeight * .5f;
            float lo = edgeBottom - half + SlideKeep;           // info card's top edge at the model card's bottom
            float hi = edgeTop + half + footerPart - SlideKeep; // info card's bottom edge at the model card's top
            if (hi < lo) hi = lo = (hi + lo) * .5f;

            // Free to follow: already let go, hopping across the point, or moving towards (not away from) the point.
            if (m_Released || m_Split > .02f || m_Crossing ||
                PointGap(target, point, footerPart) <= PointGap(m_HoldY, point, footerPart))
            {
                m_HoldY = target;
                return target;
            }

            // Held: stay where the point grips the window, giving only a little to the model card's pull.
            float shown = m_HoldY + (target - m_HoldY) * HoldGive;
            float held = Mathf.Clamp(shown, lo, hi);
            if (Mathf.Abs(held - shown) > .5f)
            {
                // The model card has moved past the corner-to-corner limit: let go.
                // Depth motion can move the projected obstacle vertically. Only a
                // vertical drag should turn this slide limit into a vertical release.
                if (Mathf.Abs(dockMotion.y) > Mathf.Max(.001f, .2f * Mathf.Abs(dockMotion.z)))
                    ReleaseRow(Vector3.up * Mathf.Sign(target - m_HoldY), m_BodyPosition);
                m_HoldY = target;
                return target;
            }
            return held;
        }

        // Vertical gap between the attached card (body + attached row) and the point; 0 when level with it.
        static float PointGap(float bodyY, Rect point, float footerPart)
        {
            float top = bodyY + BodyHeight * .5f, bottom = bodyY - BodyHeight * .5f - footerPart;
            return Mathf.Max(0f, Mathf.Max(bottom - point.yMax, point.yMin - top));
        }

        void ReleaseRow(Vector3 direction, Vector3 body, bool rightEdge = false)
        {
            m_RightEdgeRelease = rightEdge;
            m_PullAxis = direction.normalized;
            m_FurthestPull = Vector3.Dot(body, m_PullAxis);
            m_LeftCaptureRange = m_Returning = m_DepthReleased = false;
            m_ApproachTravel = 0f;
            m_Released = true;
            m_Recoil = true;
            m_RecoilTime = 0f;
        }

        // Measure the displayed footer, including its tilt, depth and changing width.
        // Sampling its surface also captures a corner approaching the middle of a body edge.
        float FooterGap(Transform plane, Vector3 body)
        {
            m_InfoFooter.GetWorldCorners(m_Corners);
            Vector3 origin = plane.InverseTransformPoint(m_Corners[0]) - body;
            Vector3 right = plane.InverseTransformVector(m_Corners[3] - m_Corners[0]);
            Vector3 up = plane.InverseTransformVector(m_Corners[1] - m_Corners[0]);
            int columns = Mathf.Max(1, Mathf.CeilToInt(right.magnitude / 24f));
            int rows = Mathf.Max(1, Mathf.CeilToInt(up.magnitude / 24f));
            float best = float.PositiveInfinity;
            for (int y = 0; y <= rows; y++)
            {
                Vector3 start = origin + up * (y / (float)rows);
                for (int x = 0; x <= columns; x++)
                {
                    Vector3 p = start + right * (x / (float)columns);
                    float dx = Mathf.Max(0f, Mathf.Abs(p.x) - InfoWidth * .5f);
                    float dy = Mathf.Max(0f, Mathf.Abs(p.y) - BodyHeight * .5f);
                    best = Mathf.Min(best, dx * dx + dy * dy + p.z * p.z);
                }
            }
            return Mathf.Sqrt(best);
        }

        bool ProjectOutline(RectTransform card, Camera.MonoOrStereoscopicEye eye, Vector2[] outline)
        {
            card.GetWorldCorners(m_Corners);
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = m_Session.eye.WorldToViewportPoint(m_Corners[i], eye);
                if (p.z <= 0f) return false;
                outline[i] = p;
            }
            return true;
        }

        // Zero for intersecting convex outlines, including an edge crossing with no corner inside.
        static float SeparatingGap(Vector2[] a, Vector2[] b)
        {
            float gap = 0f;
            for (int i = 0; i < 4; i++)
            {
                Vector2 edge = a[(i + 1) % 4] - a[i];
                Vector2 axis = new Vector2(-edge.y, edge.x).normalized;
                float minA = Vector2.Dot(a[0], axis), maxA = minA;
                float minB = Vector2.Dot(b[0], axis), maxB = minB;
                for (int j = 1; j < 4; j++)
                {
                    float pa = Vector2.Dot(a[j], axis), pb = Vector2.Dot(b[j], axis);
                    minA = Mathf.Min(minA, pa);
                    maxA = Mathf.Max(maxA, pa);
                    minB = Mathf.Min(minB, pb);
                    maxB = Mathf.Max(maxB, pb);
                }
                gap = Mathf.Max(gap, Mathf.Max(minB - maxA, minA - maxB));
            }
            return gap;
        }

        float VisualFooterGap(Camera.MonoOrStereoscopicEye eye)
        {
            if (!ProjectOutline(m_Info, eye, m_BodyOutline) || !ProjectOutline(m_InfoFooter, eye, m_RowOutline))
                return float.PositiveInfinity;
            return Mathf.Max(SeparatingGap(m_BodyOutline, m_RowOutline), SeparatingGap(m_RowOutline, m_BodyOutline));
        }

        float UpdateSplit(Transform plane, Vector3 left, Vector3 right, float gap, Vector3 body, float dt)
        {
            bool opening = m_SeparationAllowance < 0f;
            if (opening) m_DepthBaseline = body.z;
            // Use one reference plane for lateral release. Changing only depth must
            // not move the marker's projected edge underneath a stationary card.
            Rect raw = MarkerBounds(plane, left, right, m_DepthBaseline);
            bool hasPoint = raw.width > 0f || raw.height > 0f;
            float planar = hasPoint ? RectGap(CardRect(body, FooterHeight), Inflate(raw, gap)) : 0f;
            if (opening) m_SeparationAllowance = Mathf.Clamp(planar - 60f, 0f, .5f / m_InfoScale);
            float reach = Mathf.Max(0f, planar - m_SeparationAllowance);
            float depthDelta = body.z - m_DepthBaseline;
            float depthMetres = Mathf.Abs(depthDelta) * plane.TransformVector(Vector3.forward).magnitude;

            // Signed clearance of the trailing edge of the info card as it leaves
            // to the right. The model picker and the opening layout allowance do not enter it.
            float rightGap = body.x - InfoWidth * .5f - raw.xMax;
            if (!m_Released)
            {
                if (hasPoint && m_Split <= .02f)
                {
                    if (rightGap > m_RightEdgeLimit)
                        ReleaseRow(Vector3.right, body, true);
                    else if (depthMetres > DepthReleaseMetres)
                    {
                        ReleaseRow(Vector3.forward * Mathf.Sign(depthDelta), body);
                        m_DepthReleased = true;
                    }
                    else if (reach > m_ReleaseLimit)
                    {
                        Vector3 motion = body - m_PreviousBody;
                        Vector3 outward = new Vector3(body.x - raw.center.x, body.y - raw.center.y, body.z - m_DepthBaseline);
                        ReleaseRow(motion.sqrMagnitude > .001f ? motion : outward, body);
                    }
                    m_RightEdgeLimit = Mathf.Min(m_RightEdgeLimit, Mathf.Max(0f, rightGap) + RightEdgeSlack);
                }
                else if (m_Split > .02f)
                {
                    m_ReleaseLimit = Mathf.Max(m_ReleaseLimit, reach + MergeTouch);
                    if (hasPoint) m_RightEdgeLimit = Mathf.Max(0f, rightGap) + RightEdgeSlack;
                }
                // A side capture can happen beyond the original release radius. Keep
                // a little slack there, then restore the usual radius as the body returns.
                m_ReleaseLimit = Mathf.Max(ReleaseReach, Mathf.Min(m_ReleaseLimit, reach + MergeTouch));
            }
            else if (m_OrbitHasPose)
            {
                float distance = FooterGap(plane, body);
                float visualGap = m_Session.eye.stereoEnabled
                    ? Mathf.Min(VisualFooterGap(Camera.MonoOrStereoscopicEye.Left),
                                VisualFooterGap(Camera.MonoOrStereoscopicEye.Right))
                    : VisualFooterGap(Camera.MonoOrStereoscopicEye.Mono);
                bool nearPoint = hasPoint && reach <= MergeReach && depthMetres <= DepthReturnMetres;
                float pull = Vector3.Dot(body, m_PullAxis);
                m_FurthestPull = Mathf.Max(m_FurthestPull, pull);
                if (m_FurthestPull - pull >= ReturnTravel) m_Returning = true;

                // During peeling, the moving footer still overlaps its old slot.
                // That overlap (or its orbit moving back towards a stationary
                // body) is not a new approach. Arm on a real reversal, or when
                // the body approaches the settled row after clearing capture.
                if (m_Split > .95f && visualGap > VisualCaptureGap && distance > MergeTouch && !nearPoint)
                    m_LeftCaptureRange = true;
                if (m_LeftCaptureRange)
                {
                    Vector3 row = plane.InverseTransformPoint(m_InfoFooter.TransformPoint(m_InfoFooter.rect.center));
                    float advance = Vector3.Dot(body - m_PreviousBody, (row - body).normalized);
                    m_ApproachTravel = Mathf.Max(0f, m_ApproachTravel + advance);
                    if (m_ApproachTravel >= ReturnTravel)
                        m_Returning = true;
                }
                if (m_Returning && (!m_DepthReleased || depthMetres <= DepthReturnMetres || distance <= MergeTouch) &&
                    m_RecoilTime >= MinReleasedTime &&
                    (visualGap <= VisualCaptureGap || distance <= MergeTouch || nearPoint))
                {
                    m_ReleaseLimit = Mathf.Max(ReleaseReach, reach + MergeTouch);
                    m_RightEdgeLimit = hasPoint ? Mathf.Max(0f, rightGap) + RightEdgeSlack : float.PositiveInfinity;
                    m_DepthBaseline = body.z;
                    m_Released = m_Recoil = false;
                    // Attached from where the window is now: it is not held anywhere it hasn't been yet.
                    m_HoldY = m_BodyPosition.y;
                }
            }
            m_PreviousBody = body;
            m_Separation.target = m_Released ? 1f : 0f;
            m_Split = Mathf.Clamp01(m_Separation.Step(dt));
            return m_Split;
        }

        // Closest point on a circle to the filled card footprint in the marker plane.
        float ClosestOrbitAngle(Vector2 center, float radius)
        {
            m_Info.GetWorldCorners(m_Corners);
            for (int i = 0; i < 4; i++) m_OrbitCard[i] = ToPointPlane(m_Corners[i]) - center;

            Vector2 current = Direction(m_OrbitAngle) * radius;
            Vector2 nearest = m_OrbitCard[0], farthest = nearest;
            float currentGap = float.PositiveInfinity, contactArc = float.PositiveInfinity;
            bool left = false, right = false;
            for (int i = 0; i < 4; i++)
            {
                Vector2 a = m_OrbitCard[i], edge = m_OrbitCard[(i + 1) % 4] - a;
                if (a.sqrMagnitude > farthest.sqrMagnitude) farthest = a;
                float length2 = edge.sqrMagnitude;
                if (length2 < .0001f) continue;
                float foot = -Vector2.Dot(a, edge) / length2;
                Vector2 closest = a + Mathf.Clamp01(foot) * edge;
                if (closest.sqrMagnitude < nearest.sqrMagnitude) nearest = closest;

                Vector2 d = current - a;
                float cross = edge.x * d.y - edge.y * d.x;
                left |= cross > 0f;
                right |= cross < 0f;
                currentGap = Mathf.Min(currentGap, (d - edge * Mathf.Clamp01(Vector2.Dot(d, edge) / length2)).magnitude);

                // If the card cuts the circle, every point on the covered arc is
                // equally close. From outside that arc take its nearest endpoint.
                float chord2 = radius * radius - (a + foot * edge).sqrMagnitude;
                if (chord2 < 0f) continue;
                float span = Mathf.Sqrt(chord2 / length2);
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    float t = foot + sign * span;
                    if (t < 0f || t > 1f) continue;
                    Vector2 hit = a + t * edge;
                    float arc = Mathf.DeltaAngle(m_OrbitAngle, Mathf.Atan2(hit.y, hit.x) * Mathf.Rad2Deg);
                    if (Mathf.Abs(arc) < Mathf.Abs(contactArc)) contactArc = arc;
                }
            }
            if (left != right || currentGap <= .5f) return m_OrbitAngle;
            if (!float.IsInfinity(contactArc)) return m_OrbitAngle + contactArc;

            // Entirely outside: project the nearest edge point radially. Entirely
            // inside: the outermost corner has the smallest distance to the circle.
            Vector2 target = farthest.sqrMagnitude < radius * radius ? farthest : nearest;
            float bestGap = Mathf.Abs(target.magnitude - radius);
            if (currentGap <= bestGap + .5f || target.sqrMagnitude < .0001f) return m_OrbitAngle;
            return Mathf.Atan2(target.y, target.x) * Mathf.Rad2Deg;
        }

        void UpdateNotesClearance()
        {
            if (m_LayoutPoint == null || !m_LayoutPoint.marker || !m_NotesMotion.Visible) return;
            GetEyes(m_PanelRoot, out var left, out var right);
            Rect point = MarkerBounds(m_PanelRoot, left, right);
            var status = m_Voice.ProcessingCard(m_LayoutPoint.marker);
            if (status) IncludeRect(ref point, status, m_PanelRoot, left, right);
            point = Inflate(point, 15f);
            Rect window = WindowBounds(m_PanelRoot, left, right);
            Rect bounds = EmptyBounds;
            IncludeRect(ref bounds, m_Notes, m_PanelRoot, left, right);
            if (bounds.width <= 0 || (!bounds.Overlaps(point) && !bounds.Overlaps(window))) return;
            float best = float.PositiveInfinity;
            Vector2 move = default;
            for (int i = 0; i < 16; i++)
            {
                Rect option = Outside(FreePlane, point, i / 4);
                if (window.width >= 0) option = Outside(option, Inflate(window, 12f), i % 4);
                if (option.width < bounds.width || option.height < bounds.height) continue;
                Vector2 delta = Fit(option, bounds.center, bounds.size) - bounds.center;
                if (delta.sqrMagnitude >= best) continue;
                best = delta.sqrMagnitude;
                move = delta;
            }
            m_Notes.localPosition += (Vector3)(move * (1f - Mathf.Exp(-18f * Time.unscaledDeltaTime)));
        }

        // The rects pivot at their top-left corner; tilt turns the rect about its centre.
        static void PlaceInfoRect(RectTransform rect, Vector3 center, Vector2 size, Quaternion tilt)
        {
            rect.sizeDelta = size;
            rect.localRotation = tilt;
            rect.localPosition = center + tilt * new Vector3(-size.x * .5f, size.y * .5f, 0f);
        }
    }
}
