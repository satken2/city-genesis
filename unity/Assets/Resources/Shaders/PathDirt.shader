// 未舗装路の路面シェーダー。
//
// 本体のシェーディングは Assets/Shaders/PathDirt.hlsl に置く。ここでは
// AlphaTest キューの各パスとして、URP のライティング系キーワードを宣言して
// PathDirt.hlsl を include する。
//
//  - 土色と小石はワールドXZ、轍は道路の横断方向に合わせる。
//    頂点カラーのアルファを縁マスクにして路肩をアルファクリップで溶かす。
//    詳細と頂点カラーの規約は PathDirt.hlsl のヘッダ参照。
//  - 4パス構成: ForwardLit / ShadowCaster / DepthOnly / DepthNormals。
//    DepthNormals は PC_Renderer の SSAO(Source=DepthNormals)が前段パスとして
//    要求するため必須で、省くと未舗装路だけ SSAO と深度テクスチャから抜け落ちる。
//    切り抜きの輪郭が食い違わないよう、全パスが同じ PathDirtClip を通る。
//
// 用途: 未舗装路(path_variant 201)の body と道路工事の土。轍は PATH_SAND.mat で有効にする。
//       **頂点カラーのアルファを縁マスクとして読むため、このシェーダーは
//       規約どおりに頂点カラーを持つメッシュ専用**(他の道路 body へ流用しないこと)。
Shader "Custom/PathDirt"
{
    Properties
    {
        // 実アルベド相当(概ね0.2〜0.6)のリニア値。地形シェーダーの手続き地面色
        // (TerrainManager の terrainGroundColorA/B/C)と同じ土俵の数値で、乾いた砂の道が
        // 周囲の地面よりわずかに明るく見えるように置いている。彩度を上げると湿った土に見える。
        [Header(Dirt Colors)]
        _BaseColor("Base Color", Color) = (0.66, 0.58, 0.43, 1)
        _SecondColor("Second Color", Color) = (0.52, 0.45, 0.32, 1)

        [Header(Surface Noise)]
        _MacroNoiseScale("Macro Noise Scale (1/m)", Float) = 0.08

        [Toggle(_DIRT_WHEEL_TRACKS)] _DirtWheelTracks("Compacted Wheel Tracks", Float) = 0
        [NoScaleOffset] _DirtDetailMap("Dirt Detail (RG Slopes, B Tone)", 2D) = "gray" {}
        [NoScaleOffset] _PackedTone("Packed Soil Near the Camera (Relative Color)", 2D) = "gray" {}
        [NoScaleOffset] _PackedRelief("Packed Soil Relief (RG Normal, B Height)", 2D) = "gray" {}
        [NoScaleOffset] _LooseTone("Crushed Stone Near the Camera (Relative Color)", 2D) = "gray" {}
        [NoScaleOffset] _LooseRelief("Crushed Stone Relief (RG Normal, B Height)", 2D) = "gray" {}

        [Header(Edge Erosion)]
        _EdgeNoiseScale("Edge Noise Scale (1/m)", Float) = 2.5
        _EdgeSoftness("Edge Band Width", Range(0.05, 1.0)) = 1.0
        _EdgeErosion("Edge Erosion", Range(0.0, 1.0)) = 1.0
        _EdgeDetailFadeDistance("Edge Detail Fade Distance (m)", Float) = 150.0

        [Header(Surface)]
        _NormalStrength("Detail Normal Strength", Range(0.0, 2.0)) = 0.5
        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.05
        _Metallic("Metallic", Range(0.0, 1.0)) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }
        LOD 300

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0

            #pragma vertex PathDirtVertex
            #pragma fragment PathDirtFragment
            #pragma shader_feature_local _DIRT_WHEEL_TRACKS

            #pragma multi_compile_instancing

            // URP ライティング(影・追加光・SSAO・フォグ)に必要なキーワード
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile_fog

            // Only the visible color needs the close relief; the other passes keep the surface it starts from.
            #define PATH_DIRT_RELIEF 1
            #include "Assets/Shaders/PathDirt.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0

            #pragma vertex PathDirtShadowVertex
            #pragma fragment PathDirtShadowFragment

            #pragma multi_compile_instancing
            // 点光源・スポットライトの影は光源方向が頂点ごとに変わるため分岐が必要。
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Assets/Shaders/PathDirt.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0

            #pragma vertex PathDirtDepthVertex
            #pragma fragment PathDirtDepthOnlyFragment

            #pragma multi_compile_instancing

            #include "Assets/Shaders/PathDirt.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0

            #pragma vertex PathDirtDepthVertex
            #pragma fragment PathDirtDepthNormalsFragment
            #pragma shader_feature_local _DIRT_WHEEL_TRACKS

            #pragma multi_compile_instancing

            #include "Assets/Shaders/PathDirt.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
