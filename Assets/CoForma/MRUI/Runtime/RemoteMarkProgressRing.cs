using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    [AddComponentMenu("")]
    public sealed class RemoteMarkProgressRing : MaskableGraphic
    {
        float m_Progress;

        public void SetProgress(float progress)
        {
            progress = Mathf.Clamp01(progress);
            if (Mathf.Approximately(m_Progress, progress)) return;
            m_Progress = progress;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            AddArc(mesh, 1f, new Color(1f, 1f, 1f, .9f));
            if (m_Progress > 0f) AddArc(mesh, m_Progress, color);
        }

        void AddArc(VertexHelper mesh, float fraction, Color tint)
        {
            const int fullCircle = 64;
            int segments = Mathf.CeilToInt(fullCircle * fraction);
            int start = mesh.currentVertCount;
            Rect rect = rectTransform.rect;
            float radius = Mathf.Min(rect.width, rect.height) * .5f;
            float inner = radius - 5f;
            for (int i = 0; i <= segments; i++)
            {
                float angle = Mathf.PI * 2f * fraction * i / segments;
                Vector2 axis = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
                mesh.AddVert(rect.center + axis * radius, tint, Vector2.zero);
                mesh.AddVert(rect.center + axis * inner, tint, Vector2.zero);
                if (i == 0) continue;
                int end = start + i * 2;
                mesh.AddTriangle(end - 2, end - 1, end);
                mesh.AddTriangle(end - 1, end + 1, end);
            }
        }
    }
}
