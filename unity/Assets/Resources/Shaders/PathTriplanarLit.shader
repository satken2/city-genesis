// コンクリート等の色と法線をワールド空間の三方向(トライプラナー)へ投影する。
// SplineMesh による進行方向の伸縮や、橋脚の高さに応じた Y スケールで模様が引き伸ばされるのを防ぐ。
Shader "Custom/PathTriplanarLit"
{
    Properties
    {
        [MainTexture] _BaseMap("Albedo (tiling per metre)", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        [Normal] _BumpMap("Normal", 2D) = "bump" {}
        _BumpScale("Normal Strength", Float) = 0.75
        [Toggle(_ORE_GROUND)] _OreGround("Ore yard and exposed rock", Float) = 0
        [Toggle(_RETAINING_WALL)] _RetainingWall("Retaining wall", Float) = 0
        _MacroMap("Ground color (tiling per metre)", 2D) = "white" {}
        [NoScaleOffset] _RockMap("Rock albedo", 2D) = "white" {}
        [NoScaleOffset][Normal] _RockNormal("Rock normal", 2D) = "bump" {}
        _Smoothness("Smoothness", Range(0,1)) = 0.16
        _Metallic("Metallic", Range(0,1)) = 0
        [HDR] _EmissionColor("Emission", Color) = (0,0,0,0)
        [HideInInspector] _Cull("Cull", Float) = 2
        [HideInInspector] _ZWrite("ZWrite", Float) = 1
        [HideInInspector] _Cutoff("Cutoff", Float) = 0.5
        [HideInInspector] _Surface("Surface", Float) = 0
        [HideInInspector] _GardenPattern("Garden surface", Float) = 0
        [HideInInspector] _SrcBlend("Source blend", Float) = 1
        [HideInInspector] _DstBlend("Destination blend", Float) = 0
        [HideInInspector] _PathDepthOffset("Path depth offset", Float) = -1
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "UniversalMaterialType" = "Lit"
            "IgnoreProjector" = "True"
        }
        LOD 300

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
        #include "Assets/Shaders/RendererFade.hlsl"
        #include "Assets/Shaders/SurfaceSnow.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap);
        SAMPLER(sampler_BumpMap);
        TEXTURE2D(_MacroMap);
        SAMPLER(sampler_MacroMap);
        TEXTURE2D(_RockMap);
        TEXTURE2D(_RockNormal);

        #include "Assets/Shaders/BuildingWear.hlsl"

        float _NightLightLevel;
        float _RetainingWallQuality;
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _MacroMap_ST;
            half4 _BaseColor;
            half4 _EmissionColor;
            half _BumpScale;
            half _Smoothness;
            half _Metallic;
            half _Cutoff;
            half _Surface;
            half _GardenPattern;
            float _PathDepthOffset;
        CBUFFER_END

        half3 TriplanarWeights(half3 normalWS)
        {
            half3 w = pow(abs(normalWS), 4.0h);
            return w / max(w.x + w.y + w.z, 1e-4h);
        }

        half3 SampleTriplanarAlbedo(float3 posWS, half3 weights)
        {
            float2 uvX = posWS.zy * _BaseMap_ST.xy + _BaseMap_ST.zw;
            float2 uvY = posWS.xz * _BaseMap_ST.xy + _BaseMap_ST.zw;
            float2 uvZ = posWS.xy * _BaseMap_ST.xy + _BaseMap_ST.zw;
            half3 cY = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvY).rgb;
            #if defined(_ORE_GROUND)
                // 鉱山では水平な段に土が残り、切り立った面に母岩が露出する。上面の砂利は線形の 0.5 が等倍。
                cY *= 2 * SAMPLE_TEXTURE2D(_MacroMap, sampler_MacroMap, TRANSFORM_TEX(posWS.xz, _MacroMap)).rgb;
                half3 cX = SAMPLE_TEXTURE2D(_RockMap, sampler_BaseMap, uvX).rgb;
                half3 cZ = SAMPLE_TEXTURE2D(_RockMap, sampler_BaseMap, uvZ).rgb;
            #else
                half3 cX = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvX).rgb;
                half3 cZ = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvZ).rgb;
            #endif
            return cX * weights.x + cY * weights.y + cZ * weights.z;
        }

        // OpenGL(Y+)法線マップを各投影軸の勾配としてワールド法線へ合成する(Whiteout合成)。
        half3 SampleTriplanarNormalWS(float3 posWS, half3 normalWS, half3 weights)
        {
            float2 uvX = posWS.zy * _BaseMap_ST.xy + _BaseMap_ST.zw;
            float2 uvY = posWS.xz * _BaseMap_ST.xy + _BaseMap_ST.zw;
            float2 uvZ = posWS.xy * _BaseMap_ST.xy + _BaseMap_ST.zw;

            half3 nY = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvY), _BumpScale);
            #if defined(_ORE_GROUND)
                half3 nX = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNormal, sampler_BumpMap, uvX), _BumpScale);
                half3 nZ = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNormal, sampler_BumpMap, uvZ), _BumpScale);
            #else
                half3 nX = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvX), _BumpScale);
                half3 nZ = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvZ), _BumpScale);
            #endif

            half3 wX = half3(nX.z * normalWS.x, nX.y + normalWS.y, nX.x + normalWS.z);
            half3 wY = half3(nY.x + normalWS.x, nY.z * normalWS.y, nY.y + normalWS.z);
            half3 wZ = half3(nZ.x + normalWS.x, nZ.y + normalWS.y, nZ.z * normalWS.z);
            return normalize(wX * weights.x + wY * weights.y + wZ * weights.z);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend], One OneMinusSrcAlpha
            ZWrite On
            Cull Back
            Offset [_PathDepthOffset], [_PathDepthOffset]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex TriplanarVert
            #pragma fragment TriplanarFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_local_fragment _ _EMISSION
            #pragma shader_feature_local _ _ORE_GROUND _RETAINING_WALL
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile_fog

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 margin : TEXCOORD1;
                #if defined(_RETAINING_WALL)
                    float2 wallUV : TEXCOORD0;
                    float4 corner : TEXCOORD2;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half fogFactor : TEXCOORD2;
                half3 vertexSH : TEXCOORD3;
                half fieldLight : TEXCOORD4;
                float4 pane : TEXCOORD8;
                half margin : TEXCOORD5;
                #if defined(_RETAINING_WALL)
                    float3 wallUV : TEXCOORD6;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings TriplanarVert(Attributes input, float4 lighting : TEXCOORD4)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                #if defined(_RETAINING_WALL)
                    if (_RetainingWallQuality < .5) input.positionOS.xyz += input.corner.xyz;
                #endif
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS);
                output.positionCS = posInputs.positionCS;
                // Offset の傾斜項は面ごとに異なり、斜め上から見ると地形の方が側壁より奥にずれる。
                // 垂直面には画面の縦1画素に相当する高さを視線に沿って補い、輪郭の位置は保つ。
                if (_PathDepthOffset > 0 && abs(normInputs.normalWS.y) < .5)
                {
                    float3 view = GetWorldSpaceNormalizeViewDir(posInputs.positionWS);
                    float pixel = 2 * output.positionCS.w / (_ScaledScreenParams.y * abs(UNITY_MATRIX_P._m11));
                    float biasDistance = pixel * abs(UNITY_MATRIX_V._m11) / max(view.y, .05);
                    float4 behind = TransformWorldToHClip(posInputs.positionWS - view * biasDistance);
                    if (view.y > 0) output.positionCS.z = behind.z * output.positionCS.w / behind.w;
                }
                output.positionWS = posInputs.positionWS;
                output.margin = saturate(input.margin.x);
                #if defined(_RETAINING_WALL)
                    output.wallUV = float3(input.wallUV, 0);
                    // 面取り前は幅のない帯なので、接写の小口と天端には実際の面の向きからUVを取る。
                    if (_RetainingWallQuality > .5 && input.corner.w < 0)
                    {
                        float3 n = abs(normInputs.normalWS);
                        float3 p = posInputs.positionWS;
                        output.wallUV = float3(n.y >= max(n.x, n.z) ? p.xz : (n.x > n.z ? p.zy : p.xy), 1);
                    }
                #endif
                output.normalWS = normInputs.normalWS;
                output.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                output.vertexSH = SampleSHVertex(normInputs.normalWS);
                // 競技面の芝だけに DepthOffsetLit と同じ夜間照明を乗せる。
                output.fieldLight = 0;
                output.pane = lighting;
                if (lighting.z < 0 && _NightLightLevel > 0)
                {
                    half power = BuildingState(lighting.w).g;
                    output.fieldLight = -lighting.z * _NightLightLevel * power;
                }
                return output;
            }

            float GardenHash(float2 p)
            {
                float3 q = frac(p.xyx * float3(.1031, .1030, .0973));
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }

            float GardenNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f*f*(3-2*f);
                return lerp(lerp(GardenHash(i),GardenHash(i+float2(1,0)),f.x),
                            lerp(GardenHash(i+float2(0,1)),GardenHash(i+1),f.x), f.y)-.5;
            }

            // 距離は外周と穴の輪郭からの補間値。草の束と細かい粒の二つの縮尺で縁を崩す。
            half Garden(float2 p, float margin, inout half3 color, inout half3 normal)
            {
                float pixel = max(length(fwidth(p)),.001);
                float detail = 1-smoothstep(.025,.14,pixel);
                float patches = GardenNoise(p*.37);
                float tufts = GardenNoise(p*4.8);
                float grain = GardenNoise(p*26)*detail;
                float edge = 1-margin;
                float coverage = smoothstep(.02,.94,edge+(tufts*.67+grain*.86)*saturate(4*edge*(1-edge)));
                if (_GardenPattern < 1.5)
                {
                    half3 grass = SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,float2(-p.y,p.x)*.84).rgb;
                    color = lerp(color,grass,.33)*lerp(half3(1.25,1.09,.85),half3(.64,.92,.82),.5+patches);
                    color *= 1+.42*tufts+.5*grain;
                }
                else if (_GardenPattern < 3.5)
                {
                    // 馬目地の石畳と、長手に木目が通るデッキ。目地が画素より細くなるときは凹凸も弱める。
                    bool timber = _GardenPattern > 2.5;
                    float2 module = timber ? float2(2.15,.18) : float2(.76,.42);
                    float2 uv = p/module;
                    uv.x += floor(uv.y)*(timber ? .37 : .5);
                    float2 offset = frac(uv)-.5;
                    float2 dist = (.5-abs(offset))*module;
                    float joint = min(dist.x,dist.y);
                    float groove = (1-smoothstep(.002,.012+pixel*.55,joint))*saturate(.028/pixel);
                    float variation = GardenHash(floor(uv))-.5;
                    float2 bevel = dist.x < dist.y ? float2(sign(offset.x),0) : float2(0,sign(offset.y));
                    normal.xz += bevel*groove*.48;
                    normal = normalize(normal);
                    float figure = timber ? GardenNoise(float2(p.x*1.9,p.y*55+tufts))*detail : grain;
                    color *= (1 + .24*variation + .15*patches + (timber ? .33 : .14)*figure)*(1-.54*groove);
                }
                else
                {
                    float sand = _GardenPattern > 4.5;
                    float ripple = sin(p.y*36+patches*8+tufts)*detail;
                    color *= 1+.17*patches+lerp(.24,.09,sand)*tufts+lerp(.48,.19,sand)*grain+.036*sand*ripple;
                }
                color *= 1-.19*margin;
                return coverage;
            }

            #if defined(_RETAINING_WALL)
            // 擁壁には壁に沿う実寸UVがある。三方向から投影せず、目地と色むらの周期をずらして重ねる。
            half3 WallConcrete(float3 pos, float2 uv, half plain, inout half3 normal)
            {
                half3 color = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, TRANSFORM_TEX(uv, _BaseMap)).rgb;
                // 断面と天端は一体の打ち放し。正面の目地や水抜き穴は回り込ませない。
                if (plain > .5) color = half3(.55, .54, .51);
                half patches = SAMPLE_TEXTURE2D(_MacroMap, sampler_MacroMap, TRANSFORM_TEX(uv, _MacroMap)).b - .5h;
                color *= 1 + patches * .58h;
                [branch] if (_RetainingWallQuality > .5)
                {
                    half2 bump = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv * .28), _BumpScale).xy;
                    [branch] if (_RetainingWallQuality > 1.5)
                    {
                        half3 grit = SAMPLE_TEXTURE2D(_MacroMap, sampler_MacroMap, uv * .65).rgb - .5h;
                        color *= 1 + grit.b * .52h;
                        bump += grit.rg * 1.4h;
                    }
                    // 接線を頂点に持たせず、画面上の位置とUVの変化から斜面・端面ごとの勾配を復元する。
                    float3 dx = ddx(pos), dy = ddy(pos);
                    float3 u = cross(dy, normal), v = cross(normal, dx);
                    float det = dot(dx, u);
                    float3 gradient = u * dot(ddx(uv), bump) + v * dot(ddy(uv), bump);
                    normal = normalize(normal + gradient * (sign(det) / max(abs(det), 1e-10)));
                }
                return color;
            }
            #endif

            half4 TriplanarFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                RendererFadeClip(input.positionCS);

                half3 geomNormalWS = normalize(input.normalWS);
                half coverage = 1;
                #if defined(_RETAINING_WALL)
                    half3 normalWS = geomNormalWS;
                    half3 albedo = WallConcrete(input.positionWS, input.wallUV.xy, input.wallUV.z, normalWS);
                #else
                    half3 weights = TriplanarWeights(geomNormalWS);
                    half3 albedo = SampleTriplanarAlbedo(input.positionWS, weights);
                    half3 normalWS = SampleTriplanarNormalWS(input.positionWS, geomNormalWS, weights);
                    [branch] if (_GardenPattern > 0) coverage = Garden(input.positionWS.xz,input.margin,albedo,normalWS);
                #endif

                SurfaceData surfaceData = (SurfaceData)0;
                // 接写の芝は別の縮尺でもう一度サンプルするため、模様を混ぜた後に材質の色を掛ける。
                surfaceData.albedo = albedo * _BaseColor.rgb;
                surfaceData.alpha = 1.0h;
                surfaceData.metallic = _Metallic;
                surfaceData.smoothness = _Smoothness;
                // 接写の建物は打ち放しの壁をこのシェーダーで描く。道路など棟の番号を持たない面は変わらない。
                BuildingSurface(input.pane, surfaceData.albedo, surfaceData.smoothness, surfaceData.metallic);
                surfaceData.occlusion = 1.0h;
                surfaceData.normalTS = half3(0, 0, 1);
                #ifdef _EMISSION
                surfaceData.emission = _EmissionColor.rgb;
                #endif

                half snow = SnowCoverage(input.positionWS, geomNormalWS.y, .9h);
                ApplyWorldSnow(snow, geomNormalWS, surfaceData, normalWS);
                surfaceData.emission += (surfaceData.albedo + 0.035h) * input.fieldLight;
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactor);
                inputData.bakedGI = SampleSHPixel(input.vertexSH, normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                color.a = coverage;
                return color;
            }
            ENDHLSL
        }

        UsePass "Custom/DepthOffsetLit/ShadowCaster"
        UsePass "Custom/DepthOffsetLit/DepthOnly"

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex TriplanarDepthNormalsVert
            #pragma fragment TriplanarDepthNormalsFrag
            #pragma shader_feature_local _ _ORE_GROUND _RETAINING_WALL
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                #if defined(_RETAINING_WALL)
                    float4 corner : TEXCOORD2;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings TriplanarDepthNormalsVert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                #if defined(_RETAINING_WALL)
                    if (_RetainingWallQuality < .5) input.positionOS.xyz += input.corner.xyz;
                #endif
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS);
                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = normInputs.normalWS;
                return output;
            }

            half4 TriplanarDepthNormalsFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                RendererFadeClip(input.positionCS);

                half3 geomNormalWS = normalize(input.normalWS);
                #if defined(_RETAINING_WALL)
                    // 遮蔽用の法線にはコンクリートの粒を含めない。
                    half3 normalWS = geomNormalWS;
                #else
                    half3 weights = TriplanarWeights(geomNormalWS);
                    half3 normalWS = SampleTriplanarNormalWS(input.positionWS, geomNormalWS, weights);
                #endif

                #if defined(_GBUFFER_NORMALS_OCT)
                    float2 octNormalWS = PackNormalOctQuadEncode(normalWS);
                    float2 remappedOctNormalWS = saturate(octNormalWS * 0.5 + 0.5);
                    half3 packedNormalWS = PackFloat2To888(remappedOctNormalWS);
                    return half4(packedNormalWS, 0.0h);
                #else
                    return half4(normalWS, 0.0h);
                #endif
            }
            ENDHLSL
        }
    }

    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
