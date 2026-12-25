Shader "CityGenesis/GroundGrass"
{
    Properties
    {
        [NoScaleOffset] _GrassField("Height and cover", 2D) = "black" {}
        _GrassArea("Field origin, scale and height", Vector) = (0,0,1,0)
        _GrassView("Camera and distance", Vector) = (0,0,0,0)
        _Crop("Cultivated plants", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off
        HLSLINCLUDE
        #pragma target 3.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Assets/Shaders/Foliage.hlsl"
        #include "Assets/Shaders/ResourceMap.hlsl"

        TEXTURE2D(_GrassField); SAMPLER(sampler_GrassField);
        CBUFFER_START(UnityPerMaterial)
            float4 _GrassArea;
            float4 _GrassView;
            float _Crop;
        CBUFFER_END
        float3 _LightDirection, _LightPosition;
        struct Attributes
        {
            float3 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float2 root : TEXCOORD0;
            half4 color : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            half3 normalWS : TEXCOORD1;
            half4 color : COLOR;
        };

        // 高さ・生え際・株の濃淡を根元で一度読む。深度と影も同じ変形を使う。
        Varyings GrassVertex(Attributes input)
        {
            UNITY_SETUP_INSTANCE_ID(input);
            Varyings o;
            float3 root = TransformObjectToWorld(float3(input.root.x, 0, input.root.y));
            float2 uv = (root.xz - _GrassArea.xy) * _GrassArea.z;
            float4 field = SAMPLE_TEXTURE2D_LOD(_GrassField, sampler_GrassField, uv, 0);
            root.y = _GrassArea.w + field.r - .023;
            float range = distance(root, _GrassView.xyz);
            // 遠端を一斉に刈り込まず、株の分布に沿って地表の色へ戻す。
            float fade = smoothstep(.51, 1, range / _GrassView.w + (field.b - .5) * .3);
            float size = field.g * (1 - fade);
            float3 delta = TransformObjectToWorldDir(input.positionOS - float3(input.root.x, 0, input.root.y), false);
            // 畝の端は株単位で間引く。高さだけ縮めると外葉が地面にめり込み、穂先だけが残る。
            if (_Crop > .5)
            {
                float rank = frac(dot(input.root, float2(139.7, 71.3)));
                size = step(.17 + rank * .4, field.g) * (.51 + .49 * field.g) * (1 - fade);
                root.y += .033;
            }
            delta.xz *= saturate(size * lerp(2.5, 1.14, _Crop)) * (1 - fade);
            delta.y *= size;
            o.positionWS = root + delta;
            o.positionCS = TransformWorldToHClip(o.positionWS);
            o.normalWS = TransformObjectToWorldNormal(input.normalOS);
            o.color = input.color;
            o.color.rgb *= lerp(half3(.61,.72,.62), half3(1.38,1.18,.9), field.b) * (.72 + field.a * .54);
            return o;
        }

        half4 GrassFragment(Varyings input) : SV_Target
        {
            InputData data = FoliageInputData(input.positionWS, input.normalWS, input.positionCS);
            // 草の板はほぼ垂直なので地面と同じ斑に合わせ、葉先には少し緑を残す。
            half snow = SnowCoverage(input.positionWS, 1, .78h);
            half3 color = FoliageLit(data, lerp(input.color.rgb, SnowAlbedo, snow), .09, 0);
            Light sun = GetMainLight(data.shadowCoord, input.positionWS, data.shadowMask);
            half nl = dot(data.normalWS, sun.direction);
            half wrap = saturate((nl + .38) / 1.38) - saturate(nl);
            half through = pow(saturate(dot(data.viewDirectionWS, -sun.direction)), 3);
            color += input.color.rgb * sun.color * sun.shadowAttenuation * sun.distanceAttenuation
                * (.28 * wrap + .21 * through + .045) * input.color.a * (1 - snow);
            color = MixFog(color, InitializeInputDataFog(float4(input.positionWS, 1), 0));
            // Grass covers the ground near the camera, so it carries the ground's resource paint.
            return half4(ApplyResourceMap(color, input.positionWS), 1);
        }

        Varyings ShadowVertex(Attributes input)
        {
            Varyings o = GrassVertex(input);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
            float3 direction = normalize(_LightPosition - o.positionWS);
            #else
            float3 direction = _LightDirection;
            #endif
            o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(o.positionWS, o.normalWS, direction)));
            return o;
        }
        half4 DepthFragment(Varyings input) : SV_Target { return 0; }
        half4 NormalFragment(Varyings input) : SV_Target { return half4(normalize(input.normalWS), 0); }
        ENDHLSL

        Pass
        {
            Name "ForwardLit" Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex GrassVertex
            #pragma fragment GrassFragment
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode"="DepthOnly" } ColorMask R
            HLSLPROGRAM
            #pragma vertex GrassVertex
            #pragma fragment DepthFragment
            #pragma multi_compile_instancing
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals" Tags { "LightMode"="DepthNormalsOnly" }
            HLSLPROGRAM
            #pragma vertex GrassVertex
            #pragma fragment NormalFragment
            #pragma multi_compile_instancing
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster" Tags { "LightMode"="ShadowCaster" } ColorMask 0
            HLSLPROGRAM
            #pragma vertex ShadowVertex
            #pragma fragment DepthFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            ENDHLSL
        }
    }
}
