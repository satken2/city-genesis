#ifndef CITY_SURFACE_SNOW_INCLUDED
#define CITY_SURFACE_SNOW_INCLUDED

float _CitySnowCover;
static const half3 SnowAlbedo = half3(.72, .79, .87);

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

// 模様は地物の継ぎ目をまたいで固定し、遠くで画素より小さくなる斑から平均に戻す。
// 積雪の途中でだけ斑を強め、溶ける時も同じ場所に雪が残るようにする。
half SnowCoverage(float3 positionWS, half up, half retention)
{
    UNITY_BRANCH
    if (_CitySnowCover <= 0 || up <= .2 || retention <= 0) return 0;
    half amount = saturate(_CitySnowCover * retention * smoothstep(.2h, .93h, up));
    // 正投影ではカメラの距離と表示倍率が独立する。画素が占めるおよその幅を投影行列から求める。
    float depth = lerp(distance(positionWS, GetCameraPositionWS()), 1, unity_OrthoParams.w);
    float pixel = 2 * depth / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y);
    float2 p = positionWS.xz;
    half grain = SnowNoise(p * 11.7) * (1 - smoothstep(.025, .08, pixel));
    half flecks = SnowNoise(mul(float2x2(1.52, -.87, .87, 1.52), p) + grain * .65) * (1 - smoothstep(.1, .34, pixel));
    half patches = SnowNoise(mul(float2x2(.23, .11, -.11, .23), p) + flecks * .47) * (1 - smoothstep(.45, 2, pixel));
    half drift = patches * 3.6h + flecks * 2.4h + grain * 1.8h;
    return .95h * smoothstep(.015h, .985h, amount + drift * amount * (1 - amount));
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
