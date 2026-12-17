using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    // The faces and the neck share one glass contour in layout coordinates.
    // Once detached, each face stays on its card plane and only the strip between them bends in 3D.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class RestorationTetherGraphic : MaskableGraphic
    {
        static readonly int BodyId = Shader.PropertyToID("_Body");
        static readonly int FooterId = Shader.PropertyToID("_Footer");
        static readonly int EndsId = Shader.PropertyToID("_Ends");
        static readonly int PullId = Shader.PropertyToID("_Pull");
        static readonly int PointId = Shader.PropertyToID("_Point");
        static readonly int WorldToMarkerId = Shader.PropertyToID("_WorldToMarker");
        // Leaves room for the neck's sideways bend so it is never cut off by the mesh edge.
        const float Padding = 28f;
        // Finer than before: the neck now bends through a rotation as well as through depth.
        const int Grid = 36;
        Material m_Glass;

        internal void Initialize()
        {
            m_Glass = new Material(Resources.Load<Shader>("OnSiteRestoration/ElasticGlass"));
            material = m_Glass;
            raycastTarget = false;
            maskable = false;
        }

        // footerTilt: the footer's rotation relative to this graphic's plane (identity = flat in the body's plane).
        // The footer's place in the flat layout is its centre seen straight on in this plane.
        internal void SetSurface(Vector3 bodyCenter, Vector2 bodySize, Vector3 footerCenter, Quaternion footerTilt,
            Vector2 footerSize, float bend, Rect point, Matrix4x4 worldToMarker)
        {
            m_Glass.SetVector(PointId, new Vector4(point.center.x, point.center.y, point.width * .5f, point.height * .5f));
            m_Glass.SetMatrix(WorldToMarkerId, worldToMarker);
            Vector2 body = bodyCenter;
            Vector2 footer = footerCenter;
            float depth = bodyCenter.z - footerCenter.z;
            Vector2 halfBody = bodySize * .5f;
            Vector2 halfFooter = footerSize * .5f;
            Vector2 direction = (body - footer).normalized;
            Vector2 a = InnerEdge(footer, halfFooter, direction);
            Vector2 b = InnerEdge(body, halfBody, -direction);
            float span = Mathf.Max(0f, Vector2.Dot(b - a, direction));
            float length = new Vector2(span, depth).magnitude;
            m_Glass.SetVector(BodyId, new Vector4(body.x, body.y, halfBody.x, halfBody.y));
            m_Glass.SetVector(FooterId, new Vector4(footer.x, footer.y, halfFooter.x, halfFooter.y));
            m_Glass.SetVector(EndsId, new Vector4(a.x, a.y, b.x, b.y));
            float seam = Mathf.Abs(body.x - footer.x) + Mathf.Abs(body.y - halfBody.y - footer.y - halfFooter.y)
                + Mathf.Abs(halfBody.x - halfFooter.x) + Mathf.Abs(depth);
            float joined = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(seam / 65f));
            m_Glass.SetVector(PullId, new Vector4(bend, Mathf.Lerp(24f, 7f, length / (length + 180f)), joined, 0f));

            Vector2 padding = Vector2.one * Padding;
            Vector2 lo = Vector2.Min(body - halfBody, footer - halfFooter) - padding;
            Vector2 hi = Vector2.Max(body + halfBody, footer + halfFooter) + padding;
            rectTransform.localPosition = new Vector3(lo.x, hi.y, 0);
            rectTransform.sizeDelta = hi - lo;
            var bodyRect = new Rect(body - halfBody, bodySize);
            var footerRect = new Rect(footer - halfFooter, footerSize);
            if (m_BodyRect == bodyRect && m_FooterRect == footerRect && m_BodyDepth == bodyCenter.z &&
                m_FooterDepth == footerCenter.z && m_FooterTilt == footerTilt &&
                m_NeckStart == a && m_NeckEnd == b && m_Bend == bend && m_Joined == joined) return;
            m_BodyRect = bodyRect;
            m_FooterRect = footerRect;
            m_BodyDepth = bodyCenter.z;
            m_FooterDepth = footerCenter.z;
            m_FooterTilt = footerTilt;
            m_NeckStart = a;
            m_NeckEnd = b;
            m_Bend = bend;
            m_Joined = joined;
            SetVerticesDirty();
        }

        Rect m_BodyRect, m_FooterRect;
        float m_BodyDepth, m_FooterDepth;
        Quaternion m_FooterTilt = Quaternion.identity;
        Vector2 m_NeckStart, m_NeckEnd;
        float m_Bend, m_Joined;
        int m_HullCount;
        readonly Vector2[] m_Corners = new Vector2[8];
        readonly Vector2[] m_Hull = new Vector2[16];

        static Vector2 InnerEdge(Vector2 center, Vector2 half, Vector2 direction)
        {
            // Roots sit inside the straight/rounded boundary, including diagonal pulls.
            half -= Vector2.one * 24f;
            float t = Mathf.Min(half.x / Mathf.Max(.0001f, Mathf.Abs(direction.x)),
                half.y / Mathf.Max(.0001f, Mathf.Abs(direction.y)));
            return center + direction * t;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (m_Joined <= 0f)
            {
                BuildDetachedSurface(vh);
                return;
            }
            BuildHull();
            bool flat = Mathf.Abs(m_BodyDepth - m_FooterDepth) < .01f &&
                Quaternion.Angle(Quaternion.identity, m_FooterTilt) < .01f;
            if (flat)
            {
                for (int i = 0; i < m_HullCount; i++)
                {
                    AddVertex(vh, m_Hull[i], new Vector3(m_Hull[i].x, m_Hull[i].y, m_FooterDepth));
                    if (i > 1) vh.AddTriangle(0, i, i - 1);
                }
                return;
            }
            BuildSurface(vh);
        }

        // Trace the silhouette on each card in its own plane. Each column of the
        // ribbon begins and ends on that silhouette, even when the XY bounds overlap.
        static Vector2 RoundedEdge(Rect rect, Vector2 outward, Vector2 offset)
        {
            Vector2 half = rect.size * .5f;
            float radius = Mathf.Min(32f, Mathf.Min(half.x, half.y));
            float lo = 0f, hi = rect.size.magnitude;
            for (int i = 0; i < 16; i++)
            {
                float t = (lo + hi) * .5f;
                Vector2 p = offset + outward * t;
                Vector2 q = new Vector2(Mathf.Abs(p.x), Mathf.Abs(p.y)) - half + Vector2.one * radius;
                float d = Vector2.Max(q, Vector2.zero).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
                if (d <= 0f) lo = t;
                else hi = t;
            }
            return rect.center + offset + outward * lo;
        }

        void BuildDetachedSurface(VertexHelper vh)
        {
            Vector2 delta = m_BodyRect.center - m_FooterRect.center;
            Vector2 along = delta.sqrMagnitude > .0001f ? delta.normalized : Vector2.up;
            Vector2 across = new Vector2(-along.y, along.x);
            // The footer is tilted. Pick its facing edge using the actual 3D
            // displacement expressed in footer coordinates, including signed depth.
            Vector3 displacement = new Vector3(delta.x, delta.y, m_BodyDepth - m_FooterDepth);
            Vector2 footerDirection = Quaternion.Inverse(m_FooterTilt) * displacement;
            Vector2 footerAlong = footerDirection.sqrMagnitude > .0001f ? footerDirection.normalized : along;
            Vector2 footerAcross = new Vector2(-footerAlong.y, footerAlong.x);
            Vector3 startAcross = m_FooterTilt * (Vector3)footerAcross;
            if (Vector3.Dot(startAcross, across) < 0f)
            {
                footerAcross = -footerAcross;
                startAcross = -startAcross;
            }
            // Each mouth can spread along its own card. A horizontal pull on the
            // short footer still respects its height; a vertical pull can open wider.
            float footerRoot = MouthRadius(m_FooterRect, footerAcross);
            float bodyRoot = MouthRadius(m_BodyRect, across);
            float span = Mathf.Max(0f, Vector2.Dot(m_NeckEnd - m_NeckStart, along));
            float length = new Vector2(span, m_BodyDepth - m_FooterDepth).magnitude;
            float waist = Mathf.Min(Mathf.Min(footerRoot, bodyRoot), Mathf.Lerp(24f, 7f, length / (length + 180f)));
            const int rows = 36;
            const int columns = MouthSegments;
            for (int j = 0; j <= columns; j++)
            {
                float side = 2f * j / columns - 1f;
                m_FooterMouth[j] = RoundedEdge(m_FooterRect, footerAlong, footerAcross * (side * footerRoot));
                m_BodyMouth[j] = RoundedEdge(m_BodyRect, -along, across * (side * bodyRoot));
            }
            for (int j = 0; j <= columns; j++)
            {
                float side = 2f * j / columns - 1f;
                for (int i = 0; i <= rows; i++)
                {
                    float t = i / (float)rows;
                    // At each mouth the first motion is along the card's edge.
                    // Depth and forward travel ease in after the shoulder turns.
                    float travel = Mathf.SmoothStep(0f, 1f, t);
                    float shoulder = Mathf.Pow(Mathf.Abs(2f * t - 1f), 3f);
                    float width = Mathf.Lerp(waist, Mathf.Lerp(footerRoot, bodyRoot, travel), shoulder);
                    float startWidth = Mathf.Lerp(waist, footerRoot, shoulder);
                    float endWidth = Mathf.Lerp(waist, bodyRoot, shoulder);
                    Vector2 a = SampleMouth(m_FooterMouth, side * startWidth / footerRoot);
                    Vector2 b = SampleMouth(m_BodyMouth, side * endWidth / bodyRoot);
                    float bow = 4f * travel * (1f - travel) * m_Bend * Mathf.Clamp01(length / 160f);
                    Vector2 uv = Vector2.Lerp(a, b, travel) + across * bow;
                    Vector3 transverse = Vector3.Slerp(startAcross, across, travel);
                    Vector3 position = Vector3.Lerp(MapFace(a, true), MapFace(b, false), travel) + transverse * bow;
                    int index = vh.currentVertCount;
                    AddVertex(vh, uv, position, 3f, side, width);
                    if (i == 0 || j == 0) continue;
                    int previous = index - rows - 1;
                    vh.AddTriangle(previous - 1, previous, index);
                    vh.AddTriangle(previous - 1, index, index - 1);
                }
            }
            AddFace(vh, m_FooterRect, true, footerAlong, footerAcross, footerRoot);
            AddFace(vh, m_BodyRect, false, -along, across, bodyRoot);
        }

        const int MouthSegments = 16;
        readonly Vector2[] m_FooterMouth = new Vector2[MouthSegments + 1];
        readonly Vector2[] m_BodyMouth = new Vector2[MouthSegments + 1];

        static float MouthRadius(Rect rect, Vector2 across) => Mathf.Min(74f,
            .44f * Mathf.Min(rect.width / Mathf.Max(.001f, Mathf.Abs(across.x)),
                             rect.height / Mathf.Max(.001f, Mathf.Abs(across.y))));

        static Vector2 SampleMouth(Vector2[] samples, float side)
        {
            float column = Mathf.Clamp01((side + 1f) * .5f) * MouthSegments;
            int left = Mathf.Min((int)column, MouthSegments - 1);
            return Vector2.Lerp(samples[left], samples[left + 1], column - left);
        }

        void AddFace(VertexHelper vh, Rect rect, bool footer, Vector2 outward, Vector2 across, float root)
        {
            Vector2 lo = rect.min - Vector2.one * 3f, hi = rect.max + Vector2.one * 3f;
            float face = footer ? 1f : 2f;
            Vector2 upperLeft = new Vector2(lo.x, hi.y), lowerRight = new Vector2(hi.x, lo.y);
            int index = vh.currentVertCount;
            AddCorner(lo);
            AddCorner(upperLeft);
            AddCorner(hi);
            AddCorner(lowerRight);
            vh.AddTriangle(index, index + 1, index + 2);
            vh.AddTriangle(index, index + 2, index + 3);

            void AddCorner(Vector2 p)
            {
                Vector2 local = p - rect.center;
                AddVertex(vh, p, MapFace(p, footer), face, Vector2.Dot(local, across) / root,
                    Vector2.Dot(local, outward));
            }
        }

        Vector3 MapFace(Vector2 uv, bool footer) => footer
            ? (Vector3)m_FooterRect.center + Vector3.forward * m_FooterDepth +
                m_FooterTilt * (Vector3)(uv - m_FooterRect.center)
            : new Vector3(uv.x, uv.y, m_BodyDepth);

        // Limit fragment work to the convex hull of both padded cards, especially during long diagonal pulls.
        void BuildHull()
        {
            Corners(Pad(m_BodyRect), 0);
            Corners(Pad(m_FooterRect), 4);
            for (int i = 1; i < m_Corners.Length; i++)
            {
                Vector2 p = m_Corners[i];
                int j = i;
                while (j > 0 && (m_Corners[j - 1].x > p.x ||
                       (m_Corners[j - 1].x == p.x && m_Corners[j - 1].y > p.y)))
                {
                    m_Corners[j] = m_Corners[j - 1];
                    j--;
                }
                m_Corners[j] = p;
            }
            int n = 0;
            for (int i = 0; i < 8; i++) AppendHull(m_Corners[i], 0, ref n);
            int lower = n - 1;
            for (int i = 6; i >= 0; i--) AppendHull(m_Corners[i], lower, ref n);
            m_HullCount = n - 1;
        }

        // Do not submit the empty sheet beside a detached neck. Viewed at a grazing angle,
        // its tilted triangles can project over the actual glass and make edge filtering unstable.
        void BuildSurface(VertexHelper vh)
        {
            Rect area = Pad(UnionRect(m_BodyRect, m_FooterRect));
            Vector2 cell = area.size / Grid;
            for (int y = 0; y <= Grid; y++)
                for (int x = 0; x <= Grid; x++)
                {
                    Vector2 p = area.min + new Vector2(x * cell.x, y * cell.y);
                    AddVertex(vh, p, Place(p));
                }
            const int row = Grid + 1;
            for (int y = 0; y < Grid; y++)
                for (int x = 0; x < Grid; x++)
                {
                    int i = y * row + x;
                    vh.AddTriangle(i, i + row, i + 1);
                    vh.AddTriangle(i + 1, i + row, i + row + 1);
                }
        }

        // Exactly flat on the body, exactly on the footer's own (possibly tilted) plane on the footer, and an eased
        // blend between the two placements whose steepness scales with the real distance between the cards.
        // The footer's tilted plane is NOT extended past the footer's edge: beyond it the surface leaves the edge
        // and flattens out within Padding. Extending the tilted plane across the whole neck (as before) swung the
        // glass beside and above/below the footer far out in depth, towards the viewer on one side of the footer
        // and away on the other, which showed as a large, sometimes kinked sheet when the info window was level
        // with the footer on that side.
        Vector3 Place(Vector2 p)
        {
            var onBody = new Vector3(p.x, p.y, m_BodyDepth);
            Rect f = m_FooterRect;
            var edge = new Vector2(Mathf.Clamp(p.x, f.xMin, f.xMax), Mathf.Clamp(p.y, f.yMin, f.yMax));
            Vector2 beyond = p - edge, fromCenter = edge - f.center;
            float flatten = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(beyond.magnitude / Padding));
            Vector3 onFooter = new Vector3(f.center.x, f.center.y, m_FooterDepth) +
                m_FooterTilt * new Vector3(fromCenter.x, fromCenter.y, 0f) +
                Quaternion.Slerp(m_FooterTilt, Quaternion.identity, flatten) * new Vector3(beyond.x, beyond.y, 0f);
            return Vector3.Lerp(onFooter, onBody, BodyWeight(p));
        }

        float BodyWeight(Vector2 p)
        {
            float toFooter = BoxDistance(p, m_FooterRect), toBody = BoxDistance(p, m_BodyRect);
            float t = (toFooter + 1f) / (toFooter + toBody + 2f);
            t = Mathf.Clamp01((t - .04f) / .92f);
            return t * t * (3f - 2f * t);
        }

        static float BoxDistance(Vector2 p, Rect r)
        {
            float dx = Mathf.Max(Mathf.Max(r.xMin - p.x, p.x - r.xMax), 0f);
            float dy = Mathf.Max(Mathf.Max(r.yMin - p.y, p.y - r.yMax), 0f);
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        static Rect Pad(Rect r) => UnityEngine.Rect.MinMaxRect(r.xMin - Padding, r.yMin - Padding,
            r.xMax + Padding, r.yMax + Padding);

        static Rect UnionRect(Rect a, Rect b) => UnityEngine.Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin),
            Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

        // shapePosition: where the vertex is in the flat layout (what the shader shades);
        // placed: where it really is in this graphic's plane coordinates.
        void AddVertex(VertexHelper vh, Vector2 shapePosition, Vector3 placed, float part = 0f, float side = 0f, float width = 0f)
        {
            var vertex = UIVertex.simpleVert;
            vertex.position = placed - rectTransform.localPosition;
            vertex.color = color;
            vertex.uv0 = new Vector4(shapePosition.x, shapePosition.y, placed.z, part);
            vertex.uv1 = new Vector4(placed.x, placed.y, side, width);
            vh.AddVert(vertex);
        }

        void Corners(Rect r, int start)
        {
            m_Corners[start] = r.min;
            m_Corners[start + 1] = new Vector2(r.xMin, r.yMax);
            m_Corners[start + 2] = r.max;
            m_Corners[start + 3] = new Vector2(r.xMax, r.yMin);
        }

        void AppendHull(Vector2 p, int start, ref int n)
        {
            while (n - start >= 2)
            {
                Vector2 a = m_Hull[n - 1] - m_Hull[n - 2], b = p - m_Hull[n - 1];
                if (a.x * b.y - a.y * b.x > 0f) break;
                n--;
            }
            m_Hull[n++] = p;
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (m_Glass) UnityEngine.Rendering.CoreUtils.Destroy(m_Glass);
        }
    }
}
