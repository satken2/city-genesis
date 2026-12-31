Shader "CityGenesis/Forest"
{
    Properties
    {
        _BaseMap("Color", 2D) = "white" {}
        _BaseColor("Tint", Color) = (1,1,1,1)
        [ToggleUI] _BroadleafTwigs("Detailed foliage", Float) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 2
        _LeafMap("Leaf cards (RGB brightness x0.5, A cutout)", 2D) = "white" {}
        _Smoothness("Smoothness", Range(0,1)) = 0.1
        _Metallic("Metallic", Range(0,1)) = 0
        _UndergroundAlpha("Underground opacity", Range(0,1)) = 1
        _ZWrite("Depth write", Float) = 1
        _Foliage("Foliage shading", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        // 樹冠に沿った同じ法線で表裏を照らす。深度と影も葉の材質の両面設定に従う。
        Cull [_Cull]
        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Assets/Shaders/ForestCoverage.hlsl"
        #include "Assets/Shaders/Foliage.hlsl"
        struct ForestPoint { float4 positionScale; float4 rotationVisible; };
        StructuredBuffer<ForestPoint> _ForestPoints;
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_LeafMap); SAMPLER(sampler_LeafMap);
        float4 _BaseColor, _BaseMap_ST;
        half _BroadleafTwigs, _Smoothness, _Metallic, _UndergroundAlpha, _Foliage;
        float4x4 _PartLocal, _PartNormal;
        float3 _ForestCamera;
        float4 _ForestCrown; // xyz は遠景の葉の中心、w は樹冠の半分の高さの逆数。
        float4 _ForestDetailStart; // xyz は移動前の位置、w は高速移動中だけ 1。
        float _DetailDistance, _TransitionWidth, _MaxDistance, _VaryTreeShape, _UseGroundShadow;
        int _ForestLod, _ForestPointOffset;
        float3 _LightDirection;
        struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; half4 color : COLOR; };
        // Foliage と同じく、MSAA で画素の中心を覆わない葉の明るさも面内で補間する。
        struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float2 uv : TEXCOORD2;
            float3 clumpPosition : TEXCOORD3; float3 origin : TEXCOORD4; centroid half shade : TEXCOORD5; float3 card : TEXCOORD6; };
        float3 Rotate(float3 p, float angle)
        {
            float s,c; sincos(angle,s,c);
            return float3(c*p.x+s*p.z,p.y,-s*p.x+c*p.z);
        }
        Varyings TransformForestVertex(Attributes input, uint id, bool shadow)
        {
            Varyings o = (Varyings)0;
            ForestPoint p = _ForestPoints[id + _ForestPointOffset];
            float distance = length(p.positionScale.xyz-_ForestCamera);
            float threshold = _DetailDistance + (p.rotationVisible.z-.5)*_TransitionWidth;
            bool near = distance < threshold;
            if (_ForestDetailStart.w > 0 && near)
            {
                float3 delta = p.positionScale.xyz - _ForestDetailStart.xyz;
                near = dot(delta, delta) < threshold * threshold;
            }
            float modelWeight = ForestModelWeight(p.positionScale.xyz, _ForestCamera);
            // 小区画が境界をまたいでも、木の接地点で影だけを切り替える。通常と遠景は同じ乱数を使う。
            if (shadow && _UseGroundShadow > .5)
                modelWeight = min(modelWeight, 1 - ForestShadowFade(distance));
            if (p.rotationVisible.y < .5 || distance >= _MaxDistance || near != (_ForestLod == 0)
                || modelWeight <= p.rotationVisible.w)
            {
                o.positionCS = float4(2,2,2,1);
                return o;
            }
            o.clumpPosition = mul(_PartLocal,float4(input.positionOS,1)).xyz;
            // 配置判定で確保した範囲内で若木と成木を混ぜる。接地点を軸に、背丈と枝張りを独立して変える。
            float3 seed = float3(p.positionScale.xz, p.rotationVisible.x);
            float youth = pow(FoliageHash(seed), 2.0);
            float narrow = FoliageHash(seed + 21.4);
            float3 shape = 1 - _VaryTreeShape * float3(.12 * youth + .23 * narrow * narrow, .42 * youth + .12 * (1 - narrow), .20 * youth + .06 * narrow);
            // 遠景の主枝ごとの面を樹冠全体になじませる。頂点のずれは木に固定し、影にも同じ輪郭を使う。
            float3 normal = mul((float3x3)_PartNormal,input.normalOS);
            o.shade = input.color.r;
            if (_BroadleafTwigs > .5 && _ForestLod > 0)
            {
                float3 core = (o.clumpPosition - _ForestCrown.xyz) * _ForestCrown.w;
                float3 whole = SafeNormalize(core);
                float3 ripple = float3(FoliageHash(o.clumpPosition), FoliageHash(o.clumpPosition + 9.5), FoliageHash(o.clumpPosition - 5.7)) - .5;
                o.clumpPosition += .4134 * (ripple - whole * saturate(1 - length(core)));
                normal = lerp(normalize(normal), whole, .78);
                o.shade = lerp(input.color.r, .62 + core.y * .31, .78);
            }
            o.positionWS = p.positionScale.xyz + Rotate(o.clumpPosition * shape * p.positionScale.w,p.rotationVisible.x);
            o.normalWS = normalize(Rotate(normal / shape,p.rotationVisible.x));
            o.positionCS = TransformWorldToHClip(o.positionWS);
            o.uv = input.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
            o.origin = p.positionScale.xyz;
            // xy=葉の房の抜き画像のUV、z=板なら1。葉の材質だけが板を持つ。
            o.card = float3(input.uv, (1 - input.color.a) * _Foliage);
            return o;
        }
        Varyings ForestVertex(Attributes input, uint id : SV_InstanceID)
        {
            return TransformForestVertex(input, id, false);
        }
        half4 ForestFragment(Varyings input) : SV_Target
        {
            // 配置だけを独自処理とし、陰影は本編のURP Litと、葉は他の木の Foliage と共通にする。
            half3 leaf = FoliageCard(TEXTURE2D_ARGS(_LeafMap,sampler_LeafMap),input.card.xy,input.card.z);
            leaf = TwigColor(leaf, _BroadleafTwigs);
            InputData lighting = FoliageInputData(input.positionWS,input.normalWS,input.positionCS);
            half3 albedo = lerp(SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,input.uv).rgb,
                FoliageAlbedo(TEXTURE2D_ARGS(_BaseMap,sampler_BaseMap),input.positionWS,lighting.normalWS,_BroadleafTwigs) * leaf,_Foliage) * _BaseColor.rgb;
            half3 color = FoliageShade(lighting,albedo,_Smoothness,_Metallic,input.shade,input.clumpPosition,input.origin,_Foliage,1,_BroadleafTwigs,input.card.z);
            // Terrain/Litと同じビュー空間距離を使い、正投影でも霧の濃さを揃える。
            float fog = InitializeInputDataFog(float4(input.positionWS,1),0);
            return half4(MixFog(color,fog),_UndergroundAlpha);
        }
        half4 DepthFragment(Varyings input) : SV_Target
        {
            FoliageCard(TEXTURE2D_ARGS(_LeafMap,sampler_LeafMap),input.card.xy,input.card.z);
            return 0;
        }
        half4 NormalFragment(Varyings input) : SV_Target
        {
            FoliageCard(TEXTURE2D_ARGS(_LeafMap,sampler_LeafMap),input.card.xy,input.card.z);
            return half4(normalize(input.normalWS),0);
        }
        half4 ShadowFragment(Varyings input) : SV_Target
        {
            FoliageCard(TEXTURE2D_ARGS(_LeafMap,sampler_LeafMap),input.card.xy,input.card.z);
            return 0;
        }
        Varyings ShadowVertex(Attributes input, uint id : SV_InstanceID)
        {
            Varyings o = TransformForestVertex(input, id, true);
            if (o.positionCS.w == 1 && all(o.positionCS.xyz == 2)) return o;
            o.positionCS = TransformWorldToHClip(ApplyShadowBias(o.positionWS,o.normalWS,_LightDirection));
            #if UNITY_REVERSED_Z
            o.positionCS.z = min(o.positionCS.z, UNITY_NEAR_CLIP_VALUE * o.positionCS.w);
            #else
            o.positionCS.z = max(o.positionCS.z, UNITY_NEAR_CLIP_VALUE * o.positionCS.w);
            #endif
            return o;
        }
        ENDHLSL
        Pass
        {
            Name "ForwardLit" Tags { "LightMode"="UniversalForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite [_ZWrite]
            HLSLPROGRAM
            #pragma vertex ForestVertex
            #pragma fragment ForestFragment
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode"="DepthOnly" } ColorMask R
            HLSLPROGRAM
            #pragma vertex ForestVertex
            #pragma fragment DepthFragment
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals" Tags { "LightMode"="DepthNormalsOnly" }
            HLSLPROGRAM
            #pragma vertex ForestVertex
            #pragma fragment NormalFragment
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster" Tags { "LightMode"="ShadowCaster" } ColorMask 0
            HLSLPROGRAM
            #pragma vertex ShadowVertex
            #pragma fragment ShadowFragment
            ENDHLSL
        }
    }
}
