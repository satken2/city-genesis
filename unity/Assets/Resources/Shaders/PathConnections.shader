Shader "Hidden/CityGenesis/PathConnections"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off

        Pass
        {
            Name "City"
            ZTest Always Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 raw = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, input.texcoord);
                half gray = Luminance(raw.rgb);
                // 日中の白い屋根でも候補の線が埋もれず、夜も地形の起伏を読める明るさに収める。
                return half4(lerp(gray.xxx, raw.rgb, 0.045h) * 0.62h + 0.025h, raw.a);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Facility"
            ZTest LEqual
            Offset -1, -32
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            half4 _NetworkColor;
            struct Varyings { float4 pos : SV_POSITION; half light : TEXCOORD0; };

            Varyings Vert(float3 position : POSITION, float3 normal : NORMAL)
            {
                Varyings output;
                output.pos = TransformObjectToHClip(position);
                half3 n = TransformObjectToWorldNormal(normal);
                output.light = 0.72h + 0.28h * dot(n, half3(-0.36h, 0.86h, 0.36h));
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return half4(_NetworkColor.rgb * input.light, 0.86h);
            }
            ENDHLSL
        }

        // 元の深度に一致する面だけ、照明・テクスチャ・発光を含む減彩前の色に戻す。
        Pass
        {
            Name "Preview"
            ZTest Equal Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D_X(_PreviewSource);

            float4 Vert(float3 position : POSITION) : SV_POSITION
            {
                return TransformObjectToHClip(position);
            }

            half4 Frag(float4 position : SV_POSITION) : SV_Target
            {
                return LOAD_TEXTURE2D_X(_PreviewSource, uint2(position.xy));
            }
            ENDHLSL
        }
    }
}
