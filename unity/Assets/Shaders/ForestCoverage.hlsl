#ifndef FOREST_COVERAGE_INCLUDED
#define FOREST_COVERAGE_INCLUDED
TEXTURE2D(_ForestCoverage); SAMPLER(sampler_ForestCoverage);
TEXTURE2D(_ForestDetail); SAMPLER(sampler_ForestDetail);
float4 _ForestCoverageRect, _ForestDetailRect;
float4 _ForestPineColor, _ForestLeafColor;
float _ForestOverviewEnabled;
float _ForestModelDistance;
float _ForestShadowDistance;

float ForestDetailAt(float2 position)
{
    float2 uv = (position - _ForestDetailRect.xy) * _ForestDetailRect.zw;
    if (any(uv < 0) || any(uv > 1)) return 0;
    return SAMPLE_TEXTURE2D_LOD(_ForestDetail, sampler_ForestDetail, uv, 0).r;
}

// 生成済み小区画の縁からも退かせ、距離上限より近い常駐セル境界を隠す。
float ForestModelWeight(float3 position, float3 camera)
{
    if (_ForestOverviewEnabled < .5) return 1;
    float support = smoothstep(0,.65,ForestDetailAt(position.xz));
    float limit = _ForestModelDistance > 0 ? _ForestModelDistance : 1500;
    return support * (1 - smoothstep(.8 * limit, limit, distance(position,camera)));
}

float2 ForestCoverageAt(float3 position)
{
    if (_ForestOverviewEnabled < .5) return 0;
    float2 uv = (position.xz - _ForestCoverageRect.xy) * _ForestCoverageRect.zw;
    if (any(uv < 0) || any(uv > 1)) return 0;
    return SAMPLE_TEXTURE2D_LOD(_ForestCoverage, sampler_ForestCoverage, uv, 0).rg;
}

float ForestOverviewBlend(float3 position)
{
    return 1 - ForestModelWeight(position, _WorldSpaceCameraPos);
}

float ForestSurfaceWeight(float3 position, float3 normalWS, float2 coverage)
{
    // 視線が樹冠の層を通る長さを地形法線に対する角度から求め、実際に葉で見える割合だけを返す。
    // 水平に近い浅い角度や疎林で地面全体が緑に塗り潰れないよう、倍率に上限を設ける。
    float open = saturate((1 - coverage.r) * (1 - coverage.g));
    float viewCos = max(abs(dot(normalWS, GetWorldSpaceNormalizeViewDir(position))), .35);
    // 間引いた本数だけを地表で補う。重なりを含む被覆率なので、割合は密度に相当する指数へ掛ける。
    return 1 - pow(max(open, 1e-5), ForestOverviewBlend(position) / viewCos);
}

float ForestSurfaceWeight(float3 position, float3 normalWS)
{
    return ForestSurfaceWeight(position, normalWS, ForestCoverageAt(position));
}

float ForestSurfaceWeight(float3 position)
{
    return ForestSurfaceWeight(position, float3(0, 1, 0));
}

// 木ごとの影を最後の1割で間引き、同じ割合だけ地表の影を濃くする。
float ForestShadowFade(float cameraDistance)
{
    return smoothstep(.9 * _ForestShadowDistance, _ForestShadowDistance, cameraDistance);
}

// 樹冠の隙間から見えている地面に落ちる木の影(明度倍率)。
// 影は葉の色に置き換えず、元の地表色(砂・雪・草など)のまま暗くする。
float ForestGroundShadow(float2 coverage, float3 position, float3 normalWS)
{
    float open = saturate((1 - coverage.r) * (1 - coverage.g));
    float lightCos = max(dot(normalWS, _MainLightPosition.xyz), .25);
    float sunOpen = pow(max(open, 1e-5), 1 / lightCos);
    float weight = max(ForestOverviewBlend(position), ForestShadowFade(distance(position, _WorldSpaceCameraPos)));
    return lerp(1, lerp(.55, 1, sunOpen), weight);
}
#endif
