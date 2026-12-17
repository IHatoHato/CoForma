using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;


namespace CoForma.MRUI
{
    // Metres, with the origin on the floor in front of the main desk.
    // No physics colliders: the room is a visual backdrop for collaboration.
    internal sealed class RemoteOffice
    {
        readonly List<Rect> obstacles = new();
        readonly GameObject room = new("Office background");
        readonly Material material;
        readonly Mesh interior;
        RenderTexture panorama;
        Material capture;
        float focus;
        bool captureReady;
        static readonly int FocusId = Shader.PropertyToID("_WimFocus");
        static readonly Vector3[] Directions = { Vector3.right, Vector3.left, Vector3.up,
            Vector3.down, Vector3.forward, Vector3.back };

        internal RemoteOffice()
        {
            material = new Material(Resources.Load<Shader>("RemoteOffice"));
            material.SetTexture("_Lighting", Resources.Load<Texture2D>("OfficeLight"));
            material.SetTexture("_Grain", Resources.Load<Texture2D>("OfficeGrain"));
            interior = Resources.Load<Mesh>("OfficeInterior");
            room.AddComponent<MeshFilter>().sharedMesh = interior;
            var renderer = room.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.allowOcclusionWhenDynamic = false;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            // Keep walkable bounds in sync with Editor/OfficeBuilder.
            Block(0,.95f,2.3f,1);
            Block(-4.53f,.4f,.54f,5.6f);
            Block(4,-.38f,1,2.72f);
            Block(2.54f,-.38f,1.06f,1.06f);
            Block(-4.23f,3.92f,.61f,.61f);
            Block(4.21f,-2.91f,.61f,.61f);
            Block(0,-3.31f,3.45f,.5f);
            Block(-2.72f,2.88f,.84f,.84f);
            Block(4.02f,1.49f,.49f,.49f);
        }

        internal void Show(Pose pose)
        {
            room.transform.SetPositionAndRotation(pose.position, pose.rotation);
            room.SetActive(true);
        }

        internal void Hide()
        {
            room.SetActive(false);
            focus = 0f;
            material.SetFloat(FocusId, 0f);
        }

        internal void UpdateFocus(bool inWim, Vector3 head, float elapsed)
        {
            if (inWim && (focus == 0f || (captureReady && !panorama.IsCreated())))
            {
                captureReady = false;
                material.SetVector("_WimOrigin", Vector4.zero);
                try
                {
                    CaptureBackground(room.transform.InverseTransformPoint(head));
                }
                catch (System.Exception error)
                {
                    Debug.LogWarning($"[Office] Using dim-only WIM background: {error.Message}");
                }
            }

            float next = Mathf.MoveTowards(focus, inWim ? 1f : 0f, elapsed / .35f);
            if (next == focus) return;
            focus = next;
            material.SetFloat(FocusId, Mathf.SmoothStep(0f, 1f, focus));
        }

        // Draw only the office mesh into a small cube once per WIM visit.
        // No eye buffer access, camera stack changes or capture of collaboration UI.
        void CaptureBackground(Vector3 eye)
        {
            if (!panorama)
            {
                panorama = new RenderTexture(128, 128, 24, RenderTextureFormat.ARGB32)
                {
                    name = "WIM office panorama",
                    dimension = TextureDimension.Cube,
                    useMipMap = true,
                    autoGenerateMips = false,
                    filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                capture = new Material(material) { name = "Office capture" };
            }
            if (!panorama.IsCreated() && !panorama.Create()) return;

            var projection = GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90, 1, .025f, 80f), false);
            var properties = new MaterialPropertyBlock();
            properties.SetVector("_CaptureEye", new Vector4(eye.x, eye.y, eye.z, 1));
            using var commands = new CommandBuffer { name = "Capture WIM office background" };
            for (int face = 0; face < 6; face++)
            {
                var up = face == 2 ? Vector3.back : face == 3 ? Vector3.forward : Vector3.up;
                var rotation = Quaternion.LookRotation(Directions[face], up);
                var view = Matrix4x4.TRS(eye, rotation, new Vector3(1, 1, -1)).inverse;
                properties.SetMatrix("_CaptureVP", projection * view);
                commands.SetRenderTarget(panorama, 0, (CubemapFace)face);
                commands.ClearRenderTarget(true, true, Color.clear);
                commands.DrawMesh(interior, Matrix4x4.identity, capture, 0, 0, properties);
            }
            commands.GenerateMips(panorama);
            Graphics.ExecuteCommandBuffer(commands);
            material.SetTexture("_WimRoom", panorama);
            material.SetVector("_WimOrigin", new Vector4(eye.x, eye.y, eye.z, 1));
            captureReady = true;
        }

        internal void Dispose()
        {
            if (panorama) Object.Destroy(panorama);
            if (capture) Object.Destroy(capture);
            Object.Destroy(room);
            Object.Destroy(material);
        }

        void Block(float x, float z, float width, float depth)
        {
            const float radius = .22f;
            obstacles.Add(new Rect(x - width/2 - radius, z - depth/2 - radius,
                width + 2*radius, depth + 2*radius));
        }

        // Resolve axes separately to slide along furniture. Physical tracking stays untouched.
        internal Vector3 Walk(Vector3 head, Vector3 delta)
        {
            var t = room.transform;
            Vector3 p = t.InverseTransformPoint(head), d = t.InverseTransformDirection(delta);
            float x = Mathf.Clamp(p.x + d.x, -4.58f, 4.58f);
            float z = Mathf.Clamp(p.z + d.z, -3.38f, 4.38f);
            foreach (var b in obstacles)
            {
                if (p.z > b.yMin && p.z < b.yMax)
                {
                    if (p.x <= b.xMin) x = Mathf.Min(x,b.xMin);
                    if (p.x >= b.xMax) x = Mathf.Max(x,b.xMax);
                }
                if (x > b.xMin && x < b.xMax)
                {
                    if (p.z <= b.yMin) z = Mathf.Min(z,b.yMin);
                    if (p.z >= b.yMax) z = Mathf.Max(z,b.yMax);
                }
            }
            return t.TransformDirection(new Vector3(x-p.x,0,z-p.z));
        }

    }
}
