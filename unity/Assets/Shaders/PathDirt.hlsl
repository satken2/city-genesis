#ifndef CITY_PATH_DIRT_INCLUDED
#define CITY_PATH_DIRT_INCLUDED

// ================================================================
// 未舗装路の路面シェーディング(Custom/PathDirt の本体)
// ================================================================
// 未舗装道路と道路工事の土は、土色・小石の明暗・凹凸を同じワールドXZ座標で描く。
// 完成した未舗装の路面では、スプラインに沿う轍の内側が踏み固められる。
//
// 【頂点カラーの規約(モデル側の契約)】
//   α = 1.0  路面の中核。絶対に抜けない。
//   α = 0.0  なじませスカートの外端。ほぼ完全に抜ける。
//   その間はスカートを横断する線形グラデーション。
//   スカートは路面の外側から下へ垂らして平地でも地形へ潜らせ、見える縁をスカートと地形の交線にする。
//   **頂点カラーを持たないメッシュには Unity が白(α=1)を供給するため、
//     交差点ポリゴンのような外部生成メッシュは侵食されずそのまま描かれる**
//   (RoadIntersectionMeshGenerator は依存を明示するため白を明示設定している)。
//
// アルファブレンドではなくクリップ(cutout)である理由:
//   路面は地形から 0.2m 浮いた板(RoadPartHeights)なので、半透明にすると板の下の
//   隙間が透ける。クリップなら抜けた部分は地形がそのまま見えるだけで済み、
//   不透明キューのままなので RoadPath.GetOrCreateRoadMaterial の renderQueue 調整や
//   ZWrite 前提も壊れない。
// ================================================================

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/Shaders/RoadRain.hlsl"
#include "Assets/Shaders/SurfaceSnow.hlsl"

// --- マテリアルプロパティ(SRP Batcher 互換のため UnityPerMaterial にまとめる) ---
CBUFFER_START(UnityPerMaterial)
    float4 _BaseColor;              // 砂の主色(乾いた地面)
    float4 _SecondColor;            // 砂の副色(踏み固められた締まった地面)。主色との差を広げすぎると湿った土に見える
    float  _MacroNoiseScale;        // 主色↔副色の大きなムラの空間周期(1/m)
    float  _EdgeNoiseScale;         // 縁のギザギザの粒度(1/m)。大きいほど細かい
    float  _EdgeSoftness;           // 頂点αのうち侵食対象とする帯の幅(1でα全域)
    float  _EdgeErosion;            // 帯の外端をどこまで削るか(1で外端は消える)
    float  _EdgeDetailFadeDistance; // この距離でギザギザを平均化しきる(m)
    float  _NormalStrength;         // 凹凸法線の傾き強度(0で完全に平ら)
    float  _Smoothness;             // 土なので低め
    float  _Metallic;               // 土は誘電体なので0
CBUFFER_END

TEXTURE2D(_DirtDetailMap);
SAMPLER(sampler_DirtDetailMap);
float4 _DirtVergeColor;

// URP がシャドウキャスター描画時に設定する光源パラメータ(ShadowCaster パス専用)。
float3 _LightDirection;
float3 _LightPosition;

// ---------------- プロシージャルノイズ ----------------
// ワールドXZ座標を入力にするため、メッシュのUV・タイリング・頂点密度に依存しない。
// 路面は画面占有が大きいのでオクターブ数は2に抑えている。

float2 PathDirtHash2(float2 p)
{
    p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
    return frac(sin(p) * 43758.5453123) * 2.0 - 1.0;
}

