#ifndef CITY_SURFACE_SNOW_INCLUDED
#define CITY_SURFACE_SNOW_INCLUDED

#include "Assets/Shaders/TerrainHeightmapConform.hlsl"

float _CitySnowCover;
static const half3 SnowAlbedo = half3(.72, .79, .87);
// 車道は薄雪が残りにくい。積もり始めと雪解けで同じ境目を使う。
static const half RoadSnowThreshold = .30h;

float SnowNoise(float2 p)
{
    float2 cell = floor(p), f = frac(p);
    f = f * f * (3 - 2 * f);
    float4 x = frac((cell.x + float4(0, 1, 0, 1)) * .1031);
    float4 y = frac((cell.y + float4(0, 0, 1, 1)) * .11369);
    float4 h = (x + y) * (x * y + 19.19);
    float4 corners = frac(h * h);
    return lerp(lerp(corners.x, corners.y, f.x), lerp(corners.z, corners.w, f.x), f.y) - .5;
}

// Underground platforms and tunnels stay clear. Cuttings lie a little below the sampled ground, so leave them a margin.
bool IsUnderground(float3 positionWS)
{
    float2 uv = (positionWS.xz - _MapOriginXZ.xy) / _TerrainHeightmapSize.xy;
    return _GpuTerrainConform > .5 && all(uv > 0) && all(uv < 1) && positionWS.y < SampleTerrainHeight(positionWS) - 2;
}

// 模様は地物の継ぎ目をまたいで固定し、溶ける時も同じ場所に雪が残るようにする。
half SnowCoverage(float3 positionWS, half up, half retention, half threshold = 0)
{
    UNITY_BRANCH
    if (_CitySnowCover <= threshold || up <= .2 || retention <= 0) return 0;
    if (IsUnderground(positionWS)) return 0;
    half amount = saturate((_CitySnowCover - threshold) * retention * smoothstep(.2h, .93h, up));
    // 正投影ではカメラの距離と表示倍率が独立する。画素が占めるおよその幅を投影行列から求める。
    float depth = lerp(distance(positionWS, GetCameraPositionWS()), 1, unity_OrthoParams.w);
    float pixel = 2 * depth / (abs(UNITY_MATRIX_P._m11) * _ScaledScreenParams.y);
    // 粒が見えなくなった後に粗い格子だけが浮かないよう、模様全体を一緒に弱める。
    half detail = 1 - smoothstep(.012, .12, pixel);
    UNITY_BRANCH
    if (detail > 0)
    {
        float2 p = positionWS.xz;
        half grain = SnowNoise(p * 11.7) * (1 - smoothstep(.015, .055, pixel));
        half flecks = SnowNoise(mul(float2x2(1.52, -.87, .87, 1.52), p) + grain * .65);
        half patches = SnowNoise(mul(float2x2(.23, .11, -.11, .23), p) + flecks * .47);
        half drift = patches * 1.4h + flecks * 2.4h + grain * 1.8h;
        amount += detail * drift * amount * (1 - amount);
    }
    return .95h * smoothstep(.015h, .985h, amount);
}

// 雪は日照・夜景・霧の影響を受ける。元の面の発光や切り抜きは保つ。
void ApplySurfaceSnow(half snow, inout SurfaceData surface)
{
    surface.albedo = lerp(surface.albedo, SnowAlbedo, snow);
    surface.smoothness = lerp(surface.smoothness, .18h, snow);
    surface.metallic *= 1 - snow;
    surface.normalTS = lerp(surface.normalTS, half3(0, 0, 1), snow * .8h);
}

void ApplyWorldSnow(half snow, half3 geomNormalWS, inout SurfaceData surface, inout half3 normalWS)
{
    if (snow <= 0) return;
    ApplySurfaceSnow(snow, surface);
    normalWS = normalize(lerp(normalWS, geomNormalWS, snow * .8h));
}

#endif
