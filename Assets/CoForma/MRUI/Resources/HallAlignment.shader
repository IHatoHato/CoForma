Shader "Hidden/CoForma/HallAlignment"
{
    SubShader
    {
        Tags { "Queue"="Transparent-10" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            ZWrite On
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; half facing : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(p);
                o.facing = abs(dot(TransformObjectToWorldNormal(v.normalOS), GetWorldSpaceNormalizeViewDir(p)));
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                half rim = 1.0h - saturate(i.facing);
                return half4(0.035h, 0.66h + 0.32h * rim, 0.95h, 0.19h + 0.48h * rim * rim);
            }
            ENDHLSL
        }
    }
}
