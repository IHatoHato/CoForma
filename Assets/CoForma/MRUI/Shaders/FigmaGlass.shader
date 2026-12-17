// Figma "Glass" effect for UI (FigmaRect mesh, Fill mode).
// When the GlassBackdropFeature provides _GlassBackdropTex (editor / PC preview, VR without passthrough)
// the shader blurs and refracts what is behind the panel and applies Figma's fill stack in sRGB.
// On Quest MR the passthrough image is not readable, so it falls back to a translucent tint (_MRColor).
// All colour properties are Vectors holding sRGB values (no automatic colour-space conversion).
Shader "CoForma/UI/FigmaGlass"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _BlurRadius ("Frost / blur radius (Figma px)", Float) = 14
        _UnderTint ("Under tint (sRGB rgb, alpha)", Vector) = (0,0,0,0)
        _FillColor ("Fill (sRGB rgb, alpha)", Vector) = (1,1,1,0.65)
        _BurnColor ("Color-burn layer (sRGB)", Vector) = (0.8667,0.8667,0.8667,1)
        [Toggle] _BurnOn ("Color-burn on", Float) = 0
        _DarkenColor ("Darken layer (sRGB)", Vector) = (0.9686,0.9686,0.9686,1)
        [Toggle] _DarkenOn ("Darken on", Float) = 0
        _Refraction ("Refraction", Range(0,1)) = 0.8
        _Depth ("Depth (Figma px)", Float) = 16
        _Dispersion ("Dispersion", Range(0,1)) = 0
        _LightIntensity ("Light intensity", Range(0,1)) = 0.8
        _LightAngle ("Light angle (deg)", Float) = -45
        _RimWidth ("Rim width (Figma px)", Float) = 2
        _MRColor ("MR fallback colour (sRGB rgb, alpha)", Vector) = (0.3,0.3,0.3,0.5)
        _MRSheen ("MR top sheen", Range(0,1)) = 0.12

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("Depth Test", Float) = 4
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" }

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
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "Glass"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            // _GLASS_BLOB: smooth union of two rounded boxes (GlassBlob graphic, "liquid glass" merge);
            // the MR tint then comes from the vertex colour so it can morph between two looks.
            #pragma shader_feature_local _ _GLASS_BLOB

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #include "FigmaSDF.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color  : COLOR;
                float4 uv0 : TEXCOORD0;
                float4 uv1 : TEXCOORD1;
                float4 uv2 : TEXCOORD2;
                float4 uv3 : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 color : COLOR;
                float4 uv0 : TEXCOORD0;
                float4 uv1 : TEXCOORD1;
                float4 screenPos : TEXCOORD2;
                float4 world : TEXCOORD3;
                float4 uv2 : TEXCOORD4;
                float4 uv3 : TEXCOORD5;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // Blob data: uv0.zw centre A, uv1 = (half A, radius A, smooth k), uv2 = (centre B, half B), uv3.x radius B.
            float SceneSD(float2 p, float4 uv0, float4 uv1, float4 uv2, float4 uv3)
            {
            #ifdef _GLASS_BLOB
                float a = FigmaSdRoundBox(p - uv0.zw, uv1.xy, uv1.z);
                float b = FigmaSdRoundBox(p - uv2.xy, uv2.zw, uv3.x);
                float k = uv1.w;
                if (k <= 1e-3) return min(a, b);
                float h = max(k - abs(a - b), 0.0) / k;
                return min(a, b) - h * h * k * 0.25;
            #else
                return FigmaSdRoundBox(p, uv1.xy, uv1.z);
            #endif
            }

            sampler2D _GlassBackdropTex;
            float4 _GlassBackdropTex_TexelSize;
            float _GlassBackdropValid;

            float4 _ClipRect;
            float _BlurRadius;
            float4 _UnderTint, _FillColor, _BurnColor, _DarkenColor, _MRColor;
            float _BurnOn, _DarkenOn;
            float _Refraction, _Depth, _Dispersion, _LightIntensity, _LightAngle, _RimWidth;
            float _MRSheen;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.world = v.vertex;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.screenPos = ComputeScreenPos(o.pos);
                o.color = v.color;
                o.uv0 = v.uv0;
                o.uv1 = v.uv1;
                o.uv2 = v.uv2;
                o.uv3 = v.uv3;
                return o;
            }

            float3 SampleBlur(float2 uv, float2 jx, float2 jy, float sigmaPx, float lod)
            {
                float3 acc = 0;
                float wsum = 0;
                [unroll] for (int y = -2; y <= 2; y++)
                {
                    [unroll] for (int x = -2; x <= 2; x++)
                    {
                        float w = exp(-(x * x + y * y) * 0.5);
                        float2 o = (jx * x + jy * y) * sigmaPx;
                        acc += w * tex2Dlod(_GlassBackdropTex, float4(uv + o, 0, lod)).rgb;
                        wsum += w;
                    }
                }
                return acc / wsum;
            }

            float3 ColorBurn(float3 b, float3 s)
            {
                float3 r = 1.0 - min(1.0, (1.0 - b) / max(s, 1e-4));
                return b >= 0.9999 ? 1.0 : (s <= 0.0001 ? 0.0 : r);
            }

            float4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 p = i.uv0.xy;
            #ifdef _GLASS_BLOB
                // Bounding box of both shapes (for the vertical sheen).
                float2 bbMin = min(i.uv0.zw - i.uv1.xy, i.uv2.xy - i.uv2.zw);
                float2 bbMax = max(i.uv0.zw + i.uv1.xy, i.uv2.xy + i.uv2.zw);
                float2 hb = (bbMax - bbMin) * 0.5;
                float2 pc = p - (bbMin + bbMax) * 0.5;
            #else
                float2 hb = i.uv1.xy;
                float2 pc = p;
            #endif

                float2 dpx = ddx(p);
                float2 dpy = ddy(p);
                float unitsPerPx = max(0.5 * (length(dpx) + length(dpy)), 1e-5);
                float aa = unitsPerPx;

                float d = SceneSD(p, i.uv0, i.uv1, i.uv2, i.uv3);
                float cov = saturate(0.5 - d / aa);
                float inside = max(-d, 0.0);

                float2 g = float2(SceneSD(p + float2(0.5, 0), i.uv0, i.uv1, i.uv2, i.uv3) - SceneSD(p - float2(0.5, 0), i.uv0, i.uv1, i.uv2, i.uv3),
                                  SceneSD(p + float2(0, 0.5), i.uv0, i.uv1, i.uv2, i.uv3) - SceneSD(p - float2(0, 0.5), i.uv0, i.uv1, i.uv2, i.uv3));
                float2 nrm = g / max(length(g), 1e-5); // outward normal in canvas space (y up)

                float3 col;
                float alpha;
                if (_GlassBackdropValid > 0.5)
                {
                    float2 suv = i.screenPos.xy / i.screenPos.w;
                    float2 jx = ddx(suv); // uv change per screen pixel in x
                    float2 jy = ddy(suv);

                    // Canvas-space vector -> screen pixels (invert the 2x2 jacobian of p).
                    float det = dpx.x * dpy.y - dpx.y * dpy.x;
                    det = abs(det) < 1e-8 ? 1e-8 : det;

                    float depth = max(_Depth, 1e-3);
                    float t = saturate(1.0 - inside / depth);
                    float bend = t * t * _Refraction * depth;
                    float2 offC = -nrm * bend;
                    float2 sp = float2(offC.x * dpy.y - offC.y * dpy.x, dpx.x * offC.y - dpx.y * offC.x) / det;
                    float2 duv = jx * sp.x + jy * sp.y;

                    float sigmaPx = (_BlurRadius * 0.5) / unitsPerPx;
                    float lod = log2(max(sigmaPx * 0.5, 1.0));
                    sigmaPx = max(sigmaPx, 0.0);

                    float3 b;
                    if (_Dispersion > 0.001)
                    {
                        float k = _Dispersion * 0.12;
                        b.r = SampleBlur(suv + duv * (1.0 + k), jx, jy, sigmaPx, lod).r;
                        b.g = SampleBlur(suv + duv, jx, jy, sigmaPx, lod).g;
                        b.b = SampleBlur(suv + duv * (1.0 - k), jx, jy, sigmaPx, lod).b;
                    }
                    else
                    {
                        b = SampleBlur(suv + duv, jx, jy, sigmaPx, lod);
                    }

                    #ifdef UNITY_COLORSPACE_GAMMA
                    float3 s = saturate(b);
                    #else
                    float3 s = FigmaLinearToSRGB(saturate(b));
                    #endif
                    s = lerp(s, _UnderTint.rgb, _UnderTint.a);
                    s = lerp(s, _FillColor.rgb, _FillColor.a);
                    if (_BurnOn > 0.5) s = ColorBurn(s, _BurnColor.rgb);
                    if (_DarkenOn > 0.5) s = min(s, _DarkenColor.rgb);
                    col = s;
                    alpha = 1.0;
                }
                else
                {
                    // Passthrough cannot be sampled: see-through tinted glass with a soft sheen
                    // (lighter towards the top) so it still reads as a glass slab over the real world.
                #ifdef _GLASS_BLOB
                    col = i.color.rgb;
                    alpha = 1.0; // vertex alpha (tint opacity x fade) is applied below
                #else
                    col = _MRColor.rgb;
                    alpha = _MRColor.a;
                #endif
                    float sheen = _MRSheen * saturate((pc.y + hb.y) / max(2.0 * hb.y, 1e-4));
                    col = lerp(col, 1.0, sheen);
                    alpha = lerp(alpha, 1.0, sheen * 0.35);
                }

                // Specular rim, strongest on edges facing the light direction and its opposite.
                float ang = radians(_LightAngle);
                float2 ld = normalize(float2(-cos(ang), -sin(ang)));
                float rim = saturate(1.0 - inside / max(_RimWidth, 1e-3));
                float facing = abs(dot(nrm, ld));
                float rimAmt = _LightIntensity * rim * lerp(0.15, 1.0, facing * facing) * 0.55;
                col = lerp(col, 1.0, rimAmt);
                alpha = lerp(alpha, 1.0, rimAmt * (1.0 - alpha));

                alpha *= cov * i.color.a; // vertex alpha: CanvasGroup / fade animations
                #ifdef UNITY_UI_CLIP_RECT
                alpha *= UnityGet2DClipping(i.world.xy, _ClipRect);
                #endif
                return float4(FigmaOutputColor(col) * alpha, alpha);
            }
            ENDCG
        }
    }
}
