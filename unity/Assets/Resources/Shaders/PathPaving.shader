// 石畳と線路の色・凹凸はワールドXZへ投影し、パーツが伸縮しても粒の寸法を保つ。
// _ALONG_PATH はメッシュの UV と接線を使い、道路の向きに沿って敷く舗装に使う。
Shader "Custom/PathPaving"
{
    Properties
    {
        [MainTexture] _BaseMap("Stone Color (tiling per metre)", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        [Normal] _BumpMap("Normal", 2D) = "bump" {}
        _BumpScale("Normal Strength", Float) = 0.65
        _Smoothness("Smoothness", Range(0,1)) = 0.15
        _Metallic("Metallic", Range(0,1)) = 0
        [KeywordEnum(None, Ballast, Sleeper)] _Track("Track surface", Float) = 0
        [NoScaleOffset] _DirtDetailMap("Soil and dust", 2D) = "gray" {}
        [NoScaleOffset] _ReliefMap("Ballast height near the camera", 2D) = "white" {}
        [HideInInspector] _SrcBlend("Source blend", Float) = 1
        [HideInInspector] _DstBlend("Destination blend", Float) = 0
        [HideInInspector] _Cull("Cull", Float) = 2
        [HideInInspector] _ZWrite("ZWrite", Float) = 1
        [HideInInspector] _Cutoff("Cutoff", Float) = 0.5
        [HideInInspector] _Surface("Surface", Float) = 0
        [HideInInspector] _EmissionColor("Emission", Color) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        HLSLINCLUDE
        // 接線も投影方向に揃え、曲線や回転した道路でも法線マップの向きを維持する。
        half4 PavingTangent(half3 n)
        {
            float3 axis = abs(n.x) < .95 ? float3(1,0,0) : float3(0,0,1);
            return half4(normalize(axis - n * dot(axis,n)), -1);
        }
        ENDHLSL
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Blend [_SrcBlend] [_DstBlend], One OneMinusSrcAlpha
            ZWrite On
            Cull Back
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex PavingVertex
            #pragma fragment PavingFragment
            #pragma shader_feature_local _ _TRACK_NONE _TRACK_BALLAST _TRACK_SLEEPER
            #pragma shader_feature_local_vertex _ALONG_PATH
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #define _NORMALMAP 1
            #define CITY_ROAD_SNOW true
            #include "Assets/Shaders/SnowLitForwardPass.hlsl"
            Varyings PavingVertex(Attributes input, float4 tile : COLOR)
            {
                Varyings output = LitPassVertex(input);
            #if defined(_TRACK_BALLAST) || defined(_TRACK_SLEEPER)
                // RoadPath が変形前に記録した横位置(m)とタイル内の位置。頂点色の8ビット量子化を許容する。
                output.uv = abs(tile.b - .5) < .01 ? float2((tile.r - .5) * 8, tile.g) : float2(0, -1);
            #elif !defined(_ALONG_PATH)
                output.uv = TransformObjectToWorld(input.positionOS.xyz).xz * _BaseMap_ST.xy + _BaseMap_ST.zw;
            #endif
            #if !defined(_ALONG_PATH)
                output.tangentWS = PavingTangent(output.normalWS);
            #endif
                return output;
            }

            #if defined(_TRACK_BALLAST) || defined(_TRACK_SLEEPER)
            TEXTURE2D(_DirtDetailMap);
            SAMPLER(sampler_DirtDetailMap);

            #if defined(_TRACK_BALLAST)
            #include "Assets/Shaders/RoadRelief.hlsl"
            TEXTURE2D(_ReliefMap);          // The stones of _BaseMap: 0 at the lowest gap, 1 at the highest corner.

            // Within walking distance, follow the view ray along the height of the stones so near ones hide those behind. Color and normals stay the same pictures.
            void BallastRelief(float2 p, float3 positionWS, half3 normalWS, inout SurfaceData surface)
            {
                static const float Depth = .030;
                float2 dx = ddx(p) * _BaseMap_ST.xy, dy = ddy(p) * _BaseMap_ST.xy;
                float range = distance(positionWS, GetCameraPositionWS());
                UNITY_BRANCH if (range < ReliefNear)
                {
                    float3 eye = GetWorldSpaceNormalizeViewDir(positionWS);
                    float3 view = float3(eye.x, eye.z, dot(eye, normalWS));
                    float depth = Depth * (1 - smoothstep(ReliefNear * .6, ReliefNear, range));
                    float2 q = p;
                    RELIEF_PARALLAX(q, view, depth, SAMPLE_TEXTURE2D_GRAD(_ReliefMap, sampler_BaseMap, q * _BaseMap_ST.xy + _BaseMap_ST.zw, dx, dy).r)
                    float2 uv = q * _BaseMap_ST.xy + _BaseMap_ST.zw;
                    surface.albedo = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, uv, dx, dy).rgb * _BaseColor.rgb;
                    surface.normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BumpMap, sampler_BumpMap, uv, dx, dy), _BumpScale);
                }
            }
            #endif

            void TrackSurface(float2 p, float2 track, half up, inout SurfaceData surface)
            {
                float3 grain = SAMPLE_TEXTURE2D(_DirtDetailMap, sampler_DirtDetailMap, p * .5).rgb - .5;
                float grit = grain.b;
                float scatter = SAMPLE_TEXTURE2D(_DirtDetailMap, sampler_DirtDetailMap, float2(-p.y, p.x) * .075).b - .5;
                float patch = SAMPLE_TEXTURE2D(_DirtDetailMap, sampler_DirtDetailMap, p * .0093).b - .5;
                surface.albedo *= max(.55, 1 + patch * .82 + scatter * .49 + grit * .36);
                if (track.y < 0) return;

                // レール中心は左右717.5mm。枕木はタイルの1/4と3/4にあるので、伸縮後も際の陰りが合う。
                float x = abs(track.x);
                float rail = abs(x - .7175);
                float tie = abs(frac(track.y * 2) - .5);
                float detail = 1 - smoothstep(.035, .20, fwidth(track.y) * 2);
                float dust = 1 - smoothstep(.06, .53, rail + scatter * .19 + grit * .14);
                surface.albedo *= lerp(half3(1,1,1), half3(.84,.54,.37), dust * saturate(.84 + patch + scatter));
                surface.albedo *= 1 - .42 * (1 - smoothstep(.055, .20, rail)) * detail;
            #if defined(_TRACK_SLEEPER)
                float fines = SAMPLE_TEXTURE2D(_DirtDetailMap, sampler_DirtDetailMap, p * 2.36).b - .5;
                surface.albedo *= 1 + fines * .92 - .32 * smoothstep(.11, .185, tie) * detail;
            #else
                float contact = max(tie - .18, x - 1.28);
                surface.albedo *= 1 - .58 * (1 - smoothstep(-.01, .09, contact + grit * .075)) * detail;

                // 地形は道床より先に描画される。法面に土を混ぜ、裾だけ粒ごとに下地を見せる。
                float edge = x + scatter * .73 + grit * .54 + patch * .28;
                float bank = smoothstep(2.48, 3.25, edge);
                half3 soil = half3(.107,.078,.054) * max(.35, 1 + 1.4 * scatter + 1.7 * grit);
                surface.albedo = lerp(surface.albedo, soil, bank * .78);
                surface.normalTS = lerp(surface.normalTS, half3(grain.rg, 1), bank * .9);
                surface.alpha = 1 - saturate(up * 2) * smoothstep(2.80, 3.25, x) * smoothstep(2.89, 3.23, edge);
            #endif
            }
            #endif

            void PavingFragment(Varyings input, out half4 color : SV_Target0)
            {
            #if defined(_TRACK_BALLAST) || defined(_TRACK_SLEEPER)
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 p = input.positionWS.xz;
                SurfaceData surface;
                InitializeStandardLitSurfaceData(p * _BaseMap_ST.xy + _BaseMap_ST.zw, surface);
            #if defined(_TRACK_BALLAST)
                BallastRelief(p, input.positionWS, input.normalWS, surface);
            #endif
                TrackSurface(p, input.uv, input.normalWS.y, surface);

                // 斜光では手前の石が光を遮る。法線マップの光源側だけが照り続けないよう、
                // 道床面への入射角に応じて微小面の寄与を抑え、乾いた砕石と枕木は拡散光で描く。
                half incidence = saturate(dot(input.normalWS, GetMainLight().direction));
                surface.normalTS = lerp(half3(0,0,1), surface.normalTS, saturate(incidence * 2));
                InputData data;
                InitializeInputData(input, surface.normalTS, data);
                InitializeBakedGIData(input, data);
                color = UniversalFragmentBlinnPhong(data, surface);
                color.rgb = MixFog(color.rgb, data.fogCoord);
            #else
                LitPassFragment(input, color);
            #endif
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On
            Cull Back
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex PavingDepthVertex
            #pragma fragment DepthNormalsFragment
            #pragma shader_feature_local_vertex _ALONG_PATH
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #define _NORMALMAP 1
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl"
            Varyings PavingDepthVertex(Attributes input)
            {
                Varyings output = DepthNormalsVertex(input);
            #if !defined(_ALONG_PATH)
                output.uv = TransformObjectToWorld(input.positionOS.xyz).xz * _BaseMap_ST.xy + _BaseMap_ST.zw;
                output.tangentWS = PavingTangent(output.normalWS);
            #endif
                return output;
            }
            ENDHLSL
        }
    }
    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
