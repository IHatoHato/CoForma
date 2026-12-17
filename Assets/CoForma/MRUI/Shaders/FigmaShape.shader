// UI shape shader driven by FigmaRect vertex data: rounded-rect SDF fill, outer stroke,
// inner shadow, gaussian blur (drop shadows / layer blur), vertical gradient and optional texture.
// Colours arrive in sRGB (Canvas.vertexColorAlwaysGammaSpace) and blending maths follow Figma's sRGB model.
Shader "CoForma/UI/FigmaShape"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        [Toggle] _PlusDarker ("Plus Darker (Figma linear burn)", Float) = 0
        _PlusDarkerBase ("Plus Darker assumed backdrop (sRGB)", Range(0,1)) = 0.95
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 10
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOp ("Blend Op", Float) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest (world-space canvas: LessEqual)", Float) = 4

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [_ZTest]
        Blend [_SrcBlend] [_DstBlend], One OneMinusSrcAlpha
        BlendOp [_BlendOp], Add
        ColorMask [_ColorMask]

        Pass
        {
            Name "Default"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #include "FigmaSDF.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color  : COLOR;
                float4 uv0 : TEXCOORD0; // local pos (xy), texture uv (zw)
                float4 uv1 : TEXCOORD1; // half size (xy), radius, sigma
                float4 uv2 : TEXCOORD2; // stroke width, flags, shape offset (zw)
                float4 uv3 : TEXCOORD3; // gradient bottom colour (sRGB)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 color : COLOR;
                float4 uv0 : TEXCOORD0;
                float4 uv1 : TEXCOORD1;
                float4 uv2 : TEXCOORD2;
                float4 uv3 : TEXCOORD3;
                float4 world : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _ClipRect;
            float _PlusDarker;
            float _PlusDarkerBase;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.world = v.vertex;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv0 = v.uv0; o.uv1 = v.uv1; o.uv2 = v.uv2; o.uv3 = v.uv3;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 p = i.uv0.xy;
                float2 hb = i.uv1.xy;
                float r = i.uv1.z;
                float sigma = i.uv1.w;
                float sw = i.uv2.x;
                float flags = floor(i.uv2.y + 0.5);
                float2 off = i.uv2.zw;

                float mode = fmod(flags, 4.0);
                bool grad  = fmod(floor(flags / 4.0), 2.0) > 0.5;
                bool tex   = fmod(floor(flags / 8.0), 2.0) > 0.5;
                bool gfix  = fmod(floor(flags / 16.0), 2.0) > 0.5;
                bool knock = fmod(floor(flags / 32.0), 2.0) > 0.5;

                float aa = max(length(fwidth(p)) * 0.7071, 1e-4);
                float a;
                if (mode < 0.5)
                {
                    a = FigmaCoverage(FigmaSdRoundBox(p - off, hb, r), sigma, aa);
                }
                else if (mode < 1.5)
                {
                    float d = FigmaSdRoundBox(p - off, hb, r);
                    a = saturate(FigmaCoverage(d - sw, sigma, aa) - FigmaCoverage(d, sigma, aa));
                }
                else
                {
                    float inside = saturate(0.5 - FigmaSdRoundBox(p, hb, r) / aa);
                    a = inside * (1.0 - FigmaCoverage(FigmaSdRoundBox(p - off, hb, r), sigma, aa));
                }
                if (knock)
                    a *= 1.0 - saturate(0.5 - FigmaSdRoundBox(p, hb, r) / aa);

                float4 c = i.color;
                if (grad)
                {
                    float t = saturate((hb.y - p.y) / max(2.0 * hb.y, 1e-4));
                    c = lerp(i.color, i.uv3, t);
                }
                if (tex)
                {
                    float4 s = tex2D(_MainTex, i.uv0.zw);
                    #ifdef UNITY_COLORSPACE_GAMMA
                    c.rgb *= s.rgb;
                    #else
                    c.rgb *= FigmaLinearToSRGB(s.rgb);
                    #endif
                    c.a *= s.a;
                }

                float alpha = c.a * a;
                if (gfix)
                    alpha = 1.0 - pow(saturate(1.0 - alpha), 2.2);

                #ifdef UNITY_UI_CLIP_RECT
                alpha *= UnityGet2DClipping(i.world.xy, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(alpha - 0.001);
                #endif

                if (_PlusDarker > 0.5)
                {
                    // Figma "plus darker": result = backdrop + colour - 1 (in sRGB). Emulated with a
                    // multiply blend (Blend DstColor Zero) whose factor matches the sRGB subtraction on an
                    // assumed light glass backdrop; multiplying keeps the backdrop hue like Figma does.
                    float3 k = (1.0 - c.rgb) * alpha;
                    float3 b = _PlusDarkerBase.xxx;
                    #ifdef UNITY_COLORSPACE_GAMMA
                    return float4(max(0.0, b - k) / b, 0);
                    #else
                    return float4(FigmaSRGBToLinear(max(0.0, b - k)) / FigmaSRGBToLinear(b), 0);
                    #endif
                }

                return float4(FigmaOutputColor(c.rgb) * alpha, alpha);
            }
            ENDCG
        }
    }
}
