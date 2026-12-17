// Procedural head + neck meant to be rendered with the Meta "Interaction/OculusHand" shader (same look as the
// Quest system hands), shaped after a stylised art head model. The face carries only the broad forms of the
// features - eye sockets with the eyeball dome, a small nose, full lips, soft cheeks, ears (rim, bowl, lobe) - with no
// modelled detail (no eyelids, nostrils, lip edges, inner ear).
//
// The shape is a signed distance field built from smoothly blended volumes (cranium, forehead, face, jaw, chin, ears, a forward-
// leaning neck), so the neck grows naturally out from behind the jaw and under the skull. It is polygonised with
// surface nets, vertices are projected onto the exact surface and normals come from the field gradient.
//
// Origin = centre-eye point (where the HMD / CenterEyeAnchor sits); +Z = face forward, +Y = up. Units: metres.
using System.Collections.Generic;
using UnityEngine;

namespace CoForma.Avatar.EditorTools
{
    public static class HeadMeshGenerator
    {
        // Grid cell size of the polygonisation (metres).
        public const float Cell = 0.0024f; // fine enough for the ear rim
        // Where the head centre sits relative to the eyes (eyes are in front of the skull centre).
        public static Vector3 HeadCentreFromEyes = new Vector3(0f, 0f, -0.075f);

        // Head-centre coordinates (y = 0 is eye level). Art-model proportions: eyes at half the head height
        // (crown to chin ~22 cm), brow-to-nose-base = nose-base-to-chin, head width ~15 cm, depth ~21 cm.
        public const float TopY = 0.116f;
        public const float BottomY = -0.23f;
        static readonly Vector3 GridMin = new Vector3(-0.097f, -0.236f, -0.136f);
        static readonly Vector3 GridMax = new Vector3(0.097f, 0.126f, 0.136f);

        // ------------------------------------------------------------------ distance field
        static float SdEllipsoid(Vector3 p, Vector3 r)
        {
            float k0 = new Vector3(p.x / r.x, p.y / r.y, p.z / r.z).magnitude;
            float k1 = new Vector3(p.x / (r.x * r.x), p.y / (r.y * r.y), p.z / (r.z * r.z)).magnitude;
            return k1 < 1e-9f ? -Mathf.Min(r.x, Mathf.Min(r.y, r.z)) : k0 * (k0 - 1f) / k1;
        }

        static float SdCapsule(Vector3 p, Vector3 a, Vector3 b, float r)
        {
            Vector3 pa = p - a, ba = b - a;
            float h = Mathf.Clamp01(Vector3.Dot(pa, ba) / Vector3.Dot(ba, ba));
            return (pa - ba * h).magnitude - r;
        }

        static float SMin(float a, float b, float k)
        {
            float h = Mathf.Clamp01(0.5f + 0.5f * (b - a) / k);
            return Mathf.Lerp(b, a, h) - k * h * (1f - h);
        }

        // Smooth "a minus b".
        static float SSub(float a, float b, float k) => -SMin(-a, b, k);

        // Capsule whose radius changes linearly from a (ra) to b (rb).
        static float SdTaperedCapsule(Vector3 p, Vector3 a, Vector3 b, float ra, float rb)
        {
            Vector3 pa = p - a, ba = b - a;
            float h = Mathf.Clamp01(Vector3.Dot(pa, ba) / Vector3.Dot(ba, ba));
            return (pa - ba * h).magnitude - Mathf.Lerp(ra, rb, h);
        }

        // ------------------------------------------------------------------ ear (right side; q.x >= 0)
        // The ear plane opens forward: its outer face (where the bowl is) faces outward and ~25 deg forward, so
        // the back edge stands off the skull. The ear also leans back ~15 deg.
        static readonly Vector3 EarOrigin = new Vector3(0.069f, -0.007f, -0.012f);
        static readonly Vector3 EarOut;  // w: normal of the ear plane (outward/forward)
        static readonly Vector3 EarUp;   // v: up along the ear, leaning back
        static readonly Vector3 EarBack; // u: toward the back edge of the ear

        static HeadMeshGenerator()
        {
            float open = 25f * Mathf.Deg2Rad, lean = 15f * Mathf.Deg2Rad;
            EarOut = new Vector3(Mathf.Cos(open), 0f, Mathf.Sin(open));
            Vector3 back = new Vector3(Mathf.Sin(open), 0f, -Mathf.Cos(open));
            EarUp = Mathf.Cos(lean) * Vector3.up + Mathf.Sin(lean) * back;
            EarBack = Mathf.Cos(lean) * back - Mathf.Sin(lean) * Vector3.up;
        }

