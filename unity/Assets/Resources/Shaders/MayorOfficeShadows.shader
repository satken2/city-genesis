Shader "CityGenesis/MayorOfficeShadows"
{
    Properties
    {
        _MainTex("Shadow Atlas", 2D) = "black" {}
        _Weights("Menu / Closed / Daylight / Board", Vector) = (1,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-100" "RenderType"="Transparent" }
        Pass
        {
            Name "BakedOfficeShadows"
            Blend DstColor Zero
            ColorMask RGB
            ZWrite Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                half4 _Weights;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(float3 positionOS : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(positionOS);
                output.uv = uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 shadow = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).rgb;
                half3 board = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv + float2(0, .5)).rgb;
                half light = 1 - dot(lerp(shadow, board, _Weights.w), _Weights.xyz);
                return half4(light, light, light, 1);
            }
            ENDHLSL
        }
    }
}
