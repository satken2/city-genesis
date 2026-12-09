// 計画中の物を、一番手前の面にだけ半透明の色をのせて描く。
// 描画設定(Settings の Renderer)の PlanDepth・PlanColor の2段が、通常の描画のあとにこの順で呼ぶ。標準の不透明・半透明の段では描かれない。
// PlanDepth が計画中の物すべての一番手前の面の深度を書き、PlanColor はその深度の面にだけ色をのせるので、
// 内側の壁・パーツの継ぎ目・向こう側の面は透けて見えず、重なった計画どうしも濃くならない。
Shader "CityGenesis/PlanSurface"
{
    Properties
    {
        [MainColor] _BaseColor("Color", Color) = (0.86, 0.9, 0.95, 0.22)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        CBUFFER_START(UnityPerMaterial)
        half4 _BaseColor;
        CBUFFER_END

        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
        struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; half fogFactor : TEXCOORD1; };

        Varyings Vert(Attributes input)
        {
            Varyings output;
            output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
            output.normalWS = TransformObjectToWorldNormal(input.normalOS);
            output.fogFactor = ComputeFogFactor(output.positionCS.z);
            return output;
        }

        half4 FragDepth(Varyings input) : SV_Target { return 0; }

        half4 FragColor(Varyings input) : SV_Target
        {
            half3 normal = normalize(input.normalWS);
            Light light = GetMainLight();
            half3 lit = _BaseColor.rgb * (SampleSH(normal) + light.color * saturate(dot(normal, light.direction)));
            return half4(MixFog(lit, input.fogFactor), _BaseColor.a);
        }
        ENDHLSL

        Pass
        {
            Name "PlanDepth"
            Tags { "LightMode" = "PlanDepth" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDepth
            ENDHLSL
        }
        Pass
        {
            Name "PlanColor"
            Tags { "LightMode" = "PlanColor" }
            ZWrite Off ZTest LEqual Cull Back
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            // 同じ深度に重なった面(交差点の板と道路の端など)でも、1画素に色をのせるのは1回にする。
            Stencil { Ref 2 ReadMask 2 WriteMask 2 Comp NotEqual Pass Replace }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragColor
            #pragma multi_compile_fog
            ENDHLSL
        }
    }
}
