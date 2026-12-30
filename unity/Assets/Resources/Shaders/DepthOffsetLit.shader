// URP Lit シェーダーをベースに、深度オフセットを追加したバリアント。
// ForwardLit / GBuffer の両パスに "Offset -1, -1" を付与し、
// このシェーダーを使うオブジェクトを同一深度の地形よりも手前(カメラ側)に描画する。
//
// 用途: 海面など地形の標高0と同じワールドYに貼る平面オブジェクトのほか、
//   建物・道路のメッシュにも Utils.ApplyDepthOffsetShader が実行時に一括適用する
//   (PBRライティングを保ったままZ-fightingを防ぐため)。
//   - 地形シェーダー (Custom/DepthOffsetTerrainLit) は "Offset 1, 1" で遠ざけられる。
//   - 本シェーダーは "Offset -1, -1" で手前に寄せる。
//   - この差(2,2)により、Far/Near/Dynamicいずれのティアでも海面のZ-fightingが解消される。
//   - 陸地(地形が海面より高い)では地形が自然に手前に描画され、海岸線が正しく表現される。
// 描画・影・深度のパスは、建物の差し替えの網点(Assets/Shaders/RendererFade.hlsl)を受ける。
Shader "Custom/DepthOffsetLit"
{
    Properties
    {
        // Specular vs Metallic workflow
        _WorkflowMode("WorkflowMode", Float) = 1.0

        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)

        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.5

        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.5
        _SmoothnessTextureChannel("Smoothness texture channel", Float) = 0

        _Metallic("Metallic", Range(0.0, 1.0)) = 0.0
        _MetallicGlossMap("Metallic", 2D) = "white" {}

        _SpecColor("Specular", Color) = (0.2, 0.2, 0.2)
        _SpecGlossMap("Specular", 2D) = "white" {}

        [ToggleOff] _SpecularHighlights("Specular Highlights", Float) = 1.0
        [ToggleOff] _EnvironmentReflections("Environment Reflections", Float) = 1.0

        _BumpScale("Scale", Float) = 1.0
        _BumpMap("Normal Map", 2D) = "bump" {}

        _Parallax("Scale", Range(0.005, 0.08)) = 0.005
        _ParallaxMap("Height Map", 2D) = "black" {}

        _OcclusionStrength("Strength", Range(0.0, 1.0)) = 1.0
        _OcclusionMap("Occlusion", 2D) = "white" {}

        [HDR] _EmissionColor("Color", Color) = (0,0,0)
        _EmissionMap("Emission", 2D) = "white" {}

        _DetailMask("Detail Mask", 2D) = "white" {}
        _DetailAlbedoMapScale("Scale", Range(0.0, 2.0)) = 1.0
        _DetailAlbedoMap("Detail Albedo x2", 2D) = "linearGrey" {}
        _DetailNormalMapScale("Scale", Range(0.0, 2.0)) = 1.0
        [Normal] _DetailNormalMap("Normal Map", 2D) = "bump" {}

        // SRP batching compatibility for Clear Coat (Not used in Lit)
        [HideInInspector] _ClearCoatMask("_ClearCoatMask", Float) = 0.0
        [HideInInspector] _ClearCoatSmoothness("_ClearCoatSmoothness", Float) = 0.0

        // Blending state
        _Surface("__surface", Float) = 0.0
        _Blend("__blend", Float) = 0.0
        _Cull("__cull", Float) = 2.0
        [ToggleUI] _AlphaClip("__clip", Float) = 0.0
        [HideInInspector] _SrcBlend("__src", Float) = 1.0
        [HideInInspector] _DstBlend("__dst", Float) = 0.0
        [HideInInspector] _SrcBlendAlpha("__srcA", Float) = 1.0
        [HideInInspector] _DstBlendAlpha("__dstA", Float) = 0.0
        [HideInInspector] _ZWrite("__zw", Float) = 1.0
        [HideInInspector] _BlendModePreserveSpecular("_BlendModePreserveSpecular", Float) = 1.0
        [HideInInspector] _AlphaToMask("__alphaToMask", Float) = 0.0
        [HideInInspector] _AddPrecomputedVelocity("_AddPrecomputedVelocity", Float) = 0.0
        [HideInInspector] _XRMotionVectorsPass("_XRMotionVectorsPass", Float) = 1.0

        [ToggleUI] _ReceiveShadows("Receive Shadows", Float) = 1.0
        // Editmode props
        _QueueOffset("Queue offset", Float) = 0.0

        // ObsoleteProperties
        [HideInInspector] _MainTex("BaseMap", 2D) = "white" {}
        [HideInInspector] _Color("Base Color", Color) = (1, 1, 1, 1)
        [HideInInspector] _GlossMapScale("Smoothness", Float) = 0.0
        [HideInInspector] _Glossiness("Smoothness", Float) = 0.0
        [HideInInspector] _GlossyReflections("EnvironmentReflections", Float) = 0.0

        [HideInInspector][NoScaleOffset]unity_Lightmaps("unity_Lightmaps", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset]unity_LightmapsInd("unity_LightmapsInd", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset]unity_ShadowMasks("unity_ShadowMasks", 2DArray) = "" {}
    }

    HLSLINCLUDE
    #include "Assets/Shaders/BuildingWear.hlsl"
    // UV4 は BuildingWindowLights が書く。並びと用途の番号は Assets/Shaders/BuildingWear.hlsl の冒頭に定める。
    // z が負なら競技面の照明の強さ。遠景で結合しても棟ごとの値を引ける。
    float _NightLightLevel;

    float WindowRandom(float3 key)
    {
        float3 p = frac(key * float3(0.1031, 0.1030, 0.0973));
        p += dot(p, p.yzx + 33.33);
        return frac((p.x + p.y) * p.z);
    }

    float3 WindowLight(float4 data)
    {
        if (_NightLightLevel <= 0 || data.z < 0.5 || !IsWindowPane(data)) return 0;
        int slot = (int)round(data.z);
        float occupancy = BuildingState(data.z).r;
        if (occupancy <= 0) return 0;

        float kind = round(abs(data.w));
        bool home = kind == 1, office = kind == 2, resort = kind == 5;
        float row = floor(data.y);
        float seed = slot;
        // 同じ階でも執務区画ごとに照明を分け、階ごとに区切りの位置をずらす。
        float span = office ? 13.0 : (home || resort ? 3.2 : 6.0);
        // 遠景の客室は下の窓枠と同じ位置で明暗を区切る。
        float offset = resort && data.w < 0 ? 0 : WindowRandom(float3(seed, row, 1.37));
        float col = floor(data.x / span + offset);
        float3 key = float3(col, row, seed);
        float chance = home ? 0.60 : (office ? 0.30 : (kind == 3 || resort ? 0.70 : 0.48));
        if (WindowRandom(key) >= occupancy * chance) return 0;
        // 色温度は棟ごとに決め、同じ棟の部屋どうしにはわずかな色差を残す。
        float tint = lerp(WindowRandom(float3(seed, 5.29, 2.61)), WindowRandom(key + 7.71), 0.24);
        // 見上げたときに天井側が明るく、足元には明かりが届きにくい。
        float intensity = (0.34 + WindowRandom(key + 3.17) * 0.72) * lerp(0.42, 1.25, frac(data.y));
        float3 warm = lerp(float3(1.0, 0.38, 0.10), float3(1.0, 0.72, 0.38), tint);
        float3 white = lerp(float3(0.68, 0.84, 1.0), float3(1.0, 0.96, 0.86), tint);
        float3 golden = lerp(float3(1.0, 0.52, 0.12), float3(1.0, 0.76, 0.32), tint);
        float3 color = resort ? golden : (home ? warm : white);
        if (data.w < 0)
        {
            // 高さに合わせて引き伸ばしたガラスや、窓を省略した遠景の壁には階の境と窓枠を残す。
            float2 pane = abs(frac(float2(data.x / (office ? 2.0 : 3.2), data.y)) - 0.5);
            float2 border = office ? float2(0.46, 0.34) : float2(0.34, 0.28);
            float2 mask = 1.0 - smoothstep(border - 0.07, border + 0.025, pane);
            intensity *= mask.x * mask.y;
        }
        return color * (intensity * _NightLightLevel);
    }
    ENDHLSL

    SubShader
    {
        // Universal Pipeline tag is required. If Universal render pipeline is not set in the graphics settings
        // this Subshader will fail. One can add a subshader below or fallback to Standard built-in to make this
        // material work with both Universal Render Pipeline and Builtin Unity Pipeline
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
            "IgnoreProjector" = "True"
        }
        LOD 300

        // ------------------------------------------------------------------
        //  Forward pass. Shades all light in a single pass. GI + emission + Fog
        Pass
        {
            // Lightmode matches the ShaderPassName set in UniversalRenderPipeline.cs. SRPDefaultUnlit and passes with
            // no Lightmode tag are also rendered by Universal Render Pipeline
            Name "ForwardLit"
            Tags
            {
                "LightMode" = "UniversalForward"
            }

            // -------------------------------------
            // Render State Commands
            Blend[_SrcBlend][_DstBlend], [_SrcBlendAlpha][_DstBlendAlpha]
            ZWrite[_ZWrite]
            Cull[_Cull]
            AlphaToMask[_AlphaToMask]
            // 地形(DepthOffsetTerrainLit, Offset 1,1)より手前に描画し、海面のZ-fightingを防ぐ。
            Offset -1, -1

            HLSLPROGRAM
            #pragma target 2.0

            // -------------------------------------
            // Shader Stages
            #pragma vertex CityLitVertex
            #pragma fragment CityLitFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _PARALLAXMAP
            #pragma shader_feature_local _RECEIVE_SHADOWS_OFF
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED
            #pragma shader_feature_local_fragment _SURFACE_TYPE_TRANSPARENT
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _ _ALPHAPREMULTIPLY_ON _ALPHAMODULATE_ON
            // ホバー時に実行時で有効にするため、未使用の発光バリアントもビルドに残す。
            #pragma multi_compile_local_fragment _ _EMISSION
            #pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
            #pragma shader_feature_local_fragment _OCCLUSIONMAP
            #pragma shader_feature_local_fragment _SPECULARHIGHLIGHTS_OFF
            #pragma shader_feature_local_fragment _ENVIRONMENTREFLECTIONS_OFF
            #pragma shader_feature_local_fragment _SPECULAR_SETUP

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"


            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #pragma multi_compile _ USE_LEGACY_LIGHTMAPS
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_fragment _ DEBUG_DISPLAY
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // 遠景の未舗装路は轍を省くが、元の材質の区分を使って雪の残り方を引き継ぐ。
            #pragma dynamic_branch_local _DIRT_WHEEL_TRACKS
            #define CITY_ROAD_SNOW _DIRT_WHEEL_TRACKS
            static float4 surfacePane = 0;
            #define CITY_BUILDING_PANE surfacePane
            #include "Assets/Shaders/SnowLitForwardPass.hlsl"
            #include "Assets/Shaders/RendererFade.hlsl"

            TEXTURECUBE(_GlassCity);
            SAMPLER(sampler_GlassCity);
            float4 _GlassLight;

            // 昼の窓。ガラス面の向きで映り込みを決め、室内の布と日よけは窓の奥に置く。
            // 部屋の選択は壁に固定し、視点が移動してもカーテンの種類や開き具合が変わらないようにする。
            half3 DayGlass(float4 pane, float3 positionWS, float3 normalWS, half3 baseColor, half fog)
            {
                float kind = abs(round(pane.w));
                bool home = kind == 1;
                float row = floor(pane.y);
                float span = home ? 3.2 : (kind == 2 ? 7.0 : 5.0);
                float col = floor(pane.x / span + WindowRandom(float3(pane.z, row, 1.37)));
                float3 key = float3(col, row, pane.z);
                float style = WindowRandom(key + 2.1);
                float opening = WindowRandom(key + 13.7);
                float dye = WindowRandom(key + 27.5);
                float3 n = normalize(normalWS);
                float3 v = GetWorldSpaceNormalizeViewDir(positionWS);
                float facing = saturate(dot(v,n));
                float3 tangent = float3(n.z,0,-n.x);
                float2 view = float2(dot(v,tangent), v.y) / max(.25, facing);
                float x = dot(positionWS, tangent) - .18 * view.x;
                float y = frac(pane.y) - .06 * view.y;
                float folds = x * 6.0;
                float slats = y * 17.0;
                float fabric = .84 + .16 * sin(6.28318 * folds) * saturate(1 - 2 * fwidth(folds));
                float blind = .82 + .18 * sin(6.28318 * slats) * saturate(1 - 2 * fwidth(slats));
                float cover = smoothstep(opening - .06, opening + .02, y);
                if (home)
                {
                    float edge = abs(frac(x / 2.7 + dye) - .5) * 2;
                    cover = smoothstep(opening - .1, opening + .1, edge);
                }
                float3 cloth = lerp(float3(.52,.64,.72),float3(.91,.78,.60),dye);
                float3 room = lerp(float3(.026,.038,.052), cloth * (home ? fabric : blind), cover * smoothstep(.12,.45,style));
                // ガラスのわずかな傾きと粗さには区画差を持たせ、斜めからほど映り込みを強くする。
                float3 ray = reflect(-v,n);
                ray.y += .012 * (style - .5);
                float3 city = SAMPLE_TEXTURECUBE_LOD(_GlassCity, sampler_GlassCity, ray, .35 + dye * .95).rgb;
                // 草地を見下ろす角度でもガラスの色が残るよう、反射側の彩度を抑える。
                city = lerp(dot(city, float3(.213,.715,.072)), city, .56);
                float fresnel = pow(1 - facing, 5);
                float gloss = lerp(home ? .18 : .34, .88, fresnel);
                float3 glass = lerp(_GlassLight.rgb * room * .65, city * float3(.69,.88,1.09), gloss);
                // 既存の材質の色、日光のハイライトと選択時の発光は残す。霧は元の面と同じ距離で一度だけ掛ける。
                float mask = 1;
                if (pane.w < 0)
                {
                    float2 uv = float2(pane.x / (kind == 2 ? 2.0 : 3.2), pane.y);
                    float2 edge = abs(frac(uv) - .5);
                    float2 border = kind == 2 ? float2(.46,.34) : float2(.34,.28);
                    float2 aa = max(fwidth(uv), .025);
                    float2 inside = 1 - smoothstep(border-aa, border+aa, edge);
                    mask = inside.x * inside.y * saturate(2 - 2 * max(aa.x,aa.y));
                }
                return lerp(baseColor, MixFog(half3(glass * 1.65), fog), .6 * _GlassLight.w * mask);
            }

            Varyings CityLitVertex(Attributes input, float4 window : TEXCOORD4, out float4 pane : TEXCOORD4)
            {
                pane = window;
                return LitPassVertex(input);
            }

            void CityLitFragment(Varyings input, float4 pane : TEXCOORD4, out half4 color : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint layers : SV_Target1
            #endif
            )
            {
                UNITY_SETUP_INSTANCE_ID(input);
                RendererFadeClip(input.positionCS);
                surfacePane = pane;
            #ifdef _WRITE_RENDERING_LAYERS
                LitPassFragment(input, color, layers);
            #else
                LitPassFragment(input, color);
            #endif
                if (pane.z == 0) return;
                // URP が合成済みの霧の色はそのままに、窓の光だけを同じ透過率で加算する。
            #ifdef _ADDITIONAL_LIGHTS_VERTEX
                half fog = input.fogFactorAndVertexLight.x;
            #else
                half fog = input.fogFactor;
            #endif
                fog = InitializeInputDataFog(float4(input.positionWS, 1.0), fog);
                if (_GlassLight.w > 0 && IsWindowPane(pane))
                    color.rgb = DayGlass(pane, input.positionWS, input.normalWS.xyz, color.rgb, fog);
                if (_NightLightLevel <= 0) return;
                half3 light;
                if (pane.z < 0)
                {
                    half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb * _BaseColor.rgb + 0.035h;
                    half power = BuildingState(pane.w).g;
                    light = albedo * (-pane.z * _NightLightLevel * power);
                }
                else light = WindowLight(pane);
                color.rgb += MixFogColor(light, half3(0,0,0), fog);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags
            {
                "LightMode" = "ShadowCaster"
            }

            // -------------------------------------
            // Render State Commands
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 2.0

            // -------------------------------------
            // Shader Stages
            #pragma vertex CityShadowVertex
            #pragma shader_feature_local_vertex _RETAINING_WALL
            #pragma fragment CityShadowFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Universal Pipeline keywords

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            // This is used during shadow map generation to differentiate between directional and punctual light shadows, as they use different formulas to apply Normal Bias
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            #include "Assets/Shaders/RendererFade.hlsl"

            float _RetainingWallQuality;
            Varyings CityShadowVertex(Attributes input, float3 corner : TEXCOORD2)
            {
                #if defined(_RETAINING_WALL)
                    if (_RetainingWallQuality < .5) input.positionOS.xyz += corner;
                #endif
                return ShadowPassVertex(input);
            }

            half4 CityShadowFragment(Varyings input) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(input);
                RendererFadeClip(input.positionCS);
                return ShadowPassFragment(input);
            }
            ENDHLSL
        }

        Pass
        {
            // Lightmode matches the ShaderPassName set in UniversalRenderPipeline.cs. SRPDefaultUnlit and passes with
            // no LightMode tag are also rendered by Universal Render Pipeline
            Name "GBuffer"
            Tags
            {
                "LightMode" = "UniversalGBuffer"
            }

            // -------------------------------------
            // Render State Commands
            ZWrite[_ZWrite]
            ZTest LEqual
            Cull[_Cull]
            // 地形(DepthOffsetTerrainLit, Offset 1,1)より手前に描画し、海面のZ-fightingを防ぐ。
            Offset -1, -1

            HLSLPROGRAM
            #pragma target 4.5

            // Deferred Rendering Path does not support the OpenGL-based graphics API:
            // Desktop OpenGL, OpenGL ES 3.0, WebGL 2.0.
            #pragma exclude_renderers gles3 glcore

            // -------------------------------------
            // Shader Stages
            #pragma vertex CityGBufferVertex
            #pragma fragment CityGBufferFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            //#pragma shader_feature_local_fragment _ALPHAPREMULTIPLY_ON
            #pragma multi_compile_local_fragment _ _EMISSION
            #pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
            #pragma shader_feature_local_fragment _OCCLUSIONMAP
            #pragma shader_feature_local _PARALLAXMAP
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED

            #pragma shader_feature_local_fragment _SPECULARHIGHLIGHTS_OFF
            #pragma shader_feature_local_fragment _ENVIRONMENTREFLECTIONS_OFF
            #pragma shader_feature_local_fragment _SPECULAR_SETUP
            #pragma shader_feature_local _RECEIVE_SHADOWS_OFF

            // -------------------------------------
            // Universal Pipeline keywords
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            //#pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            //#pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile_fragment _ _RENDER_PASS_ENABLED
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #pragma multi_compile _ USE_LEGACY_LIGHTMAPS
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            // 標準の表面の設定を差し替え、建物の傷み・落書き・シャッターを照明の前の色に反映する。
            static float4 surfacePane = 0;
            void InitializeCitySurface(float2 uv, out SurfaceData surface)
            {
                InitializeStandardLitSurfaceData(uv, surface);
                BuildingSurface(surfacePane, surface.albedo, surface.smoothness, surface.metallic);
            }
            #define InitializeStandardLitSurfaceData InitializeCitySurface
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitGBufferPass.hlsl"
            #include "Assets/Shaders/RendererFade.hlsl"

            Varyings CityGBufferVertex(Attributes input, float4 window : TEXCOORD4, out float4 pane : TEXCOORD10)
            {
                pane = window;
                return LitGBufferPassVertex(input);
            }

            GBufferFragOutput CityGBufferFragment(Varyings input, float4 pane : TEXCOORD10)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                RendererFadeClip(input.positionCS);
                surfacePane = pane;
                GBufferFragOutput output = LitGBufferPassFragment(input);
                output.color.rgb += WindowLight(pane);
                return output;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags
            {
                "LightMode" = "DepthOnly"
            }

            // -------------------------------------
            // Render State Commands
            ZWrite On
            ColorMask R
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 2.0

            // -------------------------------------
            // Shader Stages
            #pragma vertex CityDepthOnlyVertex
            #pragma shader_feature_local_vertex _RETAINING_WALL
            #pragma fragment CityDepthOnlyFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            #include "Assets/Shaders/RendererFade.hlsl"

            float _RetainingWallQuality;
            Varyings CityDepthOnlyVertex(Attributes input, float3 corner : TEXCOORD2)
            {
                #if defined(_RETAINING_WALL)
                    if (_RetainingWallQuality < .5) input.positionOS.xyz += corner;
                #endif
                return DepthOnlyVertex(input);
            }

            half CityDepthOnlyFragment(Varyings input) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(input);
                RendererFadeClip(input.positionCS);
                return DepthOnlyFragment(input);
            }
            ENDHLSL
        }

        // This pass is used when drawing to a _CameraNormalsTexture texture
        Pass
        {
            Name "DepthNormals"
            Tags
            {
                "LightMode" = "DepthNormals"
            }

            // -------------------------------------
            // Render State Commands
            ZWrite On
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 2.0

            // -------------------------------------
            // Shader Stages
            #pragma vertex DepthNormalsVertex
            #pragma fragment CityDepthNormalsFragment

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _PARALLAXMAP
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local_fragment _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile _ LOD_FADE_CROSSFADE

            // -------------------------------------
            // Universal Pipeline keywords
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            //--------------------------------------
            // GPU Instancing
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl"
            #include "Assets/Shaders/RendererFade.hlsl"

            void CityDepthNormalsFragment(Varyings input, out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                UNITY_SETUP_INSTANCE_ID(input);
                RendererFadeClip(input.positionCS);
            #ifdef _WRITE_RENDERING_LAYERS
                DepthNormalsFragment(input, outNormalWS, outRenderingLayers);
            #else
                DepthNormalsFragment(input, outNormalWS);
            #endif
            }
            ENDHLSL
        }

        // This pass it not used during regular rendering, only for lightmap baking.
        Pass
        {
            Name "Meta"
            Tags
            {
                "LightMode" = "Meta"
            }

            // -------------------------------------
            // Render State Commands
            Cull Off

            HLSLPROGRAM
            #pragma target 2.0

            // -------------------------------------
            // Shader Stages
            #pragma vertex UniversalVertexMeta
            #pragma fragment UniversalFragmentMetaLit

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local_fragment _SPECULAR_SETUP
            #pragma shader_feature_local_fragment _EMISSION
            #pragma shader_feature_local_fragment _METALLICSPECGLOSSMAP
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _ _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
            #pragma shader_feature_local _ _DETAIL_MULX2 _DETAIL_SCALED
            #pragma shader_feature_local_fragment _SPECGLOSSMAP
            #pragma shader_feature EDITOR_VISUALIZATION

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitMetaPass.hlsl"

            ENDHLSL
        }

        Pass
        {
            Name "Universal2D"
            Tags
            {
                "LightMode" = "Universal2D"
            }

            // -------------------------------------
            // Render State Commands
            Blend[_SrcBlend][_DstBlend]
            ZWrite[_ZWrite]
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 2.0

            // -------------------------------------
            // Shader Stages
            #pragma vertex vert
            #pragma fragment frag

            // -------------------------------------
            // Material Keywords
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _ALPHAPREMULTIPLY_ON

            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"

            // -------------------------------------
            // Includes
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/Universal2D.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "MotionVectors"
            Tags { "LightMode" = "MotionVectors" }
            ColorMask RG

            HLSLPROGRAM
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma shader_feature_local_vertex _ADD_PRECOMPUTED_VELOCITY

            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ObjectMotionVectors.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "XRMotionVectors"
            Tags { "LightMode" = "XRMotionVectors" }
            ColorMask RGBA

            // Stencil write for obj motion pixels
            Stencil
            {
                WriteMask 1
                Ref 1
                Comp Always
                Pass Replace
            }

            HLSLPROGRAM
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma shader_feature_local_vertex _ADD_PRECOMPUTED_VELOCITY
            #define APPLICATION_SPACE_WARP_MOTION 1

            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ObjectMotionVectors.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
    CustomEditor "UnityEditor.Rendering.Universal.ShaderGUI.LitShader"
}
