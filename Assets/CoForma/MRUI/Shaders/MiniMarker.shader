// Glassy marker for the user's avatar inside the 3D miniature (head pearl + view cone).
// Unlit, fake top light + fresnel rim, alpha blended. Two passes: the part hidden behind the miniature's walls /
// roof is drawn faintly (ZTest Greater, _HiddenAlpha), the visible part normally, so the marker never gets lost but
// still reads as in front of / behind the building. Single-pass instanced / multiview ready.
Shader "CoForma/MiniMarker"
{
    Properties
    {
        _Color ("Colour (sRGB, alpha = body opacity)", Color) = (0.55, 0.78, 1, 0.55)
        _RimColor ("Rim colour", Color) = (1, 1, 1, 0.9)
        _RimPower ("Rim power", Range(0.5, 8)) = 2.5
        _Shade ("Top-light shading", Range(0, 1)) = 0.35
        _HiddenAlpha ("Opacity where hidden by the model", Range(0, 1)) = 0.3
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        ZWrite Off
        Cull [_Cull]
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

        Pass
        {
            Name "MarkerHidden"
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZTest Greater
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Color, _RimColor;
            half _RimPower, _Shade, _HiddenAlpha;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 n : TEXCOORD0;
                float3 v : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata i)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 w = mul(unity_ObjectToWorld, i.vertex).xyz;
                o.pos = UnityWorldToClipPos(w);
                o.n = UnityObjectToWorldNormal(i.normal);
                o.v = _WorldSpaceCameraPos - w;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 n = normalize(i.n);
                float3 v = normalize(i.v);
                half top = saturate(n.y * 0.5 + 0.5);
                half rim = pow(1 - saturate(abs(dot(n, v))), _RimPower);
                fixed3 c = _Color.rgb * lerp(1 - _Shade, 1, top);
                c = lerp(c, _RimColor.rgb, rim * _RimColor.a);
                half a = saturate(_Color.a + rim * _RimColor.a * (1 - _Color.a));
                return fixed4(c, a * _HiddenAlpha);
            }
            ENDCG
        }

        Pass
        {
            Name "Marker"
            Tags { "LightMode"="UniversalForward" }
            ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Color, _RimColor;
            half _RimPower, _Shade, _HiddenAlpha;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 n : TEXCOORD0;
                float3 v : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata i)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 w = mul(unity_ObjectToWorld, i.vertex).xyz;
                o.pos = UnityWorldToClipPos(w);
                o.n = UnityObjectToWorldNormal(i.normal);
                o.v = _WorldSpaceCameraPos - w;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 n = normalize(i.n);
                float3 v = normalize(i.v);
                half top = saturate(n.y * 0.5 + 0.5);
                half rim = pow(1 - saturate(abs(dot(n, v))), _RimPower);
                fixed3 c = _Color.rgb * lerp(1 - _Shade, 1, top);
                c = lerp(c, _RimColor.rgb, rim * _RimColor.a);
                half a = saturate(_Color.a + rim * _RimColor.a * (1 - _Color.a));
                return fixed4(c, a);
            }
            ENDCG
        }
    }
}