        static float SdEar(Vector3 q)
        {
            Vector3 r = q - EarOrigin;
            var e = new Vector3(Vector3.Dot(r, EarOut), Vector3.Dot(r, EarUp), Vector3.Dot(r, EarBack)); // (w, v, u)
            // Outline: tall upper oval narrowing into the lobe; it grows from its front edge on the skull.
            float upper = SdEllipsoid(e - new Vector3(0.0035f, 0.008f, 0.009f), new Vector3(0.0075f, 0.023f, 0.0165f));
            float lobe = SdEllipsoid(e - new Vector3(0.0025f, -0.019f, 0.005f), new Vector3(0.0055f, 0.0105f, 0.0085f));
            float body = SMin(upper, lobe, 0.006f);
            // Bowl in the outer face, shifted toward the front so the rim (helix) rolls over the top and back
            // edge and the bowl opens toward the face; a deeper hollow (concha) in its lower front part.
            float bowl = SdEllipsoid(e - new Vector3(0.0105f, 0.006f, 0.005f), new Vector3(0.0068f, 0.0165f, 0.0108f));
            float concha = SdEllipsoid(e - new Vector3(0.0075f, -0.004f, 0.002f), new Vector3(0.0048f, 0.0085f, 0.0065f));
            return SSub(SSub(body, bowl, 0.0018f), concha, 0.002f);
        }

        public static float Field(Vector3 p)
        {
            var q = new Vector3(Mathf.Abs(p.x), p.y, p.z); // left/right symmetric

            // Full, rounded cranium with a clear occipital curve; rounded forehead in front of it.
            float cranium = SdEllipsoid(q - new Vector3(0f, 0.024f, -0.020f), new Vector3(0.078f, 0.092f, 0.099f));
            // Occipital fullness: rounds out the back of the skull and gives the nape a clear curve.
            float occiput = SdEllipsoid(q - new Vector3(0f, -0.004f, -0.052f), new Vector3(0.067f, 0.072f, 0.073f));
            float forehead = SdEllipsoid(q - new Vector3(0f, 0.028f, 0.018f), new Vector3(0.063f, 0.072f, 0.068f));
            // Oval face tapering into a narrow, soft jaw and a small chin.
            float face = SdEllipsoid(q - new Vector3(0f, -0.026f, 0.030f), new Vector3(0.059f, 0.068f, 0.058f));
            float jaw = SdEllipsoid(q - new Vector3(0f, -0.058f, 0.018f), new Vector3(0.050f, 0.043f, 0.058f));
            float chin = SdEllipsoid(q - new Vector3(0f, -0.089f, 0.060f), new Vector3(0.019f, 0.016f, 0.019f));
            // Ears: outline, rim, bowl and lobe only - no inner-ear detail.
            float ear = SdEar(q);

            float head = SMin(cranium, occiput, 0.030f);
            head = SMin(head, forehead, 0.030f);
            head = SMin(head, face, 0.030f);
            head = SMin(head, jaw, 0.024f);
            head = SMin(head, chin, 0.020f);
            head = SMin(head, ear, 0.004f);

            // Neck as in a sculpted bust: a cylinder rising from the shoulders up and slightly forward (~13 deg)
            // to carry the head - base further back, top under the skull - wider at the base, entering the skull
            // under the occiput (nape curve) and meeting the underside of the jaw at the throat.
            var nq = new Vector3(q.x, q.y, q.z / 0.97f);
            float neck = SdTaperedCapsule(nq, new Vector3(0f, -0.26f, -0.072f), new Vector3(0f, -0.040f, -0.030f), 0.056f, 0.049f);
            // Sternocleidomastoid: from behind the ear lobe down and forward to the pit of the neck (V shape).
            float scm = SdTaperedCapsule(q, new Vector3(0.047f, -0.040f, -0.032f), new Vector3(0.013f, -0.235f, -0.016f), 0.011f, 0.009f);
            neck = SMin(neck, scm, 0.018f);

            float d = SMin(head, neck, 0.036f); // wider blend: the back of the neck flows into the occiput

            // Facial relief, front of the face only.
            float front = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.045f, 0.078f, p.z));
            if (front > 0f) d -= FaceRelief(p.x, p.y) * front;

