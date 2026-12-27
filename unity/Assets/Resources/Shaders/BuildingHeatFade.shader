Shader "Hidden/CityGenesis/BuildingHeatFade"
{
    Properties
    {
        [MainColor] _BaseColor("Color", Color) = (0.78, 0.78, 0.78, 0.28)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
        half4 _BaseColor;
        CBUFFER_END

        struct Varyings { float4 positionCS : SV_POSITION; half shade : TEXCOORD0; };
        Varyings Vert(float3 positionOS : POSITION, float3 normalOS : NORMAL)
        {
            Varyings o;
            o.positionCS = TransformObjectToHClip(positionOS);
            o.shade = saturate(0.76h + dot(TransformObjectToWorldNormal(normalOS), half3(-0.12h, 0.24h, 0.1h)));
            return o;
        }
        half4 Depth(Varyings input) : SV_Target { return 0; }
        half4 Color(Varyings input) : SV_Target { return half4(_BaseColor.rgb * input.shade, _BaseColor.a); }
        ENDHLSL

        // PlanSurface と同じく最前面だけを塗る。指標色の深度判定を妨げないように描画順を独立させる。
        Pass
        {
            Tags { "LightMode" = "BuildingHeatDepth" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Depth
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode" = "BuildingHeatFade" }
            ZWrite Off ZTest Equal Cull Back
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            // 同じ深度で重なる部品も一度だけ合成する。建設計画のビットとは共有しない。
            Stencil { Ref 4 ReadMask 4 WriteMask 4 Comp NotEqual Pass Replace }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Color
            ENDHLSL
        }
    }
}
