using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    /// <summary>
    /// Two rounded rectangles drawn as one piece of glass with a smooth (metaball) union, for the
    /// "liquid glass" merge between shapes. Rects are in Figma frame coordinates (top-left origin, y down);
    /// this graphic's RectTransform must span the whole Figma frame (pivot centre).
    /// Uses the FigmaGlass material with _GLASS_BLOB on; the MR tint is the graphic colour (sRGB, alpha = opacity).
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    [AddComponentMenu("CoForma/UI/Glass Blob")]
    public class GlassBlob : MaskableGraphic
    {
        public Vector2 frameSize = new Vector2(2992f, 1684f);
        [SerializeField] Rect m_RectA;
        [SerializeField] float m_RadiusA;
        [SerializeField] Rect m_RectB;
        [SerializeField] float m_RadiusB;
        [Tooltip("Blend distance of the smooth union (Figma px). 0 = plain union.")]
        [SerializeField, Min(0)] float m_Smooth;

        public void SetShapes(Rect a, float radiusA, Rect b, float radiusB, float smooth)
        {
            m_RectA = a; m_RadiusA = radiusA;
            m_RectB = b; m_RadiusB = radiusB;
            m_Smooth = smooth;
            SetVerticesDirty();
        }

        Vector2 ToLocal(Vector2 figma) => new Vector2(figma.x - frameSize.x * 0.5f, frameSize.y * 0.5f - figma.y);

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Vector2 ca = ToLocal(m_RectA.center), cb = ToLocal(m_RectB.center);
            Vector2 ha = m_RectA.size * 0.5f, hb = m_RectB.size * 0.5f;
            Vector2 min = Vector2.Min(ca - ha, cb - hb);
            Vector2 max = Vector2.Max(ca + ha, cb + hb);
            Vector2 o = (min + max) * 0.5f;            // shader space origin (keeps values small)
            float pad = m_Smooth * 0.5f + 4f;
            min -= Vector2.one * pad;
            max += Vector2.one * pad;

            Color32 col = color;
            var uv1 = new Vector4(ha.x, ha.y, Mathf.Min(m_RadiusA, Mathf.Min(ha.x, ha.y)), m_Smooth);
            var uv2 = new Vector4(cb.x - o.x, cb.y - o.y, hb.x, hb.y);
            var uv3 = new Vector4(Mathf.Min(m_RadiusB, Mathf.Min(hb.x, hb.y)), 0, 0, 0);
            for (int i = 0; i < 4; i++)
            {
                var pos = new Vector2(i == 0 || i == 1 ? min.x : max.x, i == 0 || i == 3 ? min.y : max.y);
                var v = UIVertex.simpleVert;
                v.position = pos;
                v.color = col;
                v.uv0 = new Vector4(pos.x - o.x, pos.y - o.y, ca.x - o.x, ca.y - o.y);
                v.uv1 = uv1;
                v.uv2 = uv2;
                v.uv3 = uv3;
                vh.AddVert(v);
            }
            vh.AddTriangle(0, 1, 2);
            vh.AddTriangle(2, 3, 0);
        }
    }
}
