Shader "Hidden/MenuBlur"
{
    HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

        #define SAMPLE_COUNT 48
        #define GOLDEN_ANGLE 2.39996323

        float4 _MenuBlurParams;    // x: blur radius in half-resolution pixels.
        float4 _MenuBlurHalfTexel; // xy: texel size of the half-resolution texture.

        // Light 4-tap box downsample into half resolution to suppress shimmering before disk gathering.
        float4 FragDownsample(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float2 uv = input.texcoord;
            float2 offset = _MenuBlurHalfTexel.xy * 0.5;
            float3 c = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(-offset.x, -offset.y)).rgb;
            c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2( offset.x, -offset.y)).rgb;
            c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(-offset.x,  offset.y)).rgb;
            c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2( offset.x,  offset.y)).rgb;
            return float4(c * 0.25, 1.0);
        }

        // Uniform circular disk gather from the half-resolution buffer directly to the camera color target.
        float4 FragGather(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float2 uv = input.texcoord;
            float radius = _MenuBlurParams.x;
            float3 sum = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
            [unroll]
            for (int i = 0; i < SAMPLE_COUNT; i++)
            {
                float theta = i * GOLDEN_ANGLE;
                float2 offset = float2(cos(theta), sin(theta)) * sqrt((i + 0.5) / SAMPLE_COUNT) * radius;
                sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + offset * _MenuBlurHalfTexel.xy).rgb;
            }
            return float4(sum / (SAMPLE_COUNT + 1.0), 1.0);
        }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off

        Pass
        {
            Name "Menu Blur Downsample"
            HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment FragDownsample
            ENDHLSL
        }

        Pass
        {
            Name "Menu Blur Gather"
            HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment FragGather
            ENDHLSL
        }
    }
}
