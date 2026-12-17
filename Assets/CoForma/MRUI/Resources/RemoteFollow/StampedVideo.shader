Shader "CoForma/StampedVideo"
{
    Properties { _MainTex ("Camera", 2D) = "white" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _ViewScale;
            float _Inset;
            float _Word;

            float4 frag(v2f_img i) : SV_Target
            {
                float2 uv = i.uv;
                if (uv.y < _Inset)
                {
                    // Two copies, with opposite brightness in each pair of cells.
                    int cell = min(63, (int)(uv.x * 64));
                    int bitValue = (((int)_Word >> ((cell / 2) % 16)) & 1) ^ (cell & 1);
                    float v = _Word < 0 ? 0 : bitValue;
                    return float4(v, v, v, 1);
                }
                uv.y = (uv.y - _Inset) / (1 - _Inset);
                return tex2D(_MainTex, (uv - .5) * _ViewScale.xy + .5);
            }
            ENDCG
        }
    }
}
