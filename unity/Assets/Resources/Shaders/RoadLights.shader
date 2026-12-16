Shader "Custom/RoadLights"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-20" "RenderType"="Transparent" }
        Pass
        {
            Blend One One
            ColorMask RGB
            ZWrite Off
            Cull Back
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            float _NightLightLevel;
            float4 _Glow;
            float3 _Pool;
            float3 _Aim;
            struct Attributes
            {
                float3 position : POSITION;
                float3 glow : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 glow : TEXCOORD0;
                half strength : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 center = TransformObjectToWorld(input.position);
                float4 clip = TransformWorldToHClip(center);
                output.glow = input.glow;
                output.strength = _NightLightLevel;
                if (input.glow.z > 0)
                {
                    // 光点の芯は遠くでも画素の間に消えないようにする。前照灯は後方から見せない。
                    bool car = input.glow.z == 2;
                    // クレーンの赤色灯は同じ周期で緩やかに明滅させる。暗い間も位置が分かる程度に残す。
                    if (input.glow.z == 3)
                        output.strength *= lerp(.12, 1, smoothstep(-.3, .65, sin(_Time.y * 3.6)));
                    float3 eye = GetWorldSpaceNormalizeViewDir(center);
                    if (car)
                        output.strength *= smoothstep(0, .62, dot(TransformObjectToWorldDir(float3(0,0,1)), eye));
                    float radius = _Glow.w;
                    float minSize = 2.0 * clip.w / (_ScaledScreenParams.y * abs(UNITY_MATRIX_P._m11));
                    float size = max(radius, minSize * 3.2);
                    output.strength *= min(1, radius * 2 / size);
                    float3 view = TransformWorldToView(center);
                    view.xy += input.glow.xy * size;
                    // 灯具の表面に光点を出し、手前の車や建物による遮蔽は深度テストに任せる。
                    view.z += car ? .065 : .34;
                    clip = mul(UNITY_MATRIX_P, float4(view, 1));
                }
                else
                {
                    // 投影範囲の奥の面は路面より後ろにある。深度の比較は復元した位置で行う。
                    clip.z = UNITY_NEAR_CLIP_VALUE * clip.w;
                }
                output.position = clip;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 color;
                float distanceToEye;
                if (input.glow.z > 0)
                {
                    bool car = abs(input.glow.z - 2) < .5;
                    float2 p = input.glow.xy;
                    float halo = exp2(-6.5 * dot(p,p)) * saturate(1 - dot(p,p));
                    p.y *= car ? 1.8 : 1.25;
                    float core = exp2(-64 * dot(p,p));
                    color = _Glow.rgb * (core * 2.9 + halo * .25);
                    distanceToEye = -TransformWorldToView(TransformObjectToWorld(float3(0,0,0))).z;
                }
                else
                {
                    float2 uv = input.position.xy / _ScaledScreenParams.xy;
                    float depth = SampleSceneDepth(uv);
                    #if !UNITY_REVERSED_Z
                        depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, depth);
                    #endif
                    float3 surface = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                    float3 local = TransformWorldToObject(surface);
                    // 法線と高さで壁・屋根・別の高さを通る道路を除き、歩道の段差と道路の傾きには追従する。
                    float3 normal = cross(ddx(surface), ddy(surface));
                    float upward = abs(normal.y) * rsqrt(max(1e-16, dot(normal,normal)));
                    // 投影の縁を動かさず、車道側や投光器の正面へ明るさの中心を寄せる。
                    // 仮囲いに背を向ける工事灯は、灯具の真下から現場の内側へだけ光を広げる。
                    float forward = lerp(1, smoothstep(-.025, .24, local.z), _Aim.z);
                    local.xz -= _Aim.xy * (1 - local.xz * local.xz);
                    // ガウス分布の裾が十分に暗くなってから投影の端で滑らかに消し、上空から輪郭が見えないようにする。
                    float r2 = dot(local.xz, local.xz);
                    float falloff = exp2(-5.0 * r2) * (1 - smoothstep(.5, 1, r2));
                    falloff *= (1 - smoothstep(.095, .30, abs(local.y))) * smoothstep(.55,.9,upward);
                    color = _Pool * (falloff * forward);
                    distanceToEye = -TransformWorldToView(surface).z;
                }
                half fog = ComputeFogFactorZ0ToFar(max(0, distanceToEye - _ProjectionParams.y));
                return half4(MixFogColor(color * input.strength, half3(0,0,0), fog), 0);
            }
            ENDHLSL
        }
    }
}
