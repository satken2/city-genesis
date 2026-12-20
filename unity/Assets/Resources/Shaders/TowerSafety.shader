Shader "CityGenesis/TowerSafety"
{
    Properties
    {
        [MainColor] _BaseColor("Tint", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Shaders/RendererFade.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
            CBUFFER_END

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 light : TEXCOORD1;
                float3 world : TEXCOORD2;
            };

            Varyings Vert(float3 position : POSITION, float3 normal : NORMAL, float2 uv : TEXCOORD0)
            {
                Varyings o;
                o.world = TransformObjectToWorld(position);
                o.clip = TransformWorldToHClip(o.world);
                o.uv = uv;
                half3 n = TransformObjectToWorldNormal(normal);
                Light sun = GetMainLight();
                o.light = SampleSH(n) + sun.color * (.15h + .55h * saturate(dot(n, sun.direction)));
                return o;
            }

            // 画素より細い糸は面積率へ近づけ、移動中の網目のちらつきを抑える。
            float Thread(float phase, float width)
            {
                float pixel = max(fwidth(phase), .0001);
                float d = abs(frac(phase + .5) - .5);
                float coverage = min(width / pixel, saturate((.5 * (width + pixel) - d) / pixel));
                return lerp(coverage, width, smoothstep(.3, 1, pixel));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                RendererFadeClip(input.clip);
                // U は支柱の間隔。V はネットでは下からの階数を負で、手すりでは高さを 0～1 で渡す。
                float u = input.uv.x, v = input.uv.y;
                half post = Thread(u, .032);
                half3 steel = half3(.125, .145, .155);
                half3 yellow = half3(.96, .41, .042);
                half3 color;
                half alpha;
                if (v < 0)
                {
                    half wire = max(Thread(u * 18, .24), Thread(v * 28, .24));
                    half hem = Thread(v + .038, .052);
                    half brace = Thread(u + v, .032);
                    half support = max(post, brace * .8);
                    color = lerp(half3(.018, .245, .20), steel, support);
                    color = lerp(color, yellow, hem);
                    alpha = max(.31 + .57 * wire, max(hem, support));
                }
                else
                {
                    half rail = Thread(v * 2 - .90, .10);
                    color = lerp(steel, yellow, rail);
                    alpha = max(post, rail);
                }
                half fog = InitializeInputDataFog(float4(input.world, 1), 0);
                return half4(MixFog(color * input.light * _BaseColor.rgb, fog), alpha * _BaseColor.a);
            }
            ENDHLSL
        }
    }
}
