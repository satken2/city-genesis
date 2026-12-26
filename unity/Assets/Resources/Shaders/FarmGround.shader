Shader "CityGenesis/FarmGround"
{
    Properties
    {
        [MainTexture] _BaseMap("Crop", 2D) = "white" {}
        [MainColor] _BaseColor("Tint", Color) = (1,1,1,1)
        [NoScaleOffset] _DirtDetailMap("Soil", 2D) = "gray" {}
        [NoScaleOffset] _GrassMap("Grass", 2D) = "white" {}
        _Yard("Working yard", Float) = 0
        _Pitch("Row pitch", Float) = 1
        _Range("Plant distance", Float) = 0
        [HideInInspector] _Cull("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        HLSLINCLUDE
        #pragma target 3.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Assets/Shaders/Foliage.hlsl"
        #include "Assets/Shaders/RendererFade.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_DirtDetailMap); SAMPLER(sampler_DirtDetailMap);
        TEXTURE2D(_GrassMap); SAMPLER(sampler_GrassMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            float _Pitch, _Range, _Yard;
        CBUFFER_END
        struct Attributes
        {
            float3 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;
            float edge : TEXCOORD1;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            half3 normalWS : TEXCOORD1;
            float2 uv : TEXCOORD2;
            float edge : TEXCOORD3;
        };
        Varyings Vert(Attributes v)
        {
            UNITY_SETUP_INSTANCE_ID(v);
            Varyings o;
            o.positionWS = TransformObjectToWorld(v.positionOS);
            o.positionCS = TransformWorldToHClip(o.positionWS);
            o.normalWS = TransformObjectToWorldNormal(v.normalOS);
            o.uv = v.uv;
            o.edge = v.edge;
            return o;
        }

        // 同じ場所に草のまとまりを残し、縁ではそのまま地形を見せる。深度・法線も同じ輪郭で抜く。
        float2 GroundClip(Varyings i)
        {
            RendererFadeClip(i.positionCS);
            float2 p = i.positionWS.xz;
            float2 q = float2(.8 * p.x + .6 * p.y, .8 * p.y - .6 * p.x);
            float patches = SnowNoise(q * .14) + .67 * SnowNoise(p * .41 + 32) + .36 * SnowNoise(q * 1.24);
            float clods = SAMPLE_TEXTURE2D(_DirtDetailMap, sampler_DirtDetailMap, p * .95).b - .5;
            patches += clods * .48 + SnowNoise(p * 3.5) * .21;
            float limit = lerp(.15, .94, _Yard) + patches * lerp(.46, 2.18, _Yard);
            float margin = i.edge - max(.06 + clods * .09, limit);
            clip(margin);
            return float2(margin, patches);
        }
        half4 Depth(Varyings i) : SV_Target { GroundClip(i); return 0; }
        half4 Normals(Varyings i) : SV_Target { GroundClip(i); return half4(normalize(i.normalWS), 0); }
        ENDHLSL

        Pass
        {
            Name "ForwardLit" Tags { "LightMode"="UniversalForwardOnly" }
            Offset -1, -1
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            half4 Frag(Varyings i) : SV_Target
            {
                float2 cover = GroundClip(i);
                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, TRANSFORM_TEX(i.uv, _BaseMap)).rgb * _BaseColor.rgb;
                float2 p = i.positionWS.xz;
                half snow = SnowCoverage(i.positionWS, normalize(i.normalWS).y, .93h);
                // 立体の株を描くときだけ、近くの作付けの絵を畝の土に替える。
                if (_Range > 0)
                {
                    float range = distance(i.positionWS, GetCameraPositionWS()) / _Range;
                    float2 dx = ddx(p), dy = ddy(p);
                    float2 across = normalize(float3(ddy(i.uv.y) * dx - ddx(i.uv.y) * dy, 1e-10)).xy;
                    half3 detail = SAMPLE_TEXTURE2D(_DirtDetailMap, sampler_DirtDetailMap, p * .53).rgb - .5;
                    half3 grit = SAMPLE_TEXTURE2D(_DirtDetailMap, sampler_DirtDetailMap, p.yx * 1.62).rgb - .5;
                    float dust = FoliageNoise(float3(p * 1.47, 2)) - .5;
                    float grain = detail.b + grit.b * .66 + dust * .43;
                    float phase = (i.uv.x / _Pitch + grain * .053 + dust * .095) * TWO_PI;
                    float furrow = smoothstep(.10, 1, cos(phase));
                    float amount = 1 - smoothstep(.24, .86, range + grain * .16);
                    half3 soil = lerp(half3(.173,.088,.039), half3(.062,.031,.017), furrow);
                    soil *= clamp(.91 + grain * 1.68 + dust * .64, .27, 1.8);
                    soil *= 1 + .44 * (1 - smoothstep(.05,.48,i.edge));
                    albedo = lerp(albedo, soil, amount);
                    i.normalWS.xz += (detail.xy * .88 + grit.xy * .55 - across * sin(phase) * .38) * amount;
                }
                // 作付けの中は畝を通し、作業場では通路の内側にも草をまばらに残す。
                half3 grass = SAMPLE_TEXTURE2D(_GrassMap, sampler_GrassMap, p * .24).rgb;
                float verge = 1 - smoothstep(0, lerp(1.65, 2.9, _Yard), cover.x);
                float growth = smoothstep(.03, .31, cover.y + verge * .46);
                float weight = lerp(verge * (.31 + .66 * growth), .12 + .86 * growth, _Yard);
                grass *= lerp(half3(.63,.54,.34), half3(.79,.75,.46), saturate(.5 + cover.y));
                albedo *= 1 - cover.y * lerp(.25, .70, _Yard);
                albedo = lerp(albedo, grass, weight);
                albedo = lerp(albedo, SnowAlbedo, snow);
                InputData data = FoliageInputData(i.positionWS, i.normalWS, i.positionCS);
                half3 color = FoliageLit(data, albedo, .12, 0);
                return half4(MixFog(color, InitializeInputDataFog(float4(i.positionWS, 1), 0)), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode"="DepthOnly" } ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Depth
            #pragma multi_compile_instancing
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals" Tags { "LightMode"="DepthNormalsOnly" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Normals
            #pragma multi_compile_instancing
            ENDHLSL
        }
    }
}
