using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace CoForma.MRUI
{
    /// <summary>
    /// Copies the camera colour (after opaques/skybox, before transparents) into a mip-mapped
    /// texture "_GlassBackdropTex" so CoForma/UI/FigmaGlass can blur and refract what is behind it.
    /// On Quest MR the real world is passthrough and cannot be read, so by default the pass is
    /// skipped on Android and the glass shader uses its tinted fallback (_GlassBackdropValid = 0).
    /// </summary>
    public class GlassBackdropFeature : ScriptableRendererFeature
    {
        public RenderPassEvent passEvent = RenderPassEvent.AfterRenderingSkybox;
        [Tooltip("Run on Android players too (costly on mobile GPUs; only useful for full VR scenes).")]
        public bool runOnAndroidPlayer;

        static readonly int k_BackdropTex = Shader.PropertyToID("_GlassBackdropTex");
        static readonly int k_BackdropValid = Shader.PropertyToID("_GlassBackdropValid");

        GlassPass m_Pass;

        public override void Create()
        {
            m_Pass = new GlassPass { renderPassEvent = passEvent };
        }

        protected override void Dispose(bool disposing)
        {
            // When the feature is turned off, glass must fall back to its see-through MR tint.
            Shader.SetGlobalFloat(k_BackdropValid, 0f);
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            bool skip = Application.platform == RuntimePlatform.Android && !runOnAndroidPlayer;
            var camType = renderingData.cameraData.cameraType;
            if (skip || camType == CameraType.Preview || camType == CameraType.Reflection)
            {
                Shader.SetGlobalFloat(k_BackdropValid, 0f);
                return;
            }
            m_Pass.renderPassEvent = passEvent;
            renderer.EnqueuePass(m_Pass);
        }

        class PassData
        {
            public TextureHandle src;
            public TextureHandle dst;
        }

        class GlassPass : ScriptableRenderPass
        {
            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer)
                    return;

                TextureHandle src = resources.activeColorTexture;
                TextureDesc desc = renderGraph.GetTextureDesc(src);
                desc.name = "_GlassBackdropTex";
                desc.useMipMap = true;
                desc.autoGenerateMips = false;
                desc.msaaSamples = MSAASamples.None;
                desc.bindTextureMS = false;
                desc.clearBuffer = false;
                desc.filterMode = FilterMode.Trilinear;
                desc.wrapMode = TextureWrapMode.Clamp;
                TextureHandle dst = renderGraph.CreateTexture(desc);

                using (var builder = renderGraph.AddUnsafePass<PassData>("CoForma Glass Backdrop", out var data))
                {
                    data.src = src;
                    data.dst = dst;
                    builder.UseTexture(src, AccessFlags.Read);
                    builder.UseTexture(dst, AccessFlags.Write);
                    builder.AllowPassCulling(false);
                    builder.AllowGlobalStateModification(true);
                    builder.SetGlobalTextureAfterPass(dst, k_BackdropTex);
                    builder.SetRenderFunc((PassData d, UnsafeGraphContext ctx) =>
                    {
                        CommandBuffer cmd = CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd);
                        Blitter.BlitCameraTexture(cmd, d.src, d.dst);
                        cmd.GenerateMips(d.dst);
                        cmd.SetGlobalFloat(k_BackdropValid, 1f);
                    });
                }
            }
        }
    }
}
