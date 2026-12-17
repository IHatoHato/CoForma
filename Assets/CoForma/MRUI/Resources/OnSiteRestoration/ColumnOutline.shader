Shader "CoForma/Restoration/ColumnOutline"
{
    Properties
    {
        _OutlineColor ("Outline", Color) = (0.45, 0.9, 1, 0.95)
        _Width ("Width in pixels", Range(1, 8)) = 3
        _MidHeight ("Column midpoint", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-10" "RenderType"="Transparent" "DisableBatching"="True" }
        Pass
        {
            Cull Front
            ZTest LEqual
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _OutlineColor;
                float _Width;
                float _MidHeight;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 p = input.positionOS;
                float w = TransformObjectToHClip(p).w;
                float pixelSize = 2.0 * max(w, 0.0) / (abs(UNITY_MATRIX_P._m11) * _ScaledScreenParams.y);
                float width = min(_Width * pixelSize, 0.04);

                // Expand by position so the cap, bevel and UV seam stay welded.
                // The opaque post hides the interior of this back-facing shell.
                p.xz += p.xz * (width / max(length(p.xz), 0.0001));
                p.y += sign(p.y - _MidHeight) * width;
                output.positionCS = TransformObjectToHClip(p);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                return _OutlineColor;
            }
            ENDHLSL
        }
    }
}
