Shader "CoForma/UI/ElasticGlass"
{
    Properties { [PerRendererData] _MainTex ("Texture", 2D) = "white" {} }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off ZTest Always
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct Input { float4 pos : POSITION; float4 color : COLOR; float4 uv : TEXCOORD0; float4 surfaceXY : TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output { float4 pos : SV_POSITION; float4 color : COLOR; float2 p : TEXCOORD0; float3 markerRay : TEXCOORD1; float3 strip : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            float4 _Body, _Footer, _Ends, _Pull, _Point;
            float4x4 _WorldToMarker;
            int _UIVertexColorAlwaysGammaSpace;

            Output vert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.pos);
                o.p = v.uv.xy;
                // Homogeneous intersection of this eye's ray with the marker plane.
                // Use the rendered vertex so Canvas transforms and stereo batching agree.
                float3 p = mul(_WorldToMarker, mul(unity_ObjectToWorld, v.pos)).xyz;
                float3 eye = mul(_WorldToMarker, float4(_WorldSpaceCameraPos, 1)).xyz;
                p.xy -= _Point.xy;
                eye.xy -= _Point.xy;
                float facing = sign(eye.z);
                o.markerRay = facing * float3(eye.z * p.xy - p.z * eye.xy, eye.z - p.z);
                o.strip = float3(v.uv.w, v.surfaceXY.zw);
                o.color = v.color;
                #ifndef UNITY_COLORSPACE_GAMMA
                if (_UIVertexColorAlwaysGammaSpace != 0) o.color.rgb = GammaToLinearSpace(o.color.rgb);
                #endif
                return o;
            }

            float box(float2 p, float4 rect)
            {
                float2 d = abs(p - rect.xy) - rect.zw + 32;
                return length(max(d, 0)) + min(max(d.x, d.y), 0) - 32;
            }

            float fuse(float a, float b, float k)
            {
                float h = max(k - abs(a - b), 0) / k;
                return min(a, b) - h * h * k * .25;
            }

            float pointClearance(float3 ray)
            {
                if (ray.z <= .001) return 1;
                float2 edge = abs(ray.xy) - _Point.zw * ray.z;
                return saturate(max(edge.x, edge.y) / (4 * ray.z));
            }

            half4 frag(Output i) : SV_Target
            {
                float2 axis = _Ends.zw - _Ends.xy;
                float len = max(length(axis), .01);
                float2 tangent = axis / len;
                float t = saturate(dot(i.p - _Ends.xy, tangent) / len);
                float2 normal = float2(-tangent.y, tangent.x);
                float bow = 4 * t * (1 - t) * _Pull.x * saturate(len / 160);
                float2 spine = _Ends.xy + t * axis + normal * bow;
                float waist = pow(abs(2 * t - 1), 3);
                float neck = length(i.p - spine) - lerp(_Pull.y, 29, waist);
                float d = fuse(fuse(box(i.p, _Body), box(i.p, _Footer), 38), neck, 58);
                float2 lo = min(_Body.xy - _Body.zw, _Footer.xy - _Footer.zw);
                float2 hi = max(_Body.xy + _Body.zw, _Footer.xy + _Footer.zw);
                d = lerp(d, box(i.p, float4((lo + hi) * .5, (hi - lo) * .5)), _Pull.z);
                // Detached primitives own their coverage. A planar face can never
                // paint the other card or the rectangle enclosing both cards.
                float coverageDistance = d;
                if (i.strip.x > 2.5)
                    coverageDistance = d = (abs(i.strip.y) - 1) * i.strip.z;
                else if (i.strip.x > .5)
                {
                    coverageDistance = box(i.p, i.strip.x < 1.5 ? _Footer : _Body);
                    // Only the exposed perimeter catches light. Carry the highlight
                    // around the shoulders instead of drawing a line across the mouth.
                    float mouthInterior = saturate((1 - abs(i.strip.y)) * 5) * smoothstep(0, 10, i.strip.z);
                    d = coverageDistance - 16 * mouthInterior;
                }
                // A tilted triangle can become almost edge-on. Its screen derivatives
                // must not turn the empty mesh around the glass into a coverage fringe.
                float aa = clamp(fwidth(coverageDistance), .65, 5.0);
                float2 gradient = float2(ddx(d), ddy(d));
                clip(2.5 - coverageDistance);
                float coverage = saturate(.5 - coverageDistance / aa);
                // A narrow outer lip and a soft highlight travel along the same contour.
                float rim = saturate(1 + min(d, 0) / (2.2 + aa));
                float light = saturate(.64 + .28 * dot(normalize(gradient + 1e-5), float2(-.5,.86)));
                float height = saturate((i.p.y - lo.y) / max(1, hi.y - lo.y));
                float innerLip = saturate(1 + min(d, 0) / (7 + aa)) * (1 - rim);
                half3 frost = i.color.rgb * (lerp(.94, 1.015, height) - .045 * innerLip * (1 - light));
                half3 tint = lerp(frost, half3(1,1,1), rim * light);
                coverage *= pointClearance(i.markerRay);
                half opacity = coverage * saturate(i.color.a + rim * .09 * i.color.a);
                return half4(tint * opacity, opacity);
            }
            ENDCG
        }
    }
}
