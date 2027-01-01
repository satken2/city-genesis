Shader "Custom/RoadLights"
{
    Properties
    {
        [NoScaleOffset] _DirtDetailMap("Dirt Detail (RG Slopes, B Tone)", 2D) = "gray" {}
        [HideInInspector] _DstBlend("", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-20" "RenderType"="Transparent" }
        Pass
        {
            Blend One [_DstBlend]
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

            TEXTURE2D(_DirtDetailMap);
            SAMPLER(sampler_DirtDetailMap);
            float _NightLightLevel;
            float4 _Glow;
            float4 _Pool;
            float3 _Aim;
            float4 _Works;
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
                    // クレーンと屋上の赤色灯は同じ周期で緩やかに明滅させる。暗い間も位置が分かる程度に残す。
                    // The matrix scale is not a size here but the phase of the owner's blink (RoadLightBatch.BlinkPose).
                    if (input.glow.z == 3)
                        output.strength *= lerp(.12, 1, smoothstep(-.3, .65, sin(_Time.y * 3.6 + TWO_PI * length(UNITY_MATRIX_M._m00_m10_m20))));
                    float3 eye = GetWorldSpaceNormalizeViewDir(center);
                    if (car)
                        output.strength *= smoothstep(0, .62, dot(TransformObjectToWorldDir(float3(0,0,1)), eye));
                    float radius = _Glow.w;
                    float minSize = 2.0 * clip.w / (_ScaledScreenParams.y * abs(UNITY_MATRIX_P._m11));
                    // 航空用の閃光は数km先でも芯が残るよう、画面上の最小径では減光しない。
                    bool flash = input.glow.z == 4 || input.glow.z == 5;
                    bool airfield = input.glow.z >= 5;
                    float size = max(radius, minSize * 3.2);
                    if (flash)
                    {
                        size = airfield ? clamp(radius, minSize * 12, max(1.7, minSize * 36))
                                        : clamp(radius, minSize * 7, minSize * 36);
                        if (!airfield) output.strength = 1;
                    }
                    else if (airfield)
                    {
                        // 遠くで灯列が詰まるほどにじみを絞り、芯の明るさは保つ。進入灯は接写でレンズを覆う。
                        float pixels = 3.6 + 3.4 / (1 + 2 * minSize * minSize);
                        size = radius * max(minSize * pixels, input.glow.z == 6 ? 1 : min(1, minSize * 36));
                    }
                    else output.strength *= min(1, radius * 2 / size);
                    // 進入機に正対する方向を最も明るくし、俯瞰では列を読める程度に光を残す。
                    if (airfield && input.glow.z < 8)
                    {
                        float facing = dot(TransformObjectToWorldDir(float3(0,0,1)), eye);
                        output.strength *= smoothstep(-.85, .9, facing);
                    }
                    // 進入灯はレンズ面が斜めに見える接写でも、光の芯が縁に隠れたり横へずれたりしないよう視線に沿って手前へ出す。
                    float3 view = TransformWorldToView(airfield ? center + eye * clamp(minSize * 2, .26, 2) : center);
                    // 路面すれすれの灯火は下半分が深度テストで欠けるため、光の芯だけが舗装の上に出るようにする。
                    if (input.glow.z >= 7) view.y += size * .2;
                    view.xy += input.glow.xy * size;
                    // 灯具の表面に光点を出し、手前の車や建物による遮蔽は深度テストに任せる。
                    if (!airfield) view.z += car ? .065 : _Works.w > 0 ? radius * .5 : .34;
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

            float3 SurfaceAt(float2 uv)
            {
                float depth = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, depth);
                #endif
                return ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
            }

            // 重機や仮囲いの輪郭で別の面まで差分を取ると、隣の地面まで壁扱いになる。
            // 両隣のうち中央の画素と空間的に近い側を使い、土の模様の縮小率も同じ面で求める。
            float3 SurfaceStep(float2 uv, float2 offset, float3 surface)
            {
                float3 a = surface - SurfaceAt(uv - offset);
                float3 b = SurfaceAt(uv + offset) - surface;
                return dot(a,a) < dot(b,b) ? a : b;
            }

            float3 SurfaceNormal(float3 dx, float3 dy)
            {
                float3 n = cross(dx, dy);
                return n * ((n.y < 0 ? -1 : 1) * rsqrt(max(1e-16, dot(n,n))));
            }

            // A works lamp lights whatever surface lies within the unit sphere around it. Brightening the color already on the screen
            // keeps the surface's own color, which an added light alone would wash out. Alpha carries that gain (Blend One SrcAlpha).
            half4 WorksLight(Varyings input)
            {
                float3 surface = SurfaceAt(input.position.xy / _ScaledScreenParams.xy);
                float3 normal = SurfaceNormal(ddx(surface), ddy(surface));
                float3 local = TransformWorldToObject(surface);
                float r2 = dot(local, local);
                if (r2 >= 1) return half4(0, 0, 0, 1);
                if (dot(normal, GetWorldSpaceViewDir(surface)) < 0) normal = -normal;
                float facing = saturate(dot(normal, SafeNormalize(TransformObjectToWorld(float3(0,0,0)) - surface)));
                float light = exp2(-4 * r2) * (1 - smoothstep(.45, 1, r2)) * (.35 + .65 * facing) * input.strength;
                half fog = ComputeFogFactorZ0ToFar(max(0, -TransformWorldToView(surface).z - _ProjectionParams.y));
                half4 lit = half4(MixFogColor(_Works.rgb * light, half3(0,0,0), fog), 1);
                lit.a += MixFogColor((_Works.w * light).xxx, half3(0,0,0), fog).r;
                return lit;
            }

            float3 GlowColor(Varyings input, out float distanceToEye)
            {
                bool car = abs(input.glow.z - 2) < .5;
                float2 p = input.glow.xy;
                float halo = exp2(-6.5 * dot(p,p)) * saturate(1 - dot(p,p));
                p.y *= car ? 1.8 : 1.25;
                float core = exp2(-64 * dot(p,p));
                distanceToEye = -TransformWorldToView(TransformObjectToWorld(float3(0,0,0))).z;
                // 市街の霞より遠くまで光を通し、視程の外では消す。手前の物による遮蔽は通常の深度テストに従う。
                if (input.glow.z > 3.5) distanceToEye *= .33;
                return _Glow.rgb * (core * 2.9 + halo * .25);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 color;
                float distanceToEye;
                // The branch depends on the material alone, because the surface's normal is a screen-space derivative.
                UNITY_BRANCH
                if (_Works.w > 0)
                {
                    half4 light = WorksLight(input);
                    color = GlowColor(input, distanceToEye) * input.strength;
                    half haze = ComputeFogFactorZ0ToFar(max(0, distanceToEye - _ProjectionParams.y));
                    return input.glow.z > 0 ? half4(MixFogColor(color, half3(0,0,0), haze), 1) : light;
                }
                if (input.glow.z > 0) color = GlowColor(input, distanceToEye);
                else
                {
                    float2 uv = input.position.xy / _ScaledScreenParams.xy;
                    float3 surface = SurfaceAt(uv);
                    float3 local = TransformWorldToObject(surface);
                    float3 dx = ddx(surface), dy = ddy(surface);
                    float3 normal = SurfaceNormal(dx, dy);
                    // 投影の縁を動かさず、車道側や投光器の正面へ明るさの中心を寄せる。
                    // 仮囲いに背を向ける工事灯は、灯具の真下から現場の内側へだけ光を広げる。
                    float forward = lerp(1, smoothstep(-.025, .24, local.z), _Aim.z);
                    local.xz -= _Aim.xy * (1 - local.xz * local.xz);
                    // ガウス分布の裾が十分に暗くなってから投影の端で滑らかに消し、上空から輪郭が見えないようにする。
                    float r2 = dot(local.xz, local.xz);
                    float falloff = exp2(-5.0 * r2) * (1 - smoothstep(.5, 1, r2));
                    falloff *= (1 - smoothstep(.095, .30, abs(local.y))) * forward;
                    UNITY_BRANCH
                    if (_Aim.z > .5 && falloff > 0)
                    {
                        // 工事灯の範囲内でも、普通の地面には周囲の深度を追加で読まない。
                        UNITY_BRANCH
                        if (normal.y < .9)
                        {
                            float2 pixel = rcp(_ScaledScreenParams.xy);
                            dx = SurfaceStep(uv, float2(pixel.x, 0), surface);
                            dy = SurfaceStep(uv, float2(0, pixel.y), surface);
                            normal = SurfaceNormal(dx, dy);
                        }
                        // 2m 周期の傾きに灯具からの光を当てる。遠景ではミップで小石を平均化する。
                        float3 dirt = SAMPLE_TEXTURE2D_GRAD(_DirtDetailMap, sampler_DirtDetailMap,
                            surface.xz * .5, dx.xz * .5, dy.xz * .5).rgb;
                        float3 toLamp = normalize(TransformObjectToWorld(float3(0,1,0)) - surface);
                        float3 slope = float3(dirt.r * 2 - 1, 0, dirt.g * 2 - 1);
                        float3 soil = normalize(normal + slope - normal * dot(normal, slope));
                        float diffuse = saturate(dot(soil, toLamp));
                        falloff *= (.35 + 1.18 * diffuse) * (1 + (dirt.b - .5) * 1.25);
                    }
                    float receive = smoothstep(.55, .9, normal.y);
                    // 路面と同じ光の範囲と減衰を使い、光だまりを向いた壁の足元だけに照り返しを重ねる。
                    // 深度から求めた法線は上向きにそろえてあるので、垂直な面の表裏は視線で決める。
                    UNITY_BRANCH
                    if (_Pool.w > 0 && falloff > 0 && normal.y < .55)
                    {
                        float3 toPool = SafeNormalize(TransformObjectToWorld(float3(_Aim.x, 0, _Aim.y)) - surface);
                        if (dot(normal, GetWorldSpaceViewDir(surface)) < 0) normal = -normal;
                        receive = _Pool.w * saturate(dot(normal.xz, toPool.xz)) * (1 - smoothstep(.15, .55, abs(normal.y)));
                    }
                    color = _Pool.rgb * (falloff * receive);
                    distanceToEye = -TransformWorldToView(surface).z;
                }
                half fog = ComputeFogFactorZ0ToFar(max(0, distanceToEye - _ProjectionParams.y));
                return half4(MixFogColor(color * input.strength, half3(0,0,0), fog), 1);
            }
            ENDHLSL
        }
    }
}
