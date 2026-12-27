Shader "Hidden/CityGenesis/PathHeatMap"
{
    Properties
    {
        _BaseColor("Color", Color) = (1,1,1,1)
        _Building("Building", Float) = 0
        _EntranceCount("Entrance count", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        half4 _BaseColor;
        half _Building;
        float _EntranceCount;
        // PathManager.MAX_INTERSECTION_CONNECTED_PATHS と同じ上限。
        float4 _EntranceEdges[32];
        half4 _EntranceColors[32];

        struct Varyings { float4 positionCS : SV_POSITION; float2 localXZ : TEXCOORD0; half shade : TEXCOORD1; };
        Varyings Vert(float3 positionOS : POSITION, float3 normalOS : NORMAL)
        {
            Varyings o;
            o.positionCS = TransformObjectToHClip(positionOS);
            o.localXZ = positionOS.xz;
            // 日照の影響を受けず、建物の屋根と壁面の向きが分かる程度の陰影を残す。
            o.shade = 1;
            if (_Building > 0)
                o.shade = saturate(0.76h + dot(TransformObjectToWorldNormal(normalOS), half3(-0.12h, 0.24h, 0.1h)));
            return o;
        }

        float DistanceSquared(float2 positionXZ, float4 edge)
        {
            float2 offset = positionXZ - edge.xy;
            float t = saturate(dot(offset, edge.zw) / max(dot(edge.zw, edge.zw), 1e-6));
            float2 delta = offset - t * edge.zw;
            return dot(delta, delta);
        }

        half4 Frag(Varyings input) : SV_Target
        {
            if (_EntranceCount == 0) return half4(_BaseColor.rgb * input.shade, 1);

            // 入口ごとに中心までの距離を単位にすれば、切断距離が違っても中心では全色が等しく混ざる。
            // 距離の逆数の4乗で重み付けし、切り口付近には接続道路の色を残す。
            float3 weightedColor = 0;
            float total = 0;
            for (int i = 0; i < (int)_EntranceCount; i++)
            {
                float4 edge = _EntranceEdges[i];
                float centerSq = max(DistanceSquared(float2(0, 0), edge), 1e-6);
                float inverseSq = centerSq / max(DistanceSquared(input.localXZ, edge), centerSq * 1e-5);
                float weight = inverseSq * inverseSq;
                weightedColor += _EntranceColors[i].rgb * weight;
                total += weight;
            }
            return half4(weightedColor / total, 1);
        }
        ENDHLSL

        Pass
        {
            Tags { "LightMode" = "UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode" = "PathHeatMap" }
            ZTest Equal
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }
    }
}
