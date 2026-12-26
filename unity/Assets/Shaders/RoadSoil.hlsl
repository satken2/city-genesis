#ifndef CITY_ROAD_SOIL_INCLUDED
#define CITY_ROAD_SOIL_INCLUDED

float4 _DirtShoulderColor;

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

// 交差点の切り口でも同じ土の粒と色むらが同じ場所に来るようにする。
float3 RoadSoilGrain(TEXTURE2D_PARAM(tex, samp), float2 p, out float grain)
{
    float3 detail = SAMPLE_TEXTURE2D(tex, samp, p * .5).rgb - .5;
    float3 stones = SAMPLE_TEXTURE2D(tex, samp, mul(float2x2(.88,-.49,.49,.88),p) * .176).rgb - .5;
    float3 grit = SAMPLE_TEXTURE2D(tex, samp, p * 1.84).rgb - .5;
    grain = detail.b * .83 + stones.b * .64 + grit.b * .58;
    return detail * 1.48 + stones * .87 + grit * .46;
}

float3 RoadSoilColor(float3 baseColor, float3 secondColor, float bank, float light, float grain, float shoulder)
{
    float3 earth = lerp(baseColor, secondColor, bank) * light;
    float3 verge = _DirtShoulderColor.rgb * max(.42, .94 + grain * 1.4);
    return lerp(earth, verge, _DirtShoulderColor.a * shoulder * .38);
}

#endif