            return Mathf.Max(d, BottomY - p.y); // flat cut at the neck base (hidden by the neck fade)
        }

        static float G(float x, float y, float cx, float cy, float sx, float sy) =>
            Mathf.Exp(-((x - cx) * (x - cx) / (2f * sx * sx) + (y - cy) * (y - cy) / (2f * sy * sy)));

        // Outward displacement (metres) of the face at (x, y); y = 0 is eye level. Broad, smooth volumes only.
        public static float FaceRelief(float x, float y)
        {
            float ax = Mathf.Abs(x);
            float d = 0f;

            // Eye sockets with the soft dome of the eyeball inside (no lids or lashes), under a light brow.
            d -= 0.017f * G(ax, y, 0.030f, 0.001f, 0.020f, 0.013f);
            d += 0.0090f * G(ax, y, 0.030f, -0.001f, 0.011f, 0.0062f);
            d += 0.003f * G(ax, y, 0.029f, 0.021f, 0.022f, 0.006f);
            // Soft cheeks.
            d += 0.004f * G(ax, y, 0.038f, -0.030f, 0.017f, 0.015f);

            // Nose: small and refined, gentle bridge rising to a rounded tip, tucked back underneath.
            float rise = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.008f, -0.034f, y));
            float under = y < -0.034f ? Mathf.Exp(-((y + 0.034f) * (y + 0.034f)) / (2f * 0.0045f * 0.0045f)) : 1f;
            float top = y > 0.008f ? Mathf.Exp(-((y - 0.008f) * (y - 0.008f)) / (2f * 0.007f * 0.007f)) : 1f;
            float width = Mathf.Lerp(0.005f, 0.0078f, rise);
            d += Mathf.Lerp(0.004f, 0.017f, rise) * under * top * Mathf.Exp(-(x * x) / (2f * width * width));
            d += 0.002f * G(ax, y, 0.009f, -0.037f, 0.004f, 0.0035f); // tiny wings, no nostrils

            // Mouth: full lips with a shallow line between and soft corners, a hollow under the lower lip.
            d += 0.0050f * G(ax, y, 0f, -0.0535f, 0.0135f, 0.0045f);
            d += 0.0062f * G(ax, y, 0f, -0.0635f, 0.0125f, 0.0050f);
            d -= 0.0030f * G(ax, y, 0f, -0.0585f, 0.0165f, 0.0018f);
            d -= 0.0018f * G(ax, y, 0.019f, -0.058f, 0.004f, 0.004f);
            d -= 0.0025f * G(ax, y, 0f, -0.0745f, 0.012f, 0.0035f);

            return d;
        }

        static Vector3 Gradient(Vector3 p)
        {
            const float e = 0.0004f;
            return new Vector3(
                Field(p + new Vector3(e, 0, 0)) - Field(p - new Vector3(e, 0, 0)),
                Field(p + new Vector3(0, e, 0)) - Field(p - new Vector3(0, e, 0)),
                Field(p + new Vector3(0, 0, e)) - Field(p - new Vector3(0, 0, e))) / (2f * e);
        }

        // ------------------------------------------------------------------ polygonisation (surface nets)
        public static Mesh Generate()
        {
            int nx = Mathf.CeilToInt((GridMax.x - GridMin.x) / Cell) + 1;
            int ny = Mathf.CeilToInt((GridMax.y - GridMin.y) / Cell) + 1;
            int nz = Mathf.CeilToInt((GridMax.z - GridMin.z) / Cell) + 1;
            System.Func<int, int, int, int> I = (i, j, k) => (k * ny + j) * nx + i;
            System.Func<int, int, int, Vector3> P = (i, j, k) => GridMin + new Vector3(i, j, k) * Cell;

            var f = new float[nx * ny * nz];
            for (int k = 0; k < nz; k++)
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++)
                        f[I(i, j, k)] = Field(P(i, j, k));

            // One vertex per cell that straddles the surface: mean of its edge crossings.
            var cellVert = new Dictionary<int, int>();
            var verts = new List<Vector3>();
            int[,] edges = { { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 }, { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 }, { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 } };
            var cf = new float[8];
            var cp = new Vector3[8];
            for (int k = 0; k < nz - 1; k++)
                for (int j = 0; j < ny - 1; j++)
                    for (int i = 0; i < nx - 1; i++)
                    {
                        int inside = 0;
                        for (int c = 0; c < 8; c++)
                        {
                            int di = c & 1, dj = (c >> 1) & 1, dk = (c >> 2) & 1;
                            cf[c] = f[I(i + di, j + dj, k + dk)];
                            cp[c] = P(i + di, j + dj, k + dk);
                            if (cf[c] < 0) inside++;
                        }
                        if (inside == 0 || inside == 8) continue;
                        Vector3 sum = Vector3.zero; int n = 0;
                        for (int e = 0; e < 12; e++)
                        {
                            float a = cf[edges[e, 0]], b = cf[edges[e, 1]];
                            if ((a < 0) == (b < 0)) continue;
                            sum += Vector3.Lerp(cp[edges[e, 0]], cp[edges[e, 1]], a / (a - b));
                            n++;
                        }
                        cellVert[I(i, j, k)] = verts.Count;
                        verts.Add(sum / n);
                    }

            // One quad per grid edge with a sign change, joining the four cells around it.
            var tris = new List<int>();
            System.Action<int, int, int, int, bool> Quad = (a, b, c, d, flip) =>
            {
                if (flip) { tris.Add(a); tris.Add(c); tris.Add(b); tris.Add(a); tris.Add(d); tris.Add(c); }
                else { tris.Add(a); tris.Add(b); tris.Add(c); tris.Add(a); tris.Add(c); tris.Add(d); }
            };
            for (int k = 1; k < nz - 1; k++)
                for (int j = 1; j < ny - 1; j++)
                    for (int i = 1; i < nx - 1; i++)
                    {
                        bool s0 = f[I(i, j, k)] < 0;
                        if (s0 != (f[I(i + 1, j, k)] < 0)) // x edge
                            Quad(cellVert[I(i, j - 1, k - 1)], cellVert[I(i, j, k - 1)], cellVert[I(i, j, k)], cellVert[I(i, j - 1, k)], s0);
                        if (s0 != (f[I(i, j + 1, k)] < 0)) // y edge
                            Quad(cellVert[I(i - 1, j, k - 1)], cellVert[I(i - 1, j, k)], cellVert[I(i, j, k)], cellVert[I(i, j, k - 1)], s0);
                        if (s0 != (f[I(i, j, k + 1)] < 0)) // z edge
                            Quad(cellVert[I(i - 1, j - 1, k)], cellVert[I(i, j - 1, k)], cellVert[I(i, j, k)], cellVert[I(i - 1, j, k)], s0);
                    }

            // Snap vertices onto the surface, take normals from the field gradient.
            var normals = new Vector3[verts.Count];
            for (int v = 0; v < verts.Count; v++)
            {
                Vector3 p = verts[v];
                for (int it = 0; it < 3; it++)
                {
                    Vector3 g = Gradient(p);
                    float gg = g.sqrMagnitude;
                    if (gg < 1e-8f) break;
                    p -= g * (Field(p) / gg);
                }
                verts[v] = p;
                normals[v] = Gradient(p).normalized;
            }

            // Make every triangle face outward (Unity: clockwise front faces, cross(b-a, c-a) along the normal).
            for (int t = 0; t < tris.Count; t += 3)
            {
                Vector3 a = verts[tris[t]], b = verts[tris[t + 1]], c = verts[tris[t + 2]];
                Vector3 n = normals[tris[t]] + normals[tris[t + 1]] + normals[tris[t + 2]];
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), n) < 0) { int tmp = tris[t + 1]; tris[t + 1] = tris[t + 2]; tris[t + 2] = tmp; }
            }

            float height = TopY - BottomY;
            var uvs = new Vector2[verts.Count];
            for (int v = 0; v < verts.Count; v++)
            {
                uvs[v] = new Vector2(0.5f, Mathf.Clamp01((verts[v].y - BottomY) / height));
                verts[v] += HeadCentreFromEyes;
            }

            var mesh = new Mesh { name = "HeadSilhouette" };
            mesh.indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(verts);
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            // Single bone so the mesh can be drawn by a SkinnedMeshRenderer (see AvatarModelBuilder.BuildHead).
            var weights = new BoneWeight[verts.Count];
            for (int i = 0; i < weights.Length; i++) { weights[i].boneIndex0 = 0; weights[i].weight0 = 1f; }
            mesh.boneWeights = weights;
            mesh.bindposes = new[] { Matrix4x4.identity };
            return mesh;
        }

        // Alpha mask sampled by the OculusHand shader (_FingerGlowMask.a): opaque head, neck fades out
        // toward its base, matching the wrist fade of the system hands.
        public static Texture2D GenerateFadeMask()
        {
            var tex = new Texture2D(4, 128, TextureFormat.RGBA32, false, true) { name = "T_HeadNeckFade", wrapMode = TextureWrapMode.Clamp };
            float height = TopY - BottomY;
            float fadeTop = (-0.135f - BottomY) / height;    // fully visible above the throat
            float fadeBottom = (-0.215f - BottomY) / height; // invisible at the neck base
            for (int y = 0; y < 128; y++)
            {
                float v = y / 127f;
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(fadeBottom, fadeTop, v));
                for (int x = 0; x < 4; x++) tex.SetPixel(x, y, new Color(1, 1, 1, a));
            }
            tex.Apply();
            return tex;
        }
    }
}
