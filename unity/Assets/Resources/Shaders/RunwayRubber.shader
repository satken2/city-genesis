Shader "CityGenesis/RunwayRubber"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-100" "RenderType"="Transparent" }
        Pass
        {
            Blend Zero OneMinusSrcAlpha
            ColorMask RGB
            ZWrite Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/RendererFade.hlsl"

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
            };

            Varyings Vert(float3 position : POSITION, float3 uv : TEXCOORD0)
            {
                Varyings o;
                o.world = TransformObjectToWorld(position);
                o.clip = TransformWorldToHClip(o.world);
                o.uv = uv;
                return o;
            }

            float Hash(float2 p)
            {
                float3 h = frac(p.xyx * float3(.1031, .1030, .0973));
                h += dot(h, h.yzx + 33.33);
                return frac((h.x + h.y) * h.z);
            }

            // 車輪の幅より画素が大きくなったら平均濃度に寄せる。
            float Streak(float2 p)
            {
                float2 id = floor(p);
                float2 f = frac(p);
                float a = lerp(Hash(id), Hash(id + float2(1, 0)), smoothstep(.28, .72, f.x));
                float b = lerp(Hash(id + float2(0, 1)), Hash(id + 1), smoothstep(.28, .72, f.x));
                float v = lerp(a, b, f.y * (2 - f.y));
                return lerp(v, .5, smoothstep(.55, 2.5, fwidth(p.x)));
            }

            // 左右に少しずつずれた複輪の痕。接地の瞬間から、タイヤが回り始めるまでに薄れる。
            float Skid(float2 p)
            {
                float pixel = fwidth(p.x);
                p.y += Hash(floor(p.x).xx);
                float weight = Hash(floor(p));
                float2 local = frac(p);
                float d = abs(abs(local.x - .36 - weight * .28) - .15);
                float wheels = 1 - smoothstep(.042, .095, d);
                float mark = lerp(wheels, .27, smoothstep(.04, .35, pixel));
                return mark * weight * smoothstep(.01, .04, local.y) * (1 - smoothstep(.09, .88, local.y));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                RendererFadeClip(input.clip);
                float s = input.uv.y;
                float x = input.uv.x;
                float2 p = float2(x + .23 * sin(11 * s), s) + input.uv.z * 7;
                float broad = Streak(p * float2(.56, 6));
                float narrow = Streak(float2(p.x * 3.8 + 1.8 * s, p.y * 22));
                float fine = Streak(float2(p.x * 12 - 4 * s, p.y * 39));
                // 主脚の左右の帯に、機種や進入位置の違いで広がる薄いゴムの層を重ねる。
                float main = abs(x) - 4.2;
                float tracks = .39 * exp2(-.14 * main * main) + .53 * exp2(-.013 * x * x);
                float worn = smoothstep(.095, .32, s + .19 * (broad - .5)) * (1 - smoothstep(.43, 1, s));
                float density = tracks * (.55 + .68 * broad) + .78 * (narrow - .5) + .45 * (fine - .5);
                density += .77 * Skid(p * float2(.58, 21)) + .54 * Skid(p * float2(.79, 34));
                float fade = 1 - smoothstep(8, 14.8, abs(x));
                half fog = InitializeInputDataFog(float4(input.world, 1), 0);
                half visibility = MixFogColor(half3(1,1,1), half3(0,0,0), fog).r;
                return half4(0, 0, 0, saturate(density) * worn * fade * .91 * visibility);
            }
            ENDHLSL
        }
    }
}
