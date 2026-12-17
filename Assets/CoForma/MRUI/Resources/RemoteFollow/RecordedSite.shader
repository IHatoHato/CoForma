Shader "CoForma/RecordedSite"
{
    Properties
    {
        _MainTex ("Recorded frames", 2D) = "white" {}
        _MixedOpacity ("Passthrough video opacity", Float) = -1
        _Poster ("Surround", 2D) = "gray" {}
        _VideoView ("Physical size, distance and WIM focus", Vector) = (8.59,4.87,5.5,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-500" "DisableBatching"="True" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest LEqual
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4 _VideoView;
            float _MixedOpacity;
            TEXTURE2D(_Poster);
            SAMPLER(sampler_Poster);
            float4 _MainTex_TexelSize;
            struct Input { float3 position : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output
            {
                float4 clip : SV_POSITION;
                float3 ray : TEXCOORD0;
                float3 eye : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Output vert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float2 ndc = v.position.xy;
                o.clip = float4(ndc, UNITY_RAW_FAR_CLIP_VALUE, 1);
                // Unproject each eye separately, including its off-axis frustum and render-target flip.
                float2 slope = (ndc + float2(UNITY_MATRIX_P._m02, UNITY_MATRIX_P._m12))
                             / float2(UNITY_MATRIX_P._m00, UNITY_MATRIX_P._m11);
                float3 worldRay = mul((float3x3)UNITY_MATRIX_I_V, float3(slope, -1));
                o.ray = TransformWorldToObjectDir(worldRay, false);
                o.eye = TransformWorldToObject(GetCameraPositionWS());
                return o;
            }
            half4 frag(Output i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 d = normalize(i.ray);
                float depth = _VideoView.z - i.eye.z;
                float2 hit = i.eye.xy + d.xy * (depth / max(.001, d.z));
                float2 edge = abs(hit) - .5 * _VideoView.xy;
                float outside = smoothstep(-.065, .004, max(edge.x, edge.y) / _VideoView.z);
                outside = max(outside, 1 - step(.001, min(d.z, depth)));
                float2 uv = saturate(.5 + hit / _VideoView.xy);
                half3 color = SAMPLE_TEXTURE2D_LOD(_MainTex,sampler_MainTex,uv,0).rgb;
                if (_MixedOpacity >= 0)
                {
                    // Preserve peripheral and floor visibility even at maximum zoom.
                    float2 slope = abs(d.xy) / max(.001, d.z);
                    float2 fade = smoothstep(float2(.64, .34), float2(.78, .44), slope);
                    half alpha = (1 - outside) * (1 - max(fade.x, fade.y)) * _MixedOpacity;
                    alpha *= 1 - .65 * _VideoView.w;
                    return half4(color * alpha, alpha);
                }
                if (outside > 0)
                {
                    float2 ambientUV = clamp(.5 + d.xy * _VideoView.z / _VideoView.xy, .09, .91);
                    half3 glow = SAMPLE_TEXTURE2D_LOD(_Poster,sampler_Poster,ambientUV,5.5).rgb;
                    half3 surround = lerp(half3(.014,.018,.023), glow, smoothstep(-.33,.87,d.z) * .72);
                    color = lerp(color, surround, outside);
                }
                if (_VideoView.w > 0)
                {
                    float2 offset = _MainTex_TexelSize.xy * 1.4;
                    float2 crossOffset = float2(offset.x, -offset.y);
                    half3 soft = SAMPLE_TEXTURE2D_LOD(_MainTex,sampler_MainTex,uv + offset,0).rgb
                               + SAMPLE_TEXTURE2D_LOD(_MainTex,sampler_MainTex,uv - offset,0).rgb
                               + SAMPLE_TEXTURE2D_LOD(_MainTex,sampler_MainTex,uv + crossOffset,0).rgb
                               + SAMPLE_TEXTURE2D_LOD(_MainTex,sampler_MainTex,uv - crossOffset,0).rgb;
                    half3 focused = lerp((color + soft) * .09, color * .45, outside);
                    color = lerp(color, focused, _VideoView.w);
                }
                return half4(color,1);
            }
            ENDHLSL
        }
    }
}
