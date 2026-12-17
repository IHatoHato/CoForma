using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    /// <summary>
    /// UI graphic that reproduces a Figma rectangle layer with an SDF shader:
    /// rounded corners, solid/gradient/texture fill, outer stroke, inner shadow and
    /// gaussian blur (drop shadow, layer blur). Coordinates follow Figma (offset +y = down).
    /// Needs a Canvas with TexCoord1-3 shader channels and vertexColorAlwaysGammaSpace = true.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    [AddComponentMenu("CoForma/UI/Figma Rect")]
    public class FigmaRect : MaskableGraphic
    {
        public enum ShapeMode { Fill = 0, OuterStroke = 1, InnerShadow = 2 }

        [SerializeField] ShapeMode m_Mode = ShapeMode.Fill;
        [SerializeField, Min(0)] float m_Radius;
        [Tooltip("Figma blur radius (gaussian sigma = radius / 2).")]
        [SerializeField, Min(0)] float m_Blur;
        [Tooltip("Shape offset in Figma pixels (+y = down). Used for drop/inner shadows.")]
        [SerializeField] Vector2 m_Offset;
        [SerializeField, Min(0)] float m_StrokeWidth;
        [SerializeField] bool m_Gradient;
        [SerializeField] Color m_GradientBottom = Color.white;
        [SerializeField] Texture m_Texture;
        [SerializeField] Rect m_UVRect = new Rect(0, 0, 1, 1);
        [Tooltip("Compensates linear-space blending so dark translucent layers (shadows) match Figma's sRGB blending.")]
        [SerializeField] bool m_GammaAlphaFix;
        [Tooltip("Hide the part of the effect that lies under the shape itself (Figma 'show shadow behind node' off).")]
        [SerializeField] bool m_KnockoutShape;

        public ShapeMode mode { get => m_Mode; set { m_Mode = value; SetVerticesDirty(); } }
        public float radius { get => m_Radius; set { m_Radius = value; SetVerticesDirty(); } }
        public float blur { get => m_Blur; set { m_Blur = value; SetVerticesDirty(); } }
        public Vector2 offset { get => m_Offset; set { m_Offset = value; SetVerticesDirty(); } }
        public float strokeWidth { get => m_StrokeWidth; set { m_StrokeWidth = value; SetVerticesDirty(); } }
        public bool gradient { get => m_Gradient; set { m_Gradient = value; SetVerticesDirty(); } }
        public Color gradientBottom { get => m_GradientBottom; set { m_GradientBottom = value; SetVerticesDirty(); } }
        public Rect uvRect { get => m_UVRect; set { m_UVRect = value; SetVerticesDirty(); } }
        public bool gammaAlphaFix { get => m_GammaAlphaFix; set { m_GammaAlphaFix = value; SetVerticesDirty(); } }
        public bool knockoutShape { get => m_KnockoutShape; set { m_KnockoutShape = value; SetVerticesDirty(); } }

        public Texture texture
        {
            get => m_Texture;
            set
            {
                if (m_Texture == value) return;
                m_Texture = value;
                SetVerticesDirty();
                SetMaterialDirty();
            }
        }

        public override Texture mainTexture => m_Texture != null ? m_Texture : s_WhiteTexture;

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            Vector2 c = r.center;
            Vector2 hb = r.size * 0.5f;
            float sigma = m_Blur * 0.5f;
            Vector2 off = new Vector2(m_Offset.x, -m_Offset.y);

            float pad = m_Mode == ShapeMode.InnerShadow
                ? 1f
                : sigma * 3f + Mathf.Max(Mathf.Abs(off.x), Mathf.Abs(off.y)) + m_StrokeWidth + 2f;

            float flags = (int)m_Mode
                          + (m_Gradient ? 4 : 0)
                          + (m_Texture != null ? 8 : 0)
                          + (m_GammaAlphaFix ? 16 : 0)
                          + (m_KnockoutShape ? 32 : 0);

            Color32 col = color;
            var uv1 = new Vector4(hb.x, hb.y, m_Radius, sigma);
            var uv3 = new Vector4(m_GradientBottom.r, m_GradientBottom.g, m_GradientBottom.b, m_GradientBottom.a);

            for (int i = 0; i < 4; i++)
            {
                float sx = (i == 0 || i == 1) ? -1f : 1f;
                float sy = (i == 0 || i == 3) ? -1f : 1f;
                var lp = new Vector2(sx * (hb.x + pad), sy * (hb.y + pad));
                float u = m_UVRect.x + (hb.x > 0 ? (lp.x + hb.x) / (2f * hb.x) : 0f) * m_UVRect.width;
                float v = m_UVRect.y + (hb.y > 0 ? (lp.y + hb.y) / (2f * hb.y) : 0f) * m_UVRect.height;

                var vert = UIVertex.simpleVert;
                vert.position = c + lp;
                vert.color = col;
                vert.uv0 = new Vector4(lp.x, lp.y, u, v);
                vert.uv1 = uv1;
                vert.uv2 = new Vector4(m_StrokeWidth, flags, off.x, off.y);
                vert.uv3 = uv3;
                vh.AddVert(vert);
            }
            vh.AddTriangle(0, 1, 2);
            vh.AddTriangle(2, 3, 0);
        }
    }
}
