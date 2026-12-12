// Subtle additive sheen & breathing rim cue for interactable interior hotspots.
// Rendered over opaque hotspot meshes without replacing base PBR materials so shadows, SSAO,
// dynamic slot textures, and hover highlights remain untouched.
Shader "CityGenesis/InteriorHotspotCue"
{
    Properties
    {
        _CueColor("Cue Color", Color) = (1.0, 0.94, 0.80, 1.0)
        _SweepAxis("Sweep Axis (xyz)", Vector) = (0.84, 0.54, 0.0, 0.0)
        _SweepRange("MinProj, InvSpan, SweepPos, SoftWidth", Vector) = (0.0, 1.0, -2.0, 0.15)
        _CueIntensity("Shimmer, Rim, CoreWidth, RimPower", Vector) = (0.0, 0.0, 0.045, 3.0)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent+1"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "InteriorHotspotCue"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1
            Blend One One

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _CueColor;
                float4 _SweepAxis;
                float4 _SweepRange;
                half4 _CueIntensity;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS);
                o.positionCS = posInputs.positionCS;
                o.positionWS = posInputs.positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 normalWS = SafeNormalize(input.normalWS);
                half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half ndotv = saturate(dot(normalWS, viewDirWS));
                half fresnel = pow(max(1e-4h, 1.0h - ndotv), _CueIntensity.w);

                // Normalized coordinate [0, 1] along the view-aligned diagonal across the hotspot's bounds.
                float s = (dot(input.positionWS, _SweepAxis.xyz) - _SweepRange.x) * _SweepRange.y;
                float dist = s - _SweepRange.z;
                float softW = max(1e-3, _SweepRange.w);
                float coreW = max(1e-3, (float)_CueIntensity.z);
                half softBand = (half)exp(-(dist * dist) / (2.0 * softW * softW));
                half coreBand = (half)exp(-(dist * dist) / (2.0 * coreW * coreW));

                // Crisp satin sheen ribbon across flat faces with a restrained specular accent along bevels.
                half upBias = 0.85h + 0.15h * saturate(normalWS.y * 0.5h + 0.5h);
                half shimmer = (softBand * 0.28h + coreBand * 0.72h) * (0.76h + 0.34h * fresnel) * upBias * _CueIntensity.x;
                half rim = fresnel * upBias * _CueIntensity.y;

                half3 rgb = _CueColor.rgb * (shimmer + rim);
                return half4(rgb, 0.0h);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
