Shader "Custom/FireParticle"
{
    // 火災・失火の炎/煙/火の粉パーティクル用シェーダー。
    // アルファは常に前乗算するため、通常合成と加算合成の切り替えは _DstBlend だけで済む
    // (煙 = OneMinusSrcAlpha(10)、炎・火の粉 = One(1))。
    //
    // _Lit = 0: The texture holds color. The particle glows by itself, _Intensity times as bright.
    // _Lit = 1: The texture holds a puff's surface normal XY (RG), self-shading (B), and alpha (A).
    //           The particle color is albedo, lit by the sun and the ambient probe so smoke has volume and darkens at night.
    Properties
    {
        _BaseMap ("Particle Texture", 2D) = "white" {}
        _DstBlend ("Dst Blend", Float) = 10
        _SoftFadeDistance ("Soft Fade Distance", Float) = 4.0
        _NearFadeStart ("Near Fade Start", Float) = 1.5
        _NearFadeEnd ("Near Fade End", Float) = 7.0
        _Erosion ("Erosion", Range(0, 1)) = 0
        _Intensity ("Intensity", Float) = 1
        _Lit ("Lit", Float) = 0
        [HideInInspector] _FlameGrid ("Flame sheet", Vector) = (1,1,0,0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "FireParticlePass"

            ZWrite Off
            Cull Off
            Blend One [_DstBlend]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local_vertex _ WINDOW_FLAMES

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _FlameGrid;
                half _SoftFadeDistance;
                half _NearFadeStart;
                half _NearFadeEnd;
                half _Erosion;
                half _Intensity;
                half _Lit;
            CBUFFER_END
            float _WorldAnimTime;

            struct Attributes
            {
                float4 positionOS : POSITION;
            #if defined(WINDOW_FLAMES)
                float4 uv : TEXCOORD0;
                float3 outward : NORMAL;
            #else
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
            #endif
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float4 screenPos   : TEXCOORD1;
                float  eyeDepth    : TEXCOORD2;
                float3 positionWS  : TEXCOORD3;
                half4  color       : COLOR;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
            #if defined(WINDOW_FLAMES)
                // 各窓の二枚を半周期ずつ交替させる。根元は窓に固定し、先端ほど壁の外へせり出して上昇する。
                float3 source = TransformObjectToWorld(input.positionOS.xyz);
                float3 outward = TransformObjectToWorldNormal(input.outward);
                float3 p = frac(input.positionOS.xyz * float3(.1031, .1030, .0973));
                p += dot(p, p.zxy + 33.33);
                float seed = frac((p.x + p.y) * p.z);
                float layer = input.uv.w < 0 ? 1 : 0;
                float phase = _WorldAnimTime * (.95 + .55 * seed) + seed + .5 * layer;
                float t = frac(phase);
                float variant = frac(seed + .618 * floor(phase) + layer * .37);
                float2 cell = floor(float2(t, variant) * _FlameGrid.xy);
                float2 uv = input.uv.xy;
                float width = input.uv.z * (.7 + .45 * variant);
                float h = abs(input.uv.w) * (.78 + .74 * variant);
                float3 pos = source + outward * (.09 + h * (.42 * uv.y + .15 * t * t));
                pos += UNITY_MATRIX_V[0].xyz * width * (uv.x - .5 + (.15 + .38 * uv.y) * (variant - .5));
                pos += lerp(float3(0,1,0), UNITY_MATRIX_V[1].xyz, .55) * (h * (uv.y - .1 + .23 * t * t));
                output.positionWS = pos;
                output.positionHCS = TransformWorldToHClip(pos);
                output.eyeDepth = -TransformWorldToView(pos).z;
                if (variant < .5) uv.x = 1 - uv.x;
                output.uv = (cell + uv) / _FlameGrid.xy;
                half fade = smoothstep(0, .13, t) * (1 - smoothstep(.55, 1, t));
                output.color = half4(lerp(half3(1,.75,.2), half3(1,.11,.01), saturate(t + .42 * uv.y)), fade);
            #else
                VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionHCS = positions.positionCS;
                output.eyeDepth = -TransformWorldToView(positions.positionWS).z;
                output.positionWS = positions.positionWS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.color = input.color;
            #endif
                output.screenPos = ComputeScreenPos(output.positionHCS);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 texel = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);

                // Erosion: as the particle fades, its thin parts vanish first, so smoke and flame break into wisps
                // instead of turning transparent as a whole. _Erosion = 0 is a plain fade.
                half fade = input.color.a;
                half threshold = (1.0 - fade) * _Erosion;
                half alpha = saturate((texel.a - threshold) / max(1.0 - threshold, 1e-3)) * fade;

                // World-space directions of the quad's U and V axes, from screen-space derivatives.
                // They follow the particle's rotation, mirroring, and stretching without extra vertex streams.
                float3 positionDx = ddx(input.positionWS);
                float3 positionDy = ddy(input.positionWS);
                float2 uvDx = ddx(input.uv);
                float2 uvDy = ddy(input.uv);
                float handedness = (uvDx.x * uvDy.y - uvDy.x * uvDx.y) < 0.0 ? -1.0 : 1.0;
                float3 axisU = SafeNormalize((positionDx * uvDy.y - positionDy * uvDx.y) * handedness);
                float3 axisV = SafeNormalize((positionDy * uvDx.x - positionDx * uvDy.x) * handedness);
                float3 toCamera = GetWorldSpaceNormalizeViewDir(input.positionWS);

                // Keep some of the camera-facing part so the normal never collapses to zero length.
                float2 slope = texel.rg * 2.0 - 1.0;
                float facing = max(sqrt(saturate(1.0 - dot(slope, slope))), 0.1);
                float3 normalWS = normalize(axisU * slope.x + axisV * slope.y + toCamera * facing);

                // Wrapped diffuse: smoke scatters light, so its shaded side never goes fully dark.
                Light mainLight = GetMainLight();
                half wrap = saturate(dot(normalWS, mainLight.direction) * 0.6 + 0.4);
                half3 litColor = input.color.rgb * texel.b * (mainLight.color * wrap + SampleSH(normalWS));
                half3 glowColor = texel.rgb * input.color.rgb * _Intensity;
                half4 col = half4(_Lit > 0.5 ? litColor : glowColor, alpha);

                // ソフトパーティクル。板ポリが建物や地形を貫いた断面の直線を隠す。
                // _CameraDepthTexture を読むので、URPアセットの Depth Texture を有効にしておく。
                float2 screenUV = input.screenPos.xy / max(input.screenPos.w, 1e-5);
                float sceneDepth = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                col.a *= saturate((sceneDepth - input.eyeDepth) / max(_SoftFadeDistance, 1e-3));

                // カメラに寄りすぎた粒子は画面全体を覆ってしまうため薄くする。
                col.a *= smoothstep(_NearFadeStart, _NearFadeEnd, input.eyeDepth);

                col.rgb *= col.a;
                return col;
            }
            ENDHLSL
        }
    }

    Fallback Off
}