// 勾配(Perlin風)ノイズ。-1..1 程度。
float PathDirtGradNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f); // smoothstep 補間
    float a = dot(PathDirtHash2(i + float2(0, 0)), f - float2(0, 0));
    float b = dot(PathDirtHash2(i + float2(1, 0)), f - float2(1, 0));
    float c = dot(PathDirtHash2(i + float2(0, 1)), f - float2(0, 1));
    float d = dot(PathDirtHash2(i + float2(1, 1)), f - float2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// 2オクターブの fbm。0..1 に正規化して返す。
float PathDirtFbm(float2 p)
{
    float v = PathDirtGradNoise(p) * 0.6667;
    v += PathDirtGradNoise(p * 2.0) * 0.3333;
    return saturate(v * 0.5 + 0.5);
}

// ---------------- 縁の侵食 ----------------

// 路肩をノイズで抜く。全パス共通の切り抜き基準であり、ForwardLit だけでなく
// 深度・法線・シャドウの各パスからも同じ引数で呼ぶこと(パスごとに輪郭がずれると
// SSAOや影に抜けたはずの路肩が残る)。
void PathDirtClip(float vertexAlpha, float3 positionWS, float end)
{
    // 道を延ばすと元の端が消えるように、路面の終わりだけ既存の地面をまだらにのぞかせる。
    UNITY_BRANCH if (end < 1.5)
    {
        float2 p = positionWS.xz;
        float retreat = .49 + PathDirtGradNoise(p * 1.7) * .66 + PathDirtGradNoise(p * 8.3) * .24;
        clip(end - max(.08, retreat));
    }
    if (vertexAlpha >= _EdgeSoftness) return;
    // α が _EdgeSoftness 以上の領域は帯の外＝絶対に抜けない中核。
    float band = saturate(vertexAlpha / max(_EdgeSoftness, 0.001));
    float dissolve = (1.0 - band) * _EdgeErosion;

    // 遠景ではノイズの粒がピクセル以下になりチラつくため、距離でノイズを平均値(0.5)へ
    // 寄せて縁を滑らかな線に戻す。平均へ寄せる方式なら縁の平均位置が変わらないので、
    // 遠近で道路幅が太った/痩せたように見えるポップが起きない。
    float dist = distance(positionWS, GetCameraPositionWS());
    float fadeStart = _EdgeDetailFadeDistance * 0.5;
    float detail = 1.0 - saturate((dist - fadeStart) / max(_EdgeDetailFadeDistance - fadeStart, 0.001));

    float noise = lerp(0.5, PathDirtFbm(positionWS.xz * _EdgeNoiseScale), detail);
    // 端を高い位置で抜くと地面との間に段差が見えるため、地面に潜り始める外側まで土を残す。
    clip(lerp(.46, .94, noise) - dissolve);
}

// ---------------- 土の色と凹凸 ----------------

// 横位置は路面幅の0～1、縦位置はスプライン両端からの距離(m)。白い頂点色の交差点・乗入口には轍が出ない。
float3 PathDirtRoadCoordinates(float across, float2 uv)
{
    return float3(across, uv.x * uv.y, uv.x * (1.0 - uv.y));
}

half PathDirtSurface(float3 positionWS, float3 road, float3 state, float edge, inout float3 normalWS, out float3 albedo, out half polish)
{
    half retention = 1;
    float macro = PathDirtFbm(positionWS.xz * _MacroNoiseScale);
    float2 p = positionWS.xz;
    float3 detail = SAMPLE_TEXTURE2D(_DirtDetailMap, sampler_DirtDetailMap, p * .5).rgb - .5;
    polish = _Smoothness;
#if defined(_DIRT_WHEEL_TRACKS)
    // 土の粒は地形と同じ向きに置き、車輪の筋だけをスプラインに沿わせる。
    float3 stones = SAMPLE_TEXTURE2D(_DirtDetailMap, sampler_DirtDetailMap, mul(float2x2(.88,-.49,.49,.88),p) * .176).rgb - .5;
    float3 grit = SAMPLE_TEXTURE2D(_DirtDetailMap, sampler_DirtDetailMap, p * 1.84).rgb - .5;
    float grain = detail.b * .83 + stones.b * .64 + grit.b * .58;
    float close = 1 - smoothstep(20, 70, distance(positionWS, GetCameraPositionWS()));
    float dust = PathDirtFbm(p * 1.13) - .5;
    float brush = PathDirtGradNoise(float2(road.x * 53, road.y * 3.4) + dust) * close;
    float drift = (macro - .5) * .14 + dust * .072;
    float rut = abs(abs(road.x - .5 + drift) - .25) + grain * .044;
    float age = state.x;
    float track = (1 - smoothstep(.018 + age * .025, .106 + age * .06, rut)) * smoothstep(0, 1.8, min(road.y, road.z));
    track *= saturate(.74 + dust * 1.65 + brush * .66 + grain * .72);
    float loose = 1 - track * .54;
    float shoulder = 1 - smoothstep(.20, .98, edge + grain * .74 + dust * .83);
    float rim = abs(road.x - .5);
    float end = RoadEndDistance(state.yz, road.yz);
    shoulder = max(shoulder, 1 - smoothstep(.18, 1.6, end - rim * rim * 3 + dust * 1.6 + grain * .8));
    shoulder = max(shoulder, age * smoothstep(.29, .49, rim + dust * .37 + grain * .18));
    retention = lerp(.75h, 1, shoulder) * (1 - .9h * track);
    float wet = smoothstep(.24, .88, (macro + dust) * track);
    float bank = saturate(.13 + .24 * macro + .37 * shoulder + .48 * track + .26 * wet - dust * .66);
    albedo = lerp(_BaseColor.rgb, _SecondColor.rgb, bank);
    albedo *= max(.19, .98 + dust * .56 + grain * loose * 1.42 + brush * track * .36 - wet * .2);
    albedo *= 1 - age * (.09 + .61 * track);
    albedo = lerp(albedo, _DirtVergeColor.rgb * max(.42, .94 + grain * 1.4), _DirtVergeColor.a * shoulder * .86);
    polish += track * .1 + wet * .24;
    float2 bumps = (detail.rg * 1.48 + stones.rg * .87 + grit.rg * .46) * (1 + loose * 1.21 + age);
#else
    albedo = lerp(_BaseColor.rgb, _SecondColor.rgb, macro) * (1 + detail.b * .85);
    float2 bumps = detail.rg * 2;
#endif
    float3 slope = float3(bumps.x, 0, bumps.y);
    normalWS = normalize(normalWS + (slope - normalWS * dot(normalWS, slope)) * _NormalStrength);
    return retention;
}

// ---------------- ForwardLit ----------------

struct Attributes
{
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float4 color      : COLOR;
    float2 uv         : TEXCOORD0;
    float3 condition  : TEXCOORD5;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

// 補間子で縁マスクを COLOR セマンティクスのまま運ばないのは、環境によって
// 低精度(固定小数)に丸められスカートのグラデーションが段付くのを避けるため。
struct Varyings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    float3 normalWS   : TEXCOORD1;
    float  fogFactor  : TEXCOORD2;
    float  edgeMask   : TEXCOORD3;
    float3 road       : TEXCOORD4;
    float3 state      : TEXCOORD5;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

Varyings PathDirtVertex(Attributes IN)
{
    Varyings OUT = (Varyings)0;
    UNITY_SETUP_INSTANCE_ID(IN);
    UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

    VertexPositionInputs vpi = GetVertexPositionInputs(IN.positionOS.xyz);
    OUT.positionCS = vpi.positionCS;
    OUT.positionWS = vpi.positionWS;
    OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
    OUT.fogFactor = ComputeFogFactor(vpi.positionCS.z);
    OUT.edgeMask = IN.color.a;
    OUT.road = PathDirtRoadCoordinates(IN.color.r, IN.uv);
    OUT.state = RoadState(IN.condition);
    return OUT;
}

half4 PathDirtFragment(Varyings IN) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(IN);

    float3 positionWS = IN.positionWS;
    PathDirtClip(IN.edgeMask, positionWS, RoadEndDistance(IN.state.yz, IN.road.yz));

    float3 albedo;
    float3 geomNormalWS = NormalizeNormalPerPixel(IN.normalWS);
    float3 normalWS = geomNormalWS;
    half polish;
    half retention = PathDirtSurface(positionWS, IN.road, IN.state, IN.edgeMask, normalWS, albedo, polish);

    SurfaceData surfaceData = (SurfaceData)0;
    surfaceData.albedo = albedo;
    surfaceData.metallic = _Metallic;
    surfaceData.smoothness = polish;
    surfaceData.occlusion = 1.0;
    surfaceData.alpha = 1.0;
    surfaceData.normalTS = float3(0.0, 0.0, 1.0);
#if defined(_DIRT_WHEEL_TRACKS)
    // 工事中の土は轍を持たない。未舗装路の外端は地形へなじむよう反射を消す。
    half exposure = IN.road.y + IN.road.z > 0 ? 1 - smoothstep(.32, .5, abs(IN.road.x - .5)) : 1;
    half snow = SnowCoverage(positionWS, geomNormalWS.y, retention, RoadSnowThreshold);
    ApplyRoadRain(TEXTURE2D_ARGS(_DirtDetailMap, sampler_DirtDetailMap), positionWS.xz, distance(positionWS, GetCameraPositionWS()),
        geomNormalWS, exposure * smoothstep(.55, 1, IN.edgeMask) * (1 - snow), IN.state.x * (1 - retention), surfaceData, normalWS);
    ApplyWorldSnow(snow, geomNormalWS, surfaceData, normalWS);
#endif

    InputData inputData = (InputData)0;
    inputData.positionWS = positionWS;
    inputData.normalWS = normalWS;
    inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(positionWS);
    inputData.shadowCoord = TransformWorldToShadowCoord(positionWS);
    inputData.fogCoord = IN.fogFactor;
    inputData.bakedGI = SampleSH(normalWS);
    // SSAO は normalizedScreenSpaceUV から引かれる(PC_Renderer で有効)。
    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
    inputData.shadowMask = half4(1, 1, 1, 1);

    half4 color = UniversalFragmentPBR(inputData, surfaceData);
    color.rgb = MixFog(color.rgb, IN.fogFactor);
    color.a = 1.0;
    return color;
}

// ---------------- ShadowCaster ----------------

struct ShadowAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float4 color      : COLOR;
    float2 uv         : TEXCOORD0;
    float3 condition  : TEXCOORD5;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct ShadowVaryings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    float  edgeMask   : TEXCOORD1;
    float4 ends       : TEXCOORD2;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

ShadowVaryings PathDirtShadowVertex(ShadowAttributes IN)
{
    ShadowVaryings OUT = (ShadowVaryings)0;
    UNITY_SETUP_INSTANCE_ID(IN);
    UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

    float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
    float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);
#if _CASTING_PUNCTUAL_LIGHT_SHADOW
    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
#else
    float3 lightDirectionWS = _LightDirection;
#endif

    OUT.positionWS = positionWS;
    OUT.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS)));
    OUT.edgeMask = IN.color.a;
    OUT.ends = float4(IN.condition.yz, PathDirtRoadCoordinates(IN.color.r, IN.uv).yz);
    return OUT;
}

