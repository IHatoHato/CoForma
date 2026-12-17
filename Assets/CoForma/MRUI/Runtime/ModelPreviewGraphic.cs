using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    // Projects the actual replacement mesh onto the card, without a second XR camera or a render texture.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class ModelPreviewGraphic : MaskableGraphic
    {
        readonly List<(int a, int b, int c, float depth, float shade)> m_Faces = new();
        float m_Height;
        Texture m_Texture;
        Mesh m_Mesh;
        Vector3[] m_Source;
        int[] m_Indices;
        float m_Yaw = -29f;
        float m_Pitch = 4f;
        Vector3[] m_Vertices;
        Vector2[] m_UV;
        public override Texture mainTexture => m_Texture ? m_Texture : base.mainTexture;

        internal void SetColumn(Mesh mesh, Material finish)
        {
            if (m_Mesh == mesh && m_Texture == finish.mainTexture) return;
            m_Mesh = mesh;
            m_Texture = finish.mainTexture;
            SetMaterialDirty();
            m_Height = mesh.bounds.size.y;
            m_Source = mesh.vertices;
            var center = mesh.bounds.center;
            for (int i = 0; i < m_Source.Length; i++) m_Source[i] -= center;
            m_Vertices = new Vector3[m_Source.Length];
            m_Indices = mesh.triangles;
            m_UV = mesh.uv;
            ProjectColumn();
        }

        internal void RotateBy(Vector2 delta)
        {
            if (!m_Mesh || delta.sqrMagnitude < .000001f) return;
            m_Yaw = Mathf.Repeat(m_Yaw - delta.x * .6f, 360f);
            m_Pitch = Mathf.Clamp(m_Pitch + delta.y * .3f, -85f, 85f);
            ProjectColumn();
        }

        void ProjectColumn()
        {
            m_Faces.Clear();
            // Spin about the timber axis before tilting towards the viewer.
            var view = Quaternion.AngleAxis(m_Pitch, Vector3.right) * Quaternion.AngleAxis(m_Yaw, Vector3.up);
            for (int i = 0; i < m_Vertices.Length; i++)
                m_Vertices[i] = view * m_Source[i];

            var indices = m_Indices;
            var light = new Vector3(-.55f, .55f, -1f).normalized;
            for (int i = 0; i < indices.Length; i += 3)
            {
                var a = m_Vertices[indices[i]];
                var b = m_Vertices[indices[i + 1]];
                var c = m_Vertices[indices[i + 2]];
                var normal = Vector3.Cross(b - a, c - a).normalized;
                if (normal.z >= 0f) continue;
                float shade = .53f + .53f * Mathf.Max(0f, Vector3.Dot(normal, light));
                m_Faces.Add((indices[i], indices[i + 1], indices[i + 2], (a.z + b.z + c.z) / 3f, shade));
            }
            m_Faces.Sort((a, b) => b.depth.CompareTo(a.depth));
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var rect = GetPixelAdjustedRect();
            if (m_Height <= 0f)
            {
                DrawEye(vh, rect);
                return;
            }

            float scale = Mathf.Min(rect.height * .96f, rect.width * 3f) / m_Height;
            foreach (var face in m_Faces)
            {
                Color32 tint = new Color(face.shade, face.shade, face.shade, 1f);
                int index = vh.currentVertCount;
                vh.AddVert(rect.center + (Vector2)m_Vertices[face.a] * scale, tint, m_UV[face.a]);
                vh.AddVert(rect.center + (Vector2)m_Vertices[face.b] * scale, tint, m_UV[face.b]);
                vh.AddVert(rect.center + (Vector2)m_Vertices[face.c] * scale, tint, m_UV[face.c]);
                vh.AddTriangle(index, index + 1, index + 2);
            }
        }

        void DrawEye(VertexHelper vh, Rect rect)
        {
            const int segments = 32;
            float size = Mathf.Min(rect.width, rect.height);
            for (int i = 0; i < segments; i++)
            {
                float angle = i * (2f * Mathf.PI / segments);
                float x = Mathf.Cos(angle);
                float y = Mathf.Sin(angle);
                var circular = new Vector2(x, y) * size;
                vh.AddVert(rect.center + new Vector2(.29f * x, .215f * y * (1f - .32f * Mathf.Abs(x))) * size,
                    color, Vector2.zero);
                vh.AddVert(rect.center + circular * .119f, color, Vector2.zero);
                vh.AddVert(rect.center + circular * .079f, color, Vector2.zero);
            }
            int pupil = vh.currentVertCount;
            vh.AddVert(rect.center, color, Vector2.zero);
            for (int i = 0; i < segments; i++)
            {
                int current = i * 3;
                int next = (i + 1) % segments * 3;
                vh.AddTriangle(current, current + 1, next);
                vh.AddTriangle(next, current + 1, next + 1);
                vh.AddTriangle(pupil, current + 2, next + 2);
            }
        }
    }
}
