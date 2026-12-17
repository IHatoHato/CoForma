Shader "CoForma/RemoteOffice"
{
    Properties
    {
        _WimRoom ("WIM office panorama", Cube) = "black" {}
        _WimFocus ("WIM transition", Range(0,1)) = 0
        _Lighting ("Baked illumination", 2D) = "white" {}
        _Grain ("Material detail", 2D) = "gray" {}
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry+490" "DisableBatching"="True" }
        Pass
        {
            Cull Off
            ZTest LEqual
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURECUBE(_WimRoom);
            SAMPLER(sampler_WimRoom);
            float4x4 _CaptureVP;
            float4 _CaptureEye;
            float4 _WimOrigin;
            half _WimFocus;
            TEXTURE2D(_Lighting);
            SAMPLER(sampler_Lighting);
            TEXTURE2D(_Grain);
            SAMPLER(sampler_Grain);
            struct Input
            {
                float4 position : POSITION;
                half3 normal : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Output
            {
                float4 clip : SV_POSITION;
                float3 p : TEXCOORD0;
                half4 color : TEXCOORD1;
                half3 normal : TEXCOORD2;
                float2 uv : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Output vert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.clip = _CaptureEye.w > .5 ? mul(_CaptureVP, v.position) : TransformObjectToHClip(v.position.xyz);
                o.p = v.position.xyz;
                o.normal = v.normal;
                o.color = half4(v.color.rgb*v.color.rgb,v.color.a*255);
                o.uv = v.uv;
                return o;
            }

            half3 grain(float2 uv)
            {
                return SAMPLE_TEXTURE2D(_Grain,sampler_Grain,uv).rgb;
            }

            half3 exterior(float3 p,half3 n,half3 c,int surface,float3 eye)
            {
                float3 ray = normalize(p-eye);
                half cloud = grain(ray.xy*.73+ray.z*.33).b;
                half3 haze = half3(.84,.865,.89);
                half3 sky = lerp(haze,half3(.12,.39,.74),smoothstep(-.08,.56,ray.y));
                sky = lerp(sky,half3(1,.99,.97),smoothstep(.52,.78,cloud)*.72);
                if(surface==8) return sky*1.19;

                // Recessed windows with alternating blinds, tinted panes and floor bands.
                float2 face = float2(abs(n.x)>.5?p.z:p.x,p.y);
                float variation = frac(dot(c,half3(3.71,5.8,1.69)));
                float2 cell = face*float2(2.6+variation*1.6,1.52+variation*.41);
                float2 f = abs(frac(cell)-.5);
                float mask = (1-smoothstep(.37,.436,f.x))*(1-smoothstep(.263,.33,f.y));
                half random = frac(dot(floor(cell),float2(.3781,.7163))+floor(p.z)*.214);
                half3 glass = lerp(half3(.051,.101,.138),sky*.62,random*.68+.12);
                glass = lerp(glass,half3(.93,.78,.52),step(.925,random)*.51);
                float panes = (1-smoothstep(.443,.49,f.x))*(1-smoothstep(.408,.49,f.y));
                mask = lerp(mask,panes,step(.54,variation));
                c = lerp(c*(.84+.3*n.x),glass,mask*(1-abs(n.y)));
                c *= 1-.19*step(.428,f.y)*(1-abs(n.y));
                return lerp(c,haze,saturate(.053+.017*(p.z-5)-p.y*.017));
            }

            half4 shadeOffice(Output i, float3 eye)
            {
                float3 p = i.p;
                half3 n = normalize(i.normal);
                half3 c = i.color.rgb;
                int surface = (int)(i.color.a+.5);
                if(surface==7 || surface==8) return half4(exterior(p,n,c,surface,eye),1);
                if(surface==4)
                {
                    if(p.x>3.6 && p.y<2)
                    {
                        half shade=.65+.22*grain(2*p.xy).g+.3*saturate(1-abs(p.y-1.55)*5);
                        return half4(c*half3(1.24,1.02,.82)*shade,1);
                    }
                    return half4(c*half3(1.67,1.34,1.07),1);
                }
                half3 light = SAMPLE_TEXTURE2D(_Lighting,sampler_Lighting,i.uv).rgb;
                float2 uv = abs(n.y)>.56 ? p.xz : abs(n.z)>.65 ? p.xy : p.zy;
                half gloss=.018;
                if(surface==1 || surface==9)
                {
                    float seed=0;
                    if(surface==9)
                    {
                        float plank=floor(p.z*5.25);
                        float2 coord=float2(p.x*.49+plank*.382,p.z*5.25);
                        float2 gap=abs(frac(coord)-.5);
                        seed=frac(plank*.721+floor(coord.x)*.343);
                        c*=.84+.21*seed;
                        float2 aa=max(fwidth(coord),.001);
                        float2 seam=smoothstep(.5-aa-float2(.001,.006),.5+aa,gap);
                        c*=1-.52*max(seam.x,seam.y);
                    }
                    else if(abs(p.x)>4.15 && abs(n.y)<.6) uv=uv.yx;
                    float2 wood=uv*float2(.62,1.21)+seed;
                    half tone=grain(wood).r*.77+grain(wood*float2(1.3,3.4)).r*.23;
                    c*=1+(tone-.56)*half3(.91,1.18,1.36);
                    gloss=.052;
                }
                else if(surface==2)
                {
                    c*=.72+.42*grain(uv*3.6).g+.12*grain(uv*.72).b;
                }
                else if(surface==3) gloss=.23;
                else if(surface==6) gloss=.15;
                else if(surface==5) c*=.84+.39*grain(uv*3).b;
                else c*=.95+.1*grain(uv*1.5).g;

                // All illumination is evaluated in the room frame, even after recentering.
                half3 sun=half3(-.311,.516,.798);
                half ndl=saturate(dot(n,sun));
                half ao=light.g;
                half3 bounce=half3(.52,.47,.42)*(.49+.51*ao)*(.96+.19*n.y);
                half3 daylight=half3(.61,.77,.94)*(light.b+.045)*(.7+.3*ao);
                half3 lighting=(bounce+daylight)*(.27+.73*ao)+half3(1.49,1.28,.95)*ndl*light.r;
                float3 lamp=p-float3(-.72,1.09,1.25);
                float3 standing=p-float3(4.02,1.56,1.49);
                lighting+=half3(1,.64,.29)*(.137*saturate(-lamp.y*5)/(.042+dot(lamp,lamp))+
                    .345/(.16+dot(standing,standing)));
                float3 view=normalize(eye-p);
                half3 refl=reflect(-view,n);
                half highlight=pow(saturate(dot(refl,sun)),48)*light.r;
                half window=smoothstep(.48,.93,refl.z)*smoothstep(-.08,.18,refl.y);
                half edge=pow(1-saturate(dot(view,n)),4);
                half3 result=c*lighting+gloss*(highlight+window*(.41+edge)+edge*.24)*ao;
                return half4(result,1);
            }
            half4 softBackground(float3 ray)
            {
                // Filter across cube edges in direction space. Reduce glare from the
                // windows more than the furniture to keep dark WIM details legible.
                float3 d = normalize(ray);
                float3 t = normalize(cross(abs(d.y) < .95 ? float3(0,1,0) : float3(1,0,0), d)) * .016;
                float3 b = cross(d,t);
                half4 c = SAMPLE_TEXTURECUBE_LOD(_WimRoom,sampler_WimRoom,d+t,1.05);
                c += SAMPLE_TEXTURECUBE_LOD(_WimRoom,sampler_WimRoom,d-t,1.05);
                c += SAMPLE_TEXTURECUBE_LOD(_WimRoom,sampler_WimRoom,d+b,1.05);
                c += SAMPLE_TEXTURECUBE_LOD(_WimRoom,sampler_WimRoom,d-b,1.05);
                c *= .25;
                half luma = dot(c.rgb,half3(.213,.715,.072));
                return half4(lerp(c.rgb,luma.xxx,.24) * (.245 / (1 + 1.45*luma)), c.a);
            }

            half4 frag(Output i, out float depth : SV_Depth) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // Keep the real stereo projection and near clipping. Encode only the
                // stored depth in the far end of the buffer. The monotonic mapping
                // keeps furniture sorted without clearing either XR eye attachment.
                bool baking = _CaptureEye.w > .5;
                float3 eye = baking ? _CaptureEye.xyz : TransformWorldToObject(GetCameraPositionWS());
                float eyeDepth = length(i.p - eye);
                float band = (baking ? .05 : _ProjectionParams.y) / (64.0 + 64.0 * eyeDepth);
                #if UNITY_REVERSED_Z
                    depth = band;
                #else
                    depth = 1.0 - band;
                #endif
                if (baking || _WimFocus <= 0) return shadeOffice(i,eye);
                half4 blurred = softBackground(i.p - _WimOrigin.xyz);
                if (_WimOrigin.w == 0 || blurred.a < .5)
                    return half4(shadeOffice(i,eye).rgb * lerp(1,.167,_WimFocus),1);
                if (_WimFocus >= 1) return half4(blurred.rgb,1);
                return half4(lerp(shadeOffice(i,eye).rgb,blurred.rgb,_WimFocus),1);
            }
            ENDHLSL
        }
    }
}