half4 PathDirtShadowFragment(ShadowVaryings IN) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(IN);
    PathDirtClip(IN.edgeMask, IN.positionWS, RoadEndDistance(IN.ends.xy, IN.ends.zw));
    return 0;
}

// ---------------- DepthOnly / DepthNormals ----------------

struct DepthVaryings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    float3 normalWS   : TEXCOORD1;
    float  edgeMask   : TEXCOORD2;
    float3 road       : TEXCOORD3;
    float3 state      : TEXCOORD4;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

DepthVaryings PathDirtDepthVertex(Attributes IN)
{
    DepthVaryings OUT = (DepthVaryings)0;
    UNITY_SETUP_INSTANCE_ID(IN);
    UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

    VertexPositionInputs vpi = GetVertexPositionInputs(IN.positionOS.xyz);
    OUT.positionCS = vpi.positionCS;
    OUT.positionWS = vpi.positionWS;
    OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
    OUT.edgeMask = IN.color.a;
    OUT.road = PathDirtRoadCoordinates(IN.color.r, IN.uv);
    OUT.state = RoadState(IN.condition);
    return OUT;
}

half4 PathDirtDepthOnlyFragment(DepthVaryings IN) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(IN);
    PathDirtClip(IN.edgeMask, IN.positionWS, RoadEndDistance(IN.state.yz, IN.road.yz));
    return 0;
}

half4 PathDirtDepthNormalsFragment(DepthVaryings IN) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(IN);
    PathDirtClip(IN.edgeMask, IN.positionWS, RoadEndDistance(IN.state.yz, IN.road.yz));

    float3 albedo;
    float3 normalWS = NormalizeNormalPerPixel(IN.normalWS);
    half polish;
    PathDirtSurface(IN.positionWS, IN.road, IN.state, IN.edgeMask, normalWS, albedo, polish);
    return half4(normalWS, 0.0);
}

#endif // CITY_PATH_DIRT_INCLUDED
