Shader "CityGenesis/Weather/Atmosphere"
{
    Properties
    {
        _Zenith ("Zenith", Color) = (0.1,0.3,0.6,1)
        _Horizon ("Horizon", Color) = (0.6,0.75,0.9,1)
        _SunColor ("Sun", Color) = (1,0.9,0.7,1)
        _CloudColor ("Cloud", Color) = (1,1,1,1)
        _SunDirection ("Sun direction", Vector) = (0,1,0,0)
        _Coverage ("Cloud coverage", Range(0,1)) = 0.4
        _Thickness ("Cloud thickness", Float) = 0.6
        _Seed ("Cloud arrangement", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _Zenith, _Horizon, _SunColor, _CloudColor, _SunDirection;
            float _Coverage, _Thickness, _Seed;
            CBUFFER_END
            float _NightLightLevel;

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 direction : TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.direction = input.positionOS.xyz;
                return o;
            }
            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1,311.7))) * 43758.5453); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f*f*(3.0-2.0*f);
                return lerp(lerp(Hash(i), Hash(i+float2(1,0)), f.x),
                    lerp(Hash(i+float2(0,1)), Hash(i+1), f.x), f.y);
            }
            float Fbm(float2 p)
            {
                float n = 0, a = 0.5;
                [unroll] for (int i=0; i<5; i++) { n += Noise(p)*a; p = p*2.03+17.1; a *= 0.5; }
                return n;
            }

            // 星の位置と光度は空の区画だけで決め、天気が変わっても同じ方角に残す。
            float3 StarHash(float2 cell)
            {
                float3 q = frac(cell.xyx * float3(0.1031, 0.1030, 0.0973));
                q += dot(q, q.yzx + 33.33);
                return frac((q.xxy + q.yxx) * q.zyx);
            }

            float3 StarLayer(float2 uv, float2x2 toPixel, float frequency, float density, float brightness)
            {
                float2 p = uv * frequency;
                float3 h = StarHash(floor(p));
                float2 offset = frac(p) - (0.13 + 0.74 * h.xy);
                float2 pixels = mul(toPixel, offset) / frequency;
                float r2 = dot(pixels, pixels);

                // ほとんどは小さな光点に留め、明るい星だけに淡いにじみを付ける。
                float flux = pow(h.z, 8.0);
                float tint = frac(h.x * 39.57);
                float3 color = lerp(float3(0.54, 0.73, 1), float3(1, 0.98, 0.91), saturate(tint * 1.55));
                color = lerp(color, float3(1, 0.64, 0.38), smoothstep(0.84, 1, tint));
                float core = exp2(-r2 * lerp(4.1, 1.13, flux * brightness));
                float glow = exp2(-r2 * 0.17) * 0.043 * brightness * flux * flux;
                float present = step(frac(h.y * 45.1), density);
                return color * ((0.046 + flux * 0.85) * core + glow) * present * brightness;
            }

            float3 Stars(float3 d)
            {
                // 上半球を継ぎ目のない平面へ写す。投影による面積の差を星の出現率で補う。
                float2 uv = d.xz / (1 + max(d.y, 0));
                float density = 0.33 * (1 + d.y) * (1 + d.y);

                // 投影の局所的な逆変換で距離を画素単位に戻し、広角の画面端でも星を丸く保つ。
                float2 dx = ddx(uv), dy = ddy(uv);
                float det = dx.x * dy.y - dx.y * dy.x;
                float2x2 toPixel = float2x2(dy.y, -dy.x, -dx.y, dx.x) / (abs(det) > 1e-12 ? det : 1e-12);

                // 天の川は淡い帯と、その中に集まる暗い星で表す。
                float haze = Fbm(uv * 12.4 - 4);
                float latitude = dot(d, normalize(float3(0.87, 0.51, -0.19))) + (haze - 0.5) * 0.26;
                float band = exp2(-52 * latitude * latitude);
                float grain = Fbm(uv * 57.3 + 4);
                float milkyWay = band * pow(saturate(0.7 * haze + 0.55 * grain), 3);
                return float3(0.007, 0.011, 0.019) * milkyWay
                     + StarLayer(uv + 1.21, toPixel, 42, density, 1.2)
                     + StarLayer(uv - 2.8, toPixel, 92, density * 0.58 + milkyWay, 0.275);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 d = normalize(input.direction);
                float elevation = saturate(d.y);
                float mu = saturate(dot(d, normalize(_SunDirection.xyz)));
                float3 sky = lerp(_Horizon.rgb, _Zenith.rgb, pow(elevation, 0.45));
                sky += _SunColor.rgb * (pow(mu, 12)*0.16 + pow(mu, 160)*0.22);
                float disk = smoothstep(0.99994, 0.99997, mu);
                sky += _SunColor.rgb * disk * 5;

                // 球面へ投影して地平線での発散を避け、厚みと縁の透過で雲の立体感を作る。
                float2 p = d.xz / (elevation+0.22) * 3.2 + _Seed;
                float n = Fbm(p);
                float threshold = lerp(1.05, 0.12, _Coverage);
                float body = smoothstep(threshold-0.08, threshold+0.20, n);
                float opacity = (1-exp(-body*_Thickness*3.5)) * smoothstep(0, 0.12, d.y);
                float slope = saturate((Fbm(p + _SunDirection.xz*0.14)-n)*5+0.5);
                float3 cloud = _CloudColor.rgb * lerp(0.48, 1.05, slope);
                cloud += _SunColor.rgb * pow(mu, 24) * (1-body)*0.65;

                // 昼と曇天は空全体で計算を省く。晴れ間では地平線と薄雲に向かって星を弱める。
                float starlight = smoothstep(0.25, 1, _NightLightLevel) * (1 - smoothstep(0.72, 0.92, _Coverage));
                UNITY_BRANCH if (starlight > 0)
                {
                    float visibility = smoothstep(0.025, 0.36, d.y) * (1 - smoothstep(0.08, 0.88, opacity));
                    sky += Stars(d) * (1.1 * starlight * visibility);
                }
                sky = lerp(sky, cloud, opacity);
                return half4(max(sky,0),1);
            }
            ENDHLSL
        }
    }
}
